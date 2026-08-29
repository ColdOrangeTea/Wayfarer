using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 一鍵產生「布娃娃火柴人敵人」的 Prefab 與參數資產，共兩種變體（同一具骨架、同一套 AI，只差在參數設定表）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 使用方式：
///   Unity 選單 → Tools → SideAction → 生成 Ragdoll 敵人 (Generate Ragdoll Enemy Prefab + Config)
///   Unity 選單 → Tools → SideAction → 生成 Ragdoll 行走敵人 (Generate Walking Ragdoll Enemy)
///   Unity 選單 → Tools → SideAction → 在目前場景放置 Ragdoll 敵人 (Place Ragdoll Enemy in Current Scene)
///   Unity 選單 → Tools → SideAction → 在目前場景放置 Ragdoll 行走敵人 (Place Walking Ragdoll Enemy in Current Scene)
///   Unity 選單 → Tools → SideAction → 重設 Ragdoll 敵人參數為預設值 (Reset Ragdoll Enemy Configs)
///
/// 產出：
///   Assets/Prefabs/SideAction/RagdollEnemy.prefab   ＋ Assets/Data/SideAction/RagdollEnemyConfig.asset
///       暗紅色的「拖行殭屍」：腿只做正弦擺盪、膝蓋永遠半彎、腳會滑步，全身鬆垮拖沓。
///   Assets/Prefabs/SideAction/RagdollWalker.prefab  ＋ Assets/Data/SideAction/RagdollWalkerConfig.asset
///       靛藍色的「正常行走敵人」：步態相位由實際位移推進，落腳點用二連桿 IK 反解，
///       支撐腳踩住地面不打滑、膝蓋會伸直、骨盆隨步伐起伏、手腳反向擺動。
///   兩者骨架相同：圓頭 + 軀幹 + 骨盆 + 雙手雙腳共 11 個剛體，以 HingeJoint2D 串成火柴人；
///       掛 RagdollBody2D（姿勢驅動）、RagdollEnemyController（AI）、Damageable（生命）、
///       EnemyKickHitbox（踢擊判定，在前側小腿上）。
///   並自動補齊專案 Layer：Ground / OneWayPlatform（沿用 SideActionSetupTool 的實作）
///
/// 行為（兩者共用）：會巡邏、發現玩家後追擊、進入距離後踢擊，遇障礙或玩家在高處會跳躍；沒有蹲下動作。
///       全身動作由關節扭力驅動（不是播動畫），所以帶慣性、會晃會甩；死亡後全身癱軟在地板上。
///
/// 參數預設值封存在本檔的 ApplyZombiePreset / ApplyWalkerPreset —— 場上調壞了可用
/// 「重設 Ragdoll 敵人參數為預設值」一鍵還原兩種手感。
///
/// 可重複執行：會覆蓋更新既有產出（GUID 不變，引用不會斷）；已存在的參數設定表不會被覆蓋（保留使用者調參）。
/// </summary>
public static class RagdollEnemySetupTool
{
    private const string PrefabDir = "Assets/Prefabs/SideAction";
    private const string DataDir = "Assets/Data/SideAction";

    private const string PrefabPath = PrefabDir + "/RagdollEnemy.prefab";
    private const string ConfigPath = DataDir + "/RagdollEnemyConfig.asset";
    private const string WalkerPrefabPath = PrefabDir + "/RagdollWalker.prefab";
    private const string WalkerConfigPath = DataDir + "/RagdollWalkerConfig.asset";

    private const string GroundLayerName = "Ground";
    private const string OneWayLayerName = "OneWayPlatform";

    // ---- 外觀（深色背景下與白色玩家區隔）----
    // 殭屍：暗紅色
    private static readonly Color ZombieFrontColor = new Color(0.86f, 0.27f, 0.30f); // 前側部位（較亮）
    private static readonly Color ZombieBackColor = new Color(0.52f, 0.16f, 0.19f);  // 後側部位（較暗，做出前後層次）
    private static readonly Color ZombieCoreColor = new Color(0.78f, 0.23f, 0.26f);  // 頭 / 軀幹 / 骨盆
    // 行走敵人：靛藍色（一眼分辨得出是不同的敵人）
    private static readonly Color WalkerFrontColor = new Color(0.36f, 0.60f, 0.92f);
    private static readonly Color WalkerBackColor = new Color(0.20f, 0.34f, 0.56f);
    private static readonly Color WalkerCoreColor = new Color(0.30f, 0.50f, 0.80f);

    // ---- 骨架尺寸（世界單位；根物件原點 = 腳底，全高約 1.75，與玩家 1.6 相近）----
    private const float GravityScale = 2.5f;   // 全身共用的重力倍率
    private const float LimbDrag = 0.05f;      // 線性阻力（空氣阻力感，抑制亂飛）
    private const float LimbAngularDrag = 1.2f;// 角阻力（抑制四肢無限旋轉）

    private static readonly Vector2 HipPos = new Vector2(0f, 0.80f);
    private static readonly Vector2 HipSize = new Vector2(0.26f, 0.20f);
    private static readonly Vector2 TorsoPos = new Vector2(0f, 1.08f);
    private static readonly Vector2 TorsoSize = new Vector2(0.20f, 0.52f);
    private const float HeadDiameter = 0.42f;
    private static readonly Vector2 HeadPos = new Vector2(0f, 1.54f);

    private static readonly Vector2 ArmUpperSize = new Vector2(0.11f, 0.32f);
    private static readonly Vector2 ArmLowerSize = new Vector2(0.10f, 0.32f);
    private const float ArmOffsetX = 0.10f;
    private static readonly Vector2 ArmUpperPos = new Vector2(ArmOffsetX, 1.12f);
    private static readonly Vector2 ArmLowerPos = new Vector2(ArmOffsetX, 0.80f);

    private static readonly Vector2 LegUpperSize = new Vector2(0.13f, 0.36f);
    private static readonly Vector2 LegLowerSize = new Vector2(0.12f, 0.36f);
    private const float LegOffsetX = 0.07f;
    private static readonly Vector2 LegUpperPos = new Vector2(LegOffsetX, 0.53f);
    private static readonly Vector2 LegLowerPos = new Vector2(LegOffsetX, 0.18f);

    // ---- 質量（骨盆最重：移動與平衡都以它為施力點）----
    private const float HipMass = 2.0f;
    private const float TorsoMass = 1.5f;
    private const float HeadMass = 0.6f;
    private const float ArmUpperMass = 0.20f;
    private const float ArmLowerMass = 0.15f;
    private const float LegUpperMass = 0.35f;
    private const float LegLowerMass = 0.25f;

    // ---- 顯示排序（後側肢體在身體後面、前側在前面）----
    private const int BackOrder = 4;
    private const int CoreOrder = 6;
    private const int HeadOrder = 7;
    private const int FrontOrder = 8;

    // ---- 關節可動範圍（度；刻意給得寬鬆，動作才自由）----
    private static readonly Vector2 TorsoLimit = new Vector2(-45f, 45f);
    private static readonly Vector2 HeadLimit = new Vector2(-40f, 40f);
    private static readonly Vector2 ShoulderLimit = new Vector2(-150f, 150f);
    private static readonly Vector2 ElbowLimit = new Vector2(-120f, 120f);
    private static readonly Vector2 HipJointLimit = new Vector2(-110f, 110f);
    private static readonly Vector2 KneeLimit = new Vector2(-115f, 115f);

    #region 敵人變體定義

    /// <summary>一種敵人變體：骨架完全相同，只差在配色與參數設定表（含步態模式）。</summary>
    private class EnemyVariant
    {
        public string displayName;   // 對話框顯示用
        public string rootName;      // Prefab 根物件名稱
        public string prefabPath;
        public string configPath;
        public Color frontColor;
        public Color backColor;
        public Color coreColor;
        public bool isWalkGait;      // 只影響對話框說明文字，實際步態以參數設定表為準
        public System.Action<RagdollEnemyConfigData> applyPreset; // 建立 / 重設時套用的預設值
    }

    private static readonly EnemyVariant Zombie = new EnemyVariant
    {
        displayName = "Ragdoll 殭屍敵人（拖行）",
        rootName = "RagdollEnemy",
        prefabPath = PrefabPath,
        configPath = ConfigPath,
        frontColor = ZombieFrontColor,
        backColor = ZombieBackColor,
        coreColor = ZombieCoreColor,
        isWalkGait = false,
        applyPreset = ApplyZombiePreset,
    };

    private static readonly EnemyVariant Walker = new EnemyVariant
    {
        displayName = "Ragdoll 行走敵人（正常步行）",
        rootName = "RagdollWalker",
        prefabPath = WalkerPrefabPath,
        configPath = WalkerConfigPath,
        frontColor = WalkerFrontColor,
        backColor = WalkerBackColor,
        coreColor = WalkerCoreColor,
        isWalkGait = true,
        applyPreset = ApplyWalkerPreset,
    };

    #endregion

    #region 參數預設值（封存兩種手感，調壞了可一鍵還原）

    /// <summary>
    /// 殭屍手感（初版布娃娃敵人的完整參數封存）：
    /// 走路只是大腿正弦擺盪、膝蓋永遠半彎，腳沒有踩點所以會滑步，全身鬆垮拖沓 —— 這就是「殭屍感」的來源。
    /// </summary>
    private static void ApplyZombiePreset(RagdollEnemyConfigData c)
    {
        if (c == null) return;

        // 移動
        c.moveSpeed = 3.2f;
        c.groundAccelGain = 22f;
        c.airAccelGain = 5f;
        c.maxMoveForce = 260f;
        c.maxFallSpeed = 18f;
        // 站立支撐
        c.rideHeight = 0.80f;
        c.rideSpringStrength = 1500f;
        c.rideSpringDamper = 100f;
        c.rideProbeExtra = 0.35f;
        c.groundedTolerance = 0.18f;
        // 平衡
        c.uprightStiffness = 1400f;
        c.uprightDamping = 60f;
        c.leanAngle = 13f;
        c.maxTiltAngle = 42f;
        // 跳躍
        c.jumpSpeed = 9f;
        c.jumpSpringDisableTime = 0.25f;
        c.jumpCooldown = 0.9f;
        c.obstacleProbeDistance = 0.6f;
        c.jumpChaseHeight = 1.3f;
        // 偵測 / AI
        c.detectRange = 9f;
        c.loseRange = 13f;
        c.verticalDetectRange = 4.5f;
        c.patrolRange = 4f;
        c.patrolPauseTime = 1.2f;
        // 踢擊
        c.kickRange = 1.25f;
        c.kickVerticalRange = 1.2f;
        c.kickWindupTime = 0.18f;
        c.kickStrikeTime = 0.14f;
        c.kickRecoverTime = 0.26f;
        c.kickCooldown = 0.9f;
        c.kickLungeSpeed = 2.2f;
        c.kickStiffnessScale = 3f;
        c.kickWindupThighAngle = -32f;
        c.kickWindupKneeAngle = -78f;
        c.kickThighAngle = 82f;
        c.kickKneeAngle = -6f;
        // 步態
        c.gaitMode = RagdollGaitMode.Zombie;
        // 動作姿勢
        c.walkCycleSpeed = 7.5f;
        c.walkThighSwing = 34f;
        c.walkKneeBend = 46f;
        c.walkArmSwing = 28f;
        c.walkElbowBend = 24f;
        c.idleSwayAngle = 6f;
        c.idleSwaySpeed = 1.6f;
        c.airThighAngle = 28f;
        c.airKneeBend = -58f;
        c.airArmAngle = -42f;
        // 鬆散度：1 = 原本那種軟趴趴的布娃娃感
        c.limbStiffnessScale = 1f;
        // 受擊 / 死亡
        c.staggerTime = 0.35f;
        c.staggerStiffnessScale = 0.22f;
        c.deathImpulseSpeed = 3.5f;
        c.deathSpinSpeed = 220f;
        c.corpseLinearDrag = 0.6f;
        c.corpseAngularDrag = 1.5f;
        c.corpseDestroyDelay = -1f;
    }

    /// <summary>
    /// 正常行走的手感：以殭屍為基底，改成走得像個活人 ——
    ///   步態換成 Walk（落腳點 IK、支撐腳不打滑）、全身扭力調硬（不再軟趴趴）、
    ///   骨盆更挺（uprightStiffness 提高、maxTiltAngle 收緊）、速度放慢到步伐跟得上的程度。
    /// 站立高度 0.78 是刻意留的餘裕：完全站直是 0.81，留一點屈膝空間腿才構得到最前 / 最後的落腳點。
    /// </summary>
    private static void ApplyWalkerPreset(RagdollEnemyConfigData c)
    {
        if (c == null) return;

        ApplyZombiePreset(c); // 先套殭屍那份，再覆寫「走得正常」需要改的部分

        // 移動：慢一點才走得穩，加速度拉高讓起步俐落
        c.moveSpeed = 1.8f;
        c.groundAccelGain = 30f;
        c.airAccelGain = 6f;
        c.maxMoveForce = 300f;
        // 站立支撐：略降站高留屈膝空間；彈簧加硬才跟得上走路的重心起伏
        c.rideHeight = 0.78f;
        c.rideSpringStrength = 1800f;
        c.rideSpringDamper = 130f;
        c.groundedTolerance = 0.20f;
        // 平衡：站得更挺、不准歪太多
        c.uprightStiffness = 2400f;
        c.uprightDamping = 95f;
        c.leanAngle = 6f;
        c.maxTiltAngle = 24f;
        // AI：走得慢，偵測距離放大一點才追得到
        c.detectRange = 10f;
        c.loseRange = 14f;
        c.patrolRange = 5f;
        c.patrolPauseTime = 1f;
        // 步態：正常行走
        c.gaitMode = RagdollGaitMode.Walk;
        c.strideLength = 0.95f;          // 一個週期（左右各一步）前進 0.95 → 約每秒 1.9 個週期
        c.stanceRatio = 0.62f;
        c.stepHeight = 0.14f;
        c.footForwardBias = 0.04f;
        c.legExtendRatio = 0.97f;
        c.bodyBobAmount = 0.06f;
        c.idleFootSpacing = 0.14f;
        c.stanceLegStiffnessScale = 1.5f;
        c.walkTorsoAngle = 5f;
        // 姿勢：手臂擺動收斂一點，待機晃動變小（不再像喪屍搖晃）
        c.walkArmSwing = 26f;
        c.walkElbowBend = 22f;
        c.idleSwayAngle = 3f;
        c.idleSwaySpeed = 1.4f;
        // 鬆散度：全身加硬，動作才乾淨俐落（仍保留布娃娃的物理反應）
        c.limbStiffnessScale = 1.8f;
        // 受擊：硬直短一點、沒那麼軟
        c.staggerTime = 0.3f;
        c.staggerStiffnessScale = 0.3f;
    }

    #endregion

    #region 選單

    [MenuItem("Tools/SideAction/生成 Ragdoll 敵人 (Generate Ragdoll Enemy Prefab + Config)")]
    public static void Generate()
    {
        GenerateVariant(Zombie);
    }

    [MenuItem("Tools/SideAction/生成 Ragdoll 行走敵人 (Generate Walking Ragdoll Enemy)")]
    public static void GenerateWalker()
    {
        GenerateVariant(Walker);
    }

    [MenuItem("Tools/SideAction/在目前場景放置 Ragdoll 敵人 (Place Ragdoll Enemy in Current Scene)")]
    public static void PlaceInScene()
    {
        PlaceVariantInScene(Zombie);
    }

    [MenuItem("Tools/SideAction/在目前場景放置 Ragdoll 行走敵人 (Place Walking Ragdoll Enemy in Current Scene)")]
    public static void PlaceWalkerInScene()
    {
        PlaceVariantInScene(Walker);
    }

    [MenuItem("Tools/SideAction/重設 Ragdoll 敵人參數為預設值 (Reset Ragdoll Enemy Configs)")]
    public static void ResetConfigs()
    {
        if (!EditorUtility.DisplayDialog("重設 Ragdoll 敵人參數",
            "會把下列兩份參數設定表還原成程式碼裡封存的預設值，你目前的調參會消失：\n\n" +
            ConfigPath + "（殭屍拖行）\n" +
            WalkerConfigPath + "（正常行走）\n\n確定要還原嗎？", "還原", "取消")) return;

        int count = 0;
        count += ResetConfig(Zombie) ? 1 : 0;
        count += ResetConfig(Walker) ? 1 : 0;

        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("重設 Ragdoll 敵人參數", "已還原 " + count + " 份參數設定表。", "OK");
    }

    /// <summary>把單一變體的參數設定表還原成封存的預設值（資產不存在時建立一份）。</summary>
    private static bool ResetConfig(EnemyVariant variant)
    {
        SideActionSetupTool.EnsureFolder(DataDir);

        var config = AssetDatabase.LoadAssetAtPath<RagdollEnemyConfigData>(variant.configPath);
        if (config == null)
        {
            config = CreateConfig(variant);
            if (config == null) return false;
        }
        else
        {
            variant.applyPreset(config);
            EditorUtility.SetDirty(config);
        }
        return true;
    }

    #endregion

    #region 產生流程

    /// <summary>產生指定變體並跳出結果對話框。</summary>
    private static void GenerateVariant(EnemyVariant variant)
    {
        GameObject prefab = BuildEnemyPrefab(variant);
        if (prefab != null) Selection.activeObject = prefab;

        bool isWalker = variant.isWalkGait;
        EditorUtility.DisplayDialog(variant.displayName,
            "產生完成！\n\n" +
            "Prefab：" + variant.prefabPath + "\n" +
            "參數設定表：" + variant.configPath + "\n\n" +
            "放進場景：Tools → SideAction → 在目前場景放置" +
            (isWalker ? " Ragdoll 行走敵人" : " Ragdoll 敵人") + "\n" +
            "（或直接把 Prefab 拖進場景，原點對齊地面即可）\n\n" +
            "行為：巡邏 → 發現玩家追擊 → 近距離踢擊，遇障礙 / 玩家在高處會跳；\n" +
            "被打會東倒西歪，死亡後全身癱軟在地板上。\n\n" +
            (isWalker
                ? "步態：Walk —— 支撐腳踩住地面不打滑、膝蓋會伸直、骨盆隨步伐起伏。\n" +
                  "走相不對就調 strideLength（步幅）、stanceRatio（支撐相比例）、\n" +
                  "stepHeight（抬腳高度）、bodyBobAmount（重心起伏）。"
                : "步態：Zombie —— 腿只做正弦擺盪、膝蓋永遠半彎，會滑步的拖行感。\n" +
                  "手感調整都在參數設定表，鬆散度看 limbStiffnessScale。"), "OK");
    }

    /// <summary>
    /// 載入既有的敵人 Prefab，不存在時就產生一份（不跳對話框）。
    /// 供 SideActionSetupTool 建立範例場景時重用。
    /// </summary>
    public static GameObject EnsureEnemyPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        return prefab != null ? prefab : BuildEnemyPrefab(Zombie);
    }

    /// <summary>
    /// 載入既有的行走敵人 Prefab，不存在時就產生一份（不跳對話框）。
    /// 供其他工具 / 場景生成流程重用。
    /// </summary>
    public static GameObject EnsureWalkerPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WalkerPrefabPath);
        return prefab != null ? prefab : BuildEnemyPrefab(Walker);
    }

    /// <summary>實際產生流程（資料夾 / Layer / 參數資產 / Prefab），存回同一路徑，GUID 不變。</summary>
    private static GameObject BuildEnemyPrefab(EnemyVariant variant)
    {
        SideActionSetupTool.EnsureFolder(PrefabDir);
        SideActionSetupTool.EnsureFolder(DataDir);

        int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayerName);
        int oneWayLayer = SideActionSetupTool.EnsureLayer(OneWayLayerName);
        int groundMask = (1 << groundLayer) | (1 << oneWayLayer);

        RagdollEnemyConfigData config = LoadOrCreateConfig(variant);
        GameObject prefab = CreateEnemyPrefab(variant, config, groundMask);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return prefab;
    }

    /// <summary>把指定變體放進目前場景（放在 Scene 視窗看的位置）。</summary>
    private static void PlaceVariantInScene(EnemyVariant variant)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(variant.prefabPath);
        if (prefab == null)
        {
            if (!EditorUtility.DisplayDialog(variant.displayName,
                "還沒有 " + variant.prefabPath + "。\n要現在產生嗎？", "產生", "取消")) return;

            GenerateVariant(variant);
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(variant.prefabPath);
            if (prefab == null)
            {
                Debug.LogWarning("[RagdollEnemySetupTool] Prefab 產生失敗，無法放置到場景：" + variant.prefabPath);
                return;
            }
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            EditorUtility.DisplayDialog(variant.displayName, "找不到已開啟的場景，請先開啟要放置的場景再執行。", "OK");
            return;
        }

        // 放在 Scene 視窗目前看的位置（沒有 Scene 視窗時放在原點），z 一律歸零
        Vector3 position = Vector3.zero;
        var view = SceneView.lastActiveSceneView;
        if (view != null) position = view.pivot;
        position.z = 0f;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = position;
        Undo.RegisterCreatedObjectUndo(instance, "Place " + variant.rootName);

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = instance;

        Debug.Log("[RagdollEnemySetupTool] 已在 " + position + " 放置 " + variant.displayName +
            "（根物件原點 = 腳底，請對齊地面）。場景記得存檔。");
    }

    #endregion

    #region 參數資產

    /// <summary>載入或建立參數設定表。已存在時直接沿用（不覆蓋使用者的調參）。</summary>
    private static RagdollEnemyConfigData LoadOrCreateConfig(EnemyVariant variant)
    {
        var config = AssetDatabase.LoadAssetAtPath<RagdollEnemyConfigData>(variant.configPath);
        return config != null ? config : CreateConfig(variant);
    }

    /// <summary>建立新的參數設定表並套上該變體的預設值。</summary>
    private static RagdollEnemyConfigData CreateConfig(EnemyVariant variant)
    {
        var config = ScriptableObject.CreateInstance<RagdollEnemyConfigData>();
        if (config == null)
        {
            Debug.LogWarning("[RagdollEnemySetupTool] 建立參數設定表失敗：" + variant.configPath);
            return null;
        }

        variant.applyPreset(config);
        AssetDatabase.CreateAsset(config, variant.configPath);
        return config;
    }

    #endregion

    #region Prefab 生成

    /// <summary>建立整具火柴人骨架並存成 Prefab（存回同一路徑，GUID 不變）。</summary>
    private static GameObject CreateEnemyPrefab(EnemyVariant variant, RagdollEnemyConfigData config, int groundMask)
    {
        var root = new GameObject(variant.rootName,
            typeof(RagdollBody2D), typeof(Damageable), typeof(RagdollEnemyController));

        Color front = variant.frontColor;
        Color back = variant.backColor;
        Color core = variant.coreColor;

        // ---- 身體部位（先全部建立，再串關節）----
        // 後側肢體先建立 → 排序在後面，看起來在身體後方
        Rigidbody2D hip = CreatePart(root.transform, "Hip", HipPos, HipSize, HipMass, CoreOrder, core, PartShape.CapsuleHorizontal);
        Rigidbody2D torso = CreatePart(root.transform, "Torso", TorsoPos, TorsoSize, TorsoMass, CoreOrder, core, PartShape.CapsuleVertical);
        Rigidbody2D head = CreatePart(root.transform, "Head", HeadPos, new Vector2(HeadDiameter, HeadDiameter), HeadMass, HeadOrder, core, PartShape.Circle);

        Rigidbody2D armUpperBack = CreatePart(root.transform, "ArmUpperBack", Mirror(ArmUpperPos), ArmUpperSize, ArmUpperMass, BackOrder, back, PartShape.CapsuleVertical);
        Rigidbody2D armLowerBack = CreatePart(root.transform, "ArmLowerBack", Mirror(ArmLowerPos), ArmLowerSize, ArmLowerMass, BackOrder, back, PartShape.CapsuleVertical);
        Rigidbody2D legUpperBack = CreatePart(root.transform, "LegUpperBack", Mirror(LegUpperPos), LegUpperSize, LegUpperMass, BackOrder, back, PartShape.CapsuleVertical);
        Rigidbody2D legLowerBack = CreatePart(root.transform, "LegLowerBack", Mirror(LegLowerPos), LegLowerSize, LegLowerMass, BackOrder, back, PartShape.CapsuleVertical);

        Rigidbody2D armUpperFront = CreatePart(root.transform, "ArmUpperFront", ArmUpperPos, ArmUpperSize, ArmUpperMass, FrontOrder, front, PartShape.CapsuleVertical);
        Rigidbody2D armLowerFront = CreatePart(root.transform, "ArmLowerFront", ArmLowerPos, ArmLowerSize, ArmLowerMass, FrontOrder, front, PartShape.CapsuleVertical);
        Rigidbody2D legUpperFront = CreatePart(root.transform, "LegUpperFront", LegUpperPos, LegUpperSize, LegUpperMass, FrontOrder, front, PartShape.CapsuleVertical);
        Rigidbody2D legLowerFront = CreatePart(root.transform, "LegLowerFront", LegLowerPos, LegLowerSize, LegLowerMass, FrontOrder, front, PartShape.CapsuleVertical);

        // 骨盆是移動施力點，用連續碰撞避免高速穿透地形
        hip.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        legLowerFront.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        legLowerBack.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        // ---- 關節（錨點 = 人體上該關節的實際位置，以世界座標指定；建構時根物件在原點，等同上面的座標表）----
        Vector2 waist = TorsoPos + new Vector2(0f, -TorsoSize.y * 0.5f);          // 腰
        Vector2 neck = HeadPos + new Vector2(0f, -HeadDiameter * 0.5f);           // 頸
        Vector2 shoulder = ArmUpperPos + new Vector2(0f, ArmUpperSize.y * 0.5f);  // 肩
        Vector2 elbow = ArmLowerPos + new Vector2(0f, ArmLowerSize.y * 0.5f);     // 肘
        Vector2 hipJoint = LegUpperPos + new Vector2(0f, LegUpperSize.y * 0.5f);  // 髖
        Vector2 knee = LegLowerPos + new Vector2(0f, LegLowerSize.y * 0.5f);      // 膝

        CreateJoint(torso, hip, waist, TorsoLimit);
        CreateJoint(head, torso, neck, HeadLimit);

        CreateJoint(armUpperFront, torso, shoulder, ShoulderLimit);
        CreateJoint(armLowerFront, armUpperFront, elbow, ElbowLimit);
        CreateJoint(armUpperBack, torso, Mirror(shoulder), ShoulderLimit);
        CreateJoint(armLowerBack, armUpperBack, Mirror(elbow), ElbowLimit);

        CreateJoint(legUpperFront, hip, hipJoint, HipJointLimit);
        CreateJoint(legLowerFront, legUpperFront, knee, KneeLimit);
        CreateJoint(legUpperBack, hip, Mirror(hipJoint), HipJointLimit);
        CreateJoint(legLowerBack, legUpperBack, Mirror(knee), KneeLimit);

        // ---- 踢擊判定（掛在前側小腿，判定點在腳掌）----
        var kickPoint = new GameObject("KickPoint").transform;
        kickPoint.SetParent(legLowerFront.transform, false);
        kickPoint.localPosition = new Vector3(0f, -LegLowerSize.y * 0.5f, 0f);

        var kickHitbox = legLowerFront.gameObject.AddComponent<EnemyKickHitbox>();
        var kickSO = new SerializedObject(kickHitbox);
        kickSO.FindProperty("hitPoint").objectReferenceValue = kickPoint;
        kickSO.FindProperty("radius").floatValue = 0.30f;
        kickSO.FindProperty("hitLayer").intValue = ~0; // 全部 Layer（腳本內已排除自己人）
        kickSO.FindProperty("damage").intValue = 1;
        kickSO.FindProperty("knockbackSpeed").floatValue = 7f;
        kickSO.FindProperty("knockbackUpSpeed").floatValue = 5f;
        kickSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 骨架綁定（部位順序必須與 RagdollLimbType 一致）----
        var bodyComponent = root.GetComponent<RagdollBody2D>();
        var bodySO = new SerializedObject(bodyComponent);
        bodySO.FindProperty("hip").objectReferenceValue = hip;

        // 腿部尺寸：直接把建構用的數值寫進去，省得執行時再量（留 0 也會自動量測）
        bodySO.FindProperty("thighLength").floatValue = LegUpperSize.y;
        bodySO.FindProperty("shinLength").floatValue = LegLowerSize.y;
        bodySO.FindProperty("hipPivotOffsetY").floatValue = HipPos.y - hipJoint.y;

        var limbsProp = bodySO.FindProperty("limbs");
        limbsProp.arraySize = 11;
        SetLimb(limbsProp, RagdollLimbType.Hip, hip, null, 1400f, 60f);            // 相對世界水平（維持直立）
        SetLimb(limbsProp, RagdollLimbType.Torso, torso, hip, 700f, 45f);
        SetLimb(limbsProp, RagdollLimbType.Head, head, torso, 350f, 30f);
        SetLimb(limbsProp, RagdollLimbType.ArmUpperFront, armUpperFront, torso, 180f, 20f);
        SetLimb(limbsProp, RagdollLimbType.ArmLowerFront, armLowerFront, armUpperFront, 140f, 16f);
        SetLimb(limbsProp, RagdollLimbType.ArmUpperBack, armUpperBack, torso, 180f, 20f);
        SetLimb(limbsProp, RagdollLimbType.ArmLowerBack, armLowerBack, armUpperBack, 140f, 16f);
        SetLimb(limbsProp, RagdollLimbType.LegUpperFront, legUpperFront, hip, 400f, 32f);
        SetLimb(limbsProp, RagdollLimbType.LegLowerFront, legLowerFront, legUpperFront, 300f, 26f);
        SetLimb(limbsProp, RagdollLimbType.LegUpperBack, legUpperBack, hip, 400f, 32f);
        SetLimb(limbsProp, RagdollLimbType.LegLowerBack, legLowerBack, legUpperBack, 300f, 26f);
        bodySO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 生命（死亡後不隱藏物件，留在場上癱軟）----
        var damageable = root.GetComponent<Damageable>();
        var dmgSO = new SerializedObject(damageable);
        dmgSO.FindProperty("maxHp").intValue = 5;
        dmgSO.FindProperty("invincible").boolValue = false;
        dmgSO.FindProperty("deactivateOnDeath").boolValue = false;
        dmgSO.FindProperty("spriteRenderer").objectReferenceValue = null; // 留空 = 全身一起閃
        dmgSO.FindProperty("flashColor").colorValue = new Color(1f, 0.85f, 0.8f);
        dmgSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 控制器 ----
        var controller = root.GetComponent<RagdollEnemyController>();
        var ctrlSO = new SerializedObject(controller);
        ctrlSO.FindProperty("config").objectReferenceValue = config;
        ctrlSO.FindProperty("body").objectReferenceValue = bodyComponent;
        ctrlSO.FindProperty("damageable").objectReferenceValue = damageable;
        ctrlSO.FindProperty("kickHitbox").objectReferenceValue = kickHitbox;
        ctrlSO.FindProperty("target").objectReferenceValue = null; // 場景物件無法存進 Prefab，改用自動尋找
        ctrlSO.FindProperty("autoFindPlayer").boolValue = true;
        ctrlSO.FindProperty("groundLayer").intValue = groundMask;
        ctrlSO.ApplyModifiedPropertiesWithoutUndo();

        var asset = PrefabUtility.SaveAsPrefabAsset(root, variant.prefabPath);
        if (asset == null)
            Debug.LogWarning("[RagdollEnemySetupTool] Prefab 儲存失敗：" + variant.prefabPath + "，請確認資料夾權限或 Console 其他錯誤訊息。");
        Object.DestroyImmediate(root);
        return asset;
    }

    /// <summary>寫入單一部位的驅動設定（陣列索引 = RagdollLimbType 的數值）。</summary>
    private static void SetLimb(SerializedProperty limbsProp, RagdollLimbType type,
        Rigidbody2D body, Rigidbody2D parent, float stiffness, float damping)
    {
        int index = (int)type;
        if (index < 0 || index >= limbsProp.arraySize)
        {
            Debug.LogWarning("[RagdollEnemySetupTool] 部位索引超出範圍：" + type);
            return;
        }

        var element = limbsProp.GetArrayElementAtIndex(index);
        element.FindPropertyRelative("type").enumValueIndex = index;
        element.FindPropertyRelative("body").objectReferenceValue = body;
        element.FindPropertyRelative("parentBody").objectReferenceValue = parent;
        element.FindPropertyRelative("stiffness").floatValue = stiffness;
        element.FindPropertyRelative("damping").floatValue = damping;
    }

    private enum PartShape
    {
        CapsuleVertical,   // 直立膠囊（四肢 / 軀幹）
        CapsuleHorizontal, // 橫躺膠囊（骨盆）
        Circle,            // 圓形（頭）
    }

    /// <summary>建立單一身體部位：SpriteRenderer + 碰撞體 + Rigidbody2D。</summary>
    private static Rigidbody2D CreatePart(Transform parent, string name, Vector2 localPos,
        Vector2 size, float mass, int sortingOrder, Color color, PartShape shape)
    {
        var go = new GameObject(name, typeof(SpriteRenderer), typeof(Rigidbody2D));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;

        var sr = go.GetComponent<SpriteRenderer>();
        sr.color = color;
        sr.sortingOrder = sortingOrder;

        if (shape == PartShape.Circle)
        {
            // 內建圓形佔位圖沒有邊框不能用 Sliced，改以縮放調到指定直徑（與專案既有做法一致）
            var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            sr.sprite = knob;
            float knobSize = knob != null ? knob.bounds.size.x : size.x;
            go.transform.localScale = Vector3.one * (size.x / Mathf.Max(knobSize, 0.0001f));

            var circle = go.AddComponent<CircleCollider2D>();
            circle.radius = knobSize * 0.5f; // 本地半徑，縮放後正好等於指定直徑
        }
        else
        {
            var uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"); // 有邊框，可 Sliced
            sr.sprite = uiSprite;
            sr.drawMode = SpriteDrawMode.Sliced;
            sr.size = size;

            var capsule = go.AddComponent<CapsuleCollider2D>();
            capsule.direction = shape == PartShape.CapsuleHorizontal
                ? CapsuleDirection2D.Horizontal
                : CapsuleDirection2D.Vertical;
            capsule.size = size;
        }

        var rb = go.GetComponent<Rigidbody2D>();
        rb.mass = mass;
        rb.gravityScale = GravityScale;
        rb.drag = LimbDrag;
        rb.angularDrag = LimbAngularDrag;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Discrete;
        return rb;
    }

    /// <summary>把部位位置鏡射到身體另一側（前側 / 後側肢體共用同一組座標）。</summary>
    private static Vector2 Mirror(Vector2 position)
    {
        return new Vector2(-position.x, position.y);
    }

    /// <summary>
    /// 建立鉸鏈關節：以「世界座標的關節位置」指定，再各自換算成兩邊剛體的本地錨點
    /// （頭部因為用縮放調整圓形大小，本地座標與世界座標不同比例，一律走世界座標換算才不會錯位）。
    /// 連接錨點由目前的靜止姿勢換算（Prefab 是站直姿勢，所以關節角度基準就是站直）。
    /// 可動範圍刻意給得寬鬆，讓四肢能大幅擺動 → 布娃娃的自由感。
    /// </summary>
    private static HingeJoint2D CreateJoint(Rigidbody2D child, Rigidbody2D connected, Vector2 worldAnchor, Vector2 limit)
    {
        var joint = child.gameObject.AddComponent<HingeJoint2D>();
        joint.connectedBody = connected;
        joint.autoConfigureConnectedAnchor = false;
        joint.anchor = child.transform.InverseTransformPoint(worldAnchor);
        joint.connectedAnchor = connected.transform.InverseTransformPoint(worldAnchor);

        joint.useMotor = false;   // 驅動一律用扭力（RagdollBody2D），馬達會讓動作變得太機械
        joint.useLimits = true;
        joint.limits = new JointAngleLimits2D { min = limit.x, max = limit.y };
        joint.enableCollision = false;
        joint.breakForce = Mathf.Infinity;
        joint.breakTorque = Mathf.Infinity;
        return joint;
    }

    #endregion
}
