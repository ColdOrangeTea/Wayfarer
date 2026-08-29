using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 玩家能力管理器（功能開關的 runtime 判定中樞）：
/// 讀取角色的參數設定表（PlayerConfigData）內每個能力的開關（啟用 / 停用 / 條件解鎖），
/// 對外提供 Has(能力) 判斷此刻是否可用。各能力腳本（移動 / 跳躍 / 衝刺 / 爬牆 / 攻擊 / 投擲 /
/// 格擋 / 抓取）在動作前都會先問這裡，讓不同角色擁有獨一無二的能力組合。
///
/// 條件解鎖（觸發特定條件才擁有某些能力）：
///   - 設定表把某能力設為「條件解鎖」並填一個條件代號（unlockConditionId）。
///   - 觸發點（劇情旗標、撿到道具、達成成就…）呼叫 UnlockByCondition(條件代號)，
///     對應的能力就會在此 runtime 解鎖；也可直接用 Unlock(能力) / Lock(能力) 控制。
///   - 解鎖狀態只存在於 runtime（不寫回設定表資產），存檔 / 讀檔由後續系統決定要保留哪些解鎖。
///
/// 掛在玩家根物件上（與 PlayerController2D 同層）；設定表留空時會自動向控制器借用。
/// 沒有掛此組件、或找不到設定表時，各能力腳本一律「視為可用」以維持向後相容。
/// </summary>
public class PlayerAbilities : MonoBehaviour
{
    [Header("參數設定")]
    [Tooltip("角色參數設定表（內含每個能力的功能開關）。留空時自動向控制器借用。")]
    [SerializeField] private PlayerConfigData config;

    [Header("組件引用")]
    [Tooltip("玩家控制器（用來借設定表）。留空時自動抓同物件上的組件。")]
    [SerializeField] private PlayerController2D controller;

    // 已在 runtime 解鎖的「條件解鎖」能力（不含 Enabled / Disabled，那兩者由設定表固定）
    private readonly HashSet<PlayerAbility> conditionalUnlocked = new HashSet<PlayerAbility>();

    /// <summary>能力可用狀態變動時觸發（解鎖 / 收回）。供 UI、動畫、提示等組件更新。</summary>
    public event System.Action OnAbilitiesChanged;

    /// <summary>目前使用的參數設定表（供其他組件讀取）。</summary>
    public PlayerConfigData Config => config;

    private void Awake()
    {
        if (controller == null) controller = GetComponent<PlayerController2D>();
        if (config == null && controller != null) config = controller.Config; // 後備：向控制器借設定表

        if (config == null)
            Debug.LogWarning("[PlayerAbilities] " + name + " 缺少角色參數設定表 (PlayerConfigData)，" +
                "所有能力開關將一律視為「啟用」。請指定設定表或掛上 PlayerController2D。");
    }

    /// <summary>
    /// 此刻是否擁有某能力：
    /// 啟用 → 恆 true；停用 → 恆 false；條件解鎖 → 是否已在 runtime 解鎖。
    /// 沒有設定表時保守回傳 true（維持向後相容，不會意外鎖死既有角色）。
    /// </summary>
    public bool Has(PlayerAbility ability)
    {
        if (config == null) return true;

        switch (config.GetAbilityGate(ability).availability)
        {
            case AbilityAvailability.Enabled: return true;
            case AbilityAvailability.Disabled: return false;
            case AbilityAvailability.LockedUntilCondition: return conditionalUnlocked.Contains(ability);
            default: return true;
        }
    }

    /// <summary>此能力是否為「條件解鎖」型（需觸發條件才會擁有）。</summary>
    public bool IsConditional(PlayerAbility ability)
    {
        return config != null && config.GetAbilityGate(ability).IsConditional;
    }

    /// <summary>
    /// 依「條件代號」解鎖：把所有設為「條件解鎖」且條件代號相符的能力一次解鎖。
    /// 供劇情旗標 / 道具 / 成就等觸發點呼叫（同一代號可同時解鎖多個能力）。
    /// </summary>
    /// <returns>true = 至少解鎖了一個原本尚未解鎖的能力。</returns>
    public bool UnlockByCondition(string conditionId)
    {
        if (config == null || string.IsNullOrEmpty(conditionId)) return false;

        bool changed = false;
        foreach (PlayerAbility ability in System.Enum.GetValues(typeof(PlayerAbility)))
        {
            var gate = config.GetAbilityGate(ability);
            if (gate.IsConditional && gate.unlockConditionId == conditionId && conditionalUnlocked.Add(ability))
                changed = true;
        }

        if (changed) OnAbilitiesChanged?.Invoke();
        return changed;
    }

    /// <summary>
    /// 直接解鎖某能力（僅對「條件解鎖」型有意義；啟用 / 停用由設定表固定，不受此影響）。
    /// </summary>
    /// <returns>true = 這次確實解鎖了（原本尚未解鎖）。</returns>
    public bool Unlock(PlayerAbility ability)
    {
        if (config != null && !config.GetAbilityGate(ability).IsConditional)
        {
            Debug.LogWarning("[PlayerAbilities] " + name + " 嘗試解鎖非「條件解鎖」的能力 " + ability +
                "（其可用性由設定表的啟用 / 停用決定），已略過。");
            return false;
        }

        if (conditionalUnlocked.Add(ability))
        {
            OnAbilitiesChanged?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>收回某能力的 runtime 解鎖（僅影響「條件解鎖」型的能力）。</summary>
    /// <returns>true = 這次確實收回了（原本已解鎖）。</returns>
    public bool Lock(PlayerAbility ability)
    {
        if (conditionalUnlocked.Remove(ability))
        {
            OnAbilitiesChanged?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>清空所有 runtime 解鎖（例如重新開始一場遊戲）。</summary>
    public void ResetUnlocks()
    {
        if (conditionalUnlocked.Count == 0) return;
        conditionalUnlocked.Clear();
        OnAbilitiesChanged?.Invoke();
    }
}
