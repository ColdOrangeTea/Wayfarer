using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 彈力球參數設定表（ScriptableObject）：集中管理球的大小、重量、彈力、摩擦、
/// 阻力與外觀，讓「調手感」不需要改程式碼，也不必一顆一顆球去改 Inspector。
/// 由 Assets 右鍵 → Create → SideAction → 彈力球參數設定表 建立，
/// 或執行 Tools → SideAction → 彈力球與球池 自動產生。
///
/// 一份設定表 = 一種球。想要「大鐵球」與「小超彈球」同時存在，就複製成兩份設定表，
/// 或在單顆球的 BouncyBall2D 上用「個別覆寫」欄位微調（覆寫優先於設定表）。
///
/// 踩踏的設計取向：**球就是球**。它輕、會被輕易推開，踩上去的動力也會把它擠開、踩滾走，
/// 玩家不保證能在上面站穩 —— 能做到的是「踩得到、踩到的瞬間算著地、可以起跳」。
/// 唯一的介入是 riderBounceSpeed：把踩上來的人的回彈速度夾住，動能改為傳給球，
/// 否則這麼彈的球會直接把人彈上天，連踩一下都做不到。
/// 想要更像平台（球被踩住就穩住不動）再打開「站穩輔助」區塊的三個參數，預設全關。
///
/// 幾個容易踩雷的物理常識：
///   - bounciness（彈力）在 Unity 2D 只吃 0~1，1 = 完全彈性（永遠彈回同樣高度）。
///     兩個碰撞體的彈力取「較大值」，所以球是 0.8、地板沒材質時，結果仍是 0.8。
///   - 球一直彈到最後會停不下來的小抖動，是被 Physics2D 的彈跳門檻（bounceThreshold）吃掉的；
///     想讓球彈得更久，把它調小（BallPitSpawner 上有欄位可一鍵套用），
///     或直接用本表的 minBounceRatio「最低彈跳保證」把彈起速度補回來。
///   - 半徑很小 + 速度很快的球會穿透地形，記得保持 continuousCollision 勾選。
///   - 要讓玩家踩得到球，球所在的 Layer 必須在玩家 PlayerController2D 的「地面判定」遮罩裡
///     （Editor 工具會自動把 BouncyBall Layer 加進去）。
/// </summary>
[CreateAssetMenu(fileName = "BouncyBallConfig", menuName = "SideAction/彈力球參數設定表 (BouncyBallConfigData)")]
public class BouncyBallConfigData : ScriptableObject
{
    [Header("大小")]
    [Tooltip("球的半徑（世界單位）。玩家全高約 1.6，所以 0.4 = 膝蓋高度的球。")]
    [Min(0.01f)] public float radius = 0.4f;

    [Tooltip("隨機大小的變化幅度（比例）。0.35 = 半徑會在 65% ~ 135% 之間隨機；0 = 每顆球一樣大。\n" +
             "只有「生成時隨機化」的球（球池生成器產生的）才會用到。")]
    [Range(0f, 0.9f)] public float radiusVariation = 0.35f;

    [Header("重量")]
    [Tooltip("重量的決定方式。ByDensity = 大球自動比小球重（直覺）；FixedMass = 不管大小都一樣重（可做海灘球 / 鉛珠）。")]
    public BallMassMode massMode = BallMassMode.ByDensity;

    [Tooltip("固定質量（massMode = FixedMass 時生效）。")]
    [Min(0.001f)] public float mass = 1f;

    [Tooltip("密度（massMode = ByDensity 時生效）：質量 = 密度 × π × 半徑²。\n" +
             "玩家的質量是 1，所以密度 1.6 的標準球（半徑 0.4）約 0.8 —— 比玩家輕，走過去一撞就飛。\n" +
             "1 ≒ 保麗龍球、5 ≒ 實心橡膠球、20 ≒ 鐵球（撞得動比它輕的東西）。\n" +
             "想要球更難推就調高；注意大球的質量是平方成長，半徑 1.5 的球會是標準球的 14 倍重。")]
    [Min(0.001f)] public float density = 1.6f;

    [Header("彈力 / 摩擦")]
    [Tooltip("彈力（0 = 落地就不彈、1 = 彈回原本高度）。0.75 ≒ 籃球，0.9 以上 = 超彈力球。")]
    [Range(0f, 1f)] public float bounciness = 0.85f;

    [Tooltip("摩擦力（0 = 完全打滑不會轉、1 = 咬地滾動）。太低的球撞牆後只會平移不會旋轉。")]
    [Range(0f, 1f)] public float friction = 0.35f;

    [Tooltip("共用物理材質（可留空）。指定後所有球共用同一份材質資產，效能最好；\n" +
             "Editor 工具會自動把上面的彈力 / 摩擦同步進這份材質。\n" +
             "單顆球用「個別覆寫」改彈力時，該球會在 Play 中自動改用另一份暫存材質，不會污染這份資產。")]
    public PhysicsMaterial2D physicsMaterial;

    [Header("彈跳質感（讓球輕易彈起來）")]
    [Tooltip("最低彈跳保證：撞到地形後，至少要以「撞進去的速度 × 此比例」彈開。\n" +
             "純物理的彈力會被阻尼與 Physics2D 的彈跳門檻吃掉，球彈兩三下就死在地上；\n" +
             "這個保證會把彈起速度補回來，球才有「輕易彈跳」的質感。\n" +
             "0 = 關閉（純物理）；0.6 ≒ 皮球；0.85 以上幾乎不衰減，會彈很久。\n" +
             "註：只作用在撞上靜態地形時；球對球維持純物理，避免能量無中生有。")]
    [Range(0f, 0.95f)] public float minBounceRatio = 0.6f;

    [Tooltip("低於這個撞擊速度就不補償（避免球停在地上時一直微微抖動）。")]
    [Min(0f)] public float minBounceSpeed = 0.7f;

    [Header("可踩踏（踩得到、踩得住一瞬間、跳得起來）")]
    [Tooltip("啟用踩踏支援：角色踩到球的上半部時，夾住他的回彈速度，讓「踩」是踩而不是被彈飛。\n" +
             "球本身仍然是自由的動態剛體 —— 被踩就會被擠開、滾走，站不站得穩看玩家自己。\n" +
             "關掉 = 完全純物理（很彈的球會直接把人彈上天）。")]
    public bool standable = true;

    [Tooltip("哪些 Layer 的物件算「踩在球上的人」。預設 Everything（Editor 工具會自動排除球自己的 Layer，" +
             "球疊球才不會互相判定）；只想讓玩家能踩就改成玩家的 Layer。")]
    public LayerMask riderMask = ~0;

    [Tooltip("接觸點要高於球心多少（球半徑的比例）才算「踩在上面」。\n" +
             "調高 = 只有踩在正上方才算，調低 = 側面擦到也算（容易誤判）。")]
    [Range(0.05f, 0.95f)] public float riderTopRatio = 0.35f;

    [Tooltip("踩上來的角色最多被彈起多快（單位 / 秒）。這是踩踏手感的主要旋鈕。\n" +
             "球很彈，直接落上來會被彈飛 —— 這裡把角色的回彈速度夾住，動能改為傳給球（球被踩開）。\n" +
             "0 = 踩上去完全不彈；2 ≒ 踩一下小顛一下，接得上跳躍；5 以上 = 彈簧床跳台。")]
    [Min(0f)] public float riderBounceSpeed = 2f;

    [Header("站穩輔助（預設全關 = 球會被踩開，站不站得穩看玩家）")]
    [Tooltip("被踩住時的穩定強度（每個物理步收斂的比例，0~1）：讓球停止自轉與滑動，變成穩固的平台。\n" +
             "0 = 關閉，球被踩就滾走（預設，球該有的手感）；0.25 以上 = 幾乎變成一塊會浮動的踏板。")]
    [Range(0f, 1f)] public float rideStabilize = 0f;

    [Tooltip("被踩住時暫時變重的倍率：越重越不會被一腳踢飛。\n" +
             "1 = 不變重（預設，踩上去的動力可以輕易擠開球）。")]
    [Range(1f, 10f)] public float rideMassBoost = 1f;

    [Tooltip("站立吸附：把踩在球上的角色拉回球頂的加速度（單位 / 秒²），抵銷從圓弧滑落的重力分量。\n" +
             "0 = 關閉（預設，站球頂會自然滑掉）；本專案重力約 24，設得比它大玩家會被黏在球頂上不好走。")]
    [Min(0f)] public float riderStickAccel = 0f;

    [Header("運動")]
    [Tooltip("重力倍率。專案內玩家與投擲物用 2.5（偏快的動作遊戲手感）；調 0 = 無重力漂浮球。")]
    public float gravityScale = 2.5f;

    [Tooltip("線性阻力（空氣阻力）。越大球滾得越快停下來。0 = 永遠滾不停。")]
    [Min(0f)] public float linearDrag = 0.02f;

    [Tooltip("角阻力（旋轉的阻力）。越大自轉越快停下來。")]
    [Min(0f)] public float angularDrag = 0.06f;

    [Tooltip("速度上限（單位 / 秒）。避免被連續撞擊加速到穿透地形。0 = 不限制。")]
    [Min(0f)] public float maxSpeed = 28f;

    [Tooltip("自轉角速度上限（度 / 秒）。0 = 不限制。")]
    [Min(0f)] public float maxAngularSpeed = 1440f;

    [Tooltip("連續碰撞偵測：小球或高速球必勾，否則會穿過地板飛出場外。")]
    public bool continuousCollision = true;

    [Tooltip("內插：畫面更新率與物理更新率不同步時讓移動變平滑（建議開啟）。")]
    public bool interpolate = true;

    [Header("外觀")]
    [Tooltip("球的圖片（留空時沿用 Prefab 上原本的圖）。Editor 工具產生 Prefab 時會塞入 Unity 內建的圓形佔位圖。\n" +
             "換成自己的美術圖時，圖必須是「正方形、圓形填滿整張圖」才會對齊碰撞範圍。")]
    public Sprite sprite;

    [Tooltip("配色方式。球池裡建議用隨機色，才看得出每顆球各自的滾動與碰撞。")]
    public BallColorMode colorMode = BallColorMode.RandomFromPalette;

    [Tooltip("基本顏色（colorMode = Fixed 時的顏色；RandomHue 時沿用它的飽和度與亮度）。")]
    public Color baseColor = new Color(1.00f, 0.60f, 0.20f);

    [Tooltip("隨機配色用的調色盤（colorMode = RandomFromPalette 時生效）。")]
    public Color[] palette = new[]
    {
        new Color(0.95f, 0.35f, 0.35f), // 紅
        new Color(0.98f, 0.68f, 0.25f), // 橘
        new Color(0.96f, 0.88f, 0.35f), // 黃
        new Color(0.45f, 0.82f, 0.45f), // 綠
        new Color(0.35f, 0.70f, 0.95f), // 藍
        new Color(0.72f, 0.52f, 0.92f), // 紫
        new Color(0.95f, 0.95f, 0.97f), // 白
    };

    [Tooltip("繪製排序：數字越大畫在越前面。玩家的揮砍框是 12，球設 10 會被壓在後面。")]
    public int sortingOrder = 10;

    [Header("撞擊事件")]
    [Tooltip("觸發 BouncyBall2D 的 onImpact 事件所需的最小相對撞擊速度（單位 / 秒）。\n" +
             "太小會連輕輕滾過都一直觸發；音效 / 特效接在這個事件上。")]
    [Min(0f)] public float minImpactSpeed = 3f;

    /// <summary>依目前的重量模式換算指定半徑的球該有多重（防禦性：半徑異常時退回固定質量）。</summary>
    public float ResolveMass(float ballRadius)
    {
        if (massMode == BallMassMode.FixedMass || ballRadius <= 0f)
            return Mathf.Max(0.001f, mass);

        return Mathf.Max(0.001f, density * Mathf.PI * ballRadius * ballRadius);
    }

    /// <summary>依目前的配色方式取一個顏色（Fixed 以外會帶隨機性）。</summary>
    public Color PickColor()
    {
        switch (colorMode)
        {
            case BallColorMode.RandomFromPalette:
                if (palette == null || palette.Length == 0) return baseColor; // 調色盤沒填 → 退回基本色
                return palette[Random.Range(0, palette.Length)];

            case BallColorMode.RandomHue:
                Color.RGBToHSV(baseColor, out _, out float s, out float v);
                return Color.HSVToRGB(Random.value, s, v);

            default:
                return baseColor;
        }
    }
}
