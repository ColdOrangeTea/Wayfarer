using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Ragdoll 放置工具視窗：由「使用者自己」把布娃娃火柴人敵人放進場景，
/// 取代原本一鍵自動產生 / 自動放置的選單工具（那些選單已全部移除）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 使用方式：Unity 選單 → Tools → SideAction → Ragdoll 放置工具 (Ragdoll Placement Window)
/// 步驟：
///   1. 選要放的變體（Ragdoll 殭屍敵人 / Ragdoll 行走敵人），或改用自訂 Prefab。
///   2. 骨架 Prefab 不存在時，按「產生 / 更新骨架 Prefab」補齊（參數設定表已存在則不會被覆蓋）。
///   3. 設定放置參數（父物件、數量、間距、是否貼齊地面）。
///   4. 按「在指定座標放置」，或開啟「在 Scene 視窗點擊放置」後直接在場景中點位置。
///
/// 骨架與參數的實際建構邏輯仍在 RagdollEnemySetupTool（保留原本的功能與所有 Ragdoll 數據 /
/// 預設值封存），本視窗只負責 UI 與場景放置。
///
/// 可重複執行：按「產生 / 更新骨架 Prefab」會覆蓋更新既有產出（GUID 不變，引用不會斷）；
///             參數設定表已存在時保留使用者調參，要還原請按「重設參數為預設值」。
///             放置動作只影響目前場景，且全部支援 Undo（Ctrl+Z）。
/// </summary>
public class RagdollPlacementWindow : EditorWindow
{
    private const string GroundLayerName = "Ground";
    private const string OneWayLayerName = "OneWayPlatform";

    // ---- 放置來源 ----
    private int variantIndex;               // 選用的內建變體索引
    private bool useCustomPrefab;           // 改用自訂 Prefab（留給日後其他 Ragdoll 用）
    private GameObject customPrefab;

    // ---- 放置設定 ----
    private Transform parentTransform;      // 放進哪個父物件底下（留空 = 場景根層）
    private Vector2 placePosition = Vector2.zero;
    private int placeCount = 1;
    private float spacing = 3f;
    private string overrideName = "";       // 放置後改名（留空 = 沿用 Prefab 名稱）
    private bool selectAfterPlace = true;

    // ---- 貼齊地面 ----
    private bool snapToGround = true;
    private LayerMask groundMask;
    private bool groundMaskInitialized;
    private float rayUpOffset = 5f;         // 從指定點往上多少開始往下打
    private float rayDistance = 50f;        // 往下最多找多遠
    private float groundClearance = 0.08f;  // 落點再往上抬一點，避免出生時卡進地形

    // ---- Scene 視窗點擊放置 ----
    private bool clickPlaceMode;

    private Vector2 scroll;
    private static GUIStyle _sceneHintStyle;

    [MenuItem("Tools/SideAction/Ragdoll 放置工具 (Ragdoll Placement Window)")]
    private static void Open()
    {
        var window = GetWindow<RagdollPlacementWindow>("Ragdoll 放置工具");
        window.minSize = new Vector2(400f, 520f);
    }

    private void OnEnable()
    {
        if (!groundMaskInitialized)
        {
            groundMask = BuildDefaultGroundMask();
            groundMaskInitialized = true;
        }
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        clickPlaceMode = false;
    }

    /// <summary>預設地面遮罩：專案內存在 Ground / OneWayPlatform 就用它們，兩個都沒有才退回「全部」。</summary>
    private static LayerMask BuildDefaultGroundMask()
    {
        int mask = 0;
        int ground = LayerMask.NameToLayer(GroundLayerName);
        int oneWay = LayerMask.NameToLayer(OneWayLayerName);
        if (ground >= 0) mask |= 1 << ground;
        if (oneWay >= 0) mask |= 1 << oneWay;
        return mask == 0 ? ~0 : mask;
    }

    #region 視窗 GUI

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        DrawSourceSection();
        EditorGUILayout.Space(8f);
        DrawAssetSection();
        EditorGUILayout.Space(8f);
        DrawPlacementSection();
        EditorGUILayout.Space(8f);
        DrawPlaceButtons();

        EditorGUILayout.EndScrollView();
    }

    /// <summary>放置來源：內建變體或自訂 Prefab。</summary>
    private void DrawSourceSection()
    {
        EditorGUILayout.LabelField("放置來源", EditorStyles.boldLabel);

        useCustomPrefab = EditorGUILayout.ToggleLeft(
            new GUIContent(" 使用自訂 Prefab", "勾選後可放置任何自己準備的 Prefab；不勾就用下面的內建 Ragdoll 變體。"),
            useCustomPrefab);

        if (useCustomPrefab)
        {
            customPrefab = (GameObject)EditorGUILayout.ObjectField(
                new GUIContent("自訂 Prefab", "要放進場景的 Prefab 資產。"), customPrefab, typeof(GameObject), false);
            if (customPrefab == null)
                EditorGUILayout.HelpBox("請指定要放置的 Prefab。", MessageType.Warning);
            return;
        }

        var variants = RagdollEnemySetupTool.Variants;
        if (variants == null || variants.Count == 0)
        {
            EditorGUILayout.HelpBox("讀不到任何 Ragdoll 變體定義，請確認 RagdollEnemySetupTool 是否有編譯錯誤。", MessageType.Error);
            return;
        }

        var labels = new string[variants.Count];
        for (int i = 0; i < variants.Count; i++) labels[i] = variants[i].displayName;
        variantIndex = EditorGUILayout.Popup(
            new GUIContent("Ragdoll 變體", "骨架完全相同，只差在配色與參數設定表（步態手感）。"),
            Mathf.Clamp(variantIndex, 0, variants.Count - 1), labels);

        var variant = RagdollEnemySetupTool.GetVariant(variantIndex);
        EditorGUILayout.LabelField(variant.Description, EditorStyles.wordWrappedMiniLabel);
    }

    /// <summary>骨架 Prefab 與參數設定表的狀態，以及產生 / 重設按鈕。</summary>
    private void DrawAssetSection()
    {
        if (useCustomPrefab) return;

        var variant = RagdollEnemySetupTool.GetVariant(variantIndex);
        GameObject prefab = RagdollEnemySetupTool.LoadPrefab(variant);
        var config = RagdollEnemySetupTool.LoadConfig(variant);

        EditorGUILayout.LabelField("骨架與參數資產", EditorStyles.boldLabel);

        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.ObjectField(new GUIContent("骨架 Prefab", variant.prefabPath), prefab, typeof(GameObject), false);
            EditorGUILayout.ObjectField(new GUIContent("參數設定表", variant.configPath), config, typeof(Object), false);
        }

        if (prefab == null)
        {
            EditorGUILayout.HelpBox(
                "還沒有骨架 Prefab（" + variant.prefabPath + "）。\n按下方「產生 / 更新骨架 Prefab」補齊後才能放置。",
                MessageType.Warning);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("產生 / 更新骨架 Prefab",
            "重建骨架並存回同一路徑（GUID 不變、引用不會斷）。已存在的參數設定表不會被覆蓋。"), GUILayout.Height(24f)))
        {
            BuildVariantPrefab(variant);
        }
        if (GUILayout.Button(new GUIContent("重設參數為預設值",
            "把參數設定表還原成程式碼裡封存的預設手感，你目前的調參會消失。"), GUILayout.Height(24f)))
        {
            ResetVariantConfig(variant);
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>放置參數。</summary>
    private void DrawPlacementSection()
    {
        EditorGUILayout.LabelField("放置設定", EditorStyles.boldLabel);

        parentTransform = (Transform)EditorGUILayout.ObjectField(
            new GUIContent("父物件", "放進哪個物件底下。留空 = 直接放在場景根層。"),
            parentTransform, typeof(Transform), true);
        overrideName = EditorGUILayout.TextField(
            new GUIContent("物件名稱", "放置後要改成的名稱。留空 = 沿用 Prefab 名稱。多隻時會自動加序號。"),
            overrideName);

        placePosition = EditorGUILayout.Vector2Field(
            new GUIContent("放置座標 (X, Y)", "根物件原點 = 腳底，所以 Y 對齊地面上表面即可。"), placePosition);
        if (GUILayout.Button(new GUIContent("取用 Scene 視窗目前的中心點", "把上面的座標設成 Scene 視窗現在看的位置。")))
        {
            var view = SceneView.lastActiveSceneView;
            if (view != null) placePosition = view.pivot;
            else Debug.LogWarning("[RagdollPlacementWindow] 找不到 Scene 視窗，座標沒有變更。");
        }

        placeCount = EditorGUILayout.IntSlider(
            new GUIContent("數量", "一次要放幾隻。"), Mathf.Max(1, placeCount), 1, 20);
        using (new EditorGUI.DisabledScope(placeCount <= 1))
        {
            spacing = EditorGUILayout.FloatField(
                new GUIContent("間距 X", "多隻時沿著 X 軸依序排開的間隔（可為負值往左排）。"), spacing);
        }

        EditorGUILayout.Space(4f);
        snapToGround = EditorGUILayout.ToggleLeft(
            new GUIContent(" 貼齊地面（往下射線找落點）", "放置時自動往下找地面，把腳底對齊地面上表面。"), snapToGround);
        using (new EditorGUI.DisabledScope(!snapToGround))
        {
            groundMask = DrawLayerMaskField(
                new GUIContent("地面 Layer", "射線要打到哪些 Layer 才算地面。預設 Ground / OneWayPlatform。"), groundMask);
            rayUpOffset = EditorGUILayout.FloatField(
                new GUIContent("射線起點上移", "從放置座標往上這麼多開始往下打，避免起點就埋在地形裡。"), rayUpOffset);
            rayDistance = EditorGUILayout.FloatField(
                new GUIContent("射線長度", "往下最多找這麼遠；找不到地面就直接用原座標。"), rayDistance);
            groundClearance = EditorGUILayout.FloatField(
                new GUIContent("離地間隙", "落點再往上抬一點，避免出生瞬間卡進地形。"), groundClearance);
        }

        EditorGUILayout.Space(4f);
        selectAfterPlace = EditorGUILayout.ToggleLeft(
            new GUIContent(" 放置後選取新物件", "放完自動在 Hierarchy 選取，方便馬上微調位置。"), selectAfterPlace);
    }

    /// <summary>放置按鈕與點擊放置模式。</summary>
    private void DrawPlaceButtons()
    {
        EditorGUILayout.LabelField("放置", EditorStyles.boldLabel);

        GameObject prefab = GetActivePrefab();
        bool ready = prefab != null;

        using (new EditorGUI.DisabledScope(!ready))
        {
            if (GUILayout.Button(new GUIContent("在指定座標放置", "用上面的座標 / 數量 / 間距放進目前場景。"), GUILayout.Height(30f)))
            {
                PlaceAt(placePosition);
            }

            EditorGUILayout.Space(2f);
            bool newMode = GUILayout.Toggle(clickPlaceMode,
                new GUIContent(clickPlaceMode ? "點擊放置中… 再按一次結束（Scene 視窗按 Esc 也可）" : "在 Scene 視窗點擊放置",
                    "開啟後在 Scene 視窗按左鍵，就會在點到的位置放一隻。"),
                "Button", GUILayout.Height(30f));
            if (newMode != clickPlaceMode)
            {
                clickPlaceMode = newMode;
                SceneView.RepaintAll();
            }
        }

        if (!ready)
        {
            EditorGUILayout.HelpBox(useCustomPrefab
                ? "請先指定要放置的自訂 Prefab。"
                : "請先按「產生 / 更新骨架 Prefab」把骨架補齊。", MessageType.Warning);
        }

        if (Application.isPlaying)
        {
            EditorGUILayout.HelpBox("目前在 Play 模式，放置的物件不會存進場景（停止播放就消失）。", MessageType.Info);
        }
    }

    /// <summary>Layer 遮罩欄位（把實際遮罩與 MaskField 的連續索引互轉）。</summary>
    private static LayerMask DrawLayerMaskField(GUIContent label, LayerMask mask)
    {
        int concat = InternalEditorUtility.LayerMaskToConcatenatedLayersMask(mask);
        concat = EditorGUILayout.MaskField(label, concat, InternalEditorUtility.layers);
        return InternalEditorUtility.ConcatenatedLayersMaskToLayerMask(concat);
    }

    #endregion

    #region Scene 視窗點擊放置

    private void OnSceneGUI(SceneView view)
    {
        if (!clickPlaceMode) return;

        // 蓋掉預設的點選行為，讓左鍵變成「放置」
        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        Event evt = Event.current;
        Vector2 world = GUIPointToWorld(evt.mousePosition);

        // 落點預覽
        Handles.color = new Color(0.4f, 0.9f, 1f, 0.9f);
        Vector2 preview = snapToGround ? ResolvePosition(world) : world;
        Handles.DrawWireDisc(new Vector3(preview.x, preview.y, 0f), Vector3.forward, 0.25f);
        Handles.DrawLine(new Vector3(preview.x, preview.y, 0f), new Vector3(preview.x, preview.y + 1.7f, 0f));

        DrawSceneHint();

        if (evt.type == EventType.MouseDown && evt.button == 0 && !evt.alt)
        {
            PlaceAt(world);
            evt.Use();
        }
        else if (evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Escape)
        {
            clickPlaceMode = false;
            Repaint();
            evt.Use();
        }
        else if (evt.type == EventType.MouseMove)
        {
            view.Repaint();
        }
    }

    /// <summary>Scene 視窗左上角的操作提示。</summary>
    private void DrawSceneHint()
    {
        if (_sceneHintStyle == null)
        {
            _sceneHintStyle = new GUIStyle(EditorStyles.helpBox) { fontSize = 12, richText = false };
        }

        GameObject prefab = GetActivePrefab();
        string prefabName = prefab != null ? prefab.name : "（沒有 Prefab）";

        Handles.BeginGUI();
        GUILayout.BeginArea(new Rect(10f, 10f, 320f, 54f));
        GUILayout.Label("Ragdoll 點擊放置：" + prefabName + "\n左鍵放置．Esc 結束．Ctrl+Z 可復原", _sceneHintStyle);
        GUILayout.EndArea();
        Handles.EndGUI();
    }

    /// <summary>把 Scene 視窗的滑鼠座標換成 2D 世界座標（z = 0 平面）。</summary>
    private static Vector2 GUIPointToWorld(Vector2 guiPoint)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(guiPoint);
        if (Mathf.Abs(ray.direction.z) > 0.0001f)
        {
            float t = -ray.origin.z / ray.direction.z;   // 交到 z = 0 平面
            Vector3 hit = ray.origin + ray.direction * t;
            return new Vector2(hit.x, hit.y);
        }
        return new Vector2(ray.origin.x, ray.origin.y);
    }

    #endregion

    #region 放置流程

    /// <summary>取得目前要放置的 Prefab（自訂 Prefab 或所選變體的骨架）。</summary>
    private GameObject GetActivePrefab()
    {
        if (useCustomPrefab) return customPrefab;
        return RagdollEnemySetupTool.LoadPrefab(RagdollEnemySetupTool.GetVariant(variantIndex));
    }

    /// <summary>依設定在指定座標放置 placeCount 隻。</summary>
    private void PlaceAt(Vector2 origin)
    {
        GameObject prefab = GetActivePrefab();
        if (prefab == null)
        {
            Debug.LogWarning("[RagdollPlacementWindow] 沒有可放置的 Prefab，請先產生骨架或指定自訂 Prefab。");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            EditorUtility.DisplayDialog("Ragdoll 放置工具", "找不到已開啟的場景，請先開啟要放置的場景再操作。", "OK");
            return;
        }

        if (parentTransform != null && parentTransform.gameObject.scene != scene)
        {
            Debug.LogWarning("[RagdollPlacementWindow] 指定的父物件不在目前場景，已改放到場景根層。");
            parentTransform = null;
        }

        Physics2D.SyncTransforms(); // 讓編輯模式下的射線查詢拿到最新的碰撞體位置

        int count = Mathf.Max(1, placeCount);
        GameObject last = null;
        for (int i = 0; i < count; i++)
        {
            Vector2 target = new Vector2(origin.x + spacing * i, origin.y);
            last = PlaceOne(prefab, scene, snapToGround ? ResolvePosition(target) : target, i, count);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (selectAfterPlace && last != null) Selection.activeGameObject = last;
    }

    /// <summary>放置單一實例（支援 Undo）。</summary>
    private GameObject PlaceOne(GameObject prefab, Scene scene, Vector2 position, int index, int total)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        if (instance == null)
        {
            Debug.LogWarning("[RagdollPlacementWindow] Prefab 實例化失敗：" + prefab.name);
            return null;
        }

        if (parentTransform != null) instance.transform.SetParent(parentTransform, true);
        instance.transform.position = new Vector3(position.x, position.y, 0f);

        if (!string.IsNullOrEmpty(overrideName))
        {
            instance.name = total > 1 ? overrideName + "_" + (index + 1) : overrideName;
        }

        Undo.RegisterCreatedObjectUndo(instance, "Place " + instance.name);
        return instance;
    }

    /// <summary>往下打射線找地面；找不到就原樣回傳。</summary>
    private Vector2 ResolvePosition(Vector2 position)
    {
        float up = Mathf.Max(0f, rayUpOffset);
        float distance = Mathf.Max(0.01f, rayDistance);
        RaycastHit2D hit = Physics2D.Raycast(position + Vector2.up * up, Vector2.down, up + distance, groundMask);
        if (hit.collider == null) return position;
        return new Vector2(position.x, hit.point.y + groundClearance);
    }

    #endregion

    #region 資產操作（都要使用者按按鈕才會執行）

    /// <summary>產生 / 更新所選變體的骨架 Prefab。</summary>
    private void BuildVariantPrefab(RagdollEnemySetupTool.EnemyVariant variant)
    {
        GameObject prefab = RagdollEnemySetupTool.BuildPrefab(variant);
        if (prefab == null)
        {
            EditorUtility.DisplayDialog("Ragdoll 放置工具",
                "骨架 Prefab 產生失敗，請看 Console 的錯誤訊息。", "OK");
            return;
        }

        EditorGUIUtility.PingObject(prefab);
        Debug.Log("[RagdollPlacementWindow] 已產生 / 更新骨架：" + variant.prefabPath +
            "（參數設定表：" + variant.configPath + "）");
        Repaint();
    }

    /// <summary>把所選變體的參數設定表還原成封存的預設值。</summary>
    private void ResetVariantConfig(RagdollEnemySetupTool.EnemyVariant variant)
    {
        if (!EditorUtility.DisplayDialog("重設 Ragdoll 參數",
            "會把下列參數設定表還原成程式碼裡封存的預設值，目前的調參會消失：\n\n" +
            variant.configPath + "\n\n確定要還原嗎？", "還原", "取消")) return;

        if (RagdollEnemySetupTool.ResetConfig(variant))
        {
            AssetDatabase.SaveAssets();
            Debug.Log("[RagdollPlacementWindow] 已還原參數設定表：" + variant.configPath);
        }
        else
        {
            EditorUtility.DisplayDialog("重設 Ragdoll 參數", "還原失敗，請看 Console 的錯誤訊息。", "OK");
        }
        Repaint();
    }

    #endregion
}
