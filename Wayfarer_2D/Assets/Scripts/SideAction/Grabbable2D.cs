using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 可抓取物件：掛在任何「Rigidbody2D + Collider2D」的物理物件上（彈力球、箱子、道具…），
/// 讓玩家的 PlayerGrabThrow 可以把它抓起來、帶著走、再丟出去。
///
/// 設計重點：
///   - 抓在手上時暫時改成 Kinematic 並由持有者每個物理步呼叫 FollowTo 帶著走，
///     不會被重力拉走、也不會把持有者推開；放手時還原成原本的剛體型態再給初速度。
///   - 抓起 / 丟出的瞬間會忽略與持有者的碰撞（丟出後 releaseIgnoreTime 秒才恢復），
///     避免物件卡在角色身上或出手就打到自己。
///   - 抓在手上時可暫時換到持有者的 Layer：Physics2D 的範圍查詢（OverlapBox）不受
///     IgnoreCollision 影響，不換 Layer 的話手上的球會被玩家的「地面判定」當成腳下的地板。
///   - 丟出後 damageWindow 秒內算「攻擊中」，撞到 Damageable 且速度夠快就造成傷害；
///     窗口過了就只是一顆普通的物理物件（不會一直帶著攻擊力滾來滾去）。
///
/// 對外接口：CanBeGrabbed / Grab / FollowTo / Release / IsHeld / Holder / onGrabbed / onReleased。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public class Grabbable2D : MonoBehaviour
{
    /// <summary>被抓起時觸發（帶出自己與持有者的 Transform，可接音效 / 特效 / UI 提示）。</summary>
    [System.Serializable]
    public class GrabbedEvent : UnityEvent<Grabbable2D, Transform> { }

    /// <summary>被放開時觸發（帶出自己與出手速度，可接音效 / 拖曳殘影）。</summary>
    [System.Serializable]
    public class ReleasedEvent : UnityEvent<Grabbable2D, Vector2> { }

    [Header("抓取")]
    [Tooltip("是否允許被抓起（關掉 = 這個物件暫時抓不動，可由關卡機關 / 劇情開關）。")]
    [SerializeField] private bool grabbable = true;

    [Tooltip("抓在手上時停止自轉（球類建議勾選，看起來才像被拿穩）。")]
    [SerializeField] private bool freezeRotationWhileHeld = true;

    [Header("丟出時的傷害（傷害值 0 = 純物理，不造成傷害）")]
    [Tooltip("丟出後撞到 Damageable 造成的傷害值。")]
    [Min(0)] [SerializeField] private int throwDamage = 1;

    [Tooltip("造成傷害所需的最低撞擊速度（低於此值只是輕輕碰到，不算攻擊）。")]
    [Min(0f)] [SerializeField] private float damageMinSpeed = 6f;

    [Tooltip("丟出後仍算「攻擊中」的秒數，超過就只是普通物理物件（避免一顆球永遠帶著攻擊力滾）。")]
    [Min(0f)] [SerializeField] private float damageWindow = 1.5f;

    [Tooltip("同一次丟出最多造成幾次傷害（1 = 打中一個目標後就失去攻擊力）。")]
    [Min(1)] [SerializeField] private int maxHitsPerThrow = 1;

    [Tooltip("勾選 = 丟出的物件不會傷到丟它的人（反彈回來也不會打到自己）。")]
    [SerializeField] private bool ignoreThrower = true;

    [Header("事件接口（可掛接音效 / 特效）")]
    [Tooltip("被抓起時觸發。")]
    [SerializeField] private GrabbedEvent onGrabbed = new GrabbedEvent();

    [Tooltip("被放開 / 丟出時觸發。")]
    [SerializeField] private ReleasedEvent onReleased = new ReleasedEvent();

    private Rigidbody2D rb;
    private Collider2D[] colliders;

    private RigidbodyType2D originalBodyType = RigidbodyType2D.Dynamic;
    private bool originalFreezeRotation;
    private int originalLayer;
    private bool layerSwapped;

    private readonly List<Collider2D> ignoredColliders = new List<Collider2D>();
    private Coroutine restoreRoutine;

    private float damageTimer;      // 「攻擊中」剩餘秒數
    private int hitsLeft;           // 這次丟出還能造成幾次傷害
    private Transform throwerRoot;  // 最後一位持有者（避免打到丟它的人）

    /// <summary>目前是否被抓在手上。</summary>
    public bool IsHeld { get; private set; }

    /// <summary>目前的持有者（沒被抓時為 null）。</summary>
    public Transform Holder { get; private set; }

    /// <summary>這個物件的剛體（外部要施力 / 讀質量時用）。</summary>
    public Rigidbody2D Body
    {
        get
        {
            if (rb == null) rb = GetComponent<Rigidbody2D>();
            return rb;
        }
    }

    /// <summary>被抓起事件（程式端要動態掛監聽時用）。</summary>
    public GrabbedEvent OnGrabbed => onGrabbed;

    /// <summary>被放開事件（程式端要動態掛監聽時用）。</summary>
    public ReleasedEvent OnReleased => onReleased;

    private void Awake()
    {
        CacheComponents();

        if (colliders == null || colliders.Length == 0)
            Debug.LogWarning("[Grabbable2D] " + name + " 身上找不到任何 Collider2D，抓起來後不會與世界碰撞。", this);
    }

    private void Update()
    {
        if (damageTimer > 0f) damageTimer -= Time.deltaTime;
    }

    private void OnDisable()
    {
        // 被關閉 / 銷毀時把狀態收乾淨：持有者會在下一幀發現手上是空的
        if (restoreRoutine != null) { StopCoroutine(restoreRoutine); restoreRoutine = null; }
        RestoreIgnoredCollisions();
    }

    #region 對外接口

    /// <summary>
    /// 這個物件現在抓不抓得起來。
    /// </summary>
    /// <param name="maxMass">持有者抓得動的最大質量（0 或負值 = 不限制）。</param>
    public bool CanBeGrabbed(float maxMass)
    {
        if (!grabbable || IsHeld) return false;
        if (!isActiveAndEnabled) return false;
        if (Body == null) return false;
        if (maxMass > 0f && rb.mass > maxMass) return false;
        return true;
    }

    /// <summary>
    /// 被抓起：改成 Kinematic 交給持有者帶著走，並忽略與持有者的碰撞。
    /// </summary>
    /// <param name="holder">持有者的 Transform（角色根物件）。</param>
    /// <param name="holderColliders">持有者身上要忽略碰撞的碰撞體。</param>
    /// <param name="heldLayer">抓在手上時暫時改用的 Layer（負值 = 不更動）。</param>
    public void Grab(Transform holder, IList<Collider2D> holderColliders, int heldLayer = -1)
    {
        CacheComponents();
        if (rb == null) return;

        if (IsHeld) Release(Vector2.zero, 0f, 0f, false); // 換手：先從上一位持有者手上放開

        IsHeld = true;
        Holder = holder;
        throwerRoot = holder != null ? holder.root : null;
        damageTimer = 0f; // 抓在手上不算攻擊中

        originalBodyType = rb.bodyType;
        originalFreezeRotation = rb.freezeRotation;
        rb.velocity = Vector2.zero;
        rb.angularVelocity = 0f;
        rb.bodyType = RigidbodyType2D.Kinematic;
        if (freezeRotationWhileHeld) rb.freezeRotation = true;

        if (heldLayer >= 0 && heldLayer != gameObject.layer)
        {
            originalLayer = gameObject.layer;
            gameObject.layer = heldLayer;
            layerSwapped = true;
        }

        if (restoreRoutine != null) { StopCoroutine(restoreRoutine); restoreRoutine = null; }
        SetIgnoreWithHolder(holderColliders);

        onGrabbed?.Invoke(this, holder);
    }

    /// <summary>
    /// 抓在手上時由持有者每個物理步呼叫，把物件帶到手部位置（Kinematic 位移，不會抖動）。
    /// </summary>
    public void FollowTo(Vector2 position)
    {
        if (!IsHeld || rb == null) return;
        // 註：MovePosition 內部就是靠速度把物件送到目標位置，這裡不能再去清 velocity（會把位移抵銷掉）；
        //     放手時的速度一律由 Release 明確指定，所以不需要擔心殘留速度。
        rb.MovePosition(position);
    }

    /// <summary>
    /// 放開 / 丟出：還原成原本的剛體型態並給初速度，暫時忽略與持有者的碰撞避免打到自己。
    /// </summary>
    /// <param name="velocity">出手速度（世界座標）。</param>
    /// <param name="spin">出手旋轉角速度（度 / 秒，視覺效果）。</param>
    /// <param name="ignoreCollisionTime">出手後繼續忽略與持有者碰撞的秒數。</param>
    /// <param name="asAttack">true = 這次是「丟出去攻擊」，會啟動傷害窗口；false = 輕放，不造成傷害。</param>
    public void Release(Vector2 velocity, float spin, float ignoreCollisionTime, bool asAttack)
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();

        IsHeld = false;
        Holder = null;

        if (rb != null)
        {
            rb.bodyType = originalBodyType;
            rb.freezeRotation = originalFreezeRotation;
            rb.velocity = velocity;
            rb.angularVelocity = spin;
        }

        if (layerSwapped)
        {
            gameObject.layer = originalLayer;
            layerSwapped = false;
        }

        // 傷害窗口：只有真的丟出去才啟動，輕放不會傷人
        if (asAttack && throwDamage > 0 && damageWindow > 0f)
        {
            damageTimer = damageWindow;
            hitsLeft = maxHitsPerThrow;
        }
        else
        {
            damageTimer = 0f;
            hitsLeft = 0;
        }

        // 出手後再忽略一小段時間，讓物件先飛離身體（時間到才恢復碰撞）
        if (restoreRoutine != null) StopCoroutine(restoreRoutine);
        if (ignoreCollisionTime > 0f && isActiveAndEnabled)
            restoreRoutine = StartCoroutine(RestoreCollisionsAfter(ignoreCollisionTime));
        else
            RestoreIgnoredCollisions();

        onReleased?.Invoke(this, velocity);
    }

    /// <summary>設定是否允許被抓（關卡機關 / 劇情用）。抓取中關閉不會強制脫手。</summary>
    public void SetGrabbable(bool value)
    {
        grabbable = value;
    }

    #endregion

    #region 丟出後的傷害

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (damageTimer <= 0f || hitsLeft <= 0) return;
        if (collision.relativeVelocity.magnitude < damageMinSpeed) return;
        if (collision.collider == null) return;

        var damageable = collision.collider.GetComponentInParent<Damageable>();
        if (damageable == null) return;
        if (ignoreThrower && throwerRoot != null && damageable.transform.root == throwerRoot) return;

        Vector2 hitDir = rb != null && rb.velocity.sqrMagnitude > 0.0001f
            ? rb.velocity.normalized
            : (damageable.transform.position - transform.position).normalized;

        damageable.TakeDamage(throwDamage, hitDir);

        hitsLeft--;
        if (hitsLeft <= 0) damageTimer = 0f; // 攻擊力用完，之後只是普通物理物件
    }

    #endregion

    #region 內部

    private void CacheComponents()
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();
        if (colliders == null || colliders.Length == 0) colliders = GetComponentsInChildren<Collider2D>(true);
    }

    /// <summary>忽略自己與持有者之間的所有碰撞（記錄下來，恢復時才知道要還原哪些）。</summary>
    private void SetIgnoreWithHolder(IList<Collider2D> holderColliders)
    {
        RestoreIgnoredCollisions();
        if (holderColliders == null || colliders == null) return;

        for (int i = 0; i < holderColliders.Count; i++)
        {
            var other = holderColliders[i];
            if (other == null) continue;

            for (int j = 0; j < colliders.Length; j++)
            {
                var mine = colliders[j];
                if (mine == null) continue;
                Physics2D.IgnoreCollision(mine, other, true);
            }
            ignoredColliders.Add(other);
        }
    }

    private IEnumerator RestoreCollisionsAfter(float delay)
    {
        yield return new WaitForSeconds(delay);
        RestoreIgnoredCollisions();
        restoreRoutine = null;
    }

    /// <summary>恢復先前忽略掉的碰撞（碰撞體可能已被銷毀，逐一 null 檢查）。</summary>
    private void RestoreIgnoredCollisions()
    {
        if (ignoredColliders.Count == 0) return;
        if (colliders == null) { ignoredColliders.Clear(); return; }

        for (int i = 0; i < ignoredColliders.Count; i++)
        {
            var other = ignoredColliders[i];
            if (other == null) continue;

            for (int j = 0; j < colliders.Length; j++)
            {
                var mine = colliders[j];
                if (mine == null) continue;
                Physics2D.IgnoreCollision(mine, other, false);
            }
        }
        ignoredColliders.Clear();
    }

    #endregion
}
