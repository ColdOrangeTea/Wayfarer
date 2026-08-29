using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 布娃娃敵人參數設定表（ScriptableObject）：集中管理移動、站立支撐、平衡、跳躍、
/// 偵測 AI、踢擊、動作姿勢與死亡癱軟的所有調參，讓企劃不需要改程式碼。
/// 由 Assets 右鍵 → Create → SideAction → 布娃娃敵人參數設定表 建立，
/// 或執行 Tools → SideAction → 生成 Ragdoll 敵人 自動產生。
///
/// 設計概念（主動式布娃娃 Active Ragdoll）：
///   - 全身是一堆用 HingeJoint2D 串起來的剛體，活著時靠「關節扭力」把姿勢拉向目標角度，
///     所以走路 / 跳躍 / 踢擊看起來鬆散自由、會晃會甩（不是播放動畫）。
///   - 站立靠骨盆的「浮空彈簧」（向下射線量測離地高度後施加支撐力），
///     腿只負責演出，不必真的撐住體重 → 不會一走動就跌倒。
///   - 死亡時關掉所有驅動力與支撐彈簧 → 全身自然癱軟落地。
///
/// 一具骨架兩種走法（gaitMode）：
///   - Zombie：腿只做正弦擺動、膝蓋永遠半彎，腳會滑步 → 拖行殭屍（初版手感，已封存成程式碼預設值）。
///   - Walk  ：相位由實際位移推進、落腳點用二連桿 IK 反解 → 支撐腳踩住地面不打滑的正常行走。
/// </summary>
[CreateAssetMenu(fileName = "RagdollEnemyConfig", menuName = "SideAction/布娃娃敵人參數設定表 (RagdollEnemyConfigData)")]
public class RagdollEnemyConfigData : ScriptableObject
{
    [Header("移動")]
    [Tooltip("水平移動的目標速度（單位 / 秒）。")]
    [Min(0f)] public float moveSpeed = 3.2f;

    [Tooltip("地面上追速的加速增益（越大越快達到目標速度，手感越硬；越小越像拖著身體走）。")]
    [Min(0f)] public float groundAccelGain = 22f;

    [Tooltip("空中追速的加速增益（通常遠小於地面，空中幾乎只能靠慣性）。")]
    [Min(0f)] public float airAccelGain = 5f;

    [Tooltip("移動施力的上限（牛頓）。避免撞牆時把身體硬推進地形。")]
    [Min(1f)] public float maxMoveForce = 260f;

    [Tooltip("最大下落速度（避免高處落下穿透地形）。")]
    [Min(1f)] public float maxFallSpeed = 18f;

    [Header("站立支撐（浮空彈簧：骨盆向下射線撐住身體）")]
    [Tooltip("骨盆離地面的目標高度。等於角色站直時骨盆的高度，調高 = 站得挺、調低 = 屈膝。")]
    [Min(0.1f)] public float rideHeight = 0.80f;

    [Tooltip("支撐彈簧的勁度（牛頓 / 單位）。太小會一直下沉屈膝，太大會彈跳。約需 = 全身重量 × 重力加速度 ÷ 可接受下沉量。")]
    [Min(0f)] public float rideSpringStrength = 1500f;

    [Tooltip("支撐彈簧的阻尼（越大越不彈跳，太大會顯得僵硬）。")]
    [Min(0f)] public float rideSpringDamper = 100f;

    [Tooltip("射線在目標高度之外額外延伸的距離（用來判定「快要落地」並提前收力，越大越早開始支撐）。")]
    [Min(0f)] public float rideProbeExtra = 0.35f;

    [Tooltip("判定為站在地面上的容許誤差（骨盆離地距離 ≤ rideHeight + 此值 = 著地）。")]
    [Min(0.01f)] public float groundedTolerance = 0.18f;

    [Header("平衡（骨盆 / 軀幹的直立扭力）")]
    [Tooltip("骨盆維持直立的扭力勁度（越大站得越穩越硬，越小越搖晃）。")]
    [Min(0f)] public float uprightStiffness = 1400f;

    [Tooltip("骨盆直立扭力的阻尼。")]
    [Min(0f)] public float uprightDamping = 60f;

    [Tooltip("移動時身體往前傾的角度（度）。純視覺表現，越大衝刺感越強。")]
    [Range(0f, 45f)] public float leanAngle = 13f;

    [Tooltip("活著時允許的最大傾斜角（度）。超過會被強制拉回，避免主動式布娃娃翻倒後爬不起來的窘境。設 180 = 不限制（更自由但可能跌倒不起）。")]
    [Range(5f, 180f)] public float maxTiltAngle = 42f;

    [Header("跳躍")]
    [Tooltip("起跳的瞬間速度（會平均加到全身每個部位上，跳起來才不會被自己扯散）。")]
    [Min(0f)] public float jumpSpeed = 9f;

    [Tooltip("起跳後暫停支撐彈簧的秒數（否則彈簧會把角色壓回地面）。")]
    [Min(0.02f)] public float jumpSpringDisableTime = 0.25f;

    [Tooltip("兩次跳躍之間的冷卻秒數。")]
    [Min(0f)] public float jumpCooldown = 0.9f;

    [Tooltip("前方障礙偵測距離：追擊時前方這個距離內有地形就跳過去。")]
    [Min(0f)] public float obstacleProbeDistance = 0.6f;

    [Tooltip("目標高於自己這個高度時會嘗試跳躍追擊。")]
    [Min(0.1f)] public float jumpChaseHeight = 1.3f;

    [Header("偵測 / AI")]
    [Tooltip("水平偵測距離：目標進入此範圍就開始追擊。")]
    [Min(0f)] public float detectRange = 9f;

    [Tooltip("水平脫離距離：目標超出此範圍就放棄追擊，回去巡邏（比偵測距離大 = 遲滯，避免邊界抖動）。")]
    [Min(0f)] public float loseRange = 13f;

    [Tooltip("垂直偵測距離：高低差超過此值就看不到目標。")]
    [Min(0f)] public float verticalDetectRange = 4.5f;

    [Tooltip("巡邏範圍：以出生點為中心來回走動的半徑。設 0 = 站在原地不巡邏。")]
    [Min(0f)] public float patrolRange = 4f;

    [Tooltip("巡邏走到底後停下來的秒數。")]
    [Min(0f)] public float patrolPauseTime = 1.2f;

    [Header("踢擊")]
    [Tooltip("進入踢擊的水平距離。")]
    [Min(0.1f)] public float kickRange = 1.25f;

    [Tooltip("進入踢擊的垂直高低差上限。")]
    [Min(0.1f)] public float kickVerticalRange = 1.2f;

    [Tooltip("收腿（預備動作）的秒數。")]
    [Min(0.02f)] public float kickWindupTime = 0.18f;

    [Tooltip("踢出（判定生效）的秒數。")]
    [Min(0.02f)] public float kickStrikeTime = 0.14f;

    [Tooltip("收回（後搖）的秒數。")]
    [Min(0.02f)] public float kickRecoverTime = 0.26f;

    [Tooltip("兩次踢擊之間的冷卻秒數。")]
    [Min(0f)] public float kickCooldown = 0.9f;

    [Tooltip("踢出瞬間身體向前撲的水平速度（0 = 原地踢）。")]
    [Min(0f)] public float kickLungeSpeed = 2.2f;

    [Tooltip("踢擊腿在踢出期間的扭力倍率（越大踢得越剛猛俐落）。")]
    [Min(0.1f)] public float kickStiffnessScale = 3f;

    [Tooltip("收腿時大腿往後抬的角度（度，負值 = 往後）。")]
    public float kickWindupThighAngle = -32f;

    [Tooltip("收腿時膝蓋彎曲的角度（度，負值 = 小腿往後折）。")]
    public float kickWindupKneeAngle = -78f;

    [Tooltip("踢出時大腿抬起的角度（度，正值 = 往前上方）。")]
    public float kickThighAngle = 82f;

    [Tooltip("踢出時膝蓋伸直的角度（度，接近 0 = 完全打直）。")]
    public float kickKneeAngle = -6f;

    [Header("步態（走路方式的總開關）")]
    [Tooltip("步態模式。Zombie = 拖行殭屍（腿只做正弦擺動、會滑步）；Walk = 正常行走（落腳點用 IK 反解，支撐腳踩住地面不打滑）。")]
    public RagdollGaitMode gaitMode = RagdollGaitMode.Zombie;

    [Header("正常行走參數（gaitMode = Walk 時才生效）")]
    [Tooltip("一個完整步態週期（左右各踏一步）前進的距離。越大步伐越大、踏步頻率越低。")]
    [Min(0.1f)] public float strideLength = 0.95f;

    [Tooltip("支撐相佔整個週期的比例（0.5 = 沒有雙腳同時著地的瞬間；0.6~0.65 = 一般走路）。")]
    [Range(0.5f, 0.9f)] public float stanceRatio = 0.62f;

    [Tooltip("擺盪腳跨步時抬離地面的高度。太小會拖地，太大像踢正步。")]
    [Min(0f)] public float stepHeight = 0.14f;

    [Tooltip("落腳點整體往前偏移的距離（身體前傾時腳要踩得比骨盆前面一點才不會後仰）。")]
    public float footForwardBias = 0.04f;

    [Tooltip("腿的最大伸展比例（1 = 完全打直會鎖死關節，建議 0.95~0.98）。")]
    [Range(0.7f, 1f)] public float legExtendRatio = 0.97f;

    [Tooltip("跨步到最前 / 最後時骨盆下沉的距離（模擬走路時重心的上下起伏，也讓腿構得到落腳點）。")]
    [Min(0f)] public float bodyBobAmount = 0.06f;

    [Tooltip("待機站立時雙腳的前後站距。")]
    [Min(0f)] public float idleFootSpacing = 0.14f;

    [Tooltip("支撐腿的額外扭力倍率（大於 1 = 支撐腿更硬挺，看起來真的在撐住體重）。")]
    [Range(0.5f, 4f)] public float stanceLegStiffnessScale = 1.5f;

    [Tooltip("走路時軀幹前傾的角度（度）。")]
    [Range(-20f, 30f)] public float walkTorsoAngle = 5f;

    [Header("動作姿勢（角度單位皆為度；以面向右為基準，面向左會自動鏡射）")]
    [Tooltip("走路循環的速度（弧度 / 秒，越大踏步越快）。僅 Zombie 步態使用。")]
    [Min(0.1f)] public float walkCycleSpeed = 7.5f;

    [Tooltip("走路時大腿前後擺盪的幅度。僅 Zombie 步態使用（Walk 步態的大腿角度由 IK 反解）。")]
    [Range(0f, 90f)] public float walkThighSwing = 34f;

    [Tooltip("走路時膝蓋彎曲的最大幅度。僅 Zombie 步態使用（Walk 步態的膝蓋角度由 IK 反解）。")]
    [Range(0f, 120f)] public float walkKneeBend = 46f;

    [Tooltip("走路時手臂擺盪的幅度（與腿反向擺動）。兩種步態共用。")]
    [Range(0f, 90f)] public float walkArmSwing = 28f;

    [Tooltip("走路時手肘彎曲的幅度。")]
    [Range(0f, 120f)] public float walkElbowBend = 24f;

    [Tooltip("待機時全身微幅晃動的角度。")]
    [Range(0f, 30f)] public float idleSwayAngle = 6f;

    [Tooltip("待機晃動的速度。")]
    [Min(0.1f)] public float idleSwaySpeed = 1.6f;

    [Tooltip("空中時大腿收起的角度。")]
    public float airThighAngle = 28f;

    [Tooltip("空中時膝蓋彎曲的角度（負值）。")]
    public float airKneeBend = -58f;

    [Tooltip("空中時手臂往後甩的角度（負值 = 往後）。")]
    public float airArmAngle = -42f;

    [Header("鬆散度（布娃娃感的總開關）")]
    [Tooltip("全身關節扭力的總倍率。調低 = 更軟、更晃、更像布娃娃；調高 = 動作更精準俐落。")]
    [Range(0.05f, 3f)] public float limbStiffnessScale = 1f;

    [Header("受擊 / 死亡")]
    [Tooltip("受擊硬直的秒數（這段時間不移動、全身軟掉被打得東倒西歪）。")]
    [Min(0f)] public float staggerTime = 0.35f;

    [Tooltip("受擊硬直期間的扭力倍率（越小被打得越誇張）。")]
    [Range(0f, 1f)] public float staggerStiffnessScale = 0.22f;

    [Tooltip("死亡瞬間沿受擊方向噴飛的速度（0 = 原地癱下）。")]
    [Min(0f)] public float deathImpulseSpeed = 3.5f;

    [Tooltip("死亡瞬間全身的隨機翻滾角速度上限（度 / 秒），讓癱倒姿勢每次都不一樣。")]
    [Min(0f)] public float deathSpinSpeed = 220f;

    [Tooltip("屍體的線性阻力（越大越快停下來、不會一直滑）。")]
    [Min(0f)] public float corpseLinearDrag = 0.6f;

    [Tooltip("屍體的角阻力（越大越快停止翻滾）。")]
    [Min(0f)] public float corpseAngularDrag = 1.5f;

    [Tooltip("死亡後多久銷毀屍體（秒）。負值 = 永遠留在場上。")]
    public float corpseDestroyDelay = -1f;
}
