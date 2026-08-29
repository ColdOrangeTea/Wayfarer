using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 玩家投擲：按下投擲鍵（K / C）後，從出手點朝面向方向
/// 生成投擲物（Projectile2D Prefab），以拋物線飛行（水平速度 + 向上初速）。
/// 站立時從 ThrowPoint 出手；趴下時改從趴下出手點（ThrowPointCrouch）出手，
/// 位置較低；若未指定趴下出手點，則退回 ThrowPoint 加上 throwCrouchYOffset。
/// 兩個出手點都是可在場景中拖曳的座標點，並由 Gizmo（選取時）畫出位置方便對位。
/// 投擲物 Prefab 由序列化欄位置入，可替換為任何掛有 Projectile2D 的 Prefab。
/// 手上抓著東西時（PlayerGrabThrow），投擲鍵改成把手上的東西丟出去，不會再生成投擲物
/// （可由設定表的 throwKeyThrowsHeldObject 關閉）。
/// </summary>
public class PlayerThrow : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("玩家參數設定表（投擲速度 / 冷卻 / 按鍵）。")]
    [SerializeField] private PlayerConfigData config;

    [Header("組件引用")]
    [Tooltip("玩家控制器（讀取姿勢與面向）。")]
    [SerializeField] private PlayerController2D controller;

    [Tooltip("能力開關管理器（決定本角色是否能投擲）。留空時自動抓同物件上的 PlayerAbilities；沒有掛則視為可用。")]
    [SerializeField] private PlayerAbilities abilities;

    [Tooltip("站立時的投擲出手點（子物件 ThrowPoint，可在場景中拖曳定位）。")]
    [SerializeField] private Transform throwPoint;

    [Tooltip("趴下時的投擲出手點（子物件 ThrowPointCrouch，可在場景中拖曳定位）。未指定時退回 throwPoint + throwCrouchYOffset。")]
    [SerializeField] private Transform throwPointCrouch;

    [Tooltip("投擲物 Prefab（需掛 Projectile2D）。")]
    [SerializeField] private Projectile2D projectilePrefab;

    [Tooltip("抓取與丟出組件。留空時自動抓同物件上的 PlayerGrabThrow；手上抓著東西時，投擲鍵會改成丟出手上的東西。")]
    [SerializeField] private PlayerGrabThrow grabThrow;

    private float cooldownTimer; // 冷卻倒數

    private void Awake()
    {
        if (grabThrow == null) grabThrow = GetComponent<PlayerGrabThrow>(); // 未指定時自動抓（沒掛抓取組件也能運作）
        if (abilities == null) abilities = GetComponent<PlayerAbilities>();  // 未指定時自動抓（沒掛則能力全開）
        if (config == null && controller != null) config = controller.Config; // 後備：向控制器借設定表
        if (config == null)
        {
            Debug.LogWarning("[PlayerThrow] " + name + " 缺少玩家參數設定表 (PlayerConfigData)，投擲已停用。");
            enabled = false;
            return;
        }
        if (throwPoint == null || projectilePrefab == null)
        {
            Debug.LogWarning("[PlayerThrow] " + name + " 缺少 throwPoint 或 projectilePrefab，投擲已停用。");
            enabled = false;
        }
    }

    private void Update()
    {
        cooldownTimer -= Time.deltaTime;

        if (!Input.GetKeyDown(config.throwKey) && !Input.GetKeyDown(config.throwKeyAlt)) return;

        // 手上抓著東西時，投擲鍵改成把手上的東西丟出去（不再生成一顆投擲物）。
        // 這屬「抓取丟出」能力的動作，由 PlayerGrabThrow 自己的能力開關把關，這裡照原邏輯轉呼叫。
        if (config.throwKeyThrowsHeldObject && grabThrow != null && grabThrow.IsHolding)
        {
            grabThrow.ThrowHeld();
            return;
        }

        // 生成投擲物屬「投擲」能力：停用時按投擲鍵不會生成投擲物
        if (abilities != null && !abilities.Has(PlayerAbility.Throw)) return;

        if (cooldownTimer <= 0f) Throw();
    }

    /// <summary>朝面向方向投擲一枚投擲物。</summary>
    public void Throw()
    {
        cooldownTimer = config.throwCooldown;

        int facing = controller != null ? controller.FacingSign : 1;
        bool crouch = controller != null && controller.Posture == PlayerPostureType.Crouch;

        // 站立 / 趴下使用各自的出手點（趴下位置較低），投擲物動能（速度）不受姿勢影響
        Vector3 spawnPos = GetThrowOrigin(crouch);

        var projectile = Instantiate(projectilePrefab, spawnPos, Quaternion.identity);
        Vector2 velocity = new Vector2(facing * config.throwSpeed,
            crouch ? config.throwUpwardSpeed * 0.4f : config.throwUpwardSpeed);
        projectile.Launch(velocity, -facing * config.projectileSpin, GetComponent<Collider2D>());
    }

    /// <summary>
    /// 取得目前姿勢的出手世界座標（判定與 Gizmo 共用，確保畫出的點就是實際出手點）。
    /// 趴下優先用 throwPointCrouch；未指定時退回 throwPoint + throwCrouchYOffset。
    /// </summary>
    private Vector3 GetThrowOrigin(bool crouch)
    {
        if (crouch)
        {
            if (throwPointCrouch != null) return throwPointCrouch.position;
            float yOffset = config != null ? config.throwCrouchYOffset : 0f;
            return throwPoint.position + new Vector3(0f, yOffset, 0f);
        }
        return throwPoint.position;
    }

    private void OnDrawGizmosSelected()
    {
        if (throwPoint == null) return;

        // 站立出手點（綠色）
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(throwPoint.position, 0.08f);

        // 趴下出手點（青色）— 用與實際投擲相同的計算
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(GetThrowOrigin(true), 0.08f);
    }
}
