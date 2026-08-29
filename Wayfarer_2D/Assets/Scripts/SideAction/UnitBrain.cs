using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 生物控制器：讀一份生物設定表（UnitDefinition），把上面的狀態機、能力、Boss 階段跑起來。
/// 同一支腳本換一份設定表就是完全不同的生物 —— 走路的士兵、盤旋的鳥、跟隨玩家的 AI 隊友、
/// 多階段的關底，都不需要各寫一支腳本。
///
/// 每個物理幀的流程：
///   感測（著地 / 牆 / 懸崖 / 目標）→ 階段檢查（Boss）→ 執行目前狀態（含能力的三階段）
///   → 檢查轉場條件 → 套用面向與位移 → 播放對應動畫。
///
/// 相依組件皆為序列化欄位（動畫、生命、判定、著地點），可由生物編輯器自動綁定或手動指定；
/// 缺少必要引用時給出中文警告並安全停用，不會丟出 NullReferenceException。
///
/// 對外接口：SetTarget / SetLeader / ForceState / ForceAbility / EnterPhase /
/// UnlockAbilityByCondition，以及 onStateEntered / onAbilityUsed / onPhaseEntered 三個 UnityEvent，
/// 方便關卡腳本、對話系統、音效與特效掛接。
///
/// 無敵處理：實作 IDamageBlocker，所以「無敵狀態」與「受擊後無敵時間」會在 Damageable 扣血前就攔下傷害。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public class UnitBrain : MonoBehaviour, IDamageBlocker
{
    /// <summary>AnimatorController 模式下用來切換動畫狀態的整數參數名稱（值 = 動畫在設定表清單中的索引）。</summary>
    public const string AnimatorClipParameter = "UnitClip";

    [Header("設定表")]
    [Tooltip("生物設定表：狀態機 / 動畫 / 能力 / Boss 階段全部從這裡讀。")]
    [SerializeField] private UnitDefinition definition;

    [Header("組件引用（留空會自動尋找）")]
    [Tooltip("身體剛體。留空時自動抓同物件上的 Rigidbody2D。")]
    [SerializeField] private Rigidbody2D body;

    [Tooltip("身體碰撞體（地形偵測的基準框）。留空時自動抓同物件或子物件上的 Collider2D。")]
    [SerializeField] private Collider2D bodyCollider;

    [Tooltip("2D 序列圖播放器（通常掛在 Visual 子物件上）。動畫方式為序列圖時使用。")]
    [SerializeField] private SpriteSequenceAnimator spriteAnimator;

    [Tooltip("Unity Animator。動畫方式為 AnimatorController 時使用。")]
    [SerializeField] private Animator unityAnimator;

    [Tooltip("狀態動畫綁定器（通常掛在 Visual 子物件上）。動畫方式為「狀態動畫對應表」時使用。")]
    [SerializeField] private UnitStateAnimationBinder stateAnimBinder;

    [Tooltip("生命組件。留空時自動抓同物件上的 Damageable。")]
    [SerializeField] private Damageable damageable;

    [Tooltip("能力的傷害判定（子物件 AttackHitbox）。形狀與傷害由施放中的能力決定。")]
    [SerializeField] private UnitAttackHitbox attackHitbox;

    [Tooltip("著地判定點（通常是腳底的空物件）。留空時以碰撞體底部中心判定。")]
    [SerializeField] private Transform groundCheck;

    [Tooltip("著地判定的圓形半徑。")]
    [Min(0.02f)] [SerializeField] private float groundCheckRadius = 0.14f;

    [Header("目標")]
    [Tooltip("要追擊 / 攻擊的目標。留空且勾選自動尋找時，會依陣營自動找玩家或敵人。")]
    [SerializeField] private Transform target;

    [Tooltip("跟隨的隊長（AI 隊友用）。留空且勾選自動尋找時，會自動找場景中的玩家。")]
    [SerializeField] private Transform leader;

    [Tooltip("留空時自動依陣營尋找目標 / 隊長（敵方找玩家、玩家方找敵人並以玩家為隊長）。")]
    [SerializeField] private bool autoFindTarget = true;

    [Tooltip("自動尋找目標的重新搜尋間隔（秒）。太短會浪費效能，太長會反應遲鈍。")]
    [Min(0.1f)] [SerializeField] private float retargetInterval = 0.5f;

    [Header("地形")]
    [Tooltip("視為地面 / 牆壁的 Layer（通常是 Ground + OneWayPlatform）。")]
    [SerializeField] private LayerMask groundLayer;

    [Header("除錯")]
    [Tooltip("勾選 = 在 Scene 視窗畫出偵測範圍、能力範圍與探測射線。")]
    [SerializeField] private bool drawGizmos = true;

    [Tooltip("勾選 = 每次換狀態 / 出招都在 Console 印一行（調行為時很好用，正式上線請關掉）。")]
    [SerializeField] private bool logStateChanges = false;

    [Header("事件（可掛接音效 / 特效 / 關卡演出）")]
    [Tooltip("進入新狀態時廣播（參數 = 狀態名稱）。")]
    public UnityEvent<string> onStateEntered;

    [Tooltip("開始施放能力時廣播（參數 = 能力名稱）。")]
    public UnityEvent<string> onAbilityUsed;

    [Tooltip("進入新的 Boss 階段時廣播（參數 = 階段名稱）。")]
    public UnityEvent<string> onPhaseEntered;

    // ---- 狀態機 ----
    private UnitStateDefinition currentState;
    private float stateTime;
    private float stateDuration;
    private bool damagedSinceStateEnter;
    private bool animRestart;

    // ---- 能力 ----
    private UnitAbilityDefinition currentAbility;
    private int abilityPhaseIndex;          // 0 = 前搖，1 = 判定，2 = 後搖
    private float abilityPhaseTime;
    private float abilityPhaseDuration;
    private bool abilityFinished;
    private bool hitWindowOpen;
    private int projectilesFired;
    private float projectileTimer;
    private bool payloadFired;              // 召喚 / 增益 / 治療這類一次性效果是否已觸發
    private string lastAbilityName = "";
    private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>();
    private readonly HashSet<string> unlockedAbilities = new HashSet<string>();

    // ---- 階段（Boss）----
    private int phaseIndex = -1;
    private float phaseTime;
    private float battleTime;
    private int abilityUseCountInPhase;
    private int patternCursor;
    private bool phaseChangedFlag;          // 供 PhaseChanged 轉場條件使用（切換後一小段時間內為 true）
    private float phaseChangedTimer;

    // ---- 增益 ----
    private float buffTimer;
    private float buffMoveMultiplier = 1f;
    private float buffDamageMultiplier = 1f;

    // ---- 移動意圖（每幀由狀態 / 能力階段寫入）----
    private float moveVx;
    private bool snapVx;
    private float moveVy;
    private bool snapVy;
    private bool wantJump;
    private float jumpVy;
    private float hopTimer;

    // ---- 其他執行時狀態 ----
    private int facing = 1;
    private bool facingLocked;
    private bool isDead;
    private float corpseTimer;
    private float invincibleTimer;
    private float retargetTimer;
    private float hoverPhase;
    private Vector2 spawnPosition;
    private bool grounded, wallAhead, groundAhead;
    private Damageable targetDamageable;
    private Transform targetRootCache;

    #region 對外屬性 / 接口

    /// <summary>使用中的生物設定表。</summary>
    public UnitDefinition Definition => definition;

    /// <summary>目前的狀態名稱（沒有狀態時為空字串）。</summary>
    public string CurrentStateName => currentState != null ? currentState.stateName : string.Empty;

    /// <summary>目前的 Boss 階段名稱（沒有啟用階段時為空字串）。</summary>
    public string CurrentPhaseName => CurrentPhase != null ? CurrentPhase.phaseName : string.Empty;

    /// <summary>目前正在施放的能力（沒有出招時為 null）。</summary>
    public UnitAbilityDefinition CurrentAbility => currentAbility;

    /// <summary>目前面向（1 = 右，-1 = 左）。</summary>
    public int Facing => facing;

    /// <summary>是否已死亡。</summary>
    public bool IsDead => isDead;

    /// <summary>是否正在施放能力。</summary>
    public bool IsUsingAbility => currentAbility != null;

    /// <summary>目前的 Boss 階段設定（沒有啟用階段時為 null）。</summary>
    public UnitPhaseDefinition CurrentPhase
    {
        get
        {
            if (definition == null || !definition.usePhases || definition.phases == null) return null;
            if (phaseIndex < 0 || phaseIndex >= definition.phases.Count) return null;
            return definition.phases[phaseIndex];
        }
    }

    /// <summary>指定 / 更換攻擊目標（供關卡腳本、生成器、仇恨系統呼叫）。</summary>
    public void SetTarget(Transform newTarget)
    {
        target = newTarget;
        targetRootCache = newTarget != null ? newTarget.root : null;
        targetDamageable = newTarget != null ? newTarget.GetComponentInParent<Damageable>() : null;
    }

    /// <summary>指定 / 更換跟隨的隊長（AI 隊友用）。</summary>
    public void SetLeader(Transform newLeader)
    {
        leader = newLeader;
    }

    /// <summary>強制切換到指定狀態（劇情演出、關卡腳本用）。找不到狀態時給出警告並維持原狀。</summary>
    public void ForceState(string stateName)
    {
        if (definition == null) return;

        var state = definition.FindState(stateName);
        if (state == null)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 找不到狀態「" + stateName + "」，ForceState 已略過。");
            return;
        }
        EnterState(state);
    }

    /// <summary>強制立刻施放指定能力（無視冷卻與距離）。回傳是否成功。</summary>
    public bool ForceAbility(string abilityName)
    {
        if (definition == null) return false;

        var ability = definition.FindAbility(abilityName);
        if (ability == null)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 找不到能力「" + abilityName + "」，ForceAbility 已略過。");
            return false;
        }

        StartAbility(ability);
        return true;
    }

    /// <summary>用條件代號解鎖能力（對應能力設定的「條件解鎖」）。回傳實際解鎖了幾招。</summary>
    public int UnlockAbilityByCondition(string conditionId)
    {
        if (definition == null || definition.abilities == null || string.IsNullOrEmpty(conditionId)) return 0;

        int count = 0;
        foreach (var ability in definition.abilities)
        {
            if (ability == null || !ability.IsConditional) continue;
            if (ability.unlockConditionId != conditionId) continue;
            if (unlockedAbilities.Add(ability.abilityName)) count++;
        }
        return count;
    }

    /// <summary>指定能力目前是否已擁有（啟用，或條件解鎖且已解鎖）。</summary>
    public bool IsAbilityUnlocked(string abilityName)
    {
        var ability = definition != null ? definition.FindAbility(abilityName) : null;
        if (ability == null) return false;
        if (ability.availability == AbilityAvailability.Disabled) return false;
        return ability.InnatelyEnabled || unlockedAbilities.Contains(ability.abilityName);
    }

    /// <summary>手動進入指定索引的 Boss 階段（給觸發條件為「由程式呼叫」的階段使用）。</summary>
    public void EnterPhase(int index)
    {
        if (definition == null || definition.phases == null) return;
        if (index < 0 || index >= definition.phases.Count)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 的階段索引 " + index + " 超出範圍，EnterPhase 已略過。");
            return;
        }
        ApplyPhase(index);
    }

    #endregion

    #region 初始化

    private void Awake()
    {
        if (body == null) body = GetComponent<Rigidbody2D>();
        if (bodyCollider == null) bodyCollider = GetComponent<Collider2D>();
        if (bodyCollider == null) bodyCollider = GetComponentInChildren<Collider2D>();
        if (spriteAnimator == null) spriteAnimator = GetComponentInChildren<SpriteSequenceAnimator>();
        if (unityAnimator == null) unityAnimator = GetComponentInChildren<Animator>();
        if (stateAnimBinder == null) stateAnimBinder = GetComponentInChildren<UnitStateAnimationBinder>();
        if (damageable == null) damageable = GetComponent<Damageable>();
        if (attackHitbox == null) attackHitbox = GetComponentInChildren<UnitAttackHitbox>();

        if (definition == null)
        {
            Debug.LogWarning("[UnitBrain] " + name +
                " 缺少生物設定表 (UnitDefinition)，這隻生物已停用。請在 Inspector 指定 definition 欄位。");
            enabled = false;
            return;
        }

        if (body == null)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 缺少 Rigidbody2D，這隻生物已停用。");
            enabled = false;
            return;
        }

        if (bodyCollider == null)
            Debug.LogWarning("[UnitBrain] " + name +
                " 找不到身體碰撞體，懸崖 / 牆壁偵測會改用物件原點推算，可能不準確。");

        if (groundLayer.value == 0 && definition.locomotion != UnitLocomotionMode.Flyer)
            Debug.LogWarning("[UnitBrain] " + name +
                " 的 groundLayer 未設定，著地與懸崖偵測會失效（會一直被當成浮在空中）。");

        if (attackHitbox != null) attackHitbox.SetOrigin(transform);

        ConfigureBody();
        SetupAnimation();
        ResetRuntimeState();

        spawnPosition = transform.position;
    }

    /// <summary>剛體設定由設定表統一決定，改一份設定表就能整批調整手感。</summary>
    private void ConfigureBody()
    {
        body.freezeRotation = true;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.gravityScale = definition.locomotion == UnitLocomotionMode.Flyer ? 0f : definition.gravityScale;
    }

    /// <summary>把設定表的動畫餵給序列圖播放器（AnimatorController 模式則檢查參數是否存在）。</summary>
    private void SetupAnimation()
    {
        if (definition.animationMode == UnitAnimationMode.StateAnimationSet)
        {
            if (stateAnimBinder == null)
            {
                Debug.LogWarning("[UnitBrain] " + name +
                    " 的動畫方式是「狀態動畫對應表」，但找不到 UnitStateAnimationBinder，生物仍會行動但沒有動畫。");
                return;
            }

            if (definition.stateAnimationSet != null)
                stateAnimBinder.AnimationSet = definition.stateAnimationSet;
            else
                Debug.LogWarning("[UnitBrain] " + name +
                    " 的動畫方式是「狀態動畫對應表」，但設定表沒有指定對應表（stateAnimationSet）。" +
                    "請用 Tools → SideAction → 狀態機動畫編輯器 產生一份並指定進來。");
            return;
        }

        if (definition.animationMode == UnitAnimationMode.SpriteSequence)
        {
            if (spriteAnimator == null)
            {
                Debug.LogWarning("[UnitBrain] " + name +
                    " 找不到 SpriteSequenceAnimator，生物仍會行動但沒有序列圖動畫。");
                return;
            }

            if (definition.animationClips != null && definition.animationClips.Count > 0)
                spriteAnimator.SetClips(definition.animationClips);
            return;
        }

        if (unityAnimator == null || unityAnimator.runtimeAnimatorController == null)
            Debug.LogWarning("[UnitBrain] " + name +
                " 的動畫方式是 AnimatorController，但找不到 Animator 或沒有指定 Controller。" +
                "請用生物編輯器的「動畫」分頁烘焙一份，或改回序列圖模式。");
    }

    /// <summary>把冷卻、解鎖、階段等執行時狀態歸零（Awake 與重生時共用）。</summary>
    private void ResetRuntimeState()
    {
        cooldowns.Clear();
        unlockedAbilities.Clear();

        if (definition.abilities != null)
        {
            foreach (var ability in definition.abilities)
            {
                if (ability == null || string.IsNullOrEmpty(ability.abilityName)) continue;
                cooldowns[ability.abilityName] = ability.initialCooldown;
                if (ability.InnatelyEnabled) unlockedAbilities.Add(ability.abilityName);
            }
        }

        isDead = false;
        corpseTimer = 0f;
        battleTime = 0f;
        phaseIndex = -1;
        abilityUseCountInPhase = 0;
        patternCursor = 0;
        buffTimer = 0f;
        buffMoveMultiplier = 1f;
        buffDamageMultiplier = 1f;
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
        if (definition == null) return;

        AcquireTargets(force: true);

        if (definition.usePhases && definition.phases != null && definition.phases.Count > 0)
            ApplyPhase(0);

        var entry = definition.GetEntryState();
        if (entry == null)
        {
            Debug.LogWarning("[UnitBrain] " + name +
                " 的設定表沒有任何狀態，這隻生物不會有行為。請用生物編輯器補上狀態機。");
            enabled = false;
            return;
        }

        EnterState(entry);
        ApplyFacing();
    }

    #endregion

    #region 主迴圈

    private void FixedUpdate()
    {
        if (definition == null || currentState == null) return;

        float dt = Time.fixedDeltaTime;
        TickTimers(dt);

        if (isDead)
        {
            TickCorpse(dt);
            UpdateAnimation();
            return;
        }

        UpdateSensors();
        AcquireTargets(force: false);
        UpdatePhases();

        moveVx = 0f; snapVx = false;
        moveVy = 0f; snapVy = false;
        wantJump = false;

        stateTime += dt;
        TickCurrentState(dt);

        // 換狀態後立刻用新狀態重算這一幀的移動意圖，避免留下一幀的舊行為
        if (EvaluateTransitions()) TickCurrentState(0f);

        ApplyFacing();
        ApplyMovement(dt);
        UpdateAnimation();
    }

    private void TickTimers(float dt)
    {
        battleTime += dt;
        phaseTime += dt;
        hoverPhase += dt;
        invincibleTimer = Mathf.Max(0f, invincibleTimer - dt);
        hopTimer = Mathf.Max(0f, hopTimer - dt);
        retargetTimer = Mathf.Max(0f, retargetTimer - dt);

        if (phaseChangedTimer > 0f)
        {
            phaseChangedTimer -= dt;
            if (phaseChangedTimer <= 0f) phaseChangedFlag = false;
        }

        if (buffTimer > 0f)
        {
            buffTimer -= dt;
            if (buffTimer <= 0f)
            {
                buffMoveMultiplier = 1f;
                buffDamageMultiplier = 1f;
            }
        }

        if (cooldowns.Count == 0) return;

        // 冷卻倒數（字典不能邊列舉邊改，所以先收集鍵）
        cooldownKeys.Clear();
        foreach (var pair in cooldowns) cooldownKeys.Add(pair.Key);
        foreach (string key in cooldownKeys)
            if (cooldowns[key] > 0f) cooldowns[key] = Mathf.Max(0f, cooldowns[key] - dt);
    }

    private readonly List<string> cooldownKeys = new List<string>();

    /// <summary>執行目前狀態這一幀該做的事（產生移動意圖、推進能力階段）。</summary>
    private void TickCurrentState(float dt)
    {
        if (currentState == null) return;

        if (currentState.behaviour == UnitStateBehaviour.UseAbility)
        {
            TickAbility(dt);
            return;
        }

        TickBehaviour();
    }

    #endregion

    #region 狀態切換

    /// <summary>切換狀態：重置計時、處理面向鎖定，並在需要時開始施放能力。</summary>
    private void EnterState(UnitStateDefinition next)
    {
        if (next == null) return;

        // 離開上一個狀態時先收乾淨（判定框不要留著）
        CloseHitWindow();

        currentState = next;
        stateTime = 0f;
        damagedSinceStateEnter = false;
        animRestart = true;
        currentAbility = null;
        abilityFinished = false;

        facingLocked = next.lockFacing;

        if (next.behaviour == UnitStateBehaviour.UseAbility)
        {
            var ability = SelectAbility(next);
            if (ability != null)
            {
                StartAbility(ability);
                stateDuration = Mathf.Infinity; // 由能力自己決定何時結束
            }
            else
            {
                // 沒有可用的招 → 這個狀態立刻結束，讓轉場把生物帶回追擊 / 待機
                abilityFinished = true;
                stateDuration = 0f;
            }
        }
        else
        {
            stateDuration = next.ResolveDuration(definition.GetClipDuration(next.clipName));
        }

        if (logStateChanges)
            Debug.Log("[UnitBrain] " + name + " 進入狀態「" + next.stateName + "」" +
                      (currentAbility != null ? "（施放：" + currentAbility.abilityName + "）" : ""));

        onStateEntered?.Invoke(next.stateName);
    }

    /// <summary>目前狀態是否已經跑完（出招狀態 = 整套招式收完）。</summary>
    private bool StateFinished
    {
        get
        {
            if (currentState == null) return true;
            if (currentState.behaviour == UnitStateBehaviour.UseAbility) return abilityFinished;
            return stateTime >= stateDuration;
        }
    }

    #endregion

    #region 行為（非出招狀態）

    private void TickBehaviour()
    {
        switch (currentState.behaviour)
        {
            case UnitStateBehaviour.Idle:
            case UnitStateBehaviour.Hurt:
            case UnitStateBehaviour.Intro:
                moveVx = 0f;
                snapVx = currentState.behaviour != UnitStateBehaviour.Idle;
                break;

            case UnitStateBehaviour.Patrol: TickPatrol(); break;
            case UnitStateBehaviour.Chase: TickChase(); break;
            case UnitStateBehaviour.Flee: TickFlee(); break;
            case UnitStateBehaviour.KeepDistance: TickKeepDistance(); break;
            case UnitStateBehaviour.FollowLeader: TickFollowLeader(); break;

            case UnitStateBehaviour.Dead:
                moveVx = 0f;
                break;
        }

        if (currentState.faceTarget) FaceTarget();
    }

    private void TickPatrol()
    {
        // 巡邏範圍 0 = 站在原地不巡邏
        if (definition.patrolRange <= 0.01f)
        {
            moveVx = 0f;
            return;
        }

        // 撞牆、走到懸崖邊、或走到巡邏範圍盡頭 → 轉身
        if (BlockedAhead() || ReachedPatrolEdge()) Flip();

        RequestMove(facing, definition.walkSpeed * currentState.moveSpeedScale);
    }

    private void TickChase()
    {
        if (!HasLivingTarget())
        {
            moveVx = 0f;
            return;
        }

        Vector2 delta = TargetDelta();
        float direction = delta.x >= 0f ? 1f : -1f;

        // 已經站在停止距離內 → 停下來，不要一直往目標身上擠
        if (Mathf.Abs(delta.x) <= definition.chaseStopDistance)
        {
            moveVx = 0f;
            return;
        }

        if (BlockedAhead() && Mathf.Approximately(direction, facing))
        {
            moveVx = 0f;
            return;
        }

        RequestMove(direction, definition.chaseSpeed * currentState.moveSpeedScale);
    }

    private void TickFlee()
    {
        if (!HasLivingTarget())
        {
            moveVx = 0f;
            return;
        }

        Vector2 delta = TargetDelta();
        float direction = delta.x >= 0f ? -1f : 1f; // 背對目標

        if (BlockedAhead() && Mathf.Approximately(direction, facing))
        {
            moveVx = 0f;
            return;
        }

        RequestMove(direction, definition.chaseSpeed * currentState.moveSpeedScale);
    }

    private void TickKeepDistance()
    {
        if (!HasLivingTarget())
        {
            moveVx = 0f;
            return;
        }

        Vector2 delta = TargetDelta();
        float distance = Mathf.Abs(delta.x);
        float preferred = Mathf.Max(definition.preferredDistance, 0.1f);
        float toTarget = delta.x >= 0f ? 1f : -1f;

        // 留一段緩衝區，避免在理想距離上前後抖動
        if (distance < preferred * 0.85f) RequestMove(-toTarget, definition.chaseSpeed * currentState.moveSpeedScale);
        else if (distance > preferred * 1.15f) RequestMove(toTarget, definition.chaseSpeed * currentState.moveSpeedScale);
        else moveVx = 0f;
    }

    private void TickFollowLeader()
    {
        if (leader == null)
        {
            moveVx = 0f;
            return;
        }

        float dx = leader.position.x - transform.position.x;
        if (Mathf.Abs(dx) <= definition.followDistance)
        {
            moveVx = 0f;
            return;
        }

        float direction = dx >= 0f ? 1f : -1f;
        // 跟隊長時允許走下平台（不然隊友很容易卡在邊緣），但仍不會穿牆
        if (wallAhead && Mathf.Approximately(direction, facing))
        {
            moveVx = 0f;
            return;
        }

        RequestMove(direction, definition.chaseSpeed * currentState.moveSpeedScale);

        if (!currentState.faceTarget) facing = direction >= 0f ? 1 : -1;
    }

    /// <summary>寫入這一幀的水平移動意圖（含 Boss 階段與增益的速度倍率、跳躍生物的起跳判斷）。</summary>
    private void RequestMove(float direction, float speed)
    {
        float multiplier = buffMoveMultiplier * (CurrentPhase != null ? CurrentPhase.moveSpeedMultiplier : 1f);
        float wanted = Mathf.Sign(direction) * Mathf.Max(speed, 0f) * multiplier;

        if (definition.locomotion == UnitLocomotionMode.Hopper)
        {
            // 跳躍前進：平常站著不動，時間到才往前跳一次
            if (grounded && hopTimer <= 0f)
            {
                wantJump = true;
                jumpVy = definition.jumpSpeed;
                moveVx = Mathf.Sign(direction) * definition.hopForwardSpeed * multiplier;
                snapVx = true;
                hopTimer = definition.hopInterval;
            }
            return;
        }

        moveVx = wanted;
    }

    #endregion

    #region 能力施放

    /// <summary>依狀態設定挑一招現在能用的能力；挑不到回傳 null。</summary>
    private UnitAbilityDefinition SelectAbility(UnitStateDefinition state)
    {
        if (definition.abilities == null || definition.abilities.Count == 0) return null;

        if (!state.pickAbilityFromPhase)
        {
            var direct = definition.FindAbility(state.abilityName);
            return IsAbilityUsable(direct) ? direct : null;
        }

        candidates.Clear();
        var phase = CurrentPhase;

        if (phase != null && phase.HasAbilityList && phase.patternOrder == UnitPatternOrder.Sequence)
        {
            // 固定招式表：從上次出到的位置往後找第一招能用的
            int count = phase.abilityNames.Count;
            for (int step = 0; step < count; step++)
            {
                int index = (patternCursor + step) % count;
                var ability = definition.FindAbility(phase.abilityNames[index]);
                if (!IsAbilityUsable(ability)) continue;

                patternCursor = (index + 1) % count;
                return ability;
            }
            return null;
        }

        foreach (var ability in definition.abilities)
        {
            if (!IsAbilityUsable(ability)) continue;
            if (phase != null && !phase.AllowsAbility(ability.abilityName)) continue;
            candidates.Add(ability);
        }

        if (candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];

        var order = phase != null ? phase.patternOrder : UnitPatternOrder.RandomNoRepeat;
        if (order == UnitPatternOrder.RandomNoRepeat && !string.IsNullOrEmpty(lastAbilityName))
        {
            // 不連續出同一招（全部候選都是同一招時才允許重複）
            for (int i = candidates.Count - 1; i >= 0; i--)
                if (candidates[i].abilityName == lastAbilityName && candidates.Count > 1)
                    candidates.RemoveAt(i);
        }

        return PickWeighted(candidates);
    }

    private readonly List<UnitAbilityDefinition> candidates = new List<UnitAbilityDefinition>();

    /// <summary>依權重隨機挑一招（權重全為 0 時退回平均隨機）。</summary>
    private static UnitAbilityDefinition PickWeighted(List<UnitAbilityDefinition> list)
    {
        float total = 0f;
        foreach (var ability in list) total += Mathf.Max(ability.weight, 0f);

        if (total <= 0.0001f) return list[Random.Range(0, list.Count)];

        float roll = Random.Range(0f, total);
        foreach (var ability in list)
        {
            roll -= Mathf.Max(ability.weight, 0f);
            if (roll <= 0f) return ability;
        }
        return list[list.Count - 1];
    }

    /// <summary>這一招現在能不能用（已解鎖、冷卻好了、地面 / 距離 / 視線條件都符合）。</summary>
    private bool IsAbilityUsable(UnitAbilityDefinition ability)
    {
        if (ability == null || string.IsNullOrEmpty(ability.abilityName)) return false;
        if (ability.availability == AbilityAvailability.Disabled) return false;
        if (!ability.InnatelyEnabled && !unlockedAbilities.Contains(ability.abilityName)) return false;

        if (cooldowns.TryGetValue(ability.abilityName, out float cd) && cd > 0f) return false;
        if (ability.requireGrounded && !grounded) return false;

        // 自我增益 / 治療不需要目標，隨時可以用
        if (ability.kind == UnitAbilityKind.SelfBuff || ability.kind == UnitAbilityKind.Heal) return true;

        if (!HasLivingTarget()) return false;

        Vector2 delta = TargetDelta();
        if (!ability.InRange(Mathf.Abs(delta.x), Mathf.Abs(delta.y))) return false;
        if (ability.requireLineOfSight && !HasLineOfSight()) return false;

        return true;
    }

    /// <summary>開始施放一招（重置階段、面向、判定與投射物計數）。</summary>
    private void StartAbility(UnitAbilityDefinition ability)
    {
        currentAbility = ability;
        abilityFinished = false;
        abilityPhaseIndex = -1;
        projectilesFired = 0;
        projectileTimer = 0f;
        payloadFired = false;
        lastAbilityName = ability.abilityName;
        abilityUseCountInPhase++;

        if (ability.faceTargetOnStart)
        {
            facingLocked = false;
            FaceTarget();
        }
        facingLocked = ability.lockFacingDuringAbility;

        EnterAbilityPhase(0);

        if (logStateChanges) Debug.Log("[UnitBrain] " + name + " 施放能力「" + ability.abilityName + "」");
        onAbilityUsed?.Invoke(ability.abilityName);
    }

    /// <summary>切到能力的第 index 段（0 前搖 / 1 判定 / 2 後搖）；長度為 0 的階段會自動跳過。</summary>
    private void EnterAbilityPhase(int index)
    {
        if (currentAbility == null) return;

        int guard = 0;
        while (index <= 2 && guard++ < 4)
        {
            var phase = GetAbilityPhase(index);
            float duration = phase != null ? phase.ResolveDuration(definition.GetClipDuration(phase.clipName)) : 0f;

            // 判定段就算長度是 0 也要留住，讓傷害 / 投射物有機會生效
            bool mustKeep = index == 1;
            if (duration <= 0.0001f && !mustKeep)
            {
                index++;
                continue;
            }

            abilityPhaseIndex = index;
            abilityPhaseTime = 0f;
            abilityPhaseDuration = index == 1
                ? Mathf.Max(duration, currentAbility.hitDelay + currentAbility.hitDuration)
                : duration;
            animRestart = true;

            if (index == 1)
            {
                projectilesFired = 0;
                projectileTimer = 0f;
                payloadFired = false;
            }
            return;
        }

        FinishAbility();
    }

    private UnitAbilityPhase GetAbilityPhase(int index)
    {
        if (currentAbility == null) return null;
        switch (index)
        {
            case 0: return currentAbility.windup;
            case 1: return currentAbility.active;
            case 2: return currentAbility.recover;
            default: return null;
        }
    }

    private void TickAbility(float dt)
    {
        if (currentAbility == null)
        {
            moveVx = 0f;
            return;
        }

        abilityPhaseTime += dt;

        var phase = GetAbilityPhase(abilityPhaseIndex);
        ApplyPhaseMove(phase);

        if (abilityPhaseIndex == 1) TickAbilityPayload(dt);

        if (abilityPhaseTime < abilityPhaseDuration) return;

        if (abilityPhaseIndex < 2) EnterAbilityPhase(abilityPhaseIndex + 1);
        else FinishAbility();
    }

    /// <summary>把能力階段的移動意圖寫進這一幀的移動請求。</summary>
    private void ApplyPhaseMove(UnitAbilityPhase phase)
    {
        if (phase == null)
        {
            moveVx = 0f; snapVx = true;
            return;
        }

        float speed = phase.moveSpeed * buffMoveMultiplier;

        switch (phase.move)
        {
            case UnitMoveIntent.Hold:
                moveVx = 0f; snapVx = true;
                if (definition.locomotion == UnitLocomotionMode.Flyer) { moveVy = 0f; snapVy = true; }
                break;

            case UnitMoveIntent.Keep:
                moveVx = body.velocity.x; snapVx = true;
                if (definition.locomotion == UnitLocomotionMode.Flyer) { moveVy = body.velocity.y; snapVy = true; }
                break;

            case UnitMoveIntent.Forward:
                moveVx = facing * speed; snapVx = true;
                break;

            case UnitMoveIntent.Backward:
                moveVx = -facing * speed; snapVx = true;
                break;

            case UnitMoveIntent.TowardTarget:
            case UnitMoveIntent.AwayFromTarget:
            {
                bool away = phase.move == UnitMoveIntent.AwayFromTarget;
                Vector2 delta = HasLivingTarget() ? TargetDelta() : new Vector2(facing, 0f);
                if (delta.sqrMagnitude < 0.0001f) delta = new Vector2(facing, 0f);

                if (definition.locomotion == UnitLocomotionMode.Flyer)
                {
                    Vector2 dir = delta.normalized * (away ? -1f : 1f);
                    moveVx = dir.x * speed; snapVx = true;
                    moveVy = dir.y * speed; snapVy = true;
                }
                else
                {
                    float sign = (delta.x >= 0f ? 1f : -1f) * (away ? -1f : 1f);
                    moveVx = sign * speed; snapVx = true;
                }
                break;
            }

            case UnitMoveIntent.LeapTowardTarget:
                // 只在階段剛開始時給一次初速，之後交給重力做拋物線
                if (abilityPhaseTime <= Time.fixedDeltaTime * 1.5f)
                {
                    Vector2 delta = HasLivingTarget() ? TargetDelta() : new Vector2(facing, 0f);
                    float sign = delta.x >= 0f ? 1f : -1f;
                    moveVx = sign * speed; snapVx = true;
                    wantJump = true;
                    jumpVy = phase.leapUpSpeed;
                }
                break;
        }
    }

    /// <summary>判定階段的實際效果：開判定框、發射投射物、召喚、增益、治療。</summary>
    private void TickAbilityPayload(float dt)
    {
        var ability = currentAbility;
        float start = ability.hitDelay;
        float end = ability.hitDelay + ability.hitDuration;
        bool inWindow = abilityPhaseTime >= start && abilityPhaseTime < end;

        if (ability.dealsDamage)
        {
            if (inWindow && !hitWindowOpen) OpenHitWindow();
            else if (!inWindow && hitWindowOpen) CloseHitWindow();
        }

        if (abilityPhaseTime < start) return;

        switch (ability.kind)
        {
            case UnitAbilityKind.Projectile:
                TickProjectiles(dt);
                break;

            case UnitAbilityKind.Summon:
                if (!payloadFired) { SpawnSummons(); payloadFired = true; }
                break;

            case UnitAbilityKind.SelfBuff:
                if (!payloadFired) { ApplyBuff(); payloadFired = true; }
                break;

            case UnitAbilityKind.Heal:
                if (!payloadFired) { ApplyHeal(); payloadFired = true; }
                break;
        }
    }

    private void OpenHitWindow()
    {
        hitWindowOpen = true;
        if (attackHitbox != null) attackHitbox.Open(currentAbility, facing, DamageMultiplier);
        SpawnEffect(currentAbility);
    }

    private void CloseHitWindow()
    {
        if (!hitWindowOpen) return;
        hitWindowOpen = false;
        if (attackHitbox != null) attackHitbox.Close();
    }

    /// <summary>目前的傷害倍率（Boss 階段 × 增益）。</summary>
    private float DamageMultiplier =>
        buffDamageMultiplier * (CurrentPhase != null ? CurrentPhase.damageMultiplier : 1f);

    /// <summary>收招結束：關判定、開始冷卻、解除面向鎖定。</summary>
    private void FinishAbility()
    {
        CloseHitWindow();

        if (currentAbility != null)
        {
            float multiplier = CurrentPhase != null ? CurrentPhase.cooldownMultiplier : 1f;
            cooldowns[currentAbility.abilityName] = currentAbility.cooldown * multiplier;
        }

        currentAbility = null;
        abilityFinished = true;
        facingLocked = currentState != null && currentState.lockFacing;
    }

    /// <summary>被打斷：立刻關判定並結束這一招（冷卻照算，避免被打斷後無限連發）。</summary>
    private void InterruptAbility()
    {
        if (currentAbility == null) return;
        FinishAbility();
    }

    #endregion

    #region 能力效果

    private void TickProjectiles(float dt)
    {
        var ability = currentAbility;
        if (ability.projectilePrefab == null)
        {
            if (!payloadFired)
            {
                Debug.LogWarning("[UnitBrain] " + name + " 的能力「" + ability.abilityName +
                    "」沒有指定投射物 Prefab，這次發射已略過。");
                payloadFired = true;
            }
            return;
        }

        if (projectilesFired >= ability.projectileCount) return;

        // 間隔 0 = 同一瞬間全部射出；>0 = 連發
        if (projectilesFired > 0 && ability.projectileInterval > 0f)
        {
            projectileTimer += dt;
            if (projectileTimer < ability.projectileInterval) return;
            projectileTimer = 0f;
        }

        do
        {
            FireProjectile(projectilesFired, ability);
            projectilesFired++;
        }
        while (ability.projectileInterval <= 0f && projectilesFired < ability.projectileCount);
    }

    private void FireProjectile(int index, UnitAbilityDefinition ability)
    {
        Vector2 spawnPoint = LocalToWorld(ability.projectileSpawnOffset);

        Vector2 direction = new Vector2(facing, 0f);
        if (ability.aimAtTarget && HasLivingTarget())
        {
            Vector2 delta = (Vector2)TargetCenter() - spawnPoint;
            if (delta.sqrMagnitude > 0.0001f) direction = delta.normalized;
        }

        // 多發散射：以中心線為準左右均分
        if (ability.projectileCount > 1 && ability.projectileSpreadAngle > 0f)
        {
            float step = ability.projectileSpreadAngle / (ability.projectileCount - 1);
            float angle = -ability.projectileSpreadAngle * 0.5f + step * index;
            direction = Quaternion.Euler(0f, 0f, angle) * direction;
        }

        var instance = Instantiate(ability.projectilePrefab, spawnPoint, Quaternion.identity);
        Vector2 velocity = direction * ability.projectileSpeed + Vector2.up * ability.projectileUpSpeed;

        var projectile = instance.GetComponent<Projectile2D>();
        if (projectile != null)
        {
            projectile.Launch(velocity, 0f, bodyCollider);
            return;
        }

        var projectileBody = instance.GetComponent<Rigidbody2D>();
        if (projectileBody != null)
        {
            projectileBody.velocity = velocity;
            var projectileCollider = instance.GetComponent<Collider2D>();
            if (projectileCollider != null && bodyCollider != null)
                Physics2D.IgnoreCollision(projectileCollider, bodyCollider, true);
            return;
        }

        Debug.LogWarning("[UnitBrain] " + name + " 的投射物 Prefab「" + ability.projectilePrefab.name +
            "」沒有 Projectile2D 也沒有 Rigidbody2D，生成後不會移動。");
    }

    private void SpawnSummons()
    {
        var ability = currentAbility;
        if (ability.summonPrefab == null)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 的能力「" + ability.abilityName +
                "」沒有指定召喚 Prefab，這次召喚已略過。");
            return;
        }

        for (int i = 0; i < ability.summonCount; i++)
        {
            // 以召喚位置為中心左右均勻散開
            float offsetX = ability.summonCount > 1
                ? (i - (ability.summonCount - 1) * 0.5f) * ability.summonSpread
                : 0f;

            Vector2 point = LocalToWorld(ability.summonOffset) + new Vector2(offsetX, 0f);
            var summon = Instantiate(ability.summonPrefab, point, Quaternion.identity);

            // 召喚出來的同伴自動繼承目標，不必等它自己搜尋
            var brain = summon.GetComponent<UnitBrain>();
            if (brain != null && target != null) brain.SetTarget(target);
        }
    }

    private void ApplyBuff()
    {
        var ability = currentAbility;
        buffTimer = ability.buffDuration;
        buffMoveMultiplier = ability.buffMoveMultiplier;
        buffDamageMultiplier = ability.buffDamageMultiplier;
        SpawnEffect(ability);
    }

    private void ApplyHeal()
    {
        var ability = currentAbility;
        if (damageable == null)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 沒有 Damageable，治療能力沒有作用。");
            return;
        }

        damageable.Heal(ability.healAmount);
        SpawnEffect(ability);
    }

    private void SpawnEffect(UnitAbilityDefinition ability)
    {
        if (ability == null || ability.effectPrefab == null) return;
        Instantiate(ability.effectPrefab, LocalToWorld(ability.hitboxOffset), Quaternion.identity);
    }

    /// <summary>把「面向前方 X、腳底往上 Y」的相對座標換算成世界座標。</summary>
    private Vector2 LocalToWorld(Vector2 offset)
    {
        return (Vector2)transform.position + new Vector2(offset.x * facing, offset.y);
    }

    #endregion

    #region 轉場

    /// <summary>檢查目前狀態的轉場條件，成立就換狀態。回傳這一幀有沒有換過狀態。</summary>
    private bool EvaluateTransitions()
    {
        bool changed = false;
        int guard = 0;

        while (guard++ < 4)
        {
            if (currentState == null || currentState.transitions == null) break;

            UnitStateDefinition next = null;
            foreach (var transition in currentState.transitions)
            {
                if (transition == null || string.IsNullOrEmpty(transition.targetStateName)) continue;

                bool result = EvaluateCondition(transition);
                if (transition.invert) result = !result;
                if (!result) continue;

                next = definition.FindState(transition.targetStateName);
                if (next != null) break;

                Debug.LogWarning("[UnitBrain] " + name + " 的狀態「" + currentState.stateName +
                    "」有一條轉場指到不存在的狀態「" + transition.targetStateName + "」，已略過。");
            }

            if (next == null) break;

            bool sameState = next == currentState;
            EnterState(next);
            changed = true;
            if (sameState) break; // 自我轉場只重播一次，避免同一幀無限循環
        }

        return changed;
    }

    private bool EvaluateCondition(UnitTransition transition)
    {
        switch (transition.condition)
        {
            case UnitTransitionCondition.Always: return true;
            case UnitTransitionCondition.StateFinished: return StateFinished;
            case UnitTransitionCondition.TimeInState: return stateTime >= transition.value;
            case UnitTransitionCondition.TargetSpotted: return TargetInSight(definition.detectRange);
            case UnitTransitionCondition.TargetLost: return !TargetInSight(definition.loseRange);
            case UnitTransitionCondition.TargetCloserThan:
                return HasLivingTarget() && TargetDistance() < transition.value;
            case UnitTransitionCondition.TargetFartherThan:
                return !HasLivingTarget() || TargetDistance() > transition.value;
            case UnitTransitionCondition.AbilityReady: return IsAnyAbilityReady(transition.abilityName);
            case UnitTransitionCondition.HpBelowPercent: return HpPercent() < transition.value;
            case UnitTransitionCondition.HpAbovePercent: return HpPercent() > transition.value;
            case UnitTransitionCondition.Grounded: return grounded;
            case UnitTransitionCondition.BlockedAhead: return BlockedAhead();
            case UnitTransitionCondition.DamagedSinceEnter: return damagedSinceStateEnter;
            case UnitTransitionCondition.PhaseChanged: return phaseChangedFlag;
            case UnitTransitionCondition.RandomChance:
                // value = 每秒發生機率(%)，換算成這一個物理幀的機率
                return Random.value < Mathf.Clamp01(transition.value * 0.01f) * Time.fixedDeltaTime;
            case UnitTransitionCondition.LeaderFartherThan:
                return leader != null &&
                       Vector2.Distance(transform.position, leader.position) > transition.value;
            default: return false;
        }
    }

    /// <summary>指定能力是否可用；名稱留空 = 任何一招可用即成立。</summary>
    private bool IsAnyAbilityReady(string abilityName)
    {
        if (!string.IsNullOrEmpty(abilityName))
            return IsAbilityUsable(definition.FindAbility(abilityName));

        if (definition.abilities == null) return false;

        var phase = CurrentPhase;
        foreach (var ability in definition.abilities)
        {
            if (!IsAbilityUsable(ability)) continue;
            if (phase != null && !phase.AllowsAbility(ability.abilityName)) continue;
            return true;
        }
        return false;
    }

    #endregion

    #region Boss 階段

    /// <summary>檢查有沒有該切換的階段（由上到下依序檢查，只會往後推進）。</summary>
    private void UpdatePhases()
    {
        if (definition == null || !definition.usePhases) return;
        if (definition.phases == null || definition.phases.Count == 0) return;

        for (int i = phaseIndex + 1; i < definition.phases.Count; i++)
        {
            var phase = definition.phases[i];
            if (phase == null) continue;
            if (!PhaseTriggered(phase)) continue;

            ApplyPhase(i);
            return;
        }
    }

    private bool PhaseTriggered(UnitPhaseDefinition phase)
    {
        switch (phase.trigger)
        {
            case UnitPhaseTrigger.HpBelowPercent: return HpPercent() < phase.triggerValue;
            case UnitPhaseTrigger.TimeElapsed: return battleTime >= phase.triggerValue;
            case UnitPhaseTrigger.AbilityUseCount: return abilityUseCountInPhase >= Mathf.RoundToInt(phase.triggerValue);
            default: return false; // Manual：只由 EnterPhase() 進入
        }
    }

    /// <summary>切換到指定階段：重置招式表游標、回血、生成特效、進入進場演出狀態。</summary>
    private void ApplyPhase(int index)
    {
        phaseIndex = index;
        phaseTime = 0f;
        abilityUseCountInPhase = 0;
        patternCursor = 0;
        phaseChangedFlag = true;
        phaseChangedTimer = 0.5f; // 讓「階段剛切換」條件有半秒的有效期間

        var phase = CurrentPhase;
        if (phase == null) return;

        if (phase.healOnEnter > 0 && damageable != null) damageable.Heal(phase.healOnEnter);

        if (phase.enterEffectPrefab != null)
            Instantiate(phase.enterEffectPrefab, transform.position, Quaternion.identity);

        if (logStateChanges) Debug.Log("[UnitBrain] " + name + " 進入階段「" + phase.phaseName + "」");
        onPhaseEntered?.Invoke(phase.phaseName);

        if (string.IsNullOrEmpty(phase.enterStateName)) return;

        var enterState = definition.FindState(phase.enterStateName);
        if (enterState != null) EnterState(enterState);
        else Debug.LogWarning("[UnitBrain] " + name + " 的階段「" + phase.phaseName +
            "」指定的進場狀態「" + phase.enterStateName + "」不存在，已略過演出。");
    }

    #endregion

    #region 受擊 / 死亡 / 無敵

    /// <summary>無敵狀態與受擊無敵時間都在這裡攔下傷害（由 Damageable 於扣血前呼叫）。</summary>
    public bool TryBlockDamage(int damage, Vector2 hitDirection, out int remainingDamage)
    {
        bool stateInvulnerable = currentState != null && currentState.invulnerable;
        bool phaseInvulnerable = CurrentPhase != null && CurrentPhase.invulnerableWhileEntering &&
                                 currentState != null && currentState.behaviour == UnitStateBehaviour.Intro;

        if (!stateInvulnerable && !phaseInvulnerable && invincibleTimer <= 0f)
        {
            remainingDamage = damage;
            return false;
        }

        remainingDamage = 0;
        return true;
    }

    private void OnDamaged(int damage)
    {
        if (isDead) return;

        damagedSinceStateEnter = true;
        invincibleTimer = definition.hurtInvincibleTime;

        float staggerMultiplier = CurrentPhase != null ? CurrentPhase.staggerMultiplier : 1f;
        float stagger = definition.staggerTime * staggerMultiplier;
        if (stagger <= 0f) return; // 霸體

        // 施放中的招式：能力本身可以設成不被打斷
        if (currentAbility != null)
        {
            if (!definition.damageInterruptsAbility || !currentAbility.interruptible) return;
            InterruptAbility();
        }

        if (string.IsNullOrEmpty(definition.hurtStateName)) return;

        var hurtState = definition.FindState(definition.hurtStateName);
        if (hurtState == null) return;

        EnterState(hurtState);
        // 硬直長度以設定表的秒數為準（狀態自己設定的長度優先，這裡只補上沒設定的情況）
        if (hurtState.durationSource == UnitDurationSource.Infinite) stateDuration = stagger;
    }

    private void OnDied()
    {
        if (isDead) return;

        isDead = true;
        corpseTimer = 0f;
        CloseHitWindow();
        facingLocked = true;

        if (body != null)
        {
            body.velocity = new Vector2(0f, body.velocity.y);
            body.drag = definition.corpseLinearDrag;
            if (definition.locomotion == UnitLocomotionMode.Flyer)
                body.gravityScale = definition.gravityScale > 0f ? definition.gravityScale : 2f; // 飛行生物死了會掉下來
        }

        var deathState = definition.FindState(definition.deathStateName);
        if (deathState != null) EnterState(deathState);
        else animRestart = true;

        UpdateAnimation();
    }

    private void TickCorpse(float dt)
    {
        if (definition.corpseDestroyDelay < 0f) return;

        corpseTimer += dt;
        if (corpseTimer >= definition.corpseDestroyDelay) Destroy(gameObject);
    }

    /// <summary>目前生命百分比（沒有 Damageable 時視為滿血）。</summary>
    private float HpPercent()
    {
        if (damageable == null) return 100f;

        int max = Mathf.Max(damageable.MaxHp, 1);
        return Mathf.Clamp01(damageable.CurrentHp / (float)max) * 100f;
    }

    #endregion

    #region 移動 / 面向

    private void ApplyMovement(float dt)
    {
        if (body == null) return;

        Vector2 velocity = body.velocity;

        switch (definition.locomotion)
        {
            case UnitLocomotionMode.Stationary:
                velocity.x = 0f;
                break;

            case UnitLocomotionMode.Flyer:
                velocity.x = snapVx ? moveVx : Mathf.MoveTowards(velocity.x, moveVx, definition.acceleration * dt);
                velocity.y = snapVy
                    ? moveVy
                    : Mathf.MoveTowards(velocity.y, ComputeHoverVelocity(), definition.flyVerticalSpeed * 4f * dt);
                break;

            case UnitLocomotionMode.Hopper:
                if (wantJump)
                {
                    velocity.x = moveVx;
                    velocity.y = jumpVy;
                }
                else if (snapVx)
                {
                    velocity.x = moveVx; // 能力階段的明確位移指令（衝刺 / 後撤）優先於跳躍節奏
                }
                else if (grounded)
                {
                    velocity.x = Mathf.MoveTowards(velocity.x, 0f, definition.acceleration * dt);
                }
                else
                {
                    velocity.x = Mathf.MoveTowards(velocity.x, moveVx,
                        definition.acceleration * definition.airControl * dt);
                }
                velocity.y = Mathf.Max(velocity.y, -definition.maxFallSpeed);
                break;

            default: // GroundWalker
                float control = grounded ? 1f : Mathf.Max(definition.airControl, 0.01f);
                velocity.x = snapVx
                    ? moveVx
                    : Mathf.MoveTowards(velocity.x, moveVx, definition.acceleration * control * dt);

                if (wantJump) velocity.y = jumpVy;
                velocity.y = Mathf.Max(velocity.y, -definition.maxFallSpeed);
                break;
        }

        body.velocity = velocity;
    }

    /// <summary>飛行生物的自動高度控制：維持在目標上方指定高度並上下浮動。</summary>
    private float ComputeHoverVelocity()
    {
        float baseY = HasLivingTarget() ? TargetCenter().y : spawnPosition.y;
        float wave = definition.hoverAmplitude > 0f
            ? Mathf.Sin(hoverPhase * Mathf.PI * 2f * definition.hoverFrequency) * definition.hoverAmplitude
            : 0f;

        float wantedY = baseY + definition.hoverHeightOffset + wave;
        float diff = wantedY - transform.position.y;

        return Mathf.Clamp(diff * 4f, -definition.flyVerticalSpeed, definition.flyVerticalSpeed);
    }

    private void Flip()
    {
        if (facingLocked) return;
        facing = -facing;
    }

    private void FaceTarget()
    {
        if (facingLocked || !HasLivingTarget()) return;

        float dx = TargetDelta().x;
        if (Mathf.Abs(dx) < 0.08f) return; // 幾乎重疊時不要一直左右抖

        facing = dx >= 0f ? 1 : -1;
    }

    /// <summary>把面向套用到顯示（序列圖翻轉 / Animator 用縮放翻轉）。</summary>
    private void ApplyFacing()
    {
        bool flip = definition.spriteFacesRight ? facing < 0 : facing > 0;

        if (definition.animationMode == UnitAnimationMode.SpriteSequence && spriteAnimator != null)
        {
            spriteAnimator.SetFlipX(flip);
            return;
        }

        if (unityAnimator == null) return;

        var visual = unityAnimator.transform;
        Vector3 scale = visual.localScale;
        float magnitude = Mathf.Abs(scale.x);
        scale.x = flip ? -magnitude : magnitude;
        visual.localScale = scale;
    }

    #endregion

    #region 感測 / 目標

    private void UpdateSensors()
    {
        if (definition.locomotion == UnitLocomotionMode.Flyer)
        {
            grounded = false;
            wallAhead = CheckWallAhead();
            groundAhead = true;
            return;
        }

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
        float distance = BodyHalfWidth + definition.wallProbeDistance;
        return Physics2D.Raycast(origin, new Vector2(facing, 0f), distance, groundLayer).collider != null;
    }

    private bool CheckGroundAhead()
    {
        Vector2 origin = new Vector2(
            BodyCenter.x + facing * (BodyHalfWidth + definition.edgeProbeForward),
            BodyBottom + 0.05f);

        return Physics2D.Raycast(origin, Vector2.down, definition.edgeProbeDepth, groundLayer).collider != null;
    }

    /// <summary>前方是否走不過去（牆，或站在地上時前方是懸崖）。</summary>
    private bool BlockedAhead()
    {
        if (wallAhead) return true;
        if (definition.locomotion == UnitLocomotionMode.Flyer) return false;
        return definition.stopAtEdge && grounded && !groundAhead;
    }

    private bool ReachedPatrolEdge()
    {
        if (definition.patrolRange <= 0.01f) return false;
        return (transform.position.x - spawnPosition.x) * facing >= definition.patrolRange;
    }

    /// <summary>定期重新尋找目標 / 隊長（目標死亡或被銷毀時也會重找）。</summary>
    private void AcquireTargets(bool force)
    {
        if (!autoFindTarget) return;
        if (!force && retargetTimer > 0f) return;
        retargetTimer = retargetInterval;

        if (leader == null && definition.faction == UnitFaction.Player)
        {
            var player = FindFirstObjectByType<PlayerController2D>(FindObjectsInactive.Exclude);
            if (player != null) leader = player.transform;
        }

        if (HasLivingTarget()) return;

        Transform found = FindTargetByTag();
        if (found == null) found = FindTargetByFaction();
        if (found != null) SetTarget(found);
    }

    /// <summary>依設定表的 Tag 篩選尋找最近的目標（Tag 沒有註冊時給警告並改用陣營尋找）。</summary>
    private Transform FindTargetByTag()
    {
        if (string.IsNullOrEmpty(definition.targetTag)) return null;

        GameObject[] tagged;
        try
        {
            tagged = GameObject.FindGameObjectsWithTag(definition.targetTag);
        }
        catch (UnityException)
        {
            Debug.LogWarning("[UnitBrain] " + name + " 的目標 Tag「" + definition.targetTag +
                "」沒有在專案裡註冊，改用陣營自動尋找。");
            return null;
        }

        Transform best = null;
        float bestDistance = float.MaxValue;
        foreach (var candidate in tagged)
        {
            if (candidate == null || candidate.transform.root == transform.root) continue;

            float distance = Vector2.Distance(transform.position, candidate.transform.position);
            if (distance >= bestDistance) continue;

            bestDistance = distance;
            best = candidate.transform;
        }
        return best;
    }

    /// <summary>依陣營尋找目標：敵方找玩家，玩家方（AI 隊友）找最近的敵方生物，中立不主動找。</summary>
    private Transform FindTargetByFaction()
    {
        if (definition.faction == UnitFaction.Neutral) return null;

        if (definition.faction == UnitFaction.Enemy)
        {
            var player = FindFirstObjectByType<PlayerController2D>(FindObjectsInactive.Exclude);
            return player != null ? player.transform : null;
        }

        // 玩家方：找最近、還活著的敵方生物
        var units = FindObjectsByType<UnitBrain>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        Transform best = null;
        float bestDistance = float.MaxValue;

        foreach (var unit in units)
        {
            if (unit == null || unit == this || unit.isDead) continue;
            if (unit.definition == null || unit.definition.faction != UnitFaction.Enemy) continue;

            float distance = Vector2.Distance(transform.position, unit.transform.position);
            if (distance >= bestDistance) continue;

            bestDistance = distance;
            best = unit.transform;
        }
        return best;
    }

    private bool HasLivingTarget()
    {
        if (target == null) return false;

        // 目標換過（例如玩家重生）時重新抓一次生命組件
        if (target.root != targetRootCache) SetTarget(target);
        return targetDamageable == null || !targetDamageable.IsDead;
    }

    /// <summary>目標與自己的向量（以雙方的身體中心計算）。</summary>
    private Vector2 TargetDelta()
    {
        if (target == null) return Vector2.zero;
        return TargetCenter() - BodyCenter;
    }

    private Vector2 TargetCenter()
    {
        if (target == null) return BodyCenter;

        var targetCollider = target.GetComponentInChildren<Collider2D>();
        return targetCollider != null ? (Vector2)targetCollider.bounds.center : (Vector2)target.position;
    }

    private float TargetDistance()
    {
        return TargetDelta().magnitude;
    }

    /// <summary>目標是否在視野內（水平距離用傳入值，垂直 / 面向 / 視線用設定表）。</summary>
    private bool TargetInSight(float horizontalRange)
    {
        if (!HasLivingTarget()) return false;

        Vector2 delta = TargetDelta();
        if (Mathf.Abs(delta.x) > horizontalRange) return false;
        if (Mathf.Abs(delta.y) > definition.verticalDetectRange) return false;
        if (definition.requireFacingToDetect && Mathf.Abs(delta.x) > 0.1f && Mathf.Sign(delta.x) != facing) return false;
        if (definition.requireLineOfSight && !HasLineOfSight()) return false;

        return true;
    }

    /// <summary>自己與目標之間有沒有被地形擋住。</summary>
    private bool HasLineOfSight()
    {
        if (target == null) return false;

        Vector2 from = BodyCenter;
        Vector2 to = TargetCenter();
        return Physics2D.Linecast(from, to, groundLayer).collider == null;
    }

    // ---- 身體框（沒有碰撞體時退回以物件原點 = 腳底推算）----
    private Vector2 BodyCenter => bodyCollider != null
        ? (Vector2)bodyCollider.bounds.center
        : (Vector2)transform.position + Vector2.up * (definition != null ? definition.bodySize.y * 0.5f : 0.8f);

    private float BodyBottom => bodyCollider != null ? bodyCollider.bounds.min.y : transform.position.y;
    private float BodyHeight => bodyCollider != null ? bodyCollider.bounds.size.y
        : (definition != null ? definition.bodySize.y : 1.6f);
    private float BodyHalfWidth => bodyCollider != null ? bodyCollider.bounds.extents.x
        : (definition != null ? definition.bodySize.x * 0.5f : 0.28f);

    #endregion

    #region 動畫

    /// <summary>依目前狀態 / 能力階段播放對應動畫。</summary>
    private void UpdateAnimation()
    {
        // 狀態動畫對應表模式：依「狀態名稱」請 Binder 播放對應 clip（出招時若對應表也收錄了階段動畫名，優先用它）
        if (definition.animationMode == UnitAnimationMode.StateAnimationSet)
        {
            if (stateAnimBinder != null)
            {
                string key = ResolveCurrentStateKey();
                if (!string.IsNullOrEmpty(key)) stateAnimBinder.PlayState(key, animRestart);
            }
            animRestart = false;
            return;
        }

        string clipName = ResolveCurrentClipName();
        if (string.IsNullOrEmpty(clipName)) return;

        bool restart = animRestart;
        animRestart = false;

        if (definition.animationMode == UnitAnimationMode.SpriteSequence)
        {
            if (spriteAnimator == null) return;
            if (!spriteAnimator.HasPlayableClip(clipName)) return;

            spriteAnimator.Play(clipName, restart);
            return;
        }

        if (unityAnimator == null || unityAnimator.runtimeAnimatorController == null) return;

        // AnimatorController 模式：用整數參數切換（生物編輯器烘焙的 Controller 已接好 Any State 轉場）
        if (HasAnimatorParameter(AnimatorClipParameter))
        {
            unityAnimator.SetInteger(AnimatorClipParameter, definition.GetClipIndex(clipName));
            return;
        }

        int hash = Animator.StringToHash(clipName);
        if (unityAnimator.HasState(0, hash)) unityAnimator.Play(hash, 0, restart ? 0f : float.NegativeInfinity);
    }

    /// <summary>現在該播哪段動畫：出招時用能力階段的動畫，否則用狀態的動畫。</summary>
    private string ResolveCurrentClipName()
    {
        if (currentAbility != null)
        {
            var phase = GetAbilityPhase(abilityPhaseIndex);
            if (phase != null && !string.IsNullOrEmpty(phase.clipName)) return phase.clipName;
        }

        return currentState != null ? currentState.clipName : string.Empty;
    }

    /// <summary>
    /// 狀態動畫對應表模式下該播哪一筆：出招時若對應表收錄了能力階段的動畫名就用它（做出前搖 / 判定 / 後搖的分段外觀），
    /// 否則用目前狀態的名稱。
    /// </summary>
    private string ResolveCurrentStateKey()
    {
        var set = definition.stateAnimationSet;

        if (currentAbility != null && set != null)
        {
            var phase = GetAbilityPhase(abilityPhaseIndex);
            if (phase != null && !string.IsNullOrEmpty(phase.clipName) && set.FindEntry(phase.clipName) != null)
                return phase.clipName;
        }

        return currentState != null ? currentState.stateName : string.Empty;
    }

    private bool HasAnimatorParameter(string parameterName)
    {
        if (unityAnimator == null) return false;

        foreach (var parameter in unityAnimator.parameters)
            if (parameter.name == parameterName) return true;

        return false;
    }

    #endregion

    #region Gizmo

    private void OnDrawGizmosSelected()
    {
        if (!drawGizmos || definition == null) return;

        Vector3 center = Application.isPlaying
            ? (Vector3)BodyCenter
            : transform.position + Vector3.up * definition.bodySize.y * 0.5f;
        int direction = facing == 0 ? 1 : facing;

        // 偵測 / 脫離範圍（水平以方框表示，高度 = 垂直偵測範圍）
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.5f);
        Gizmos.DrawWireCube(center, new Vector3(definition.detectRange * 2f, definition.verticalDetectRange * 2f, 0f));

        Gizmos.color = new Color(0.3f, 0.5f, 1f, 0.25f);
        Gizmos.DrawWireCube(center, new Vector3(definition.loseRange * 2f, definition.verticalDetectRange * 2f, 0f));

        // 巡邏範圍
        if (definition.patrolRange > 0.01f)
        {
            float baseX = Application.isPlaying ? spawnPosition.x : transform.position.x;
            Gizmos.color = new Color(0.5f, 1f, 0.5f, 0.7f);
            Gizmos.DrawLine(new Vector3(baseX - definition.patrolRange, transform.position.y, 0f),
                            new Vector3(baseX + definition.patrolRange, transform.position.y, 0f));
        }

        // 每一招的使用距離與判定框
        if (definition.abilities != null)
        {
            foreach (var ability in definition.abilities)
            {
                if (ability == null || ability.availability == AbilityAvailability.Disabled) continue;

                Gizmos.color = new Color(1f, 0.55f, 0.2f, 0.45f);
                Gizmos.DrawWireCube(center,
                    new Vector3(ability.maxRange * 2f, ability.verticalRange * 2f, 0f));

                if (!ability.dealsDamage) continue;

                Gizmos.color = new Color(1f, 0.3f, 0.25f, 0.6f);
                Vector3 hitCenter = transform.position +
                    new Vector3(ability.hitboxOffset.x * direction, ability.hitboxOffset.y, 0f);

                if (ability.hitboxShape == UnitHitboxShape.Circle)
                    Gizmos.DrawWireSphere(hitCenter, ability.hitboxSize.x);
                else
                    Gizmos.DrawWireCube(hitCenter, new Vector3(ability.hitboxSize.x, ability.hitboxSize.y, 0f));
            }
        }

        // 著地判定與前方探測
        Gizmos.color = new Color(1f, 0.9f, 0.3f, 0.9f);
        Vector3 groundOrigin = groundCheck != null ? groundCheck.position : transform.position;
        Gizmos.DrawWireSphere(groundOrigin, groundCheckRadius);

        float halfWidth = Application.isPlaying ? BodyHalfWidth : definition.bodySize.x * 0.5f;
        float bottom = Application.isPlaying ? BodyBottom : transform.position.y;

        Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
        Vector3 edgeOrigin = new Vector3(center.x + direction * (halfWidth + definition.edgeProbeForward),
            bottom + 0.05f, 0f);
        Gizmos.DrawLine(edgeOrigin, edgeOrigin + Vector3.down * definition.edgeProbeDepth);

        Vector3 wallOrigin = new Vector3(center.x, bottom + definition.bodySize.y * 0.4f, 0f);
        Gizmos.DrawLine(wallOrigin, wallOrigin + Vector3.right * (direction * (halfWidth + definition.wallProbeDistance)));
    }

    #endregion
}
