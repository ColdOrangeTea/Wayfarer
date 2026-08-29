using UnityEditor;
using UnityEngine;

/// <summary>
/// 把「玩家抓取與丟出（抓球丟出去）」所需的組件與引用補到 Player Prefab 上的一鍵工具。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   - 在 Assets/Prefabs/SideAction/Player.prefab 的根物件補上（缺才補、已有就沿用）：
///       PlayerGrabThrow —— 抓取判定、跟手、丟出的處理。
///   - 建立子物件 HoldPoint / HoldPointCrouch（站立 / 趴下的手部位置，可自行拖曳定位）。
///   - 回填引用：PlayerGrabThrow 的 config / controller / holdPoint / holdPointCrouch，
///               PlayerThrow 的 grabThrow（手上有東西時投擲鍵改成丟出手上的東西）。
///   - 在 Assets/Prefabs/SideAction/BouncyBall.prefab 補上 Grabbable2D（球才抓得起來）。
///
/// 使用方式：Unity 選單 → Tools → SideAction → 設定玩家抓取與丟出 (Setup Player Grab Throw)
/// 操作：空手按 E 或 Z 抓起身邊的球 → 再按一次朝面向斜上方丟出去；
///       抓著時按住 S / ↓ 再按抓取鍵 = 輕輕放下；投擲鍵（K / C）也會丟出手上的東西。
///
/// 可重複執行：就地載入更新既有 Prefab（GUID 不變，引用不會斷），
///             已存在的組件與其調參一律保留，只補齊缺少的部分。
/// </summary>
public static class PlayerGrabThrowSetupTool
{
    private const string PlayerPrefabPath = "Assets/Prefabs/SideAction/Player.prefab";
    private const string BallPrefabPath = "Assets/Prefabs/SideAction/BouncyBall.prefab";
    private const string ConfigPath = "Assets/Data/SideAction/PlayerConfig.asset";

    private const string HoldPointName = "HoldPoint";             // 站立時的手部位置
    private const string HoldPointCrouchName = "HoldPointCrouch"; // 趴下時的手部位置

    // 手部位置：站立在身前胸口高度，趴下時放低一點（都在腳底偵測框之上，不會被誤判成地板）
    private static readonly Vector3 HoldPointLocalPos = new Vector3(0.55f, 0.35f, 0f);
    private static readonly Vector3 HoldPointCrouchLocalPos = new Vector3(0.55f, -0.05f, 0f);

    [MenuItem("Tools/SideAction/設定玩家抓取與丟出 (Setup Player Grab Throw)")]
    public static void Setup()
    {
        var config = AssetDatabase.LoadAssetAtPath<PlayerConfigData>(ConfigPath);
        if (config == null)
        {
            EditorUtility.DisplayDialog("玩家抓取與丟出",
                "找不到玩家參數設定表：" + ConfigPath + "\n\n" +
                "請先執行 Tools → SideAction → Generate Side Action Sample 產生設定表後再試。", "OK");
            return;
        }

        var root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        if (root == null)
        {
            EditorUtility.DisplayDialog("玩家抓取與丟出",
                "找不到 Player Prefab：" + PlayerPrefabPath + "\n\n" +
                "請先執行 Tools → SideAction → Generate Side Action Sample 產生玩家 Prefab 後再試。", "OK");
            return;
        }

        EnsureConfigDefaults(config);

        try
        {
            Apply(root, config);
            PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        bool ballPatched = EnsureGrabbable(BallPrefabPath);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog("玩家抓取與丟出",
            "設定完成！\n\n" +
            "已套用到：" + PlayerPrefabPath + "\n" +
            "　- PlayerGrabThrow（抓取判定 + 跟手 + 丟出）\n" +
            "　- 子物件 " + HoldPointName + " / " + HoldPointCrouchName + "（手部位置，可自行拖曳定位）\n\n" +
            (ballPatched
                ? "彈力球已補上 Grabbable2D（可被抓起）：" + BallPrefabPath + "\n\n"
                : "找不到彈力球 Prefab（" + BallPrefabPath + "），\n" +
                  "可先執行 Tools → SideAction → 彈力球與球池 產生；\n" +
                  "其他想被抓的物件請自行掛上 Grabbable2D。\n\n") +
            "操作：空手按 " + config.grabKey + " 或 " + config.grabKeyAlt + " 抓起身邊的球，\n" +
            "　　　再按一次朝面向斜上方丟出去（投擲鍵 " + config.throwKey + " 也可以丟）。\n" +
            "　　　抓著時按住 " + config.crouchKey + " 再按抓取鍵 = 輕輕放下。\n\n" +
            "抓取範圍、丟出速度與角度在 " + ConfigPath + " 的「抓取與丟出」區塊調整；\n" +
            "選取場景中的玩家可看到手部位置與抓取範圍的 Gizmo 預覽。", "OK");
    }

    /// <summary>
    /// 把抓取與丟出所需的組件與引用補到玩家物件上（Prefab 內容或場景實例皆可）。
    /// 缺才補、已有就沿用（不覆蓋使用者的調參），供本工具與 SideActionSetupTool 共用。
    /// </summary>
    /// <param name="root">玩家根物件（掛著 PlayerController2D 的那一層）。</param>
    /// <param name="config">玩家參數設定表。</param>
    public static void Apply(GameObject root, PlayerConfigData config)
    {
        if (root == null)
        {
            Debug.LogWarning("[PlayerGrabThrowSetupTool] 傳入的玩家物件為 null，抓取與丟出設定已略過。");
            return;
        }

        var controller = root.GetComponent<PlayerController2D>();
        if (controller == null)
            Debug.LogWarning("[PlayerGrabThrowSetupTool] " + root.name + " 沒有 PlayerController2D，" +
                "抓取仍會掛上，但面向與姿勢（趴下手部位置 / 丟出角度）不會生效。");

        Transform holdPoint = EnsureChild(root.transform, HoldPointName, HoldPointLocalPos);
        Transform holdPointCrouch = EnsureChild(root.transform, HoldPointCrouchName, HoldPointCrouchLocalPos);

        var grabThrow = root.GetComponent<PlayerGrabThrow>();
        if (grabThrow == null) grabThrow = root.AddComponent<PlayerGrabThrow>();

        var so = new SerializedObject(grabThrow);
        SetReference(so, "config", config);
        SetReference(so, "controller", controller);
        SetReference(so, "holdPoint", holdPoint);
        SetReference(so, "holdPointCrouch", holdPointCrouch);

        // 抓取遮罩沒設過（0 = 什麼都抓不到）時給全部 Layer，實際仍要有 Grabbable2D 才抓得起來
        var maskProp = so.FindProperty("grabMask");
        if (maskProp != null && maskProp.intValue == 0) maskProp.intValue = ~0;
        so.ApplyModifiedPropertiesWithoutUndo();

        // 投擲組件回填：手上有東西時，投擲鍵改成丟出手上的東西（不再生成投擲物）
        var throwComponent = root.GetComponent<PlayerThrow>();
        if (throwComponent != null)
        {
            var throwSO = new SerializedObject(throwComponent);
            SetReference(throwSO, "grabThrow", grabThrow);
            throwSO.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>
    /// 補上「抓取與丟出」區塊的可用預設值。
    /// 舊的設定表資產是在這些欄位存在之前存下來的，某些情況下會被讀成 0 / KeyCode.None
    /// （半徑 0 = 什麼都抓不到、按鍵 None = 按不出來），這裡只補「明顯無效」的欄位，
    /// 使用者調過的數值一律不動。
    /// </summary>
    private static void EnsureConfigDefaults(PlayerConfigData config)
    {
        if (config == null) return;

        bool changed = false;

        if (config.grabRadius <= 0.01f) { config.grabRadius = 1.1f; changed = true; }
        if (config.grabThrowSpeed <= 0.01f) { config.grabThrowSpeed = 15f; changed = true; }
        if (config.grabCooldown <= 0f) { config.grabCooldown = 0.2f; changed = true; }
        if (Mathf.Approximately(config.grabThrowAngle, 0f)) { config.grabThrowAngle = 25f; changed = true; }
        if (config.grabReleaseIgnoreTime <= 0f) { config.grabReleaseIgnoreTime = 0.15f; changed = true; }
        if (config.grabKey == KeyCode.None) { config.grabKey = KeyCode.E; changed = true; }
        if (config.grabKeyAlt == KeyCode.None) { config.grabKeyAlt = KeyCode.Z; changed = true; }

        if (!changed) return;

        EditorUtility.SetDirty(config);
        Debug.Log("[PlayerGrabThrowSetupTool] 已補上設定表「抓取與丟出」區塊的預設值：" +
            AssetDatabase.GetAssetPath(config));
    }

    /// <summary>
    /// 在指定 Prefab 上補一個 Grabbable2D（讓它抓得起來）。已經有就不動，保留使用者的調參。
    /// </summary>
    /// <returns>true = Prefab 存在且已確認掛有 Grabbable2D。</returns>
    public static bool EnsureGrabbable(string prefabPath)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null) return false;

        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null) return false;

        try
        {
            if (root.GetComponent<Rigidbody2D>() == null)
            {
                Debug.LogWarning("[PlayerGrabThrowSetupTool] " + prefabPath +
                    " 的根物件沒有 Rigidbody2D，無法作為可抓取物件，已略過。");
                return false;
            }

            if (root.GetComponent<Grabbable2D>() != null) return true; // 已有就沿用，不覆蓋調參

            root.AddComponent<Grabbable2D>();
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath); // 就地存回，GUID 不變
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>確保有指定名稱的空子物件（缺才建；已存在則保留使用者拖曳過的位置）。</summary>
    private static Transform EnsureChild(Transform parent, string childName, Vector3 localPosition)
    {
        var existing = parent.Find(childName);
        if (existing != null) return existing;

        var go = new GameObject(childName);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        return go.transform;
    }

    private static void SetReference(SerializedObject so, string propertyName, Object value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.objectReferenceValue = value;
    }
}
