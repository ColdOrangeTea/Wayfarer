using Assets.Scripts.SideAction;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 玩家格檔（Block）：按住格檔鍵（預設 I / V）進入防禦姿態，
/// 在「防禦方向前方 blockArcAngle 度」的扇形範圍內（預設 180 度 = 半圓）攔下攻擊。
///
/// 防禦方向（可轉動）：
///   以角色為中心，跟著當下按住的方向鍵轉 —— 同時按兩個鍵（如 ↑ + →）會取斜向 45 度，
///   沒按方向鍵時回到角色面向。轉動速度由 blockAimTurnSpeed 控制（0 = 瞬間對準）。
///
/// 判定方式（角度制）：
///   受擊時由受擊方向反推攻擊來源在哪一側 —— 來源落在防禦方向的扇形內 → 格檔成功；
///   背後 / 死角來的攻擊擋不住，照常受傷。扇形角度與半徑可在參數設定表調整，選取物件時有 Gizmo 預覽。
///
/// 格檔成功的結果（「受到攻擊時會被彈起」）：
///   - 不扣血（blockDamageMultiplier 可設定仍吃部分傷害）。
///   - 沿攻擊來向的反方向「斜上方彈飛」，速度隨力道放大：
///     取「傷害值換算的彈力」與「攻擊者當下實際推力 × blockBounceReflectMultiplier」的較大者，
///     並夾在 blockBounceMaxSpeed 以內 → 打得越重彈得越遠。
///   - 彈飛後 blockBounceControlLockTime 秒內交還給物理（PlayerController2D 不覆寫水平速度）：
///     角色隨力道自由反彈、自然落地，之後恢復操作。
///   - 被彈開的瞬間格檔會被打斷，要放開重按才會再擋（避免貼著敵人無限彈飛）。
///
/// 接線方式：
///   - 實作 IDamageBlocker，由同物件上的 Damageable 在扣血前自動呼叫（不需手動綁定）。
///   - 不走傷害流程的來源（陷阱、純擊退攻擊）可直接呼叫 TryBlockFrom(來源座標, 傷害)。
///   - PlayerController2D 讀取 IsBlocking：格檔中移動變慢（blockMoveSpeedMultiplier）且不能衝刺。
///
/// 參數集中在 PlayerConfigData 的「格檔」區塊。
/// </summary>
public class PlayerBlock : MonoBehaviour, IDamageBlocker
{
    [Header("參數設定")]
    [Tooltip("玩家參數設定表（格檔角度 / 彈飛力道 / 按鍵）。留空時會向控制器借用。")]
    [SerializeField] private PlayerConfigData config;

    [Header("組件引用")]
    [Tooltip("玩家控制器（讀取面向、套用彈飛與操作鎖定）。留空時自動抓同物件上的組件。")]
    [SerializeField] private PlayerController2D controller;

    [Tooltip("能力開關管理器（決定本角色是否能格擋）。留空時自動抓同物件上的 PlayerAbilities；沒有掛則視為可用。")]
    [SerializeField] private PlayerAbilities abilities;

    [Tooltip("格檔判定扇形的中心點（通常是角色身體中心）。留空時以自身位置為中心。")]
    [SerializeField] private Transform arcCenter;

    [Tooltip("格檔中顯示的視覺（護盾 / 防禦特效）。平時隱藏，格檔期間開啟並繞著角色轉到防禦方向；可留空。")]
    [SerializeField] private SpriteRenderer blockVisual;

    [Header("事件（可掛接音效 / 特效 / 震動）")]
    [Tooltip("格檔成功時廣播（參數 = 擋下的原始傷害值）。")]
    public UnityEvent<int> onBlockSuccess;

    private Rigidbody2D rb;

    private bool isBlocking;          // 是否正在格檔（按住格檔鍵且不在被彈飛的硬直中）
    private float bounceLockTimer;    // 被彈開後的硬直倒數（這段時間不能格檔）

    private Vector2 aimDirection = Vector2.right; // 當前防禦方向（世界座標的單位向量）
    private float visualDistance = 0.6f;          // 護盾片離角色中心的距離（Awake 由其初始位置擷取）

    private bool bouncePending;       // 有一次格檔彈飛待套用（延到 FixedUpdate，蓋過攻擊者的擊退）
    private Vector2 pendingHitDirection; // 待套用彈飛的受擊方向（攻擊者 → 玩家）
    private int pendingDamage;        // 待套用彈飛的原始傷害值（力道換算用）

    /// <summary>是否正在格檔（供控制器 / 動畫讀取）。</summary>
    public bool IsBlocking => isBlocking;

    /// <summary>是否處於被彈開的硬直中（格檔暫時失效）。</summary>
    public bool IsBounceLocked => bounceLockTimer > 0f;

    /// <summary>當前防禦方向（世界座標單位向量；扇形以此為中心往兩側展開）。供動畫 / 特效讀取。</summary>
    public Vector2 AimDirection => aimDirection;

    /// <summary>格檔成功並彈飛時觸發（參數 = 實際套用的彈飛速度）。供動畫 / 特效 / 音效接收。</summary>
    public event System.Action<Vector2> OnBlockBounced;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        if (controller == null) controller = GetComponent<PlayerController2D>();
        if (abilities == null) abilities = GetComponent<PlayerAbilities>();     // 未指定時自動抓（沒掛則能力全開）
        if (config == null && controller != null) config = controller.Config; // 後備：向控制器借設定表

        // 防禦性檢查：缺少必要引用時給出中文提示並安全停用，不讓 NullReference 直接炸出
        if (config == null)
        {
            Debug.LogWarning("[PlayerBlock] " + name + " 缺少玩家參數設定表 (PlayerConfigData)，格檔已停用。");
            enabled = false;
            return;
        }
        if (controller == null)
            Debug.LogWarning("[PlayerBlock] " + name + " 找不到 PlayerController2D，格檔仍可判定，但面向與操作鎖定會不準確。");
        if (rb == null)
            Debug.LogWarning("[PlayerBlock] " + name + " 缺少 Rigidbody2D，格檔成功時不會被彈開。");
        if (GetComponentInParent<Damageable>() == null)
            Debug.LogWarning("[PlayerBlock] " + name + " 找不到 Damageable，敵人的攻擊不會走傷害流程，" +
                "格檔將攔不到任何攻擊。請在玩家身上掛一個 Damageable（可勾選無敵），或由攻擊方改呼叫 TryBlockFrom()。");

        aimDirection = FacingDirection;
        if (blockVisual != null)
        {
            // 護盾片的擺放距離沿用它在 Prefab 上的初始位置（之後繞著角色轉到防禦方向）
            float distance = blockVisual.transform.localPosition.magnitude;
            if (distance > 0.01f) visualDistance = distance;
            blockVisual.enabled = false;
        }
    }

    private void OnDisable()
    {
        // 中途被停用（暫停 / 過場 / 死亡）→ 收掉防禦姿態與待套用的彈飛，避免恢復時殘留狀態
        isBlocking = false;
        bouncePending = false;
        if (blockVisual != null) blockVisual.enabled = false;
    }

    private void Update()
    {
        if (config == null) return;

        bool held = Input.GetKey(config.blockKey) || Input.GetKey(config.blockKeyAlt);
        // 衝刺中與被彈開的硬直中不能格檔（衝刺是主動位移、被彈開時正在自由飛行）；停用格擋能力時也不能格檔
        bool canBlock = bounceLockTimer <= 0f && (controller == null || !controller.IsDashing) &&
            (abilities == null || abilities.Has(PlayerAbility.Block));

        isBlocking = held && canBlock;
        UpdateAim();
        UpdateVisual();
    }

    /// <summary>
    /// 更新防禦方向：以角色為中心跟著當下按住的方向鍵轉（同時按兩個鍵 = 斜向），
    /// 沒按方向鍵時回到角色面向。格檔中依 blockAimTurnSpeed 平滑轉動，未格檔時直接對準（重新舉盾不會有轉動延遲）。
    /// </summary>
    private void UpdateAim()
    {
        Vector2 input = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        Vector2 target = input.sqrMagnitude > 0.01f ? input.normalized : FacingDirection;

        if (!isBlocking || config.blockAimTurnSpeed <= 0f)
        {
            aimDirection = target;
            return;
        }

        float maxRadians = config.blockAimTurnSpeed * Mathf.Deg2Rad * Time.deltaTime;
        aimDirection = ((Vector2)Vector3.RotateTowards(aimDirection, target, maxRadians, 0f)).normalized;
    }

    /// <summary>護盾片的開關與擺位：格檔中繞著角色轉到防禦方向並跟著轉向。</summary>
    private void UpdateVisual()
    {
        if (blockVisual == null) return;

        if (blockVisual.enabled != isBlocking) blockVisual.enabled = isBlocking;
        if (!isBlocking) return;

        // 面向左時根物件的 X 縮放為負（鏡射），換算成區域座標才會擺在正確的世界方向
        float mirror = transform.lossyScale.x >= 0f ? 1f : -1f;
        Vector2 localAim = new Vector2(aimDirection.x * mirror, aimDirection.y);

        var t = blockVisual.transform;
        t.localPosition = (Vector3)(localAim * visualDistance);
        t.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(localAim.y, localAim.x) * Mathf.Rad2Deg);
    }

    /// <summary>角色面向的單位向量（沒有控制器時預設朝右）。</summary>
    private Vector2 FacingDirection => new Vector2(controller != null ? controller.FacingSign : 1, 0f);

    private void FixedUpdate()
    {
        if (bounceLockTimer > 0f) bounceLockTimer -= Time.fixedDeltaTime;

        // 彈飛延到物理幀才套用：確保蓋過攻擊者在同一次受擊中施加的擊退速度
        if (bouncePending) ApplyBounce();
    }

    #region 格檔判定

    /// <summary>
    /// IDamageBlocker：由 Damageable 在扣血前呼叫。
    /// 正在格檔且攻擊來自面向前方的扇形內 → 攔下並排入彈飛。
    /// </summary>
    public bool TryBlockDamage(int damage, Vector2 hitDirection, out int remainingDamage)
    {
        remainingDamage = damage;
        if (!isBlocking || config == null) return false;
        if (!IsDirectionBlockable(hitDirection)) return false; // 背後 / 死角來的攻擊擋不住

        remainingDamage = Mathf.FloorToInt(damage * config.blockDamageMultiplier);
        AcceptBlock(hitDirection, damage);
        return true;
    }

    /// <summary>
    /// 依「攻擊來源座標」判定格檔（給不走 Damageable 傷害流程的來源使用：陷阱、純擊退攻擊…）。
    /// 來源必須在面向前方的扇形內、且距離不超過 blockArcRadius。
    /// </summary>
    /// <param name="attackerPosition">攻擊來源的世界座標。</param>
    /// <param name="damage">攻擊的傷害值（僅用來換算彈飛力道，不會扣血）。</param>
    /// <returns>true = 已格檔（並排入彈飛）。</returns>
    public bool TryBlockFrom(Vector2 attackerPosition, int damage = 0)
    {
        if (!isBlocking || config == null) return false;

        Vector2 toPlayer = (Vector2)ArcCenter - attackerPosition;      // 攻擊者 → 玩家
        if (toPlayer.magnitude > config.blockArcRadius) return false;  // 超出格檔範圍
        if (!IsDirectionBlockable(toPlayer)) return false;

        AcceptBlock(toPlayer, damage);
        return true;
    }

    /// <summary>受擊方向是否落在當前防禦方向的格檔扇形內（方向不明時保守視為擋得住）。</summary>
    public bool IsDirectionBlockable(Vector2 hitDirection)
    {
        if (config == null) return false;
        if (hitDirection.sqrMagnitude < 0.0001f) return true; // 方向不明 → 視為正面

        Vector2 toAttacker = -hitDirection.normalized;        // 玩家 → 攻擊者
        Vector2 aim = aimDirection.sqrMagnitude > 0.0001f ? aimDirection : FacingDirection;
        return Vector2.Angle(aim, toAttacker) <= config.blockArcAngle * 0.5f + 0.01f;
    }

    /// <summary>格檔成立：立刻打斷防禦姿態、排入彈飛，並廣播事件。</summary>
    private void AcceptBlock(Vector2 hitDirection, int damage)
    {
        bouncePending = true;
        pendingHitDirection = hitDirection;
        pendingDamage = Mathf.Max(damage, 0);

        // 擋下的瞬間就失去防禦（接著會被彈開），避免貼著敵人連續無限彈飛
        bounceLockTimer = Mathf.Max(config.blockBounceControlLockTime, Time.fixedDeltaTime);
        isBlocking = false;
        if (blockVisual != null) blockVisual.enabled = false;

        onBlockSuccess?.Invoke(damage);
    }

    #endregion

    #region 彈飛（隨力道自由反彈）

    /// <summary>
    /// 套用格檔彈飛：沿攻擊來向的反方向斜上方彈出，速度隨力道放大，
    /// 之後短暫交還給物理（不覆寫水平速度）→ 角色自由反彈、自然落地。
    /// </summary>
    private void ApplyBounce()
    {
        bouncePending = false;

        // 水平方向：順著攻擊來向被推開（沒有水平分量時往面向的反方向彈）
        float horizontal = Mathf.Abs(pendingHitDirection.x) > 0.01f
            ? Mathf.Sign(pendingHitDirection.x)
            : -(controller != null ? controller.FacingSign : 1);

        // 力道：傷害值換算的基礎彈力，與「攻擊者這一步實際推了多少」取較大者 → 打得越重彈得越遠。
        // 實際推力只取「沿攻擊來向」的速度分量，玩家自己的移動 / 反方向速度不會灌水。
        float incomingSpeed = 0f;
        if (rb != null && pendingHitDirection.sqrMagnitude > 0.0001f)
            incomingSpeed = Mathf.Max(Vector2.Dot(rb.velocity, pendingHitDirection.normalized), 0f);

        float force = config.blockBounceSpeed + pendingDamage * config.blockBouncePerDamage;
        force = Mathf.Max(force, incomingSpeed * config.blockBounceReflectMultiplier);
        force = Mathf.Min(force, config.blockBounceMaxSpeed);

        Vector2 velocity = new Vector2(horizontal, config.blockBounceUpRatio).normalized * force;

        if (controller != null) controller.ApplyExternalKnockback(velocity, config.blockBounceControlLockTime);
        else if (rb != null) rb.velocity = velocity;

        OnBlockBounced?.Invoke(velocity);
    }

    #endregion

    /// <summary>格檔扇形的中心點（未指定 arcCenter 時以自身位置為中心）。</summary>
    private Vector3 ArcCenter => arcCenter != null ? arcCenter.position : transform.position;

    private void OnDrawGizmosSelected()
    {
        // 編輯器中設定表可能還沒綁定，改向控制器借（只讀，不寫回序列化欄位）
        var pc = controller != null ? controller : GetComponent<PlayerController2D>();
        var cfg = config != null ? config : (pc != null ? pc.Config : null);
        if (cfg == null) return;

        // 防禦方向：執行中用當前瞄準方向（會隨方向鍵轉動），編輯器中依根物件的 X 縮放取面向
        Vector2 aim = Application.isPlaying
            ? (aimDirection.sqrMagnitude > 0.0001f ? aimDirection : Vector2.right)
            : new Vector2(transform.lossyScale.x >= 0f ? 1f : -1f, 0f);

        Vector3 center = ArcCenter;
        float radius = cfg.blockArcRadius;
        float aimAngle = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg;
        float startAngle = aimAngle - cfg.blockArcAngle * 0.5f;

        Gizmos.color = isBlocking ? new Color(0.35f, 0.95f, 1f, 0.95f) : new Color(0.35f, 0.95f, 1f, 0.45f);

        const int segments = 24;
        Vector3 prev = center + AngleToDirection(startAngle) * radius;
        Gizmos.DrawLine(center, prev); // 扇形的一側邊
        for (int i = 1; i <= segments; i++)
        {
            Vector3 point = center + AngleToDirection(startAngle + cfg.blockArcAngle * i / segments) * radius;
            Gizmos.DrawLine(prev, point);
            prev = point;
        }
        Gizmos.DrawLine(center, prev); // 扇形的另一側邊

        // 防禦方向（扇形的中心線）
        Gizmos.color = new Color(1f, 0.9f, 0.3f, 0.9f);
        Gizmos.DrawLine(center, center + (Vector3)(aim * radius));
    }

    private static Vector3 AngleToDirection(float degrees)
    {
        float rad = degrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(rad), Mathf.Sin(rad), 0f);
    }
}
