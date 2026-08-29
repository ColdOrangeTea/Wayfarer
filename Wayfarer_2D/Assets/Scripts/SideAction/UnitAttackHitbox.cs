using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 生物的傷害判定：由 UnitBrain 在能力的判定時間窗內開 / 關，
/// 形狀（圓 / 方）、大小、位置、傷害與擊退全部由當下施放的能力（UnitAbilityDefinition）決定，
/// 所以同一個判定物件就能表現揮砍、突刺、震地波等完全不同的招式。
///
/// 判定期間每個物理幀做一次範圍偵測（Physics2D.Overlap*，不用 Trigger 事件），
/// 同一次判定每個目標預設只會被打到一次；能力勾選「可重複命中」時則依間隔重複判定。
///
/// 相依：對範圍內的 Damageable 造成傷害，對有 Rigidbody2D 的對象施加擊退；兩者缺一都能單獨運作。
/// 缺少設定時只會安全略過並給出中文警告，不會丟出 NullReferenceException。
/// </summary>
[DisallowMultipleComponent]
public class UnitAttackHitbox : MonoBehaviour
{
    [Tooltip("判定的基準點（通常是生物根物件，原點 = 腳底）。留空時以自身位置為基準。")]
    [SerializeField] private Transform origin;

    [Tooltip("可被打到的 Layer。由生物編輯器產生 Prefab 時填入，之後可自行調整。")]
    [SerializeField] private LayerMask hitLayer = ~0;

    [Tooltip("勾選 = 在 Scene 視窗畫出目前生效中的判定範圍。")]
    [SerializeField] private bool drawGizmos = true;

    private UnitAbilityDefinition ability;   // 目前這次判定使用的能力設定
    private int facing = 1;                  // 判定要往哪一側鏡射
    private float damageMultiplier = 1f;     // Boss 階段 / 增益的傷害倍率
    private bool windowOpen;

    // 這次判定已命中的對象（以根物件辨識）；可重複命中時記錄下次可再打到的時間
    private readonly Dictionary<Transform, float> hitTimes = new Dictionary<Transform, float>();
    private readonly List<Transform> expiredKeys = new List<Transform>();

    /// <summary>判定是否生效中。</summary>
    public bool IsWindowOpen => windowOpen;

    /// <summary>命中目標時觸發（參數 = 被命中對象的根物件），可供控制器做打擊頓幀 / 音效。</summary>
    public event System.Action<Transform> OnHit;

    private void Awake()
    {
        if (origin == null) origin = transform;
        if (hitLayer.value == 0)
            Debug.LogWarning("[UnitAttackHitbox] " + name + " 的可命中 Layer 是空的，這個判定永遠打不到任何東西。");
    }

    /// <summary>指定判定的基準點（供 Editor 工具或執行時重新綁定）。</summary>
    public void SetOrigin(Transform newOrigin)
    {
        origin = newOrigin != null ? newOrigin : transform;
    }

    /// <summary>指定可命中的 Layer（供 Editor 工具或執行時重新綁定）。</summary>
    public void SetHitLayer(LayerMask layer)
    {
        hitLayer = layer;
    }

    /// <summary>
    /// 開啟判定時間窗。
    /// </summary>
    /// <param name="abilityDefinition">這次判定使用的能力設定（形狀 / 大小 / 傷害 / 擊退都從這裡讀）。</param>
    /// <param name="unitFacing">生物目前的面向（1 = 右，-1 = 左），判定框的 X 偏移會跟著鏡射。</param>
    /// <param name="multiplier">傷害倍率（Boss 階段倍率 × 增益倍率）。</param>
    public void Open(UnitAbilityDefinition abilityDefinition, int unitFacing, float multiplier)
    {
        if (abilityDefinition == null)
        {
            Debug.LogWarning("[UnitAttackHitbox] " + name + " 收到空的能力設定，這次判定已略過。");
            return;
        }

        ability = abilityDefinition;
        facing = unitFacing >= 0 ? 1 : -1;
        damageMultiplier = Mathf.Max(multiplier, 0f);
        windowOpen = true;
        hitTimes.Clear();
    }

    /// <summary>關閉判定時間窗（招式結束 / 被打斷 / 死亡時呼叫）。</summary>
    public void Close()
    {
        windowOpen = false;
        hitTimes.Clear();
    }

    private void FixedUpdate()
    {
        if (!windowOpen || ability == null) return;

        Vector2 center = GetCenter();
        Collider2D[] hits = ability.hitboxShape == UnitHitboxShape.Circle
            ? Physics2D.OverlapCircleAll(center, Mathf.Max(ability.hitboxSize.x, 0.01f), hitLayer)
            : Physics2D.OverlapBoxAll(center, new Vector2(
                Mathf.Max(ability.hitboxSize.x, 0.01f), Mathf.Max(ability.hitboxSize.y, 0.01f)), 0f, hitLayer);

        if (hits == null) return;

        Transform selfRoot = origin != null ? origin.root : transform.root;

        foreach (var hit in hits)
        {
            if (hit == null) continue;

            Transform hitRoot = hit.transform.root;
            if (hitRoot == selfRoot) continue; // 不會打到自己的其他部位

            if (!CanHitNow(hitRoot)) continue;

            // 可扣血的對象與可推動的對象分開處理：沒有生命值的物件仍然會被打飛，只是不扣血
            var damageable = hit.GetComponentInParent<Damageable>();
            var targetBody = hit.attachedRigidbody;
            if (damageable == null && targetBody == null) continue; // 地形之類的靜態物件，打了沒事

            hitTimes[hitRoot] = Time.time;

            Vector2 direction = (Vector2)hit.bounds.center - center;
            if (direction.sqrMagnitude < 0.0001f) direction = new Vector2(facing, 0f);
            direction.Normalize();

            if (damageable != null) damageable.TakeDamage(ResolveDamage(), direction);
            ApplyKnockback(targetBody, direction);
            OnHit?.Invoke(hitRoot);
        }

        CleanupExpired();
    }

    /// <summary>這個目標現在可不可以再被打到（單次判定 vs. 可重複命中）。</summary>
    private bool CanHitNow(Transform hitRoot)
    {
        if (!hitTimes.TryGetValue(hitRoot, out float lastTime)) return true;
        if (!ability.multiHit) return false;

        return Time.time - lastTime >= Mathf.Max(ability.multiHitInterval, 0.02f);
    }

    /// <summary>清掉已經被銷毀的目標紀錄（長時間持續判定時避免字典無限成長）。</summary>
    private void CleanupExpired()
    {
        expiredKeys.Clear();
        foreach (var pair in hitTimes)
            if (pair.Key == null) expiredKeys.Add(pair.Key);

        foreach (var key in expiredKeys) hitTimes.Remove(key);
    }

    /// <summary>套上倍率後的實際傷害（原本就是 0 傷害的招式不會被倍率變出傷害）。</summary>
    private int ResolveDamage()
    {
        if (ability.damage <= 0) return 0;
        return Mathf.Max(1, Mathf.RoundToInt(ability.damage * damageMultiplier));
    }

    /// <summary>判定框的世界座標中心（X 偏移跟著面向鏡射，Y 從基準點往上算）。</summary>
    private Vector2 GetCenter()
    {
        Transform basePoint = origin != null ? origin : transform;
        Vector2 offset = ability != null ? ability.hitboxOffset : Vector2.zero;
        return (Vector2)basePoint.position + new Vector2(offset.x * facing, offset.y);
    }

    private void ApplyKnockback(Rigidbody2D targetBody, Vector2 direction)
    {
        if (targetBody == null || ability == null) return;
        if (ability.knockbackSpeed <= 0f && ability.knockbackUpSpeed <= 0f) return;

        float pushX = (direction.x >= 0f ? 1f : -1f) * ability.knockbackSpeed;
        targetBody.velocity = new Vector2(pushX, Mathf.Max(targetBody.velocity.y, ability.knockbackUpSpeed));
    }

    private void OnDrawGizmos()
    {
        if (!drawGizmos || !windowOpen || ability == null) return;

        Gizmos.color = new Color(1f, 0.25f, 0.2f, 0.85f);
        Vector2 center = GetCenter();

        if (ability.hitboxShape == UnitHitboxShape.Circle)
            Gizmos.DrawWireSphere(center, Mathf.Max(ability.hitboxSize.x, 0.01f));
        else
            Gizmos.DrawWireCube(center, new Vector3(ability.hitboxSize.x, ability.hitboxSize.y, 0f));
    }
}
