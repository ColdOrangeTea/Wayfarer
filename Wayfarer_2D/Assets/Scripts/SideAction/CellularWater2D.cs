using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 格狀水體模擬（Cellular Water，Terraria / Dwarf Fortress 風）：把一塊 Tilemap 區域切成方格，
/// 每格存一份「水量（質量）」，用經典的「質量 + 壓力（stable state）」細胞自動機讓水：
///   - 往低處流（優先往下、再往左右均分）
///   - 由低往高把地形淹滿、積在低處
///   - 靠壓力找平（連通管：兩邊水位會拉平，甚至能被壓上去一點）
///   - 破一個洞就會從洞口漏光
///
/// 地形來源是一張「實心 Tilemap」（terrainTilemap）：有 tile 的格子 = 牆 / 地板，水不會進去；
/// 水的外觀畫在另一張「水 Tilemap」（waterTilemap）上，用每格的縮放矩陣表現水位高低（半滿的格子只畫下半截）。
///
/// 浮力不在這裡：泡在水裡的物件請掛 <see cref="WaterFloatBody2D"/>，它會向本模擬查詢水面高度再施浮力，
/// 順便在移動時推動水面產生波紋（生物划水的晃動）。
///
/// 對外接口：TryGetSurfaceY / IsWaterAt / AddWaterWorld / Displace（供浮力與波動查詢與擾動），
///           以及 Inspector 上的湧泉（emitters）與滑鼠沙盒（加水 / 挖水 / 重置）。
///
/// 此系統由 A_Good_Ink 使用 AI 生成。
/// </summary>
[DisallowMultipleComponent]
public class CellularWater2D : MonoBehaviour
{
    [System.Serializable]
    public class Emitter
    {
        [Tooltip("湧泉所在的 Tilemap 格座標（水會從這格持續冒出來）。")]
        public Vector3Int cell;

        [Tooltip("每個模擬步注入的水量。")]
        public float rate = 0.35f;

        [Tooltip("是否啟用這個湧泉。")]
        public bool enabled = true;
    }

    [Header("Tilemap 引用")]
    [Tooltip("實心地形 Tilemap：有 tile 的格子算牆 / 地板，水不會流進去。")]
    [SerializeField] private Tilemap terrainTilemap;

    [Tooltip("水的外觀 Tilemap（渲染用，別放地形）。每格會依水量縮放高度表現水位。")]
    [SerializeField] private Tilemap waterTilemap;

    [Tooltip("畫水用的 Tile（一張填滿整格的方塊，colliderType 設 None）。")]
    [SerializeField] private TileBase waterTile;

    [Header("模擬範圍（Tilemap 格座標）")]
    [Tooltip("模擬區左下角的格座標。區域外一律視為實心牆（水不會流出邊界）。")]
    [SerializeField] private Vector3Int regionOrigin = Vector3Int.zero;

    [Tooltip("模擬區的寬高（格數）。越大越吃效能；示範用 64×32 很流暢。")]
    [SerializeField] private Vector2Int regionSize = new Vector2Int(64, 32);

    [Header("模擬參數")]
    // 每格「正常」的滿水量固定為 1（水位以「幾格」為單位，程式與外觀都預設 1，故設常數不開放調整）。
    private const float MaxMass = 1f;

    [Tooltip("壓縮量：底層的水在壓力下可以比 1 再多裝一點（連通管找平、被壓上去靠它）。0.02 是經典值。")]
    [SerializeField, Range(0f, 0.2f)] private float maxCompress = 0.02f;

    [Tooltip("低於這個水量的格子視為空（避免無限小數殘留）。")]
    [SerializeField] private float minMass = 0.005f;

    [Tooltip("單一格子一個模擬步最多流出的水量（越大流得越快、越不穩定）。")]
    [SerializeField, Range(0.1f, 1f)] private float maxSpeed = 1f;

    [Tooltip("流量平滑門檻：大於它的流量會取一半，讓水面比較快靜下來、不會一直抖。")]
    [SerializeField] private float minFlow = 0.01f;

    [Tooltip("幾個物理步跑一次模擬（1 = 每個 FixedUpdate 都跑）。調大 = 省效能但水變慢。")]
    [SerializeField, Min(1)] private int simInterval = 1;

    [Header("外觀")]
    [Tooltip("渲染方式。SmoothMesh = 圓滑水面（每直行水面高度跨行平滑後生成 mesh，執行期自建、不需場景資產）；" +
             "BlockyTiles = 原本的方塊磚（需要 Water Tile）。")]
    [SerializeField] private WaterRenderMode renderMode = WaterRenderMode.SmoothMesh;

    [Tooltip("水面平滑次數（僅 SmoothMesh）：越大水面越圓滑柔和，太大會太平。2~3 通常剛好。")]
    [SerializeField, Range(0, 8)] private int surfaceSmoothing = 3;

    [Tooltip("水的繪製排序：數字越大畫在越前面（蓋在玩家 / 球前面呈現半透明的泡水感）。")]
    [SerializeField] private int sortingOrder = 11;

    [Tooltip("淺水（剛好一格）的顏色。SmoothMesh 用它當水面附近的顏色。")]
    [SerializeField] private Color shallowColor = new Color(0.35f, 0.65f, 0.95f, 0.55f);

    [Tooltip("深水（壓力大 / 很深）的顏色。SmoothMesh 用它當水底的顏色（形成上淺下深的漸層）。")]
    [SerializeField] private Color deepColor = new Color(0.12f, 0.35f, 0.70f, 0.80f);

    /// <summary>水的渲染方式。</summary>
    public enum WaterRenderMode { SmoothMesh, BlockyTiles }

    [Header("湧泉（持續冒水）")]
    [Tooltip("一組會持續注水的格子（做水龍頭 / 泉眼 / 破管）。")]
    [SerializeField] private Emitter[] emitters = new Emitter[0];

    [Header("滑鼠沙盒（測試用）")]
    [Tooltip("啟用滑鼠加水 / 挖水（方便在 Play 中測試）。")]
    [SerializeField] private bool allowMouseEditing = true;

    [Tooltip("滑鼠左鍵每步加的水量。")]
    [SerializeField] private float brushAddAmount = 1f;

    [Tooltip("筆刷半徑（格）。")]
    [SerializeField, Min(0)] private int brushRadius = 1;

    [Tooltip("清空所有水的按鍵。")]
    [SerializeField] private KeyCode resetKey = KeyCode.R;

    private float[] mass;      // 目前水量
    private float[] newMass;   // 這一步計算後的水量
    private bool[] hadTile;    // 上一次渲染時該格是否有畫水（減少 SetTile 次數）
    private int w, h;
    private int stepCounter;
    private bool warned;

    // ---- 圓滑水面 mesh（SmoothMesh 模式，執行期自建，不存進場景）----
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private Mesh waterMesh;
    private Material meshMaterial;
    private bool clearedTilesForMesh;                 // 切到 mesh 模式時清一次殘留方塊磚
    private float[] colTop, colBottom;                // 每直行的水面 / 水底世界 Y
    private float[] colSmooth;                         // 平滑用暫存
    private bool[] colHas;                             // 每直行是否有水
    private readonly List<Vector3> meshVerts = new List<Vector3>();
    private readonly List<int> meshTris = new List<int>();
    private readonly List<Color> meshCols = new List<Color>();
    private readonly List<Vector2> meshUV = new List<Vector2>();

    private Vector3 CellSize => waterTilemap != null ? waterTilemap.cellSize : Vector3.one;

    private void Awake()
    {
        EnsureAllocated();
    }

    private void OnValidate()
    {
        // 編輯器改範圍時重新配置（延後執行避免在 OnValidate 期間動 Tilemap）
        if (Application.isPlaying) EnsureAllocated();
    }

    /// <summary>依目前的 regionSize 配置陣列（尺寸變了會重建並清空水）。</summary>
    public void EnsureAllocated()
    {
        int nw = Mathf.Max(1, regionSize.x);
        int nh = Mathf.Max(1, regionSize.y);
        if (mass != null && nw == w && nh == h) return;

        w = nw; h = nh;
        mass = new float[w * h];
        newMass = new float[w * h];
        hadTile = new bool[w * h];
    }

    private int Idx(int x, int y) => x + y * w;

    /// <summary>
    /// 保險機制：沒有在 Inspector 指定 waterTile 時，於執行期即時建立一塊白方塊臨時水磚，
    /// 確保水一定畫得出來（外觀是白色，非最終美術，只是不讓「看不到水」發生）。
    /// 這些臨時資源標記 DontSave，不會被存進場景 / 專案。
    /// </summary>
    private void EnsureRuntimeWaterTile()
    {
        if (waterTile != null) return;

        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        var px = tex.GetPixels32();
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
        tex.SetPixels32(px);
        tex.Apply();

        var sprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        sprite.hideFlags = HideFlags.DontSave;

        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.hideFlags = HideFlags.DontSave;
        tile.sprite = sprite;
        tile.color = Color.white;
        tile.colliderType = Tile.ColliderType.None;
        waterTile = tile;

        Debug.LogWarning("[CellularWater2D] " + name + " 未指定 waterTile，已於執行期建立臨時水磚（白方塊）。" +
            "建議在 Inspector 的 Water Tile 欄位指定 WaterCell 以取得正確外觀。", this);
    }

    private void Update()
    {
        if (allowMouseEditing) HandleMouseEditing();
        if (Input.GetKeyDown(resetKey)) Clear();
    }

    private void FixedUpdate()
    {
        // 方塊磚模式才需要水磚（圓滑 mesh 模式不需要）
        if (renderMode == WaterRenderMode.BlockyTiles && waterTile == null) EnsureRuntimeWaterTile();

        bool needTile = renderMode == WaterRenderMode.BlockyTiles;
        if (terrainTilemap == null || waterTilemap == null || (needTile && waterTile == null))
        {
            if (!warned)
            {
                Debug.LogWarning("[CellularWater2D] " + name + " 缺少 Tilemap 引用，模擬不會執行。" +
                    "請執行 Tools → SideAction → 格狀水體 (Cellular Water Setup) 產生完整場景，或在 Inspector 補齊引用。", this);
                warned = true;
            }
            return;
        }

        EnsureAllocated();

        if (++stepCounter < simInterval) return;
        stepCounter = 0;

        InjectEmitters();
        Step();

        if (renderMode == WaterRenderMode.SmoothMesh) RenderMesh();
        else Render();
    }

    #region 模擬核心

    /// <summary>某格是否為實心（區域外 = 牆；地形 Tilemap 有 tile = 牆）。</summary>
    private bool SolidAt(int x, int y)
    {
        if (x < 0 || x >= w || y < 0 || y >= h) return true;
        return terrainTilemap.HasTile(new Vector3Int(regionOrigin.x + x, regionOrigin.y + y, 0));
    }

    /// <summary>某格目前的水量（實心 / 區域外回傳 0）。</summary>
    private float MassAt(int x, int y)
    {
        if (SolidAt(x, y)) return 0f;
        return mass[Idx(x, y)];
    }

    /// <summary>
    /// 一格在「上下總水量為 total」時，下面那格應有的穩定水量（stable state）。
    /// 這條函式是連通管找平與壓縮的關鍵：total ≤ 1 時全部沉到下面；更多時上面才開始留水。
    /// </summary>
    private float StableState(float total)
    {
        if (total <= 1f) return 1f;
        if (total < 2f * MaxMass + maxCompress)
            return (MaxMass * MaxMass + total * maxCompress) / (MaxMass + maxCompress);
        return (total + maxCompress) / 2f;
    }

    /// <summary>跑一個模擬步：每格把水往下 → 左右 → （壓力）往上分配。</summary>
    private void Step()
    {
        Array.Copy(mass, newMass, mass.Length);

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (SolidAt(x, y)) { newMass[Idx(x, y)] = 0f; continue; }

                float remaining = mass[Idx(x, y)];
                if (remaining <= 0f) continue;

                float flow;

                // ---- 往下 ----
                if (!SolidAt(x, y - 1))
                {
                    flow = StableState(remaining + MassAt(x, y - 1)) - MassAt(x, y - 1);
                    if (flow > minFlow) flow *= 0.5f;             // 平滑：大流量取一半
                    flow = Mathf.Clamp(flow, 0f, Mathf.Min(maxSpeed, remaining));
                    newMass[Idx(x, y)] -= flow;
                    newMass[Idx(x, y - 1)] += flow;
                    remaining -= flow;
                }

                // ---- 往左 ----
                if (remaining > 0f && !SolidAt(x - 1, y))
                {
                    flow = (mass[Idx(x, y)] - MassAt(x - 1, y)) / 4f;
                    if (flow > minFlow) flow *= 0.5f;
                    flow = Mathf.Clamp(flow, 0f, remaining);
                    newMass[Idx(x, y)] -= flow;
                    newMass[Idx(x - 1, y)] += flow;
                    remaining -= flow;
                }

                // ---- 往右 ----
                if (remaining > 0f && !SolidAt(x + 1, y))
                {
                    flow = (mass[Idx(x, y)] - MassAt(x + 1, y)) / 4f;
                    if (flow > minFlow) flow *= 0.5f;
                    flow = Mathf.Clamp(flow, 0f, remaining);
                    newMass[Idx(x, y)] -= flow;
                    newMass[Idx(x + 1, y)] += flow;
                    remaining -= flow;
                }

                // ---- 往上（壓力）----
                if (remaining > 0f && !SolidAt(x, y + 1))
                {
                    flow = remaining - StableState(remaining + MassAt(x, y + 1));
                    if (flow > minFlow) flow *= 0.5f;
                    flow = Mathf.Clamp(flow, 0f, Mathf.Min(maxSpeed, remaining));
                    newMass[Idx(x, y)] -= flow;
                    newMass[Idx(x, y + 1)] += flow;
                    remaining -= flow;
                }
            }
        }

        // 寫回，並把極小殘量歸零
        var tmp = mass; mass = newMass; newMass = tmp;
        for (int i = 0; i < mass.Length; i++)
            if (mass[i] < minMass * 0.5f) mass[i] = 0f;
    }

    private void InjectEmitters()
    {
        if (emitters == null) return;
        for (int i = 0; i < emitters.Length; i++)
        {
            var e = emitters[i];
            if (e == null || !e.enabled || e.rate <= 0f) continue;
            int gx = e.cell.x - regionOrigin.x;
            int gy = e.cell.y - regionOrigin.y;
            if (gx < 0 || gx >= w || gy < 0 || gy >= h) continue;
            if (SolidAt(gx, gy)) continue;
            mass[Idx(gx, gy)] += e.rate;
        }
    }

    #endregion

    #region 渲染

    /// <summary>把水量畫到水 Tilemap：半滿的格子只畫下半截，顏色依水量由淺到深。</summary>
    private void Render()
    {
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = Idx(x, y);
                var pos = new Vector3Int(regionOrigin.x + x, regionOrigin.y + y, 0);
                float m = SolidAt(x, y) ? 0f : mass[i];

                if (m <= minMass)
                {
                    if (hadTile[i]) { waterTilemap.SetTile(pos, null); hadTile[i] = false; }
                    continue;
                }

                // 上方也有水 → 這格畫滿（避免堆疊的半滿格之間出現縫）；否則依水量畫出水面高度
                float above = MassAt(x, y + 1);
                float fill = above > minMass ? 1f : Mathf.Clamp01(m);

                if (!hadTile[i]) { waterTilemap.SetTile(pos, waterTile); hadTile[i] = true; }
                waterTilemap.SetTileFlags(pos, TileFlags.None); // 允許逐格改顏色與矩陣

                // 顏色：淺 → 深（水越深 / 壓力越大越深）
                waterTilemap.SetColor(pos, Color.Lerp(shallowColor, deepColor, Mathf.Clamp01(m)));

                // 縮放矩陣：高度 = fill，並往下平移讓水貼齊格子底部
                float cy = CellSize.y;
                var matrix = Matrix4x4.TRS(
                    new Vector3(0f, -(1f - fill) * 0.5f * cy, 0f),
                    Quaternion.identity,
                    new Vector3(1f, fill, 1f));
                waterTilemap.SetTransformMatrix(pos, matrix);
            }
        }
    }

    /// <summary>
    /// 圓滑水面：以「每直行的水面高度」為主體，跨行做幾次平滑後生成一條連續的水面折線，
    /// 往下填到水底，組成一片圓滑、帶上淺下深漸層的水 mesh（取代方塊磚的稜角）。
    /// mesh 與材質都在執行期自建、標記 DontSave，不會存進場景 / 專案。
    /// </summary>
    private void RenderMesh()
    {
        EnsureMesh();

        // 切到 mesh 模式時，把可能殘留在水 Tilemap 上的方塊磚清掉一次
        if (!clearedTilesForMesh && waterTilemap != null)
        {
            waterTilemap.ClearAllTiles();
            clearedTilesForMesh = true;
        }

        if (colTop == null || colTop.Length != w)
        {
            colTop = new float[w];
            colBottom = new float[w];
            colSmooth = new float[w];
            colHas = new bool[w];
        }

        float cellH = CellSize.y;
        float cellW = CellSize.x;

        // 1) 每直行的水面（top）與水底（bottom）世界 Y
        for (int x = 0; x < w; x++)
            colHas[x] = ColumnWater(x, cellH, out colTop[x], out colBottom[x]);

        // 2) 只平滑水面高度（跨行取有水鄰居的平均），做出圓滑折線
        for (int pass = 0; pass < surfaceSmoothing; pass++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!colHas[x]) { colSmooth[x] = colTop[x]; continue; }
                float sum = colTop[x]; int cnt = 1;
                if (x > 0 && colHas[x - 1]) { sum += colTop[x - 1]; cnt++; }
                if (x < w - 1 && colHas[x + 1]) { sum += colTop[x + 1]; cnt++; }
                colSmooth[x] = sum / cnt;
            }
            var tmp = colTop; colTop = colSmooth; colSmooth = tmp;
        }

        // 3) 組 mesh：相鄰兩個有水的直行之間拉一段四邊形（底邊沿水底、頂邊沿平滑水面）
        meshVerts.Clear(); meshTris.Clear(); meshCols.Clear(); meshUV.Clear();

        int prevB = -1, prevT = -1;
        bool prevValid = false;
        float baseX = waterTilemap.CellToWorld(new Vector3Int(regionOrigin.x, regionOrigin.y, 0)).x;
        Vector3 off = transform.position; // 頂點以本物件位置為基準（mesh 子物件 localPosition = 0）

        for (int x = 0; x < w; x++)
        {
            if (!colHas[x]) { prevValid = false; continue; }

            float xc = baseX + (x + 0.5f) * cellW; // 直行中心的世界 X
            int bI = meshVerts.Count;
            meshVerts.Add(new Vector3(xc - off.x, colBottom[x] - off.y, 0f)); meshCols.Add(deepColor); meshUV.Add(Vector2.zero);
            int tI = meshVerts.Count;
            meshVerts.Add(new Vector3(xc - off.x, colTop[x] - off.y, 0f)); meshCols.Add(shallowColor); meshUV.Add(Vector2.zero);

            if (prevValid)
            {
                meshTris.Add(prevB); meshTris.Add(prevT); meshTris.Add(tI);
                meshTris.Add(prevB); meshTris.Add(tI); meshTris.Add(bI);
            }
            prevValid = true; prevB = bI; prevT = tI;
        }

        waterMesh.Clear();
        waterMesh.SetVertices(meshVerts);
        waterMesh.SetColors(meshCols);
        waterMesh.SetUVs(0, meshUV);
        waterMesh.SetTriangles(meshTris, 0);
    }

    /// <summary>某直行的水面 / 水底世界 Y（含半滿格的部分水位）。沒有水回傳 false。</summary>
    private bool ColumnWater(int gx, float cellH, out float top, out float bottom)
    {
        top = 0f; bottom = 0f;
        bool any = false;
        for (int gy = 0; gy < h; gy++)
        {
            float m = MassAt(gx, gy);
            if (m <= minMass) continue;

            float cellBottom = waterTilemap.CellToWorld(new Vector3Int(regionOrigin.x + gx, regionOrigin.y + gy, 0)).y;
            float t = MassAt(gx, gy + 1) > minMass ? cellBottom + cellH : cellBottom + Mathf.Clamp01(m) * cellH;

            if (!any) { any = true; bottom = cellBottom; top = t; }
            else { if (cellBottom < bottom) bottom = cellBottom; if (t > top) top = t; }
        }
        return any;
    }

    /// <summary>建立圓滑水面用的 MeshFilter / MeshRenderer / 材質（執行期，DontSave）。</summary>
    private void EnsureMesh()
    {
        if (meshRenderer != null) return;

        var go = new GameObject("WaterMesh (runtime)") { hideFlags = HideFlags.DontSave };
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.zero;

        meshFilter = go.AddComponent<MeshFilter>();
        meshRenderer = go.AddComponent<MeshRenderer>();

        waterMesh = new Mesh { name = "CellularWaterMesh" };
        waterMesh.MarkDynamic();
        meshFilter.sharedMesh = waterMesh;

        // Sprites/Default：支援頂點色與透明混合，且 Cull Off（不用管三角形正反面），2D 專案一定內建
        var shader = Shader.Find("Sprites/Default");
        meshMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
        meshMaterial.mainTexture = Texture2D.whiteTexture; // 白貼圖 × 頂點色 = 顯示水色
        meshRenderer.sharedMaterial = meshMaterial;
        meshRenderer.sortingOrder = sortingOrder;
    }

    #endregion

    #region 對外接口（浮力 / 波動 / 加水）

    /// <summary>
    /// 查詢某個世界 X 位置的水面高度（世界 Y）。從該直行最上面往下找第一格有水的格子，
    /// 水面 = 該格底部 + 水量比例 × 格高。沒有水回傳 false。供浮力判斷吃水深度。
    /// </summary>
    public bool TryGetSurfaceY(float worldX, out float surfaceY)
    {
        surfaceY = 0f;
        if (waterTilemap == null || mass == null) return false;

        int gx = waterTilemap.WorldToCell(new Vector3(worldX, 0f, 0f)).x - regionOrigin.x;
        if (gx < 0 || gx >= w) return false;

        for (int gy = h - 1; gy >= 0; gy--)
        {
            float m = MassAt(gx, gy);
            if (m <= minMass) continue;

            Vector3 cellCorner = waterTilemap.CellToWorld(new Vector3Int(regionOrigin.x + gx, regionOrigin.y + gy, 0));
            surfaceY = cellCorner.y + Mathf.Clamp01(m) * CellSize.y;
            return true;
        }
        return false;
    }

    /// <summary>該世界座標所在的格子目前是否有水。</summary>
    public bool IsWaterAt(Vector2 worldPos)
    {
        if (waterTilemap == null || mass == null) return false;
        var c = waterTilemap.WorldToCell(worldPos);
        int gx = c.x - regionOrigin.x, gy = c.y - regionOrigin.y;
        if (gx < 0 || gx >= w || gy < 0 || gy >= h) return false;
        return MassAt(gx, gy) > minMass;
    }

    /// <summary>在指定世界座標注入 / 抽走水（負值 = 抽走）。滑鼠沙盒與程式端加水都走這裡。</summary>
    public void AddWaterWorld(Vector2 worldPos, float amount)
    {
        if (waterTilemap == null || mass == null) return;
        var c = waterTilemap.WorldToCell(worldPos);
        int gx = c.x - regionOrigin.x, gy = c.y - regionOrigin.y;
        if (gx < 0 || gx >= w || gy < 0 || gy >= h) return;
        if (SolidAt(gx, gy)) return;
        mass[Idx(gx, gy)] = Mathf.Max(0f, mass[Idx(gx, gy)] + amount);
    }

    /// <summary>
    /// 把某處水面的水往水平方向推一點（生物划水推出的波紋）：質量守恆，只是把水挪到旁邊格子，
    /// 讓水面高低起伏後由模擬自然傳播成波。
    /// </summary>
    public void Displace(Vector2 worldPos, int dir, float amount)
    {
        if (waterTilemap == null || mass == null || amount <= 0f || dir == 0) return;

        int gx = waterTilemap.WorldToCell(worldPos).x - regionOrigin.x;
        if (gx < 0 || gx >= w) return;

        // 找這一直行的水面格
        for (int gy = h - 1; gy >= 0; gy--)
        {
            if (MassAt(gx, gy) <= minMass) continue;

            float take = Mathf.Min(amount, mass[Idx(gx, gy)]);
            mass[Idx(gx, gy)] -= take;

            int nx = gx + Mathf.Clamp(dir, -1, 1);
            if (nx >= 0 && nx < w && !SolidAt(nx, gy)) mass[Idx(nx, gy)] += take; // 推向前方
            else mass[Idx(gx, gy)] += take;                                        // 前方是牆 → 原地堆高（撞牆浪花）
            return;
        }
    }

    /// <summary>清空所有水（重置測試）。</summary>
    public void Clear()
    {
        if (mass == null) return;
        Array.Clear(mass, 0, mass.Length);
        if (waterTilemap == null) return;
        if (renderMode == WaterRenderMode.SmoothMesh) RenderMesh();
        else Render();
    }

    #endregion

    private void HandleMouseEditing()
    {
        bool add = Input.GetMouseButton(0);
        bool remove = Input.GetMouseButton(1);
        if (!add && !remove) return;

        var cam = Camera.main;
        if (cam == null) return;

        Vector3 wp = cam.ScreenToWorldPoint(Input.mousePosition);
        var c = waterTilemap.WorldToCell(wp);
        float delta = (add ? brushAddAmount : -brushAddAmount);

        for (int dy = -brushRadius; dy <= brushRadius; dy++)
            for (int dx = -brushRadius; dx <= brushRadius; dx++)
            {
                var cell = new Vector3Int(c.x + dx, c.y + dy, 0);
                Vector3 cw = waterTilemap.GetCellCenterWorld(cell);
                AddWaterWorld(cw, delta);
            }
    }

    private void OnDrawGizmosSelected()
    {
        // 畫出模擬範圍框
        if (waterTilemap == null) return;
        Vector3 min = waterTilemap.CellToWorld(regionOrigin);
        Vector3 max = waterTilemap.CellToWorld(regionOrigin + new Vector3Int(regionSize.x, regionSize.y, 0));
        Gizmos.color = new Color(0.3f, 0.7f, 1f, 0.8f);
        Gizmos.DrawWireCube((min + max) * 0.5f, max - min);
    }
}
