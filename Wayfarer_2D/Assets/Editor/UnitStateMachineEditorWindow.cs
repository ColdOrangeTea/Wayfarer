using System;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 狀態機動畫編輯器：用一個視窗設定「一隻 unit 的狀態機」——
/// 增加 / 刪除 / 編輯狀態、為每個狀態指定要播的 AnimationClip，
/// 並把整份對應關係匯出成一份 <see cref="UnitStateAnimationSet"/> 紀錄檔（ScriptableObject）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   - 對一份「狀態動畫對應表 (UnitStateAnimationSet)」增刪編狀態（名稱 / 行為 / 對應 clip / loop / 速度）。
///   - 可從既有的生物設定表 (UnitDefinition) 一鍵匯入狀態機的狀態，並自動配對已烘焙的 .anim。
///   - 內建「由序列圖產生 AnimationClip」：每個狀態可指定一張切片序列圖 / 一個 Sprite / 一個資料夾，
///     依檔名尾端數字排序後烘成一段 .anim 並自動指定給該狀態（整合自舊的 Aster 動畫 / 序列圖敵人動畫填入工具）。
///     輸出到 Assets/Animations/SideAction/&lt;名稱&gt;/&lt;名稱&gt;_&lt;狀態&gt;.anim。
///   - 匯出 / 就地更新對應表資產：預設放 Assets/Data/SideAction/StateAnimations/&lt;名稱&gt;.asset。
///   - 有了這份表，runtime 端（UnitStateAnimationBinder）直接讀它就知道每個狀態播哪段動畫，
///     不必再開 Prefab、手動在 Animator 上掛 clip。
///
/// 使用方式：Unity 選單 → Tools → SideAction → 狀態機動畫編輯器 (Unit State Machine + Animation)
///   1. 指定（或新建）一份對應表；
///   2. （選用）指定生物設定表 → 按「從生物設定表匯入狀態」把狀態機的狀態帶進來；
///   3. 為每個狀態拖上 AnimationClip、調 loop / 速度；
///   4. 按「儲存 (匯出對應表)」。
///
/// 可重複執行：一律就地更新同一份對應表資產（GUID 不變，Prefab / Binder 上的引用不會斷）；
///             絕不先刪除再重建。
/// </summary>
public class UnitStateMachineEditorWindow : EditorWindow
{
    private const string StateAnimDir = "Assets/Data/SideAction/StateAnimations";
    private const string AnimOutputRoot = "Assets/Animations/SideAction";

    private UnitStateAnimationSet set;
    private UnitDefinition sourceUnit;
    private Vector2 scroll;

    private static readonly Color RowTint = new Color(1f, 1f, 1f, 0.06f);

    // 「由序列圖產生 .anim」用的暫存（只存在視窗開著的期間；結構性變更時清空避免錯位）
    private readonly Dictionary<int, bool> genFoldout = new Dictionary<int, bool>();
    private readonly Dictionary<int, UnityEngine.Object> genSource = new Dictionary<int, UnityEngine.Object>();
    private readonly Dictionary<int, float> genFrameRate = new Dictionary<int, float>();

    [MenuItem("Tools/SideAction/狀態機動畫編輯器 (Unit State Machine + Animation)")]
    public static void Open()
    {
        var window = GetWindow<UnitStateMachineEditorWindow>(false, "狀態機動畫", true);
        window.minSize = new Vector2(560f, 460f);
        window.Show();
    }

    private void OnEnable()
    {
        // 預設帶入專案內既有的第一份對應表，省得每次手動拖
        if (set == null)
        {
            string[] guids = AssetDatabase.FindAssets("t:UnitStateAnimationSet");
            if (guids != null && guids.Length > 0)
                set = AssetDatabase.LoadAssetAtPath<UnitStateAnimationSet>(
                    AssetDatabase.GUIDToAssetPath(guids[0]));
        }
    }

    private void OnGUI()
    {
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("設定一隻 unit 的狀態機，並把「狀態 → 動作 clip」匯出成對應表", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "在這裡增刪編狀態、為每個狀態拖上 AnimationClip，再匯出成一份對應表 (UnitStateAnimationSet)。\n" +
            "有了這份表，runtime 端用 UnitStateAnimationBinder 直接讀取即可，不必再開 Prefab 手動掛 clip。",
            MessageType.Info);

        DrawTargetSection();

        if (set == null)
        {
            EditorGUILayout.HelpBox(
                "還沒有指定對應表。\n上面按「新建對應表」建立一份，或把既有的 UnitStateAnimationSet 拖進來。",
                MessageType.Warning);
            return;
        }

        DrawSourceSection();
        EditorGUILayout.Space(6f);
        DrawStateList();
        EditorGUILayout.Space(6f);
        DrawFooter();
        EditorGUILayout.Space(6f);
        DrawValidation();
    }

    #region 目標對應表

    private void DrawTargetSection()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            var next = (UnitStateAnimationSet)EditorGUILayout.ObjectField(
                new GUIContent("對應表", "要編輯 / 匯出的狀態動畫對應表 (UnitStateAnimationSet)。"),
                set, typeof(UnitStateAnimationSet), false);
            if (next != set) set = next;

            if (GUILayout.Button(new GUIContent("新建對應表", "在專案內建立一份新的對應表資產。"),
                    GUILayout.Width(96f)))
                CreateNewSet();
        }
    }

    private void CreateNewSet()
    {
        string defaultName = sourceUnit != null
            ? UnitPrefabBuilder.SanitizeFileName(sourceUnit.displayName) + "_StateAnim"
            : "UnitStateAnimationSet";

        SideActionSetupTool.EnsureFolder(StateAnimDir);
        string path = EditorUtility.SaveFilePanelInProject(
            "新建狀態動畫對應表", defaultName, "asset",
            "選擇對應表的存檔位置與檔名", StateAnimDir);

        if (string.IsNullOrEmpty(path)) return;

        var asset = ScriptableObject.CreateInstance<UnitStateAnimationSet>();
        if (sourceUnit != null)
        {
            asset.sourceUnit = sourceUnit;
            asset.ImportStatesFrom(sourceUnit);
            TryAutoPairClips(asset, sourceUnit);
        }

        AssetDatabase.CreateAsset(asset, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        set = asset;
        Selection.activeObject = asset;
        EditorGUIUtility.PingObject(asset);
    }

    #endregion

    #region 生物設定表匯入

    private void DrawSourceSection()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            set.displayName = EditorGUILayout.TextField(
                new GUIContent("顯示名稱", "這份對應表的名稱（除錯 / 另存新檔預設檔名用）。"), set.displayName);

            using (new EditorGUILayout.HorizontalScope())
            {
                sourceUnit = (UnitDefinition)EditorGUILayout.ObjectField(
                    new GUIContent("生物設定表（選用）", "指定後可從它的狀態機一鍵匯入狀態。"),
                    sourceUnit != null ? sourceUnit : set.sourceUnit, typeof(UnitDefinition), false);
                if (sourceUnit != null) set.sourceUnit = sourceUnit;

                using (new EditorGUI.DisabledScope(sourceUnit == null && set.sourceUnit == null))
                {
                    if (GUILayout.Button(new GUIContent("從生物設定表匯入狀態",
                            "把設定表狀態機裡的狀態帶進來（保留已配好的 clip），並自動配對已烘焙的 .anim。"),
                            GUILayout.Width(170f)))
                        ImportFromUnit();
                }
            }
        }
    }

    private void ImportFromUnit()
    {
        var unit = sourceUnit != null ? sourceUnit : set.sourceUnit;
        if (unit == null) return;

        Undo.RecordObject(set, "匯入狀態");
        int added = set.ImportStatesFrom(unit);
        int paired = TryAutoPairClips(set, unit);
        EditorUtility.SetDirty(set);

        EditorUtility.DisplayDialog("匯入完成",
            "從「" + unit.displayName + "」匯入狀態：\n" +
            "  新增狀態：" + added + " 個\n" +
            "  自動配對到已烘焙的 .anim：" + paired + " 段\n\n" +
            "沒配到的狀態請自行拖上 AnimationClip。", "好");
    }

    /// <summary>
    /// 嘗試把每個「還沒配 clip」的狀態，自動接上生物編輯器烘焙出來的 .anim
    /// （依狀態記下的原始動畫名稱，找 Assets/Animations/SideAction/&lt;生物&gt;/ 底下的檔案）。
    /// </summary>
    private static int TryAutoPairClips(UnitStateAnimationSet target, UnitDefinition unit)
    {
        if (target == null || target.entries == null || unit == null) return 0;

        int paired = 0;
        foreach (var entry in target.entries)
        {
            if (entry == null || entry.clip != null) continue;

            string clipName = !string.IsNullOrEmpty(entry.sourceClipName) ? entry.sourceClipName : entry.stateName;
            if (string.IsNullOrEmpty(clipName)) continue;

            string path = UnitAnimationBaker.ClipPath(unit, clipName);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null) continue;

            entry.clip = clip;
            paired++;
        }

        return paired;
    }

    #endregion

    #region 狀態清單

    private void DrawStateList()
    {
        EditorGUILayout.LabelField("狀態機（狀態 → 動畫 clip）", EditorStyles.boldLabel);

        if (set.entries == null) set.entries = new List<UnitStateAnimationEntry>();

        if (set.entries.Count == 0)
            EditorGUILayout.HelpBox("目前沒有任何狀態。按下方「＋ 新增狀態」，或從生物設定表匯入。", MessageType.None);

        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(180f));

        int removeIndex = -1;
        int moveUpIndex = -1;
        int moveDownIndex = -1;

        for (int i = 0; i < set.entries.Count; i++)
        {
            var entry = set.entries[i];
            if (entry == null) { set.entries[i] = entry = new UnitStateAnimationEntry(); }

            var rect = EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            if (i % 2 == 1) EditorGUI.DrawRect(rect, RowTint);

            // 第一行：色塊 / 名稱 / 行為 / 排序 / 刪除
            using (new EditorGUILayout.HorizontalScope())
            {
                entry.editorColor = EditorGUILayout.ColorField(GUIContent.none, entry.editorColor,
                    false, false, false, GUILayout.Width(18f));

                EditorGUI.BeginChangeCheck();
                string newName = EditorGUILayout.TextField(entry.stateName);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "改狀態名稱");
                    entry.stateName = newName;
                    EditorUtility.SetDirty(set);
                }

                EditorGUI.BeginChangeCheck();
                var newBehaviour = (UnitStateBehaviour)EditorGUILayout.EnumPopup(
                    entry.behaviour, GUILayout.Width(110f));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "改狀態行為");
                    entry.behaviour = newBehaviour;
                    EditorUtility.SetDirty(set);
                }

                using (new EditorGUI.DisabledScope(i == 0))
                    if (GUILayout.Button("▲", GUILayout.Width(24f))) moveUpIndex = i;
                using (new EditorGUI.DisabledScope(i == set.entries.Count - 1))
                    if (GUILayout.Button("▼", GUILayout.Width(24f))) moveDownIndex = i;
                if (GUILayout.Button("✕", GUILayout.Width(24f))) removeIndex = i;
            }

            // 第二行：clip / loop / speed
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("動畫", "這個狀態要播的 AnimationClip。"),
                    GUILayout.Width(34f));

                EditorGUI.BeginChangeCheck();
                var newClip = (AnimationClip)EditorGUILayout.ObjectField(
                    entry.clip, typeof(AnimationClip), false);
                bool clipChanged = EditorGUI.EndChangeCheck();

                EditorGUILayout.LabelField(new GUIContent("循環", "待機 / 走路 = 勾；攻擊 / 受擊 / 死亡 = 不勾。"),
                    GUILayout.Width(34f));
                EditorGUI.BeginChangeCheck();
                bool newLoop = EditorGUILayout.Toggle(entry.loop, GUILayout.Width(18f));

                EditorGUILayout.LabelField(new GUIContent("速度", "播放速度倍率（1 = 原速）。"),
                    GUILayout.Width(34f));
                float newSpeed = EditorGUILayout.FloatField(entry.speed, GUILayout.Width(50f));
                bool otherChanged = EditorGUI.EndChangeCheck();

                if (clipChanged || otherChanged)
                {
                    Undo.RecordObject(set, "改狀態動畫");
                    entry.clip = newClip;
                    entry.loop = newLoop;
                    entry.speed = Mathf.Max(newSpeed, 0.01f);
                    EditorUtility.SetDirty(set);
                }
            }

            // 提示：狀態沒配 clip
            if (entry.clip == null)
                EditorGUILayout.LabelField("　└ 尚未配動畫，遊戲中此狀態會維持前一段畫面。", EditorStyles.miniLabel);

            DrawGenerateFromSprites(i, entry);

            EditorGUILayout.EndVertical();
        }

        EditorGUILayout.EndScrollView();

        // 統一在迴圈外套用結構性變更（索引會變動 → 清掉序列圖暫存避免錯位）
        if (moveUpIndex > 0) { SwapEntries(moveUpIndex, moveUpIndex - 1); ClearGenCaches(); }
        if (moveDownIndex >= 0 && moveDownIndex < set.entries.Count - 1) { SwapEntries(moveDownIndex, moveDownIndex + 1); ClearGenCaches(); }
        if (removeIndex >= 0)
        {
            Undo.RecordObject(set, "刪除狀態");
            set.entries.RemoveAt(removeIndex);
            EditorUtility.SetDirty(set);
            ClearGenCaches();
        }

        if (GUILayout.Button("＋ 新增狀態"))
        {
            Undo.RecordObject(set, "新增狀態");
            set.entries.Add(new UnitStateAnimationEntry
            {
                stateName = "State" + (set.entries.Count + 1),
            });
            EditorUtility.SetDirty(set);
        }
    }

    private void ClearGenCaches()
    {
        genFoldout.Clear();
        genSource.Clear();
        genFrameRate.Clear();
    }

    private void SwapEntries(int a, int b)
    {
        Undo.RecordObject(set, "調整狀態順序");
        (set.entries[a], set.entries[b]) = (set.entries[b], set.entries[a]);
        EditorUtility.SetDirty(set);
    }

    #endregion

    #region 由序列圖產生 AnimationClip（併自「序列圖動畫填入 / Aster 動畫」等舊工具）

    /// <summary>
    /// 每個狀態底下可折疊的「由序列圖產生 .anim」小面板：
    /// 指定一張已切片的序列圖、一整排的 Sprite Sheet 或一個放滿分格圖的資料夾，
    /// 依檔名尾端數字排序後烘成一個 AnimationClip，並自動指定給這個狀態。
    /// </summary>
    private void DrawGenerateFromSprites(int index, UnitStateAnimationEntry entry)
    {
        bool open = genFoldout.TryGetValue(index, out bool o) && o;
        open = EditorGUILayout.Foldout(open, "由序列圖產生 .anim（選用）", true);
        genFoldout[index] = open;
        if (!open) return;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField(
                "來源可為：已切片的序列圖 / 一個 Sprite（單格）/ 一個放滿分格圖的資料夾。\n" +
                "依檔名尾端數字排序後烘成一段動畫，輸出到 " + AnimOutputDir() + "。",
                EditorStyles.wordWrappedMiniLabel);

            genSource.TryGetValue(index, out var source);
            var newSource = EditorGUILayout.ObjectField(
                new GUIContent("序列圖來源", "已切片的序列圖(Multiple) / 單一 Sprite / 資料夾。"),
                source, typeof(UnityEngine.Object), false);
            genSource[index] = newSource;

            if (!genFrameRate.TryGetValue(index, out float rate)) rate = 10f;
            rate = EditorGUILayout.FloatField(
                new GUIContent("幀率 (格/秒)", "播放速率。8~12 常見。"), rate);
            genFrameRate[index] = Mathf.Max(rate, 0.1f);

            using (new EditorGUI.DisabledScope(newSource == null || string.IsNullOrEmpty(entry.stateName)))
            {
                if (GUILayout.Button("產生 .anim 並指定給此狀態", GUILayout.Height(22f)))
                    GenerateClipForState(entry, newSource, genFrameRate[index]);
            }
        }
    }

    private void GenerateClipForState(UnitStateAnimationEntry entry, UnityEngine.Object source, float frameRate)
    {
        var frames = ResolveFramesFromSource(source, out string error);
        if (frames == null || frames.Length == 0)
        {
            EditorUtility.DisplayDialog("由序列圖產生動畫", error ?? "找不到任何 Sprite。", "OK");
            return;
        }

        string dir = AnimOutputDir();
        SideActionSetupTool.EnsureFolder(dir);
        string safeSet = UnitPrefabBuilder.SanitizeFileName(SetBaseName());
        string safeState = UnitPrefabBuilder.SanitizeFileName(entry.stateName);
        string path = dir + "/" + safeSet + "_" + safeState + ".anim";

        var clip = BakeSpriteClip(frames, path, frameRate, entry.loop);
        if (clip == null)
        {
            EditorUtility.DisplayDialog("由序列圖產生動畫", "烘焙失敗（每一格都是空的？）。", "OK");
            return;
        }

        Undo.RecordObject(set, "指定產生的動畫");
        entry.clip = clip;
        entry.sourceClipName = safeState;
        EditorUtility.SetDirty(set);

        ShowNotification(new GUIContent("已產生並指定：" + safeState));
    }

    /// <summary>這份對應表的動畫輸出資料夾（依名稱歸類）。</summary>
    private string AnimOutputDir()
    {
        return AnimOutputRoot + "/" + UnitPrefabBuilder.SanitizeFileName(SetBaseName());
    }

    /// <summary>輸出檔名用的基底名稱：優先對應表顯示名稱，退回生物設定表名稱。</summary>
    private string SetBaseName()
    {
        if (set != null && !string.IsNullOrEmpty(set.displayName) && set.displayName != "New Unit")
            return set.displayName;

        var unit = sourceUnit != null ? sourceUnit : (set != null ? set.sourceUnit : null);
        if (unit != null && !string.IsNullOrEmpty(unit.displayName)) return unit.displayName;

        return "Unit";
    }

    /// <summary>把一組序列圖烘成 AnimationClip（對 SpriteRenderer.m_Sprite 做 PPtr 曲線）；已存在就就地更新，GUID 不變。</summary>
    private static AnimationClip BakeSpriteClip(Sprite[] frames, string path, float frameRate, bool loop)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        bool isNew = clip == null;
        if (isNew) clip = new AnimationClip();

        clip.frameRate = Mathf.Max(frameRate, 0.1f);

        // path 留空 = 動畫與 SpriteRenderer 在同一個物件上（本系列工具產生的 Prefab 就是這樣擺）
        var binding = EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite");
        float step = 1f / Mathf.Max(frameRate, 0.1f);

        var keys = new List<ObjectReferenceKeyframe>();
        int valid = 0;
        foreach (var frame in frames)
        {
            if (frame == null) continue;
            keys.Add(new ObjectReferenceKeyframe { time = valid * step, value = frame });
            valid++;
        }

        if (keys.Count == 0) return null;

        // 補一格結尾，讓最後一格也有完整顯示時間
        keys.Add(new ObjectReferenceKeyframe { time = valid * step, value = keys[keys.Count - 1].value });

        AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());

        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loop;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        if (isNew) AssetDatabase.CreateAsset(clip, path);
        else EditorUtility.SetDirty(clip);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return clip;
    }

    /// <summary>從來源物件（切片序列圖 / 單一 Sprite / 資料夾）收集並排序出一組 Sprite。</summary>
    private static Sprite[] ResolveFramesFromSource(UnityEngine.Object source, out string error)
    {
        error = null;
        if (source == null) { error = "沒有指定來源。"; return null; }

        string path = AssetDatabase.GetAssetPath(source);
        if (string.IsNullOrEmpty(path)) { error = "來源不是專案內的資產，無法讀取。"; return null; }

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
                        "如果是一整排的序列圖，請先用 Sprite Editor 切成多張 (Sprite Mode = Multiple)。";
                return null;
            }
        }

        result.Sort(CompareSpriteNames);
        return result.ToArray();
    }

    /// <summary>收集某個資產路徑下的所有 Sprite（Multiple 模式的子精靈 + 單圖本體）。</summary>
    private static void CollectSpritesAtPath(string path, List<Sprite> result)
    {
        bool foundSub = false;
        foreach (var obj in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
        {
            if (obj is Sprite sub) { result.Add(sub); foundSub = true; }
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

    /// <summary>取出名稱尾端連續的數字；沒有則回傳 -1。</summary>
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

    #region 底部：預設狀態 / 儲存 / 回寫

    private void DrawFooter()
    {
        var names = set.GetStateNames();
        if (names.Count > 0)
        {
            int current = Mathf.Max(0, names.IndexOf(set.defaultStateName));
            EditorGUI.BeginChangeCheck();
            int picked = EditorGUILayout.Popup(
                new GUIContent("預設狀態", "啟動時預設播放的狀態。"), current, names.ToArray());
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(set, "改預設狀態");
                set.defaultStateName = names[picked];
                EditorUtility.SetDirty(set);
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("儲存 (匯出對應表)",
                    "把目前的編輯就地寫回對應表資產（GUID 不變）。"), GUILayout.Height(26f)))
            {
                EditorUtility.SetDirty(set);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                ShowNotification(new GUIContent("已匯出對應表"));
            }

            using (new EditorGUI.DisabledScope(set.sourceUnit == null))
            {
                if (GUILayout.Button(new GUIContent("回寫狀態名到生物設定表",
                        "把這裡有、但生物設定表狀態機還沒有的狀態名稱補進設定表（只補名稱，不動既有轉場）。"),
                        GUILayout.Height(26f)))
                    WriteBackStates();
            }
        }
    }

    private void WriteBackStates()
    {
        var unit = set.sourceUnit;
        if (unit == null) return;
        if (unit.states == null) unit.states = new List<UnitStateDefinition>();

        Undo.RecordObject(unit, "回寫狀態");
        int added = 0;
        foreach (var entry in set.entries)
        {
            if (entry == null || string.IsNullOrEmpty(entry.stateName)) continue;
            if (unit.FindState(entry.stateName) != null) continue;

            unit.states.Add(new UnitStateDefinition
            {
                stateName = entry.stateName,
                behaviour = entry.behaviour,
                clipName = !string.IsNullOrEmpty(entry.sourceClipName) ? entry.sourceClipName : entry.stateName,
                editorColor = entry.editorColor,
            });
            added++;
        }

        EditorUtility.SetDirty(unit);
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayDialog("回寫完成",
            "補進生物設定表「" + unit.displayName + "」的新狀態：" + added + " 個。\n" +
            "（既有狀態與轉場都沒有被動到。）", "好");
    }

    #endregion

    #region 檢查預覽

    private void DrawValidation()
    {
        var problems = set.Validate();
        if (problems.Count == 0)
        {
            EditorGUILayout.HelpBox("檢查通過：每個狀態都有名字、沒有重複，預設狀態存在。", MessageType.Info);
            return;
        }

        var sb = new System.Text.StringBuilder();
        foreach (string p in problems) sb.AppendLine("• " + p);

        bool hasError = problems.Exists(p => p.StartsWith("錯誤"));
        EditorGUILayout.HelpBox(sb.ToString().TrimEnd(),
            hasError ? MessageType.Error : MessageType.Warning);
    }

    #endregion
}
