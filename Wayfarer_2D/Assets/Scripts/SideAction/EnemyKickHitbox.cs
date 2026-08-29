using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 踢擊判定：掛在布娃娃敵人的小腿上，由控制器在踢出的時間窗內開關判定。
/// 判定期間每個物理幀以腳掌為中心做圓形範圍偵測（Physics2D.OverlapCircle，非 Trigger 事件），
/// 對範圍內的 Damageable 造成傷害並施加擊退力；同一次踢擊每個目標只判定一次。
///
/// 判定點與半徑可在 Inspector 調整並有 Gizmo 預覽；傷害 / 擊退參數留在這裡，
/// 讓不同敵人可以掛同一支腳本用不同數值。
/// </summary>
public class EnemyKickHitbox : MonoBehaviour
{
    [Header("判定範圍")]
    [Tooltip("判定的中心點（通常是腳掌位置的子物件）。留空時以自身位置為中心。")]
    [SerializeField] private Transform hitPoint;

    [Tooltip("判定圓的半徑。")]
    [Min(0.01f)] [SerializeField] private float radius = 0.3f;

    [Tooltip("可被踢中的 Layer。")]
    [SerializeField] private LayerMask hitLayer = ~0;

    [Header("傷害 / 擊退")]
    [Tooltip("踢中造成的傷害值。")]
    [Min(0)] [SerializeField] private int damage = 1;

    [Tooltip("擊退的水平速度（沿踢擊方向）。目標身上要有 Rigidbody2D 才有效。")]
    [Min(0f)] [SerializeField] private float knockbackSpeed = 7f;

    [Tooltip("擊退的向上速度（讓被踢的人稍微飛起來）。")]
    [Min(0f)] [SerializeField] private float knockbackUpSpeed = 5f;

    private bool windowOpen;
    private readonly List<Transform> hitThisWindow = new List<Transform>(); // 這次踢擊已命中的對象（以根物件辨識）

    /// <summary>判定是否生效中。</summary>
    public bool IsWindowOpen => windowOpen;

    /// <summary>踢中目標時觸發（參數 = 被踢中對象的根物件），可供控制器做打擊頓幀 / 音效。</summary>
    public event System.Action<Transform> OnHit;

    private void Awake()
    {
        if (hitPoint == null)
        {
            hitPoint = transform; // 沒指定就用自身，仍可運作
            Debug.LogWarning("[EnemyKickHitbox] " + name + " 沒有指定判定中心點 hitPoint，改以自身位置判定。");
        }
    }

    /// <summary>開啟判定時間窗（踢出瞬間呼叫）。</summary>
    public void OpenWindow()
    {
        windowOpen = true;
        hitThisWindow.Clear();
    }

    /// <summary>關閉判定時間窗（踢完 / 被打斷 / 死亡時呼叫）。</summary>
    public void CloseWindow()
    {
        windowOpen = false;
        hitThisWindow.Clear();
    }

    private void FixedUpdate()
    {
        if (!windowOpen || hitPoint == null) return;

        var hits = Physics2D.OverlapCircleAll(hitPoint.position, radius, hitLayer);
        foreach (var h in hits)
        {
            if (h == null) continue;

            Transform hitRoot = h.transform.root;
            if (hitRoot == transform.root) continue;      // 不會踢到自己（自己的其他部位）
            if (hitThisWindow.Contains(hitRoot)) continue;

            // 可扣血的對象（Damageable）與可推動的對象（Rigidbody2D）分開處理：
            // 沒有生命值的角色 / 物件仍然會被踢飛，只是不扣血。
            var damageable = h.GetComponentInParent<Damageable>();
            var targetRb = h.attachedRigidbody;
            if (damageable == null && targetRb == null) continue; // 地形之類的靜態物件，踢了沒事

            hitThisWindow.Add(hitRoot);

            Vector2 dir = (Vector2)h.bounds.center - (Vector2)hitPoint.position;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector2.right;
            dir.Normalize();

            if (damageable != null) damageable.TakeDamage(damage, dir);
            ApplyKnockback(targetRb, dir);
            OnHit?.Invoke(hitRoot);
        }
    }

    /// <summary>對目標施加擊退（目標碰撞體要掛在 Rigidbody2D 上才有效）。</summary>
    private void ApplyKnockback(Rigidbody2D targetRb, Vector2 dir)
    {
        if (targetRb == null) return;
        if (knockbackSpeed <= 0f && knockbackUpSpeed <= 0f) return;

        float pushX = (dir.x >= 0f ? 1f : -1f) * knockbackSpeed;
        targetRb.velocity = new Vector2(pushX, Mathf.Max(targetRb.velocity.y, knockbackUpSpeed));
    }

    private void OnDrawGizmosSelected()
    {
        Transform point = hitPoint != null ? hitPoint : transform;
        Gizmos.color = windowOpen ? new Color(1f, 0.3f, 0.2f, 0.9f) : new Color(1f, 0.6f, 0.2f, 0.5f);
        Gizmos.DrawWireSphere(point.position, radius);
    }
}
