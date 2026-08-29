using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 玩家抓取與丟出：按下抓取鍵（預設 E / Z）把身邊最近的 Grabbable2D 物件（例如彈力球）抓到手上，
/// 手上有東西時再按一次就朝面向斜上方丟出去。抓著時按住趴下鍵再按抓取鍵 = 輕輕放下（不丟）。
///
/// 手感設計：
///   - 抓取判定以「手部位置」為圓心做 OverlapCircle，取最近的一個可抓物件；
///     太重的（超過設定表的 grabMaxMass）抓不動。
///   - 抓在手上的物件由本組件每個物理步帶著走，並預測玩家這一步的位移，跟手不會拖尾。
///   - 丟出的角度、速度、旋轉、繼承玩家速度的比例都在 PlayerConfigData 的「抓取與丟出」區塊調整；
///     趴下時改用較平的角度（貼地滾出去）。
///   - 站立 / 趴下各有自己的手部位置（HoldPoint / HoldPointCrouch），可在場景中拖曳定位，
///     選取玩家時會用 Gizmo 畫出手部位置與抓取範圍。
///   - 投擲鍵（K / C）在手上有東西時也會改成丟出手上的東西（由設定表的 throwKeyThrowsHeldObject 控制，
///     實際由 PlayerThrow 轉呼叫過來），不會又生成一顆投擲物。
/// </summary>
public class PlayerGrabThrow : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("玩家參數設定表（抓取範圍 / 丟出速度 / 按鍵）。")]
    [SerializeField] private PlayerConfigData config;

    [Header("組件引用")]
    [Tooltip("玩家控制器（讀取姿勢與面向）。")]
    [SerializeField] private PlayerController2D controller;

    [Tooltip("能力開關管理器（決定本角色是否能抓取 / 丟出）。留空時自動抓同物件上的 PlayerAbilities；沒有掛則視為可用。")]
    [SerializeField] private PlayerAbilities abilities;

    [Tooltip("站立時的手部位置（子物件 HoldPoint，可在場景中拖曳定位）：抓取判定的圓心，也是物件被拿在手上的位置。")]
    [SerializeField] private Transform holdPoint;

    [Tooltip("趴下時的手部位置（子物件 HoldPointCrouch）。未指定時退回 holdPoint。")]
    [SerializeField] private Transform holdPointCrouch;

    [Tooltip("可被抓取的 Layer（實際還是要有 Grabbable2D 組件才抓得起來）。")]
    [SerializeField] private LayerMask grabMask = ~0;

    [Tooltip("抓在手上時把物件暫時換到玩家的 Layer。建議勾選：Physics2D 的範圍查詢不受忽略碰撞影響，" +
             "不換 Layer 的話手上的球會被玩家的「地面判定」當成腳下的地板。")]
    [SerializeField] private bool useHolderLayerWhileHeld = true;

    private readonly List<Collider2D> myColliders = new List<Collider2D>();
    private Grabbable2D held;      // 手上的物件（null = 空手）
    private float cooldownTimer;   // 抓取 / 丟出的冷卻倒數
    private Rigidbody2D rb;

    /// <summary>手上是否抓著東西。</summary>
    public bool IsHolding => held != null;

    /// <summary>手上的物件（空手時為 null）。</summary>
    public Grabbable2D Held => held;

    /// <summary>成功抓起物件時觸發（供抓取動畫 / 音效接收）。</summary>
    public event System.Action<Grabbable2D> OnGrabbed;

    /// <summary>丟出手上物件時觸發（帶出出手速度，供投擲動畫 / 音效接收）。</summary>
    public event System.Action<Grabbable2D, Vector2> OnThrown;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        if (controller == null) controller = GetComponent<PlayerController2D>();
        if (abilities == null) abilities = GetComponent<PlayerAbilities>();     // 未指定時自動抓（沒掛則能力全開）
        if (config == null && controller != null) config = controller.Config; // 後備：向控制器借設定表

        if (config == null)
        {
            Debug.LogWarning("[PlayerGrabThrow] " + name + " 缺少玩家參數設定表 (PlayerConfigData)，抓取與丟出已停用。");
            enabled = false;
            return;
        }
        if (holdPoint == null)
        {
            Debug.LogWarning("[PlayerGrabThrow] " + name + " 缺少 holdPoint 手部位置（子物件 HoldPoint），抓取與丟出已停用。");
            enabled = false;
            return;
        }

        GetComponentsInChildren(true, myColliders); // 抓取時要忽略的自身碰撞體
    }

    private void OnDisable()
    {
        // 被停用（暫停 / 過場 / 死亡）時把手上的東西放掉，避免它永遠卡在 Kinematic 狀態
        if (held != null) DropHeld();
    }

    private void Update()
    {
        cooldownTimer -= Time.deltaTime;

        // 手上的東西可能被別人拿走 / 被銷毀 / 被關掉 → 手就空了
        if (held != null && (!held.IsHeld || !held.isActiveAndEnabled)) held = null;

        if (!Input.GetKeyDown(config.grabKey) && !Input.GetKeyDown(config.grabKeyAlt)) return;
        if (cooldownTimer > 0f) return;
        if (abilities != null && !abilities.Has(PlayerAbility.Grab)) return; // 停用抓取丟出能力

        if (held != null)
        {
            // 按住趴下鍵 + 抓取鍵 = 輕輕放下（不丟出去）
            bool gentle = Input.GetKey(config.crouchKey) || Input.GetKey(config.crouchKeyAlt);
            if (gentle) DropHeld();
            else ThrowHeld();
        }
        else
        {
            TryGrab();
        }
    }

    private void FixedUpdate()
    {
        if (held == null) return;

        // 預測玩家這個物理步的位移，手上的物件才不會慢一步、看起來被拖著走
        Vector2 target = GetHandPosition();
        if (rb != null) target += rb.velocity * Time.fixedDeltaTime;
        held.FollowTo(target);
    }

    #region 對外接口

    /// <summary>
    /// 嘗試抓起手部範圍內最近的可抓物件。
    /// </summary>
    /// <returns>true = 成功抓到東西。</returns>
    public bool TryGrab()
    {
        if (config == null || holdPoint == null || held != null) return false;

        Vector2 origin = GetHandPosition();
        var hits = Physics2D.OverlapCircleAll(origin, config.grabRadius, grabMask);

        Grabbable2D best = null;
        float bestDistance = float.MaxValue;

        foreach (var hit in hits)
        {
            if (hit == null) continue;

            var grabbable = hit.GetComponentInParent<Grabbable2D>();
            if (grabbable == null) continue;
            if (grabbable.transform.root == transform.root) continue;      // 不抓自己身上的東西
            if (!grabbable.CanBeGrabbed(config.grabMaxMass)) continue;     // 太重 / 已被別人抓走 / 不可抓

            float distance = ((Vector2)grabbable.transform.position - origin).sqrMagnitude;
            if (distance >= bestDistance) continue;

            bestDistance = distance;
            best = grabbable;
        }

        if (best == null) return false;

        held = best;
        held.Grab(transform, myColliders, useHolderLayerWhileHeld ? gameObject.layer : -1);
        held.FollowTo(GetHandPosition()); // 立刻對位到手上，不用等下一個物理步
        cooldownTimer = config.grabCooldown;

        OnGrabbed?.Invoke(held);
        return true;
    }

    /// <summary>
    /// 把手上的物件朝面向斜上方丟出去（趴下時角度較平）。
    /// </summary>
    /// <returns>true = 真的丟出了東西。</returns>
    public bool ThrowHeld()
    {
        if (held == null || config == null) return false;

        int facing = controller != null ? controller.FacingSign : 1;
        bool crouch = controller != null && controller.Posture == PlayerPostureType.Crouch;

        float angle = crouch ? config.grabThrowCrouchAngle : config.grabThrowAngle;
        float radians = angle * Mathf.Deg2Rad;
        Vector2 velocity = new Vector2(facing * Mathf.Cos(radians), Mathf.Sin(radians)) * config.grabThrowSpeed;

        // 繼承玩家的水平速度（跑動中丟得更遠；垂直不繼承，免得下墜時丟出去反而往下）
        if (rb != null) velocity.x += rb.velocity.x * config.grabThrowInheritVelocity;

        var thrown = held;
        held = null;
        thrown.Release(velocity, -facing * config.grabThrowSpin, config.grabReleaseIgnoreTime, true);
        cooldownTimer = config.grabCooldown;

        OnThrown?.Invoke(thrown, velocity);
        return true;
    }

    /// <summary>
    /// 輕輕放下手上的物件（不施力，只帶一點玩家的水平動量，不會造成傷害）。
    /// </summary>
    /// <returns>true = 真的放下了東西。</returns>
    public bool DropHeld()
    {
        if (held == null) return false;

        Vector2 velocity = rb != null ? new Vector2(rb.velocity.x * 0.5f, 0f) : Vector2.zero;
        float ignoreTime = config != null ? config.grabReleaseIgnoreTime : 0.15f;

        var dropped = held;
        held = null;
        dropped.Release(velocity, 0f, ignoreTime, false);
        if (config != null) cooldownTimer = config.grabCooldown;

        return true;
    }

    #endregion

    #region 內部

    /// <summary>目前姿勢的手部世界座標（判定、跟手與 Gizmo 共用，畫出來的就是實際位置）。</summary>
    private Vector2 GetHandPosition()
    {
        if (controller != null && controller.Posture == PlayerPostureType.Crouch && holdPointCrouch != null)
            return holdPointCrouch.position;
        return holdPoint != null ? (Vector2)holdPoint.position : (Vector2)transform.position;
    }

    private void OnDrawGizmosSelected()
    {
        if (holdPoint == null) return;

        float radius = config != null ? config.grabRadius : 1.1f;

        // 站立手部位置與抓取範圍（黃色）
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
        Gizmos.DrawWireSphere(holdPoint.position, 0.08f);
        Gizmos.DrawWireSphere(holdPoint.position, radius);

        // 趴下手部位置與抓取範圍（青色）
        if (holdPointCrouch == null) return;
        Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.7f);
        Gizmos.DrawWireSphere(holdPointCrouch.position, 0.08f);
        Gizmos.DrawWireSphere(holdPointCrouch.position, radius);
    }

    #endregion
}
