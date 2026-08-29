using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 序列圖敵人：會走路巡邏、發現玩家後追擊，靠近時發動「煞停 → 微微後撤 → 往前撲擊 → 收招」的四階段攻擊。
/// 外觀完全由 2D 序列圖（SpriteSequenceAnimator）呈現，移動則是單一 Rigidbody2D，
/// 所以動作乾淨俐落、時間點精準，玩家能從後撤那一下讀出攻擊即將到來。
///
/// 所有手感調整都在 SpriteEnemyConfigData 參數設定表裡，同一支腳本換一份設定表就是另一隻怪。
/// 相依組件（動畫、生命、攻擊判定、地面偵測點）皆為序列化欄位，可由 Editor 工具或手動指定；
/// 缺少必要引用時會給出中文警告並安全停用，不會丟出 NullReferenceException。
///
/// 判定沿用專案既有的 EnemyKickHitbox（傷害 / 擊退參數在該組件上調），
/// 生命沿用 Damageable（受擊硬直與死亡由本控制器接手表演，記得取消它的 deactivateOnDeath）。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public class SpriteEnemyController : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("敵人參數設定表（移動 / AI / 四階段攻擊 / 序列圖動畫）。")]
    [SerializeField] private SpriteEnemyConfigData config;

    [Header("組件引用")]
    [Tooltip("身體剛體。留空時自動抓同物件上的 Rigidbody2D。")]
    [SerializeField] private Rigidbody2D body;

    [Tooltip("身體碰撞體（地形偵測的基準框）。留空時自動抓同物件或子物件上的 Collider2D。")]
    [SerializeField] private Collider2D bodyCollider;

    [Tooltip("2D 序列圖播放器（通常掛在 Visual 子物件上）。留空時自動從子物件尋找。")]
    [SerializeField] private SpriteSequenceAnimator animator;

    [Tooltip("生命組件。留空時自動抓同物件上的 Damageable。")]
    [SerializeField] private Damageable damageable;

    [Tooltip("撲擊時生效的傷害判定（子物件 AttackHitbox）。傷害 / 擊退數值在該組件上調。")]
    [SerializeField] private EnemyKickHitbox attackHitbox;

    [Tooltip("著地判定點（通常是腳底的空物件）。留空時以碰撞體底部中心判定。")]
    [SerializeField] private Transform groundCheck;

    [Tooltip("著地判定的圓形半徑。")]
    [Min(0.02f)] [SerializeField] private float groundCheckRadius = 0.14f;

    [Header("目標")]
    [Tooltip("追擊目標。留空且勾選下方選項時，會自動尋找場景中的玩家。")]
    [SerializeField] private Transform target;

    [Tooltip("留空時自動尋找場景中的 PlayerController2D 當作目標。")]
    [SerializeField] private bool autoFindPlayer = true;

    [Header("地形")]
    [Tooltip("視為地面 / 牆壁的 Layer（通常是 Ground + OneWayPlatform）。")]
    [SerializeField] private LayerMask groundLayer;

    [Header("除錯")]
    [Tooltip("勾選 = 在 Scene 視窗畫出偵測範圍與探測射線。")]
    [SerializeField] private bool drawGizmos = true;

    // ---- 執行時狀態 ----
    private SpriteEnemyState state = SpriteEnemyState.Idle;
    private float stateTime;              // 進入目前狀態後經過的秒數
    private float phaseDuration;          // 目前狀態預計持續的秒數（無限長的狀態為 Mathf.Infinity）
    private float attackCooldownTimer;    // 攻擊冷卻倒數
    private bool animRestart;             // 剛換狀態 → 動畫要從第一格重播
    private int facing = 1;               // 面向：1 = 右，-1 = 左
    private bool facingLocked;            // 攻擊中鎖定面向（撲出去途中不會回頭）
    private float spawnX;                 // 出生點（巡邏中心）
    private float desiredVx;              // 這一幀想要的水平速度
    private bool snapVelocity;            // true = 直接指定速度（煞停 / 後撤 / 撲擊需要精準位移）
    private bool hitWindowOpen;           // 撲擊判定是否已打開
    private float corpseTimer;            // 屍體存留倒數

    // ---- 感測結果（每個物理幀更新）----
    private bool grounded;
    private bool wallAhead;
    private bool groundAhead;
    private Transform lastKnownTargetRoot;
    private Damageable targetDamageable;

    /// <summary>目前的行為狀態（供動畫 / 音效 / UI 讀取）。</summary>
    public SpriteEnemyState State => state;

    /// <summary>目前面向（1 = 右，-1 = 左）。</summary>
    public int Facing => facing;

    /// <summary>使用中的參數設定表。</summary>
    public SpriteEnemyConfigData Config => config;

    /// <summary>是否正在攻擊動作中（四個階段任一）。</summary>
    public bool IsAttacking =>
        state == SpriteEnemyState.AttackAnticipate || state == SpriteEnemyState.AttackBackstep ||
        state == SpriteEnemyState.AttackLunge || state == SpriteEnemyState.AttackRecover;

    #region 初始化

    private void Awake()
    {
        if (body == null) body = GetComponent<Rigidbody2D>();
        if (bodyCollider == null) bodyCollider = GetComponent<Collider2D>();
        if (bodyCollider == null) bodyCollider = GetComponentInChildren<Collider2D>();
        if (animator == null) animator = GetComponentInChildren<SpriteSequenceAnimator>();
        if (damageable == null) damageable = GetComponent<Damageable>();

        if (config == null)
        {
            Debug.LogWarning("[SpriteEnemyController] " + name +
                " 缺少參數設定表 (SpriteEnemyConfigData)，敵人已停用。請在 Inspector 指定 config 欄位。");
            enabled = false;
            return;
        }

        if (body == null)
        {
            Debug.LogWarning("[SpriteEnemyController] " + name + " 缺少 Rigidbody2D，敵人已停用。");
            enabled = false;
            return;
        }

        if (bodyCollider == null)
            Debug.LogWarning("[SpriteEnemyController] " + name +
                " 找不到身體碰撞體，懸崖 / 牆壁偵測會改用物件原點推算，可能不準確。");

        if (animator == null)
            Debug.LogWarning("[SpriteEnemyController] " + name +
                " 找不到 SpriteSequenceAnimator，敵人仍會行動但沒有序列圖動畫。");

        if (attackHitbox == null)
            Debug.LogWarning("[SpriteEnemyController] " + name +
                " 沒有指定攻擊判定 (EnemyKickHitbox)，撲擊時不會造成傷害。");

        if (groundLayer.value == 0)
            Debug.LogWarning("[SpriteEnemyController] " + name +
                " 的 groundLayer 未設定，著地與懸崖偵測會失效（會一直當成浮在空中）。");

        // 剛體設定由參數設定表統一決定，改一份設定表就能整批調整落下手感
        body.freezeRotation = true;
        body.gravityScale = config.gravityScale;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        // 動畫由設定表提供時覆蓋掉組件上的內建動畫（一份設定表 = 一種外觀）
        if (animator != null && config.animationClips != null && config.animationClips.Count > 0)
            animator.SetClips(config.animationClips);

        if (attackHitbox != null)
        {
            attackHitboxBaseLocalPos = attackHitbox.transform.localPosition;
            attackHitbox.CloseWindow();
        }

        spawnX = transform.position.x;
    }

    private void OnEnable()
    {
        if (damageable == null) return;
        damageable.onDamaged.AddListener(OnDamaged);
        damageable.onDied.AddListener(OnDied);
    }

    private void OnDisable()
    {
        if (damageable == null) return;
        damageable.onDamaged.RemoveListener(OnDamaged);
        damageable.onDied.RemoveListener(OnDied);
    }

    private void Start()
    {
        if (target == null && autoFindPlayer)
        {
            var player = FindFirstObjectByType<PlayerController2D>(FindObjectsInactive.Exclude);
            if (player != null) SetTarget(player.transform);
            else Debug.LogWarning("[SpriteEnemyController] " + name +
                " 找不到場景中的玩家，將只會原地巡邏。請手動指定 target。");
        }
        else if (target != null)
        {
            SetTarget(target);
        }

        EnterState(SpriteEnemyState.Idle, Mathf.Infinity);
        ApplyFacing();
    }

    /// <summary>指定 / 更換追擊目標（供關卡腳本或生成器在執行時呼叫）。</summary>
    public void SetTarget(Transform newTarget)
    {
        target = newTarget;
        targetDamageable = newTarget != null ? newTarget.GetComponentInParent<Damageable>() : null;
        lastKnownTargetRoot = newTarget != null ? newTarget.root : null;
    }

    private Vector3 attackHitboxBaseLocalPos;

    #endregion

    #region 主迴圈

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        stateTime += dt;

        if (state == SpriteEnemyState.Dead)
        {
            TickDead(dt);
            return;
        }

        attackCooldownTimer = Mathf.Max(0f, attackCooldownTimer - dt);
        UpdateSensors();

        desiredVx = 0f;
        snapVelocity = false;

        switch (state)
        {
            case SpriteEnemyState.Idle: TickIdle(); break;
            case SpriteEnemyState.Patrol: TickPatrol(); break;
            case SpriteEnemyState.Chase: TickChase(); break;
            case SpriteEnemyState.AttackAnticipate: TickAttackAnticipate(); break;
            case SpriteEnemyState.AttackBackstep: TickAttackBackstep(); break;
            case SpriteEnemyState.AttackLunge: TickAttackLunge(); break;
            case SpriteEnemyState.AttackRecover: TickAttackRecover(); break;
            case SpriteEnemyState.Hurt: TickHurt(); break;
        }

        ApplyMovement(dt);
        ApplyFacing();
        UpdateAnimation();
    }

    /// <summary>切換狀態並重置計時；duration 為 Mathf.Infinity 代表由狀態自己決定何時離開。</summary>
    private void EnterState(SpriteEnemyState next, float duration)
    {
        state = next;
        stateTime = 0f;
        phaseDuration = duration;
        animRestart = true;
    }

    /// <summary>目前狀態的預定時間是否已經走完。</summary>
    private bool PhaseFinished => stateTime >= phaseDuration;

    #endregion

    #region 各狀態行為

    private void TickIdle()
    {
        desiredVx = 0f;

        if (TryStartAttack()) return;
        if (TargetInSight(config.detectRange))
        {
            EnterState(SpriteEnemyState.Chase, Mathf.Infinity);
            return;
        }

        // 站定一段時間後轉身繼續巡邏；沒有巡邏範圍的敵人就一直站著
        if (stateTime < config.patrolPauseTime) return;

        if (config.patrolRange > 0.01f)
        {
            Flip();
            EnterState(SpriteEnemyState.Patrol, Mathf.Infinity);
        }
        else
        {
            stateTime = 0f;
        }
    }

    private void TickPatrol()
    {
        if (TryStartAttack()) return;
        if (TargetInSight(config.detectRange))
        {
            EnterState(SpriteEnemyState.Chase, Mathf.Infinity);
            return;
        }

        // 撞牆、走到懸崖邊、或走到巡邏範圍盡頭 → 停下來（Idle 結束時會自動轉身）
        if (BlockedAhead() || ReachedPatrolEdge())
        {
            desiredVx = 0f;
            EnterState(SpriteEnemyState.Idle, Mathf.Infinity);
            return;
        }

        desiredVx = facing * config.patrolSpeed;
    }

    private void TickChase()
    {
        if (!HasLivingTarget() || !TargetInSight(config.loseRange))
        {
            EnterState(SpriteEnemyState.Idle, Mathf.Infinity);
            return;
        }

        FaceTarget();
        if (TryStartAttack()) return;

        float dx = target.position.x - transform.position.x;

        // 已經站在攻擊距離內但還在冷卻 → 停下來等，不要一直往玩家身上擠
        if (Mathf.Abs(dx) <= config.attackRange * 0.9f)
        {
            desiredVx = 0f;
            return;
        }

        desiredVx = BlockedAhead() ? 0f : facing * config.chaseSpeed;
    }

    /// <summary>攻擊第 1 階段：煞停在原地蓄力（讓玩家看得到預備動作）。</summary>
    private void TickAttackAnticipate()
    {
        desiredVx = 0f;
        snapVelocity = true; // 直接歸零 = 真的「停」在原地，不是慢慢煞車

        if (!PhaseFinished) return;
        EnterState(SpriteEnemyState.AttackBackstep, GetPhaseDuration(SpriteEnemyConfigData.ClipAttackBackstep, config.backstepTime));
    }

    /// <summary>攻擊第 2 階段：微微往後位移（像拉弓一樣把力量拉開）。</summary>
    private void TickAttackBackstep()
    {
        float duration = Mathf.Max(phaseDuration, 0.0001f);
        desiredVx = -facing * (config.backstepDistance / duration);
        snapVelocity = true;

        if (!PhaseFinished) return;
        EnterState(SpriteEnemyState.AttackLunge, GetPhaseDuration(SpriteEnemyConfigData.ClipAttackLunge, config.lungeTime));
    }

    /// <summary>攻擊第 3 階段：往前撲擊，判定在指定時間窗內生效。</summary>
    private void TickAttackLunge()
    {
        desiredVx = facing * config.lungeSpeed;
        snapVelocity = true;

        // 判定時間窗：撲出後延遲一點才打開（拳腳要先伸出去），時間到就關閉
        bool shouldBeOpen = stateTime >= config.hitWindowDelay &&
                            stateTime < config.hitWindowDelay + config.hitWindowTime;
        SetHitWindow(shouldBeOpen);

        if (!PhaseFinished) return;

        SetHitWindow(false);
        attackCooldownTimer = config.attackCooldown;
        EnterState(SpriteEnemyState.AttackRecover, GetPhaseDuration(SpriteEnemyConfigData.ClipAttackRecover, config.recoverTime));
    }

    /// <summary>攻擊第 4 階段：收招後搖（玩家的反擊空檔）。</summary>
    private void TickAttackRecover()
    {
        desiredVx = 0f;

        if (!PhaseFinished) return;

        facingLocked = false;
        EnterState(TargetInSight(config.loseRange) ? SpriteEnemyState.Chase : SpriteEnemyState.Idle, Mathf.Infinity);
    }

    private void TickHurt()
    {
        desiredVx = 0f;

        if (!PhaseFinished) return;

        facingLocked = false;
        EnterState(TargetInSight(config.loseRange) ? SpriteEnemyState.Chase : SpriteEnemyState.Idle, Mathf.Infinity);
    }

    private void TickDead(float dt)
    {
        if (config.corpseDestroyDelay < 0f) return;

        corpseTimer += dt;
        if (corpseTimer >= config.corpseDestroyDelay) Destroy(gameObject);
    }

    #endregion

    #region 攻擊流程

    /// <summary>條件成立就進入攻擊（回傳 true 代表這一幀已經切到攻擊狀態）。</summary>
    private bool TryStartAttack()
    {
        if (!CanStartAttack()) return false;

        FaceTarget();
        facingLocked = true; // 撲出去途中不回頭，玩家繞背就能閃掉
        SetHitWindow(false);
        EnterState(SpriteEnemyState.AttackAnticipate,
            GetPhaseDuration(SpriteEnemyConfigData.ClipAttackAnticipate, config.anticipateTime));
        desiredVx = 0f;
        snapVelocity = true;
        return true;
    }

    private bool CanStartAttack()
    {
        if (attackCooldownTimer > 0f) return false;
        if (config.requireGroundedToAttack && !grounded) return false;
        if (!HasLivingTarget()) return false;

        Vector2 delta = target.position - transform.position;
        return Mathf.Abs(delta.x) <= config.attackRange &&
               Mathf.Abs(delta.y) <= config.attackVerticalRange;
    }

    /// <summary>開 / 關撲擊判定（沒有指定判定組件時安全略過）。</summary>
    private void SetHitWindow(bool open)
    {
        if (hitWindowOpen == open) return;
        hitWindowOpen = open;

        if (attackHitbox == null) return;
        if (open) attackHitbox.OpenWindow();
        else attackHitbox.CloseWindow();
    }

    /// <summary>
    /// 取得某個攻擊階段的長度：設定表勾選「時間跟著動畫」且該段序列圖存在時用動畫長度，
    /// 否則用設定表上的秒數。
    /// </summary>
    private float GetPhaseDuration(string clipName, float fallbackSeconds)
    {
        if (!config.attackPhaseTimeFromClip || animator == null) return fallbackSeconds;

        float clipDuration = animator.GetClipDuration(clipName);
        return clipDuration > 0.0001f ? clipDuration : fallbackSeconds;
    }

    #endregion

    #region 受擊 / 死亡

    /// <summary>被打中：中斷目前動作進入硬直（設定表可關閉中斷 = 霸體）。</summary>
    private void OnDamaged(int damage)
    {
        if (state == SpriteEnemyState.Dead) return;
        if (IsAttacking && !config.attackInterruptedByDamage) return;
        if (config.staggerTime <= 0f) return;

        SetHitWindow(false);
        facingLocked = false;
        EnterState(SpriteEnemyState.Hurt, config.staggerTime);
    }

    /// <summary>死亡：關掉判定與行動，播死亡動畫，屍體留在原地（依設定表決定是否清除）。</summary>
    private void OnDied()
    {
        if (state == SpriteEnemyState.Dead) return;

        SetHitWindow(false);
        if (attackHitbox != null) attackHitbox.enabled = false;

        facingLocked = true;
        corpseTimer = 0f;
        EnterState(SpriteEnemyState.Dead, Mathf.Infinity);

        if (body != null)
        {
            body.velocity = new Vector2(0f, body.velocity.y);
            body.drag = config.corpseLinearDrag;
        }

        UpdateAnimation();
    }

    #endregion

    #region 移動 / 面向 / 感測

    private void ApplyMovement(float dt)
    {
        if (body == null) return;

        float vx = snapVelocity
            ? desiredVx
            : Mathf.MoveTowards(body.velocity.x, desiredVx, config.acceleration * dt);

        float vy = Mathf.Max(body.velocity.y, -config.maxFallSpeed);
        body.velocity = new Vector2(vx, vy);
    }

    private void Flip()
    {
        if (facingLocked) return;
        facing = -facing;
    }

    private void FaceTarget()
    {
        if (facingLocked || target == null) return;

        float dx = target.position.x - transform.position.x;
        if (Mathf.Abs(dx) < 0.05f) return; // 幾乎重疊時不要一直左右抖

        facing = dx >= 0f ? 1 : -1;
    }

    /// <summary>把面向套用到序列圖與攻擊判定的位置（判定框要跟著轉到身體前方）。</summary>
    private void ApplyFacing()
    {
        if (animator != null)
            animator.SetFlipX(config.spriteFacesRight ? facing < 0 : facing > 0);

        if (attackHitbox != null)
        {
            var local = attackHitboxBaseLocalPos;
            local.x = Mathf.Abs(local.x) * facing;
            attackHitbox.transform.localPosition = local;
        }
    }

    private void UpdateSensors()
    {
        grounded = CheckGrounded();
        wallAhead = CheckWallAhead();
        groundAhead = CheckGroundAhead();
    }

    private bool CheckGrounded()
    {
        Vector2 origin = groundCheck != null
            ? (Vector2)groundCheck.position
            : new Vector2(BodyCenter.x, BodyBottom + 0.02f);

        return Physics2D.OverlapCircle(origin, groundCheckRadius, groundLayer) != null;
    }

    private bool CheckWallAhead()
    {
        Vector2 origin = new Vector2(BodyCenter.x, BodyBottom + BodyHeight * 0.4f);
        float distance = BodyHalfWidth + config.wallProbeDistance;
        return Physics2D.Raycast(origin, new Vector2(facing, 0f), distance, groundLayer).collider != null;
    }

    private bool CheckGroundAhead()
    {
        Vector2 origin = new Vector2(
            BodyCenter.x + facing * (BodyHalfWidth + config.edgeProbeForward),
            BodyBottom + 0.05f);

        return Physics2D.Raycast(origin, Vector2.down, config.edgeProbeDepth, groundLayer).collider != null;
    }

    /// <summary>前方是否走不過去（牆，或站在地上時前方是懸崖）。</summary>
    private bool BlockedAhead()
    {
        if (wallAhead) return true;
        return config.stopAtEdge && grounded && !groundAhead;
    }

    private bool ReachedPatrolEdge()
    {
        if (config.patrolRange <= 0.01f) return true;
        return (transform.position.x - spawnX) * facing >= config.patrolRange;
    }

    private bool HasLivingTarget()
    {
        if (target == null) return false;
        // 目標換過（例如玩家重生）時重新抓一次生命組件
        if (target.root != lastKnownTargetRoot) SetTarget(target);
        return targetDamageable == null || !targetDamageable.IsDead;
    }

    /// <summary>目標是否在視野內（水平距離用傳入值，垂直與背後判定用設定表）。</summary>
    private bool TargetInSight(float horizontalRange)
    {
        if (!HasLivingTarget()) return false;

        Vector2 delta = target.position - transform.position;
        if (Mathf.Abs(delta.x) > horizontalRange) return false;
        if (Mathf.Abs(delta.y) > config.verticalDetectRange) return false;
        if (config.requireFacingToDetect && Mathf.Abs(delta.x) > 0.1f && Mathf.Sign(delta.x) != facing) return false;

        return true;
    }

    // ---- 身體框（沒有碰撞體時退回以物件原點 = 腳底推算）----
    private Vector2 BodyCenter => bodyCollider != null ? (Vector2)bodyCollider.bounds.center : (Vector2)transform.position + Vector2.up * 0.8f;
    private float BodyBottom => bodyCollider != null ? bodyCollider.bounds.min.y : transform.position.y;
    private float BodyHeight => bodyCollider != null ? bodyCollider.bounds.size.y : 1.6f;
    private float BodyHalfWidth => bodyCollider != null ? bodyCollider.bounds.extents.x : 0.28f;

    #endregion

    #region 動畫

    /// <summary>依狀態播放對應的序列圖；缺少的動畫會自動退回相近的那一段。</summary>
    private void UpdateAnimation()
    {
        if (animator == null) return;

        bool restart = animRestart;
        animRestart = false;

        switch (state)
        {
            case SpriteEnemyState.Idle:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipIdle);
                break;

            case SpriteEnemyState.Patrol:
            case SpriteEnemyState.Chase:
                bool moving = Mathf.Abs(body != null ? body.velocity.x : 0f) > 0.1f;
                if (moving) PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipWalk, SpriteEnemyConfigData.ClipIdle);
                else PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipIdle, SpriteEnemyConfigData.ClipWalk);
                UpdateWalkAnimSpeed();
                break;

            case SpriteEnemyState.AttackAnticipate:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipAttackAnticipate, SpriteEnemyConfigData.ClipIdle);
                break;

            case SpriteEnemyState.AttackBackstep:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipAttackBackstep,
                    SpriteEnemyConfigData.ClipAttackAnticipate, SpriteEnemyConfigData.ClipWalk);
                break;

            case SpriteEnemyState.AttackLunge:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipAttackLunge,
                    SpriteEnemyConfigData.ClipAttackAnticipate, SpriteEnemyConfigData.ClipWalk);
                break;

            case SpriteEnemyState.AttackRecover:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipAttackRecover, SpriteEnemyConfigData.ClipIdle);
                break;

            case SpriteEnemyState.Hurt:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipHurt, SpriteEnemyConfigData.ClipIdle);
                break;

            case SpriteEnemyState.Dead:
                PlayFirstAvailable(restart, SpriteEnemyConfigData.ClipDead,
                    SpriteEnemyConfigData.ClipHurt, SpriteEnemyConfigData.ClipIdle);
                break;
        }
    }

    /// <summary>依序嘗試播放，播出第一個「存在且有序列圖」的動畫；全部都沒有就維持現況。</summary>
    private void PlayFirstAvailable(bool restart, params string[] clipNames)
    {
        if (animator == null || clipNames == null) return;

        foreach (string clipName in clipNames)
        {
            if (!animator.HasPlayableClip(clipName)) continue;

            // 攻擊以外的狀態不吃 speedScale，避免上一段動畫的加速殘留
            if (clipName != SpriteEnemyConfigData.ClipWalk) animator.SetSpeedScale(1f);
            animator.Play(clipName, restart);
            return;
        }
    }

    /// <summary>走路動畫速度跟著實際移動速度變化（走得快腳步就快）。</summary>
    private void UpdateWalkAnimSpeed()
    {
        if (animator == null || body == null) return;
        if (!config.walkAnimFollowsSpeed || animator.CurrentClipName != SpriteEnemyConfigData.ClipWalk)
        {
            return;
        }

        float reference = Mathf.Max(config.patrolSpeed, 0.01f);
        float scale = Mathf.Abs(body.velocity.x) / reference;
        animator.SetSpeedScale(Mathf.Clamp(scale, config.walkAnimSpeedRange.x, config.walkAnimSpeedRange.y));
    }

    #endregion

    #region Gizmo

    private void OnDrawGizmosSelected()
    {
        if (!drawGizmos || config == null) return;

        Vector3 center = Application.isPlaying ? (Vector3)BodyCenter : transform.position + Vector3.up * 0.8f;
        int dir = facing == 0 ? 1 : facing;

        // 偵測 / 脫離 / 攻擊距離（水平範圍以方框表示，高度 = 垂直偵測範圍）
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.5f);
        Gizmos.DrawWireCube(center, new Vector3(config.detectRange * 2f, config.verticalDetectRange * 2f, 0f));

        Gizmos.color = new Color(0.3f, 0.5f, 1f, 0.25f);
        Gizmos.DrawWireCube(center, new Vector3(config.loseRange * 2f, config.verticalDetectRange * 2f, 0f));

        Gizmos.color = new Color(1f, 0.35f, 0.25f, 0.8f);
        Gizmos.DrawWireCube(center, new Vector3(config.attackRange * 2f, config.attackVerticalRange * 2f, 0f));

        // 巡邏範圍
        if (config.patrolRange > 0.01f)
        {
            float baseX = Application.isPlaying ? spawnX : transform.position.x;
            Gizmos.color = new Color(0.5f, 1f, 0.5f, 0.7f);
            Gizmos.DrawLine(new Vector3(baseX - config.patrolRange, transform.position.y, 0f),
                            new Vector3(baseX + config.patrolRange, transform.position.y, 0f));
        }

        // 著地判定
        Gizmos.color = new Color(1f, 0.9f, 0.3f, 0.9f);
        Vector3 groundOrigin = groundCheck != null ? groundCheck.position : transform.position;
        Gizmos.DrawWireSphere(groundOrigin, groundCheckRadius);

        // 前方懸崖 / 牆壁探測
        float halfWidth = Application.isPlaying ? BodyHalfWidth : 0.28f;
        float bottom = Application.isPlaying ? BodyBottom : transform.position.y;
        Vector3 edgeOrigin = new Vector3(center.x + dir * (halfWidth + config.edgeProbeForward), bottom + 0.05f, 0f);
        Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
        Gizmos.DrawLine(edgeOrigin, edgeOrigin + Vector3.down * config.edgeProbeDepth);

        Vector3 wallOrigin = new Vector3(center.x, bottom + (Application.isPlaying ? BodyHeight : 1.6f) * 0.4f, 0f);
        Gizmos.DrawLine(wallOrigin, wallOrigin + Vector3.right * (dir * (halfWidth + config.wallProbeDistance)));
    }

    #endregion
}
