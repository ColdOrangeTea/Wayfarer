using UnityEngine;

/// <summary>
/// 投擲物：由 PlayerThrow 生成，以拋物線飛行（Rigidbody2D 重力），
/// 碰到 Damageable 造成傷害後銷毀，碰到地形也會銷毀；超過存活時間自動消失。
/// 生成時會忽略與投擲者自身的碰撞，避免出手瞬間打到自己。
/// </summary>
[RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public class Projectile2D : MonoBehaviour
{
    [Tooltip("命中時造成的傷害值。")]
    [Min(0)] [SerializeField] private int damage = 1;

    [Tooltip("最長存活秒數（超時自動銷毀，避免殘留場景）。")]
    [Min(0.1f)] [SerializeField] private float lifeTime = 5f;

    private Rigidbody2D rb;
    private Collider2D col;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        col = GetComponent<Collider2D>();
        Destroy(gameObject, lifeTime); // 超時自動銷毀
    }

    /// <summary>
    /// 發射：設定初速度與旋轉，並忽略與投擲者的碰撞。
    /// </summary>
    /// <param name="velocity">初速度（水平 + 向上分量形成拋物線）。</param>
    /// <param name="spin">旋轉角速度（度 / 秒，視覺效果）。</param>
    /// <param name="owner">投擲者的碰撞體（忽略碰撞用，可為 null）。</param>
    public void Launch(Vector2 velocity, float spin, Collider2D owner)
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();
        if (col == null) col = GetComponent<Collider2D>();

        rb.velocity = velocity;
        rb.angularVelocity = spin;

        if (owner != null) Physics2D.IgnoreCollision(col, owner, true);
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        // 命中可受擊目標 → 造成傷害
        var damageable = collision.collider != null
            ? collision.collider.GetComponentInParent<Damageable>()
            : null;
        if (damageable != null)
            damageable.TakeDamage(damage, rb.velocity.normalized);

        Destroy(gameObject); // 命中任何東西（目標或地形）都銷毀
    }
}
