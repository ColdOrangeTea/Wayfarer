using System;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 生物編輯器：在一個視窗裡編輯 2D 橫向動作生物（人、鳥、AI 隊友、Boss）的
/// 體格與移動、序列圖動畫、狀態機與動畫狀態切換、能力（招式）與範圍、Boss 階段行為模式，
/// 設定好直接輸出成一份 ScriptableObject（UnitDefinition）與可放進場景的 Prefab。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   - 生物設定表：Assets/Data/SideAction/Units/&lt;生物名稱&gt;.asset（UnitDefinition）
///   - 生物 Prefab：Assets/Prefabs/SideAction/Units/&lt;生物名稱&gt;.prefab（由 UnitPrefabBuilder 產生）
///   - 可選的動畫烘焙：Assets/Animations/SideAction/&lt;生物名稱&gt;/*.anim + .controller（由 UnitAnimationBaker 產生）
///
/// 使用方式：
///   Unity 選單 → Tools → SideAction → 生物編輯器 (Unit Editor)
///   左欄選 / 新建生物（可套用範本），右欄分頁編輯：
///     基本 → 動畫 → 狀態機 → 能力 → Boss 階段 → 產出與檢查
///
/// 可重複執行：所有產出都是就地更新（同一路徑，GUID 不變，引用不會斷）；
///             設定表用 SerializedObject 編輯，支援 Undo。
/// </summary>
public class UnitEditorWindow : EditorWindow
{
    #region 常數 / 欄位

    private const string DataDir = "Assets/Data/SideAction/Units";
    private const float SidebarWidth = 230f;
    private const float ThumbnailSize = 40f;
    private const int ThumbnailsPerRow = 8;

    private enum Tab { Basic, Animation, StateMachine, Abilities, Phases, Output }

    private static readonly string[] TabNames =
    {
        "基本", "動畫", "狀態機", "能力", "Boss 階段", "產出與檢查",
    };

    private UnitDefinition unit;
    private SerializedObject serialized;
    private Tab tab = Tab.Basic;

    private Vector2 sidebarScroll;
    private Vector2 contentScroll;

    private readonly List<UnitDefinition> allUnits = new List<UnitDefinition>();
    private string newUnitName = "新生物";
    private int templateIndex = 0;

    // 動畫分頁：每段動畫暫存的來源（精靈圖或資料夾），只存在視窗開著的期間
    private readonly Dictionary<string, UnityEngine.Object> animationSources =
        new Dictionary<string, UnityEngine.Object>();

    private List<string> cachedProblems;

    // 結構性變更（新增 / 刪除 / 排序）延後到 GUI 畫完才執行，避免同一幀的版面前後不一致
    private Action pendingEdit;
    private string pendingEditLabel = "";

    private static GUIStyle headerStyle;
    private static GUIStyle badgeStyle;

    #endregion

    #region 視窗生命週期

    [MenuItem("Tools/SideAction/生物編輯器 (Unit Editor — 狀態機 / 動畫 / 能力 / Boss 階段)")]
    public static void Open()
    {
        var window = GetWindow<UnitEditorWindow>(false, "生物編輯器", true);
        window.minSize = new Vector2(880f, 560f);
        window.Show();
    }

    /// <summary>從 Project 視窗選到的設定表直接開啟編輯器（給 Inspector 的按鈕用）。</summary>
    public static void OpenWith(UnitDefinition target)
    {
        var window = GetWindow<UnitEditorWindow>(false, "生物編輯器", true);
        window.minSize = new Vector2(880f, 560f);
        window.Select(target);
        window.Show();
    }

    private void OnEnable()
    {
        RefreshUnitList();

        // 預設帶入 Project 視窗目前選到的生物，沒有就用清單第一個
        if (unit == null && Selection.activeObject is UnitDefinition selected) Select(selected);
        if (unit == null && allUnits.Count > 0) Select(allUnits[0]);
    }

    private void OnGUI()
    {
        EnsureStyles();

        using (new EditorGUILayout.HorizontalScope())
        {
            DrawSidebar();
            DrawContent();
        }
    }

    private static void EnsureStyles()
    {
        if (headerStyle == null)
        {
            headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
        }

        if (badgeStyle == null)
        {
            badgeStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 10,
            };
        }
    }

    private void Select(UnitDefinition target)
    {
        unit = target;
        serialized = target != null ? new SerializedObject(target) : null;
        cachedProblems = null;
        animationSources.Clear();
    }

    /// <summary>重新掃描專案裡的所有生物設定表。</summary>
    private void RefreshUnitList()
    {
        allUnits.Clear();

        foreach (string guid in AssetDatabase.FindAssets("t:UnitDefinition"))
        {
            var found = AssetDatabase.LoadAssetAtPath<UnitDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            if (found != null) allUnits.Add(found);
        }

        allUnits.Sort((a, b) => string.Compare(a.displayName, b.displayName, StringComparison.OrdinalIgnoreCase));
    }

    #endregion

    #region 左欄：生物清單 / 新建

    private void DrawSidebar()
    {
        using (new EditorGUILayout.VerticalScope(GUILayout.Width(SidebarWidth)))
        {
            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("生物清單", headerStyle);
                if (GUILayout.Button(new GUIContent("↻", "重新掃描專案裡的生物設定表"), GUILayout.Width(24f)))
                    RefreshUnitList();
            }

            sidebarScroll = EditorGUILayout.BeginScrollView(sidebarScroll, GUILayout.ExpandHeight(true));

            if (allUnits.Count == 0)
                EditorGUILayout.LabelField("（還沒有任何生物，用下面的欄位新建一隻）", EditorStyles.wordWrappedMiniLabel);

            foreach (var candidate in allUnits)
            {
                if (candidate == null) continue;

                bool isSelected = candidate == unit;
                var content = new GUIContent(
                    "  " + candidate.displayName,
                    AssetDatabase.GetAssetPath(candidate));

                using (new EditorGUILayout.HorizontalScope(isSelected ? EditorStyles.helpBox : GUIStyle.none))
                {
                    if (GUILayout.Button(content, EditorStyles.label, GUILayout.Height(20f)))
                        Select(candidate);

                    GUILayout.Label(KindLabel(candidate.kind), badgeStyle, GUILayout.Width(52f));
                }
            }

            EditorGUILayout.EndScrollView();

            DrawCreateSection();
        }

        // 左右欄之間的分隔線
        var separator = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Width(1f), GUILayout.ExpandHeight(true));
        EditorGUI.DrawRect(separator, new Color(0f, 0f, 0f, 0.25f));
    }

    private void DrawCreateSection()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("新建生物", EditorStyles.boldLabel);

            newUnitName = EditorGUILayout.TextField(
                new GUIContent("名稱", "同時作為設定表與 Prefab 的檔名。"), newUnitName);

            var templateNames = new string[UnitTemplateLibrary.All.Count + 1];
            templateNames[0] = "（空白）";
            for (int i = 0; i < UnitTemplateLibrary.All.Count; i++)
                templateNames[i + 1] = UnitTemplateLibrary.All[i].name;

            templateIndex = EditorGUILayout.Popup(
                new GUIContent("範本", "從一份已經調好的生物開始，省下從零搭狀態機的時間。"),
                templateIndex, ToContents(templateNames));

            if (templateIndex > 0)
                EditorGUILayout.LabelField(UnitTemplateLibrary.All[templateIndex - 1].description,
                    EditorStyles.wordWrappedMiniLabel);

            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(newUnitName)))
            {
                if (GUILayout.Button("建立生物設定表", GUILayout.Height(24f))) CreateUnit();
            }
        }
    }

    private void CreateUnit()
    {
        SideActionSetupTool.EnsureFolder(DataDir);

        string safeName = UnitPrefabBuilder.SanitizeFileName(newUnitName);
        string path = AssetDatabase.GenerateUniqueAssetPath(DataDir + "/" + safeName + ".asset");

        var created = ScriptableObject.CreateInstance<UnitDefinition>();
        if (created == null)
        {
            EditorUtility.DisplayDialog("生物編輯器", "建立設定表失敗，請看 Console 的錯誤訊息。", "OK");
            return;
        }

        created.displayName = newUnitName;

        if (templateIndex > 0) UnitTemplateLibrary.All[templateIndex - 1].apply(created);
        else created.EnsureAnimationClipSlots();

        AssetDatabase.CreateAsset(created, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        RefreshUnitList();
        Select(created);
        tab = Tab.Basic;

        Debug.Log("[UnitEditorWindow] 已建立生物設定表：" + path);
    }

    private static string KindLabel(UnitKind kind)
    {
        switch (kind)
        {
            case UnitKind.Humanoid: return "人型";
            case UnitKind.Beast: return "野獸";
            case UnitKind.Flying: return "飛行";
            case UnitKind.Ally: return "隊友";
            case UnitKind.Boss: return "頭目";
            case UnitKind.Critter: return "小生物";
            case UnitKind.Turret: return "砲台";
            default: return kind.ToString();
        }
    }

    #endregion

    #region 右欄：分頁

    private void DrawContent()
    {
        using (new EditorGUILayout.VerticalScope())
        {
            if (unit == null || serialized == null)
            {
                EditorGUILayout.Space(20f);
                EditorGUILayout.HelpBox(
                    "左邊選一隻生物，或用「新建生物」建立一份設定表。\n\n" +
                    "這個工具會產出：\n" +
                    "  ・生物設定表（ScriptableObject）：狀態機 / 動畫 / 能力 / Boss 階段\n" +
                    "  ・生物 Prefab：掛好 UnitBrain、判定與著地點，可直接放進場景\n" +
                    "  ・（選用）烘焙好的 .anim 與 AnimatorController",
                    MessageType.Info);
                return;
            }

            serialized.Update();

            DrawContentHeader();
            tab = (Tab)GUILayout.Toolbar((int)tab, TabNames, GUILayout.Height(24f));
            EditorGUILayout.Space(4f);

            contentScroll = EditorGUILayout.BeginScrollView(contentScroll);
            switch (tab)
            {
                case Tab.Basic: DrawBasicTab(); break;
                case Tab.Animation: DrawAnimationTab(); break;
                case Tab.StateMachine: DrawStateMachineTab(); break;
                case Tab.Abilities: DrawAbilitiesTab(); break;
                case Tab.Phases: DrawPhasesTab(); break;
                case Tab.Output: DrawOutputTab(); break;
            }
            EditorGUILayout.EndScrollView();

            serialized.ApplyModifiedProperties();
        }
    }

    private void DrawContentHeader()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField(unit.displayName, headerStyle, GUILayout.Width(220f));
            EditorGUILayout.LabelField(AssetDatabase.GetAssetPath(unit), EditorStyles.miniLabel);

            if (GUILayout.Button(new GUIContent("選取資產", "在 Project 視窗選取這份設定表。"), GUILayout.Width(70f)))
                Selection.activeObject = unit;

            if (GUILayout.Button(new GUIContent("存檔", "把變更寫進硬碟。"), GUILayout.Width(50f)))
            {
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(unit);
                AssetDatabase.SaveAssets();
            }
        }
    }

    #endregion

    #region 分頁：基本

    private void DrawBasicTab()
    {
        Section("身分");
        Field("displayName", "顯示名稱");
        Field("kind", "種類");
        Field("faction", "陣營");
        Field("icon", "圖示 / 立繪");
        Field("designNote", "設計備註");

        Section("外觀 / 體格");
        Field("visualHeight", "顯示高度");
        Field("bodySize", "身體碰撞框（寬 / 高）");
        Field("spriteFacesRight", "圖是面向右邊畫的");
        Field("animationMode", "動畫播放方式");

        Section("移動");
        Field("locomotion", "移動方式");

        var locomotion = (UnitLocomotionMode)serialized.FindProperty("locomotion").enumValueIndex;

        if (locomotion != UnitLocomotionMode.Stationary)
        {
            Field("walkSpeed", "巡邏速度");
            Field("chaseSpeed", "追擊速度");
            Field("acceleration", "加減速度");
        }

        if (locomotion == UnitLocomotionMode.GroundWalker || locomotion == UnitLocomotionMode.Hopper)
        {
            Field("gravityScale", "重力倍率");
            Field("maxFallSpeed", "最大下落速度");
            Field("jumpSpeed", "跳躍初速度");
            Field("airControl", "空中控制力");
        }

        if (locomotion == UnitLocomotionMode.Flyer)
        {
            EditorGUILayout.HelpBox("飛行生物不吃重力，會自動維持在目標上方指定高度並上下浮動。", MessageType.None);
            Field("flyVerticalSpeed", "垂直移動速度");
            Field("hoverHeightOffset", "盤旋高度（相對目標）");
            Field("hoverAmplitude", "浮動幅度");
            Field("hoverFrequency", "浮動頻率");
        }

        if (locomotion == UnitLocomotionMode.Hopper)
        {
            Field("hopInterval", "起跳間隔");
            Field("hopForwardSpeed", "起跳水平速度");
        }

        if (locomotion != UnitLocomotionMode.Stationary)
        {
            Section("巡邏 / 距離");
            Field("patrolRange", "巡邏半徑");
            Field("chaseStopDistance", "追擊停止距離");
            Field("preferredDistance", "保持距離：理想距離");
            Field("followDistance", "跟隨隊長：跟隨距離");
        }

        if (locomotion == UnitLocomotionMode.GroundWalker || locomotion == UnitLocomotionMode.Hopper)
        {
            Section("地形偵測");
            Field("stopAtEdge", "走到平台邊緣會停下");
            Field("edgeProbeForward", "懸崖探測：往前距離");
            Field("edgeProbeDepth", "懸崖探測：向下深度");
            Field("wallProbeDistance", "牆壁探測距離");
        }

        Section("生命 / 受擊");
        Field("maxHp", "最大生命值");
        Field("invincible", "無敵（訓練假人）");
        Field("staggerTime", "受擊硬直秒數");
        Field("damageInterruptsAbility", "被打會中斷出招");
        Field("hurtInvincibleTime", "受擊後無敵時間");
        Field("corpseLinearDrag", "屍體阻力");
        Field("corpseDestroyDelay", "屍體存留秒數（負值 = 永久）");

        Section("感知");
        Field("detectRange", "偵測距離");
        Field("loseRange", "脫離距離");
        Field("verticalDetectRange", "垂直偵測距離");
        Field("requireFacingToDetect", "只看得到正面");
        Field("requireLineOfSight", "需要視線");
        Field("targetTag", "目標 Tag 篩選");

        EditorGUILayout.Space(8f);
        DrawSenseRangePreview();
    }

    /// <summary>感知範圍的示意圖：一眼看出偵測 / 脫離 / 巡邏的相對大小。</summary>
    private void DrawSenseRangePreview()
    {
        Rect area = GUILayoutUtility.GetRect(10f, 74f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(area, new Color(0.16f, 0.17f, 0.19f));

        float maxRange = Mathf.Max(unit.loseRange, unit.detectRange, unit.patrolRange, 1f) * 1.1f;
        float centerX = area.center.x;
        float scale = (area.width * 0.5f - 12f) / maxRange;
        float baseY = area.y + 46f;

        DrawRuler(area, centerX, scale, baseY);

        DrawSpan(centerX, baseY - 34f, unit.loseRange * scale, new Color(0.3f, 0.5f, 1f, 0.5f), "脫離 " + unit.loseRange.ToString("0.#"));
        DrawSpan(centerX, baseY - 22f, unit.detectRange * scale, new Color(0.3f, 0.8f, 1f, 0.75f), "偵測 " + unit.detectRange.ToString("0.#"));

        if (unit.patrolRange > 0.01f)
            DrawSpan(centerX, baseY - 10f, unit.patrolRange * scale, new Color(0.5f, 1f, 0.5f, 0.7f), "巡邏 " + unit.patrolRange.ToString("0.#"));

        // 生物本體
        EditorGUI.DrawRect(new Rect(centerX - 3f, baseY - 6f, 6f, 12f), new Color(1f, 0.85f, 0.3f));
    }

    #endregion

    #region 分頁：動畫

    private void DrawAnimationTab()
    {
        EditorGUILayout.HelpBox(
            "每段動畫指定一張「已用 Sprite Editor 切好的精靈圖」或「一個放滿分格圖的資料夾」，" +
            "按「填入」會依檔名尾端數字排序後寫進 frames。\n" +
            "動畫名稱由狀態機與能力各階段引用；缺的動畫不會出錯，只是那段時間畫面維持前一張圖。",
            MessageType.Info);

        Field("defaultClipName", "預設播放動畫");

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("補齊狀態機 / 能力用到的動畫欄位",
                "掃描所有狀態與招式引用到的動畫名稱，把還沒有的補成空欄位（已填的不會被動到）。")))
            {
                StructuralEdit("補齊動畫欄位", () =>
                {
                    int added = unit.EnsureAnimationClipSlots();
                    Debug.Log("[UnitEditorWindow] 補齊了 " + added + " 段動畫欄位。");
                });
            }

            if (GUILayout.Button(new GUIContent("＋ 新增空動畫", "手動加一段動畫欄位。"), GUILayout.Width(110f)))
            {
                StructuralEdit("新增動畫", () => unit.animationClips.Add(new SpriteSequenceClip
                {
                    clipName = "New Clip",
                    frames = new Sprite[0],
                    frameRate = 10f,
                    loop = false,
                    holdLastFrame = true,
                }));
            }
        }

        var clipsProp = serialized.FindProperty("animationClips");
        if (clipsProp.arraySize == 0)
        {
            EditorGUILayout.HelpBox("還沒有任何動畫欄位。先按上面的「補齊」，或用範本建立生物。", MessageType.Warning);
            return;
        }

        for (int i = 0; i < clipsProp.arraySize; i++)
            DrawClipSection(clipsProp.GetArrayElementAtIndex(i), i);

        EditorGUILayout.Space(8f);
        DrawBakeSection();
    }

    private void DrawClipSection(SerializedProperty clipProp, int index)
    {
        var nameProp = clipProp.FindPropertyRelative("clipName");
        var framesProp = clipProp.FindPropertyRelative("frames");
        var frameRateProp = clipProp.FindPropertyRelative("frameRate");
        var loopProp = clipProp.FindPropertyRelative("loop");
        var holdProp = clipProp.FindPropertyRelative("holdLastFrame");

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                clipProp.isExpanded = EditorGUILayout.Foldout(clipProp.isExpanded,
                    nameProp.stringValue + "（" + framesProp.arraySize + " 格）", true);

                GUILayout.FlexibleSpace();

                if (GUILayout.Button(new GUIContent("✕", "刪掉這段動畫欄位"), GUILayout.Width(22f)))
                {
                    int captured = index;
                    StructuralEdit("刪除動畫", () => unit.animationClips.RemoveAt(captured));
                }
            }

            if (!clipProp.isExpanded) return;

            EditorGUILayout.PropertyField(nameProp, new GUIContent("動畫名稱", nameProp.tooltip));

            // ---- 來源 + 填入 / 清空 ----
            string key = nameProp.stringValue ?? string.Empty;
            using (new EditorGUILayout.HorizontalScope())
            {
                animationSources.TryGetValue(key, out var source);
                var newSource = EditorGUILayout.ObjectField(
                    new GUIContent("序列圖來源", "已切好的精靈圖，或放滿分格圖的資料夾。"),
                    source, typeof(UnityEngine.Object), false);
                if (newSource != source) animationSources[key] = newSource;

                using (new EditorGUI.DisabledScope(newSource == null))
                {
                    if (GUILayout.Button(new GUIContent("填入", "讀取來源的所有子精靈，依檔名尾端數字排序後寫進這段動畫。"),
                        GUILayout.Width(56f)))
                    {
                        int captured = index;
                        var capturedSource = newSource;
                        StructuralEdit("填入序列圖", () => FillClipFrames(captured, capturedSource));
                    }
                }

                using (new EditorGUI.DisabledScope(framesProp.arraySize == 0))
                {
                    if (GUILayout.Button(new GUIContent("清空", "清掉這段動畫已填的序列圖。"), GUILayout.Width(56f)))
                    {
                        int captured = index;
                        StructuralEdit("清空序列圖", () => unit.animationClips[captured].frames = new Sprite[0]);
                    }
                }
            }

            EditorGUILayout.PropertyField(frameRateProp, new GUIContent("幀率（格 / 秒）", frameRateProp.tooltip));
            EditorGUILayout.PropertyField(loopProp, new GUIContent("循環播放", loopProp.tooltip));

            using (new EditorGUI.DisabledScope(loopProp.boolValue))
                EditorGUILayout.PropertyField(holdProp, new GUIContent("播完停在最後一格", holdProp.tooltip));

            if (framesProp.arraySize > 0)
            {
                float duration = framesProp.arraySize / Mathf.Max(frameRateProp.floatValue, 0.0001f);
                EditorGUILayout.LabelField("播完一輪 " + duration.ToString("0.00") + " 秒", EditorStyles.miniLabel);
                DrawFramesPreview(framesProp);
            }
            else
            {
                EditorGUILayout.LabelField("尚未填入序列圖（遊戲中這段時間會維持前一張圖）", EditorStyles.miniLabel);
            }
        }
    }

    private void DrawFramesPreview(SerializedProperty framesProp)
    {
        int drawn = 0;
        while (drawn < framesProp.arraySize)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < ThumbnailsPerRow && drawn < framesProp.arraySize; i++, drawn++)
                {
                    var frame = framesProp.GetArrayElementAtIndex(drawn).objectReferenceValue as Sprite;
                    var rect = GUILayoutUtility.GetRect(ThumbnailSize, ThumbnailSize,
                        GUILayout.Width(ThumbnailSize), GUILayout.Height(ThumbnailSize));

                    if (frame == null)
                    {
                        EditorGUI.LabelField(rect, "空", EditorStyles.miniLabel);
                        continue;
                    }

                    Texture2D preview = AssetPreview.GetAssetPreview(frame);
                    if (preview == null) preview = AssetPreview.GetMiniThumbnail(frame);
                    if (preview != null) GUI.DrawTexture(rect, preview, ScaleMode.ScaleToFit);

                    if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
                    {
                        EditorGUIUtility.PingObject(frame);
                        Event.current.Use();
                    }
                }
                GUILayout.FlexibleSpace();
            }
        }

        if (AssetPreview.IsLoadingAssetPreviews()) Repaint();
    }

    private void DrawBakeSection()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("烘焙成 Unity 動畫（選用）", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "把上面的序列圖做成 .anim 與 AnimatorController（狀態與 Any State 轉場自動接好），" +
                "需要 Animation Event、動畫混合或 IK 時才需要。輸出：" + UnitAnimationBaker.AnimationDir(unit),
                EditorStyles.wordWrappedMiniLabel);

            using (new EditorGUI.DisabledScope(!unit.HasAnyFrames()))
            {
                if (GUILayout.Button("烘焙成 AnimatorController", GUILayout.Height(24f)))
                {
                    serialized.ApplyModifiedProperties();
                    var controller = UnitAnimationBaker.Bake(unit, out int count);
                    serialized.Update();

                    if (controller != null)
                    {
                        Selection.activeObject = controller;
                        EditorUtility.DisplayDialog("生物編輯器",
                            "已烘焙 " + count + " 段動畫：\n" + UnitAnimationBaker.ControllerPath(unit) + "\n\n" +
                            "要讓遊戲改用它，請把「基本」分頁的動畫播放方式改成 AnimatorController，" +
                            "再到「產出與檢查」重新產生一次 Prefab。", "OK");
                    }
                    else
                    {
                        EditorUtility.DisplayDialog("生物編輯器", "沒有可烘焙的動畫，請先填入序列圖。", "OK");
                    }
                }
            }

            if (!unit.HasAnyFrames())
                EditorGUILayout.LabelField("（還沒有任何序列圖，先在上面填入至少一段動畫）", EditorStyles.miniLabel);
        }
    }

    #endregion

    #region 分頁：狀態機

    private void DrawStateMachineTab()
    {
        string[] stateNames = StateNames();

        Section("進入點 / 特殊狀態");
        NameProperty("entryStateName", "進入點狀態", stateNames);
        NameProperty("hurtStateName", "受擊狀態", stateNames);
        NameProperty("deathStateName", "死亡狀態", stateNames);

        Section("狀態流程總覽");
        DrawFlowOverview();

        Section("狀態清單");
        if (GUILayout.Button(new GUIContent("＋ 新增狀態", "加一個新的狀態到清單最後面。")))
        {
            StructuralEdit("新增狀態", () => unit.states.Add(new UnitStateDefinition
            {
                stateName = "State " + (unit.states.Count + 1),
                transitions = new List<UnitTransition>(),
            }));
        }

        var statesProp = serialized.FindProperty("states");
        for (int i = 0; i < statesProp.arraySize; i++)
            DrawState(statesProp.GetArrayElementAtIndex(i), i, stateNames);
    }

    /// <summary>用文字把整張狀態圖列出來，方便一眼檢查有沒有接錯或接不回去。</summary>
    private void DrawFlowOverview()
    {
        if (unit.states == null || unit.states.Count == 0)
        {
            EditorGUILayout.HelpBox("還沒有任何狀態。", MessageType.Warning);
            return;
        }

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            var entry = unit.GetEntryState();

            foreach (var state in unit.states)
            {
                if (state == null) continue;

                using (new EditorGUILayout.HorizontalScope())
                {
                    var swatch = GUILayoutUtility.GetRect(8f, 14f, GUILayout.Width(8f));
                    EditorGUI.DrawRect(swatch, state.editorColor);

                    string prefix = state == entry ? "▶ " : "   ";
                    string suffix = state.behaviour == UnitStateBehaviour.UseAbility
                        ? "（" + (state.pickAbilityFromPhase ? "由階段挑招" : state.abilityName) + "）"
                        : "";

                    EditorGUILayout.LabelField(prefix + state.stateName + suffix, EditorStyles.boldLabel,
                        GUILayout.Width(210f));
                    EditorGUILayout.LabelField(BehaviourLabel(state.behaviour), EditorStyles.miniLabel,
                        GUILayout.Width(80f));

                    string clipInfo = string.IsNullOrEmpty(state.clipName) ? "（沿用前一段動畫）" : state.clipName;
                    EditorGUILayout.LabelField(clipInfo, EditorStyles.miniLabel);
                }

                if (state.transitions == null) continue;
                foreach (var transition in state.transitions)
                {
                    if (transition == null) continue;
                    EditorGUILayout.LabelField("        ↳ " + transition.Describe(), EditorStyles.miniLabel);
                }
            }
        }
    }

    private void DrawState(SerializedProperty stateProp, int index, string[] stateNames)
    {
        var nameProp = stateProp.FindPropertyRelative("stateName");
        var behaviourProp = stateProp.FindPropertyRelative("behaviour");
        var colorProp = stateProp.FindPropertyRelative("editorColor");

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var swatch = GUILayoutUtility.GetRect(10f, 16f, GUILayout.Width(10f));
                EditorGUI.DrawRect(swatch, colorProp.colorValue);

                stateProp.isExpanded = EditorGUILayout.Foldout(stateProp.isExpanded,
                    nameProp.stringValue + "  —  " +
                    BehaviourLabel((UnitStateBehaviour)behaviourProp.enumValueIndex), true);

                GUILayout.FlexibleSpace();
                DrawReorderButtons("states", index, unit.states.Count, () => unit.states, "狀態");
            }

            if (!stateProp.isExpanded) return;

            EditorGUILayout.PropertyField(nameProp, new GUIContent("狀態名稱", nameProp.tooltip));
            EditorGUILayout.PropertyField(behaviourProp, new GUIContent("行為", behaviourProp.tooltip));

            var behaviour = (UnitStateBehaviour)behaviourProp.enumValueIndex;

            NameProperty(stateProp.FindPropertyRelative("clipName"), "動畫", ClipNames());

            var durationSourceProp = stateProp.FindPropertyRelative("durationSource");
            EditorGUILayout.PropertyField(durationSourceProp, new GUIContent("持續時間來源", durationSourceProp.tooltip));

            if ((UnitDurationSource)durationSourceProp.enumValueIndex != UnitDurationSource.Infinite)
                Property(stateProp, "duration", "持續秒數");

            if (behaviour != UnitStateBehaviour.Idle && behaviour != UnitStateBehaviour.Dead &&
                behaviour != UnitStateBehaviour.Intro && behaviour != UnitStateBehaviour.Hurt)
                Property(stateProp, "moveSpeedScale", "移動速度倍率");

            Property(stateProp, "faceTarget", "持續面對目標");
            Property(stateProp, "lockFacing", "鎖住面向");
            Property(stateProp, "invulnerable", "此狀態無敵");

            if (behaviour == UnitStateBehaviour.UseAbility)
            {
                var pickProp = stateProp.FindPropertyRelative("pickAbilityFromPhase");
                EditorGUILayout.PropertyField(pickProp, new GUIContent("由階段的攻擊模式挑招", pickProp.tooltip));

                if (!pickProp.boolValue)
                    NameProperty(stateProp.FindPropertyRelative("abilityName"), "指定能力", AbilityNames());
            }

            Property(stateProp, "editorColor", "編輯器顏色");

            EditorGUILayout.Space(4f);
            DrawTransitions(stateProp, index, stateNames);
        }
    }

    private void DrawTransitions(SerializedProperty stateProp, int stateIndex, string[] stateNames)
    {
        var transitionsProp = stateProp.FindPropertyRelative("transitions");

        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField("轉場（由上而下依序檢查，第一個成立的生效）", EditorStyles.boldLabel);
            if (GUILayout.Button(new GUIContent("＋ 轉場", "加一條離開這個狀態的條件。"), GUILayout.Width(70f)))
            {
                int captured = stateIndex;
                StructuralEdit("新增轉場", () => unit.states[captured].transitions.Add(new UnitTransition()));
            }
        }

        if (transitionsProp.arraySize == 0)
        {
            EditorGUILayout.LabelField("（沒有轉場：進來就出不去，只有受擊 / 死亡能打斷）", EditorStyles.miniLabel);
            return;
        }

        for (int i = 0; i < transitionsProp.arraySize; i++)
        {
            var transitionProp = transitionsProp.GetArrayElementAtIndex(i);
            var conditionProp = transitionProp.FindPropertyRelative("condition");

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField((i + 1).ToString() + ".", GUILayout.Width(18f));
                    EditorGUILayout.PropertyField(conditionProp, GUIContent.none, GUILayout.MinWidth(140f));

                    var condition = (UnitTransitionCondition)conditionProp.enumValueIndex;
                    string valueLabel = ValueLabel(condition);
                    if (!string.IsNullOrEmpty(valueLabel))
                    {
                        EditorGUILayout.LabelField(valueLabel, EditorStyles.miniLabel, GUILayout.Width(70f));
                        EditorGUILayout.PropertyField(transitionProp.FindPropertyRelative("value"),
                            GUIContent.none, GUILayout.Width(52f));
                    }

                    var invertProp = transitionProp.FindPropertyRelative("invert");
                    invertProp.boolValue = GUILayout.Toggle(invertProp.boolValue,
                        new GUIContent("反轉", "把條件反過來，例如「在地面」+ 反轉 =「不在地面」。"),
                        EditorStyles.miniButton, GUILayout.Width(38f));

                    int capturedState = stateIndex;
                    int capturedIndex = i;
                    var list = unit.states[stateIndex].transitions;

                    using (new EditorGUI.DisabledScope(capturedIndex == 0))
                        if (GUILayout.Button(new GUIContent("↑", "往上移（提高優先順序）"), GUILayout.Width(22f)))
                            StructuralEdit("調整轉場順序", () => Swap(unit.states[capturedState].transitions, capturedIndex, capturedIndex - 1));

                    using (new EditorGUI.DisabledScope(capturedIndex >= list.Count - 1))
                        if (GUILayout.Button(new GUIContent("↓", "往下移（降低優先順序）"), GUILayout.Width(22f)))
                            StructuralEdit("調整轉場順序", () => Swap(unit.states[capturedState].transitions, capturedIndex, capturedIndex + 1));

                    if (GUILayout.Button(new GUIContent("✕", "刪掉這條轉場"), GUILayout.Width(22f)))
                        StructuralEdit("刪除轉場", () => unit.states[capturedState].transitions.RemoveAt(capturedIndex));
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("→ 切換到", GUILayout.Width(60f));
                    NameProperty(transitionProp.FindPropertyRelative("targetStateName"), "", stateNames);
                }

                if ((UnitTransitionCondition)conditionProp.enumValueIndex == UnitTransitionCondition.AbilityReady)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField("檢查能力", GUILayout.Width(60f));
                        NameProperty(transitionProp.FindPropertyRelative("abilityName"), "", AbilityNames());
                    }
                    EditorGUILayout.LabelField("（留空 = 任何一招可用即成立）", EditorStyles.miniLabel);
                }
            }
        }
    }

    private static string ValueLabel(UnitTransitionCondition condition)
    {
        switch (condition)
        {
            case UnitTransitionCondition.TimeInState: return "秒數";
            case UnitTransitionCondition.TargetCloserThan:
            case UnitTransitionCondition.TargetFartherThan:
            case UnitTransitionCondition.LeaderFartherThan: return "距離";
            case UnitTransitionCondition.HpBelowPercent:
            case UnitTransitionCondition.HpAbovePercent: return "生命 %";
            case UnitTransitionCondition.RandomChance: return "每秒 %";
            default: return string.Empty;
        }
    }

    private static string BehaviourLabel(UnitStateBehaviour behaviour)
    {
        switch (behaviour)
        {
            case UnitStateBehaviour.Idle: return "待機";
            case UnitStateBehaviour.Patrol: return "巡邏";
            case UnitStateBehaviour.Chase: return "追擊";
            case UnitStateBehaviour.Flee: return "逃跑";
            case UnitStateBehaviour.KeepDistance: return "保持距離";
            case UnitStateBehaviour.FollowLeader: return "跟隨隊長";
            case UnitStateBehaviour.UseAbility: return "施放能力";
            case UnitStateBehaviour.Hurt: return "受擊";
            case UnitStateBehaviour.Dead: return "死亡";
            case UnitStateBehaviour.Intro: return "演出";
            default: return behaviour.ToString();
        }
    }

    #endregion

    #region 分頁：能力

    private void DrawAbilitiesTab()
    {
        EditorGUILayout.HelpBox(
            "一招 = 前搖（讀招時間）→ 判定（真的打到人）→ 後搖（玩家的反擊空檔）。\n" +
            "下面的時間軸與範圍示意圖會即時反映參數，可以先把節奏調出來，之後再換上真正的動畫。",
            MessageType.Info);

        if (GUILayout.Button(new GUIContent("＋ 新增能力", "加一招新的招式。")))
        {
            StructuralEdit("新增能力", () => unit.abilities.Add(new UnitAbilityDefinition
            {
                abilityName = "Ability " + (unit.abilities.Count + 1),
            }));
        }

        var abilitiesProp = serialized.FindProperty("abilities");
        if (abilitiesProp.arraySize == 0)
        {
            EditorGUILayout.HelpBox("這隻生物還沒有任何招式（只會移動與被打）。", MessageType.None);
            return;
        }

        for (int i = 0; i < abilitiesProp.arraySize; i++)
            DrawAbility(abilitiesProp.GetArrayElementAtIndex(i), i);
    }

    private void DrawAbility(SerializedProperty abilityProp, int index)
    {
        var nameProp = abilityProp.FindPropertyRelative("abilityName");
        var kindProp = abilityProp.FindPropertyRelative("kind");
        var ability = index < unit.abilities.Count ? unit.abilities[index] : null;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                abilityProp.isExpanded = EditorGUILayout.Foldout(abilityProp.isExpanded,
                    nameProp.stringValue + "  —  " + KindLabel((UnitAbilityKind)kindProp.enumValueIndex), true);

                GUILayout.FlexibleSpace();
                DrawReorderButtons("abilities", index, unit.abilities.Count, () => unit.abilities, "能力");
            }

            if (!abilityProp.isExpanded) return;

            EditorGUILayout.PropertyField(nameProp, new GUIContent("能力名稱", nameProp.tooltip));
            EditorGUILayout.PropertyField(kindProp, new GUIContent("類型", kindProp.tooltip));

            var kind = (UnitAbilityKind)kindProp.enumValueIndex;

            var availabilityProp = abilityProp.FindPropertyRelative("availability");
            EditorGUILayout.PropertyField(availabilityProp, new GUIContent("可用性", availabilityProp.tooltip));
            if (availabilityProp.enumValueIndex == (int)AbilityAvailability.LockedUntilCondition)
                Property(abilityProp, "unlockConditionId", "解鎖條件代號");

            Header("AI 使用條件");
            Property(abilityProp, "minRange", "最小使用距離");
            Property(abilityProp, "maxRange", "最大使用距離");
            Property(abilityProp, "verticalRange", "垂直可用範圍");
            Property(abilityProp, "cooldown", "冷卻秒數");
            Property(abilityProp, "initialCooldown", "初始冷卻");
            Property(abilityProp, "requireGrounded", "需要站在地面");
            Property(abilityProp, "requireLineOfSight", "需要視線");
            Property(abilityProp, "weight", "隨機挑招權重");

            if (ability != null) DrawRangePreview(ability);

            Header("節奏：前搖 → 判定 → 後搖");
            DrawAbilityPhase(abilityProp.FindPropertyRelative("windup"), "① 前搖（預備動作）");
            DrawAbilityPhase(abilityProp.FindPropertyRelative("active"), "② 判定（招式生效）");
            DrawAbilityPhase(abilityProp.FindPropertyRelative("recover"), "③ 後搖（收招硬直）");
            Property(abilityProp, "faceTargetOnStart", "出招瞬間轉向目標");
            Property(abilityProp, "lockFacingDuringAbility", "施放期間鎖住面向");
            Property(abilityProp, "interruptible", "可被打斷");

            if (ability != null) DrawAbilityTimeline(ability);

            var dealsDamageProp = abilityProp.FindPropertyRelative("dealsDamage");
            Header("傷害判定");
            EditorGUILayout.PropertyField(dealsDamageProp, new GUIContent("會開傷害判定", dealsDamageProp.tooltip));

            if (dealsDamageProp.boolValue)
            {
                Property(abilityProp, "hitboxShape", "判定形狀");
                Property(abilityProp, "hitboxSize", "判定大小");
                Property(abilityProp, "hitboxOffset", "判定位置（前 / 上）");
                Property(abilityProp, "hitDelay", "判定延遲");
                Property(abilityProp, "hitDuration", "判定持續");
                Property(abilityProp, "damage", "傷害");
                Property(abilityProp, "knockbackSpeed", "擊退水平速度");
                Property(abilityProp, "knockbackUpSpeed", "擊退向上速度");

                var multiHitProp = abilityProp.FindPropertyRelative("multiHit");
                EditorGUILayout.PropertyField(multiHitProp, new GUIContent("可重複命中", multiHitProp.tooltip));
                if (multiHitProp.boolValue) Property(abilityProp, "multiHitInterval", "重複命中間隔");
            }

            if (kind == UnitAbilityKind.Projectile)
            {
                Header("投射物");
                Property(abilityProp, "projectilePrefab", "投射物 Prefab");
                Property(abilityProp, "projectileSpawnOffset", "生成位置（前 / 上）");
                Property(abilityProp, "projectileSpeed", "水平速度");
                Property(abilityProp, "projectileUpSpeed", "向上初速");
                Property(abilityProp, "projectileCount", "發射數量");
                Property(abilityProp, "projectileSpreadAngle", "散射角度");
                Property(abilityProp, "projectileInterval", "連發間隔");
                Property(abilityProp, "aimAtTarget", "瞄準目標");
            }

            if (kind == UnitAbilityKind.Summon)
            {
                Header("召喚");
                Property(abilityProp, "summonPrefab", "召喚 Prefab");
                Property(abilityProp, "summonCount", "召喚數量");
                Property(abilityProp, "summonOffset", "召喚位置（前 / 上）");
                Property(abilityProp, "summonSpread", "散開間距");
            }

            if (kind == UnitAbilityKind.SelfBuff)
            {
                Header("自我增益");
                Property(abilityProp, "buffDuration", "持續秒數");
                Property(abilityProp, "buffMoveMultiplier", "移動速度倍率");
                Property(abilityProp, "buffDamageMultiplier", "傷害倍率");
            }

            if (kind == UnitAbilityKind.Heal)
            {
                Header("治療");
                Property(abilityProp, "healAmount", "回復量");
            }

            Header("表現");
            Property(abilityProp, "effectPrefab", "判定特效 Prefab");
        }
    }

    private void DrawAbilityPhase(SerializedProperty phaseProp, string title)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            NameProperty(phaseProp.FindPropertyRelative("clipName"), "動畫", ClipNames());

            var sourceProp = phaseProp.FindPropertyRelative("durationSource");
            EditorGUILayout.PropertyField(sourceProp, new GUIContent("長度來源", sourceProp.tooltip));

            Property(phaseProp, "duration", "秒數");

            var moveProp = phaseProp.FindPropertyRelative("move");
            EditorGUILayout.PropertyField(moveProp, new GUIContent("移動方式", moveProp.tooltip));

            var move = (UnitMoveIntent)moveProp.enumValueIndex;
            if (move != UnitMoveIntent.Hold && move != UnitMoveIntent.Keep)
                Property(phaseProp, "moveSpeed", "移動速度");

            if (move == UnitMoveIntent.LeapTowardTarget)
                Property(phaseProp, "leapUpSpeed", "跳撲向上初速");
        }
    }

    /// <summary>招式時間軸：三段的長度比例與判定時間窗的位置，一眼看出前搖夠不夠長。</summary>
    private void DrawAbilityTimeline(UnitAbilityDefinition ability)
    {
        float windup = ability.windup != null ? ability.windup.ResolveDuration(unit.GetClipDuration(ability.windup.clipName)) : 0f;
        float active = ability.active != null ? ability.active.ResolveDuration(unit.GetClipDuration(ability.active.clipName)) : 0f;
        float recover = ability.recover != null ? ability.recover.ResolveDuration(unit.GetClipDuration(ability.recover.clipName)) : 0f;

        if (ability.dealsDamage) active = Mathf.Max(active, ability.hitDelay + ability.hitDuration);

        float total = windup + active + recover;
        if (total <= 0.0001f)
        {
            EditorGUILayout.LabelField("（三段長度都是 0，這招會瞬間結束）", EditorStyles.miniLabel);
            return;
        }

        Rect area = GUILayoutUtility.GetRect(10f, 46f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(area, new Color(0.16f, 0.17f, 0.19f));

        float x = area.x + 4f;
        float width = area.width - 8f;
        float barY = area.y + 6f;
        const float barHeight = 20f;

        float windupWidth = width * (windup / total);
        float activeWidth = width * (active / total);
        float recoverWidth = width * (recover / total);

        var windupRect = new Rect(x, barY, windupWidth, barHeight);
        var activeRect = new Rect(x + windupWidth, barY, activeWidth, barHeight);
        var recoverRect = new Rect(x + windupWidth + activeWidth, barY, recoverWidth, barHeight);

        EditorGUI.DrawRect(windupRect, new Color(0.85f, 0.7f, 0.25f, 0.85f));
        EditorGUI.DrawRect(activeRect, new Color(0.35f, 0.6f, 0.9f, 0.85f));
        EditorGUI.DrawRect(recoverRect, new Color(0.5f, 0.5f, 0.55f, 0.85f));

        // 判定時間窗（畫在判定段裡面）
        if (ability.dealsDamage && active > 0.0001f)
        {
            float hitStart = activeRect.x + activeWidth * (ability.hitDelay / active);
            float hitWidth = activeWidth * (ability.hitDuration / active);
            EditorGUI.DrawRect(new Rect(hitStart, barY, Mathf.Max(hitWidth, 2f), barHeight),
                new Color(1f, 0.3f, 0.25f, 0.9f));
        }

        var labelRect = new Rect(x, barY + barHeight + 2f, width, 16f);
        GUI.Label(labelRect,
            "前搖 " + windup.ToString("0.00") + "s ｜ 判定 " + active.ToString("0.00") + "s" +
            (ability.dealsDamage ? "（紅 = 傷害判定 " + ability.hitDuration.ToString("0.00") + "s）" : "") +
            " ｜ 後搖 " + recover.ToString("0.00") + "s ｜ 全長 " + total.ToString("0.00") + "s",
            EditorStyles.miniLabel);
    }

    /// <summary>範圍示意圖：偵測距離、這招的可用距離帶、判定框的實際涵蓋範圍。</summary>
    private void DrawRangePreview(UnitAbilityDefinition ability)
    {
        Rect area = GUILayoutUtility.GetRect(10f, 74f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(area, new Color(0.16f, 0.17f, 0.19f));

        float maxRange = Mathf.Max(unit.detectRange, ability.maxRange, 1f) * 1.1f;
        float centerX = area.x + 20f;                       // 生物站在左邊，往右看
        float scale = (area.width - 30f) / maxRange;
        float baseY = area.y + 50f;

        DrawRuler(area, centerX, scale, baseY, oneSided: true);

        // 偵測距離
        EditorGUI.DrawRect(new Rect(centerX, baseY - 34f, unit.detectRange * scale, 8f),
            new Color(0.3f, 0.8f, 1f, 0.5f));
        GUI.Label(new Rect(centerX + 4f, baseY - 36f, 200f, 14f),
            "偵測 " + unit.detectRange.ToString("0.#"), EditorStyles.miniLabel);

        // 這招的可用距離帶
        float usableX = centerX + ability.minRange * scale;
        float usableWidth = Mathf.Max((ability.maxRange - ability.minRange) * scale, 2f);
        EditorGUI.DrawRect(new Rect(usableX, baseY - 22f, usableWidth, 8f), new Color(1f, 0.6f, 0.2f, 0.85f));
        GUI.Label(new Rect(usableX + 4f, baseY - 24f, 260f, 14f),
            "可用 " + ability.minRange.ToString("0.#") + " ~ " + ability.maxRange.ToString("0.#"),
            EditorStyles.miniLabel);

        // 判定框實際涵蓋的水平範圍
        if (ability.dealsDamage)
        {
            float half = ability.hitboxShape == UnitHitboxShape.Circle
                ? ability.hitboxSize.x
                : ability.hitboxSize.x * 0.5f;

            float near = Mathf.Max(ability.hitboxOffset.x - half, 0f);
            float far = ability.hitboxOffset.x + half;

            EditorGUI.DrawRect(new Rect(centerX + near * scale, baseY - 10f,
                Mathf.Max((far - near) * scale, 2f), 8f), new Color(1f, 0.3f, 0.25f, 0.9f));
            GUI.Label(new Rect(centerX + near * scale + 4f, baseY - 12f, 260f, 14f),
                "判定 " + near.ToString("0.##") + " ~ " + far.ToString("0.##"), EditorStyles.miniLabel);

            if (far < ability.minRange)
                EditorGUI.DrawRect(new Rect(area.x, area.yMax - 3f, area.width, 3f), new Color(1f, 0.3f, 0.2f));
        }

        EditorGUI.DrawRect(new Rect(centerX - 3f, baseY - 6f, 6f, 12f), new Color(1f, 0.85f, 0.3f));
    }

    private static void DrawRuler(Rect area, float centerX, float scale, float baseY, bool oneSided = false)
    {
        var lineColor = new Color(1f, 1f, 1f, 0.12f);
        EditorGUI.DrawRect(new Rect(area.x + 4f, baseY, area.width - 8f, 1f), lineColor);

        for (int i = 1; i <= 40; i++)
        {
            float offset = i * scale;
            if (offset > area.width) break;

            float height = i % 5 == 0 ? 8f : 4f;
            if (centerX + offset < area.xMax - 2f)
                EditorGUI.DrawRect(new Rect(centerX + offset, baseY, 1f, height), lineColor);

            if (!oneSided && centerX - offset > area.x + 2f)
                EditorGUI.DrawRect(new Rect(centerX - offset, baseY, 1f, height), lineColor);
        }
    }

    private static void DrawSpan(float centerX, float y, float halfWidth, Color color, string label)
    {
        EditorGUI.DrawRect(new Rect(centerX - halfWidth, y, halfWidth * 2f, 8f), color);
        GUI.Label(new Rect(centerX + 4f, y - 2f, 200f, 14f), label, EditorStyles.miniLabel);
    }

    private static string KindLabel(UnitAbilityKind kind)
    {
        switch (kind)
        {
            case UnitAbilityKind.MeleeStrike: return "近身攻擊";
            case UnitAbilityKind.Projectile: return "遠程投射";
            case UnitAbilityKind.Dash: return "衝刺撞擊";
            case UnitAbilityKind.LeapAttack: return "跳撲";
            case UnitAbilityKind.AreaBurst: return "範圍爆發";
            case UnitAbilityKind.Summon: return "召喚";
            case UnitAbilityKind.SelfBuff: return "自我增益";
            case UnitAbilityKind.Heal: return "治療";
            default: return kind.ToString();
        }
    }

    #endregion

    #region 分頁：Boss 階段

    private void DrawPhasesTab()
    {
        var useProp = serialized.FindProperty("usePhases");
        EditorGUILayout.PropertyField(useProp, new GUIContent("啟用階段系統", useProp.tooltip));

        if (!useProp.boolValue)
        {
            EditorGUILayout.HelpBox(
                "沒有啟用階段系統：這隻生物永遠用同一組招式與強度。\n" +
                "Boss / 多形態生物請勾選上面的開關，就能依生命值、時間或出招次數切換招式表與倍率。",
                MessageType.Info);
            return;
        }

        EditorGUILayout.HelpBox(
            "階段由上到下依序檢查觸發條件，成立就切過去（不會往回退）。\n" +
            "第一階段的觸發條件建議設成一開始就成立（例如生命低於 101%）。",
            MessageType.Info);

        if (GUILayout.Button(new GUIContent("＋ 新增階段", "在最後面加一個階段。")))
        {
            StructuralEdit("新增階段", () => unit.phases.Add(new UnitPhaseDefinition
            {
                phaseName = "第 " + (unit.phases.Count + 1) + " 階段",
                abilityNames = new List<string>(),
            }));
        }

        var phasesProp = serialized.FindProperty("phases");
        for (int i = 0; i < phasesProp.arraySize; i++)
            DrawPhase(phasesProp.GetArrayElementAtIndex(i), i);
    }

    private void DrawPhase(SerializedProperty phaseProp, int index)
    {
        var nameProp = phaseProp.FindPropertyRelative("phaseName");
        var phase = index < unit.phases.Count ? unit.phases[index] : null;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                phaseProp.isExpanded = EditorGUILayout.Foldout(phaseProp.isExpanded,
                    nameProp.stringValue + (phase != null ? "  —  " + phase.DescribeTrigger() : ""), true);

                GUILayout.FlexibleSpace();
                DrawReorderButtons("phases", index, unit.phases.Count, () => unit.phases, "階段");
            }

            if (!phaseProp.isExpanded) return;

            EditorGUILayout.PropertyField(nameProp, new GUIContent("階段名稱", nameProp.tooltip));
            Property(phaseProp, "trigger", "觸發條件");
            Property(phaseProp, "triggerValue", "觸發數值");

            Header("進場演出");
            NameProperty(phaseProp.FindPropertyRelative("enterStateName"), "進場狀態", StateNames());
            Property(phaseProp, "invulnerableWhileEntering", "演出期間無敵");
            Property(phaseProp, "healOnEnter", "進場回血");
            Property(phaseProp, "enterEffectPrefab", "進場特效 Prefab");

            Header("招式表");
            DrawPhaseAbilityToggles(index);
            Property(phaseProp, "patternOrder", "出招順序");

            Header("強度倍率");
            Property(phaseProp, "moveSpeedMultiplier", "移動速度倍率");
            Property(phaseProp, "damageMultiplier", "傷害倍率");
            Property(phaseProp, "cooldownMultiplier", "冷卻倍率");
            Property(phaseProp, "staggerMultiplier", "受擊硬直倍率");
        }
    }

    /// <summary>用勾選清單決定這個階段能用哪幾招（比手動輸入名稱不容易打錯）。</summary>
    private void DrawPhaseAbilityToggles(int phaseIndex)
    {
        if (unit.abilities == null || unit.abilities.Count == 0)
        {
            EditorGUILayout.LabelField("（這隻生物還沒有任何招式）", EditorStyles.miniLabel);
            return;
        }

        var phase = unit.phases[phaseIndex];
        if (phase.abilityNames == null) phase.abilityNames = new List<string>();

        EditorGUILayout.LabelField("勾選這個階段可以用的招（全部不勾 = 可用全部）", EditorStyles.miniLabel);

        foreach (var ability in unit.abilities)
        {
            if (ability == null || string.IsNullOrEmpty(ability.abilityName)) continue;

            bool on = phase.abilityNames.Contains(ability.abilityName);
            bool next = EditorGUILayout.ToggleLeft(
                new GUIContent("  " + ability.abilityName + "（" + KindLabel(ability.kind) + "，權重 " +
                               ability.weight.ToString("0.#") + "）",
                    "隨機出招時的機率由能力自己的權重決定。"),
                on);

            if (next == on) continue;

            string capturedName = ability.abilityName;
            int capturedPhase = phaseIndex;
            bool capturedNext = next;

            StructuralEdit("調整階段招式表", () =>
            {
                var list = unit.phases[capturedPhase].abilityNames;
                if (capturedNext) list.Add(capturedName);
                else list.Remove(capturedName);
            });
        }
    }

    #endregion

    #region 分頁：產出與檢查

    private void DrawOutputTab()
    {
        Section("檢查");

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("重新檢查設定表", "找出名稱打錯、指到不存在的狀態 / 能力等問題。"),
                GUILayout.Height(24f)))
            {
                serialized.ApplyModifiedProperties();
                cachedProblems = unit.Validate();
                serialized.Update();
            }

            EditorGUILayout.LabelField(
                "狀態 " + (unit.states != null ? unit.states.Count : 0) +
                " ｜ 招式 " + (unit.abilities != null ? unit.abilities.Count : 0) +
                " ｜ 動畫 " + (unit.animationClips != null ? unit.animationClips.Count : 0) +
                " ｜ 階段 " + (unit.usePhases && unit.phases != null ? unit.phases.Count : 0),
                EditorStyles.miniLabel);
        }

        if (cachedProblems == null)
        {
            EditorGUILayout.LabelField("（尚未檢查）", EditorStyles.miniLabel);
        }
        else if (cachedProblems.Count == 0)
        {
            EditorGUILayout.HelpBox("沒有發現問題，可以產生 Prefab 了。", MessageType.Info);
        }
        else
        {
            foreach (string problem in cachedProblems)
                EditorGUILayout.HelpBox(problem,
                    problem.StartsWith("錯誤") ? MessageType.Error : MessageType.Warning);
        }

        Section("產出");
        string prefabPath = UnitPrefabBuilder.DefaultPrefabPath(unit);
        EditorGUILayout.LabelField("設定表", AssetDatabase.GetAssetPath(unit), EditorStyles.miniLabel);
        EditorGUILayout.LabelField("Prefab", prefabPath, EditorStyles.miniLabel);

        var existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        EditorGUILayout.LabelField("狀態", existingPrefab != null ? "已存在（會就地更新，GUID 不變）" : "尚未產生",
            EditorStyles.miniLabel);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(existingPrefab != null ? "更新 Prefab" : "產生 Prefab", GUILayout.Height(28f)))
            {
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(unit);
                AssetDatabase.SaveAssets();

                var prefab = UnitPrefabBuilder.BuildOrUpdate(unit, prefabPath);
                serialized.Update();

                if (prefab != null)
                {
                    Selection.activeObject = prefab;
                    EditorUtility.DisplayDialog("生物編輯器",
                        "已產出：\n" + prefabPath + "\n\n" +
                        "根物件原點 = 腳底，直接拖進場景對齊地面即可。\n" +
                        (unit.HasAnyFrames() ? "" : "目前還是佔位方塊外觀，填入序列圖後再更新一次 Prefab 就會換成真正的圖。"),
                        "OK");
                }
            }

            using (new EditorGUI.DisabledScope(existingPrefab == null))
            {
                if (GUILayout.Button("放進目前場景", GUILayout.Height(28f)))
                    UnitPrefabBuilder.PlaceInScene(existingPrefab);
            }

            if (GUILayout.Button(new GUIContent("另存為新生物", "複製一份設定表，做同系列的變種怪很方便。"),
                GUILayout.Height(28f)))
            {
                DuplicateUnit();
            }
        }

        Section("放進場景後的注意事項");
        EditorGUILayout.LabelField(
            "・目標會自動尋找：敵方找玩家、玩家方（AI 隊友）找最近的敵方生物並以玩家為隊長。\n" +
            "・Prefab 的 groundLayer 已自動填入 Ground + OneWayPlatform；地形換 Layer 時記得同步。\n" +
            "・選取場景中的生物可以看到偵測範圍、招式範圍與判定框的 Gizmo。\n" +
            "・調參數不需要重新產生 Prefab，改設定表就會即時反映（Prefab 只負責外觀與組件綁定）。",
            EditorStyles.wordWrappedMiniLabel);
    }

    private void DuplicateUnit()
    {
        string sourcePath = AssetDatabase.GetAssetPath(unit);
        string newPath = AssetDatabase.GenerateUniqueAssetPath(sourcePath);

        if (!AssetDatabase.CopyAsset(sourcePath, newPath))
        {
            EditorUtility.DisplayDialog("生物編輯器", "複製失敗：" + sourcePath, "OK");
            return;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var copy = AssetDatabase.LoadAssetAtPath<UnitDefinition>(newPath);
        if (copy != null)
        {
            copy.displayName = unit.displayName + " 複製";
            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssets();
        }

        RefreshUnitList();
        Select(copy);
        Debug.Log("[UnitEditorWindow] 已複製成新的生物設定表：" + newPath);
    }

    #endregion

    #region GUI 小工具

    private void Section(string title)
    {
        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField(title, headerStyle);
        var line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(line, new Color(1f, 1f, 1f, 0.12f));
        EditorGUILayout.Space(2f);
    }

    private static void Header(string title)
    {
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
    }

    /// <summary>畫設定表最上層的一個欄位（標籤用中文，tooltip 沿用資料類別上的 [Tooltip]）。</summary>
    private void Field(string propertyName, string label)
    {
        var prop = serialized.FindProperty(propertyName);
        if (prop == null)
        {
            EditorGUILayout.LabelField(label, "（找不到欄位 " + propertyName + "）");
            return;
        }

        EditorGUILayout.PropertyField(prop, new GUIContent(label, prop.tooltip), true);
    }

    /// <summary>畫巢狀資料（狀態 / 能力 / 階段）裡的一個欄位。</summary>
    private static void Property(SerializedProperty parent, string relativeName, string label)
    {
        var prop = parent.FindPropertyRelative(relativeName);
        if (prop == null) return;

        EditorGUILayout.PropertyField(prop, new GUIContent(label, prop.tooltip), true);
    }

    /// <summary>名稱欄位：可直接打字，也可以從右邊的小箭頭挑既有名稱（避免打錯字）。</summary>
    private void NameProperty(string propertyName, string label, string[] options)
    {
        NameProperty(serialized.FindProperty(propertyName), label, options);
    }

    private static void NameProperty(SerializedProperty prop, string label, string[] options)
    {
        if (prop == null) return;

        using (new EditorGUILayout.HorizontalScope())
        {
            if (string.IsNullOrEmpty(label))
                prop.stringValue = EditorGUILayout.TextField(prop.stringValue);
            else
                prop.stringValue = EditorGUILayout.TextField(new GUIContent(label, prop.tooltip), prop.stringValue);

            using (new EditorGUI.DisabledScope(options == null || options.Length == 0))
            {
                int picked = EditorGUILayout.Popup(-1, options ?? new string[0], GUILayout.Width(20f));
                if (picked >= 0 && options != null && picked < options.Length) prop.stringValue = options[picked];
            }
        }
    }

    private string[] StateNames()
    {
        if (unit.states == null) return new string[0];

        var names = new List<string>();
        foreach (var state in unit.states)
            if (state != null && !string.IsNullOrEmpty(state.stateName)) names.Add(state.stateName);

        return names.ToArray();
    }

    private string[] AbilityNames()
    {
        if (unit.abilities == null) return new string[0];

        var names = new List<string>();
        foreach (var ability in unit.abilities)
            if (ability != null && !string.IsNullOrEmpty(ability.abilityName)) names.Add(ability.abilityName);

        return names.ToArray();
    }

    private string[] ClipNames()
    {
        if (unit.animationClips == null) return new string[0];

        var names = new List<string>();
        foreach (var clip in unit.animationClips)
            if (clip != null && !string.IsNullOrEmpty(clip.clipName)) names.Add(clip.clipName);

        return names.ToArray();
    }

    private static GUIContent[] ToContents(string[] raw)
    {
        var contents = new GUIContent[raw.Length];
        for (int i = 0; i < raw.Length; i++) contents[i] = new GUIContent(raw[i]);
        return contents;
    }

    /// <summary>上移 / 下移 / 刪除按鈕（清單的結構性操作統一走 StructuralEdit，支援 Undo）。</summary>
    private void DrawReorderButtons<T>(string listName, int index, int count, Func<List<T>> listGetter, string label)
    {
        using (new EditorGUI.DisabledScope(index == 0))
            if (GUILayout.Button(new GUIContent("↑", "往上移"), GUILayout.Width(22f)))
                StructuralEdit("調整" + label + "順序", () => Swap(listGetter(), index, index - 1));

        using (new EditorGUI.DisabledScope(index >= count - 1))
            if (GUILayout.Button(new GUIContent("↓", "往下移"), GUILayout.Width(22f)))
                StructuralEdit("調整" + label + "順序", () => Swap(listGetter(), index, index + 1));

        if (GUILayout.Button(new GUIContent("✕", "刪除這個" + label), GUILayout.Width(22f)))
        {
            if (EditorUtility.DisplayDialog("刪除" + label, "確定要刪掉這個" + label + "嗎？", "刪除", "取消"))
                StructuralEdit("刪除" + label, () => listGetter().RemoveAt(index));
        }
    }

    private static void Swap<T>(List<T> list, int a, int b)
    {
        if (list == null || a < 0 || b < 0 || a >= list.Count || b >= list.Count) return;

        (list[a], list[b]) = (list[b], list[a]);
    }

    /// <summary>
    /// 會改變清單長度 / 順序的操作（新增 / 刪除 / 排序）：排進佇列，等這一幀的 GUI 畫完再執行。
    /// 這樣同一幀的版面不會突然變長變短（避免 Unity 的 Layout 錯誤），也不需要中斷 GUI。
    /// </summary>
    private void StructuralEdit(string undoLabel, Action action)
    {
        pendingEditLabel = undoLabel;
        pendingEdit = action;
        Repaint();
    }

    /// <summary>執行佇列中的結構性變更（在 OnGUI 全部畫完後呼叫），並保留 Undo。</summary>
    private void ProcessPendingEdit()
    {
        if (pendingEdit == null || unit == null || serialized == null) return;

        var action = pendingEdit;
        pendingEdit = null;

        serialized.ApplyModifiedProperties();
        Undo.RecordObject(unit, pendingEditLabel);

        action();

        EditorUtility.SetDirty(unit);
        serialized.Update();
        cachedProblems = null;
        Repaint();
    }

    /// <summary>把來源（精靈圖 / 資料夾 / 單張 Sprite）的所有子精靈排序後寫進指定動畫。</summary>
    private void FillClipFrames(int clipIndex, UnityEngine.Object source)
    {
        if (clipIndex < 0 || clipIndex >= unit.animationClips.Count) return;

        Sprite[] sprites = LoadSprites(source, out string error);
        if (sprites == null || sprites.Length == 0)
        {
            Debug.LogWarning("[UnitEditorWindow] " + error);
            EditorUtility.DisplayDialog("生物編輯器", error, "OK");
            return;
        }

        var clip = unit.animationClips[clipIndex];
        clip.frames = sprites;
        Debug.Log("[UnitEditorWindow] 已填入「" + clip.clipName + "」" + sprites.Length + " 格。");
    }

    /// <summary>
    /// 讀取來源物件裡的所有 Sprite：
    ///   - 精靈圖（Texture2D）→ 圖集內的所有子精靈（Multiple 模式）或該張單圖。
    ///   - 資料夾 → 資料夾內（含子資料夾）的所有 Sprite。
    ///   - 單張 Sprite → 只有它自己。
    /// 一律依檔名尾端的數字自然排序（Bird_2 會排在 Bird_10 前面）。
    /// </summary>
    private static Sprite[] LoadSprites(UnityEngine.Object source, out string error)
    {
        error = string.Empty;
        if (source == null)
        {
            error = "沒有指定來源。";
            return null;
        }

        string path = AssetDatabase.GetAssetPath(source);
        if (string.IsNullOrEmpty(path))
        {
            error = "來源不是專案內的資產，無法讀取。";
            return null;
        }

        var result = new List<Sprite>();

        if (AssetDatabase.IsValidFolder(path))
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Sprite", new[] { path }))
                CollectSpritesAtPath(AssetDatabase.GUIDToAssetPath(guid), result);

            if (result.Count == 0)
            {
                error = "資料夾內沒有任何 Sprite：" + path + "\n請確認圖片的 Texture Type 已設為 Sprite (2D and UI)。";
                return null;
            }
        }
        else if (source is Sprite sprite)
        {
            result.Add(sprite);
        }
        else
        {
            CollectSpritesAtPath(path, result);

            if (result.Count == 0)
            {
                error = "這張圖沒有任何 Sprite：" + path + "\n" +
                        "請確認 Texture Type 是 Sprite (2D and UI)；\n" +
                        "如果是一整排的序列圖，請先用 Sprite Editor 切成多張（Sprite Mode = Multiple）。";
                return null;
            }
        }

        result.Sort(CompareSpriteNames);
        return result.ToArray();
    }

    private static void CollectSpritesAtPath(string path, List<Sprite> result)
    {
        bool foundSub = false;
        foreach (var obj in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
        {
            if (obj is Sprite sub)
            {
                result.Add(sub);
                foundSub = true;
            }
        }
        if (foundSub) return;

        var single = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (single != null) result.Add(single);
    }

    /// <summary>依檔名尾端數字自然排序；沒有數字時退回一般字母排序。</summary>
    private static int CompareSpriteNames(Sprite a, Sprite b)
    {
        if (a == null || b == null) return 0;

        int na = TrailingNumber(a.name);
        int nb = TrailingNumber(b.name);
        if (na >= 0 && nb >= 0)
        {
            string pa = a.name.Substring(0, a.name.Length - na.ToString().Length);
            string pb = b.name.Substring(0, b.name.Length - nb.ToString().Length);
            int prefixCompare = string.Compare(pa, pb, StringComparison.OrdinalIgnoreCase);
            if (prefixCompare != 0) return prefixCompare;
            return na.CompareTo(nb);
        }

        return string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
    }

    private static int TrailingNumber(string name)
    {
        if (string.IsNullOrEmpty(name)) return -1;

        int end = name.Length;
        int start = end;
        while (start > 0 && char.IsDigit(name[start - 1])) start--;
        if (start == end) return -1;

        return int.TryParse(name.Substring(start, end - start), out int value) ? value : -1;
    }

    #endregion
}
