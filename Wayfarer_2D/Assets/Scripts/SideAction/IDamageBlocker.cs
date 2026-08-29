using UnityEngine;

/// <summary>
/// 傷害攔截器介面：讓「格檔 / 護盾 / 反擊」之類的組件在 Damageable 真正扣血前先攔下傷害。
/// 掛在 Damageable 同一物件（或其子物件）上並實作本介面的組件，會由 Damageable 於 Awake 自動蒐集接上，
/// 不需要在 Inspector 手動綁定。
///
/// 典型實作：PlayerBlock（玩家格檔——擋下面向前方一定角度內的攻擊，並把自己彈開）。
/// </summary>
public interface IDamageBlocker
{
    /// <summary>
    /// 嘗試攔下這次傷害。實作方需自行判斷「現在是否處於可攔截狀態」與「攻擊來向是否在防禦範圍內」。
    /// </summary>
    /// <param name="damage">原始傷害值。</param>
    /// <param name="hitDirection">受擊方向（攻擊者 → 受擊者的向量；零向量 = 方向不明）。</param>
    /// <param name="remainingDamage">攔截後仍要吃下的傷害（0 = 完全擋下）。</param>
    /// <returns>true = 這次攻擊被攔下（Damageable 會改用 remainingDamage 結算並廣播 onBlocked）。</returns>
    bool TryBlockDamage(int damage, Vector2 hitDirection, out int remainingDamage);
}
