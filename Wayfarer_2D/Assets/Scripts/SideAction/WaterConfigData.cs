using UnityEngine;

/// <summary>
/// 水域參數設定表（ScriptableObject）：集中管理浮力、水阻、水流與外觀，
/// 讓「調水感」不需要改程式碼，也能一份設定表套用到多個水域。
/// 由 Assets 右鍵 → Create → SideAction → 水域參數設定表 建立，
/// 或執行 Tools → SideAction → 水域 (Water Volume Setup) 自動產生。
///
/// 設計取向（本階段刻意做最精簡、對現有系統零副作用）：
///   - 水域是一個「觸發區（isTrigger）」，泡在裡面的**任何** Rigidbody2D（玩家 / 彈力球 /
///     布娃娃敵人 / 丟進去的物件）都會自動吃到浮力與水阻 —— 不需要逐一掛組件。
///   - 效果**全部靠每個物理步施力（AddForce）**達成，**不去改任何剛體的 gravityScale / drag /
///     velocity**，所以不會和 PlayerController2D、BouncyBall2D 的既有手感打架。
///   - 「不同的重力感」是靠浮力抵銷一部分重力做出來的：浮力 > 重力 → 浮起、浮力 < 重力 → 緩沉，
///     浮力剛好 ≒ 重力 → 懸浮。不需要真的去改重力數值。
///
/// 物理常識小抄（方便調參）：
///   - 本專案的等效重力約 24（Physics2D 重力 9.81 × 玩家 / 球的 gravityScale 2.5）。
///     所以浮力（下方 buoyancy，單位 = 加速度）要 > 24 東西才會往上浮；設 24 附近 = 幾乎懸浮。
///   - 浮力是「加速度」，已依質量換算，所以輕的球和重的鐵球都會浮到相近的吃水深度（符合直覺）。
/// </summary>
[CreateAssetMenu(fileName = "WaterConfig", menuName = "SideAction/水域參數設定表 (WaterConfigData)")]
public class WaterConfigData : ScriptableObject
{
    [Header("浮力")]
    [Tooltip("浮力強度（單位 = 加速度，公尺 / 秒²），已自動依物件質量換算。\n" +
             "本專案等效重力約 24：設 > 24 → 東西會往上浮到水面；= 24 → 懸浮不沉不浮；< 24 → 緩緩下沉。\n" +
             "32 ≒ 明顯浮起並在水面上下晃動（像木頭 / 人泡在水裡）。")]
    [Min(0f)] public float buoyancy = 32f;

    [Tooltip("完全沒入深度（世界單位）：物件中心沉到水面下這麼深時，浮力達到 100%。\n" +
             "在這個深度內浮力會隨吃水深度線性增加，讓物件在水面自然上下浮沉、停在平衡點，而不是硬邦邦頂在水面。\n" +
             "調小 = 浮力反應更硬（更快頂回水面）；調大 = 更綿軟、下潛得比較深才推得回來。")]
    [Min(0.05f)] public float fullSubmergeDepth = 0.6f;

    [Header("水阻（水裡動作變黏）")]
    [Tooltip("線性水阻（每秒收斂比例的強度）：把物件的速度拉向下方「水流速度」。\n" +
             "水流速度為 0 時 = 一般水的阻力（讓動作變黏、慢慢停下）。越大越黏、越快停。\n" +
             "0 = 沒有水阻（在水裡跟在空氣中一樣滑）。")]
    [Min(0f)] public float linearDrag = 3f;

    [Tooltip("旋轉水阻：讓在水裡自轉的物件（球 / 布娃娃）慢下來。0 = 不影響旋轉。")]
    [Min(0f)] public float angularDrag = 2f;

    [Tooltip("水中速度上限（世界單位 / 秒）：避免高速物件一頭栽進水裡直接穿透池底。\n" +
             "只在超過時才夾住，平時不干涉。0 = 不限制。")]
    [Min(0f)] public float maxSpeed = 12f;

    [Header("水流（流動的水；設 0 = 靜止的湖）")]
    [Tooltip("水流速度（世界座標，單位 / 秒）：水阻會把泡在裡面的物件速度拉向這個值。\n" +
             "(0, 0) = 靜止的湖（水阻只是把東西拉停）。\n" +
             "設一個水平值（例如 (2, 0)）= 會把東西往右沖的河 / 洋流；也可帶點向上做出上湧的泉水。")]
    public Vector2 current = Vector2.zero;

    [Header("入水（濺水的收尾）")]
    [Tooltip("入水判定速度（單位 / 秒）：物件以超過這個速度撞進水面時，視為一次「濺水」，觸發 onSplash 事件。\n" +
             "太小會連輕輕滑入都一直觸發；音效 / 濺水特效接在 WaterVolume2D 的 onSplash 事件上。")]
    [Min(0f)] public float splashMinSpeed = 3f;

    [Tooltip("入水減速（0~1）：物件剛進水的瞬間把速度乘以 (1 - 此值)，模擬水的緩衝，避免一頭栽到底。\n" +
             "0 = 不減速（直接靠水阻慢慢停）；0.2 ≒ 入水明顯頓一下。這是唯一一次性動到速度的地方（只在入水那一幀）。")]
    [Range(0f, 1f)] public float entryDamping = 0.2f;

    [Header("外觀")]
    [Tooltip("水的顏色（含透明度）。半透明的藍才看得到泡在水裡的東西。")]
    public Color waterColor = new Color(0.25f, 0.55f, 0.85f, 0.45f);

    [Tooltip("繪製排序：數字越大畫在越前面。設得比玩家 / 球（10）大一點，水才會蓋在它們前面呈現半透明的「泡在水裡」感。")]
    public int sortingOrder = 11;

    /// <summary>
    /// 依物件中心沒入水面下的深度，換算浮力比例（0 ~ 1）。
    /// 中心在水面以上（depth ≤ 0）= 0；沉到 fullSubmergeDepth 以下 = 1；中間線性內插。
    /// </summary>
    /// <param name="depthBelowSurface">物件中心在水面下的深度（世界單位，負值 = 在水面上）。</param>
    public float ResolveBuoyancyFraction(float depthBelowSurface)
    {
        float d = Mathf.Max(0.05f, fullSubmergeDepth);
        return Mathf.Clamp01(depthBelowSurface / d);
    }
}
