using System.Collections;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 2D 橫向動作玩家控制器：加速度式左右移動、跳躍、衝刺、站立 / 趴下（上下鍵決定）、
/// 向下穿過單向平台、趴牆滑落與蹬牆跳、環境交互（撞天花板 / 冰面滑行 / 急轉身滑步）。
///
/// 手感設計（參考 Hollow Knight / Ori / Cave Story）：
///   - 加速度式移動：起步 / 煞停 / 急轉身都有動量感（急轉身會先滑步再回頭）
///   - 土狼時間（Coyote Time）：離開平台邊緣後短時間內仍可起跳
///   - 跳躍預存（Jump Buffer）：落地前提早按跳躍會在落地瞬間起跳
///   - 可變跳躍高度：上升中提早放開跳躍鍵 → 立刻截斷向上速度（jump cut）→ 跳得較低（一般跳 / 蹬牆跳共用）
///   - 頭撞到天花板：上升動量立即截斷，開始下落
///   - 冰面（SlipperySurface）：低摩擦滑行——輕觸就能起步滑動，放開後動量保留而長距離滑行；
///     從冰面躍起時滑行動量會延續到空中（跳躍不會阻斷滑冰），落到一般地面才恢復正常手感
///
/// 姿勢規則（趴下鍵採「按住」）：
///   - 按住 S / ↓ 且在地面 → 趴下；放開或離地 → 立即恢復站立（上方有障礙時暫時站不起來）
///   - 趴下時按跳躍：站在單向平台上 → 向下落下平台；否則 → 維持趴下起跳（高度略低；離地後即站起）
///
/// 衝刺（Dash，預設 Shift / L）：
///   - 短時間內以 dashSpeed 水平爆發位移，方向取方向鍵；沒按方向鍵時沿面向衝
///   - 衝刺期間無視重力（可 dashIgnoresGravity 關閉）→ 水平直線衝，適合跨越坑洞
///   - 空中可衝 airDashCount 次，著地或趴牆時補滿；趴牆衝刺會朝離牆方向
///   - 衝刺中按跳躍可取消衝刺並保留衝刺速度（衝刺跳，跳得更遠）
///   - 前方撞到牆會提早結束衝刺（不會貼牆懸空）
///
/// 格檔（Block，預設按住 I / V；判定與彈飛在 PlayerBlock）：
///   - 格檔中移動變慢（blockMoveSpeedMultiplier）且不能衝刺，維持防禦姿態
///   - 防禦扇形以角色為中心，跟著當下按住的方向鍵轉動（可同時按兩鍵取斜向），沒按則朝面向
///   - 擋下扇形內的攻擊時，由 PlayerBlock 呼叫 ApplyExternalKnockback 把角色斜上方彈飛，
///     並在 blockBounceControlLockTime 秒內交還給物理 → 隨力道自由反彈、落地後恢復操作
///
/// 牆壁互動（站立姿勢、空中、下落中，按住朝牆方向鍵）：
///   - 趴牆：可完全停住 wallClingDuration 秒，之後以 wallSlideSpeed 緩慢滑落
///   - 蹬牆跳：趴牆時按跳躍，朝離牆方向躍出（短暫鎖定輸入保留動量）
///   - 玩家碰撞體使用無摩擦力物理材質，貼牆按住移動鍵不會黏在牆上
///
/// 所有參數集中在 PlayerConfigData（ScriptableObject），供企劃調參。
/// </summary>
[RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D))]
public class PlayerController2D : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("玩家參數設定表（移動 / 跳躍 / 牆壁 / 姿勢 / 按鍵）。")]
    [SerializeField] private PlayerConfigData config;

    [Header("組件引用")]
    [Tooltip("身體外觀（趴下時會壓扁）。")]
    [SerializeField] private SpriteRenderer bodySprite;

    [Tooltip("身體動畫器（走路 / 待機切換；掛在 Body 子物件上，由移動速度驅動 Speed 參數）。")]
    [SerializeField] private Animator animator;

    [Tooltip("腳底的地面偵測點。")]
    [SerializeField] private Transform groundCheck;

    [Tooltip("格檔組件（格檔中移動變慢且不能衝刺）。留空時自動抓同物件上的 PlayerBlock；沒有也能正常運作。")]
    [SerializeField] private PlayerBlock block;

    [Tooltip("能力開關管理器（決定本角色可用哪些能力：移動 / 跳躍 / 趴下 / 衝刺 / 爬牆）。" +
             "留空時自動抓同物件上的 PlayerAbilities；沒有掛則所有能力視為啟用。")]
    [SerializeField] private PlayerAbilities abilities;

    [Header("地面判定")]
    [Tooltip("可站立的地面 Layer（含一般地面與單向平台）。")]
    [SerializeField] private LayerMask groundLayer;

    [Tooltip("單向平台的 Layer（判斷是否可向下落下；牆 / 天花板判定會排除它）。")]
    [SerializeField] private LayerMask oneWayLayer;

    [Tooltip("地面偵測框的尺寸（以 groundCheck 為中心）。")]
    [SerializeField] private Vector2 groundCheckSize = new Vector2(0.55f, 0.12f);

    private Rigidbody2D rb;
    private CapsuleCollider2D capsule;

    private float moveInput;           // 當前水平輸入（-1 ~ 1）
    private bool isGrounded;           // 是否站在地面上
    private float coyoteTimer;         // 土狼時間倒數
    private float jumpBufferTimer;     // 跳躍預存倒數
    private bool jumpHeld;             // 跳躍鍵是否按住（可變跳躍高度用）
    private bool jumpCutQueued;        // 這一幀放開了跳躍鍵，待 FixedUpdate 截斷向上速度
    private bool isWallJumping;        // 這次跳躍是否為蹬牆跳（決定截斷時是否連水平也一起縮短）
    private bool justJumped;           // 這一幀剛起跳（允許貼天花板微跳：起跳當幀不做頭部截斷，讓速度至少作用一步真的離地）
    private int facingSign = 1;        // 面向（1 = 右，-1 = 左）
    private bool dropThroughRunning;   // 是否正在穿越單向平台
    private SlipperySurface currentSurface; // 作用中的滑面（腳下為冰面，或剛從冰面躍起後仍在空中滯留；null = 無）
    private Vector3 baseBodyScale = Vector3.one; // Body 的站立基準縮放（趴下依比例壓扁；Awake 擷取）
    private int animSpeedHash;              // Animator "Speed" 參數雜湊

    private bool isDashing;            // 是否正在衝刺
    private int dashDir;               // 本次衝刺的方向（1 = 右，-1 = 左）
    private float dashTimer;           // 衝刺剩餘秒數
    private float dashCooldownTimer;   // 衝刺冷卻倒數（自衝刺結束起算）
    private float dashBufferTimer;     // 衝刺預存倒數（提早按衝刺的寬限）
    private int airDashesLeft;         // 本次滯空剩餘的空中衝刺次數（著地 / 趴牆補滿）
    private float dashGravityScale = 1f; // 衝刺前的重力縮放（無重力衝刺結束後還原）
    private bool dashGravityDisabled;  // 本次衝刺是否關掉了重力（結束時據此還原，不受中途改設定影響）

    private bool isWallClinging;       // 是否正在趴牆
    private int wallSign;              // 牆在哪一側（1 = 右，-1 = 左）
    private float wallClingTimer;      // 已趴牆的累計秒數（超時開始滑落）
    private float inputLockTimer;      // 蹬牆跳後暫時鎖定方向輸入的倒數
    private float wallCoyoteTimer;     // 離開趴牆後仍可蹬牆跳的寬限倒數（趴牆時持續刷新）

    /// <summary>當前姿勢（站立 / 趴下）。</summary>
    public PlayerPostureType Posture { get; private set; } = PlayerPostureType.Stand;

    /// <summary>是否站在地面上。</summary>
    public bool IsGrounded => isGrounded;

    /// <summary>是否正在趴牆。</summary>
    public bool IsWallClinging => isWallClinging;

    /// <summary>是否正在衝刺（供動畫 / 無敵判定等其他組件讀取）。</summary>
    public bool IsDashing => isDashing;

    /// <summary>是否正在格檔（沒有掛格檔組件時恆為 false）。</summary>
    public bool IsBlocking => block != null && block.IsBlocking;

    /// <summary>面向（1 = 右，-1 = 左）。</summary>
    public int FacingSign => facingSign;

    /// <summary>當前剛體速度（供特殊待機等其他組件判斷玩家是否真的靜止）。</summary>
    public Vector2 Velocity => rb != null ? rb.velocity : Vector2.zero;

    /// <summary>成功起跳時觸發（一般跳 / 趴下跳 / 蹬牆跳；向下穿越單向平台不算）。供跳躍動畫等組件接收。</summary>
    public event System.Action OnJumped;

    /// <summary>成功開始衝刺時觸發（地面衝刺 / 空中衝刺 / 趴牆衝刺）。供衝刺動畫、殘影特效等組件接收。</summary>
    public event System.Action OnDashed;

    /// <summary>玩家參數設定表（供攻擊 / 投擲等其他組件讀取）。</summary>
    public PlayerConfigData Config => config;

    /// <summary>實心地形遮罩（排除單向平台；牆 / 天花板判定用）。</summary>
    private int SolidMask => groundLayer.value & ~oneWayLayer.value;

    /// <summary>此刻是否擁有某能力（沒掛能力開關管理器時一律視為擁有，維持向後相容）。</summary>
    private bool Can(PlayerAbility ability) => abilities == null || abilities.Has(ability);

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        capsule = GetComponent<CapsuleCollider2D>();

        // 防禦性檢查：缺少必要引用時給出中文提示並安全停用，不讓 NullReference 直接炸出
        if (config == null)
        {
            Debug.LogWarning("[PlayerController2D] " + name + " 缺少玩家參數設定表 (PlayerConfigData)，控制器已停用。");
            enabled = false;
            return;
        }
        if (groundCheck == null)
            Debug.LogWarning("[PlayerController2D] " + name + " 缺少 groundCheck 偵測點，將無法判定落地與跳躍。");
        if (bodySprite == null)
            Debug.LogWarning("[PlayerController2D] " + name + " 缺少 bodySprite，趴下時將沒有壓扁的視覺效果。");
        if (capsule.sharedMaterial == null || capsule.sharedMaterial.friction > 0.001f)
            Debug.LogWarning("[PlayerController2D] " + name + " 的碰撞體缺少無摩擦力物理材質，貼牆按住移動鍵可能會黏在牆上。");
        if (animator == null)
            Debug.LogWarning("[PlayerController2D] " + name + " 缺少 animator（Body 上的 Animator），走路 / 待機動畫將不會播放。");

        if (block == null) block = GetComponent<PlayerBlock>(); // 未指定時自動抓（沒掛格檔組件也能運作）
        if (abilities == null) abilities = GetComponent<PlayerAbilities>(); // 未指定時自動抓（沒掛則能力全開）

        animSpeedHash = Animator.StringToHash("Speed");
        dashGravityScale = rb.gravityScale; // 記住原始重力縮放（無重力衝刺結束後還原）
        airDashesLeft = config.airDashCount;
        if (bodySprite != null) baseBodyScale = bodySprite.transform.localScale; // 記住站立基準縮放，趴下時依比例壓扁

        ApplyPosture(PlayerPostureType.Stand);
    }

    private void OnDisable()
    {
        // 衝刺中被停用（暫停 / 過場 / 死亡）→ 收尾還原重力，避免玩家卡在無重力狀態
        if (isDashing) EndDash();
    }

    private void Update()
    {
        // ---- 讀取輸入（Update 收集，FixedUpdate 執行物理）----
        moveInput = Input.GetAxisRaw("Horizontal");
        if (!Can(PlayerAbility.Move)) moveInput = 0f; // 停用基本移動 → 忽略左右輸入

        bool jumpDown = Input.GetKeyDown(config.jumpKey) || Input.GetKeyDown(config.jumpKeyAlt);
        bool jumpUp = Input.GetKeyUp(config.jumpKey) || Input.GetKeyUp(config.jumpKeyAlt);
        jumpHeld = Input.GetKey(config.jumpKey) || Input.GetKey(config.jumpKeyAlt);
        if (jumpDown) jumpBufferTimer = config.jumpBufferTime; // 跳躍預存
        if (jumpUp && !jumpHeld) jumpCutQueued = true;         // 放開跳躍鍵（且沒有其他跳躍鍵仍按住）→ 待截斷

        // 衝刺（預存：冷卻剛好還沒好 / 快落地時提早按也會在可衝刺的瞬間觸發）
        if (Input.GetKeyDown(config.dashKey) || Input.GetKeyDown(config.dashKeyAlt))
            dashBufferTimer = config.dashBufferTime;

        // 姿勢：按住趴下鍵且在地面才趴下；放開或離地 → 立即恢復站立
        // （站不起來時維持趴下，例如頭上有障礙 → TrySetPosture 內會擋下）
        bool crouchHeld = (Input.GetKey(config.crouchKey) || Input.GetKey(config.crouchKeyAlt)) && Can(PlayerAbility.Crouch);
        if (crouchHeld && isGrounded) TrySetPosture(PlayerPostureType.Crouch);
        else TrySetPosture(PlayerPostureType.Stand);

        // 面向：依輸入翻轉（蹬牆跳的輸入鎖定期間與衝刺中不變更，保留動量的方向）
        if (inputLockTimer <= 0f && !isDashing)
        {
            if (moveInput > 0.01f) SetFacing(1);
            else if (moveInput < -0.01f) SetFacing(-1);
        }
    }

    private void FixedUpdate()
    {
        if (config == null) return;

        inputLockTimer -= Time.fixedDeltaTime;

        UpdateGrounded();
        UpdateWallCling();
        HandleDash();      // 衝刺優先於一般水平移動（衝刺中 HorizontalMove 不覆寫速度）
        HorizontalMove();
        HandleJump();
        ApplyJumpCut();
        CheckHeadBump();
        ApplyBetterGravity();
        UpdateAnimator();

        // 限制最大下落速度
        if (rb.velocity.y < -config.maxFallSpeed)
            rb.velocity = new Vector2(rb.velocity.x, -config.maxFallSpeed);

        // 趴牆：前段完全停住，超時後改為緩慢滑落（放在重力之後夾制垂直速度）
        if (isWallClinging)
        {
            float minVy = wallClingTimer < config.wallClingDuration ? 0f : -config.wallSlideSpeed;
            if (rb.velocity.y < minVy) rb.velocity = new Vector2(rb.velocity.x, minVy);
        }

        // 計時器遞減
        dashBufferTimer -= Time.fixedDeltaTime;
        jumpBufferTimer -= Time.fixedDeltaTime;
        coyoteTimer -= Time.fixedDeltaTime;
        wallCoyoteTimer -= Time.fixedDeltaTime;
    }

    #region 水平移動（加速度式 + 冰面）

    /// <summary>
    /// 加速度式水平移動：起步 / 煞停 / 急轉身各用不同加速度（轉身會先滑步 = 動量感）。
    /// 站在滑面（SlipperySurface）上時採「低摩擦滑行」模型——推進保持較高反應（輕觸就能起步滑動），
    /// 但放開方向鍵 / 轉身時的摩擦大幅降低（動量保留、長距離滑行），而不只是把速度加乘放大。
    /// </summary>
    private void HorizontalMove()
    {
        if (isDashing) return;           // 衝刺中的水平速度由 HandleDash 主導
        if (inputLockTimer > 0f) return; // 蹬牆跳後短暫保留離牆動量，不覆寫水平速度

        bool onIce = currentSurface != null; // 冰面手感（腳下為冰面，或剛從冰面躍起後仍在空中滯留）

        float speedMult = onIce ? currentSurface.speedMultiplier : 1f;
        float maxSpeed = config.moveSpeed * speedMult *
            (Posture == PlayerPostureType.Crouch ? config.crouchSpeedMultiplier : 1f) *
            (IsBlocking ? config.blockMoveSpeedMultiplier : 1f); // 格檔中舉盾移動變慢
        float target = moveInput * maxSpeed;
        float vx = rb.velocity.x;

        bool hasInput = Mathf.Abs(target) > 0.01f;
        // 急轉身：輸入方向與當前速度相反 → 用轉身減速度（先滑步再回頭）
        bool turning = hasInput && Mathf.Abs(vx) > 0.1f && Mathf.Sign(target) != Mathf.Sign(vx);

        float accel;
        if (hasInput)
        {
            accel = isGrounded
                ? (turning ? config.turnDeceleration : config.groundAcceleration)
                : config.airAcceleration;
        }
        else
        {
            accel = isGrounded ? config.groundDeceleration : config.airDeceleration;
        }

        if (onIce)
        {
            // 冰面：分開處理「推進」與「摩擦」——
            //   推進（起步 / 加速）保持較高反應 → 輕觸方向鍵就能讓物件滑動起來；
            //   摩擦（放開方向鍵、急轉身滑步）大幅降低 → 動量保留、長距離滑行。
            bool decelerating = !hasInput || turning;
            accel *= decelerating
                ? currentSurface.slideFrictionMultiplier
                : currentSurface.accelerationMultiplier;
        }

        vx = Mathf.MoveTowards(vx, target, accel * Time.fixedDeltaTime);
        rb.velocity = new Vector2(vx, rb.velocity.y);
    }

    #endregion

    #region 衝刺（Dash）

    /// <summary>
    /// 衝刺主流程（每個物理步呼叫）：遞減冷卻、補滿空中衝刺次數，
    /// 衝刺中則維持衝刺速度，否則檢查是否可以起衝。
    /// </summary>
    private void HandleDash()
    {
        dashCooldownTimer -= Time.fixedDeltaTime;

        // 著地 / 趴牆 → 補滿空中衝刺次數（貼牆也能補，讓牆面連續機動可行）
        if (isGrounded || isWallClinging) airDashesLeft = config.airDashCount;

        if (isDashing) { UpdateDash(); return; }

        if (!Can(PlayerAbility.Dash)) return;                                      // 停用衝刺能力
        if (dashBufferTimer <= 0f) return;                                        // 沒有待處理的衝刺輸入
        if (dashCooldownTimer > 0f) return;                                       // 冷卻中
        if (IsBlocking) return;                                                   // 格檔中不能衝刺（防禦姿態）
        if (Posture == PlayerPostureType.Crouch && !config.allowCrouchDash) return; // 趴下不可衝刺（可由設定開啟）
        if (!isGrounded && !isWallClinging && airDashesLeft <= 0) return;          // 空中衝刺次數用完

        StartDash();
    }

    /// <summary>
    /// 起衝：方向取方向鍵，沒按方向鍵時沿面向；趴牆時一律朝離牆方向（不會往牆裡衝）。
    /// 空中起衝會消耗一次空中衝刺次數；地面 / 趴牆起衝不消耗。
    /// </summary>
    private void StartDash()
    {
        int dir = moveInput > 0.01f ? 1 : (moveInput < -0.01f ? -1 : 0);
        if (dir == 0) dir = isWallClinging ? -wallSign : facingSign;
        if (isWallClinging && dir == wallSign) dir = -wallSign; // 趴牆時往牆裡衝沒有意義，改為離牆

        if (!isGrounded && !isWallClinging) airDashesLeft--;

        isDashing = true;
        dashDir = dir;
        dashTimer = config.dashDuration;
        dashBufferTimer = 0f;
        dashCooldownTimer = config.dashDuration + config.dashCooldown; // 冷卻自衝刺結束起算
        inputLockTimer = 0f;          // 衝刺是玩家的主動輸入，可覆蓋蹬牆跳的輸入鎖定
        isWallClinging = false;       // 衝刺離牆
        wallClingTimer = 0f;
        isWallJumping = false;        // 結束蹬牆跳的水平控制（改由衝刺主導）
        SetFacing(dir);

        dashGravityDisabled = config.dashIgnoresGravity;
        if (dashGravityDisabled)
        {
            dashGravityScale = rb.gravityScale;
            rb.gravityScale = 0f;     // 無重力直線衝刺（結束時還原）
        }

        ApplyDashVelocity();
        OnDashed?.Invoke();           // 通知衝刺動畫 / 殘影特效
    }

    /// <summary>衝刺中：維持衝刺速度；時間到或前方撞牆則結束（撞牆提早結束，避免無重力貼牆懸空）。</summary>
    private void UpdateDash()
    {
        dashTimer -= Time.fixedDeltaTime;
        if (dashTimer <= 0f || IsTouchingWall(dashDir))
        {
            EndDash();
            return;
        }
        ApplyDashVelocity();
    }

    /// <summary>套用衝刺速度（無重力衝刺時同時歸零垂直速度，維持水平直線）。</summary>
    private void ApplyDashVelocity()
    {
        rb.velocity = new Vector2(dashDir * config.dashSpeed,
            dashGravityDisabled ? 0f : rb.velocity.y);
    }

    /// <summary>
    /// 結束衝刺：還原重力，並把水平速度收斂到 dashEndSpeedMultiplier（避免瞬間急停）。
    /// </summary>
    /// <param name="keepMomentum">true = 保留當下的全速（衝刺中跳躍取消衝刺時使用，形成衝刺跳）。</param>
    private void EndDash(bool keepMomentum = false)
    {
        if (!isDashing) return;

        isDashing = false;
        dashTimer = 0f;
        if (dashGravityDisabled)
        {
            rb.gravityScale = dashGravityScale;
            dashGravityDisabled = false;
        }

        if (!keepMomentum)
        {
            float endSpeed = config.dashSpeed * config.dashEndSpeedMultiplier;
            // 仍按著同方向時不低於一般移動速度，避免衝完反而比用走的還慢（接著由 HorizontalMove 接手）
            if (Mathf.Abs(moveInput) > 0.01f && Mathf.Sign(moveInput) == dashDir)
                endSpeed = Mathf.Max(endSpeed, config.moveSpeed);
            rb.velocity = new Vector2(dashDir * endSpeed, rb.velocity.y);
        }
    }

    #endregion

    #region 跳躍 / 蹬牆跳

    private void HandleJump()
    {
        if (jumpBufferTimer <= 0f) return;

        // 蹬牆跳：趴牆中（或剛離開牆的寬限時間內）按跳躍 → 朝離牆方向躍出。
        // 寬限讓「按住朝牆 → 改按反方向 + 跳」也能觸發（不會因為輸入翻向而漏跳）。
        if ((isWallClinging || wallCoyoteTimer > 0f) && !isGrounded && Can(PlayerAbility.WallInteract))
        {
            jumpBufferTimer = 0f;
            EndDash(true);                                 // 衝刺中蹬牆跳：取消衝刺（速度改由蹬牆跳決定）
            int away = -wallSign;
            rb.velocity = new Vector2(away * config.wallJumpHorizontalSpeed, config.wallJumpVerticalSpeed);
            SetFacing(away);
            inputLockTimer = config.wallJumpInputLockTime; // 短暫鎖定輸入，避免立刻黏回牆上
            isWallClinging = false;
            isWallJumping = true;                          // 標記為蹬牆跳 → 截斷時連水平也一起縮短
            wallClingTimer = 0f;
            wallCoyoteTimer = 0f;                          // 消耗寬限，避免同一次貼牆連續觸發
            justJumped = true;                             // 起跳當幀不截斷頭部動量（允許貼天花板微跳）
            OnJumped?.Invoke();                            // 通知跳躍動畫（蹬牆跳）
            return;
        }

        // 一般跳躍（跳躍預存 + 土狼時間）
        if (!Can(PlayerAbility.Jump)) return; // 停用跳躍能力
        if (coyoteTimer <= 0f) return;
        jumpBufferTimer = 0f;
        EndDash(true); // 衝刺中跳躍：取消衝刺但保留衝刺速度 → 衝刺跳（跳得更遠）

        if (Posture == PlayerPostureType.Crouch)
        {
            // 趴下時按跳躍：站在單向平台上 → 向下落下平台；否則 → 維持趴下起跳（動能稍少，不站起來）
            if (IsOnOneWayPlatform())
            {
                StartCoroutine(DropThroughRoutine());
            }
            else
            {
                coyoteTimer = 0f;
                float vx = rb.velocity.x;
                // 矮通道（低到站不起來）中蹲移跳躍：垂直會被天花板浪費，改沿移動方向補一點水平動力，
                // 並短暫保留動量，讓蹲行通道裡的跳躍能小衝一下（需按住方向鍵）。
                if (config.crouchJumpHorizontalBoost > 0f && Mathf.Abs(moveInput) > 0.01f && IsCeilingBlocked())
                {
                    float dir = Mathf.Sign(moveInput);
                    float maxDash = config.moveSpeed + config.crouchJumpHorizontalBoost;
                    vx = Mathf.Clamp(vx + dir * config.crouchJumpHorizontalBoost, -maxDash, maxDash);
                    inputLockTimer = config.crouchJumpDashTime; // 短暫不覆寫水平速度，保留前衝動量
                }
                rb.velocity = new Vector2(vx, config.jumpSpeed * config.crouchJumpMultiplier);
                justJumped = true;                         // 起跳當幀不截斷頭部動量（允許貼天花板微跳）
                OnJumped?.Invoke();                        // 通知跳躍動畫（趴下跳）
            }
        }
        else
        {
            coyoteTimer = 0f;
            float vx = rb.velocity.x;
            // 站立移動跳躍：沿移動方向補一點水平動力，讓移動中的跳躍有前衝感。
            // 站立跳整段在空中、有空中操控，故不鎖輸入，起跳的前衝會在空中自然衰減回操控速度。
            if (config.jumpHorizontalBoost > 0f && Mathf.Abs(moveInput) > 0.01f)
            {
                float dir = Mathf.Sign(moveInput);
                float maxDash = config.moveSpeed + config.jumpHorizontalBoost;
                vx = Mathf.Clamp(vx + dir * config.jumpHorizontalBoost, -maxDash, maxDash);
            }
            rb.velocity = new Vector2(vx, config.jumpSpeed);
            justJumped = true;                             // 起跳當幀不截斷頭部動量（允許貼天花板微跳）
            OnJumped?.Invoke();                            // 通知跳躍動畫（一般跳）
        }
    }

    #endregion

    #region 外力（格檔彈飛 / 擊退）

    /// <summary>
    /// 套用外力位移（格檔被彈開、被擊退、彈簧板…）：直接指定速度，並在 controlLockTime 秒內
    /// 交還給物理——這段時間不覆寫水平速度、不吸附牆面、不翻面，角色隨力道自由飛行後自然落地。
    /// 衝刺 / 趴牆 / 土狼時間等狀態會一併收掉，避免彈飛途中被舊狀態干擾。
    /// </summary>
    /// <param name="velocity">要套用的速度（世界座標）。</param>
    /// <param name="controlLockTime">失去水平操控的秒數（0 = 立刻可再操作）。</param>
    public void ApplyExternalKnockback(Vector2 velocity, float controlLockTime)
    {
        if (rb == null) return;

        EndDash(true);          // 衝刺中被彈飛 → 結束衝刺（還原重力），速度改由外力決定
        rb.velocity = velocity;

        isWallClinging = false; // 被彈開時脫離牆面，不再夾制垂直速度
        wallClingTimer = 0f;
        wallCoyoteTimer = 0f;
        isWallJumping = false;
        coyoteTimer = 0f;       // 被彈飛不能再用土狼時間起跳
        jumpCutQueued = false;  // 清掉殘留的放開跳躍事件，避免立刻截斷彈飛高度
        justJumped = true;      // 這一步不做頭部截斷，讓彈飛速度確實作用一個物理步

        inputLockTimer = Mathf.Max(inputLockTimer, controlLockTime);
    }

    #endregion

    #region 姿勢（站立 / 趴下）

    /// <summary>嘗試切換姿勢。站起時若上方有障礙會失敗並回傳 false。</summary>
    public bool TrySetPosture(PlayerPostureType target)
    {
        if (target == Posture) return true;
        if (target == PlayerPostureType.Stand && IsCeilingBlocked()) return false; // 上方有障礙，站不起來

        ApplyPosture(target);
        return true;
    }

    /// <summary>套用姿勢：更新碰撞箱尺寸與身體外觀（腳底位置保持不變）。</summary>
    private void ApplyPosture(PlayerPostureType target)
    {
        Posture = target;
        bool crouch = target == PlayerPostureType.Crouch;

        capsule.size = crouch ? config.crouchColliderSize : config.standColliderSize;
        capsule.offset = crouch ? config.crouchColliderOffset : config.standColliderOffset;

        if (bodySprite != null)
        {
            // 站 / 趴身形變化改用 localScale（相容動畫用的 Simple 模式 SpriteRenderer；
            // 站立為基準，趴下依 crouchBodySize / standBodySize 的比例壓扁 = 變矮變寬）。
            Vector3 scale = baseBodyScale;
            if (crouch)
            {
                float sx = config.standBodySize.x > 0.001f ? config.crouchBodySize.x / config.standBodySize.x : 1f;
                float sy = config.standBodySize.y > 0.001f ? config.crouchBodySize.y / config.standBodySize.y : 1f;
                scale = new Vector3(baseBodyScale.x * sx, baseBodyScale.y * sy, baseBodyScale.z);
            }
            bodySprite.transform.localScale = scale;
            bodySprite.transform.localPosition = capsule.offset;
        }
    }

    /// <summary>檢查站起後的碰撞箱範圍內是否有障礙（判定框略縮，避免貼地誤判）。</summary>
    private bool IsCeilingBlocked()
    {
        Vector2 center = rb.position + config.standColliderOffset + new Vector2(0f, 0.05f);
        Vector2 size = config.standColliderSize - new Vector2(0.06f, 0.15f);
        return Physics2D.OverlapBox(center, size, 0f, SolidMask) != null;
    }

    #endregion

    #region 地面判定與單向平台

    private void UpdateGrounded()
    {
        // 上升中不判定落地（避免穿越單向平台時誤判）
        Collider2D groundCol = null;
        if (groundCheck != null && rb.velocity.y <= 0.05f)
            groundCol = Physics2D.OverlapBox(groundCheck.position, groundCheckSize, 0f, groundLayer);

        isGrounded = groundCol != null && !dropThroughRunning;
        if (isGrounded)
        {
            currentSurface = groundCol.GetComponent<SlipperySurface>(); // 冰面偵測（一般地面為 null）
            coyoteTimer = config.coyoteTime; // 落地時重置土狼時間
            isWallJumping = false;           // 落地結束蹬牆跳狀態
        }
        // 離地（跳躍 / 走出邊緣）後「不」清除 currentSurface：
        // 保留從冰面帶出的滑行手感到空中，讓跳躍不會立即阻斷滑冰的動量與加速；
        // 待落地時再依實際地面重新判定（落到一般地面 → null）。
    }

    /// <summary>是否站在單向平台上。</summary>
    public bool IsOnOneWayPlatform()
    {
        return groundCheck != null &&
            Physics2D.OverlapBox(groundCheck.position, groundCheckSize, 0f, oneWayLayer) != null;
    }

    /// <summary>暫時忽略腳下單向平台的碰撞，實現向下落下平台。</summary>
    private IEnumerator DropThroughRoutine()
    {
        if (dropThroughRunning || groundCheck == null) yield break;
        dropThroughRunning = true;

        // 收集腳下的單向平台碰撞體並暫時忽略
        var platforms = Physics2D.OverlapBoxAll(groundCheck.position, groundCheckSize, 0f, oneWayLayer);
        foreach (var p in platforms)
            if (p != null) Physics2D.IgnoreCollision(capsule, p, true);

        rb.velocity = new Vector2(rb.velocity.x, -3f); // 給一點向下初速讓穿越更即時
        yield return new WaitForSeconds(config.dropThroughDuration);

        foreach (var p in platforms)
            if (p != null) Physics2D.IgnoreCollision(capsule, p, false); // 平台可能已被銷毀，需 null 檢查

        dropThroughRunning = false;
    }

    #endregion

    #region 牆壁互動（趴牆 / 天花板）

    /// <summary>
    /// 更新趴牆狀態：站立姿勢、空中、非上升中、按住朝牆方向鍵且側面貼到實心牆時成立。
    /// 趴牆累計時間超過 wallClingDuration 後改為緩慢滑落。
    /// </summary>
    private void UpdateWallCling()
    {
        bool wasClinging = isWallClinging;
        isWallClinging = false;

        if (!isGrounded && !isDashing && Posture == PlayerPostureType.Stand &&
            rb.velocity.y <= 0.05f && inputLockTimer <= 0f && Can(PlayerAbility.WallInteract))
        {
            int dir = moveInput > 0.01f ? 1 : (moveInput < -0.01f ? -1 : 0);
            if (dir != 0 && IsTouchingWall(dir))
            {
                isWallClinging = true;
                isWallJumping = false;        // 重新貼上牆 → 結束前一次蹬牆跳的水平控制
                wallSign = dir;
                wallCoyoteTimer = config.wallJumpCoyoteTime; // 趴牆中持續刷新蹬牆跳寬限
                if (!wasClinging) wallClingTimer = 0f; // 重新貼上牆 → 重算停留時間
                wallClingTimer += Time.fixedDeltaTime;
            }
        }

        if (isGrounded) { wallClingTimer = 0f; wallCoyoteTimer = 0f; } // 落地重置
    }

    /// <summary>側面是否貼到實心牆（排除單向平台）。</summary>
    private bool IsTouchingWall(int dir)
    {
        GetWallCheckBox(dir, rb.position, capsule, out Vector2 center, out Vector2 size);
        return Physics2D.OverlapBox(center, size, 0f, SolidMask) != null;
    }

    /// <summary>
    /// 計算某一側牆壁偵測框的中心與尺寸（判定與 Gizmo 共用，確保畫出的框與實際判定一致）。
    /// 尺寸來自 config 的 wallCheckSkin / wallCheckThickness / wallCheckHeightRatio。
    /// </summary>
    /// <param name="dir">牆的方向（1 = 右，-1 = 左）。</param>
    /// <param name="basePos">碰撞箱基準位置（runtime 用 rb.position，編輯器 Gizmo 用 transform.position）。</param>
    /// <param name="cap">膠囊碰撞箱（取 offset 與 size）。</param>
    private void GetWallCheckBox(int dir, Vector2 basePos, CapsuleCollider2D cap, out Vector2 center, out Vector2 size)
    {
        center = basePos + cap.offset +
            new Vector2(dir * (cap.size.x * 0.5f + config.wallCheckSkin), 0f);
        size = new Vector2(config.wallCheckThickness, cap.size.y * config.wallCheckHeightRatio);
    }

    /// <summary>頭撞到天花板：上升動量立即截斷，開始下落（不會頂著天花板飄）。</summary>
    private void CheckHeadBump()
    {
        // 起跳當幀不截斷：允許貼天花板的微跳。讓起跳速度至少作用一個物理步，
        // 玩家才會真的往上一點、離地（下一幀起才正常截斷頭部動量），
        // 也讓著地 / 動畫等以 isGrounded 為準的邏輯能看到離地那一幀。
        if (justJumped) { justJumped = false; return; }

        if (rb.velocity.y <= 0.05f) return;

        Vector2 center = rb.position + capsule.offset +
            new Vector2(0f, capsule.size.y * 0.5f + 0.03f);
        Vector2 size = new Vector2(capsule.size.x * 0.8f, 0.1f);
        if (Physics2D.OverlapBox(center, size, 0f, SolidMask) != null)
            rb.velocity = new Vector2(rb.velocity.x, 0f);
    }

    #endregion

    #region 面向與重力

    private void SetFacing(int sign)
    {
        if (facingSign == sign) return;
        facingSign = sign;
        // 翻轉整個根物件的 X 縮放：身體、揮砍判定框、投擲出手點一併翻面
        var s = transform.localScale;
        transform.localScale = new Vector3(Mathf.Abs(s.x) * sign, s.y, s.z);
    }

    /// <summary>下落加速（下落時額外重力，讓落下比上升俐落）。</summary>
    private void ApplyBetterGravity()
    {
        if (isDashing) return;      // 衝刺中垂直速度由衝刺邏輯決定
        if (isWallClinging) return; // 趴牆時垂直速度由趴牆邏輯夾制

        if (rb.velocity.y < -0.01f) // 下落中
        {
            float extraMultiplier = config.fallGravityMultiplier - 1f;
            rb.velocity += Vector2.up * (Physics2D.gravity.y * rb.gravityScale * extraMultiplier * Time.fixedDeltaTime);
        }
    }

    /// <summary>
    /// 跳躍截斷（可變跳躍高度）：上升中放開跳躍鍵的瞬間，把向上速度乘以 jumpCutMultiplier。
    /// 短按 → 立刻砍掉大半動量 → 小跳；長按 → 不截斷 → 跳滿。一般跳與蹬牆跳共用同一套。
    /// </summary>
    private void ApplyJumpCut()
    {
        if (!jumpCutQueued) return;
        jumpCutQueued = false;          // 消耗這次「放開」事件，避免殘留影響下一次跳躍
        if (isWallClinging) return;     // 趴牆時垂直速度另由趴牆邏輯夾制
        if (rb.velocity.y > 0.01f)      // 只在上升中才截斷（下落 / 持平不處理）
        {
            // 蹬牆跳額外截斷水平速度（短按 → 跳得又矮又近）；一般跳的水平來自跑動，不截斷
            float vx = isWallJumping ? rb.velocity.x * config.wallJumpHorizontalCutMultiplier : rb.velocity.x;
            rb.velocity = new Vector2(vx, rb.velocity.y * config.jumpCutMultiplier);
            isWallJumping = false;      // 一次性：截斷後即結束本次蹬牆跳的水平控制
        }
    }

    #endregion

    #region 動畫

    /// <summary>
    /// 依水平速度驅動走路 / 待機動畫：把 |水平速度| 寫入 Animator 的 Speed 參數，
    /// 由 Animator 的 Idle ↔ Walk 轉場切換。空中不算走路（速度視為 0，避免在空中原地踏步）。
    /// </summary>
    private void UpdateAnimator()
    {
        if (animator == null) return;
        float speed = isGrounded ? Mathf.Abs(rb.velocity.x) : 0f;
        animator.SetFloat(animSpeedHash, speed);
    }

    #endregion

    private void OnDrawGizmosSelected()
    {
        if (groundCheck != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireCube(groundCheck.position, groundCheckSize);
        }
        var cap = GetComponent<CapsuleCollider2D>();
        if (cap != null && config != null)
        {
            // 牆壁偵測框（左右）— 與 IsTouchingWall 共用計算，畫出來就是實際判定範圍
            Gizmos.color = Color.cyan;
            GetWallCheckBox(1, transform.position, cap, out Vector2 rightCenter, out Vector2 rightSize);
            Gizmos.DrawWireCube(rightCenter, rightSize);
            GetWallCheckBox(-1, transform.position, cap, out Vector2 leftCenter, out Vector2 leftSize);
            Gizmos.DrawWireCube(leftCenter, leftSize);

            // 天花板偵測框
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube((Vector2)transform.position + cap.offset +
                new Vector2(0f, cap.size.y * 0.5f + 0.03f), new Vector2(cap.size.x * 0.8f, 0.1f));
        }
    }
}
