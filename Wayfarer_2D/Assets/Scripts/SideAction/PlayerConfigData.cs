using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 玩家參數設定表（ScriptableObject）：集中管理橫向動作系統的移動、跳躍、姿勢、
/// 牆壁互動、攻擊、投擲、格檔與按鍵設定，讓企劃 / 調參不需要改程式碼。
///
/// 能力開關（功能開關）：最上方的「能力開關」區塊決定這個角色擁有哪些能力
/// （啟用 / 停用 / 條件解鎖）。不同角色可各自建立一份設定表，擁有獨一無二的能力組合；
/// runtime 由 PlayerAbilities 讀取這裡的開關，各能力腳本動作前都會先詢問是否可用。
/// 由 Assets 右鍵 → Create → SideAction → 玩家參數設定表 建立，
/// 或執行 Tools → SideAction → Generate Side Action Sample 自動產生。
///
/// 手感參考知名 2D 橫向遊戲（Hollow Knight / Ori / Cave Story）：
///   加速度式移動（急轉身有滑步動量）、土狼時間（Coyote Time）、跳躍預存（Jump Buffer）、
///   可變跳躍高度、撞天花板截斷上升、趴牆滑落與蹬牆跳、冰面滑行、衝刺（含空中衝刺）。
/// </summary>
[CreateAssetMenu(fileName = "PlayerConfig", menuName = "SideAction/玩家參數設定表 (PlayerConfigData)")]
public class PlayerConfigData : ScriptableObject
{
    [Header("能力開關（功能開關：決定本角色擁有哪些能力，可各自啟用 / 停用 / 條件解鎖）")]
    [Tooltip("基本水平移動（走 / 跑）。停用 = 角色無法自行左右移動。")]
    public PlayerAbilityGate moveAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("跳躍（含可變跳躍高度、土狼時間）。")]
    public PlayerAbilityGate jumpAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("趴下（低姿勢、鑽矮通道）。停用 = 按趴下鍵不會趴下。")]
    public PlayerAbilityGate crouchAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("衝刺（含空中衝刺）。停用 = 按衝刺鍵沒有反應。")]
    public PlayerAbilityGate dashAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("爬牆：趴牆滑落 + 蹬牆跳。停用 = 貼牆不會停住、無法蹬牆跳。")]
    public PlayerAbilityGate wallInteractAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("近身揮砍。停用 = 按攻擊鍵不會揮砍。")]
    public PlayerAbilityGate meleeAttackAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("投擲投擲物。停用 = 按投擲鍵不會生成投擲物。")]
    public PlayerAbilityGate throwAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("格擋。停用 = 按格擋鍵不會進入防禦姿態。")]
    public PlayerAbilityGate blockAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

    [Tooltip("抓取與丟出場景物件。停用 = 按抓取鍵不會抓起 / 丟出物件。")]
    public PlayerAbilityGate grabAbility = PlayerAbilityGate.Of(AbilityAvailability.Enabled);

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

    [Tooltip("站立移動中跳躍時，沿移動方向額外補的水平速度（單位 / 秒）。讓移動跳躍有前衝感；0 = 不補。需按住方向鍵。空中仍可操控（不鎖輸入）。")]
    [Min(0f)] public float jumpHorizontalBoost = 2f;

    [Tooltip("趴下跳躍的高度倍率（乘上 jumpSpeed）。趴下仍可跳但動能稍少，跳不到站立那麼高。按跳躍不會站起來，維持趴下起跳。")]
    [Range(0f, 1f)] public float crouchJumpMultiplier = 0.8f;

    [Tooltip("矮通道（低到站不起來）中蹲行跳躍時，沿移動方向額外補的水平速度（單位 / 秒）。垂直被天花板浪費時改成前衝，幫助通過通道；0 = 不補。需按住方向鍵。")]
    [Min(0f)] public float crouchJumpHorizontalBoost = 3f;

    [Tooltip("上述蹲移跳前衝保留動量的秒數（這段時間內不被地面摩擦拉回，衝刺較有感）。")]
    [Min(0f)] public float crouchJumpDashTime = 0.12f;

    [Tooltip("土狼時間：離開平台邊緣後仍可起跳的寬限秒數。")]
    [Min(0f)] public float coyoteTime = 0.1f;

    [Tooltip("跳躍預存：落地前提早按跳躍仍會在落地瞬間起跳的寬限秒數。")]
    [Min(0f)] public float jumpBufferTime = 0.12f;

    [Tooltip("向下穿過單向平台時，暫時忽略平台碰撞的秒數。")]
    [Min(0.05f)] public float dropThroughDuration = 0.3f;

    [Header("衝刺（Dash：短距離爆發位移）")]
    [Tooltip("衝刺的水平速度（單位 / 秒，通常明顯高於 moveSpeed 才有爆發感）。")]
    [Min(0f)] public float dashSpeed = 18f;

    [Tooltip("衝刺持續的秒數（速度 × 秒數 = 衝刺距離）。")]
    [Min(0.02f)] public float dashDuration = 0.16f;

    [Tooltip("兩次衝刺之間的冷卻秒數（自衝刺結束起算）。")]
    [Min(0f)] public float dashCooldown = 0.45f;

    [Tooltip("衝刺結束時保留的速度倍率（乘上 dashSpeed）。1 = 全速接續，小值 = 明顯收尾；仍按著方向鍵時會由一般移動接手。")]
    [Range(0f, 1f)] public float dashEndSpeedMultiplier = 0.45f;

    [Tooltip("空中可衝刺的次數（著地或趴牆時補滿）。0 = 只能在地面衝刺。")]
    [Min(0)] public int airDashCount = 1;

    [Tooltip("衝刺期間無視重力並歸零垂直速度（經典的水平衝刺手感）。關閉 = 衝刺期間仍受重力，空中衝刺會呈拋物線。")]
    public bool dashIgnoresGravity = true;

    [Tooltip("衝刺是否可在趴下姿勢使用（滑鏟感，可鑽過矮通道）。關閉 = 趴下時不能衝刺。")]
    public bool allowCrouchDash = true;

    [Tooltip("衝刺預存：冷卻剛好還沒好 / 快落地時提早按衝刺，仍會在可衝刺的瞬間觸發的寬限秒數。")]
    [Min(0f)] public float dashBufferTime = 0.1f;

    [Header("牆壁互動（趴牆 / 蹬牆跳）")]
    [Tooltip("趴牆可完全停住的秒數，超過後開始向下滑落。")]
    [Min(0f)] public float wallClingDuration = 0.1f;

    [Tooltip("趴牆超時後的下滑速度（單位 / 秒）。")]
    [Min(0f)] public float wallSlideSpeed = 2.5f;

    [Tooltip("蹬牆跳的水平初速度（離開牆面方向）。")]
    [Min(0f)] public float wallJumpHorizontalSpeed = 10f;

    [Tooltip("蹬牆跳的垂直初速度。")]
    [Min(0f)] public float wallJumpVerticalSpeed = 14f;

    [Tooltip("蹬牆跳後暫時鎖定方向輸入的秒數（保留離牆動量，避免立刻黏回牆上）。")]
    [Min(0f)] public float wallJumpInputLockTime = 0.05f;

    [Tooltip("蹬牆跳寬限時間：離開趴牆後仍可觸發蹬牆跳的秒數。讓「按住朝牆 → 改按反方向 + 跳」也能穩定觸發，手感更好。")]
    [Min(0f)] public float wallJumpCoyoteTime = 0.1f;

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

    [Header("格檔（Block：面向前方的防禦扇形 + 被彈開）")]
    [Tooltip("格檔判定的扇形角度（度）：以面向為中心往兩側各展開一半。180 = 正前方半圓（預設）；360 = 全方位防禦。背後來的攻擊擋不住。")]
    [Range(30f, 360f)] public float blockArcAngle = 180f;

    [Tooltip("格檔扇形的半徑（單位）。用於 Gizmo 預覽，以及依「來源座標」判定的攻擊（PlayerBlock.TryBlockFrom）。")]
    [Min(0.1f)] public float blockArcRadius = 1.4f;

    [Tooltip("格檔扇形轉向的角速度（度 / 秒）：格檔中按方向鍵可把防禦方向轉到任意角度（可同時按兩個鍵取斜向）。0 = 瞬間對準，不做過渡。")]
    [Min(0f)] public float blockAimTurnSpeed = 720f;

    [Tooltip("格檔成功時仍會吃到的傷害比例（0 = 完全擋下，0.5 = 只吃一半）。")]
    [Range(0f, 1f)] public float blockDamageMultiplier = 0f;

    [Tooltip("格檔中的移動速度倍率（乘上 moveSpeed）。0 = 舉盾站定不動。格檔中無法衝刺。")]
    [Range(0f, 1f)] public float blockMoveSpeedMultiplier = 0.3f;

    [Tooltip("格檔成功被彈開的基礎速度（單位 / 秒）。")]
    [Min(0f)] public float blockBounceSpeed = 7f;

    [Tooltip("每 1 點傷害額外增加的彈飛速度（攻擊越重，彈得越遠）。")]
    [Min(0f)] public float blockBouncePerDamage = 2.5f;

    [Tooltip("依攻擊「實際推力」反彈的倍率：以被打當下的速度為基準放大。1 = 原樣彈回，>1 = 彈得比被推的還遠。與上面兩項取較大者。")]
    [Min(0f)] public float blockBounceReflectMultiplier = 1.15f;

    [Tooltip("彈飛速度的上限（避免被重擊直接彈出場景）。")]
    [Min(1f)] public float blockBounceMaxSpeed = 24f;

    [Tooltip("彈飛方向的向上比例（0 = 純水平彈開，1 = 約 45 度斜上飛，越大彈得越高）。")]
    [Range(0f, 3f)] public float blockBounceUpRatio = 1f;

    [Tooltip("被彈開後「自由飛行」的秒數：這段時間內不覆寫水平速度，角色隨力道自由反彈（也暫時無法再格檔）。")]
    [Min(0f)] public float blockBounceControlLockTime = 0.35f;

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

    [Header("抓取與丟出（把球等物件抓起來再丟出去；物件需掛 Grabbable2D）")]
    [Tooltip("抓取判定的半徑（以手部位置 HoldPoint 為圓心）。越大越好撿，太大則容易抓到不想抓的東西。")]
    [Min(0.1f)] public float grabRadius = 1.1f;

    [Tooltip("抓得動的最大質量（0 = 不限制）。比這重的物件抓不起來，可用來做「這箱子太重了」。")]
    [Min(0f)] public float grabMaxMass = 0f;

    [Tooltip("抓取 / 丟出之間的冷卻秒數（避免按一下就抓了又丟）。")]
    [Min(0f)] public float grabCooldown = 0.2f;

    [Tooltip("丟出手上物件的速度（單位 / 秒）。")]
    [Min(0f)] public float grabThrowSpeed = 15f;

    [Tooltip("站立丟出的仰角（度）：0 = 水平直丟，正值 = 斜上方拋物線。")]
    [Range(-80f, 80f)] public float grabThrowAngle = 25f;

    [Tooltip("趴下丟出的仰角（度）：通常設小一點，貼著地面滾出去。")]
    [Range(-80f, 80f)] public float grabThrowCrouchAngle = 5f;

    [Tooltip("丟出時附加的旋轉角速度（度 / 秒，視覺效果）。")]
    public float grabThrowSpin = 360f;

    [Tooltip("丟出時繼承玩家水平速度的比例（1 = 完全繼承，跑動中丟得更遠）。")]
    [Range(0f, 1f)] public float grabThrowInheritVelocity = 0.5f;

    [Tooltip("丟出後暫時忽略與玩家碰撞的秒數（讓物件先飛離身體，不會出手就打到自己）。")]
    [Min(0f)] public float grabReleaseIgnoreTime = 0.15f;

    [Tooltip("勾選 = 手上有東西時，投擲鍵改成丟出手上的東西（不生成投擲物）。取消 = 投擲鍵維持原本行為。")]
    public bool throwKeyThrowsHeldObject = true;

    [Header("按鍵設定（舊版 Input Manager）")]
    [Tooltip("跳躍鍵。左右移動固定讀取 Horizontal 軸（A / D 或 ← / →）。")]
    public KeyCode jumpKey = KeyCode.Space;

    [Tooltip("跳躍鍵（替代鍵，None = 不使用）。")]
    public KeyCode jumpKeyAlt = KeyCode.None;

    [Tooltip("向上鍵（打斷待機特殊動作等）。趴下已改為「按住趴下鍵」，放開即站起，故不再需要此鍵起身。")]
    public KeyCode standKey = KeyCode.W;

    [Tooltip("向上鍵（替代鍵）。")]
    public KeyCode standKeyAlt = KeyCode.UpArrow;

    [Tooltip("趴下（採按住：按住且在地面才趴下，放開或離地立即站起）。")]
    public KeyCode crouchKey = KeyCode.S;

    [Tooltip("趴下（替代鍵）。")]
    public KeyCode crouchKeyAlt = KeyCode.DownArrow;

    [Tooltip("衝刺。")]
    public KeyCode dashKey = KeyCode.LeftShift;

    [Tooltip("衝刺（替代鍵，None = 不使用）。")]
    public KeyCode dashKeyAlt = KeyCode.L;

    [Tooltip("近身揮砍。")]
    public KeyCode attackKey = KeyCode.J;

    [Tooltip("近身揮砍（替代鍵）。")]
    public KeyCode attackKeyAlt = KeyCode.X;

    [Tooltip("投擲。")]
    public KeyCode throwKey = KeyCode.K;

    [Tooltip("投擲（替代鍵）。")]
    public KeyCode throwKeyAlt = KeyCode.C;

    [Tooltip("格檔（按住生效）。")]
    public KeyCode blockKey = KeyCode.I;

    [Tooltip("格檔（替代鍵，按住生效）。")]
    public KeyCode blockKeyAlt = KeyCode.V;

    [Tooltip("抓取 / 丟出：空手時抓起身邊的物件，手上有東西時丟出去（按住趴下鍵再按 = 輕輕放下）。")]
    public KeyCode grabKey = KeyCode.E;

    [Tooltip("抓取 / 丟出（替代鍵）。")]
    public KeyCode grabKeyAlt = KeyCode.Z;

    /// <summary>
    /// 取得指定能力的功能開關設定。供 PlayerAbilities 判定該能力是否可用。
    /// 未知能力（理論上不會發生）回傳預設值（啟用），採保守的向後相容策略。
    /// </summary>
    public PlayerAbilityGate GetAbilityGate(PlayerAbility ability)
    {
        switch (ability)
        {
            case PlayerAbility.Move: return moveAbility;
            case PlayerAbility.Jump: return jumpAbility;
            case PlayerAbility.Crouch: return crouchAbility;
            case PlayerAbility.Dash: return dashAbility;
            case PlayerAbility.WallInteract: return wallInteractAbility;
            case PlayerAbility.MeleeAttack: return meleeAttackAbility;
            case PlayerAbility.Throw: return throwAbility;
            case PlayerAbility.Block: return blockAbility;
            case PlayerAbility.Grab: return grabAbility;
            default: return PlayerAbilityGate.Of(AbilityAvailability.Enabled);
        }
    }
}
