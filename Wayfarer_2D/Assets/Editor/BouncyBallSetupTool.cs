using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 彈力球與球池的一鍵產生工具（EditorWindow）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   Assets/Data/SideAction/BouncyBallConfig.asset          彈力球參數設定表（大小 / 重量 / 彈力 / 摩擦 / 阻力 / 配色）
///   Assets/Data/SideAction/BouncyBall.physicsMaterial2D    球的共用物理材質（彈力與摩擦會自動與設定表同步）
///   Assets/Prefabs/SideAction/BouncyBall.prefab            彈力球 Prefab（CircleCollider2D + Rigidbody2D + BouncyBall2D + Grabbable2D ＋ 外觀子物件 Visual）
///   Assets/Scenes/BallPitSample.unity                      球池測試場景（地板 + 左右高牆 + 斜坡 + 釘板 + 球池生成器 + 三顆示範球
///                                                          + 踩踏練習區（踏腳球 / 攀爬大球）+ 玩家 + 攝影機 + 操作說明）
///   並自動補齊專案 Layer：Ground、BouncyBall（沿用 SideActionSetupTool 的實作）
///
/// 讓玩家踩得上球（三件事缺一不可，本工具會一次處理完）：
///   1. 球放在自己的 BouncyBall Layer 上；
///   2. 把該 Layer 補進 Player.prefab 的 PlayerController2D「地面判定」遮罩
///      （該遮罩同時是牆壁 / 天花板判定的來源，所以補上之後也能貼著大球趴牆、蹬牆跳）；
///   3. 球本身的 BouncyBall2D 在有人踩上來時夾住對方的回彈速度（否則這麼彈的球會把人彈上天）。
///   不想動到玩家 Prefab 可在視窗取消「把球加進玩家的地面判定」。
///   注意：球是自由的動態剛體，踩上去會被擠開、滾走 —— 玩家不保證站得穩，
///   但踩到的瞬間算著地，配合土狼時間可以在球滾掉之後補跳。要做穩固的球平台，
///   把設定表「站穩輔助」的 rideStabilize / rideMassBoost / riderStickAccel 打開即可。
///
/// 使用方式：
///   Unity 選單 → Tools → SideAction → 彈力球與球池 (Bouncy Ball Pit Setup) 開啟本視窗，
///   在視窗內按「生成球池測試場景」即可（缺少的 Prefab / 設定表會一併補齊）。
///   Unity 選單 → Tools → SideAction → 在目前場景放置一顆彈力球 (Place Bouncy Ball in Current Scene)
///
/// 調參：球的手感全部在 BouncyBallConfig.asset 上調（Play 中改也會即時生效，呼叫 BouncyBall2D.ApplyConfig）；
///       單顆球要不一樣，就用該球 BouncyBall2D 上的「個別覆寫」欄位。
///       調壞了可用視窗內的「重設參數設定表為預設值」還原成本檔封存的預設值。
///
/// 可重複執行：Prefab / 設定表 / 材質皆載入後就地更新，存回同一路徑（GUID 不變，引用不會斷）；
///             已存在的設定表預設不覆蓋（保留使用者調參），球池場景則會整份重建並覆寫同一個場景檔。
/// </summary>
public class BouncyBallSetupTool : EditorWindow
{
    #region 路徑與常數

    private const string PrefabDir = "Assets/Prefabs/SideAction";
    private const string DataDir = "Assets/Data/SideAction";
    private const string SceneDir = "Assets/Scenes";

    private const string BallPrefabPath = PrefabDir + "/BouncyBall.prefab";
    private const string ConfigPath = DataDir + "/BouncyBallConfig.asset";
    private const string MaterialPath = DataDir + "/BouncyBall.physicsMaterial2D";
    private const string ScenePath = SceneDir + "/BallPitSample.unity";

    // 重用專案內既有資源（缺少時自動退回自建的簡易版本，不會整個壞掉）
    private const string GroundPrefabPath = PrefabDir + "/GroundPlatform.prefab";
    private const string PlayerPrefabPath = PrefabDir + "/Player.prefab";
    private const string CameraPrefabPath = PrefabDir + "/FollowCamera.prefab";
    private const string FontAssetPath = "Assets/Font/TaipeiSansTCBeta-Regular SDF.asset";

    private const string GroundLayerName = "Ground";
    private const string BallLayerName = "BouncyBall"; // 球自己的 Layer：加進玩家的地面判定才踩得上去
    private const string VisualChildName = "Visual";

    // 場景配色（沿用 SideActionSample 的低彩度深色地形）
    private static readonly Color GroundColor = new Color(0.22f, 0.25f, 0.32f);
    private static readonly Color SlopeColor = new Color(0.28f, 0.31f, 0.38f);
    private static readonly Color PegColor = new Color(0.40f, 0.34f, 0.30f);
    private static readonly Color CameraBgColor = new Color(0.09f, 0.10f, 0.13f);

    private const float CameraViewSize = 9f;

    #endregion

    #region 視窗參數

    // 視窗參數用 [SerializeField]，程式碼重新編譯（domain reload）後才不會被重設
    [SerializeField] private BouncyBallConfigData config;
    [SerializeField] private int initialBallCount = 40;
    [SerializeField] private float pitWidth = 24f;
    [SerializeField] private float pitHeight = 16f;
    [SerializeField] private bool includeSlopes = true;
    [SerializeField] private bool includePegs = true;
    [SerializeField] private bool includePlayer = true;
    [SerializeField] private bool includeSampleBalls = true;
    [SerializeField] private bool includeStepBalls = true;
    [SerializeField] private bool patchPlayerGroundMask = true;
    [SerializeField] private float bounceVelocityThreshold = 0.2f;

    private Vector2 scroll;

    #endregion

    #region 選單與 GUI

    // 註：MenuItem 路徑不要含 & / % / #，那些字元會被 Unity 當成快捷鍵修飾字
    [MenuItem("Tools/SideAction/彈力球與球池 (Bouncy Ball Pit Setup)")]
    public static void Open()
    {
        var window = GetWindow<BouncyBallSetupTool>(true, "彈力球與球池", true);
        window.minSize = new Vector2(430f, 560f);
        window.Show();
    }

    private void OnEnable()
    {
        // 預設值自動帶入專案內既有的設定表
        if (config == null) config = AssetDatabase.LoadAssetAtPath<BouncyBallConfigData>(ConfigPath);
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        EditorGUILayout.HelpBox(
            "產生「可以隨便撞的彈力球」與一個球池測試場景。\n" +
            "球的大小 / 重量 / 彈力 / 摩擦 / 阻力 / 配色全部在參數設定表上調，Play 中改也會即時生效。",
            MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("參數設定表", EditorStyles.boldLabel);
        config = (BouncyBallConfigData)EditorGUILayout.ObjectField(
            new GUIContent("彈力球設定表", "球的手感來源。留空會自動建立 / 載入 " + ConfigPath),
            config, typeof(BouncyBallConfigData), false);

        if (config != null)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField("半徑", config.radius.ToString("0.###") +
                "（隨機 ±" + Mathf.RoundToInt(config.radiusVariation * 100f) + "%）");
            EditorGUILayout.LabelField("重量", config.massMode == Assets.Scripts.SideAction.BallMassMode.ByDensity
                ? "依密度 " + config.density.ToString("0.###") + " → 標準球約 " + config.ResolveMass(config.radius).ToString("0.##")
                : "固定質量 " + config.mass.ToString("0.###"));
            EditorGUILayout.LabelField("彈力 / 摩擦", config.bounciness.ToString("0.##") + " / " + config.friction.ToString("0.##"));
            EditorGUI.indentLevel--;
            EditorGUILayout.HelpBox("要調手感請直接選取設定表資產，在 Inspector 上改（每個欄位都有中文說明）。", MessageType.None);
        }
        else
        {
            EditorGUILayout.HelpBox("尚未指定設定表，按下方按鈕時會自動在 " + ConfigPath + " 建立一份。", MessageType.Warning);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("球池場景", EditorStyles.boldLabel);
        initialBallCount = EditorGUILayout.IntSlider(
            new GUIContent("開場球數", "球池生成器在遊戲開始時灑下的球數（Play 中還可以按鍵補球）。"),
            initialBallCount, 0, 200);
        pitWidth = EditorGUILayout.Slider(
            new GUIContent("球池寬度", "地板寬度（世界單位）。左右牆會貼著這個寬度放。"), pitWidth, 8f, 60f);
        pitHeight = EditorGUILayout.Slider(
            new GUIContent("球池高度", "左右牆的高度。越高球掉落的距離越長，撞擊越激烈。"), pitHeight, 6f, 40f);
        includeSlopes = EditorGUILayout.Toggle(
            new GUIContent("放斜坡", "兩片交錯的斜坡，讓球一路滾落 —— 測試滾動與摩擦。"), includeSlopes);
        includePegs = EditorGUILayout.Toggle(
            new GUIContent("放釘板", "一排菱形障礙（像柏青哥），球掉下來會被打散 —— 測試連續碰撞。"), includePegs);
        includeSampleBalls = EditorGUILayout.Toggle(
            new GUIContent("放三顆示範球", "大鐵球（重、幾乎不彈）／小超彈球／標準球，用來對照參數差異。"), includeSampleBalls);
        includeStepBalls = EditorGUILayout.Toggle(
            new GUIContent("放踩踏練習區", "三顆可以踩上去跳的踏腳球，加一顆貼牆的大球可以趴牆 / 蹬牆跳往上爬。"), includeStepBalls);
        includePlayer = EditorGUILayout.Toggle(
            new GUIContent("放玩家", "放入 Player Prefab，可以直接跑進球池裡把球撞開（缺少 Player Prefab 時自動略過）。"), includePlayer);
        bounceVelocityThreshold = EditorGUILayout.Slider(
            new GUIContent("彈跳門檻", "全域 Physics2D 速度門檻：低於此速度的碰撞不計彈力。調小 = 球會彈更久（Unity 預設 1）。"),
            bounceVelocityThreshold, 0f, 2f);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("玩家踩踏支援", EditorStyles.boldLabel);
        patchPlayerGroundMask = EditorGUILayout.Toggle(
            new GUIContent("把球加進玩家的地面判定",
                "在 Player.prefab 的 PlayerController2D「地面判定」遮罩補上 " + BallLayerName + " Layer。\n" +
                "不加的話，玩家會被球擋住但踩上去不算著地（不能起跳、不能趴牆）。"), patchPlayerGroundMask);
        EditorGUILayout.HelpBox(
            "預設取向：球就是球 —— 很輕、一撞就飛，踩上去的動力會把球擠開、踩滾走，\n" +
            "玩家不保證站得穩，但踩到的瞬間算著地，可以起跳（土狼時間讓球滾走後還能補跳）。\n" +
            "主要旋鈕是設定表的 riderBounceSpeed（踩上去被彈起的上限）；\n" +
            "想要球變成穩固的踏板，再打開「站穩輔助」的 rideStabilize / rideMassBoost / riderStickAccel。",
            MessageType.None);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("產出路徑", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(ConfigPath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(MaterialPath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(BallPrefabPath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(ScenePath, EditorStyles.miniLabel);

        EditorGUILayout.Space();
        if (GUILayout.Button("生成 / 更新 彈力球 Prefab + 參數設定表", GUILayout.Height(30f)))
            GenerateBallAssetsWithDialog();

        if (GUILayout.Button("生成球池測試場景（會另存成 BallPitSample）", GUILayout.Height(38f)))
            BuildBallPitScene();

        EditorGUILayout.Space();
        if (GUILayout.Button("在目前場景放置一顆彈力球"))
            PlaceBallInCurrentScene();

        if (GUILayout.Button("重設參數設定表為預設值"))
            ResetConfigWithDialog();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "球池場景的 Play 操作：\n" +
            "　B 補一顆球（滑鼠位置）　N 爆量灑 20 顆　E 以滑鼠位置炸開附近的球\n" +
            "　R 重置球池　Backspace 清空\n" +
            "　（按鍵可在場景中的 BallPitSpawner 上更改）", MessageType.None);

        EditorGUILayout.EndScrollView();
    }

    [MenuItem("Tools/SideAction/在目前場景放置一顆彈力球 (Place Bouncy Ball in Current Scene)")]
    public static void PlaceBallInCurrentScene()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BallPrefabPath);
        if (prefab == null)
        {
            if (!EditorUtility.DisplayDialog("彈力球",
                "還沒有 " + BallPrefabPath + "。\n要現在產生嗎？", "產生", "取消")) return;

            prefab = GenerateBallAssets(null, true);
            if (prefab == null)
            {
                Debug.LogWarning("[BouncyBallSetupTool] 彈力球 Prefab 產生失敗，無法放置到場景：" + BallPrefabPath);
                return;
            }
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            EditorUtility.DisplayDialog("彈力球", "找不到已開啟的場景，請先開啟要放置的場景再執行。", "OK");
            return;
        }

        // 放在 Scene 視窗目前看的位置（沒有 Scene 視窗時放在原點），z 一律歸零
        Vector3 position = Vector3.zero;
        var view = SceneView.lastActiveSceneView;
        if (view != null) position = view.pivot;
        position.z = 0f;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = position;
        Undo.RegisterCreatedObjectUndo(instance, "Place BouncyBall");

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = instance;

        Debug.Log("[BouncyBallSetupTool] 已在 " + position + " 放置一顆彈力球。場景記得存檔。");
    }

    #endregion

    #region 產生流程

    private void GenerateBallAssetsWithDialog()
    {
        var prefab = GenerateBallAssets(config, patchPlayerGroundMask);
        if (prefab == null) return;

        if (config == null) config = AssetDatabase.LoadAssetAtPath<BouncyBallConfigData>(ConfigPath);
        Selection.activeObject = prefab;

        EditorUtility.DisplayDialog("彈力球",
            "產生完成！\n\n" +
            "Prefab：" + BallPrefabPath + "\n" +
            "參數設定表：" + ConfigPath + "\n" +
            "共用物理材質：" + MaterialPath + "\n" +
            "Layer：" + BallLayerName + (patchPlayerGroundMask ? "（已加入玩家的地面判定，可以踩上去起跳 / 趴牆）" : "") + "\n\n" +
            "球的大小 / 重量 / 彈力 / 摩擦 / 阻力 / 配色都在參數設定表上調，\n" +
            "單顆球要不一樣就用該球 BouncyBall2D 的「個別覆寫」欄位。", "OK");
    }

    /// <summary>
    /// 產生（或就地更新）設定表、共用物理材質與彈力球 Prefab。
    /// 已存在的設定表不覆蓋使用者調參，只補上缺少的圖片與材質引用。
    /// </summary>
    /// <param name="preferredConfig">指定要用的設定表；null 時使用 / 建立預設路徑的那份。</param>
    /// <param name="patchPlayer">是否把球的 Layer 補進玩家 Prefab 的地面判定遮罩（玩家才踩得上去）。</param>
    private static GameObject GenerateBallAssets(BouncyBallConfigData preferredConfig, bool patchPlayer)
    {
        SideActionSetupTool.EnsureFolder(PrefabDir);
        SideActionSetupTool.EnsureFolder(DataDir);

        var ballConfig = preferredConfig != null ? preferredConfig : LoadOrCreateConfig();
        if (ballConfig == null)
        {
            Debug.LogWarning("[BouncyBallSetupTool] 無法建立彈力球參數設定表：" + ConfigPath);
            return null;
        }

        int ballLayer = SideActionSetupTool.EnsureLayer(BallLayerName);

        SyncPhysicsMaterial(ballConfig);
        EnsureConfigSprite(ballConfig);
        EnsureRiderMask(ballConfig, ballLayer);

        var prefab = CreateBallPrefab(ballConfig, ballLayer);
        if (patchPlayer) PatchPlayerGroundMask(ballLayer);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return prefab;
    }

    /// <summary>
    /// 把球自己的 Layer 從「踩踏者」遮罩裡拿掉：球疊球不算被踩住，
    /// 球堆才不會整片被穩定化而失去彈性（其餘 Layer 的設定保持使用者的選擇）。
    /// </summary>
    private static void EnsureRiderMask(BouncyBallConfigData ballConfig, int ballLayer)
    {
        int bit = 1 << ballLayer;
        if ((ballConfig.riderMask.value & bit) == 0) return;

        ballConfig.riderMask = ballConfig.riderMask.value & ~bit;
        EditorUtility.SetDirty(ballConfig);
        Debug.Log("[BouncyBallSetupTool] 已把 " + BallLayerName + " Layer 從設定表的 riderMask 移除：" +
            "球疊球不算「被踩住」，球堆才會維持彈性。");
    }

    /// <summary>
    /// 在 Player Prefab 的 PlayerController2D「地面判定」遮罩補上球的 Layer。
    /// 這是玩家能「踩在球上起跳 / 貼著球趴牆」的關鍵 —— 該遮罩同時是牆壁與天花板判定的來源。
    /// 只補位元、不覆蓋既有設定；已經有了就什麼都不做（可重複執行）。
    /// </summary>
    private static bool PatchPlayerGroundMask(int ballLayer)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath) == null)
        {
            Debug.LogWarning("[BouncyBallSetupTool] 找不到 " + PlayerPrefabPath +
                "，無法把球加進玩家的地面判定（玩家會踩不上球）。" +
                "可先執行 Tools → SideAction → Generate Side Action Sample 產生玩家 Prefab。");
            return false;
        }

        var root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        if (root == null)
        {
            Debug.LogWarning("[BouncyBallSetupTool] 讀取 " + PlayerPrefabPath + " 失敗，玩家的地面判定未更新。");
            return false;
        }

        bool changed = false;
        try
        {
            var controller = root.GetComponent<PlayerController2D>();
            if (controller == null)
            {
                Debug.LogWarning("[BouncyBallSetupTool] " + PlayerPrefabPath +
                    " 上沒有 PlayerController2D，玩家的地面判定未更新。");
            }
            else
            {
                var so = new SerializedObject(controller);
                var prop = so.FindProperty("groundLayer");
                if (prop == null)
                {
                    Debug.LogWarning("[BouncyBallSetupTool] PlayerController2D 上找不到 groundLayer 欄位，玩家的地面判定未更新。");
                }
                else if ((prop.intValue & (1 << ballLayer)) == 0)
                {
                    prop.intValue |= 1 << ballLayer;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    changed = true;
                }
            }

            if (changed) PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath); // 存回同一路徑，GUID 不變
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        if (changed)
            Debug.Log("[BouncyBallSetupTool] 已把 " + BallLayerName + " Layer 加進玩家的地面判定遮罩：" +
                "玩家踩在球上算著地（可起跳），貼著球側面也可以趴牆 / 蹬牆跳。");

        return changed;
    }

    /// <summary>載入或建立參數設定表。已存在時直接沿用（不覆蓋使用者的調參）。</summary>
    private static BouncyBallConfigData LoadOrCreateConfig()
    {
        var asset = AssetDatabase.LoadAssetAtPath<BouncyBallConfigData>(ConfigPath);
        if (asset != null) return asset;

        asset = CreateInstance<BouncyBallConfigData>();
        if (asset == null) return null;

        ApplyDefaultPreset(asset);
        AssetDatabase.CreateAsset(asset, ConfigPath);
        return asset;
    }

    /// <summary>
    /// 載入或建立球的共用物理材質，並把設定表上的彈力 / 摩擦同步進去。
    /// 材質是「彈力」真正生效的地方；Unity 2D 取兩個碰撞體彈力的較大值，
    /// 所以地板不需要材質，球自己彈得起來。
    /// </summary>
    private static void SyncPhysicsMaterial(BouncyBallConfigData ballConfig)
    {
        var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(MaterialPath);
        if (mat == null)
        {
            mat = new PhysicsMaterial2D("BouncyBall");
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }

        mat.bounciness = Mathf.Clamp01(ballConfig.bounciness);
        mat.friction = Mathf.Clamp01(ballConfig.friction);
        EditorUtility.SetDirty(mat);

        if (ballConfig.physicsMaterial != mat)
        {
            ballConfig.physicsMaterial = mat;
            EditorUtility.SetDirty(ballConfig);
        }
    }

    /// <summary>設定表沒有指定圖片時，塞入 Unity 內建的圓形佔位圖（之後換成美術圖即可）。</summary>
    private static void EnsureConfigSprite(BouncyBallConfigData ballConfig)
    {
        if (ballConfig.sprite != null) return;

        var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"); // 內建圓形佔位圖
        if (knob == null)
        {
            Debug.LogWarning("[BouncyBallSetupTool] 讀不到內建的圓形佔位圖（UI/Skin/Knob.psd），" +
                "球會沒有圖案（物理仍正常）。請在設定表的 sprite 欄位自行指定一張圓形圖片。");
            return;
        }

        ballConfig.sprite = knob;
        EditorUtility.SetDirty(ballConfig);
    }

    /// <summary>
    /// 建立彈力球 Prefab：根物件只放物理（不縮放），外觀交給子物件 Visual。
    /// 存回同一路徑，GUID 不變。
    /// </summary>
    private static GameObject CreateBallPrefab(BouncyBallConfigData ballConfig, int ballLayer)
    {
        var go = new GameObject("BouncyBall",
            typeof(CircleCollider2D), typeof(Rigidbody2D), typeof(BouncyBall2D), typeof(Grabbable2D));
        go.layer = ballLayer; // 玩家的地面判定認得這個 Layer，才踩得上去

        var visual = new GameObject(VisualChildName, typeof(SpriteRenderer));
        visual.transform.SetParent(go.transform, false);

        var sr = visual.GetComponent<SpriteRenderer>();
        sr.sprite = ballConfig.sprite;
        sr.color = ballConfig.baseColor;
        sr.sortingOrder = ballConfig.sortingOrder;

        var ball = go.GetComponent<BouncyBall2D>();
        var so = new SerializedObject(ball);
        SetReference(so, "config", ballConfig);
        SetReference(so, "visualRoot", visual.transform);
        SetReference(so, "spriteRenderer", sr);
        so.ApplyModifiedPropertiesWithoutUndo();

        ball.ApplyConfig(); // 依設定表把半徑 / 重量 / 材質 / 外觀大小一次算好

        var asset = PrefabUtility.SaveAsPrefabAsset(go, BallPrefabPath);
        if (asset == null)
            Debug.LogWarning("[BouncyBallSetupTool] 彈力球 Prefab 儲存失敗：" + BallPrefabPath + "，請確認資料夾權限或 Console 其他錯誤訊息。");

        Object.DestroyImmediate(go);
        return asset;
    }

    private void ResetConfigWithDialog()
    {
        var target = config != null ? config : AssetDatabase.LoadAssetAtPath<BouncyBallConfigData>(ConfigPath);
        if (target == null)
        {
            EditorUtility.DisplayDialog("彈力球", "找不到參數設定表，請先按「生成 / 更新 彈力球 Prefab + 參數設定表」。", "OK");
            return;
        }

        if (!EditorUtility.DisplayDialog("重設彈力球參數",
            "會把下列設定表還原成程式碼裡封存的預設值，你目前的調參會消失：\n\n" +
            AssetDatabase.GetAssetPath(target) + "\n\n確定要還原嗎？", "還原", "取消")) return;

        ApplyDefaultPreset(target);
        SyncPhysicsMaterial(target);
        EnsureConfigSprite(target);
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayDialog("彈力球", "已還原成預設值。\n\n場景中的球會在下次 ApplyConfig（或重新進 Play）時吃到新數值。", "OK");
    }

    /// <summary>
    /// 預設手感封存：中等大小、依密度連動重量、彈得又輕又久，而且踩得上去。
    /// 場上調壞了可用視窗的「重設參數設定表為預設值」一鍵還原。
    /// </summary>
    private static void ApplyDefaultPreset(BouncyBallConfigData c)
    {
        if (c == null) return;

        c.radius = 0.4f;
        c.radiusVariation = 0.35f;

        c.massMode = Assets.Scripts.SideAction.BallMassMode.ByDensity;
        c.mass = 1f;
        c.density = 1.6f; // 標準球約 0.8，比玩家（質量 1）輕 → 一撞就飛、一踩就被擠開

        c.bounciness = 0.85f;
        c.friction = 0.35f;

        // 彈跳質感：靠「最低彈跳保證」把被阻尼吃掉的彈起速度補回來
        c.minBounceRatio = 0.6f;
        c.minBounceSpeed = 0.7f;

        // 可踩踏：只夾住踩上來的人的回彈速度（踩得到、踩到算著地、跳得起來）
        c.standable = true;
        c.riderMask = ~0;
        c.riderTopRatio = 0.35f;
        c.riderBounceSpeed = 2f;

        // 站穩輔助預設全關：球被踩就滾走，站不站得穩看玩家
        c.rideStabilize = 0f;
        c.rideMassBoost = 1f;
        c.riderStickAccel = 0f;

        c.gravityScale = 2.5f;
        c.linearDrag = 0.02f;
        c.angularDrag = 0.06f;
        c.maxSpeed = 28f;
        c.maxAngularSpeed = 1440f;
        c.continuousCollision = true;
        c.interpolate = true;

        c.colorMode = Assets.Scripts.SideAction.BallColorMode.RandomFromPalette;
        c.baseColor = new Color(1.00f, 0.60f, 0.20f);
        c.sortingOrder = 10;
        c.minImpactSpeed = 3f;
    }

    #endregion

    #region 球池場景

    private void BuildBallPitScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        SideActionSetupTool.EnsureFolder(SceneDir);

        var ballPrefab = GenerateBallAssets(config, patchPlayerGroundMask);
        if (ballPrefab == null)
        {
            EditorUtility.DisplayDialog("球池場景", "彈力球 Prefab 產生失敗，球池場景已中止。詳情請看 Console。", "OK");
            return;
        }
        if (config == null) config = AssetDatabase.LoadAssetAtPath<BouncyBallConfigData>(ConfigPath);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        var light = GameObject.Find("Directional Light"); // 2D 場景不需要方向光
        if (light != null) DestroyImmediate(light);

        int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayerName);
        var groundPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GroundPrefabPath);
        if (groundPrefab == null)
            Debug.LogWarning("[BouncyBallSetupTool] 找不到 " + GroundPrefabPath +
                "（可執行 Tools → SideAction → Generate Side Action Sample 產生），球池改用自建的簡易地形。");

        BuildPitGeometry(groundPrefab, groundLayer);

        var spawner = BuildSpawner(ballPrefab);
        if (includeSampleBalls) BuildSampleBalls(ballPrefab);
        if (includeStepBalls) BuildStepBalls(ballPrefab);

        GameObject playerGo = includePlayer ? PlacePlayer() : null;
        SetupCamera(playerGo);
        BuildHintCanvas();

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Selection.activeGameObject = spawner;

        EditorUtility.DisplayDialog("球池場景",
            "產生完成！\n\n" +
            "場景：" + ScenePath + "\n" +
            "彈力球 Prefab：" + BallPrefabPath + "\n" +
            "參數設定表：" + ConfigPath + "\n\n" +
            "按 Play 測試：開場會灑下 " + initialBallCount + " 顆球。\n" +
            "　B 補一顆球（滑鼠位置）　N 爆量灑球　E 炸開附近的球\n" +
            "　R 重置球池　Backspace 清空\n" +
            (includePlayer ? "　玩家可直接跑進球池把球撞開（A/D 移動、Space 跳躍）\n" : "") +
            (includeStepBalls ? "　左半邊是踩踏練習區：踩上踏腳球（球會被踩開）抓時機連跳，\n" +
                                "　　貼著攀爬大球按方向鍵 = 趴牆，再按跳 = 蹬牆跳\n" : "") +
            "\n手感不對就選取 " + ConfigPath + " 調參數（Play 中改也會即時生效）：\n" +
            "　彈不夠久 → minBounceRatio 調高　　球太難推 → density 調低\n" +
            "　踩上去被彈飛 → riderBounceSpeed 調低　　想當彈簧床 → 調到 5 以上\n" +
            "　想要球被踩住就穩住不動 → 「站穩輔助」的 rideStabilize / riderStickAccel 調高", "OK");
    }

    /// <summary>地板 + 左右高牆（+ 斜坡 / 釘板），組成一個關得住球的池子。</summary>
    private void BuildPitGeometry(GameObject groundPrefab, int groundLayer)
    {
        float halfWidth = pitWidth * 0.5f;

        // 地板：上表面對齊 y = 0
        CreatePlatform(groundPrefab, groundLayer, "Floor",
            new Vector2(0f, -1f), new Vector2(pitWidth, 2f), 0f, GroundColor);

        // 左右高牆：內側面貼齊地板兩端，球才不會滾出場外
        CreatePlatform(groundPrefab, groundLayer, "WallLeft",
            new Vector2(-halfWidth - 0.75f, pitHeight * 0.5f - 1f), new Vector2(1.5f, pitHeight), 0f, GroundColor);
        CreatePlatform(groundPrefab, groundLayer, "WallRight",
            new Vector2(halfWidth + 0.75f, pitHeight * 0.5f - 1f), new Vector2(1.5f, pitHeight), 0f, GroundColor);

        // 斜坡：兩片交錯，球會一路滾下來（測試滾動與摩擦）
        if (includeSlopes)
        {
            CreatePlatform(groundPrefab, groundLayer, "SlopeLeft",
                new Vector2(-pitWidth * 0.26f, pitHeight * 0.42f), new Vector2(pitWidth * 0.42f, 0.5f), -20f, SlopeColor);
            CreatePlatform(groundPrefab, groundLayer, "SlopeRight",
                new Vector2(pitWidth * 0.26f, pitHeight * 0.24f), new Vector2(pitWidth * 0.42f, 0.5f), 20f, SlopeColor);
        }

        // 釘板：一排菱形障礙，球掉下來會被打散（測試連續碰撞）
        if (includePegs)
        {
            var pegRoot = new GameObject("Pegs");
            const int pegCount = 5;
            float pegY = pitHeight * 0.62f;
            for (int i = 0; i < pegCount; i++)
            {
                float t = pegCount == 1 ? 0.5f : i / (float)(pegCount - 1);
                float x = Mathf.Lerp(-halfWidth * 0.72f, halfWidth * 0.72f, t);
                var peg = CreatePlatform(groundPrefab, groundLayer, "Peg" + (i + 1),
                    new Vector2(x, pegY), new Vector2(0.7f, 0.7f), 45f, PegColor);
                peg.transform.SetParent(pegRoot.transform, true);
            }
        }
    }

    /// <summary>球池生成器：開場灑球，並提供 Play 中的補球 / 爆炸 / 清空測試按鍵。</summary>
    private GameObject BuildSpawner(GameObject ballPrefab)
    {
        var go = new GameObject("BallPitSpawner", typeof(BallPitSpawner));
        go.transform.position = new Vector3(0f, pitHeight * 0.82f, 0f);

        var so = new SerializedObject(go.GetComponent<BallPitSpawner>());
        SetReference(so, "ballPrefab", ballPrefab);
        SetReference(so, "configOverride", config);
        SetInt(so, "initialCount", initialBallCount);
        SetVector2(so, "spawnAreaSize", new Vector2(Mathf.Max(2f, pitWidth - 4f), Mathf.Max(2f, pitHeight * 0.2f)));
        SetInt(so, "maxBalls", Mathf.Max(50, initialBallCount * 4));
        SetFloat(so, "bounceVelocityThreshold", bounceVelocityThreshold);
        so.ApplyModifiedPropertiesWithoutUndo();

        return go;
    }

    /// <summary>三顆對照用的示範球：大鐵球（重、幾乎不彈）／小超彈球／標準球，都放在右半邊。</summary>
    private void BuildSampleBalls(GameObject ballPrefab)
    {
        var root = new GameObject("SampleBalls");
        float halfWidth = pitWidth * 0.5f;

        CreateSampleBall(ballPrefab, root.transform, "大鐵球（重．幾乎不彈）",
            new Vector3(halfWidth * 0.42f, 3f, 0f), 0.9f, 0.15f, new Color(0.55f, 0.60f, 0.68f));

        CreateSampleBall(ballPrefab, root.transform, "小超彈球（輕．彈不停）",
            new Vector3(halfWidth * 0.62f, 6f, 0f), 0.22f, 0.95f, new Color(0.85f, 0.95f, 0.35f));

        CreateSampleBall(ballPrefab, root.transform, "標準球（設定表原值）",
            new Vector3(halfWidth * 0.82f, 3f, 0f), -1f, -1f, new Color(0.95f, 0.95f, 0.97f));
    }

    /// <summary>
    /// 踩踏練習區（放在玩家出生的左半邊）：
    /// 三顆間隔剛好能跳過去的踏腳球，加一顆貼牆的大球可以趴牆 / 蹬牆跳往上爬。
    /// 這些球的彈力刻意調低（踩起來扎實一點），但仍然是自由的動態剛體 ——
    /// 踩上去就會被踩開、滾走，要抓時機在球滾掉之前連跳（土狼時間會留一點補跳的餘裕）。
    /// 大球夠重（半徑平方成長），所以趴得住、蹬得動。
    /// </summary>
    private void BuildStepBalls(GameObject ballPrefab)
    {
        var root = new GameObject("StepBalls");
        float halfWidth = pitWidth * 0.5f;

        // 攀爬用大球：貼著左牆，趴牆後可以蹬牆跳上去
        CreateSampleBall(ballPrefab, root.transform, "攀爬大球（趴牆．蹬牆跳）",
            new Vector3(-halfWidth * 0.58f, 1.5f, 0f), 1.5f, 0.1f, new Color(0.45f, 0.72f, 0.62f));

        // 踏腳球：踩上去會穩住，可以站著再起跳
        var stepColor = new Color(0.92f, 0.75f, 0.40f);
        CreateSampleBall(ballPrefab, root.transform, "踏腳球 1",
            new Vector3(-halfWidth * 0.33f, 0.8f, 0f), 0.8f, 0.2f, stepColor);
        CreateSampleBall(ballPrefab, root.transform, "踏腳球 2",
            new Vector3(-halfWidth * 0.12f, 0.8f, 0f), 0.8f, 0.2f, stepColor);
        CreateSampleBall(ballPrefab, root.transform, "踏腳球 3",
            new Vector3(halfWidth * 0.08f, 0.8f, 0f), 0.8f, 0.2f, stepColor);
    }

    /// <summary>放一顆帶「個別覆寫」的球（半徑 / 彈力傳負值 = 沿用設定表）。</summary>
    private void CreateSampleBall(GameObject ballPrefab, Transform parent, string displayName,
        Vector3 position, float radius, float bounciness, Color color)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(ballPrefab);
        go.name = displayName;
        go.transform.SetParent(parent, true);
        go.transform.position = position;

        var ball = go.GetComponent<BouncyBall2D>();
        if (ball == null)
        {
            Debug.LogWarning("[BouncyBallSetupTool] 彈力球 Prefab 上找不到 BouncyBall2D，示範球不會套用個別參數。");
            return;
        }

        var so = new SerializedObject(ball);
        SetFloat(so, "radiusOverride", radius);
        SetFloat(so, "bouncinessOverride", bounciness);
        SetBool(so, "overrideColor", true);
        SetColor(so, "colorOverride", color);
        SetBool(so, "randomizeOnAwake", false); // 示範球要維持指定的大小與顏色，不隨機
        so.ApplyModifiedPropertiesWithoutUndo();

        ball.ApplyConfig();
    }

    /// <summary>放入玩家（沒有 Player Prefab 時略過，不讓整個流程中斷）。</summary>
    private GameObject PlacePlayer()
    {
        var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (playerPrefab == null)
        {
            Debug.LogWarning("[BouncyBallSetupTool] 找不到 " + PlayerPrefabPath +
                "（可執行 Tools → SideAction → Generate Side Action Sample 產生），球池場景不會放玩家。");
            return null;
        }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        go.transform.position = new Vector3(-pitWidth * 0.5f + 2f, 1f, 0f);
        return go;
    }

    /// <summary>攝影機：優先重用 FollowCamera Prefab，缺少時把場景既有的攝影機補成 2D 正交跟隨相機。</summary>
    private void SetupCamera(GameObject playerGo)
    {
        var camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraPrefabPath);
        GameObject cameraGo;

        if (camPrefab != null)
        {
            var defaultCam = Camera.main != null ? Camera.main.gameObject : null;
            if (defaultCam != null) DestroyImmediate(defaultCam); // 換成 Prefab 實例，避免場上兩台相機
            cameraGo = (GameObject)PrefabUtility.InstantiatePrefab(camPrefab);
        }
        else
        {
            cameraGo = Camera.main != null ? Camera.main.gameObject : new GameObject("FollowCamera");
            cameraGo.name = "FollowCamera";
            cameraGo.tag = "MainCamera";

            var cam = cameraGo.GetComponent<Camera>();
            if (cam == null) cam = cameraGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = CameraViewSize;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = CameraBgColor;

            if (cameraGo.GetComponent<AudioListener>() == null) cameraGo.AddComponent<AudioListener>();
            if (cameraGo.GetComponent<CameraFollow2D>() == null) cameraGo.AddComponent<CameraFollow2D>();
        }

        cameraGo.transform.position = new Vector3(0f, pitHeight * 0.35f, -10f);

        var follow = cameraGo.GetComponent<CameraFollow2D>();
        if (follow == null) return;

        // 視野調到看得見整座球池；有玩家就跟著玩家（引用會保留成這個實例的 override）
        var so = new SerializedObject(follow);
        SetFloat(so, "viewSize", Mathf.Max(CameraViewSize, pitHeight * 0.58f));
        SetVector3(so, "offset", new Vector3(0f, pitHeight * 0.25f, -10f));
        if (playerGo != null)
        {
            SetReference(so, "target", playerGo.transform);
            SetReference(so, "player", playerGo.GetComponent<PlayerController2D>());
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>畫面左上角的操作說明（Overlay Canvas + TMP，中文字型避免 □□□）。</summary>
    private void BuildHintCanvas()
    {
        var canvasGo = new GameObject("HintCanvas", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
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
        rt.sizeDelta = new Vector2(1400f, 220f);

        var tmp = textGo.AddComponent<TextMeshProUGUI>();
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (font != null) tmp.font = font; // 找不到中文字型時退回 TMP 預設（中文可能顯示為方框）
        else Debug.LogWarning("[BouncyBallSetupTool] 找不到中文字型 " + FontAssetPath + "，操作說明的中文可能顯示為方框。");
        tmp.fontSize = 28f;
        tmp.color = new Color(1f, 1f, 1f, 0.85f);
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.raycastTarget = false;
        tmp.text =
            "球池碰撞測試　　B 補一顆球（滑鼠位置）　N 爆量灑球　E 炸開附近的球\n" +
            "R 重置球池　　Backspace 清空　　（按鍵在 BallPitSpawner 上可改）\n" +
            (includePlayer ? "A / D 或 ← → 移動　Space 跳躍　Shift 衝刺：直接衝進球堆把球撞開\n" : "") +
            (includeStepBalls
                ? "左邊橘色踏腳球踩得上去（會被踩開，抓時機連跳）；貼著綠色大球 = 趴牆，再按跳 = 蹬牆跳\n"
                : "") +
            "球的大小 / 重量 / 彈力 / 摩擦 / 阻力 / 配色 → " + ConfigPath + "\n" +
            "單顆球要不一樣 → 選取該球，改 BouncyBall2D 的「個別覆寫」欄位";
    }

    /// <summary>
    /// 建立一塊平台：有 GroundPlatform Prefab 就用它的實例（保留專案配色與 Layer），
    /// 沒有就自建簡易版本，兩種情況都能正常擋住球。
    /// </summary>
    private static GameObject CreatePlatform(GameObject groundPrefab, int groundLayer, string name,
        Vector2 position, Vector2 size, float rotation, Color color)
    {
        GameObject go;
        if (groundPrefab != null)
        {
            go = (GameObject)PrefabUtility.InstantiatePrefab(groundPrefab);
        }
        else
        {
            go = new GameObject(name, typeof(SpriteRenderer), typeof(BoxCollider2D));
            var uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            var renderer = go.GetComponent<SpriteRenderer>();
            renderer.sprite = uiSprite;
            renderer.drawMode = SpriteDrawMode.Sliced;
        }

        go.name = name;
        go.layer = groundLayer;
        go.transform.position = position;
        go.transform.rotation = Quaternion.Euler(0f, 0f, rotation);

        var sr = go.GetComponent<SpriteRenderer>();
        if (sr != null)
        {
            sr.size = size;
            sr.color = color;
        }

        var col = go.GetComponent<BoxCollider2D>();
        if (col != null) col.size = size;
        else Debug.LogWarning("[BouncyBallSetupTool] 平台「" + name + "」沒有 BoxCollider2D，球會直接穿過去。");

        return go;
    }

    #endregion

    #region SerializedProperty 小工具

    private static void SetReference(SerializedObject so, string propertyName, Object value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.objectReferenceValue = value;
    }

    private static void SetFloat(SerializedObject so, string propertyName, float value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.floatValue = value;
    }

    private static void SetInt(SerializedObject so, string propertyName, int value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.intValue = value;
    }

    private static void SetBool(SerializedObject so, string propertyName, bool value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.boolValue = value;
    }

    private static void SetColor(SerializedObject so, string propertyName, Color value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.colorValue = value;
    }

    private static void SetVector2(SerializedObject so, string propertyName, Vector2 value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.vector2Value = value;
    }

    private static void SetVector3(SerializedObject so, string propertyName, Vector3 value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.vector3Value = value;
    }

    #endregion
}
