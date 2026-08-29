using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 角色操作設定工具視窗：把「玩家操作的角色」相關設定全部整合在一頁，
/// 取代原本散成三個選單的一鍵工具（設定玩家能力開關 / 設定玩家格檔 / 設定玩家抓取與丟出，皆已移除）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 使用方式：Unity 選單 → Tools → SideAction → 角色操作設定工具 (Player Control Setup Window)
/// 一頁包含：
///   1. 目標角色：指定要設定的角色 Prefab 與參數設定表（可換成其他角色的資產，不寫死）。
///   2. 能力開關：直接編輯設定表的九項能力（啟用 / 停用 / 條件解鎖），不必再跳去 Inspector。
///   3. 按鍵設定：主鍵 + 替代鍵一列一項，並自動偵測按鍵衝突。
///   4. 功能組件：勾選要補齊的操作功能（能力開關中樞 / 格檔 / 抓取與丟出），一鍵套用到角色 Prefab。
///   5. 可抓取物件：把 Grabbable2D 補到指定 Prefab（預設彈力球），它才抓得起來。
///
/// 保留的功能：實際的組件補齊邏輯完全沒有變動，仍在 PlayerAbilitySetupTool / PlayerBlockSetupTool /
///   PlayerGrabThrowSetupTool 的 Apply()，本視窗只是統一的設定介面（SideActionSetupTool 產生
///   玩家 Prefab 時也仍呼叫同一批 Apply()）。
///
/// 可重複執行：組件與子物件都是「缺才補、已有就沿用」，Prefab 就地存回同一路徑
///             （GUID 不變，引用不會斷），使用者的調參一律保留。
/// </summary>
public class PlayerControlSetupWindow : EditorWindow
{
    private const string DefaultPlayerPrefabPath = "Assets/Prefabs/SideAction/Player.prefab";
    private const string DefaultConfigPath = "Assets/Data/SideAction/PlayerConfig.asset";
    private const string DefaultGrabbablePrefabPath = "Assets/Prefabs/SideAction/BouncyBall.prefab";

    #region 欄位對照表

    /// <summary>能力開關欄位（設定表欄位名稱 → 顯示名稱）。</summary>
    private static readonly (string field, string label)[] AbilityFields =
    {
        ("moveAbility", "基本移動"),
        ("jumpAbility", "跳躍"),
        ("crouchAbility", "趴下"),
        ("dashAbility", "衝刺"),
        ("wallInteractAbility", "爬牆（趴牆 / 蹬牆跳）"),
        ("meleeAttackAbility", "近戰攻擊"),
        ("throwAbility", "投擲"),
        ("blockAbility", "格擋"),
        ("grabAbility", "抓取與丟出"),
    };

    /// <summary>按鍵欄位（主鍵欄位、替代鍵欄位、顯示名稱）。</summary>
    private static readonly (string key, string alt, string label)[] KeyFields =
    {
        ("jumpKey", "jumpKeyAlt", "跳躍"),
        ("standKey", "standKeyAlt", "站立"),
        ("crouchKey", "crouchKeyAlt", "趴下"),
        ("dashKey", "dashKeyAlt", "衝刺"),
        ("attackKey", "attackKeyAlt", "揮砍"),
        ("throwKey", "throwKeyAlt", "投擲"),
        ("blockKey", "blockKeyAlt", "格檔"),
        ("grabKey", "grabKeyAlt", "抓取"),
    };

    #endregion

    #region 視窗參數

    // 用 [SerializeField]，程式碼重新編譯（domain reload）後才不會被重設
    [SerializeField] private GameObject playerPrefab;
    [SerializeField] private PlayerConfigData config;
    [SerializeField] private GameObject grabbableTarget;

    [SerializeField] private bool setupAbilities = true;
    [SerializeField] private bool setupBlock = true;
    [SerializeField] private bool setupGrabThrow = true;

    [SerializeField] private bool showAbilities = true;
    [SerializeField] private bool showKeys = true;

    private SerializedObject configSO;
    private Vector2 scroll;

    #endregion

    [MenuItem("Tools/SideAction/角色操作設定工具 (Player Control Setup Window)")]
    private static void Open()
    {
        var window = GetWindow<PlayerControlSetupWindow>("角色操作設定");
        window.minSize = new Vector2(430f, 600f);
        window.Show();
    }

    private void OnEnable()
    {
        // 預設值自動帶入專案內既有的資產
        if (playerPrefab == null)
            playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPlayerPrefabPath);
        if (config == null)
            config = AssetDatabase.LoadAssetAtPath<PlayerConfigData>(DefaultConfigPath);
        if (grabbableTarget == null)
            grabbableTarget = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultGrabbablePrefabPath);
    }

    private void OnDisable()
    {
        configSO = null;
    }

    #region 視窗 GUI

    private void OnGUI()
    {
        SyncConfigSerializedObject();
        if (configSO != null) configSO.Update();

        scroll = EditorGUILayout.BeginScrollView(scroll);

        DrawTargetSection();
        EditorGUILayout.Space(8f);
        DrawAbilitySection();
        EditorGUILayout.Space(8f);
        DrawKeySection();
        EditorGUILayout.Space(8f);
        DrawComponentSection();
        EditorGUILayout.Space(8f);
        DrawGrabbableSection();

        EditorGUILayout.EndScrollView();

        if (configSO != null) configSO.ApplyModifiedProperties();
    }

    /// <summary>設定表換了就重建 SerializedObject（沒有設定表時為 null）。</summary>
    private void SyncConfigSerializedObject()
    {
        if (config == null)
        {
            configSO = null;
            return;
        }
        if (configSO == null || configSO.targetObject != config) configSO = new SerializedObject(config);
    }

    /// <summary>目標角色：Prefab 與參數設定表（都留成可替換的接口，不寫死路徑）。</summary>
    private void DrawTargetSection()
    {
        EditorGUILayout.LabelField("目標角色", EditorStyles.boldLabel);

        playerPrefab = (GameObject)EditorGUILayout.ObjectField(
            new GUIContent("角色 Prefab", "要設定的玩家角色 Prefab（掛著 PlayerController2D 的那一份）。"),
            playerPrefab, typeof(GameObject), false);
        config = (PlayerConfigData)EditorGUILayout.ObjectField(
            new GUIContent("參數設定表", "這個角色的 PlayerConfigData。不同角色可各自一份，能力組合互不影響。"),
            config, typeof(PlayerConfigData), false);

        if (playerPrefab == null || config == null)
        {
            EditorGUILayout.HelpBox(
                "缺少角色 Prefab 或參數設定表。\n" +
                "可先執行 Tools → SideAction → Generate Side Action Sample 產生預設的 " +
                DefaultPlayerPrefabPath + " 與 " + DefaultConfigPath + "。",
                MessageType.Warning);
            return;
        }

        DrawComponentStatus();
    }

    /// <summary>列出角色 Prefab 上目前有哪些操作相關組件。</summary>
    private void DrawComponentStatus()
    {
        EditorGUILayout.LabelField("目前組件狀態", EditorStyles.miniBoldLabel);
        EditorGUI.indentLevel++;
        DrawStatusLine("PlayerController2D（移動 / 跳躍 / 衝刺 / 爬牆）", playerPrefab.GetComponent<PlayerController2D>() != null);
        DrawStatusLine("PlayerAbilities（能力開關判定中樞）", playerPrefab.GetComponent<PlayerAbilities>() != null);
        DrawStatusLine("Damageable（受擊入口，格檔靠它攔截）", playerPrefab.GetComponent<Damageable>() != null);
        DrawStatusLine("PlayerBlock（格檔 + 被彈飛）", playerPrefab.GetComponent<PlayerBlock>() != null);
        DrawStatusLine("PlayerGrabThrow（抓取 + 丟出）", playerPrefab.GetComponent<PlayerGrabThrow>() != null);
        EditorGUI.indentLevel--;
    }

    private static void DrawStatusLine(string label, bool present)
    {
        EditorGUILayout.LabelField(label, present ? "已掛上" : "缺少", EditorStyles.miniLabel);
    }

    /// <summary>能力開關：直接編輯設定表的九項能力。</summary>
    private void DrawAbilitySection()
    {
        showAbilities = EditorGUILayout.Foldout(showAbilities, "能力開關（這個角色會什麼）", true, EditorStyles.foldoutHeader);
        if (!showAbilities) return;

        if (configSO == null)
        {
            EditorGUILayout.HelpBox("請先指定參數設定表。", MessageType.None);
            return;
        }

        EditorGUILayout.HelpBox(
            "每項能力可設成「啟用 / 停用 / 條件解鎖」。條件解鎖需填條件代號，runtime 由 PlayerAbilities 判定。\n" +
            "改動會直接寫進設定表資產，換一份設定表就是換一套能力組合。", MessageType.None);

        foreach (var (field, label) in AbilityFields)
        {
            var prop = configSO.FindProperty(field);
            if (prop == null)
            {
                EditorGUILayout.LabelField(label, "設定表沒有欄位 " + field, EditorStyles.miniLabel);
                continue;
            }
            EditorGUILayout.PropertyField(prop, new GUIContent(label), true);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("全部啟用", "把九項能力都設成啟用（常用於除錯 / 測試關卡）。")))
            SetAllAbilities(AbilityAvailability.Enabled);
        if (GUILayout.Button(new GUIContent("全部停用", "把九項能力都設成停用（常用於做「失去能力」的開場）。")))
            SetAllAbilities(AbilityAvailability.Disabled);
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>把所有能力設成同一種可用性（條件代號保留不動）。</summary>
    private void SetAllAbilities(AbilityAvailability availability)
    {
        if (configSO == null) return;

        foreach (var (field, _) in AbilityFields)
        {
            var prop = configSO.FindProperty(field);
            var availabilityProp = prop != null ? prop.FindPropertyRelative("availability") : null;
            if (availabilityProp != null) availabilityProp.enumValueIndex = (int)availability;
        }
        configSO.ApplyModifiedProperties();
    }

    /// <summary>按鍵設定：主鍵 + 替代鍵一列一項，並偵測衝突。</summary>
    private void DrawKeySection()
    {
        showKeys = EditorGUILayout.Foldout(showKeys, "按鍵設定（舊版 Input Manager）", true, EditorStyles.foldoutHeader);
        if (!showKeys) return;

        if (configSO == null)
        {
            EditorGUILayout.HelpBox("請先指定參數設定表。", MessageType.None);
            return;
        }

        EditorGUILayout.LabelField(" ", "主鍵　／　替代鍵（不需要就設成 None）", EditorStyles.miniLabel);

        foreach (var (key, alt, label) in KeyFields)
        {
            var keyProp = configSO.FindProperty(key);
            var altProp = configSO.FindProperty(alt);
            if (keyProp == null || altProp == null)
            {
                EditorGUILayout.LabelField(label, "設定表沒有欄位 " + key + " / " + alt, EditorStyles.miniLabel);
                continue;
            }
            DrawKeyPair(label, keyProp, altProp);
        }

        EditorGUILayout.LabelField(" ", "左右移動固定為 A / D 與 ←→（在控制器內處理，不走設定表）。", EditorStyles.miniLabel);

        string conflict = FindKeyConflicts();
        if (!string.IsNullOrEmpty(conflict))
        {
            EditorGUILayout.HelpBox("按鍵衝突：\n" + conflict + "\n同一顆鍵給兩個動作會一鍵雙義，建議改掉其中一個。",
                MessageType.Warning);
        }
    }

    /// <summary>一列畫出「主鍵 / 替代鍵」兩個欄位。</summary>
    private static void DrawKeyPair(string label, SerializedProperty keyProp, SerializedProperty altProp)
    {
        Rect row = EditorGUILayout.GetControlRect();
        row = EditorGUI.PrefixLabel(row, new GUIContent(label));

        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;

        float half = (row.width - 4f) * 0.5f;
        EditorGUI.PropertyField(new Rect(row.x, row.y, half, row.height), keyProp, GUIContent.none);
        EditorGUI.PropertyField(new Rect(row.x + half + 4f, row.y, half, row.height), altProp, GUIContent.none);

        EditorGUI.indentLevel = indent;
    }

    /// <summary>找出被指派給一個以上動作的按鍵（None 不算）。</summary>
    private string FindKeyConflicts()
    {
        if (configSO == null) return null;

        var used = new Dictionary<int, string>();
        var lines = new List<string>();

        foreach (var (key, alt, label) in KeyFields)
        {
            AddKeyUsage(used, lines, configSO.FindProperty(key), label + "（主鍵）");
            AddKeyUsage(used, lines, configSO.FindProperty(alt), label + "（替代鍵）");
        }

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private static void AddKeyUsage(Dictionary<int, string> used, List<string> lines, SerializedProperty prop, string owner)
    {
        if (prop == null) return;

        int code = prop.intValue;
        if (code == (int)KeyCode.None) return;

        if (used.TryGetValue(code, out string previous))
            lines.Add("　- " + (KeyCode)code + "：" + previous + " 與 " + owner);
        else
            used[code] = owner;
    }

    /// <summary>功能組件：勾選要補齊的操作功能並套用到 Prefab。</summary>
    private void DrawComponentSection()
    {
        EditorGUILayout.LabelField("功能組件（補到角色 Prefab 上）", EditorStyles.boldLabel);

        setupAbilities = EditorGUILayout.ToggleLeft(
            new GUIContent(" 能力開關中樞 PlayerAbilities", "讀取上面的能力開關，各能力腳本動作前都會先問它。"),
            setupAbilities);
        setupBlock = EditorGUILayout.ToggleLeft(
            new GUIContent(" 格檔 PlayerBlock（含 Damageable 與護盾片子物件）",
                "受擊入口 + 防禦扇形 + 被彈飛。新加入的 Damageable 預設無敵，要吃傷害請自行取消勾選。"),
            setupBlock);
        setupGrabThrow = EditorGUILayout.ToggleLeft(
            new GUIContent(" 抓取與丟出 PlayerGrabThrow（含 HoldPoint 子物件）",
                "抓取判定 / 跟手 / 丟出，並在設定表補上明顯無效的「抓取與丟出」預設值。"),
            setupGrabThrow);

        bool ready = playerPrefab != null && config != null;
        bool anySelected = setupAbilities || setupBlock || setupGrabThrow;

        using (new EditorGUI.DisabledScope(!ready || !anySelected))
        {
            if (GUILayout.Button(new GUIContent("套用到角色 Prefab",
                "缺才補、已有就沿用；Prefab 就地存回同一路徑，GUID 不變、引用不會斷。"), GUILayout.Height(30f)))
            {
                ApplyToPrefab();
            }
        }

        if (!anySelected)
            EditorGUILayout.HelpBox("請至少勾選一項要補齊的功能。", MessageType.None);
    }

    /// <summary>可抓取物件：把 Grabbable2D 補到指定 Prefab。</summary>
    private void DrawGrabbableSection()
    {
        EditorGUILayout.LabelField("可抓取物件", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("角色抓得起來的物件，根物件要有 Rigidbody2D 與 Grabbable2D。", MessageType.None);

        grabbableTarget = (GameObject)EditorGUILayout.ObjectField(
            new GUIContent("目標 Prefab", "要變成可抓取的 Prefab（預設彈力球）。"),
            grabbableTarget, typeof(GameObject), false);

        using (new EditorGUI.DisabledScope(grabbableTarget == null))
        {
            if (GUILayout.Button(new GUIContent("補上 Grabbable2D", "已經有就不動，保留原本的調參。")))
            {
                PatchGrabbable();
            }
        }
    }

    #endregion

    #region 套用

    /// <summary>把勾選的功能組件補到角色 Prefab 上。</summary>
    private void ApplyToPrefab()
    {
        if (playerPrefab == null || config == null)
        {
            EditorUtility.DisplayDialog("角色操作設定", "請先指定角色 Prefab 與參數設定表。", "OK");
            return;
        }

        string path = AssetDatabase.GetAssetPath(playerPrefab);
        if (string.IsNullOrEmpty(path))
        {
            EditorUtility.DisplayDialog("角色操作設定",
                "「" + playerPrefab.name + "」不是 Prefab 資產（可能是場景物件）。\n請指定 Project 視窗裡的角色 Prefab。", "OK");
            return;
        }

        var root = PrefabUtility.LoadPrefabContents(path);
        if (root == null)
        {
            EditorUtility.DisplayDialog("角色操作設定", "讀不到 Prefab 內容：" + path + "\n請看 Console 的錯誤訊息。", "OK");
            return;
        }

        var applied = new List<string>();
        try
        {
            // 順序與 SideActionSetupTool 產生玩家 Prefab 時一致
            if (setupBlock)
            {
                PlayerBlockSetupTool.Apply(root, config);
                applied.Add("　- 格檔 PlayerBlock（含 Damageable 與 BlockVisual 護盾片）");
            }
            if (setupGrabThrow)
            {
                PlayerGrabThrowSetupTool.EnsureConfigDefaults(config);
                PlayerGrabThrowSetupTool.Apply(root, config);
                applied.Add("　- 抓取與丟出 PlayerGrabThrow（含 HoldPoint / HoldPointCrouch）");
            }
            if (setupAbilities)
            {
                PlayerAbilitySetupTool.Apply(root, config);
                applied.Add("　- 能力開關中樞 PlayerAbilities");
            }

            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Repaint();

        EditorUtility.DisplayDialog("角色操作設定",
            "設定完成！\n\n" +
            "已套用到：" + path + "\n" +
            string.Join("\n", applied) + "\n\n" +
            "目前設定表（" + AssetDatabase.GetAssetPath(config) + "）的能力開關：\n" +
            PlayerAbilitySetupTool.BuildAbilitySummary(config), "OK");
    }

    /// <summary>把 Grabbable2D 補到指定 Prefab 上。</summary>
    private void PatchGrabbable()
    {
        string path = AssetDatabase.GetAssetPath(grabbableTarget);
        if (string.IsNullOrEmpty(path))
        {
            EditorUtility.DisplayDialog("可抓取物件",
                "「" + grabbableTarget.name + "」不是 Prefab 資產，請指定 Project 視窗裡的 Prefab。", "OK");
            return;
        }

        bool ok = PlayerGrabThrowSetupTool.EnsureGrabbable(path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog("可抓取物件", ok
            ? path + "\n已確認掛有 Grabbable2D（原本就有的話保留調參）。"
            : path + "\n沒有補成功 —— 根物件需要有 Rigidbody2D，詳見 Console 訊息。", "OK");
    }

    #endregion
}
