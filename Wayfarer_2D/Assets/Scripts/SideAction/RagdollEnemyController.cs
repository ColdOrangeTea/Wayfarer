using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 布娃娃火柴人敵人的行為控制器：巡邏 → 發現目標 → 追擊 → 進入距離後踢擊，
/// 遇到障礙或目標在高處會跳躍；死亡後放棄所有控制，全身癱軟在地板上。
/// 這隻敵人沒有蹲下動作（設計上只有移動、跳躍、踢擊）。
///
/// 動態設計（主動式布娃娃 Active Ragdoll）：
///   - 全身是用 HingeJoint2D 串起來的剛體，控制器每個物理幀只指定「各部位的目標角度」，
///     由 RagdollBody2D 施加扭力去追那個角度 → 動作永遠帶著慣性、會晃會甩、撞到就被推歪。
///   - 站立不靠腿硬撐，而是骨盆向下打射線量測離地高度後施加「支撐彈簧」（浮空膠囊模型），
///     腿只負責演出走路 → 就算腿被打歪也不會整隻倒下。
///   - 移動是對骨盆施加追速力（不是直接設速度），身體其他部位被關節拖著走 → 拖曳感 / 布娃娃感。
///   - 受擊時全身扭力大幅下降（staggerStiffnessScale）→ 被打得東倒西歪。
///   - 死亡時 RagdollBody2D.GoLimp()：扭力歸零、支撐彈簧關閉 → 只剩重力與關節限制 → 自然癱軟落地。
///
/// 兩種步態（設定表的 gaitMode，AI / 踢擊 / 死亡邏輯完全共用）：
///   - Zombie：大腿正弦擺盪、膝蓋永遠半彎、相位只跟速度比例走 → 腳會滑步的拖行殭屍。
///   - Walk  ：相位由實際位移推進、落腳點用二連桿 IK 反解 → 支撐腳踩住地面、膝蓋會伸直的正常行走。
///
/// 所有參數集中在 RagdollEnemyConfigData（ScriptableObject）。
/// 骨架與引用由 Tools → SideAction → 生成 Ragdoll 敵人 自動建立與綁定。
/// </summary>
public class RagdollEnemyController : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("布娃娃敵人參數設定表（移動 / 平衡 / AI / 踢擊 / 死亡）。")]
    [SerializeField] private RagdollEnemyConfigData config;

    [Header("組件引用")]
    [Tooltip("布娃娃骨架（驅動全身姿勢）。")]
    [SerializeField] private RagdollBody2D body;

    [Tooltip("可受擊組件（訂閱受擊 / 死亡事件）。")]
    [SerializeField] private Damageable damageable;

    [Tooltip("踢擊判定（掛在前側小腿上）。")]
    [SerializeField] private EnemyKickHitbox kickHitbox;

    [Header("追擊目標")]
    [Tooltip("追擊的目標。留空且勾選自動尋找時，會在 Start 找場景中的玩家。")]
    [SerializeField] private Transform target;

    [Tooltip("留空時自動尋找場景中的 PlayerController2D 當作目標。")]
    [SerializeField] private bool autoFindPlayer = true;

    [Header("地面判定")]
    [Tooltip("可站立與可撞到的地形 Layer（站立支撐、著地判定、障礙偵測共用）。")]
    [SerializeField] private LayerMask groundLayer;

    private RagdollEnemyState state = RagdollEnemyState.Idle;

    private bool grounded;             // 是否站在地面上
    private float groundDistance;      // 骨盆離地距離（沒偵測到地面時為無限大）
    private RaycastHit2D groundHit;    // 腳下地面的射線結果（支撐彈簧用）

    private int facing = 1;            // 面向（1 = 右，-1 = 左）
    private float moveDir;             // 這一幀想移動的方向（-1 ~ 1）
    private float walkPhase;           // 走路循環的相位
    private float idlePhase;           // 待機晃動的相位
    private float gaitRideOffset;      // 步態造成的骨盆升降量（正常行走時跨步越開越低）

    private float homeX;               // 出生點（巡邏中心）
    private float patrolDir = 1f;      // 巡邏方向
    private float patrolPauseTimer;    // 巡邏折返後的停頓倒數

    private float jumpCooldownTimer;   // 跳躍冷卻倒數
    private float springDisableTimer;  // 支撐彈簧暫停倒數（起跳後）

    private float kickTimer;           // 踢擊流程計時
    private float kickCooldownTimer;   // 踢擊冷卻倒數
    private bool kickWindowOpened;     // 這次踢擊是否已開過判定
    private float staggerTimer;        // 受擊硬直倒數

    /// <summary>當前行為狀態。</summary>
    public RagdollEnemyState State => state;

    /// <summary>是否已死亡（癱軟中）。</summary>
    public bool IsDead => state == RagdollEnemyState.Dead;

    /// <summary>核心位置（骨盆）。注意：根物件不會移動，位置一律以骨盆為準。</summary>
    public Vector2 CorePosition => body != null && body.Hip != null ? body.Hip.position : (Vector2)transform.position;

    private void Awake()
    {
        // 防禦性檢查：缺少必要引用時給出中文提示並安全停用，不讓 NullReference 直接炸出
        if (config == null)
        {
            Debug.LogWarning("[RagdollEnemyController] " + name + " 缺少參數設定表 (RagdollEnemyConfigData)，控制器已停用。");
            enabled = false;
            return;
        }
        if (body == null) body = GetComponent<RagdollBody2D>();
        if (body == null || body.Hip == null)
        {
            Debug.LogWarning("[RagdollEnemyController] " + name + " 缺少布娃娃骨架 (RagdollBody2D) 或其核心剛體，控制器已停用。");
            enabled = false;
            return;
        }
        if (damageable == null) damageable = GetComponent<Damageable>();
        if (damageable == null)
            Debug.LogWarning("[RagdollEnemyController] " + name + " 找不到 Damageable，敵人將不會受傷也不會死亡癱軟。");
        if (kickHitbox == null)
            Debug.LogWarning("[RagdollEnemyController] " + name + " 缺少踢擊判定 (EnemyKickHitbox)，踢擊將只有動作沒有傷害。");
        if (groundLayer.value == 0)
            Debug.LogWarning("[RagdollEnemyController] " + name + " 的 groundLayer 未設定，站立支撐與著地判定會失效（會一直掉下去）。");

        // 受擊 / 死亡回饋直接在程式碼訂閱（Inspector 的 UnityEvent 仍可另外掛音效特效）
        if (damageable != null)
        {
            damageable.onDamaged.AddListener(OnDamaged);
            damageable.onDied.AddListener(OnDied);
        }
    }

    private void OnDestroy()
    {
        if (damageable != null)
        {
            damageable.onDamaged.RemoveListener(OnDamaged);
            damageable.onDied.RemoveListener(OnDied);
        }
    }

    private void Start()
    {
        homeX = CorePosition.x;

        // 骨盆的直立扭力以設定表為準（骨架 Prefab 上的數值只是預設值），
        // 讓「站得多穩多硬」這件事集中在參數設定表調整。RagdollBody2D 的查表在 Awake 建好，故放在 Start。
        var hipLimb = body.GetLimb(RagdollLimbType.Hip);
        if (hipLimb != null)
        {
            hipLimb.stiffness = config.uprightStiffness;
            hipLimb.damping = config.uprightDamping;
        }

        if (target == null && autoFindPlayer)
        {
            var player = FindFirstObjectByType<PlayerController2D>(FindObjectsInactive.Exclude);
            if (player != null) target = player.transform;
            else Debug.LogWarning("[RagdollEnemyController] " + name + " 找不到場景中的玩家，將只會原地巡邏。請手動指定 target。");
        }
    }

    private void FixedUpdate()
    {
        if (state == RagdollEnemyState.Dead) return;

        float dt = Time.fixedDeltaTime;
        TickTimers(dt);
        UpdateGroundProbe();
        UpdateAI(dt);
        ApplyRideSpring();
        ApplyMovement();
        ClampFallSpeed();
        ApplyTiltGuard();
        UpdatePose(dt);

        // 硬直期間全身軟掉 → 被打得東倒西歪
        float stiffness = config.limbStiffnessScale *
            (state == RagdollEnemyState.Stagger ? config.staggerStiffnessScale : 1f);
        body.FacingSign = facing;
        body.DriveLimbs(stiffness);
    }

    private void TickTimers(float dt)
    {
        jumpCooldownTimer -= dt;
        kickCooldownTimer -= dt;
        springDisableTimer -= dt;
        patrolPauseTimer -= dt;
        idlePhase += dt * config.idleSwaySpeed;
    }

    #region 地面偵測與站立支撐

    /// <summary>從骨盆向下打射線，量測離地高度（支撐彈簧與著地判定共用）。</summary>
    private void UpdateGroundProbe()
    {
        float maxDistance = config.rideHeight + config.rideProbeExtra;
        groundHit = Physics2D.Raycast(body.Hip.position, Vector2.down, maxDistance, groundLayer);

        if (groundHit.collider != null)
        {
            groundDistance = groundHit.distance;
            grounded = groundDistance <= config.rideHeight + config.groundedTolerance;
        }
        else
        {
            groundDistance = float.PositiveInfinity;
            grounded = false;
        }
    }

    /// <summary>
    /// 浮空彈簧：把骨盆撐在離地 rideHeight 的高度（腿只負責演出，不必真的撐住體重）。
    /// 這是主動式布娃娃能「站著走路又不會一碰就倒」的關鍵。
    /// </summary>
    private void ApplyRideSpring()
    {
        if (springDisableTimer > 0f) return;      // 起跳後暫停，否則會被彈簧壓回地面
        if (groundHit.collider == null) return;   // 完全騰空 → 自由落體

        // 目標高度會被步態壓低（正常行走時跨步跨得越開、骨盆越低 → 重心起伏）
        float rideTarget = Mathf.Max(config.rideHeight + gaitRideOffset, 0.1f);
        float offset = groundDistance - rideTarget;                     // 負 = 壓得太低
        float groundVelocityY = groundHit.rigidbody != null ? groundHit.rigidbody.velocity.y : 0f;
        float relativeVelocity = body.Hip.velocity.y - groundVelocityY;

        float force = (-offset * config.rideSpringStrength) - (relativeVelocity * config.rideSpringDamper);
        // 上推可以很強（要撐住全身），往下拉則限制較小（避免快落地時被硬拽下去）
        force = Mathf.Clamp(force, -config.rideSpringStrength * 0.3f, config.rideSpringStrength * 2f);

        body.Hip.AddForce(Vector2.up * force);
    }

    /// <summary>限制最大下落速度（避免高處落下穿透地形）。</summary>
    private void ClampFallSpeed()
    {
        var hip = body.Hip;
        if (hip.velocity.y < -config.maxFallSpeed)
            hip.velocity = new Vector2(hip.velocity.x, -config.maxFallSpeed);
    }

    /// <summary>
    /// 傾倒防護：活著時骨盆傾斜超過上限就額外施加拉回扭力，翻倒太多則直接扳正。
    /// 主動式布娃娃一旦真的躺平就爬不起來，這是保底措施；
    /// maxTiltAngle 設 180 可完全關閉（更自由，但可能倒地不起）。
    /// </summary>
    private void ApplyTiltGuard()
    {
        if (config.maxTiltAngle >= 179f) return;

        var hip = body.Hip;
        float tilt = Mathf.DeltaAngle(0f, hip.rotation);
        float over = Mathf.Abs(tilt) - config.maxTiltAngle;
        if (over <= 0f) return;

        float inertia = Mathf.Max(hip.inertia, 0.0005f);
        hip.AddTorque(-Mathf.Sign(tilt) * over * Mathf.Deg2Rad * config.uprightStiffness * inertia * 2f);

        if (over > 45f) // 已經翻倒 → 直接扳回邊界，避免倒地不起
        {
            hip.rotation = Mathf.Sign(tilt) * (config.maxTiltAngle + 45f);
            hip.angularVelocity *= 0.2f;
        }
    }

    #endregion

    #region 移動 / 跳躍

    /// <summary>對骨盆施加追速力（不是直接設速度），其餘部位被關節拖著走 → 布娃娃的拖曳感。</summary>
    private void ApplyMovement()
    {
        var hip = body.Hip;
        float targetVx = moveDir * config.moveSpeed;
        float velocityError = targetVx - hip.velocity.x;
        float gain = grounded ? config.groundAccelGain : config.airAccelGain;

        float force = Mathf.Clamp(velocityError * gain * Mathf.Max(body.TotalMass, 0.01f),
            -config.maxMoveForce, config.maxMoveForce);
        hip.AddForce(Vector2.right * force);
    }

    /// <summary>起跳：全身一起獲得相同的向上速度（分開施力會把自己扯散）。</summary>
    private void Jump()
    {
        if (!grounded || jumpCooldownTimer > 0f) return;

        body.AddVelocityToAll(Vector2.up * config.jumpSpeed);
        springDisableTimer = config.jumpSpringDisableTime;
        jumpCooldownTimer = config.jumpCooldown;
        grounded = false;
    }

    /// <summary>前方是否有障礙（骨盆高度與腳邊各打一條射線，矮台階也偵測得到）。</summary>
    private bool IsObstacleAhead()
    {
        Vector2 origin = CorePosition;
        Vector2 dir = Vector2.right * facing;
        float distance = config.obstacleProbeDistance;

        if (Physics2D.Raycast(origin, dir, distance, groundLayer).collider != null) return true;
        return Physics2D.Raycast(origin + Vector2.down * (config.rideHeight * 0.6f), dir, distance, groundLayer).collider != null;
    }

    /// <summary>前方是否為懸崖（巡邏時用來折返，追擊時不理會）。</summary>
    private bool IsLedgeAhead()
    {
        Vector2 origin = CorePosition + Vector2.right * (facing * config.obstacleProbeDistance);
        return Physics2D.Raycast(origin, Vector2.down, config.rideHeight + 0.8f, groundLayer).collider == null;
    }

    #endregion

    #region AI 狀態機

    private void UpdateAI(float dt)
    {
        moveDir = 0f;

        switch (state)
        {
            case RagdollEnemyState.Stagger:
                staggerTimer -= dt;
                if (staggerTimer <= 0f) state = RagdollEnemyState.Idle;
                return;

            case RagdollEnemyState.Kick:
                UpdateKick(dt);
                return;
        }

        // ---- 偵測目標 ----
        bool seesTarget = false;
        float dx = 0f, dy = 0f;
        if (target != null)
        {
            Vector2 delta = (Vector2)target.position - CorePosition;
            dx = delta.x;
            dy = delta.y;
            float range = state == RagdollEnemyState.Chase ? config.loseRange : config.detectRange; // 遲滯，避免邊界抖動
            seesTarget = Mathf.Abs(dx) <= range && Mathf.Abs(dy) <= config.verticalDetectRange;
        }

        if (!seesTarget)
        {
            UpdatePatrol();
            return;
        }

        state = RagdollEnemyState.Chase;
        if (Mathf.Abs(dx) > 0.05f) facing = dx > 0f ? 1 : -1;

        // ---- 進入踢擊距離 ----
        if (Mathf.Abs(dx) <= config.kickRange && Mathf.Abs(dy) <= config.kickVerticalRange && kickCooldownTimer <= 0f)
        {
            StartKick();
            return;
        }

        // ---- 追擊移動（已經夠近就不再往前擠）----
        moveDir = Mathf.Abs(dx) > config.kickRange * 0.75f ? facing : 0f;

        // ---- 跳躍：前方有障礙，或目標在高處 ----
        if (grounded && jumpCooldownTimer <= 0f && (IsObstacleAhead() || dy > config.jumpChaseHeight))
            Jump();
    }

    /// <summary>巡邏：在出生點附近來回走動，走到底或遇到懸崖 / 障礙就折返並停頓一下。</summary>
    private void UpdatePatrol()
    {
        if (config.patrolRange <= 0.01f)
        {
            state = RagdollEnemyState.Idle;
            return;
        }

        state = RagdollEnemyState.Patrol;

        if (patrolPauseTimer > 0f)
        {
            moveDir = 0f;
            return;
        }

        float offset = CorePosition.x - homeX;
        if (Mathf.Abs(offset) >= config.patrolRange && Mathf.Sign(offset) == Mathf.Sign(patrolDir))
        {
            patrolDir = -patrolDir;
            patrolPauseTimer = config.patrolPauseTime;
            moveDir = 0f;
            return;
        }

        facing = patrolDir > 0f ? 1 : -1;

        if (grounded && IsLedgeAhead()) // 走到懸崖邊 → 折返（不會自己走下去摔死）
        {
            patrolDir = -patrolDir;
            patrolPauseTimer = config.patrolPauseTime;
            moveDir = 0f;
            return;
        }

        if (grounded && IsObstacleAhead() && jumpCooldownTimer <= 0f) Jump();

        moveDir = patrolDir;
    }

    #endregion

    #region 踢擊

    private void StartKick()
    {
        state = RagdollEnemyState.Kick;
        kickTimer = 0f;
        kickWindowOpened = false;
        kickCooldownTimer = config.kickCooldown + config.kickWindupTime + config.kickStrikeTime + config.kickRecoverTime;
    }

    /// <summary>
    /// 踢擊流程：收腿（預備）→ 踢出（判定生效 + 向前撲）→ 收回。
    /// 姿勢在 UpdatePose 依 kickTimer 計算，這裡只處理判定開關與位移。
    /// </summary>
    private void UpdateKick(float dt)
    {
        kickTimer += dt;

        float windupEnd = config.kickWindupTime;
        float strikeEnd = windupEnd + config.kickStrikeTime;
        float recoverEnd = strikeEnd + config.kickRecoverTime;

        if (kickTimer >= windupEnd && kickTimer < strikeEnd)
        {
            if (!kickWindowOpened)
            {
                kickWindowOpened = true;
                if (kickHitbox != null) kickHitbox.OpenWindow();
                if (config.kickLungeSpeed > 0f && grounded) // 踢出瞬間往前撲一下
                    body.Hip.velocity = new Vector2(facing * config.kickLungeSpeed, body.Hip.velocity.y);
            }
        }
        else if (kickTimer >= strikeEnd)
        {
            if (kickHitbox != null && kickHitbox.IsWindowOpen) kickHitbox.CloseWindow();
        }

        if (kickTimer >= recoverEnd)
        {
            body.ResetStiffnessScales();
            state = RagdollEnemyState.Idle;
        }
    }

    #endregion

    #region 姿勢（把狀態換算成各部位的目標角度）

    /// <summary>
    /// 依狀態計算全身目標角度。角度以「面向右」為基準（面向左由 RagdollBody2D 自動鏡射），
    /// 各部位的 0 度 = 自然垂下 / 直立；正值 = 逆時針（往前擺），負值 = 順時針（往後擺）。
    /// </summary>
    private void UpdatePose(float dt)
    {
        float speedRatio = Mathf.Clamp01(Mathf.Abs(body.Hip.velocity.x) / Mathf.Max(config.moveSpeed, 0.01f));
        float sway = Mathf.Sin(idlePhase) * config.idleSwayAngle;

        if (state == RagdollEnemyState.Stagger)
        {
            // 硬直：目標角度直接歸零，靠極低的扭力倍率讓全身鬆掉
            ClearGaitDrive();
            SetPose(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            return;
        }

        if (state == RagdollEnemyState.Kick)
        {
            ClearGaitDrive();   // 先還原步態加硬的腿，再由踢擊姿勢自己指定倍率
            ApplyKickPose(sway);
            return;
        }

        if (!grounded)
        {
            ClearGaitDrive();
            ApplyAirPose();
            return;
        }

        if (config.gaitMode == RagdollGaitMode.Walk)
        {
            ApplyWalkGaitPose(dt, speedRatio, sway);
            return;
        }

        // ---- 地面（Zombie 步態）：待機 ↔ 拖行走路，依實際速度混合 ----
        walkPhase += config.walkCycleSpeed * speedRatio * dt;

        float p = walkPhase;
        float thighFront = Mathf.Sin(p) * config.walkThighSwing;
        float thighBack = -thighFront;
        // 膝蓋只往後折（負值），擺盪相位比大腿晚 90 度
        float kneeFront = -config.walkKneeBend * (0.5f + 0.5f * Mathf.Sin(p + Mathf.PI * 0.5f));
        float kneeBack = -config.walkKneeBend * (0.5f + 0.5f * Mathf.Sin(p - Mathf.PI * 0.5f));
        // 手臂與腿反向擺動
        float armFront = -Mathf.Sin(p) * config.walkArmSwing;
        float armBack = -armFront;
        float elbowFront = config.walkElbowBend * (0.5f + 0.5f * Mathf.Sin(p));
        float elbowBack = config.walkElbowBend * (0.5f - 0.5f * Mathf.Sin(p));

        float t = speedRatio;
        SetPose(
            hip: -config.leanAngle * t,                            // 移動時上半身往前傾
            torso: Mathf.Lerp(sway * 0.4f, config.leanAngle * 0.35f, t),
            head: Mathf.Lerp(-sway * 0.5f, -config.leanAngle * 0.3f, t),
            armUpperFront: Mathf.Lerp(sway, armFront, t),
            armLowerFront: Mathf.Lerp(config.walkElbowBend * 0.3f, elbowFront, t),
            armUpperBack: Mathf.Lerp(-sway, armBack, t),
            armLowerBack: Mathf.Lerp(config.walkElbowBend * 0.3f, elbowBack, t),
            legUpperFront: Mathf.Lerp(0f, thighFront, t),
            legLowerFront: Mathf.Lerp(-2f, kneeFront, t),
            legUpperBack: Mathf.Lerp(0f, thighBack, t),
            legLowerBack: Mathf.Lerp(-2f, kneeBack, t));
    }

    /// <summary>
    /// 正常行走姿勢（gaitMode = Walk）。與殭屍拖行的差別在三件事：
    ///   1. 相位由「實際走過的距離」推進 —— 支撐相的腳相對骨盆等速後退，等於釘在地面上不打滑。
    ///   2. 落腳點先算好（面向座標系），再用二連桿 IK 反解大腿 / 膝蓋角度 ——
    ///      支撐腿自然伸直撐住體重、擺盪腿抬起跨出，膝蓋不會永遠半彎。
    ///   3. 跨步跨得越開，骨盆壓得越低（重心起伏），腿才構得到最前 / 最後的落腳點。
    /// 停下來時落腳點平滑退回自然站姿（一腳略前、一腳略後）。
    /// </summary>
    private void ApplyWalkGaitPose(float dt, float speedRatio, float sway)
    {
        float half = config.stanceRatio * config.strideLength * 0.5f;   // 支撐相中腳相對髖關節的前後擺幅
        float speed = Mathf.Abs(body.Hip.velocity.x);

        // 相位 = 走過的距離 ÷ 一個週期的距離（這就是腳不會滑步的關鍵）
        walkPhase = Mathf.Repeat(
            walkPhase + Mathf.PI * 2f * (speed / Mathf.Max(config.strideLength, 0.05f)) * dt,
            Mathf.PI * 2f);

        // 髖關節離地高度：優先用射線量到的實際地面，量不到就用站立高度
        float nominalDepth = config.rideHeight - body.HipPivotOffsetY;
        float depth = float.IsPositiveInfinity(groundDistance) ? nominalDepth : groundDistance - body.HipPivotOffsetY;
        depth = Mathf.Clamp(depth, body.LegLength * 0.45f, body.LegLength * config.legExtendRatio);

        // 前後腳相差半個週期
        Vector2 footFront = GetFootTarget(walkPhase, half, depth, speedRatio, 1f);
        Vector2 footBack = GetFootTarget(walkPhase + Mathf.PI, half, depth, speedRatio, -1f);

        float spread = half > 0.001f
            ? Mathf.Clamp01(Mathf.Max(Mathf.Abs(footFront.x), Mathf.Abs(footBack.x)) / half)
            : 0f;
        gaitRideOffset = -config.bodyBobAmount * spread * speedRatio;

        SolveLegIK(footFront, out float thighFront, out float kneeFront);
        SolveLegIK(footBack, out float thighBack, out float kneeBack);

        // 大腿的目標角度是相對骨盆的，扣掉骨盆自己的傾斜，腳才會落在世界空間的正確位置
        float hipTilt = facing * body.Hip.rotation;
        thighFront -= hipTilt;
        thighBack -= hipTilt;

        // 支撐腿加硬（看起來真的在撐體重），擺盪腿維持原本柔軟度
        bool frontInStance = IsInStance(walkPhase);
        float stanceScale = Mathf.Lerp(1f, config.stanceLegStiffnessScale, speedRatio);
        body.SetStiffnessScale(RagdollLimbType.LegUpperFront, frontInStance ? stanceScale : 1f);
        body.SetStiffnessScale(RagdollLimbType.LegLowerFront, frontInStance ? stanceScale : 1f);
        body.SetStiffnessScale(RagdollLimbType.LegUpperBack, frontInStance ? 1f : stanceScale);
        body.SetStiffnessScale(RagdollLimbType.LegLowerBack, frontInStance ? 1f : stanceScale);

        // 手臂與腳反向擺動（前腳往前 → 前手往後），手肘在手往前時彎得多一點
        float swingRatio = half > 0.001f ? Mathf.Clamp(footFront.x / half, -1f, 1f) : 0f;
        float armSwing = swingRatio * config.walkArmSwing * speedRatio;
        float armFront = -armSwing + Mathf.Lerp(sway, 0f, speedRatio);
        float armBack = armSwing + Mathf.Lerp(-sway, 0f, speedRatio);
        float elbowBase = config.walkElbowBend * 0.35f;
        float elbowFront = Mathf.Lerp(elbowBase, config.walkElbowBend * (0.4f + 0.6f * Mathf.Clamp01(-swingRatio)), speedRatio);
        float elbowBack = Mathf.Lerp(elbowBase, config.walkElbowBend * (0.4f + 0.6f * Mathf.Clamp01(swingRatio)), speedRatio);

        SetPose(
            hip: -config.leanAngle * speedRatio,                                   // 骨盆維持直立，只在移動時微微前傾
            torso: Mathf.Lerp(sway * 0.35f, config.walkTorsoAngle, speedRatio),
            head: Mathf.Lerp(-sway * 0.5f, -config.walkTorsoAngle * 0.6f, speedRatio), // 頭保持水平看前方
            armUpperFront: armFront,
            armLowerFront: elbowFront,
            armUpperBack: armBack,
            armLowerBack: elbowBack,
            legUpperFront: thighFront,
            legLowerFront: kneeFront,
            legUpperBack: thighBack,
            legLowerBack: kneeBack);
    }

    /// <summary>
    /// 單腳的落腳點（面向座標系：原點 = 髖關節，x 正 = 面向前方，y 正 = 下方）。
    ///   支撐相：腳釘在地上，相對髖關節等速往後移。
    ///   擺盪相：腳沿正弦弧線抬起、往前跨到下一個落腳點。
    /// speedRatio 會把落腳點混回站立姿勢，所以停下來時雙腳自然收成一前一後。
    /// </summary>
    /// <param name="idleSide">站立時這隻腳往前（1）還是往後（-1）站。</param>
    private Vector2 GetFootTarget(float phase, float half, float depth, float speedRatio, float idleSide)
    {
        float stance = Mathf.Clamp(config.stanceRatio, 0.5f, 0.9f);
        float u = Mathf.Repeat(phase, Mathf.PI * 2f) / (Mathf.PI * 2f);

        float x, lift;
        if (u < stance) // 支撐相
        {
            x = Mathf.Lerp(half, -half, u / stance);
            lift = 0f;
        }
        else            // 擺盪相
        {
            float t = (u - stance) / Mathf.Max(1f - stance, 0.0001f);
            x = Mathf.Lerp(-half, half, t);
            lift = config.stepHeight * Mathf.Sin(t * Mathf.PI);
        }

        float idleX = idleSide * config.idleFootSpacing * 0.5f;
        return new Vector2(
            Mathf.Lerp(idleX, x + config.footForwardBias, speedRatio),
            depth - lift * speedRatio);
    }

    /// <summary>目前相位是否落在支撐相（腳踩在地上）。</summary>
    private bool IsInStance(float phase)
    {
        float u = Mathf.Repeat(phase, Mathf.PI * 2f) / (Mathf.PI * 2f);
        return u < Mathf.Clamp(config.stanceRatio, 0.5f, 0.9f);
    }

    /// <summary>
    /// 二連桿 IK：把落腳點反解成「大腿角度」與「膝蓋彎曲角度」。
    /// 角度定義與 RagdollBody2D 一致 —— 0 度 = 自然垂下，正值 = 往面向前方擺；
    /// 膝蓋只往後折（負值），所以大腿要比「髖 → 腳」連線再往前一點。
    /// 構不到的落腳點會自動縮短到可及範圍（腿不會被拉直到鎖死關節）。
    /// </summary>
    private void SolveLegIK(Vector2 foot, out float thighAngle, out float kneeAngle)
    {
        float thigh = Mathf.Max(body.ThighLength, 0.01f);
        float shin = Mathf.Max(body.ShinLength, 0.01f);
        float maxReach = (thigh + shin) * Mathf.Clamp(config.legExtendRatio, 0.7f, 0.999f);
        float minReach = Mathf.Abs(thigh - shin) + 0.02f;

        float distance = Mathf.Clamp(foot.magnitude, minReach, maxReach);
        float alpha = Mathf.Atan2(foot.x, Mathf.Max(foot.y, 0.01f)) * Mathf.Rad2Deg;  // 髖 → 腳的方向

        float cosThigh = Mathf.Clamp((thigh * thigh + distance * distance - shin * shin) / (2f * thigh * distance), -1f, 1f);
        float cosKnee = Mathf.Clamp((thigh * thigh + shin * shin - distance * distance) / (2f * thigh * shin), -1f, 1f);

        thighAngle = alpha + Mathf.Acos(cosThigh) * Mathf.Rad2Deg;
        kneeAngle = -(180f - Mathf.Acos(cosKnee) * Mathf.Rad2Deg);   // 180 度內角 = 完全打直 = 0
    }

    /// <summary>離開行走狀態時還原步態造成的骨盆升降與腿部加硬（踢擊 / 硬直 / 騰空 / 死亡都會呼叫）。</summary>
    private void ClearGaitDrive()
    {
        gaitRideOffset = 0f;
        if (config.gaitMode != RagdollGaitMode.Walk) return;

        body.SetStiffnessScale(RagdollLimbType.LegUpperFront, 1f);
        body.SetStiffnessScale(RagdollLimbType.LegLowerFront, 1f);
        body.SetStiffnessScale(RagdollLimbType.LegUpperBack, 1f);
        body.SetStiffnessScale(RagdollLimbType.LegLowerBack, 1f);
    }

    /// <summary>空中姿勢：雙腿收起、手臂往後甩（跳躍 / 落下）。</summary>
    private void ApplyAirPose()
    {
        SetPose(
            hip: -config.leanAngle * 0.5f,
            torso: config.leanAngle * 0.3f,
            head: -5f,
            armUpperFront: config.airArmAngle,
            armLowerFront: config.walkElbowBend,
            armUpperBack: config.airArmAngle * 0.6f,
            armLowerBack: config.walkElbowBend * 0.6f,
            legUpperFront: config.airThighAngle,
            legLowerFront: config.airKneeBend,
            legUpperBack: config.airThighAngle * 0.4f,
            legLowerBack: config.airKneeBend * 0.7f);
    }

    /// <summary>
    /// 踢擊姿勢：前腿收腿 → 甩出 → 收回；後腿撐地、手臂往反方向平衡。
    /// 踢出期間把踢擊腿的扭力放大（kickStiffnessScale），踢起來才剛猛有力。
    /// </summary>
    private void ApplyKickPose(float sway)
    {
        float windupEnd = config.kickWindupTime;
        float strikeEnd = windupEnd + config.kickStrikeTime;
        float recoverEnd = strikeEnd + config.kickRecoverTime;

        float thigh, knee, legScale;

        if (kickTimer < windupEnd) // 收腿
        {
            float u = Mathf.Clamp01(kickTimer / Mathf.Max(windupEnd, 0.0001f));
            thigh = Mathf.Lerp(0f, config.kickWindupThighAngle, u);
            knee = Mathf.Lerp(0f, config.kickWindupKneeAngle, u);
            legScale = 1f;
        }
        else if (kickTimer < strikeEnd) // 踢出（加速曲線，最後急停）
        {
            float u = Mathf.Clamp01((kickTimer - windupEnd) / Mathf.Max(config.kickStrikeTime, 0.0001f));
            float eased = 1f - (1f - u) * (1f - u);
            thigh = Mathf.Lerp(config.kickWindupThighAngle, config.kickThighAngle, eased);
            knee = Mathf.Lerp(config.kickWindupKneeAngle, config.kickKneeAngle, eased);
            legScale = config.kickStiffnessScale;
        }
        else // 收回
        {
            float u = Mathf.Clamp01((kickTimer - strikeEnd) / Mathf.Max(config.kickRecoverTime, 0.0001f));
            thigh = Mathf.Lerp(config.kickThighAngle, 0f, u);
            knee = Mathf.Lerp(config.kickKneeAngle, -2f, u);
            legScale = Mathf.Lerp(config.kickStiffnessScale, 1f, u);
        }

        body.SetStiffnessScale(RagdollLimbType.LegUpperFront, legScale);
        body.SetStiffnessScale(RagdollLimbType.LegLowerFront, legScale);

        float phase = Mathf.Clamp01(kickTimer / Mathf.Max(recoverEnd, 0.0001f));
        float counter = Mathf.Sin(phase * Mathf.PI); // 出腿最大時，上半身往後仰得最多

        SetPose(
            hip: config.leanAngle * 0.6f * counter,        // 踢擊時上半身往後仰平衡
            torso: -config.leanAngle * 0.5f * counter,
            head: sway * 0.2f,
            armUpperFront: -55f * counter,
            armLowerFront: 30f * counter,
            armUpperBack: 45f * counter,
            armLowerBack: 25f * counter,
            legUpperFront: thigh,
            legLowerFront: knee,
            legUpperBack: -14f - 10f * counter,           // 後腿撐住
            legLowerBack: -12f);
    }

    /// <summary>一次指定全身部位的目標角度（度，相對父部位）。</summary>
    private void SetPose(float hip, float torso, float head,
        float armUpperFront, float armLowerFront, float armUpperBack, float armLowerBack,
        float legUpperFront, float legLowerFront, float legUpperBack, float legLowerBack)
    {
        body.SetTargetAngle(RagdollLimbType.Hip, hip);
        body.SetTargetAngle(RagdollLimbType.Torso, torso);
        body.SetTargetAngle(RagdollLimbType.Head, head);
        body.SetTargetAngle(RagdollLimbType.ArmUpperFront, armUpperFront);
        body.SetTargetAngle(RagdollLimbType.ArmLowerFront, armLowerFront);
        body.SetTargetAngle(RagdollLimbType.ArmUpperBack, armUpperBack);
        body.SetTargetAngle(RagdollLimbType.ArmLowerBack, armLowerBack);
        body.SetTargetAngle(RagdollLimbType.LegUpperFront, legUpperFront);
        body.SetTargetAngle(RagdollLimbType.LegLowerFront, legLowerFront);
        body.SetTargetAngle(RagdollLimbType.LegUpperBack, legUpperBack);
        body.SetTargetAngle(RagdollLimbType.LegLowerBack, legLowerBack);
    }

    #endregion

    #region 受擊 / 死亡

    /// <summary>受擊：進入硬直（全身扭力大幅下降，被打得東倒西歪），並打斷踢擊。</summary>
    private void OnDamaged(int damage)
    {
        if (state == RagdollEnemyState.Dead) return;

        if (kickHitbox != null) kickHitbox.CloseWindow();
        body.ResetStiffnessScales();

        if (config.staggerTime > 0f)
        {
            state = RagdollEnemyState.Stagger;
            staggerTimer = config.staggerTime;
        }
    }

    /// <summary>
    /// 死亡：全身癱軟落地。關閉所有驅動扭力與支撐彈簧，只留重力與關節限制，
    /// 再沿受擊方向給一點噴飛與隨機翻滾，讓每次倒下的姿勢都不一樣。
    /// </summary>
    private void OnDied()
    {
        if (state == RagdollEnemyState.Dead) return;
        state = RagdollEnemyState.Dead;

        if (kickHitbox != null)
        {
            kickHitbox.CloseWindow();
            kickHitbox.enabled = false;
        }

        body.GoLimp(config.corpseLinearDrag, config.corpseAngularDrag);

        if (config.deathImpulseSpeed > 0f)
        {
            Vector2 dir = damageable != null ? damageable.LastHitDirection : Vector2.zero;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector2.right * facing;
            dir = new Vector2(Mathf.Sign(dir.x), 0.55f).normalized; // 往受擊方向斜上方倒
            body.AddVelocityToAll(dir * config.deathImpulseSpeed);
        }
        body.AddRandomSpin(config.deathSpinSpeed);

        if (config.corpseDestroyDelay >= 0f) Destroy(gameObject, config.corpseDestroyDelay);
    }

    #endregion

    private void OnDrawGizmosSelected()
    {
        Vector3 core = Application.isPlaying ? (Vector3)CorePosition : transform.position + Vector3.up * (config != null ? config.rideHeight : 0.8f);
        if (config == null) return;

        // 站立支撐的目標高度（浮空膠囊模型）
        Gizmos.color = Color.green;
        Gizmos.DrawLine(core, core + Vector3.down * config.rideHeight);
        Gizmos.DrawWireSphere(core + Vector3.down * config.rideHeight, 0.06f);

        // 偵測範圍（水平）與踢擊範圍
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
        Gizmos.DrawWireCube(core, new Vector3(config.detectRange * 2f, config.verticalDetectRange * 2f, 0f));
        Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.8f);
        Gizmos.DrawWireCube(core, new Vector3(config.kickRange * 2f, config.kickVerticalRange * 2f, 0f));

        // 巡邏範圍
        if (config.patrolRange > 0.01f)
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.7f);
            float baseX = Application.isPlaying ? homeX : transform.position.x;
            Vector3 left = new Vector3(baseX - config.patrolRange, core.y, 0f);
            Vector3 right = new Vector3(baseX + config.patrolRange, core.y, 0f);
            Gizmos.DrawLine(left, right);
            Gizmos.DrawWireSphere(left, 0.1f);
            Gizmos.DrawWireSphere(right, 0.1f);
        }
    }
}
