using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 一鍵產生 2D 橫向動作系統的 Prefabs、玩家參數資產與範例場景。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 使用方式：Unity 選單 → Tools → SideAction → Generate Side Action Sample (Prefabs + Sample Scene)
/// 另有：Unity 選單 → Tools → SideAction → 攝影機 Prefab 化 (Setup Follow Camera Prefab in Current Scene)
///       把目前場景的攝影機轉成 Assets/Prefabs/SideAction/FollowCamera.prefab 的實例（保留現有調參與跟隨綁定），
///       場景內沒有攝影機時則直接放一台新的。
/// 產出：
///   Assets/Prefabs/SideAction/  Player / Projectile / GroundPlatform / OneWayPlatform / IcePlatform / TrainingDummy
///                               FollowCamera（正交 2D 相機 + AudioListener + CameraFollow2D）
///   Assets/Data/SideAction/     PlayerConfig.asset（玩家參數設定表，已存在時不覆蓋使用者編輯）
///                               PlayerFrictionless.physicsMaterial2D（無摩擦力材質，修正貼牆黏住）
///   Assets/Scenes/SideActionSample.unity（含地形、冰面、單向平台、蹬牆練習柱、訓練假人、攝影機跟隨與操作說明）
///   ※ 本工具不會產生也不會放置 Ragdoll 敵人 —— 請自行開 Tools → SideAction → Ragdoll 放置工具 放置。
///   ※ 要在「自己的場景」放地面 / 單向 / 冰面平台、訓練假人等環境物，
///     請開 Tools → SideAction → 場景物件放置工具（本工具的範例場景排版是固定的示範內容，不是放置工具）。
///     環境物 Prefab 的產生流程開放為 EnsureGroundPrefab / EnsureOneWayPrefab / EnsureIcePrefab / EnsureDummyPrefab 供其重用。
///   ※ 玩家角色的能力開關、按鍵、格檔 / 抓取等操作功能的設定，集中在
///     Tools → SideAction → 角色操作設定工具（本工具產生玩家 Prefab 時仍會呼叫同一批 Apply 補齊組件）。
///   並自動補齊專案 Layer：Ground / OneWayPlatform
/// 操作：A/D 或 ←→ 移動．Space 跳躍．Shift/L 衝刺．W/↑ 站立．S/↓ 趴下．J/X 揮砍．K/C 投擲．I/V 格檔．
///       趴下 + 跳躍 = 在單向平台上向下落．空中貼牆按住方向鍵 = 趴牆（超時滑落）．趴牆 + 跳躍 = 蹬牆跳
/// 攝影機視野：在 CameraFollow2D 的 viewSize 調整（僅開發用；Editor 的 Play 模式可用 - / = / 滾輪試值，打包後玩家無法調整）
/// 可重複執行：會覆蓋更新既有產出（GUID 不變，引用不會斷）。
/// </summary>
public static class SideActionSetupTool
{
    private const string PrefabDir = "Assets/Prefabs/SideAction";
    private const string DataDir = "Assets/Data/SideAction";
    private const string SceneDir = "Assets/Scenes";
    private const string ScenePath = SceneDir + "/SideActionSample.unity";
    private const string ConfigPath = DataDir + "/PlayerConfig.asset";
    private const string CameraPrefabPath = PrefabDir + "/FollowCamera.prefab";
    private const string CameraObjectName = "FollowCamera";
    private const string PhysMatPath = DataDir + "/PlayerFrictionless.physicsMaterial2D";
    private const string IceMatPath = DataDir + "/IceSlippery.physicsMaterial2D";

    // 中文字型（操作說明用，避免中文顯示為 □□□）
    private const string FontAssetPath = "Assets/Font/TaipeiSansTCBeta-Regular SDF.asset";

    // 自動補齊的 Layer 名稱
    private const string GroundLayerName = "Ground";
    private const string OneWayLayerName = "OneWayPlatform";

    // 場景配色（低彩度深色地形 + 亮色角色，參考 Hollow Knight 的明暗對比）
    private static readonly Color GroundColor = new Color(0.22f, 0.25f, 0.32f);
    private static readonly Color OneWayColor = new Color(0.48f, 0.42f, 0.30f);
    private static readonly Color IceColor = new Color(0.55f, 0.75f, 0.92f);
    private static readonly Color PlayerColor = new Color(0.92f, 0.94f, 1.00f);
    private static readonly Color SlashColor = new Color(1.00f, 0.85f, 0.30f, 0.75f);
    private static readonly Color ProjectileColor = new Color(1.00f, 0.60f, 0.20f);
    private static readonly Color DummyColor = new Color(0.80f, 0.65f, 0.45f);
    private static readonly Color CameraBgColor = new Color(0.09f, 0.10f, 0.13f);

    // 攝影機基準視野（orthographicSize＝畫面高度的一半；越大看到的範圍越廣）
    private const float CameraViewSize = 12f;
    private const float CameraMinViewSize = 3f;
    private const float CameraMaxViewSize = 20f;

    [MenuItem("Tools/SideAction/Generate Side Action Sample (Prefabs + Sample Scene)")]
    public static void Generate()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        EnsureFolder(PrefabDir);
        EnsureFolder(DataDir);
        EnsureFolder(SceneDir);

        // 自動補齊 Layer（已存在則直接沿用）
        int groundLayer = EnsureLayer(GroundLayerName);
        int oneWayLayer = EnsureLayer(OneWayLayerName);

        PlayerConfigData config = LoadOrCreateConfig();
        PhysicsMaterial2D frictionless = LoadOrCreateFrictionlessMaterial();
        PhysicsMaterial2D iceMaterial = LoadOrCreateIceMaterial();

        // ---- Prefabs（可重複執行：存回同一路徑，GUID 不變）----
        GameObject projectilePrefab = CreateProjectilePrefab();
        GameObject playerPrefab = CreatePlayerPrefab(config, projectilePrefab, frictionless, groundLayer, oneWayLayer);
        GameObject groundPrefab = CreateGroundPrefab(groundLayer);
        GameObject oneWayPrefab = CreateOneWayPrefab(oneWayLayer);
        GameObject icePrefab = CreateIcePrefab(iceMaterial, groundLayer);
        GameObject dummyPrefab = CreateDummyPrefab();

        // 布娃娃敵人不在這裡產生也不放進場景 —— 改由使用者自己在
        // Tools → SideAction → Ragdoll 放置工具 中決定要放幾隻、放哪裡。

        // ---- 範例場景 ----
        BuildSampleScene(playerPrefab, groundPrefab, oneWayPrefab, icePrefab, dummyPrefab);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog("Side Action",
            "產生完成！\n\n" +
            "Prefabs：" + PrefabDir + "\n" +
            "攝影機 Prefab：" + CameraPrefabPath + "\n" +
            "玩家參數設定表：" + ConfigPath + "\n" +
            "範例場景：" + ScenePath + "\n" +
            "Layer：" + GroundLayerName + " / " + OneWayLayerName + "\n\n" +
            "布娃娃敵人不由本工具放置：\n" +
            "  Tools → SideAction → Ragdoll 放置工具，自己選變體與位置。\n\n" +
            "按 Play 測試：A/D 或 ←→ 移動．Space 跳躍．Shift/L 衝刺．W/↑ 站立．S/↓ 趴下．\n" +
            "J/X 揮砍．K/C 投擲．I/V 按住格檔（擋下正面攻擊會被彈飛）．\n" +
            "空中貼牆 = 趴牆．趴牆 + 跳躍 = 蹬牆跳。", "OK");
    }

    #region 資料夾 / Layer / 參數資產

    /// <summary>逐層確認 / 建立資料夾（公開供 SideAction 的其他 Editor 工具重用）。</summary>
    public static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    /// <summary>
    /// 確保專案內存在指定名稱的 Layer；不存在時寫入第一個空的使用者 Layer 欄位（index 8 起）。
    /// 找不到空欄位時提示並回傳 Default（0）。公開供 SideAction 的其他 Editor 工具重用。
    /// </summary>
    public static int EnsureLayer(string layerName)
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0)
        {
            Debug.LogWarning("[SideActionSetupTool] 讀取不到 TagManager.asset，Layer「" + layerName + "」改用 Default。");
            return 0;
        }

        var so = new SerializedObject(assets[0]);
        var layers = so.FindProperty("layers");
        if (layers == null)
        {
            Debug.LogWarning("[SideActionSetupTool] TagManager 內找不到 layers 屬性，Layer「" + layerName + "」改用 Default。");
            return 0;
        }

        for (int i = 0; i < layers.arraySize; i++) // 已存在 → 直接沿用
            if (layers.GetArrayElementAtIndex(i).stringValue == layerName) return i;

        for (int i = 8; i < layers.arraySize; i++) // 寫入第一個空的使用者 Layer
        {
            var slot = layers.GetArrayElementAtIndex(i);
            if (string.IsNullOrEmpty(slot.stringValue))
            {
                slot.stringValue = layerName;
                so.ApplyModifiedProperties();
                return i;
            }
        }

        EditorUtility.DisplayDialog("Layer 已滿",
            "使用者 Layer 欄位已滿，無法建立「" + layerName + "」。\n請至 Project Settings → Tags and Layers 手動整理後重新執行。", "OK");
        return 0;
    }

    #endregion

    #region 環境物 Prefab 的公開 API（供場景物件放置工具重用）

    public const string GroundPrefabPath = PrefabDir + "/GroundPlatform.prefab";
    public const string OneWayPrefabPath = PrefabDir + "/OneWayPlatform.prefab";
    public const string IcePrefabPath = PrefabDir + "/IcePlatform.prefab";
    public const string DummyPrefabPath = PrefabDir + "/TrainingDummy.prefab";

    /// <summary>載入既有的地面平台 Prefab，不存在時就產生一份（不跳對話框）。</summary>
    public static GameObject EnsureGroundPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GroundPrefabPath);
        if (prefab != null) return prefab;

        EnsureFolder(PrefabDir);
        prefab = CreateGroundPrefab(EnsureLayer(GroundLayerName));
        SaveAndRefresh();
        return prefab;
    }

    /// <summary>載入既有的單向平台 Prefab，不存在時就產生一份（不跳對話框）。</summary>
    public static GameObject EnsureOneWayPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(OneWayPrefabPath);
        if (prefab != null) return prefab;

        EnsureFolder(PrefabDir);
        prefab = CreateOneWayPrefab(EnsureLayer(OneWayLayerName));
        SaveAndRefresh();
        return prefab;
    }

    /// <summary>載入既有的冰面平台 Prefab，不存在時就產生一份（連同低摩擦物理材質）。</summary>
    public static GameObject EnsureIcePrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(IcePrefabPath);
        if (prefab != null) return prefab;

        EnsureFolder(PrefabDir);
        EnsureFolder(DataDir);
        prefab = CreateIcePrefab(LoadOrCreateIceMaterial(), EnsureLayer(GroundLayerName));
        SaveAndRefresh();
        return prefab;
    }

    /// <summary>載入既有的訓練假人 Prefab，不存在時就產生一份（不跳對話框）。</summary>
    public static GameObject EnsureDummyPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DummyPrefabPath);
        if (prefab != null) return prefab;

        EnsureFolder(PrefabDir);
        prefab = CreateDummyPrefab();
        SaveAndRefresh();
        return prefab;
    }

    private static void SaveAndRefresh()
    {
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    #endregion

    #region 玩家參數 / 物理材質

    /// <summary>
    /// 載入或建立玩家參數設定表。已存在時不覆蓋（保留使用者的調參），
    /// 但會遷移舊版按鍵配置：跳躍替代鍵 W 與站立鍵 W 衝突時改為 None。
    /// </summary>
    private static PlayerConfigData LoadOrCreateConfig()
    {
        var config = AssetDatabase.LoadAssetAtPath<PlayerConfigData>(ConfigPath);
        if (config != null)
        {
            // 舊版資產遷移：跳躍替代鍵 W 現在留給「站立」使用，避免一鍵雙義
            if (config.jumpKeyAlt == config.standKey || config.jumpKeyAlt == config.standKeyAlt)
            {
                config.jumpKeyAlt = KeyCode.None;
                EditorUtility.SetDirty(config);
                Debug.Log("[SideActionSetupTool] 已將 PlayerConfig 的跳躍替代鍵改為 None（原按鍵與站立鍵衝突）。");
            }
            return config;
        }

        config = ScriptableObject.CreateInstance<PlayerConfigData>(); // 預設值 = 類別欄位初始值
        AssetDatabase.CreateAsset(config, ConfigPath);
        return config;
    }

    /// <summary>
    /// 載入或建立玩家專用的無摩擦力物理材質：
    /// 修正「貼牆按住移動鍵會黏在牆上」——摩擦力為 0 後，貼牆時會正常滑落。
    /// </summary>
    private static PhysicsMaterial2D LoadOrCreateFrictionlessMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(PhysMatPath);
        if (mat == null)
        {
            mat = new PhysicsMaterial2D("PlayerFrictionless");
            AssetDatabase.CreateAsset(mat, PhysMatPath);
        }
        mat.friction = 0f;
        mat.bounciness = 0f;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    /// <summary>
    /// 載入或建立冰面專用的低摩擦力物理材質：掛在冰面碰撞體上，
    /// 讓「任何」踩上冰面的物理物件（玩家、投擲物、假人、箱子…）都會自然滑行，
    /// 而不只有讀取 SlipperySurface 的玩家。摩擦力保留極小值，避免完全零摩擦導致堆疊物件抖動。
    /// </summary>
    private static PhysicsMaterial2D LoadOrCreateIceMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(IceMatPath);
        if (mat == null)
        {
            mat = new PhysicsMaterial2D("IceSlippery");
            AssetDatabase.CreateAsset(mat, IceMatPath);
        }
        mat.friction = 0.02f; // 極低摩擦：輕微移動即滑行
        mat.bounciness = 0f;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    #endregion

    #region Prefab 生成

    /// <summary>投擲物 Prefab：圓形 Sprite + 圓形碰撞 + 重力拋物線。</summary>
    private static GameObject CreateProjectilePrefab()
    {
        var go = new GameObject("Projectile",
            typeof(SpriteRenderer), typeof(CircleCollider2D), typeof(Rigidbody2D), typeof(Projectile2D));

        var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"); // 內建圓形佔位圖
        var sr = go.GetComponent<SpriteRenderer>();
        sr.sprite = knob;
        sr.color = ProjectileColor;
        sr.sortingOrder = 11;

        // Knob 無邊框不能用 Sliced，改以縮放調到約 0.35 世界單位的直徑
        const float desiredDiameter = 0.35f;
        float knobSize = knob != null ? knob.bounds.size.x : desiredDiameter;
        go.transform.localScale = Vector3.one * (desiredDiameter / knobSize);
        go.GetComponent<CircleCollider2D>().radius = knobSize * 0.5f;

        var rb = go.GetComponent<Rigidbody2D>();
        rb.gravityScale = 2.5f;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous; // 高速下不穿透地形
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        return SaveAsPrefab(go, PrefabDir + "/Projectile.prefab");
    }

    /// <summary>
    /// 玩家 Prefab：Rigidbody2D + 膠囊碰撞 + 控制器 / 揮砍 / 投擲 / 格檔（含受擊用的 Damageable）/ 抓取丟出，
    /// 子物件：Body（外觀）、GroundCheck（腳底偵測）、SlashHitbox（揮砍判定框）、
    /// ThrowPoint（站立出手點）、ThrowPointCrouch（趴下出手點）、BlockVisual（格檔護盾片）、
    /// HoldPoint / HoldPointCrouch（站立 / 趴下的手部位置，抓起來的物件拿在這裡）。
    /// </summary>
    private static GameObject CreatePlayerPrefab(
        PlayerConfigData config, GameObject projectilePrefab, PhysicsMaterial2D frictionless,
        int groundLayer, int oneWayLayer)
    {
        var uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"); // 有邊框，可 Sliced

        var go = new GameObject("Player",
            typeof(Rigidbody2D), typeof(CapsuleCollider2D),
            typeof(PlayerController2D), typeof(PlayerMeleeAttack), typeof(PlayerThrow));

        var rb = go.GetComponent<Rigidbody2D>();
        rb.gravityScale = 3.5f; // 較重的重力，起跳 / 下落俐落（參考 Hollow Knight 手感）
        rb.freezeRotation = true;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        var capsule = go.GetComponent<CapsuleCollider2D>();
        capsule.direction = CapsuleDirection2D.Vertical;
        capsule.size = config.standColliderSize;
        capsule.offset = config.standColliderOffset;
        capsule.sharedMaterial = frictionless; // 無摩擦力：修正貼牆按住移動鍵黏在牆上

        // ---- 子物件 ----
        var body = CreateSlicedSpriteChild(go.transform, "Body", uiSprite,
            config.standBodySize, PlayerColor, 10, Vector3.zero);

        var groundCheck = new GameObject("GroundCheck").transform;
        groundCheck.SetParent(go.transform, false);
        groundCheck.localPosition = new Vector3(0f, -config.standColliderSize.y * 0.5f, 0f); // 腳底

        var slashVisual = CreateSlicedSpriteChild(go.transform, "SlashHitbox", uiSprite,
            config.attackBoxSize, SlashColor, 12, new Vector3(0.95f, 0.15f, 0f));
        slashVisual.enabled = false; // 平時隱藏，揮砍時由腳本開啟並淡出

        var throwPoint = new GameObject("ThrowPoint").transform;
        throwPoint.SetParent(go.transform, false);
        throwPoint.localPosition = new Vector3(0.45f, 0.45f, 0f); // 站立手部高度

        var throwPointCrouch = new GameObject("ThrowPointCrouch").transform;
        throwPointCrouch.SetParent(go.transform, false);
        throwPointCrouch.localPosition = new Vector3(0.45f, -0.1f, 0f); // 趴下手部高度（較低）

        // ---- 引用綁定（SerializedObject 寫入序列化欄位）----
        int groundMask = (1 << groundLayer) | (1 << oneWayLayer);

        var ctrlSO = new SerializedObject(go.GetComponent<PlayerController2D>());
        ctrlSO.FindProperty("config").objectReferenceValue = config;
        ctrlSO.FindProperty("bodySprite").objectReferenceValue = body;
        ctrlSO.FindProperty("groundCheck").objectReferenceValue = groundCheck;
        ctrlSO.FindProperty("groundLayer").intValue = groundMask;
        ctrlSO.FindProperty("oneWayLayer").intValue = 1 << oneWayLayer;
        ctrlSO.ApplyModifiedPropertiesWithoutUndo();

        var attackSO = new SerializedObject(go.GetComponent<PlayerMeleeAttack>());
        attackSO.FindProperty("config").objectReferenceValue = config;
        attackSO.FindProperty("controller").objectReferenceValue = go.GetComponent<PlayerController2D>();
        attackSO.FindProperty("hitboxCenter").objectReferenceValue = slashVisual.transform;
        attackSO.FindProperty("slashVisual").objectReferenceValue = slashVisual;
        attackSO.FindProperty("hitLayer").intValue = ~0; // 全部 Layer（腳本內已排除自身）
        attackSO.ApplyModifiedPropertiesWithoutUndo();

        var throwSO = new SerializedObject(go.GetComponent<PlayerThrow>());
        throwSO.FindProperty("config").objectReferenceValue = config;
        throwSO.FindProperty("controller").objectReferenceValue = go.GetComponent<PlayerController2D>();
        throwSO.FindProperty("throwPoint").objectReferenceValue = throwPoint;
        throwSO.FindProperty("throwPointCrouch").objectReferenceValue = throwPointCrouch;
        throwSO.FindProperty("projectilePrefab").objectReferenceValue =
            projectilePrefab != null ? projectilePrefab.GetComponent<Projectile2D>() : null;
        throwSO.ApplyModifiedPropertiesWithoutUndo();

        // 格檔：Damageable（受擊入口）+ PlayerBlock + BlockVisual 護盾片，由專責工具補齊並綁定引用
        PlayerBlockSetupTool.Apply(go, config);

        // 抓取與丟出：PlayerGrabThrow + HoldPoint / HoldPointCrouch 手部位置，由專責工具補齊並綁定引用
        PlayerGrabThrowSetupTool.Apply(go, config);

        // 能力開關：PlayerAbilities（讀取設定表的能力開關，決定本角色可用哪些能力），由專責工具補齊並綁定引用
        PlayerAbilitySetupTool.Apply(go, config);

        return SaveAsPrefab(go, PrefabDir + "/Player.prefab");
    }

    /// <summary>一般地面 / 平台 Prefab（Hitbox 形式：Sprite + BoxCollider2D，可自由縮放尺寸）。</summary>
    private static GameObject CreateGroundPrefab(int groundLayer)
    {
        var go = CreatePlatformObject("GroundPlatform", new Vector2(4f, 1f), GroundColor, groundLayer);
        return SaveAsPrefab(go, PrefabDir + "/GroundPlatform.prefab");
    }

    /// <summary>單向平台 Prefab：下方可跳上來（PlatformEffector2D），趴下 + 跳躍可落下。</summary>
    private static GameObject CreateOneWayPrefab(int oneWayLayer)
    {
        var go = CreatePlatformObject("OneWayPlatform", new Vector2(3f, 0.35f), OneWayColor, oneWayLayer);

        var col = go.GetComponent<BoxCollider2D>();
        col.usedByEffector = true;
        var effector = go.AddComponent<PlatformEffector2D>();
        effector.useOneWay = true;
        effector.surfaceArc = 170f; // 只有上表面有碰撞，可由下方跳穿

        return SaveAsPrefab(go, PrefabDir + "/OneWayPlatform.prefab");
    }

    /// <summary>
    /// 冰面平台 Prefab：碰撞體掛低摩擦力物理材質（讓任何物理物件踩上都會滑行），
    /// 另掛 SlipperySurface 讓玩家控制器額外調整手感（低摩擦滑行：輕觸起步、放開後動量保留而滑行）。
    /// </summary>
    private static GameObject CreateIcePrefab(PhysicsMaterial2D iceMaterial, int groundLayer)
    {
        var go = CreatePlatformObject("IcePlatform", new Vector2(4f, 1f), IceColor, groundLayer);
        go.GetComponent<BoxCollider2D>().sharedMaterial = iceMaterial; // 物理層面：任何物件都滑
        go.AddComponent<SlipperySurface>(); // 手感層面：玩家控制器讀取，倍率可在 Prefab 上調整
        return SaveAsPrefab(go, PrefabDir + "/IcePlatform.prefab");
    }

    /// <summary>訓練假人 Prefab：可被揮砍 / 投擲物命中，受擊閃紅（Damageable）。</summary>
    private static GameObject CreateDummyPrefab()
    {
        var uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        var size = new Vector2(1f, 1.4f);

        var go = new GameObject("TrainingDummy",
            typeof(SpriteRenderer), typeof(BoxCollider2D), typeof(Damageable));
        SetupSlicedSprite(go.GetComponent<SpriteRenderer>(), uiSprite, size, DummyColor, 5);
        go.GetComponent<BoxCollider2D>().size = size;

        var so = new SerializedObject(go.GetComponent<Damageable>());
        so.FindProperty("spriteRenderer").objectReferenceValue = go.GetComponent<SpriteRenderer>();
        so.ApplyModifiedPropertiesWithoutUndo();

        return SaveAsPrefab(go, PrefabDir + "/TrainingDummy.prefab");
    }

    /// <summary>建立「Sprite + BoxCollider2D」的平台物件（尺寸與顏色可指定）。</summary>
    private static GameObject CreatePlatformObject(string name, Vector2 size, Color color, int layer)
    {
        var uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        var go = new GameObject(name, typeof(SpriteRenderer), typeof(BoxCollider2D));
        go.layer = layer;
        SetupSlicedSprite(go.GetComponent<SpriteRenderer>(), uiSprite, size, color, 0);
        go.GetComponent<BoxCollider2D>().size = size;
        return go;
    }

    private static SpriteRenderer CreateSlicedSpriteChild(Transform parent, string name,
        Sprite sprite, Vector2 size, Color color, int sortingOrder, Vector3 localPos)
    {
        var go = new GameObject(name, typeof(SpriteRenderer));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var sr = go.GetComponent<SpriteRenderer>();
        SetupSlicedSprite(sr, sprite, size, color, sortingOrder);
        return sr;
    }

    /// <summary>以 Sliced 模式設定佔位 Sprite（尺寸用世界單位，不受縮放影響）。</summary>
    private static void SetupSlicedSprite(SpriteRenderer sr, Sprite sprite,
        Vector2 size, Color color, int sortingOrder)
    {
        sr.sprite = sprite;
        sr.drawMode = SpriteDrawMode.Sliced;
        sr.size = size;
        sr.color = color;
        sr.sortingOrder = sortingOrder;
    }

    private static GameObject SaveAsPrefab(GameObject temp, string path)
    {
        var asset = PrefabUtility.SaveAsPrefabAsset(temp, path);
        Object.DestroyImmediate(temp);
        return asset;
    }

    #endregion

    #region 攝影機 Prefab

    /// <summary>
    /// 補齊攝影機物件需要的元件（Camera / AudioListener / CameraFollow2D）與 MainCamera 標籤。
    /// applyDefaults = true 時一併寫入 2D 正交、背景色與視野等預設值（新建攝影機用）；
    /// false 則只補缺少的部分，保留使用者原本調好的參數（既有場景攝影機 Prefab 化用）。
    /// </summary>
    private static void ConfigureFollowCamera(GameObject go, bool applyDefaults)
    {
        if (go == null) return;

        go.tag = "MainCamera"; // 內建標籤，Camera.main 才找得到

        var cam = go.GetComponent<Camera>();
        if (cam == null) cam = go.AddComponent<Camera>();
        cam.orthographic = true; // 2D 橫向必要設定，一律修正
        if (applyDefaults)
        {
            cam.orthographicSize = CameraViewSize;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = CameraBgColor;
        }

        if (go.GetComponent<AudioListener>() == null) go.AddComponent<AudioListener>();

        var follow = go.GetComponent<CameraFollow2D>();
        if (follow == null) follow = go.AddComponent<CameraFollow2D>();
        if (applyDefaults)
        {
            var so = new SerializedObject(follow);
            so.FindProperty("viewSize").floatValue = CameraViewSize;
            so.FindProperty("minViewSize").floatValue = CameraMinViewSize;
            so.FindProperty("maxViewSize").floatValue = CameraMaxViewSize;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>
    /// 把場景中的攝影機物件存成 FollowCamera.prefab 並讓它成為該 Prefab 的實例。
    /// 已存在時存回同一路徑（GUID 不變，既有引用不會斷）。
    /// 對玩家等場景物件的引用無法存進 Prefab，會自動保留成該實例的 override。
    /// </summary>
    private static GameObject SaveCameraAsPrefabAndConnect(GameObject cameraGo)
    {
        var asset = PrefabUtility.SaveAsPrefabAssetAndConnect(cameraGo, CameraPrefabPath, InteractionMode.AutomatedAction);
        if (asset == null)
            Debug.LogWarning("[SideActionSetupTool] 攝影機 Prefab 儲存失敗：" + CameraPrefabPath + "，請確認資料夾權限或 Console 其他錯誤訊息。");
        return asset;
    }

    /// <summary>
    /// 設定攝影機的跟隨目標。Prefab 無法保存對場景物件的引用，
    /// 因此一律在「存成 Prefab 之後」才綁定，讓它成為該實例的 override。
    /// </summary>
    private static void BindCameraFollow(GameObject cameraGo, Transform target, PlayerController2D player)
    {
        if (cameraGo == null) return;

        var follow = cameraGo.GetComponent<CameraFollow2D>();
        if (follow == null)
        {
            Debug.LogWarning("[SideActionSetupTool] 攝影機物件「" + cameraGo.name + "」上找不到 CameraFollow2D，略過跟隨目標綁定。");
            return;
        }

        var so = new SerializedObject(follow);
        so.FindProperty("target").objectReferenceValue = target;
        so.FindProperty("player").objectReferenceValue = player;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>把攝影機的跟隨目標指向玩家。</summary>
    private static void BindCameraToPlayer(GameObject cameraGo, PlayerController2D player)
    {
        BindCameraFollow(cameraGo, player != null ? player.transform : null, player);
    }

    /// <summary>
    /// 把目前開啟場景裡的攝影機轉成 FollowCamera Prefab 的實例：
    /// 沿用該攝影機現有的位置與調參，只補齊缺少的元件；場景內沒有攝影機時新建一台並嘗試綁定場景中的玩家。
    /// 攝影機已經是此 Prefab 的實例時不重複轉換。
    /// </summary>
    [MenuItem("Tools/SideAction/攝影機 Prefab 化 (Setup Follow Camera Prefab in Current Scene)")]
    public static void SetupFollowCameraPrefabInCurrentScene()
    {
        EnsureFolder(PrefabDir);

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            EditorUtility.DisplayDialog("Side Action", "找不到已開啟的場景，請先開啟要處理的場景再執行。", "OK");
            return;
        }

        // 優先找已掛跟隨腳本的攝影機，其次找場景中任何一台相機
        var follow = Object.FindFirstObjectByType<CameraFollow2D>(FindObjectsInactive.Include);
        GameObject cameraGo = follow != null ? follow.gameObject : null;
        if (cameraGo == null)
        {
            var anyCam = Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);
            if (anyCam != null) cameraGo = anyCam.gameObject;
        }

        // 已經是 FollowCamera Prefab 的實例 → 不需再轉換
        var existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraPrefabPath);
        if (cameraGo != null && existingPrefab != null &&
            PrefabUtility.GetCorrespondingObjectFromOriginalSource(cameraGo) == existingPrefab)
        {
            Selection.activeGameObject = cameraGo;
            EditorUtility.DisplayDialog("Side Action",
                "場景中的攝影機「" + cameraGo.name + "」已經是 Prefab 實例：\n" + CameraPrefabPath + "\n\n未做任何變更。", "OK");
            return;
        }

        bool isNewCamera = cameraGo == null;
        if (isNewCamera)
        {
            cameraGo = new GameObject(CameraObjectName);
            cameraGo.transform.position = new Vector3(0f, 1f, -10f);
            Undo.RegisterCreatedObjectUndo(cameraGo, "Setup Follow Camera Prefab");
        }
        else
        {
            Undo.RegisterFullObjectHierarchyUndo(cameraGo, "Setup Follow Camera Prefab");
            cameraGo.name = CameraObjectName; // 統一命名，與 Prefab 一致

            // 若原本是「其他」Prefab 的實例，先解包才能存成 FollowCamera（前面已排除本 Prefab 的實例）
            if (PrefabUtility.IsPartOfPrefabInstance(cameraGo))
                PrefabUtility.UnpackPrefabInstance(cameraGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        }

        ConfigureFollowCamera(cameraGo, isNewCamera); // 既有攝影機只補缺少的元件，保留原本調參

        // 先記下原本的跟隨綁定（既有設定優先，沒有才自動找場景中的玩家）
        Transform boundTarget = null;
        PlayerController2D boundPlayer = null;
        var boundFollow = cameraGo.GetComponent<CameraFollow2D>();
        if (boundFollow != null)
        {
            var readSO = new SerializedObject(boundFollow);
            boundTarget = readSO.FindProperty("target").objectReferenceValue as Transform;
            boundPlayer = readSO.FindProperty("player").objectReferenceValue as PlayerController2D;
        }
        if (boundTarget == null)
        {
            var player = Object.FindFirstObjectByType<PlayerController2D>(FindObjectsInactive.Include);
            if (player != null) { boundTarget = player.transform; boundPlayer = player; }
            else Debug.LogWarning("[SideActionSetupTool] 場景中找不到 PlayerController2D，攝影機的跟隨目標仍為空，請手動指定 CameraFollow2D 的 target。");
        }

        var asset = SaveCameraAsPrefabAndConnect(cameraGo);
        if (asset == null) return;

        // 存成 Prefab 後才回寫場景引用（Prefab 資產本身不會保存這些引用）
        BindCameraFollow(cameraGo, boundTarget, boundPlayer);

        EditorSceneManager.MarkSceneDirty(scene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Selection.activeGameObject = cameraGo;

        EditorUtility.DisplayDialog("Side Action",
            (isNewCamera ? "場景中原本沒有攝影機，已新增一台並存成 Prefab：\n" : "已把場景中的攝影機轉成 Prefab 實例：\n") +
            CameraPrefabPath + "\n\n場景已標記為未儲存，請按 Ctrl + S 儲存場景。", "OK");
    }

    #endregion

    #region 範例場景

    private static void BuildSampleScene(
        GameObject playerPrefab, GameObject groundPrefab, GameObject oneWayPrefab,
        GameObject icePrefab, GameObject dummyPrefab)
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // 2D 場景不需要方向光
        var light = GameObject.Find("Directional Light");
        if (light != null) Object.DestroyImmediate(light);

        // ---- 地形（Hitbox 形式的可踩踏環境，上表面 y = 0）----
        // 主地板分三段：一般地面｜冰面（x 6 ~ 12）｜一般地面
        PlacePlatform(groundPrefab, new Vector2(-4.5f, -1f), new Vector2(21f, 2f));  // x -15 ~ 6
        PlacePlatform(icePrefab, new Vector2(9f, -1f), new Vector2(6f, 2f));         // x 6 ~ 12（冰面）
        PlacePlatform(groundPrefab, new Vector2(19.5f, -1f), new Vector2(15f, 2f));  // x 12 ~ 27
        // 左右邊界牆
        PlacePlatform(groundPrefab, new Vector2(-15.2f, 4f), new Vector2(1.5f, 12f));
        PlacePlatform(groundPrefab, new Vector2(27.2f, 4f), new Vector2(1.5f, 12f));
        // 蹬牆練習柱（左右兩面皆可趴牆 / 蹬牆跳；與左邊界牆之間可互蹬）
        PlacePlatform(groundPrefab, new Vector2(-8.5f, 2f), new Vector2(1.5f, 6f));
        // 階梯狀平台
        PlacePlatform(groundPrefab, new Vector2(0f, 0.5f), new Vector2(3f, 1f));
        PlacePlatform(groundPrefab, new Vector2(3.5f, 1.5f), new Vector2(3f, 1f));
        // 高台（上放一隻假人，測試上下層攻擊）＋底下低矮通道（測試趴下通過與撞天花板）
        PlacePlatform(groundPrefab, new Vector2(24f, 2f), new Vector2(5f, 1f));
        PlacePlatform(groundPrefab, new Vector2(16.5f, 1.3f), new Vector2(3f, 0.6f)); // 低矮頂板：下方淨高 1.0，只能趴著通過

        // ---- 單向平台（下方可跳上來；趴下 + 跳躍落下）----
        PlacePlatform(oneWayPrefab, new Vector2(-4f, 1.6f), null);
        PlacePlatform(oneWayPrefab, new Vector2(-1.5f, 3.0f), null);
        PlacePlatform(oneWayPrefab, new Vector2(11f, 1.8f), null);
        PlacePlatform(oneWayPrefab, new Vector2(13.5f, 3.2f), null);

        // ---- 訓練假人（測試揮砍與投擲）----
        InstantiateAt(dummyPrefab, new Vector3(14f, 0.7f, 0f));
        InstantiateAt(dummyPrefab, new Vector3(20f, 0.7f, 0f));
        InstantiateAt(dummyPrefab, new Vector3(24f, 3.2f, 0f)); // 高台上

        // ---- 布娃娃敵人：本工具不放置 ----
        // 要放 Ragdoll 敵人請開 Tools → SideAction → Ragdoll 放置工具，自己選位置與數量。

        // ---- 玩家 ----
        var playerGo = InstantiateAt(playerPrefab, new Vector3(-12f, 1f, 0f));

        // ---- 攝影機（正交 2D + 平滑跟隨；存成 FollowCamera Prefab，場景放的是它的實例）----
        var cam = Camera.main;
        GameObject cameraGo = cam != null ? cam.gameObject : new GameObject(CameraObjectName);
        cameraGo.name = CameraObjectName;
        cameraGo.transform.position = playerGo.transform.position + new Vector3(0f, 1f, -10f);
        ConfigureFollowCamera(cameraGo, true);

        // 先存成 Prefab 再綁定玩家：對場景物件的引用會保留成這個實例的 override
        if (SaveCameraAsPrefabAndConnect(cameraGo) != null)
            BindCameraToPlayer(cameraGo, playerGo.GetComponent<PlayerController2D>());

        BuildHintCanvas();

        EditorSceneManager.SaveScene(scene, ScenePath);
    }

    /// <summary>放置平台 Prefab 實例；size 有值時覆寫外觀與碰撞箱尺寸。</summary>
    private static void PlacePlatform(GameObject prefab, Vector2 position, Vector2? size)
    {
        var go = InstantiateAt(prefab, position);
        if (size.HasValue)
        {
            go.GetComponent<SpriteRenderer>().size = size.Value;
            go.GetComponent<BoxCollider2D>().size = size.Value;
        }
    }

    private static GameObject InstantiateAt(GameObject prefab, Vector3 position)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = position;
        return go;
    }

    /// <summary>畫面左上角的操作說明（Overlay Canvas + TMP，中文字型避免 □□□）。</summary>
    private static void BuildHintCanvas()
    {
        var canvasGo = new GameObject("HintCanvas",
            typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var textGo = new GameObject("HintText", typeof(RectTransform));
        textGo.transform.SetParent(canvasGo.transform, false);
        var rt = (RectTransform)textGo.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(24f, -20f);
        rt.sizeDelta = new Vector2(1400f, 200f);

        var tmp = textGo.AddComponent<TextMeshProUGUI>();
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (font != null) tmp.font = font; // 找不到中文字型時退回 TMP 預設（中文可能顯示為方框）
        else Debug.LogWarning("[SideActionSetupTool] 找不到中文字型 " + FontAssetPath + "，操作說明的中文可能顯示為方框。");
        tmp.fontSize = 28f;
        tmp.color = new Color(1f, 1f, 1f, 0.85f);
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.raycastTarget = false;
        tmp.text =
            "A / D 或 ← → 移動　　Space 跳躍　　W / ↑ 站立　　S / ↓ 趴下\n" +
            "Shift 或 L 衝刺（空中可再衝一次，著地 / 趴牆回復；衝刺中跳躍 = 衝刺跳）\n" +
            "J 或 X 揮砍　　K 或 C 投擲　　趴下 + 跳躍：在單向平台上向下落\n" +
            "按住 I 或 V 格檔：防禦半圓跟著方向鍵轉（可同時按兩鍵取斜向）\n" +
            "　　擋下扇形內的攻擊 → 不受傷，改為隨力道往斜上方彈飛\n" +
            "空中貼牆按住方向鍵：趴牆（停留過久會滑落）　　趴牆 + 跳躍：蹬牆跳\n" +
            "水藍色地面 = 冰面（滑行、略為加速）　　低矮通道要趴著通過\n" +
            "紅色火柴人 = 布娃娃敵人：會追你、跳躍、抬腿踢你，打死後會癱軟在地板上";
    }

    #endregion
}
