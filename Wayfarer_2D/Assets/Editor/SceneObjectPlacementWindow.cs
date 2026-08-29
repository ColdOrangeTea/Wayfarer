using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 場景物件放置工具視窗：由「使用者自己」把場景物件 / 環境物放進目前場景，
/// 取代原本散在各系統工具裡的「在目前場景放置 ○○」選單（那些選單已全部移除）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 使用方式：Unity 選單 → Tools → SideAction → 場景物件放置工具 (Scene Object Placement Window)
/// 步驟：
///   1. 從目錄選要放的環境物（地面 / 單向 / 冰面平台、訓練假人、水域、彈力球），或改用自訂 Prefab。
///   2. Prefab 不存在時按「產生 / 補齊 Prefab」，工具會叫對應系統的產生流程補齊（含設定表與 Layer）。
///   3. 設定尺寸、旋轉、父物件、數量、間距、是否貼齊地面。
///   4. 按「在指定座標放置」，或開啟「在 Scene 視窗點擊放置」後直接在場景中點位置。
///
/// 保留的功能：各環境物的 Prefab / 設定表 / 材質 / Layer 產生流程完全沒有變動，
///   仍在原本的 SideActionSetupTool、WaterVolumeSetupTool、BouncyBallSetupTool 裡，
///   本視窗只是統一的「放置」介面（並多了尺寸、旋轉、數量、貼齊地面等原本沒有的選項）。
///
/// 可重複執行：按「產生 / 補齊 Prefab」只會在缺少時產生，既有資產就地重用（GUID 不變，引用不會斷）；
///             放置動作只影響目前場景，且全部支援 Undo（Ctrl+Z）。
/// </summary>
public class SceneObjectPlacementWindow : EditorWindow
{
    private const string GroundLayerName = "Ground";
    private const string OneWayLayerName = "OneWayPlatform";

    #region 場景物件目錄

    /// <summary>目錄裡的一種場景物件：對應一個 Prefab，外加放置時要知道的預設值。</summary>
    private class SceneObjectEntry
    {
        public string displayName;                  // 目錄下拉顯示的名稱
        public string prefabPath;                   // 資產路徑
        public bool resizable;                      // 可不可以在放置時指定尺寸
        public Vector2 defaultSize;                 // 預設尺寸（resizable 才有意義）
        public string description;                  // 視窗上的中文說明
        public Func<GameObject> ensurePrefab;       // 缺少時補齊的產生流程（由各系統工具提供）
    }

    private static readonly SceneObjectEntry[] Catalog =
    {
        new SceneObjectEntry
        {
            displayName = "地面平台 (GroundPlatform)",
            prefabPath = SideActionSetupTool.GroundPrefabPath,
            resizable = true,
            defaultSize = new Vector2(4f, 1f),
            description = "一般可踩踏地形（Sprite + BoxCollider2D）。尺寸可自由拉，做地板、牆、天花板都用它。",
            ensurePrefab = SideActionSetupTool.EnsureGroundPrefab,
        },
        new SceneObjectEntry
        {
            displayName = "單向平台 (OneWayPlatform)",
            prefabPath = SideActionSetupTool.OneWayPrefabPath,
            resizable = true,
            defaultSize = new Vector2(3f, 0.35f),
            description = "下方可跳穿、上表面可站（PlatformEffector2D）。玩家趴下 + 跳躍可向下穿過。",
            ensurePrefab = SideActionSetupTool.EnsureOneWayPrefab,
        },
        new SceneObjectEntry
        {
            displayName = "冰面平台 (IcePlatform)",
            prefabPath = SideActionSetupTool.IcePrefabPath,
            resizable = true,
            defaultSize = new Vector2(4f, 1f),
            description = "低摩擦地形：任何物理物件踩上都會滑，玩家另有 SlipperySurface 手感調整。",
            ensurePrefab = SideActionSetupTool.EnsureIcePrefab,
        },
        new SceneObjectEntry
        {
            displayName = "訓練假人 (TrainingDummy)",
            prefabPath = SideActionSetupTool.DummyPrefabPath,
            resizable = false,
            defaultSize = new Vector2(1f, 1.4f),
            description = "可被揮砍 / 投擲物命中、受擊閃紅的固定靶（Damageable）。",
            ensurePrefab = SideActionSetupTool.EnsureDummyPrefab,
        },
        new SceneObjectEntry
        {
            displayName = "水域 (Water)",
            prefabPath = WaterVolumeSetupTool.WaterPrefabAssetPath,
            resizable = true,
            defaultSize = new Vector2(10f, 5f),
            description = "一池水（BoxCollider2D 觸發區 + WaterVolume2D）。泡進來的剛體都會吃到浮力與水阻；" +
                          "尺寸就是水池大小，外觀會自動撐滿。",
            ensurePrefab = WaterVolumeSetupTool.EnsureWaterPrefab,
        },
        new SceneObjectEntry
        {
            displayName = "彈力球 (BouncyBall)",
            prefabPath = BouncyBallSetupTool.BallPrefabAssetPath,
            resizable = false,
            defaultSize = new Vector2(1f, 1f),
            description = "可撞、可踩、可抓的自由剛體球。手感在 BouncyBallConfig.asset 上調。",
            ensurePrefab = BouncyBallSetupTool.EnsureBallPrefab,
        },
    };

    #endregion

    #region 視窗參數

    // 用 [SerializeField]，程式碼重新編譯（domain reload）後才不會被重設
    [SerializeField] private int entryIndex;
    [SerializeField] private int appliedEntryIndex = -1;   // 用來偵測目錄換了沒（換了就重設尺寸）
    [SerializeField] private bool useCustomPrefab;
    [SerializeField] private GameObject customPrefab;

    [SerializeField] private Vector2 size = new Vector2(4f, 1f);
    [SerializeField] private float rotationZ;

    [SerializeField] private Transform parentTransform;
    [SerializeField] private string overrideName = "";
    [SerializeField] private Vector2 placePosition = Vector2.zero;
    [SerializeField] private int placeCount = 1;
    [SerializeField] private Vector2 stepOffset = new Vector2(5f, 0f);
    [SerializeField] private bool selectAfterPlace = true;

    [SerializeField] private bool snapToGround;
    [SerializeField] private LayerMask groundMask;
    [SerializeField] private bool groundMaskInitialized;
    [SerializeField] private float rayUpOffset = 5f;
    [SerializeField] private float rayDistance = 50f;
    [SerializeField] private float groundClearance = 0f;

    [SerializeField] private bool clickPlaceMode;

    private Vector2 scroll;
    private static GUIStyle _sceneHintStyle;

    #endregion

    #region 開啟

    [MenuItem("Tools/SideAction/場景物件放置工具 (Scene Object Placement Window)")]
    private static void Open()
    {
        var window = GetWindow<SceneObjectPlacementWindow>("場景物件放置");
        window.minSize = new Vector2(400f, 560f);
        window.Show();
    }

    /// <summary>
    /// 開啟視窗並直接選好某個 Prefab（供其他系統工具的「開啟場景物件放置工具」按鈕呼叫）。
    /// 不在目錄裡的路徑會自動切到「使用自訂 Prefab」。
    /// </summary>
    public static void OpenFor(string prefabPath)
    {
        var window = GetWindow<SceneObjectPlacementWindow>("場景物件放置");
        window.minSize = new Vector2(400f, 560f);
        window.SelectByPath(prefabPath);
        window.Show();
    }

    /// <summary>依資產路徑選取目錄項目；找不到就退回自訂 Prefab。</summary>
    private void SelectByPath(string prefabPath)
    {
        if (string.IsNullOrEmpty(prefabPath)) return;

        for (int i = 0; i < Catalog.Length; i++)
        {
            if (Catalog[i].prefabPath != prefabPath) continue;
            useCustomPrefab = false;
            entryIndex = i;
            SyncSizeToEntry(true);
            Repaint();
            return;
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            Debug.LogWarning("[SceneObjectPlacementWindow] 找不到 Prefab，維持目前選取：" + prefabPath);
            return;
        }
        useCustomPrefab = true;
        customPrefab = prefab;
        Repaint();
    }

    private void OnEnable()
    {
        if (!groundMaskInitialized)
        {
            groundMask = BuildDefaultGroundMask();
            groundMaskInitialized = true;
        }
        SyncSizeToEntry(false);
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

    /// <summary>目錄換項目時，把尺寸帶回該項目的預設值（force = 強制帶入）。</summary>
    private void SyncSizeToEntry(bool force)
    {
        int index = Mathf.Clamp(entryIndex, 0, Catalog.Length - 1);
        if (!force && appliedEntryIndex == index) return;

        appliedEntryIndex = index;
        size = Catalog[index].defaultSize;
    }

    #endregion

    #region 視窗 GUI

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        DrawSourceSection();
        EditorGUILayout.Space(8f);
        DrawShapeSection();
        EditorGUILayout.Space(8f);
        DrawPlacementSection();
        EditorGUILayout.Space(8f);
        DrawPlaceButtons();

        EditorGUILayout.EndScrollView();
    }

    /// <summary>放置來源：目錄或自訂 Prefab，含缺件補齊。</summary>
    private void DrawSourceSection()
    {
        EditorGUILayout.LabelField("放置來源", EditorStyles.boldLabel);

        useCustomPrefab = EditorGUILayout.ToggleLeft(
            new GUIContent(" 使用自訂 Prefab", "勾選後可放置任何自己準備的 Prefab；不勾就用下面的內建場景物件目錄。"),
            useCustomPrefab);

        if (useCustomPrefab)
        {
            customPrefab = (GameObject)EditorGUILayout.ObjectField(
                new GUIContent("自訂 Prefab", "要放進場景的 Prefab 資產。"), customPrefab, typeof(GameObject), false);
            if (customPrefab == null)
                EditorGUILayout.HelpBox("請指定要放置的 Prefab。", MessageType.Warning);
            return;
        }

        var labels = new string[Catalog.Length];
        for (int i = 0; i < Catalog.Length; i++) labels[i] = Catalog[i].displayName;
        entryIndex = EditorGUILayout.Popup(
            new GUIContent("場景物件", "專案內既有的環境物 Prefab。"),
            Mathf.Clamp(entryIndex, 0, Catalog.Length - 1), labels);
        SyncSizeToEntry(false);

        SceneObjectEntry entry = CurrentEntry();
        EditorGUILayout.LabelField(entry.description, EditorStyles.wordWrappedMiniLabel);

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.ObjectField(new GUIContent("Prefab", entry.prefabPath), prefab, typeof(GameObject), false);
        }

        if (prefab == null)
        {
            EditorGUILayout.HelpBox(
                "還沒有 " + entry.prefabPath + "。\n按下方「產生 / 補齊 Prefab」會叫對應系統的產生流程補齊（含設定表與 Layer）。",
                MessageType.Warning);
        }

        if (GUILayout.Button(new GUIContent("產生 / 補齊 Prefab",
            "缺少時才產生；已存在的資產直接重用，不會覆蓋你的調參。"), GUILayout.Height(24f)))
        {
            EnsureCurrentPrefab(true);
        }
    }

    /// <summary>尺寸與旋轉。</summary>
    private void DrawShapeSection()
    {
        EditorGUILayout.LabelField("外形", EditorStyles.boldLabel);

        bool resizable = !useCustomPrefab && CurrentEntry().resizable;
        using (new EditorGUI.DisabledScope(!resizable))
        {
            size = EditorGUILayout.Vector2Field(
                new GUIContent("尺寸 (寬, 高)", "放置後直接寫進 BoxCollider2D 與 Sprite 尺寸；水域就是水池大小。"), size);
        }
        if (!resizable)
        {
            EditorGUILayout.LabelField(" ", useCustomPrefab
                ? "自訂 Prefab 不套用尺寸，維持 Prefab 原樣。"
                : "這個場景物件不支援指定尺寸，維持 Prefab 原樣。", EditorStyles.miniLabel);
        }

        rotationZ = EditorGUILayout.FloatField(
            new GUIContent("旋轉 Z（度）", "拿來做斜坡很方便；0 = 不旋轉。"), rotationZ);
    }

    /// <summary>放置參數。</summary>
    private void DrawPlacementSection()
    {
        EditorGUILayout.LabelField("放置設定", EditorStyles.boldLabel);

        parentTransform = (Transform)EditorGUILayout.ObjectField(
            new GUIContent("父物件", "放進哪個物件底下。留空 = 直接放在場景根層。"),
            parentTransform, typeof(Transform), true);
        overrideName = EditorGUILayout.TextField(
            new GUIContent("物件名稱", "放置後要改成的名稱。留空 = 沿用 Prefab 名稱。多個時會自動加序號。"),
            overrideName);

        placePosition = EditorGUILayout.Vector2Field(
            new GUIContent("放置座標 (X, Y)", "物件原點的位置；勾了貼齊地面時 Y 會被射線結果取代。"), placePosition);
        if (GUILayout.Button(new GUIContent("取用 Scene 視窗目前的中心點", "把上面的座標設成 Scene 視窗現在看的位置。")))
        {
            var view = SceneView.lastActiveSceneView;
            if (view != null) placePosition = view.pivot;
            else Debug.LogWarning("[SceneObjectPlacementWindow] 找不到 Scene 視窗，座標沒有變更。");
        }

        placeCount = EditorGUILayout.IntSlider(
            new GUIContent("數量", "一次要放幾個。"), Mathf.Max(1, placeCount), 1, 50);
        using (new EditorGUI.DisabledScope(placeCount <= 1))
        {
            stepOffset = EditorGUILayout.Vector2Field(
                new GUIContent("每個的位移", "多個時每一個相對前一個的位移（做整排平台、一疊球都靠它）。"), stepOffset);
        }

        EditorGUILayout.Space(4f);
        snapToGround = EditorGUILayout.ToggleLeft(
            new GUIContent(" 貼齊地面（往下射線找落點）", "放置時往下找地面，把物件的碰撞體底緣放到地面上。平台類通常不需要。"),
            snapToGround);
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
            new GUIContent(" 放置後選取新物件", "放完自動在 Hierarchy 選取，方便馬上微調。"), selectAfterPlace);
    }

    /// <summary>放置按鈕與點擊放置模式。</summary>
    private void DrawPlaceButtons()
    {
        EditorGUILayout.LabelField("放置", EditorStyles.boldLabel);

        GameObject prefab = GetActivePrefab();
        bool ready = prefab != null;

        using (new EditorGUI.DisabledScope(!ready))
        {
            if (GUILayout.Button(new GUIContent("在指定座標放置", "用上面的座標 / 數量 / 位移放進目前場景。"), GUILayout.Height(30f)))
            {
                PlaceAt(placePosition);
            }

            EditorGUILayout.Space(2f);
            bool newMode = GUILayout.Toggle(clickPlaceMode,
                new GUIContent(clickPlaceMode ? "點擊放置中… 再按一次結束（Scene 視窗按 Esc 也可）" : "在 Scene 視窗點擊放置",
                    "開啟後在 Scene 視窗按左鍵，就會在點到的位置放一個。"),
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
                : "請先按「產生 / 補齊 Prefab」把 Prefab 補齊。", MessageType.Warning);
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

        DrawPlacePreview(world);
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

    /// <summary>畫出落點與外框預覽（可調尺寸的畫方框，其他畫小圓）。</summary>
    private void DrawPlacePreview(Vector2 world)
    {
        Handles.color = new Color(0.4f, 0.9f, 1f, 0.9f);

        bool resizable = !useCustomPrefab && CurrentEntry().resizable;
        if (!resizable)
        {
            Handles.DrawWireDisc(new Vector3(world.x, world.y, 0f), Vector3.forward, 0.35f);
            return;
        }

        Vector3 center = new Vector3(world.x, world.y, 0f);
        Quaternion rot = Quaternion.Euler(0f, 0f, rotationZ);
        Vector3 half = new Vector3(size.x * 0.5f, size.y * 0.5f, 0f);

        Vector3 a = center + rot * new Vector3(-half.x, -half.y, 0f);
        Vector3 b = center + rot * new Vector3(half.x, -half.y, 0f);
        Vector3 c = center + rot * new Vector3(half.x, half.y, 0f);
        Vector3 d = center + rot * new Vector3(-half.x, half.y, 0f);
        Handles.DrawLine(a, b);
        Handles.DrawLine(b, c);
        Handles.DrawLine(c, d);
        Handles.DrawLine(d, a);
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
        GUILayout.BeginArea(new Rect(10f, 10f, 340f, 54f));
        GUILayout.Label("場景物件點擊放置：" + prefabName + "\n左鍵放置．Esc 結束．Ctrl+Z 可復原", _sceneHintStyle);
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

    private SceneObjectEntry CurrentEntry()
    {
        return Catalog[Mathf.Clamp(entryIndex, 0, Catalog.Length - 1)];
    }

    /// <summary>取得目前要放置的 Prefab（不會自動產生，缺少時回 null）。</summary>
    private GameObject GetActivePrefab()
    {
        if (useCustomPrefab) return customPrefab;
        return AssetDatabase.LoadAssetAtPath<GameObject>(CurrentEntry().prefabPath);
    }

    /// <summary>缺少時呼叫對應系統的產生流程補齊 Prefab。</summary>
    private GameObject EnsureCurrentPrefab(bool report)
    {
        if (useCustomPrefab) return customPrefab;

        SceneObjectEntry entry = CurrentEntry();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
        if (prefab == null)
        {
            if (entry.ensurePrefab == null)
            {
                Debug.LogWarning("[SceneObjectPlacementWindow] 「" + entry.displayName + "」沒有對應的產生流程，請先手動建立 " + entry.prefabPath);
                return null;
            }
            prefab = entry.ensurePrefab();
        }

        if (prefab == null)
        {
            if (report)
                EditorUtility.DisplayDialog("場景物件放置工具",
                    "「" + entry.displayName + "」的 Prefab 產生失敗，請看 Console 的錯誤訊息。", "OK");
            return null;
        }

        if (report)
        {
            EditorGUIUtility.PingObject(prefab);
            Debug.Log("[SceneObjectPlacementWindow] 已備妥：" + entry.prefabPath);
        }
        Repaint();
        return prefab;
    }

    /// <summary>依設定在指定座標放置 placeCount 個。</summary>
    private void PlaceAt(Vector2 origin)
    {
        GameObject prefab = EnsureCurrentPrefab(false);
        if (prefab == null)
        {
            Debug.LogWarning("[SceneObjectPlacementWindow] 沒有可放置的 Prefab，請先補齊 Prefab 或指定自訂 Prefab。");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            EditorUtility.DisplayDialog("場景物件放置工具", "找不到已開啟的場景，請先開啟要放置的場景再操作。", "OK");
            return;
        }

        if (parentTransform != null && parentTransform.gameObject.scene != scene)
        {
            Debug.LogWarning("[SceneObjectPlacementWindow] 指定的父物件不在目前場景，已改放到場景根層。");
            parentTransform = null;
        }

        int count = Mathf.Max(1, placeCount);
        GameObject last = null;
        for (int i = 0; i < count; i++)
        {
            Vector2 target = origin + stepOffset * i;

            // 射線一定要在「這一個實例還沒生出來」之前打，否則會打到自己
            Physics2D.SyncTransforms(); // 讓編輯模式下的射線查詢拿到最新的碰撞體位置
            float groundY = 0f;
            bool hasGround = snapToGround && TryRaycastGround(target, out groundY);

            GameObject placed = PlaceOne(prefab, scene, target, hasGround, groundY, i, count);
            if (placed != null) last = placed;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (selectAfterPlace && last != null) Selection.activeGameObject = last;
    }

    /// <summary>放置單一實例：套尺寸 → 套旋轉 → （可選）貼齊地面 → 註冊 Undo。</summary>
    private GameObject PlaceOne(GameObject prefab, Scene scene, Vector2 position,
        bool hasGround, float groundY, int index, int total)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        if (instance == null)
        {
            Debug.LogWarning("[SceneObjectPlacementWindow] Prefab 實例化失敗：" + prefab.name);
            return null;
        }

        if (parentTransform != null) instance.transform.SetParent(parentTransform, true);
        instance.transform.position = new Vector3(position.x, position.y, 0f);
        instance.transform.rotation = Quaternion.Euler(0f, 0f, rotationZ);

        if (!useCustomPrefab && CurrentEntry().resizable) ApplySize(instance, size);

        if (hasGround)
        {
            Physics2D.SyncTransforms(); // 先讓剛套好的尺寸 / 旋轉反映到碰撞體，量出來的底緣才準
            float bottomOffset = GetBottomOffset(instance);
            instance.transform.position = new Vector3(position.x, groundY + bottomOffset + groundClearance, 0f);
        }

        if (!string.IsNullOrEmpty(overrideName))
        {
            instance.name = total > 1 ? overrideName + "_" + (index + 1) : overrideName;
        }

        Undo.RegisterCreatedObjectUndo(instance, "Place " + instance.name);
        return instance;
    }

    /// <summary>
    /// 套用尺寸：寫進根物件的 BoxCollider2D 與（Sliced / Tiled 的）SpriteRenderer；
    /// 水域另外呼叫 WaterVolume2D.ApplyVisual() 讓水面外觀撐滿新尺寸。
    /// </summary>
    private static void ApplySize(GameObject go, Vector2 targetSize)
    {
        Vector2 safe = new Vector2(Mathf.Max(0.01f, targetSize.x), Mathf.Max(0.01f, targetSize.y));

        var box = go.GetComponent<BoxCollider2D>();
        if (box != null) box.size = safe;

        var sr = go.GetComponent<SpriteRenderer>();
        if (sr != null && sr.drawMode != SpriteDrawMode.Simple) sr.size = safe;

        var water = go.GetComponent<WaterVolume2D>();
        if (water != null) water.ApplyVisual();

        if (box == null && sr == null)
        {
            Debug.LogWarning("[SceneObjectPlacementWindow] 「" + go.name +
                "」根物件上沒有 BoxCollider2D / SpriteRenderer，尺寸沒有套用。");
        }
    }

    /// <summary>從放置座標往上一段再往下打射線找地面；打到就回傳地面高度。</summary>
    private bool TryRaycastGround(Vector2 position, out float groundY)
    {
        float up = Mathf.Max(0f, rayUpOffset);
        float distance = Mathf.Max(0.01f, rayDistance);

        RaycastHit2D hit = Physics2D.Raycast(position + Vector2.up * up, Vector2.down, up + distance, groundMask);
        if (hit.collider == null)
        {
            groundY = position.y;
            return false;
        }

        groundY = hit.point.y;
        return true;
    }

    /// <summary>物件原點到碰撞體（沒有碰撞體則用外觀）底緣的距離；原點就在底部時為 0。</summary>
    private static float GetBottomOffset(GameObject go)
    {
        float minY = 0f;
        bool found = false;

        foreach (var col in go.GetComponentsInChildren<Collider2D>())
        {
            if (col == null || !col.enabled) continue;
            float y = col.bounds.min.y;
            minY = found ? Mathf.Min(minY, y) : y;
            found = true;
        }

        if (!found)
        {
            foreach (var rend in go.GetComponentsInChildren<Renderer>())
            {
                if (rend == null || !rend.enabled) continue;
                float y = rend.bounds.min.y;
                minY = found ? Mathf.Min(minY, y) : y;
                found = true;
            }
        }

        return found ? go.transform.position.y - minY : 0f;
    }

    #endregion
}
