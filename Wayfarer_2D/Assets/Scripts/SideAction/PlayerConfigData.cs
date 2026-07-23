using UnityEngine;

/// <summary>
/// 玩家參數設定表（ScriptableObject）：集中管理橫向動作系統的移動、跳躍、姿勢、
/// 牆壁互動、攻擊、投擲與按鍵設定，讓企劃 / 調參不需要改程式碼。
/// 由 Assets 右鍵 → Create → SideAction → 玩家參數設定表 建立，
/// 或執行 Tools → SideAction → Generate Side Action Sample 自動產生。
///
/// 手感參考知名 2D 橫向遊戲（Hollow Knight / Ori / Cave Story）：
///   加速度式移動（急轉身有滑步動量）、土狼時間（Coyote Time）、跳躍預存（Jump Buffer）、
///   可變跳躍高度、撞天花板截斷上升、趴牆滑落與蹬牆跳、冰面滑行。
/// </summary>
[CreateAssetMenu(fileName = "PlayerConfig", menuName = "SideAction/玩家參數設定表 (PlayerConfigData)")]
public class PlayerConfigData : ScriptableObject
{
    [Header("移動（加速度式：起步 / 停止 / 轉身都有動量感）")]
    [Tooltip("站立時的最高水平移動速度（單位 / 秒）。")]
    [Min(0f)] public float moveSpeed = 5f;

    [Tooltip("趴下時的移動速度倍率（乘上 moveSpeed）。")]
    [Range(0f, 1f)] public float crouchSpeedMultiplier = 0.35f;

    [Tooltip("地面起步加速度（單位 / 秒²，越大起步越快）。")]
    [Min(1f)] public float groundAcceleration = 70f;

    [Tooltip("地面停止減速度（放開方向鍵後煞停的快慢）。")]
    [Min(1f)] public float groundDeceleration = 80f;

    [Tooltip("急轉身減速度：輸入方向與當前速度相反時使用，會先滑步再回頭（轉身的動量感）。")]
    [Min(1f)] public float turnDeceleration = 110f;

    [Tooltip("空中的加速度（通常比地面小，空中操控較飄）。")]
    [Min(1f)] public float airAcceleration = 45f;

    [Tooltip("空中放開方向鍵的減速度。")]
    [Min(1f)] public float airDeceleration = 30f;

    [Tooltip("最大下落速度（限制自由落體的終端速度，避免高處落下穿透地形）。")]
    [Min(1f)] public float maxFallSpeed = 20f;

    [Header("跳躍")]
    [Tooltip("起跳的初速度（越大跳越高）。")]
    [Min(0f)] public float jumpSpeed = 14f;

    [Tooltip("下落時的額外重力倍率（>1 = 下落比上升快，手感較俐落）。")]
    [Min(1f)] public float fallGravityMultiplier = 1.6f;

    [Tooltip("跳躍截斷倍率：上升中放開跳躍鍵的瞬間，把向上速度乘以此值（越小截得越多，短按跳越低）。1 = 不截斷、完全放開仍跳滿。一般跳與蹬牆跳共用。")]
    [Range(0f, 1f)] public float jumpCutMultiplier = 0.05f;

    [Tooltip("趴下跳躍的高度倍率（乘上 jumpSpeed）。趴下仍可跳但動能稍少，跳不到站立那麼高。按跳躍不會站起來，維持趴下起跳。")]
    [Range(0f, 1f)] public float crouchJumpMultiplier = 0.8f;

    [Tooltip("土狼時間：離開平台邊緣後仍可起跳的寬限秒數。")]
    [Min(0f)] public float coyoteTime = 0.1f;

    [Tooltip("跳躍預存：落地前提早按跳躍仍會在落地瞬間起跳的寬限秒數。")]
    [Min(0f)] public float jumpBufferTime = 0.12f;

    [Tooltip("向下穿過單向平台時，暫時忽略平台碰撞的秒數。")]
    [Min(0.05f)] public float dropThroughDuration = 0.3f;

    [Header("牆壁互動（趴牆 / 蹬牆跳）")]
    [Tooltip("趴牆可完全停住的秒數，超過後開始向下滑落。")]
    [Min(0f)] public float wallClingDuration = 0.1f;

    [Tooltip("趴牆超時後的下滑速度（單位 / 秒）。")]
    [Min(0f)] public float wallSlideSpeed = 2.5f;

    [Tooltip("蹬牆跳的水平初速度（離開牆面方向）。")]
    [Min(0f)] public float wallJumpHorizontalSpeed = 10f;

    [Tooltip("蹬牆跳的垂直初速度。")]
    [Min(0f)] public float wallJumpVerticalSpeed = 10f;

    [Tooltip("蹬牆跳後暫時鎖定方向輸入的秒數（保留離牆動量，避免立刻黏回牆上）。")]
    [Min(0f)] public float wallJumpInputLockTime = 0.05f;

    [Tooltip("蹬牆跳的水平截斷倍率：蹬牆躍出後放開跳躍鍵的瞬間，水平速度乘以此值（越小截得越多，短按跳越近）。1 = 不截斷、短按仍跳滿距離。")]
    [Range(0f, 1f)] public float wallJumpHorizontalCutMultiplier = 0.05f;

    [Tooltip("碰牆偵測框探出碰撞箱側面的距離（越大越容易在稍遠處就判定貼牆）。")]
    [Min(0f)] public float wallCheckSkin = 0.06f;

    [Tooltip("碰牆偵測框的寬度（薄片，通常很小）。")]
    [Min(0.01f)] public float wallCheckThickness = 0.2f;

    [Tooltip("碰牆偵測框的高度占碰撞箱高度的比例（1 = 等高；避免貼到頂 / 底誤判可調小）。")]
    [Range(0.1f, 1f)] public float wallCheckHeightRatio = 0.7f;

    [Header("姿勢（站立 / 趴下的碰撞箱與外觀）")]
    [Tooltip("站立時的膠囊碰撞箱尺寸。")]
    public Vector2 standColliderSize = new Vector2(0.7f, 1.6f);

    [Tooltip("站立時的膠囊碰撞箱中心偏移。")]
    public Vector2 standColliderOffset = Vector2.zero;

    [Tooltip("趴下時的膠囊碰撞箱尺寸（高度變低）。")]
    public Vector2 crouchColliderSize = new Vector2(0.7f, 0.9f);

    [Tooltip("趴下時的膠囊碰撞箱中心偏移（往下移，讓腳底位置不變）。")]
    public Vector2 crouchColliderOffset = new Vector2(0f, -0.35f);

    [Tooltip("站立時身體外觀（SpriteRenderer）的尺寸。")]
    public Vector2 standBodySize = new Vector2(0.7f, 1.6f);

    [Tooltip("趴下時身體外觀（SpriteRenderer）的尺寸（壓扁效果）。")]
    public Vector2 crouchBodySize = new Vector2(0.85f, 0.9f);

    [Header("近身揮砍")]
    [Tooltip("揮砍造成的傷害值。")]
    [Min(0)] public int attackDamage = 1;

    [Tooltip("揮砍判定持續的秒數（判定框啟用的時間窗）。")]
    [Min(0.02f)] public float attackDuration = 0.18f;

    [Tooltip("兩次揮砍之間的冷卻秒數。")]
    [Min(0f)] public float attackCooldown = 0.35f;

    [Tooltip("揮砍判定框的尺寸（以 SlashHitbox 位置為中心）。")]
    public Vector2 attackBoxSize = new Vector2(1.3f, 1.0f);

    [Tooltip("趴下揮砍時，判定框在 Y 軸的額外偏移（負值 = 往下）。")]
    public float attackCrouchYOffset = -0.5f;

    [Header("投擲")]
    [Tooltip("兩次投擲之間的冷卻秒數。")]
    [Min(0f)] public float throwCooldown = 0.5f;

    [Tooltip("投擲物的水平初速度（沿面向方向）。")]
    [Min(0f)] public float throwSpeed = 13f;

    [Tooltip("投擲物的向上初速度（形成拋物線弧度）。")]
    public float throwUpwardSpeed = 4f;

    [Tooltip("趴下投擲時，出手點在 Y 軸的額外偏移（負值 = 往下）。")]
    public float throwCrouchYOffset = -0.6f;

    [Tooltip("投擲物的旋轉角速度（度 / 秒，視覺效果）。")]
    public float projectileSpin = 540f;

    [Header("按鍵設定（舊版 Input Manager）")]
    [Tooltip("跳躍鍵。左右移動固定讀取 Horizontal 軸（A / D 或 ← / →）。")]
    public KeyCode jumpKey = KeyCode.Space;

    [Tooltip("跳躍鍵（替代鍵，None = 不使用）。")]
    public KeyCode jumpKeyAlt = KeyCode.None;

    [Tooltip("站立（由趴下起身）。")]
    public KeyCode standKey = KeyCode.W;

    [Tooltip("站立（替代鍵）。")]
    public KeyCode standKeyAlt = KeyCode.UpArrow;

    [Tooltip("趴下。")]
    public KeyCode crouchKey = KeyCode.S;

    [Tooltip("趴下（替代鍵）。")]
    public KeyCode crouchKeyAlt = KeyCode.DownArrow;

    [Tooltip("近身揮砍。")]
    public KeyCode attackKey = KeyCode.J;

    [Tooltip("近身揮砍（替代鍵）。")]
    public KeyCode attackKeyAlt = KeyCode.X;

    [Tooltip("投擲。")]
    public KeyCode throwKey = KeyCode.K;

    [Tooltip("投擲（替代鍵）。")]
    public KeyCode throwKeyAlt = KeyCode.C;
}
