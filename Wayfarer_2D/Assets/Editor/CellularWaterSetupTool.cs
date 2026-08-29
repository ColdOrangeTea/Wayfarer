using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 格狀水體（Cellular Water）的一鍵產生工具（EditorWindow）。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   Assets/Prefabs/SideAction/WaterCellSprite.png   一張白色方塊圖（給 Tile 用，1 格 = 1 世界單位）
///   Assets/Data/SideAction/SolidRock.asset           實心地形 Tile（有碰撞）
///   Assets/Data/SideAction/WaterCell.asset           水的 Tile（無碰撞，靠模擬逐格上色 / 縮放）
///   Assets/Data/SideAction/WaterConfig.asset         水域參數設定表（浮力 / 水阻，與 WaterVolume 共用同一種設定表）
///   Assets/Scenes/CellularWaterSample.unity          示範場景（階梯狀地形 + 頂端湧泉 + 會浮的玩家與球 + 操作說明）
///   並自動補齊專案 Layer：Ground
///
/// 這是「Tilemap 格狀淹沒式」的水：水量逐格往低處流、由低往高淹滿、靠壓力找平、破洞會漏，
/// 泡在裡面的物件（掛 WaterFloatBody2D）會浮起、划水會推出波紋。
///
/// 使用方式：
///   Unity 選單 → Tools → SideAction → 格狀水體 (Cellular Water Setup) 開啟本視窗，按「生成示範場景」。
///   Play 後：頂端湧泉會不斷冒水、沿階梯往下流、積在低處；
///            滑鼠左鍵加水、右鍵挖水、R 清空；玩家 / 球走進水裡會浮、划水會起浪。
///
/// 可重複執行：圖 / Tile / 設定表皆載入後就地更新，存回同一路徑（GUID 不變）；示範場景會整份重建覆寫同一檔。
/// </summary>
public class CellularWaterSetupTool : EditorWindow
{
    #region 路徑與常數

    private const string PrefabDir = "Assets/Prefabs/SideAction";
    private const string DataDir = "Assets/Data/SideAction";
    private const string SceneDir = "Assets/Scenes";

    private const string CellSpritePath = PrefabDir + "/WaterCellSprite.png";
    private const string SolidTilePath = DataDir + "/SolidRock.asset";
    private const string WaterTilePath = DataDir + "/WaterCell.asset";
    private const string ConfigPath = DataDir + "/WaterConfig.asset";
    private const string ScenePath = SceneDir + "/CellularWaterSample.unity";

    private const string PlayerPrefabPath = PrefabDir + "/Player.prefab";
    private const string CameraPrefabPath = PrefabDir + "/FollowCamera.prefab";
    private const string BallPrefabPath = PrefabDir + "/BouncyBall.prefab";
    private const string FontAssetPath = "Assets/Font/TaipeiSansTCBeta-Regular SDF.asset";

    private const string GroundLayerName = "Ground";

    private const int SpritePixels = 16; // 白方塊圖的邊長像素；pixelsPerUnit 也設這個 → 1 格 = 1 世界單位

    private static readonly Color RockColor = new Color(0.24f, 0.22f, 0.26f);
    private static readonly Color CameraBgColor = new Color(0.07f, 0.09f, 0.12f);

    #endregion

    #region 視窗參數

    [SerializeField] private int gridWidth = 64;
    [SerializeField] private int gridHeight = 32;
    [SerializeField] private bool includePlayer = true;
    [SerializeField] private bool includeBalls = true;
    [SerializeField] private int ballCount = 6;
    [SerializeField] private float emitterRate = 0.35f;

    #endregion

    #region 選單與 GUI

    [MenuItem("Tools/SideAction/格狀水體 (Cellular Water Setup)")]
    public static void Open()
    {
        var window = GetWindow<CellularWaterSetupTool>(true, "格狀水體", true);
        window.minSize = new Vector2(430f, 480f);
        window.Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "產生「Tilemap 格狀淹沒式」的水：真的會往低處流、由低往高淹、靠壓力找平、破洞會漏。\n" +
            "泡在裡面的物件（掛 WaterFloatBody2D）會浮起、划水會推出波紋。\n" +
            "會另建一套 Tilemap 地形與示範場景，不動你現有的場景。",
            MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("模擬網格", EditorStyles.boldLabel);
        gridWidth = EditorGUILayout.IntSlider(new GUIContent("寬（格）"), gridWidth, 24, 128);
        gridHeight = EditorGUILayout.IntSlider(new GUIContent("高（格）"), gridHeight, 16, 96);
        emitterRate = EditorGUILayout.Slider(new GUIContent("湧泉出水量", "頂端水龍頭每個模擬步注入的水量。"), emitterRate, 0.05f, 1f);

        EditorGUILayout.Space();
        includeBalls = EditorGUILayout.Toggle(new GUIContent("放彈力球", "放幾顆會浮的球（缺少 BouncyBall Prefab 時略過）。"), includeBalls);
        if (includeBalls) ballCount = EditorGUILayout.IntSlider(new GUIContent("球數"), ballCount, 1, 20);
        includePlayer = EditorGUILayout.Toggle(new GUIContent("放玩家", "放入 Player Prefab（缺少時略過）。"), includePlayer);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("產出路徑", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(WaterTilePath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(ConfigPath, EditorStyles.miniLabel);
        EditorGUILayout.LabelField(ScenePath, EditorStyles.miniLabel);

        EditorGUILayout.Space();
        if (GUILayout.Button("生成示範場景（會另存成 CellularWaterSample）", GUILayout.Height(38f)))
            BuildScene();

        if (GUILayout.Button("只生成 / 更新 Tile 與設定表"))
            GenerateAssetsWithDialog();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "Play 操作：\n" +
            "　滑鼠左鍵加水　右鍵挖水　R 清空\n" +
            (includePlayer ? "　A / D 或 ← → 走進水裡：會浮、動作變黏、划水起浪\n" : "") +
            "水感（浮力 / 水阻）→ " + ConfigPath + "\n" +
            "模擬參數（壓縮 / 流速 / 湧泉）→ 場景裡的 CellularWater 物件", MessageType.None);
    }

    #endregion

    #region 資產產生

    private void GenerateAssetsWithDialog()
    {
        EnsureAllAssets(out _, out _, out _);
        AssetDatabase.SaveAssets(); // 這顆按鈕不建場景，用完參考才存 / 更新資產
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("格狀水體",
            "已產生 / 更新：\n\n" + CellSpritePath + "\n" + SolidTilePath + "\n" + WaterTilePath + "\n" + ConfigPath, "OK");
    }

    /// <summary>確保白方塊圖、兩個 Tile、設定表都存在（就地更新，GUID 不變）。</summary>
    private static void EnsureAllAssets(out Tile solidTile, out Tile waterTile, out WaterConfigData config)
    {
        SideActionSetupTool.EnsureFolder(PrefabDir);
        SideActionSetupTool.EnsureFolder(DataDir);

        var sprite = EnsureCellSprite(); // 內部會處理 PNG 匯入（僅首次），且在建立 Tile 之前完成
        solidTile = EnsureTile(SolidTilePath, sprite, RockColor, Tile.ColliderType.Sprite);
        waterTile = EnsureTile(WaterTilePath, sprite, Color.white, Tile.ColliderType.None); // 顏色由模擬逐格覆寫
        config = LoadOrCreateConfig();

        // 重要：這裡「不」呼叫 AssetDatabase.Refresh()。Refresh 會讓剛用 CreateInstance / CreateAsset 建立、
        // 或剛 SetDirty 的 Tile 參考在同一幀短暫載不到（變 null），導致之後 SetTile 畫不出地形、waterTile 也指派成 null
        // → 地形空掉（玩家往下掉）、水看不到。改由呼叫端在「用完參考、存完場景」之後才 SaveAssets + Refresh。
        if (solidTile == null || waterTile == null || config == null)
            Debug.LogWarning("[CellularWaterSetupTool] Tile / 設定表建立失敗（solidTile=" + (solidTile != null) +
                " waterTile=" + (waterTile != null) + " config=" + (config != null) + "）。");
    }

    /// <summary>建立 / 載入一張白色方塊 Sprite（pixelsPerUnit = 邊長 → 1 格剛好 1 世界單位，Point 取樣避免糊邊）。</summary>
    private static Sprite EnsureCellSprite()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Sprite>(CellSpritePath);
        if (existing != null) return existing;

        var tex = new Texture2D(SpritePixels, SpritePixels, TextureFormat.RGBA32, false);
        var px = new Color32[SpritePixels * SpritePixels];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
        tex.SetPixels32(px);
        tex.Apply();

        string abs = Application.dataPath + CellSpritePath.Substring("Assets".Length);
        Directory.CreateDirectory(Path.GetDirectoryName(abs));
        File.WriteAllBytes(abs, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(CellSpritePath, ImportAssetOptions.ForceSynchronousImport);

        var importer = (TextureImporter)AssetImporter.GetAtPath(CellSpritePath);
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = SpritePixels;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(CellSpritePath);
    }

    /// <summary>建立 / 就地更新一個 Tile 資產。</summary>
    private static Tile EnsureTile(string path, Sprite sprite, Color color, Tile.ColliderType colliderType)
    {
        var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
        if (tile == null)
        {
            tile = ScriptableObject.CreateInstance<Tile>();
            AssetDatabase.CreateAsset(tile, path);
        }
        tile.sprite = sprite;
        tile.color = color;
        tile.colliderType = colliderType;
        EditorUtility.SetDirty(tile);
        return tile;
    }

    /// <summary>載入或建立水域參數設定表（與 WaterVolume 共用；已存在時不覆蓋使用者調參）。</summary>
    private static WaterConfigData LoadOrCreateConfig()
    {
        var asset = AssetDatabase.LoadAssetAtPath<WaterConfigData>(ConfigPath);
        if (asset != null) return asset;

        asset = CreateInstance<WaterConfigData>();
        // 預設水感（與 WaterVolumeSetupTool 一致）
        asset.buoyancy = 32f;
        asset.fullSubmergeDepth = 0.6f;
        asset.linearDrag = 3f;
        asset.angularDrag = 2f;
        asset.maxSpeed = 12f;
        asset.current = Vector2.zero;
        asset.splashMinSpeed = 3f;
        asset.entryDamping = 0.2f;
        asset.waterColor = new Color(0.25f, 0.55f, 0.85f, 0.55f);
        asset.sortingOrder = 11;
        AssetDatabase.CreateAsset(asset, ConfigPath);
        return asset;
    }

    #endregion

    #region 示範場景

    private void BuildScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        SideActionSetupTool.EnsureFolder(SceneDir);

        EnsureAllAssets(out Tile solidTile, out Tile waterTile, out WaterConfigData config);
        if (solidTile == null || waterTile == null || config == null)
        {
            EditorUtility.DisplayDialog("格狀水體", "Tile / 設定表產生失敗，場景已中止。詳情看 Console。", "OK");
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var light = GameObject.Find("Directional Light");
        if (light != null) DestroyImmediate(light);

        int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayerName);

        // ---- Grid + 兩張 Tilemap ----
        var gridGo = new GameObject("WaterGrid", typeof(Grid));
        gridGo.GetComponent<Grid>().cellSize = new Vector3(1f, 1f, 0f);

        var terrainTm = CreateTilemap(gridGo.transform, "Terrain", 0, groundLayer, addCollider: true);
        var waterTm = CreateTilemap(gridGo.transform, "WaterRender", config.sortingOrder, 0, addCollider: false);

        PaintTerrain(terrainTm, solidTile);

        // ---- 水體模擬管理器 ----
        var simGo = new GameObject("CellularWater", typeof(CellularWater2D));
        var sim = simGo.GetComponent<CellularWater2D>();
        var so = new SerializedObject(sim);
        SetRef(so, "terrainTilemap", terrainTm);
        SetRef(so, "waterTilemap", waterTm);
        SetRef(so, "waterTile", waterTile);
        so.FindProperty("regionOrigin").vector3IntValue = Vector3Int.zero;
        so.FindProperty("regionSize").vector2IntValue = new Vector2Int(gridWidth, gridHeight);

        // 頂端湧泉：放在最高一階的上方，水會沿階梯往下流、積在右下低處
        var emittersProp = so.FindProperty("emitters");
        emittersProp.arraySize = 1;
        var e0 = emittersProp.GetArrayElementAtIndex(0);
        e0.FindPropertyRelative("cell").vector3IntValue = new Vector3Int(3, gridHeight - 4, 0);
        e0.FindPropertyRelative("rate").floatValue = emitterRate;
        e0.FindPropertyRelative("enabled").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        // ---- 玩家 / 球（加 WaterFloatBody2D 才會浮）----
        GameObject playerGo = includePlayer ? PlacePlayer(sim, config) : null;
        if (includeBalls) BuildBalls(sim, config);

        SetupCamera(playerGo);
        BuildHintCanvas();

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Selection.activeGameObject = simGo;

        EditorUtility.DisplayDialog("格狀水體",
            "產生完成！\n\n場景：" + ScenePath + "\n\n" +
            "按 Play：頂端湧泉會冒水、沿階梯往低處流、積在右下並找平。\n" +
            "滑鼠左鍵加水、右鍵挖水（可挖破牆讓水漏出來）、R 清空。\n" +
            (includePlayer ? "玩家走進水裡會浮、動作變黏、划水起浪。\n" : "") +
            "\n水感 → " + ConfigPath + "；模擬參數 → 場景裡的 CellularWater 物件。", "OK");
    }

    /// <summary>建立一張 Tilemap（含 Renderer，選擇性含碰撞），掛在 Grid 底下。</summary>
    private static Tilemap CreateTilemap(Transform gridParent, string name, int sortingOrder, int layer, bool addCollider)
    {
        // 先掛到 Grid 底下再加 Tilemap 元件，避免「Tilemap 需要 Grid」的警告
        var go = new GameObject(name);
        go.transform.SetParent(gridParent, false);
        go.layer = layer;

        var tilemap = go.AddComponent<Tilemap>();
        go.AddComponent<TilemapRenderer>().sortingOrder = sortingOrder;

        if (addCollider)
        {
            go.AddComponent<TilemapCollider2D>();
            go.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Static; // 地形不動，用 Static 剛體讓碰撞更省
        }

        return tilemap;
    }

    /// <summary>
    /// 畫出示範地形：外圍牆 + 底 + 一段由左（高）往右（低）的階梯，
    /// 頂端湧泉的水會沿階梯往下流、積在右下形成深水池，並靠壓力在各階之間找平。
    /// </summary>
    private void PaintTerrain(Tilemap terrain, Tile solidTile)
    {
        int W = gridWidth, H = gridHeight;

        // 外圍左右牆 + 底
        for (int y = 0; y < H; y++)
        {
            SetSolid(terrain, solidTile, 0, y);
            SetSolid(terrain, solidTile, W - 1, y);
        }
        for (int x = 0; x < W; x++) SetSolid(terrain, solidTile, x, 0);

        // 階梯：內部每一直行填實心到 floorH(x)，floorH 由左往右遞減 → 一階一階往下
        int topFloor = H - 6;      // 左側最高階的地板高度
        int bottomFloor = 3;       // 右側最低階的地板高度
        int steps = 6;
        int stepW = Mathf.Max(1, (W - 2) / steps);

        for (int x = 1; x < W - 1; x++)
        {
            int s = Mathf.Clamp((x - 1) / stepW, 0, steps - 1);
            int floorH = Mathf.RoundToInt(Mathf.Lerp(topFloor, bottomFloor, s / (float)(steps - 1)));
            for (int y = 1; y < floorH; y++) SetSolid(terrain, solidTile, x, y);
        }
    }

    private static void SetSolid(Tilemap terrain, Tile tile, int x, int y)
    {
        terrain.SetTile(new Vector3Int(x, y, 0), tile);
    }

    private GameObject PlacePlayer(CellularWater2D sim, WaterConfigData config)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (prefab == null)
        {
            Debug.LogWarning("[CellularWaterSetupTool] 找不到 " + PlayerPrefabPath + "，示範場景不會放玩家。");
            return null;
        }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = new Vector3(6f, gridHeight - 4f, 0f); // 站在左側高階上

        // 加浮力組件（只在這個實例上覆寫，不動 Player Prefab）
        var floatBody = go.GetComponent<WaterFloatBody2D>();
        if (floatBody == null) floatBody = go.AddComponent<WaterFloatBody2D>();
        floatBody.Configure(sim, config);

        return go;
    }

    private void BuildBalls(CellularWater2D sim, WaterConfigData config)
    {
        var ballPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BallPrefabPath);
        if (ballPrefab == null)
        {
            Debug.LogWarning("[CellularWaterSetupTool] 找不到 " + BallPrefabPath + "，示範場景不會放球。");
            return;
        }

        var root = new GameObject("FloatingBalls");
        for (int i = 0; i < ballCount; i++)
        {
            float x = Mathf.Lerp(gridWidth * 0.35f, gridWidth * 0.85f, ballCount == 1 ? 0.5f : i / (float)(ballCount - 1));
            var go = (GameObject)PrefabUtility.InstantiatePrefab(ballPrefab);
            go.name = "FloatingBall " + (i + 1);
            go.transform.SetParent(root.transform, true);
            go.transform.position = new Vector3(x, gridHeight - 2f + (i % 3), 0f);

            var floatBody = go.GetComponent<WaterFloatBody2D>();
            if (floatBody == null) floatBody = go.AddComponent<WaterFloatBody2D>();
            floatBody.Configure(sim, config);
        }
    }

    private void SetupCamera(GameObject playerGo)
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
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = CameraBgColor;
            if (cameraGo.GetComponent<AudioListener>() == null) cameraGo.AddComponent<AudioListener>();
            if (cameraGo.GetComponent<CameraFollow2D>() == null) cameraGo.AddComponent<CameraFollow2D>();
        }

        cameraGo.transform.position = new Vector3(gridWidth * 0.5f, gridHeight * 0.5f, -10f);

        var follow = cameraGo.GetComponent<CameraFollow2D>();
        if (follow == null)
        {
            var cam = cameraGo.GetComponent<Camera>();
            if (cam != null) cam.orthographicSize = gridHeight * 0.55f;
            return;
        }

        var so = new SerializedObject(follow);
        SetFloat(so, "viewSize", gridHeight * 0.55f);
        SetVector3(so, "offset", new Vector3(0f, 0f, -10f));
        if (playerGo != null)
        {
            SetRef(so, "target", playerGo.transform);
            SetRef(so, "player", playerGo.GetComponent<PlayerController2D>());
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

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
        rt.sizeDelta = new Vector2(1500f, 200f);

        var tmp = textGo.AddComponent<TextMeshProUGUI>();
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (font != null) tmp.font = font;
        else Debug.LogWarning("[CellularWaterSetupTool] 找不到中文字型 " + FontAssetPath + "，操作說明的中文可能顯示為方框。");
        tmp.fontSize = 28f;
        tmp.color = new Color(1f, 1f, 1f, 0.85f);
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.raycastTarget = false;
        tmp.text =
            "格狀水體：頂端湧泉的水會沿階梯往低處流、積在右下並找平\n" +
            "滑鼠左鍵加水　右鍵挖水（可挖破牆看水漏出來）　R 清空\n" +
            (includePlayer ? "A / D 或 ← → 走進水裡：會浮、動作變黏、划水起浪\n" : "") +
            "水感 → " + ConfigPath + "　模擬參數 → 場景裡的 CellularWater 物件";
    }

    #endregion

    #region SerializedProperty 小工具

    private static void SetRef(SerializedObject so, string name, Object value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.objectReferenceValue = value;
    }

    private static void SetFloat(SerializedObject so, string name, float value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.floatValue = value;
    }

    private static void SetVector3(SerializedObject so, string name, Vector3 value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.vector3Value = value;
    }

    #endregion
}
