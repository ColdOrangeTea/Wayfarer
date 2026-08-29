using System.Collections;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 可受擊組件：掛在任何可被揮砍 / 投擲物命中的物件上（訓練假人、敵人、可破壞物）。
/// 受擊時閃色提示並廣播 onDamaged；HP 歸零時廣播 onDied，預設隱藏物件。
/// 勾選 invincible 可作為不會死亡的訓練假人（仍有受擊回饋）。
/// 取消勾選 deactivateOnDeath 則死亡後物件會留在場上，交給 onDied 的接收者播死亡演出
/// （例如布娃娃敵人要癱軟落地，物件被停用就沒有物理了）。
/// 由多個部位組成的角色（布娃娃）不指定 spriteRenderer 時，會自動蒐集全身的 SpriteRenderer 一起閃。
/// 同物件（或子物件）上有實作 IDamageBlocker 的組件時（例如玩家格檔 PlayerBlock），
/// 會在扣血前先讓它嘗試擋下這次攻擊；完全擋下則不扣血也不閃色，改為廣播 onBlocked。
/// onDamaged / onDied / onBlocked 為 UnityEvent，可在 Inspector 掛接音效、特效、掉落物等後續功能。
/// </summary>
public class Damageable : MonoBehaviour
{
    [Header("生命")]
    [Tooltip("最大生命值。")]
    [Min(1)] [SerializeField] private int maxHp = 5;

    [Tooltip("勾選 = 無敵（有受擊回饋但不扣血，適合訓練假人）。")]
    [SerializeField] private bool invincible = false;

    [Tooltip("勾選 = 死亡時直接隱藏物件（預設）。布娃娃等需要死亡演出的角色請取消勾選，改由 onDied 的接收者處理。")]
    [SerializeField] private bool deactivateOnDeath = true;

    [Header("受擊回饋")]
    [Tooltip("受擊時閃爍用的顯示組件。未指定時自動抓取自身與所有子物件的 SpriteRenderer（多部位角色會整體一起閃）。")]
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

    [Tooltip("攻擊被格檔 / 護盾攔下時廣播（參數 = 被擋下的原始傷害值）。")]
    public UnityEvent<int> onBlocked;

    private int currentHp;
    private IDamageBlocker[] blockers;        // 傷害攔截器（格檔 / 護盾），Awake 自動蒐集
    private SpriteRenderer[] flashRenderers; // 實際參與閃爍的顯示組件（單一或全身）
    private Color[] baseColors;              // 各顯示組件的原始顏色
    private Coroutine flashRoutine;

    /// <summary>當前生命值。</summary>
    public int CurrentHp => currentHp;

    /// <summary>最大生命值（供 UI 血條、AI 判斷生命百分比使用）。</summary>
    public int MaxHp => maxHp;

    /// <summary>是否已死亡（HP 歸零）。</summary>
    public bool IsDead => currentHp <= 0;

    /// <summary>最後一次受擊的方向（單位向量）。供死亡演出決定往哪個方向倒 / 噴飛。</summary>
    public Vector2 LastHitDirection { get; private set; }

    private void Awake()
    {
        currentHp = maxHp;

        // 傷害攔截器（如玩家的 PlayerBlock 格檔）：實作 IDamageBlocker 就自動接上，不需手動綁定
        blockers = GetComponentsInChildren<IDamageBlocker>(true);

        // 指定了單一顯示組件就只閃它；沒指定則整組一起閃（布娃娃等多部位角色）
        flashRenderers = spriteRenderer != null
            ? new[] { spriteRenderer }
            : GetComponentsInChildren<SpriteRenderer>();

        if (flashRenderers == null || flashRenderers.Length == 0)
        {
            flashRenderers = new SpriteRenderer[0];
            Debug.LogWarning("[Damageable] " + name + " 找不到 SpriteRenderer，受擊時將沒有閃爍效果。");
        }

        baseColors = new Color[flashRenderers.Length];
        for (int i = 0; i < flashRenderers.Length; i++)
            if (flashRenderers[i] != null) baseColors[i] = flashRenderers[i].color;
    }

    /// <summary>
    /// 受到傷害：閃色回饋 + 廣播事件；非無敵時扣血，HP 歸零則死亡。
    /// 身上有傷害攔截器（IDamageBlocker，例如玩家格檔 PlayerBlock）時，會先讓它有機會擋下這次攻擊。
    /// </summary>
    /// <param name="damage">傷害值。</param>
    /// <param name="hitDirection">受擊方向（攻擊者 → 受擊者；供格檔判定、擊退 / 特效方向使用）。</param>
    public void TakeDamage(int damage, Vector2 hitDirection)
    {
        if (currentHp <= 0) return; // 已死亡，不重複處理

        if (hitDirection.sqrMagnitude > 0.0001f) LastHitDirection = hitDirection.normalized;

        // 格檔 / 護盾攔截：在扣血與受擊回饋之前處理（完全擋下時不閃色、不扣血）
        int originalDamage = damage;
        if (TryBlock(ref damage, hitDirection))
        {
            onBlocked?.Invoke(originalDamage);
            if (damage <= 0) return;
        }

        // 受擊閃爍
        if (flashRenderers != null && flashRenderers.Length > 0)
        {
            if (flashRoutine != null) StopCoroutine(flashRoutine);
            flashRoutine = StartCoroutine(FlashRoutine());
        }

        onDamaged?.Invoke(damage);

        if (invincible) return;

        currentHp -= damage;
        if (currentHp <= 0) Die();
    }

    /// <summary>
    /// 回復生命值（不會超過最大值）。供治療能力、補血道具、Boss 階段回血使用。
    /// 已經死亡的對象不會被治療復活（復活請改用重生流程）。
    /// </summary>
    /// <param name="amount">回復量；小於等於 0 時不做任何事。</param>
    /// <returns>實際回復的生命值。</returns>
    public int Heal(int amount)
    {
        if (amount <= 0 || currentHp <= 0) return 0;

        int healed = Mathf.Min(amount, maxHp - currentHp);
        currentHp += healed;
        return healed;
    }

    /// <summary>
    /// 詢問身上的傷害攔截器（格檔 / 護盾）是否擋下這次攻擊；擋下時把 damage 換成攔截後的剩餘傷害。
    /// </summary>
    /// <returns>true = 被攔下（剩餘傷害可能仍大於 0，代表只擋掉一部分）。</returns>
    private bool TryBlock(ref int damage, Vector2 hitDirection)
    {
        if (blockers == null) return false;

        foreach (var blocker in blockers)
        {
            if (blocker == null) continue;
            // 已被銷毀或停用的攔截組件不生效（例如死亡 / 過場時關掉的格檔）
            if (blocker is Behaviour behaviour && (behaviour == null || !behaviour.isActiveAndEnabled)) continue;
            if (!blocker.TryBlockDamage(damage, hitDirection, out int remaining)) continue;

            damage = Mathf.Max(remaining, 0);
            return true;
        }
        return false;
    }

    private void Die()
    {
        // 死亡瞬間先把閃色還原，避免屍體永遠停在受擊色
        if (flashRoutine != null)
        {
            StopCoroutine(flashRoutine);
            flashRoutine = null;
            RestoreColors();
        }

        onDied?.Invoke();

        // 預設行為：隱藏。需要死亡演出（例如布娃娃癱軟）時取消勾選 deactivateOnDeath，
        // 物件會留在場上，由 onDied 的接收者接手處理。
        if (deactivateOnDeath) gameObject.SetActive(false);
    }

    private IEnumerator FlashRoutine()
    {
        for (int i = 0; i < flashRenderers.Length; i++)
            if (flashRenderers[i] != null) flashRenderers[i].color = flashColor;

        yield return new WaitForSeconds(flashDuration);

        RestoreColors();
        flashRoutine = null;
    }

    /// <summary>把所有閃爍用顯示組件的顏色還原成原始顏色。</summary>
    private void RestoreColors()
    {
        for (int i = 0; i < flashRenderers.Length; i++)
            if (flashRenderers[i] != null) flashRenderers[i].color = baseColors[i];
    }
}
