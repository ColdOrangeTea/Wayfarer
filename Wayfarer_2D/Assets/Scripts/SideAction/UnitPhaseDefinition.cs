using System;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// Boss 的一個階段：什麼時候進入這個階段、進場要演什麼、這階段能用哪幾招、
/// 出招順序（固定招式表 / 隨機）以及整體強度倍率。
///
/// 設計概念：階段不是換一隻新的 Boss，而是「同一份狀態機換一組招式表與倍率」——
/// 玩家已經學會的移動規則仍然成立，但招式組合與節奏改變，壓力隨階段升高。
/// 階段清單由上到下依序檢查，成立就切過去，且不會往回退。
/// </summary>
[Serializable]
public class UnitPhaseDefinition
{
    [Tooltip("階段名稱（例如「第一階段：試探」）。只用於編輯器顯示與事件廣播。")]
    public string phaseName = "Phase";

    [Tooltip("進入這個階段的條件。")]
    public UnitPhaseTrigger trigger = UnitPhaseTrigger.HpBelowPercent;

    [Tooltip("條件用的數值：生命百分比(%) / 秒數 / 出招次數，視條件而定。")]
    public float triggerValue = 100f;

    [Header("進場演出")]
    [Tooltip("切進這個階段時要進入的狀態名稱（通常是一段大吼 / 變身演出）。留空 = 不做特別演出，維持目前狀態。")]
    public string enterStateName = "";

    [Tooltip("勾選 = 進場演出期間無敵（避免玩家用一套連段跳過整個階段）。")]
    public bool invulnerableWhileEntering = true;

    [Tooltip("進場時回復的生命值（0 = 不回血）。做「補血再戰」的階段時使用。")]
    [Min(0)] public int healOnEnter = 0;

    [Tooltip("進場瞬間生成的特效 Prefab（可留空）。生成在生物身上。")]
    public GameObject enterEffectPrefab;

    [Header("招式表")]
    [Tooltip("這個階段可以使用的能力名稱清單。留空 = 這階段可以用全部（未被停用 / 已解鎖的）能力。")]
    public List<string> abilityNames = new List<string>();

    [Tooltip("出招順序：照清單輪流 / 依權重隨機 / 依權重隨機但不連續重複。")]
    public UnitPatternOrder patternOrder = UnitPatternOrder.RandomNoRepeat;

    [Header("強度倍率（乘在設定表的基礎數值上）")]
    [Tooltip("移動速度倍率。")]
    [Min(0.1f)] public float moveSpeedMultiplier = 1f;

    [Tooltip("傷害倍率（所有能力的傷害都會乘上這個值，四捨五入取整）。")]
    [Min(0.1f)] public float damageMultiplier = 1f;

    [Tooltip("冷卻倍率（<1 = 出招更密集）。")]
    [Min(0.05f)] public float cooldownMultiplier = 1f;

    [Tooltip("受擊硬直倍率（<1 = 更難被打斷，0 = 完全霸體）。")]
    [Min(0f)] public float staggerMultiplier = 1f;

    /// <summary>這個階段是否限定招式表（false = 可用全部能力）。</summary>
    public bool HasAbilityList => abilityNames != null && abilityNames.Count > 0;

    /// <summary>指定名稱的能力在這個階段能不能用。</summary>
    public bool AllowsAbility(string name)
    {
        if (!HasAbilityList) return true;
        if (string.IsNullOrEmpty(name)) return false;

        foreach (string entry in abilityNames)
            if (entry == name) return true;

        return false;
    }

    /// <summary>編輯器顯示用的一行條件描述。</summary>
    public string DescribeTrigger()
    {
        switch (trigger)
        {
            case UnitPhaseTrigger.HpBelowPercent: return "HP 低於 " + triggerValue.ToString("0.#") + "%";
            case UnitPhaseTrigger.TimeElapsed: return "戰鬥開始 " + triggerValue.ToString("0.#") + " 秒後";
            case UnitPhaseTrigger.AbilityUseCount: return "本階段出招 " + Mathf.RoundToInt(triggerValue) + " 次後";
            default: return "由程式呼叫 EnterPhase() 進入";
        }
    }
}
