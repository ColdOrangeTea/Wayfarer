using System.Collections;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 玩家近身揮砍：按下攻擊鍵（J / X）後，在面向前方啟用一段時間的矩形判定框，
/// 對範圍內的 Damageable 造成傷害（同一次揮砍每個目標只判定一次）。
/// 趴下時判定框會往下偏移（attackCrouchYOffset），可打到低處目標。
/// 判定使用 Physics2D.OverlapBox（非 Trigger 事件），視覺以 SlashHitbox 的 SpriteRenderer 淡出呈現。
/// </summary>
public class PlayerMeleeAttack : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("玩家參數設定表（攻擊傷害 / 判定時長 / 冷卻 / 按鍵）。")]
    [SerializeField] private PlayerConfigData config;

    [Header("組件引用")]
    [Tooltip("玩家控制器（讀取姿勢與面向）。")]
    [SerializeField] private PlayerController2D controller;

    [Tooltip("能力開關管理器（決定本角色是否能近戰揮砍）。留空時自動抓同物件上的 PlayerAbilities；沒有掛則視為可用。")]
    [SerializeField] private PlayerAbilities abilities;

    [Tooltip("揮砍判定框的中心點（子物件 SlashHitbox）。")]
    [SerializeField] private Transform hitboxCenter;

    [Tooltip("揮砍的視覺效果（判定期間顯示並淡出）。")]
    [SerializeField] private SpriteRenderer slashVisual;

    [Tooltip("可被揮砍命中的 Layer。")]
    [SerializeField] private LayerMask hitLayer = ~0;

    private float cooldownTimer;      // 冷卻倒數
    private bool attacking;           // 是否正在揮砍中
    private Vector3 hitboxBasePos;    // 判定框的原始位置（趴下偏移後復原用）
    private readonly List<Damageable> hitThisSwing = new List<Damageable>(); // 這次揮砍已命中的目標

    private void Awake()
    {
        if (config == null && controller != null) config = controller.Config; // 後備：向控制器借設定表
        if (abilities == null) abilities = GetComponent<PlayerAbilities>();     // 未指定時自動抓（沒掛則能力全開）
        if (config == null)
        {
            Debug.LogWarning("[PlayerMeleeAttack] " + name + " 缺少玩家參數設定表 (PlayerConfigData)，揮砍已停用。");
            enabled = false;
            return;
        }
        if (hitboxCenter == null)
        {
            Debug.LogWarning("[PlayerMeleeAttack] " + name + " 缺少 hitboxCenter 判定框中心點，揮砍已停用。");
            enabled = false;
            return;
        }
        hitboxBasePos = hitboxCenter.localPosition;
    }

    private void Update()
    {
        cooldownTimer -= Time.deltaTime;

        if (!attacking && cooldownTimer <= 0f &&
            (abilities == null || abilities.Has(PlayerAbility.MeleeAttack)) && // 停用近戰時按攻擊鍵沒有反應
            (Input.GetKeyDown(config.attackKey) || Input.GetKeyDown(config.attackKeyAlt)))
        {
            StartCoroutine(AttackRoutine());
        }
    }

    private IEnumerator AttackRoutine()
    {
        attacking = true;
        cooldownTimer = config.attackCooldown;
        hitThisSwing.Clear();

        // 趴下時判定框往下偏移
        bool crouch = controller != null && controller.Posture == PlayerPostureType.Crouch;
        hitboxCenter.localPosition = hitboxBasePos +
            (crouch ? new Vector3(0f, config.attackCrouchYOffset, 0f) : Vector3.zero);

        if (slashVisual != null) slashVisual.enabled = true;

        // 判定時間窗內每個物理幀做一次範圍判定
        float t = 0f;
        while (t < config.attackDuration)
        {
            DoHit();
            if (slashVisual != null) // 視覺淡出
            {
                var c = slashVisual.color;
                c.a = Mathf.Lerp(0.75f, 0.15f, t / config.attackDuration);
                slashVisual.color = c;
            }
            yield return new WaitForFixedUpdate();
            t += Time.fixedDeltaTime;
        }

        if (slashVisual != null) slashVisual.enabled = false;
        hitboxCenter.localPosition = hitboxBasePos;
        attacking = false;
    }

    /// <summary>對判定框範圍內的 Damageable 造成傷害（每次揮砍每個目標只算一次）。</summary>
    private void DoHit()
    {
        var hits = Physics2D.OverlapBoxAll(hitboxCenter.position, config.attackBoxSize, 0f, hitLayer);
        foreach (var h in hits)
        {
            if (h == null) continue;
            var damageable = h.GetComponentInParent<Damageable>();
            if (damageable == null) continue;
            if (damageable.transform.root == transform.root) continue; // 不打到自己
            if (hitThisSwing.Contains(damageable)) continue;

            hitThisSwing.Add(damageable);
            Vector2 hitDir = (damageable.transform.position - transform.position).normalized;
            damageable.TakeDamage(config.attackDamage, hitDir);
        }
    }

    private void OnDrawGizmosSelected()
    {
        if (hitboxCenter == null || config == null) return;

        // 站立判定框（橘色）— 執行時揮砍會用此位置；趴下時整體往下偏移 attackCrouchYOffset
        Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.8f);
        Gizmos.DrawWireCube(hitboxCenter.position, config.attackBoxSize);

        // 趴下判定框（青色）— 預覽趴下揮砍時判定框的落點
        Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.7f);
        Gizmos.DrawWireCube(hitboxCenter.position + new Vector3(0f, config.attackCrouchYOffset, 0f), config.attackBoxSize);
    }
}
