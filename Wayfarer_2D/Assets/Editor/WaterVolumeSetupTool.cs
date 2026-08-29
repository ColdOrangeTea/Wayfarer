using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 水域的一鍵產生工具（EditorWindow）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   Assets/Data/SideAction/WaterConfig.asset      水域參數設定表（浮力 / 水阻 / 水流 / 外觀）
///   Assets/Prefabs/SideAction/Water.prefab         水域 Prefab（BoxCollider2D[isTrigger] + WaterVolume2D + 半透明水面外觀）
///   Assets/Scenes/WaterSample.unity                示範水池場景（水池地形 + 一池水 + 玩家 + 掉進水裡會浮的彈力球 + 攝影機 + 操作說明）
///   並自動補齊專案 Layer：Water、Ground（沿用 SideActionSetupTool 的實作）
///
/// 這是「最精簡」的水域：泡在水裡的任何 Rigidbody2D（玩家 / 球 / 敵人 / 丟進來的東西）都會自動吃到
/// 浮力與水阻 —— 全部靠施力達成，不去改任何剛體的 gravityScale / drag / velocity，所以對玩家控制器與
/// 彈力球的既有手感零副作用。沒有波浪水面、也沒有專屬游泳操控（那些是後續階段）。
///
/// 使用方式：
///   Unity 選單 → Tools → SideAction → 水域 (Water Volume Setup) 開啟本視窗，
///   在視窗內按「生成示範水池場景」即可（缺少的 Prefab / 設定表會一併補齊）。
///   Unity 選單 → Tools → SideAction → 在目前場景放置一池水 (Place Water in Current Scene)
///
/// 調參：水感全部在 WaterConfig.asset 上調（Play 中改也會即時反映到外觀，浮力數值下一個物理步生效）；
///       想放大 / 縮小某一池水，直接改該水域物件上的 BoxCollider2D 尺寸即可（外觀會自動跟著撐滿）。
///
/// 可重複執行：Prefab / 設定表皆載入後就地更新，存回同一路徑（GUID 不變，引用不會斷）；
///             已存在的設定表預設不覆蓋（保留使用者調參），示範場景則會整份重建並覆寫同一個場景檔。
/// </summary>
public class WaterVolumeSetupTool : EditorWindow
{
    #region 路徑與常數

    private const string PrefabDir = "Assets/Prefabs/SideAction";
    private const string DataDir = "Assets/Data/SideAction";
    private const string SceneDir = "Assets/Scenes";

    private const string WaterPrefabPath = PrefabDir + "/Water.prefab";
    private const string ConfigPath = DataDir + "/WaterConfig.asset";
    private const string ScenePath = SceneDir + "/WaterSample.unity";

    // 重用專案內既有資源（缺少時自動退回自建的簡易版本，不會整個壞掉）
    private const string GroundPrefabPath = PrefabDir + "/GroundPlatform.prefab";
    private const string PlayerPrefabPath = PrefabDir + "/Player.prefab";
    private const string CameraPrefabPath = PrefabDir + "/FollowCamera.prefab";
    private const string BallPrefabPath = PrefabDir + "/BouncyBall.prefab";
    private const string FontAssetPath = "Assets/Font/TaipeiSansTCBeta-Regular SDF.asset";

    private const string GroundLayerName = "Ground";
    private const string WaterLayerName = "Water"; // 水放自己的 Layer，方便日後單獨控制碰撞矩陣
    private const string VisualChildName = "Water Surface";

    // 場景配色（沿用專案的低彩度深色地形）
    private static readonly Color GroundColor = new Color(0.22f, 0.25f, 0.32f);
    private static readonly Color CameraBgColor = new Color(0.09f, 0.10f, 0.13f);

    private const float CameraViewSize = 8f;

    #endregion

    #region 視窗參數

    [SerializeField] private WaterConfigData config;
    [SerializeField] private float poolWidth = 22f;
    [SerializeField] private float waterDepth = 7f;
    [SerializeField] private bool includePlayer = true;
    [SerializeField] private bool includeBalls = true;
    [SerializeField] private int ballCount = 8;

    private Vector2 scroll;

    #endregion

    #region 選單與 GUI

    [MenuItem("Tools/SideAction/水域 (Water Volume Setup)")]
    public static void Open()
    {
        var window = GetWindow<WaterVolumeSetupTool>(true, "水域", true);
        window.minSize = new Vector2(430f, 520f);
        window.Show();
    }

    private void OnEnable()
    {
        if (config == null) config = AssetDatabase.LoadAssetAtPath<WaterConfigData>(ConfigPath);
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        EditorGUILayout.HelpBox(
            "產生「可以泡、會浮沉的一池水」與一個示範水池場景。\n" +
            "泡在水裡的任何有 Rigidbody2D 的東西（玩家 / 球 / 敵人 / 丟進來的物件）都會自動浮起、變黏。\n" +
            "全部靠施力達成，不改任何剛體屬性 —— 對玩家控制器與彈力球零副作用。",
            MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("參數設定表", EditorStyles.boldLabel);
        config = (WaterConfigData)EditorGUILayout.ObjectField(
            new GUIContent("水域設定表", "水感來源。留空會自動建立 / 載入 " + ConfigPath),
            config, typeof(WaterConfigData), false);

        if (config != null)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField("浮力", config.buoyancy.ToString("0.#") +
                "（本專案等效重力約 24：> 24 會浮起）");
            EditorGUILayout.LabelField("水阻 / 旋轉水阻", config.linearDrag.ToString("0.#") + " / " + config.angularDrag.ToString("0.#"));
            EditorGUILayout.LabelField("水流", config.current == Vector2.zero ? "靜止的湖" : config.current.ToString());
            EditorGUI.indentLevel--;
            EditorGUILayout.HelpBox("要調水感請直接選取設定表資產，在 Inspector 上改（每個欄位都有中文說明）。", MessageType.None);
        }
        else
        {
            EditorGUILayout.HelpBox("尚未指定設定表，按下方按鈕時會自動在 " + ConfigPath + " 建立一份。", MessageType.Warning);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("示範水池場景", EditorStyles.boldLabel);
        poolWidth = EditorGUILayout.Slider(
            new GUIContent("水池寬度", "水池的內部寬度（世界單位）。左右牆會貼著這個寬度放。"), poolWidth, 10f, 50f);
        waterDepth = EditorGUILayout.Slider(
            new GUIContent("水深", "水面到池底的深度（世界單位）。水面固定在 y = 0，池底在 y = -水深。"), waterDepth, 3f, 20f);
        includeBalls = EditorGUILayout.Toggle(
            new GUIContent("放彈力球", "在水面上方放幾顆彈力球，掉進水裡會浮起、上下晃動 —— 直接看到通用浮力（缺少 BouncyBall Prefab 時自動略過）。"), includeBalls);
        if (includeBalls)
            ballCount = EditorGUILayout.IntSlider(new GUIContent("球數"), ballCount, 1, 30);
        includePlayer = EditorGUILayout.Toggle(
            new GUIContent("放玩家", "放入 Player Prefab，可以直接走進水裡感受浮力與水阻（缺少 Player Prefab 時自動略過）。"), includePlayer);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("產出路徑", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(ConfigPath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(WaterPrefabPath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(ScenePath, EditorStyles.miniLabel);

        EditorGUILayout.Space();
        if (GUILayout.Button("生成 / 更新 水域 Prefab + 參數設定表", GUILayout.Height(30f)))
            GenerateWaterAssetsWithDialog();

        if (GUILayout.Button("生成示範水池場景（會另存成 WaterSample）", GUILayout.Height(38f)))
            BuildWaterScene();

        EditorGUILayout.Space();
        if (GUILayout.Button("在目前場景放置一池水"))
            PlaceWaterInCurrentScene();

        if (GUILayout.Button("重設參數設定表為預設值"))
            ResetConfigWithDialog();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "水感不對就選取 " + ConfigPath + " 調參數（Play 中改也會即時生效）：\n" +
            "　浮不起來 → buoyancy 調高（要 > 24）　沉太快 → buoyancy 往 24 靠\n" +
            "　水裡不夠黏 → linearDrag 調高　　想做會沖走人的河 → current 設一個水平值\n" +
            "　想放大 / 縮小某一池水 → 直接改該水域物件的 BoxCollider2D 尺寸（外觀自動撐滿）", MessageType.None);

        EditorGUILayout.EndScrollView();
    }

    [MenuItem("Tools/SideAction/在目前場景放置一池水 (Place Water in Current Scene)")]
    public static void PlaceWaterInCurrentScene()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WaterPrefabPath);
        if (prefab == null)
        {
            if (!EditorUtility.DisplayDialog("水域",
                "還沒有 " + WaterPrefabPath + "。\n要現在產生嗎？", "產生", "取消")) return;

            prefab = GenerateWaterAssets(null);
            if (prefab == null)
            {
                Debug.LogWarning("[WaterVolumeSetupTool] 水域 Prefab 產生失敗，無法放置到場景：" + WaterPrefabPath);
                return;
            }
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            EditorUtility.DisplayDialog("水域", "找不到已開啟的場景，請先開啟要放置的場景再執行。", "OK");
            return;
        }

        Vector3 position = Vector3.zero;
        var view = SceneView.lastActiveSceneView;
        if (view != null) position = view.pivot;
        position.z = 0f;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = position;
        Undo.RegisterCreatedObjectUndo(instance, "Place Water");

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = instance;

        Debug.Log("[WaterVolumeSetupTool] 已在 " + position + " 放置一池水。可調整它的 BoxCollider2D 尺寸決定水池大小。場景記得存檔。");
    }

    #endregion

    #region 產生流程

    private void GenerateWaterAssetsWithDialog()
    {
        var prefab = GenerateWaterAssets(config);
        if (prefab == null) return;

        if (config == null) config = AssetDatabase.LoadAssetAtPath<WaterConfigData>(ConfigPath);
        Selection.activeObject = prefab;

        EditorUtility.DisplayDialog("水域",
            "產生完成！\n\n" +
            "Prefab：" + WaterPrefabPath + "\n" +
            "參數設定表：" + ConfigPath + "\n" +
            "Layer：" + WaterLayerName + "\n\n" +
            "把 Water Prefab 拉進場景、調整它的 BoxCollider2D 尺寸就是一池水。\n" +
            "浮力 / 水阻 / 水流都在參數設定表上調（每個欄位都有中文說明）。", "OK");
    }

    /// <summary>
    /// 產生（或就地更新）設定表與水域 Prefab。已存在的設定表不覆蓋使用者調參。
    /// </summary>
    private static GameObject GenerateWaterAssets(WaterConfigData preferredConfig)
    {
        SideActionSetupTool.EnsureFolder(PrefabDir);
        SideActionSetupTool.EnsureFolder(DataDir);

        var waterConfig = preferredConfig != null ? preferredConfig : LoadOrCreateConfig();
        if (waterConfig == null)
        {
            Debug.LogWarning("[WaterVolumeSetupTool] 無法建立水域參數設定表：" + ConfigPath);
            return null;
        }

        int waterLayer = SideActionSetupTool.EnsureLayer(WaterLayerName);

        var prefab = CreateWaterPrefab(waterConfig, waterLayer);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return prefab;
    }

    /// <summary>載入或建立參數設定表。已存在時直接沿用（不覆蓋使用者的調參）。</summary>
    private static WaterConfigData LoadOrCreateConfig()
    {
        var asset = AssetDatabase.LoadAssetAtPath<WaterConfigData>(ConfigPath);
        if (asset != null) return asset;

        asset = CreateInstance<WaterConfigData>();
        if (asset == null) return null;

        ApplyDefaultPreset(asset);
        AssetDatabase.CreateAsset(asset, ConfigPath);
        return asset;
    }

    /// <summary>
    /// 建立水域 Prefab：BoxCollider2D（觸發區）+ WaterVolume2D + 半透明水面外觀子物件。
    /// 存回同一路徑，GUID 不變。
    /// </summary>
    private static GameObject CreateWaterPrefab(WaterConfigData waterConfig, int waterLayer)
    {
        var go = new GameObject("Water", typeof(BoxCollider2D), typeof(WaterVolume2D));
        go.layer = waterLayer;

        var box = go.GetComponent<BoxCollider2D>();
        box.isTrigger = true;
        box.size = new Vector2(10f, 5f);

        var visual = new GameObject(VisualChildName, typeof(SpriteRenderer));
        visual.transform.SetParent(go.transform, false);

        var sr = visual.GetComponent<SpriteRenderer>();
        sr.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"); // 內建九宮格白圖，Sliced 撐滿
        sr.drawMode = SpriteDrawMode.Sliced;
        sr.size = box.size;
        sr.color = waterConfig.waterColor;
        sr.sortingOrder = waterConfig.sortingOrder;

        var water = go.GetComponent<WaterVolume2D>();
        var so = new SerializedObject(water);
        SetReference(so, "config", waterConfig);
        SetReference(so, "waterSprite", sr);
        so.ApplyModifiedPropertiesWithoutUndo();

        water.ApplyVisual();

        var asset = PrefabUtility.SaveAsPrefabAsset(go, WaterPrefabPath);
        if (asset == null)
            Debug.LogWarning("[WaterVolumeSetupTool] 水域 Prefab 儲存失敗：" + WaterPrefabPath + "，請確認資料夾權限或 Console 其他錯誤訊息。");

        Object.DestroyImmediate(go);
        return asset;
    }

    private void ResetConfigWithDialog()
    {
        var target = config != null ? config : AssetDatabase.LoadAssetAtPath<WaterConfigData>(ConfigPath);
        if (target == null)
        {
            EditorUtility.DisplayDialog("水域", "找不到參數設定表，請先按「生成 / 更新 水域 Prefab + 參數設定表」。", "OK");
            return;
        }

        if (!EditorUtility.DisplayDialog("重設水域參數",
            "會把下列設定表還原成程式碼裡封存的預設值，你目前的調參會消失：\n\n" +
            AssetDatabase.GetAssetPath(target) + "\n\n確定要還原嗎？", "還原", "取消")) return;

        ApplyDefaultPreset(target);
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayDialog("水域", "已還原成預設值。", "OK");
    }

    /// <summary>預設水感封存：明顯浮起、水裡動作變黏、靜止的湖。場上調壞了可用視窗一鍵還原。</summary>
    private static void ApplyDefaultPreset(WaterConfigData c)
    {
        if (c == null) return;

        c.buoyancy = 32f;
        c.fullSubmergeDepth = 0.6f;
        c.linearDrag = 3f;
        c.angularDrag = 2f;
        c.maxSpeed = 12f;
        c.current = Vector2.zero;
        c.splashMinSpeed = 3f;
        c.entryDamping = 0.2f;
        c.waterColor = new Color(0.25f, 0.55f, 0.85f, 0.45f);
        c.sortingOrder = 11;
    }

    #endregion

    #region 示範水池場景

    private void BuildWaterScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        SideActionSetupTool.EnsureFolder(SceneDir);

        var waterPrefab = GenerateWaterAssets(config);
        if (waterPrefab == null)
        {
            EditorUtility.DisplayDialog("示範水池場景", "水域 Prefab 產生失敗，場景已中止。詳情請看 Console。", "OK");
            return;
        }
        if (config == null) config = AssetDatabase.LoadAssetAtPath<WaterConfigData>(ConfigPath);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        var light = GameObject.Find("Directional Light"); // 2D 場景不需要方向光
        if (light != null) DestroyImmediate(light);

        int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayerName);
        var groundPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GroundPrefabPath);
        if (groundPrefab == null)
            Debug.LogWarning("[WaterVolumeSetupTool] 找不到 " + GroundPrefabPath +
                "（可執行 Tools → SideAction → Generate Side Action Sample 產生），水池改用自建的簡易地形。");

        BuildPoolGeometry(groundPrefab, groundLayer);
        var waterGo = PlaceWater(waterPrefab);

        if (includeBalls) BuildBalls();
        GameObject playerGo = includePlayer ? PlacePlayer() : null;
        SetupCamera(playerGo, waterGo);
        BuildHintCanvas();

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Selection.activeGameObject = waterGo;

        EditorUtility.DisplayDialog("示範水池場景",
            "產生完成！\n\n" +
            "場景：" + ScenePath + "\n" +
            "水域 Prefab：" + WaterPrefabPath + "\n" +
            "參數設定表：" + ConfigPath + "\n\n" +
            "按 Play 測試：\n" +
            (includePlayer ? "　A / D 或 ← → 走進水裡，感受浮力與水阻（動作會變黏、身體會浮）\n" : "") +
            (includeBalls ? "　上方的彈力球會掉進水裡浮起、上下晃動（通用浮力對球也生效）\n" : "") +
            "\n水感不對就選取 " + ConfigPath + " 調參數（Play 中改也會即時生效）。", "OK");
    }

    /// <summary>水池地形：池底 + 左右牆，圍成一個關得住水的盆。水面固定在 y = 0。</summary>
    private void BuildPoolGeometry(GameObject groundPrefab, int groundLayer)
    {
        float halfWidth = poolWidth * 0.5f;
        float floorTopY = -waterDepth;          // 池底上表面 = 水面下 waterDepth
        float wallTopY = 3f;                    // 牆高過水面，方便站在邊緣
        float wallHeight = wallTopY - floorTopY;
        float wallCenterY = (wallTopY + floorTopY) * 0.5f;

        // 池底：上表面對齊 floorTopY
        CreatePlatform(groundPrefab, groundLayer, "PoolFloor",
            new Vector2(0f, floorTopY - 1f), new Vector2(poolWidth + 3f, 2f), 0f, GroundColor);

        // 左右牆：內側面貼齊水池兩端
        CreatePlatform(groundPrefab, groundLayer, "WallLeft",
            new Vector2(-halfWidth - 0.75f, wallCenterY), new Vector2(1.5f, wallHeight), 0f, GroundColor);
        CreatePlatform(groundPrefab, groundLayer, "WallRight",
            new Vector2(halfWidth + 0.75f, wallCenterY), new Vector2(1.5f, wallHeight), 0f, GroundColor);

        // 左側岸邊平台：站得上去、和水面同高，玩家可從這裡走進水裡
        if (includePlayer)
            CreatePlatform(groundPrefab, groundLayer, "LeftBank",
                new Vector2(-halfWidth + 2.5f, -0.5f), new Vector2(5f, 1f), 0f, GroundColor);
    }

    /// <summary>把水填進水池：一個撐滿池子內部、水面切齊 y = 0 的 Water 實例。</summary>
    private GameObject PlaceWater(GameObject waterPrefab)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(waterPrefab);
        go.name = "Water";

        // 水體：寬度貼滿兩牆之間、深度 = waterDepth，水面（觸發區頂緣）切齊 y = 0
        var box = go.GetComponent<BoxCollider2D>();
        Vector2 size = new Vector2(poolWidth, waterDepth);
        box.size = size;
        box.offset = Vector2.zero;
        go.transform.position = new Vector3(0f, -waterDepth * 0.5f, 0f); // 中心在水面下半個水深 → 頂緣在 y = 0

        var water = go.GetComponent<WaterVolume2D>();
        if (water != null) water.ApplyVisual(); // 外觀撐滿新的觸發區尺寸

        return go;
    }

    /// <summary>在水面上方放幾顆彈力球，掉進水裡會浮起、上下晃動（示範通用浮力）。</summary>
    private void BuildBalls()
    {
        var ballPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BallPrefabPath);
        if (ballPrefab == null)
        {
            Debug.LogWarning("[WaterVolumeSetupTool] 找不到 " + BallPrefabPath +
                "（可執行 Tools → SideAction → 彈力球與球池 產生），示範場景不會放球。");
            return;
        }

        var root = new GameObject("FloatingBalls");
        float halfWidth = poolWidth * 0.5f;
        for (int i = 0; i < ballCount; i++)
        {
            float t = ballCount == 1 ? 0.5f : i / (float)(ballCount - 1);
            float x = Mathf.Lerp(-halfWidth * 0.4f, halfWidth * 0.8f, t);
            float y = 3f + (i % 3) * 1.2f; // 錯開高度，掉進水裡的時間點不同
            var go = (GameObject)PrefabUtility.InstantiatePrefab(ballPrefab);
            go.name = "FloatingBall " + (i + 1);
            go.transform.SetParent(root.transform, true);
            go.transform.position = new Vector3(x, y, 0f);
        }
    }

    /// <summary>放入玩家（沒有 Player Prefab 時略過，不讓整個流程中斷）。</summary>
    private GameObject PlacePlayer()
    {
        var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (playerPrefab == null)
        {
            Debug.LogWarning("[WaterVolumeSetupTool] 找不到 " + PlayerPrefabPath +
                "（可執行 Tools → SideAction → Generate Side Action Sample 產生），示範場景不會放玩家。");
            return null;
        }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        go.transform.position = new Vector3(-poolWidth * 0.5f + 2.5f, 0.6f, 0f); // 站在左岸平台上
        return go;
    }

    /// <summary>攝影機：優先重用 FollowCamera Prefab，缺少時把場景既有的攝影機補成 2D 正交跟隨相機。</summary>
    private void SetupCamera(GameObject playerGo, GameObject waterGo)
    {
        var camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraPrefabPath);
        GameObject cameraGo;

        if (camPrefab != null)
        {
            var defaultCam = Camera.main != null ? Camera.main.gameObject : null;
            if (defaultCam != null) DestroyImmediate(defaultCam);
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

        cameraGo.transform.position = new Vector3(0f, -waterDepth * 0.25f, -10f);

        var follow = cameraGo.GetComponent<CameraFollow2D>();
        if (follow == null) return;

        var so = new SerializedObject(follow);
        SetFloat(so, "viewSize", Mathf.Max(CameraViewSize, waterDepth * 0.7f));
        SetVector3(so, "offset", new Vector3(0f, -waterDepth * 0.15f, -10f));
        if (playerGo != null)
        {
            SetReference(so, "target", playerGo.transform);
            SetReference(so, "player", playerGo.GetComponent<PlayerController2D>());
        }
        else if (waterGo != null)
        {
            SetReference(so, "target", waterGo.transform);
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
        rt.sizeDelta = new Vector2(1400f, 200f);

        var tmp = textGo.AddComponent<TextMeshProUGUI>();
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (font != null) tmp.font = font;
        else Debug.LogWarning("[WaterVolumeSetupTool] 找不到中文字型 " + FontAssetPath + "，操作說明的中文可能顯示為方框。");
        tmp.fontSize = 28f;
        tmp.color = new Color(1f, 1f, 1f, 0.85f);
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.raycastTarget = false;
        tmp.text =
            "水域浮力測試\n" +
            (includePlayer ? "A / D 或 ← → 走進水裡：動作變黏、身體會浮起（浮力 / 水阻靠施力，不改控制器）\n" : "") +
            (includeBalls ? "上方的彈力球掉進水裡會浮起、上下晃動\n" : "") +
            "水感（浮力 / 水阻 / 水流）→ " + ConfigPath + "（Play 中改也會即時生效）\n" +
            "想放大 / 縮小水池 → 選取 Water，改它的 BoxCollider2D 尺寸";
    }

    /// <summary>
    /// 建立一塊平台：有 GroundPlatform Prefab 就用它的實例（保留專案配色與 Layer），
    /// 沒有就自建簡易版本，兩種情況都能正常擋住水與物件。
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
        else Debug.LogWarning("[WaterVolumeSetupTool] 平台「" + name + "」沒有 BoxCollider2D，物件會直接穿過去。");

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

    private static void SetVector3(SerializedObject so, string propertyName, Vector3 value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.vector3Value = value;
    }

    #endregion
}
