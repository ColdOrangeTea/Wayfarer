using System.Collections;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 2D 橫向動作玩家控制器：加速度式左右移動、跳躍、站立 / 趴下（上下鍵決定）、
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
/// 姿勢規則（上下鍵直接決定）：
///   - 按下（S / ↓）→ 趴下；按上（W / ↑）→ 站立（上方有障礙時站不起來）
///   - 趴下時按跳躍：站在單向平台上 → 向下落下平台；否則 → 維持趴下起跳（高度略低於站立，不會站起來）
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

    [Tooltip("腳底的地面偵測點。")]
    [SerializeField] private Transform groundCheck;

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
    private int facingSign = 1;        // 面向（1 = 右，-1 = 左）
    private bool dropThroughRunning;   // 是否正在穿越單向平台
    private SlipperySurface currentSurface; // 作用中的滑面（腳下為冰面，或剛從冰面躍起後仍在空中滯留；null = 無）

    private bool isWallClinging;       // 是否正在趴牆
    private int wallSign;              // 牆在哪一側（1 = 右，-1 = 左）
    private float wallClingTimer;      // 已趴牆的累計秒數（超時開始滑落）
    private float inputLockTimer;      // 蹬牆跳後暫時鎖定方向輸入的倒數

    /// <summary>當前姿勢（站立 / 趴下）。</summary>
    public PlayerPostureType Posture { get; private set; } = PlayerPostureType.Stand;

    /// <summary>是否站在地面上。</summary>
    public bool IsGrounded => isGrounded;

    /// <summary>是否正在趴牆。</summary>
    public bool IsWallClinging => isWallClinging;

    /// <summary>面向（1 = 右，-1 = 左）。</summary>
    public int FacingSign => facingSign;

    /// <summary>玩家參數設定表（供攻擊 / 投擲等其他組件讀取）。</summary>
    public PlayerConfigData Config => config;

    /// <summary>實心地形遮罩（排除單向平台；牆 / 天花板判定用）。</summary>
    private int SolidMask => groundLayer.value & ~oneWayLayer.value;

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

        ApplyPosture(PlayerPostureType.Stand);
    }

    private void Update()
    {
        // ---- 讀取輸入（Update 收集，FixedUpdate 執行物理）----
        moveInput = Input.GetAxisRaw("Horizontal");

        bool jumpDown = Input.GetKeyDown(config.jumpKey) || Input.GetKeyDown(config.jumpKeyAlt);
        bool jumpUp = Input.GetKeyUp(config.jumpKey) || Input.GetKeyUp(config.jumpKeyAlt);
        jumpHeld = Input.GetKey(config.jumpKey) || Input.GetKey(config.jumpKeyAlt);
        if (jumpDown) jumpBufferTimer = config.jumpBufferTime; // 跳躍預存
        if (jumpUp && !jumpHeld) jumpCutQueued = true;         // 放開跳躍鍵（且沒有其他跳躍鍵仍按住）→ 待截斷

        // 姿勢由上下鍵直接決定：下 = 趴下、上 = 站立
        if (Input.GetKeyDown(config.crouchKey) || Input.GetKeyDown(config.crouchKeyAlt))
            TrySetPosture(PlayerPostureType.Crouch);
        if (Input.GetKeyDown(config.standKey) || Input.GetKeyDown(config.standKeyAlt))
            TrySetPosture(PlayerPostureType.Stand);

        // 面向：依輸入翻轉（蹬牆跳的輸入鎖定期間不變更，保留離牆動量的方向）
        if (inputLockTimer <= 0f)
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
        HorizontalMove();
        HandleJump();
        ApplyJumpCut();
        CheckHeadBump();
        ApplyBetterGravity();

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
        jumpBufferTimer -= Time.fixedDeltaTime;
        coyoteTimer -= Time.fixedDeltaTime;
    }

    #region 水平移動（加速度式 + 冰面）

    /// <summary>
    /// 加速度式水平移動：起步 / 煞停 / 急轉身各用不同加速度（轉身會先滑步 = 動量感）。
    /// 站在滑面（SlipperySurface）上時採「低摩擦滑行」模型——推進保持較高反應（輕觸就能起步滑動），
    /// 但放開方向鍵 / 轉身時的摩擦大幅降低（動量保留、長距離滑行），而不只是把速度加乘放大。
    /// </summary>
    private void HorizontalMove()
    {
        if (inputLockTimer > 0f) return; // 蹬牆跳後短暫保留離牆動量，不覆寫水平速度

        bool onIce = currentSurface != null; // 冰面手感（腳下為冰面，或剛從冰面躍起後仍在空中滯留）

        float speedMult = onIce ? currentSurface.speedMultiplier : 1f;
        float maxSpeed = config.moveSpeed * speedMult *
            (Posture == PlayerPostureType.Crouch ? config.crouchSpeedMultiplier : 1f);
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

    #region 跳躍 / 蹬牆跳

    private void HandleJump()
    {
        if (jumpBufferTimer <= 0f) return;

        // 蹬牆跳：趴牆時按跳躍 → 朝離牆方向躍出
        if (isWallClinging && !isGrounded)
        {
            jumpBufferTimer = 0f;
            int away = -wallSign;
            rb.velocity = new Vector2(away * config.wallJumpHorizontalSpeed, config.wallJumpVerticalSpeed);
            SetFacing(away);
            inputLockTimer = config.wallJumpInputLockTime; // 短暫鎖定輸入，避免立刻黏回牆上
            isWallClinging = false;
            isWallJumping = true;                          // 標記為蹬牆跳 → 截斷時連水平也一起縮短
            wallClingTimer = 0f;
            return;
        }

        // 一般跳躍（跳躍預存 + 土狼時間）
        if (coyoteTimer <= 0f) return;
        jumpBufferTimer = 0f;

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
                rb.velocity = new Vector2(rb.velocity.x, config.jumpSpeed * config.crouchJumpMultiplier);
            }
        }
        else
        {
            coyoteTimer = 0f;
            rb.velocity = new Vector2(rb.velocity.x, config.jumpSpeed);
        }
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
            bodySprite.size = crouch ? config.crouchBodySize : config.standBodySize;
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

        if (!isGrounded && Posture == PlayerPostureType.Stand &&
            rb.velocity.y <= 0.05f && inputLockTimer <= 0f)
        {
            int dir = moveInput > 0.01f ? 1 : (moveInput < -0.01f ? -1 : 0);
            if (dir != 0 && IsTouchingWall(dir))
            {
                isWallClinging = true;
                isWallJumping = false;        // 重新貼上牆 → 結束前一次蹬牆跳的水平控制
                wallSign = dir;
                if (!wasClinging) wallClingTimer = 0f; // 重新貼上牆 → 重算停留時間
                wallClingTimer += Time.fixedDeltaTime;
            }
        }

        if (isGrounded) wallClingTimer = 0f; // 落地重置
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
