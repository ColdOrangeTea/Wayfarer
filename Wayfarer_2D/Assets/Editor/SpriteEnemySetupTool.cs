using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 一鍵產生「序列圖敵人」的 Prefab 與參數資產。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   Assets/Prefabs/SideAction/SpriteEnemy.prefab ＋ Assets/Data/SideAction/SpriteEnemyConfig.asset
///   Prefab 結構（根物件原點 = 腳底，方便直接對齊地面）：
///     SpriteEnemy      Rigidbody2D + CapsuleCollider2D + Damageable + SpriteEnemyController
///     ├ Visual         SpriteRenderer + SpriteSequenceAnimator（2D 序列圖的外觀）
///     ├ AttackHitbox   EnemyKickHitbox（撲擊時才生效的傷害判定，沿用專案既有組件）
///     └ GroundCheck    著地判定點
///   並自動補齊專案 Layer：Ground / OneWayPlatform（沿用 SideActionSetupTool 的實作）
///
/// 行為：巡邏 → 發現玩家追擊 → 進入距離後發動四階段攻擊
///       （① 煞停在原地蓄力 → ② 微微往後位移 → ③ 往前撲擊並開判定 → ④ 收招後搖）。
///       走到平台邊緣或撞牆會停下轉身；被打會硬直，死亡播死亡動畫後依設定清除屍體。
///
/// 外觀：使用 2D 序列圖。剛產生時是紫色佔位方塊，把序列圖填進參數設定表的 animationClips 後就會換成真正的動畫
///       （在設定表的 Inspector 直接把序列圖拖進各段動畫的 frames）。
///
/// 使用方式：
///   Unity 選單 → Tools → SideAction → 生成 序列圖敵人 (Generate Sprite Enemy Prefab + Config)
///   Unity 選單 → Tools → SideAction → 在目前場景放置 序列圖敵人 (Place Sprite Enemy in Current Scene)
///   Unity 選單 → Tools → SideAction → 重設 序列圖敵人參數為預設值 (Reset Sprite Enemy Config)
///
/// 可重複執行：會覆蓋更新既有產出（存回同一路徑，GUID 不變，引用不會斷）；
///             已存在的參數設定表不會被覆蓋（保留使用者調參與已填的序列圖）。
/// </summary>
public static class SpriteEnemySetupTool
{
    public const string PrefabPath = PrefabDir + "/SpriteEnemy.prefab";
    public const string ConfigPath = DataDir + "/SpriteEnemyConfig.asset";

    private const string PrefabDir = "Assets/Prefabs/SideAction";
    private const string DataDir = "Assets/Data/SideAction";

    private const string GroundLayerName = "Ground";
    private const string OneWayLayerName = "OneWayPlatform";

    private const string RootName = "SpriteEnemy";
    public const string VisualChildName = "Visual";
    private const string HitboxChildName = "AttackHitbox";
    private const string GroundCheckChildName = "GroundCheck";

    // ---- 佔位外觀（紫色，與紅色殭屍 / 藍色行走敵人一眼分得出來）----
    private static readonly Color PlaceholderColor = new Color(0.62f, 0.42f, 0.85f);
    private static readonly Vector2 PlaceholderSize = new Vector2(0.72f, 1.60f);
    private const int VisualSortingOrder = 5;

    // ---- 身體尺寸（世界單位；根物件原點 = 腳底，全高約 1.6，與玩家相近）----
    private static readonly Vector2 ColliderSize = new Vector2(0.55f, 1.55f);
    private static readonly Vector2 ColliderOffset = new Vector2(0f, 0.775f);
    private static readonly Vector3 VisualLocalPos = new Vector3(0f, 0.85f, 0f);
    private static readonly Vector3 HitboxLocalPos = new Vector3(0.95f, 0.85f, 0f);
    private static readonly Vector3 GroundCheckLocalPos = new Vector3(0f, 0.06f, 0f);
    private const float HitboxRadius = 0.55f;
    private const float GroundCheckRadius = 0.14f;

    #region 選單

    [MenuItem("Tools/SideAction/生成 序列圖敵人 (Generate Sprite Enemy Prefab + Config)")]
    public static void Generate()
    {
        GameObject prefab = BuildEnemyPrefab();
        if (prefab == null)
        {
            EditorUtility.DisplayDialog("序列圖敵人", "產生失敗，請看 Console 的錯誤訊息。", "OK");
            return;
        }

        Selection.activeObject = prefab;
        EditorUtility.DisplayDialog("序列圖敵人",
            "產生完成！\n\n" +
            "Prefab：" + PrefabPath + "\n" +
            "參數設定表：" + ConfigPath + "\n\n" +
            "行為：巡邏 → 發現玩家追擊 → 近距離攻擊。\n" +
            "攻擊分四段：① 煞停在原地蓄力 → ② 微微往後位移 → ③ 往前撲擊（判定生效）→ ④ 收招後搖。\n\n" +
            "外觀（2D 序列圖）：現在是紫色佔位方塊。\n" +
            "把序列圖填進參數設定表的 animationClips 就會換成真正的動畫，\n" +
            "在設定表的 Inspector 直接把序列圖拖進各段動畫的 frames。\n\n" +
            "放進場景：Tools → SideAction → 在目前場景放置 序列圖敵人\n" +
            "（或直接把 Prefab 拖進場景，根物件原點 = 腳底，對齊地面即可）。", "OK");
    }

    [MenuItem("Tools/SideAction/在目前場景放置 序列圖敵人 (Place Sprite Enemy in Current Scene)")]
    public static void PlaceInScene()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            if (!EditorUtility.DisplayDialog("序列圖敵人",
                "還沒有 " + PrefabPath + "。\n要現在產生嗎？", "產生", "取消")) return;

            Generate();
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogWarning("[SpriteEnemySetupTool] Prefab 產生失敗，無法放置到場景：" + PrefabPath);
                return;
            }
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            EditorUtility.DisplayDialog("序列圖敵人", "找不到已開啟的場景，請先開啟要放置的場景再執行。", "OK");
            return;
        }

        // 放在 Scene 視窗目前看的位置（沒有 Scene 視窗時放在原點），z 一律歸零
        Vector3 position = Vector3.zero;
        var view = SceneView.lastActiveSceneView;
        if (view != null) position = view.pivot;
        position.z = 0f;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = position;
        Undo.RegisterCreatedObjectUndo(instance, "Place " + RootName);

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = instance;

        Debug.Log("[SpriteEnemySetupTool] 已在 " + position + " 放置序列圖敵人（根物件原點 = 腳底，請對齊地面）。場景記得存檔。");
    }

    [MenuItem("Tools/SideAction/重設 序列圖敵人參數為預設值 (Reset Sprite Enemy Config)")]
    public static void ResetConfig()
    {
        if (!EditorUtility.DisplayDialog("重設 序列圖敵人參數",
            "會把下列參數設定表的「數值」還原成程式碼裡封存的預設值：\n\n" + ConfigPath +
            "\n\n（已經填好的序列圖動畫 animationClips 不會被清掉）\n\n確定要還原嗎？", "還原", "取消")) return;

        SideActionSetupTool.EnsureFolder(DataDir);

        var config = AssetDatabase.LoadAssetAtPath<SpriteEnemyConfigData>(ConfigPath);
        if (config == null)
        {
            config = CreateConfig();
            if (config == null) return;
        }
        else
        {
            ApplyDefaultPreset(config);
            EditorUtility.SetDirty(config);
        }

        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("重設 序列圖敵人參數", "已還原：" + ConfigPath, "OK");
    }

    #endregion

    #region 產生流程

    /// <summary>
    /// 載入既有的序列圖敵人 Prefab，不存在時就產生一份（不跳對話框）。
    /// 供其他工具 / 場景生成流程重用。
    /// </summary>
    public static GameObject EnsureEnemyPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        return prefab != null ? prefab : BuildEnemyPrefab();
    }

    /// <summary>實際產生流程（資料夾 / Layer / 參數資產 / Prefab），存回同一路徑，GUID 不變。</summary>
    private static GameObject BuildEnemyPrefab()
    {
        SideActionSetupTool.EnsureFolder(PrefabDir);
        SideActionSetupTool.EnsureFolder(DataDir);

        int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayerName);
        int oneWayLayer = SideActionSetupTool.EnsureLayer(OneWayLayerName);
        int groundMask = (1 << groundLayer) | (1 << oneWayLayer);

        SpriteEnemyConfigData config = LoadOrCreateConfig();
        GameObject prefab = CreateEnemyPrefab(config, groundMask);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return prefab;
    }

    #endregion

    #region 參數資產

    /// <summary>載入或建立參數設定表。已存在時直接沿用（不覆蓋使用者的調參與已填的序列圖）。</summary>
    private static SpriteEnemyConfigData LoadOrCreateConfig()
    {
        var config = AssetDatabase.LoadAssetAtPath<SpriteEnemyConfigData>(ConfigPath);
        if (config != null)
        {
            // 已存在的設定表只補齊缺少的動畫欄位，數值一律不動
            config.EnsureAnimationClipSlots();
            EditorUtility.SetDirty(config);
            return config;
        }
        return CreateConfig();
    }

    /// <summary>建立新的參數設定表並套上封存的預設值。</summary>
    private static SpriteEnemyConfigData CreateConfig()
    {
        var config = ScriptableObject.CreateInstance<SpriteEnemyConfigData>();
        if (config == null)
        {
            Debug.LogWarning("[SpriteEnemySetupTool] 建立參數設定表失敗：" + ConfigPath);
            return null;
        }

        ApplyDefaultPreset(config);
        AssetDatabase.CreateAsset(config, ConfigPath);
        return config;
    }

    /// <summary>
    /// 封存的預設手感：走路慢、攻擊前有明顯的煞停與後撤，讓玩家讀得出招。
    /// 調壞了可用「重設 序列圖敵人參數為預設值」一鍵還原。
    /// </summary>
    private static void ApplyDefaultPreset(SpriteEnemyConfigData config)
    {
        if (config == null) return;

        // 移動
        config.patrolSpeed = 1.6f;
        config.chaseSpeed = 3.0f;
        config.acceleration = 26f;
        config.maxFallSpeed = 18f;
        config.gravityScale = 3.5f;

        // 偵測 / AI
        config.detectRange = 8f;
        config.loseRange = 11f;
        config.verticalDetectRange = 3.2f;
        config.requireFacingToDetect = false;
        config.patrolRange = 4f;
        config.patrolPauseTime = 1.0f;

        // 地形偵測
        config.edgeProbeForward = 0.30f;
        config.edgeProbeDepth = 0.70f;
        config.wallProbeDistance = 0.18f;
        config.stopAtEdge = true;

        // 攻擊觸發
        config.attackRange = 1.7f;
        config.attackVerticalRange = 1.3f;
        config.attackCooldown = 1.5f;
        config.requireGroundedToAttack = true;

        // 四階段攻擊：停 → 退 → 撲 → 收
        config.anticipateTime = 0.22f;
        config.backstepDistance = 0.35f;
        config.backstepTime = 0.16f;
        config.lungeSpeed = 8.5f;
        config.lungeTime = 0.20f;
        config.hitWindowDelay = 0.04f;
        config.hitWindowTime = 0.14f;
        config.recoverTime = 0.35f;
        config.attackPhaseTimeFromClip = false;

        // 受擊 / 死亡
        config.staggerTime = 0.28f;
        config.attackInterruptedByDamage = true;
        config.corpseLinearDrag = 6f;
        config.corpseDestroyDelay = 4f;

        // 外觀
        config.spriteFacesRight = true;
        config.visualHeight = 1.7f;
        config.walkAnimFollowsSpeed = true;
        config.walkAnimSpeedRange = new Vector2(0.6f, 1.8f);

        config.EnsureAnimationClipSlots();
    }

    #endregion

    #region Prefab 生成

    /// <summary>建立敵人物件階層並存成 Prefab（存回同一路徑，GUID 不變）。</summary>
    private static GameObject CreateEnemyPrefab(SpriteEnemyConfigData config, int groundMask)
    {
        var root = new GameObject(RootName,
            typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(Damageable), typeof(SpriteEnemyController));

        // ---- 剛體（直立不倒、連續碰撞避免高速撲擊穿牆）----
        var rb = root.GetComponent<Rigidbody2D>();
        rb.gravityScale = config != null ? config.gravityScale : 3.5f;
        rb.freezeRotation = true;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        // ---- 身體碰撞體（原點在腳底，所以要往上偏移半身高）----
        var capsule = root.GetComponent<CapsuleCollider2D>();
        capsule.direction = CapsuleDirection2D.Vertical;
        capsule.size = ColliderSize;
        capsule.offset = ColliderOffset;

        // ---- 外觀：序列圖播放器（還沒有圖時先用紫色佔位方塊）----
        var visual = new GameObject(VisualChildName, typeof(SpriteRenderer), typeof(SpriteSequenceAnimator));
        visual.transform.SetParent(root.transform, false);
        visual.transform.localPosition = VisualLocalPos;

        var sr = visual.GetComponent<SpriteRenderer>();
        sr.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"); // 有邊框，可 Sliced
        sr.drawMode = SpriteDrawMode.Sliced;
        sr.size = PlaceholderSize;
        sr.color = PlaceholderColor;
        sr.sortingOrder = VisualSortingOrder;

        var animator = visual.GetComponent<SpriteSequenceAnimator>();
        var animSO = new SerializedObject(animator);
        animSO.FindProperty("spriteRenderer").objectReferenceValue = sr;
        animSO.FindProperty("defaultClipName").stringValue = SpriteEnemyConfigData.ClipIdle;
        animSO.FindProperty("useUnscaledTime").boolValue = false;
        animSO.FindProperty("clips").arraySize = 0; // 動畫一律由參數設定表提供
        animSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 撲擊判定（沿用專案既有的 EnemyKickHitbox；面向左時由控制器鏡射位置）----
        var hitboxGO = new GameObject(HitboxChildName, typeof(EnemyKickHitbox));
        hitboxGO.transform.SetParent(root.transform, false);
        hitboxGO.transform.localPosition = HitboxLocalPos;

        var hitbox = hitboxGO.GetComponent<EnemyKickHitbox>();
        var hitboxSO = new SerializedObject(hitbox);
        hitboxSO.FindProperty("hitPoint").objectReferenceValue = hitboxGO.transform;
        hitboxSO.FindProperty("radius").floatValue = HitboxRadius;
        hitboxSO.FindProperty("hitLayer").intValue = ~0;
        hitboxSO.FindProperty("damage").intValue = 1;
        hitboxSO.FindProperty("knockbackSpeed").floatValue = 6f;
        hitboxSO.FindProperty("knockbackUpSpeed").floatValue = 3.5f;
        hitboxSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 著地判定點 ----
        var groundCheck = new GameObject(GroundCheckChildName);
        groundCheck.transform.SetParent(root.transform, false);
        groundCheck.transform.localPosition = GroundCheckLocalPos;

        // ---- 生命（死亡後不隱藏物件，留在場上播死亡序列圖）----
        var damageable = root.GetComponent<Damageable>();
        var dmgSO = new SerializedObject(damageable);
        dmgSO.FindProperty("maxHp").intValue = 4;
        dmgSO.FindProperty("invincible").boolValue = false;
        dmgSO.FindProperty("deactivateOnDeath").boolValue = false;
        dmgSO.FindProperty("spriteRenderer").objectReferenceValue = sr;
        dmgSO.FindProperty("flashColor").colorValue = new Color(1f, 0.85f, 0.8f);
        dmgSO.FindProperty("flashDuration").floatValue = 0.12f;
        dmgSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 控制器 ----
        var controller = root.GetComponent<SpriteEnemyController>();
        var ctrlSO = new SerializedObject(controller);
        ctrlSO.FindProperty("config").objectReferenceValue = config;
        ctrlSO.FindProperty("body").objectReferenceValue = rb;
        ctrlSO.FindProperty("bodyCollider").objectReferenceValue = capsule;
        ctrlSO.FindProperty("animator").objectReferenceValue = animator;
        ctrlSO.FindProperty("damageable").objectReferenceValue = damageable;
        ctrlSO.FindProperty("attackHitbox").objectReferenceValue = hitbox;
        ctrlSO.FindProperty("groundCheck").objectReferenceValue = groundCheck.transform;
        ctrlSO.FindProperty("groundCheckRadius").floatValue = GroundCheckRadius;
        ctrlSO.FindProperty("target").objectReferenceValue = null; // 場景物件存不進 Prefab，改用自動尋找
        ctrlSO.FindProperty("autoFindPlayer").boolValue = true;
        ctrlSO.FindProperty("groundLayer").intValue = groundMask;
        ctrlSO.FindProperty("drawGizmos").boolValue = true;
        ctrlSO.ApplyModifiedPropertiesWithoutUndo();

        var asset = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        if (asset == null)
            Debug.LogWarning("[SpriteEnemySetupTool] Prefab 儲存失敗：" + PrefabPath + "，請確認資料夾權限或 Console 其他錯誤訊息。");

        Object.DestroyImmediate(root);
        return asset;
    }

    #endregion
}
