using System.Collections;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 可受擊組件：掛在任何可被揮砍 / 投擲物命中的物件上（訓練假人、敵人、可破壞物）。
/// 受擊時閃色提示並廣播 onDamaged；HP 歸零時廣播 onDied 並隱藏物件。
/// 勾選 invincible 可作為不會死亡的訓練假人（仍有受擊回饋）。
/// onDamaged / onDied 為 UnityEvent，可在 Inspector 掛接音效、特效、掉落物等後續功能。
/// </summary>
public class Damageable : MonoBehaviour
{
    [Header("生命")]
    [Tooltip("最大生命值。")]
    [Min(1)] [SerializeField] private int maxHp = 5;

    [Tooltip("勾選 = 無敵（有受擊回饋但不扣血，適合訓練假人）。")]
    [SerializeField] private bool invincible = false;

    [Header("受擊回饋")]
    [Tooltip("受擊時閃爍用的顯示組件。未指定時自動抓取子物件的 SpriteRenderer。")]
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Tooltip("受擊閃爍的顏色。")]
    [SerializeField] private Color flashColor = new Color(1f, 0.35f, 0.3f);

    [Tooltip("受擊閃爍的持續秒數。")]
    [Min(0.02f)] [SerializeField] private float flashDuration = 0.12f;

    [Header("事件（可掛接音效 / 特效 / 掉落物）")]
    [Tooltip("受擊時廣播（參數 = 受到的傷害值）。")]
    public UnityEvent<int> onDamaged;

    [Tooltip("HP 歸零死亡時廣播。")]
    public UnityEvent onDied;

    private int currentHp;
    private Color baseColor;
    private Coroutine flashRoutine;

    /// <summary>當前生命值。</summary>
    public int CurrentHp => currentHp;

    private void Awake()
    {
        currentHp = maxHp;
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null) baseColor = spriteRenderer.color;
        else Debug.LogWarning("[Damageable] " + name + " 找不到 SpriteRenderer，受擊時將沒有閃爍效果。");
    }

    /// <summary>
    /// 受到傷害：閃色回饋 + 廣播事件；非無敵時扣血，HP 歸零則死亡。
    /// </summary>
    /// <param name="damage">傷害值。</param>
    /// <param name="hitDirection">受擊方向（保留給擊退 / 特效方向等擴充使用）。</param>
    public void TakeDamage(int damage, Vector2 hitDirection)
    {
        if (currentHp <= 0) return; // 已死亡，不重複處理

        // 受擊閃爍
        if (spriteRenderer != null)
        {
            if (flashRoutine != null) StopCoroutine(flashRoutine);
            flashRoutine = StartCoroutine(FlashRoutine());
        }

        onDamaged?.Invoke(damage);

        if (invincible) return;

        currentHp -= damage;
        if (currentHp <= 0) Die();
    }

    private void Die()
    {
        onDied?.Invoke();
        gameObject.SetActive(false); // 預設行為：隱藏；可由 onDied 掛接死亡演出後再處理
    }

    private IEnumerator FlashRoutine()
    {
        spriteRenderer.color = flashColor;
        yield return new WaitForSeconds(flashDuration);
        spriteRenderer.color = baseColor;
        flashRoutine = null;
    }
}
