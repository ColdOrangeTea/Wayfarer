using System;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 狀態機中的「一個狀態」：這個生物現在在做什麼、播哪段動畫、什麼時候換到別的狀態。
/// 由 UnitDefinition 持有一整份清單，執行時由 UnitBrain 逐格驅動。
///
/// 設計概念（參考 Hollow Knight / Cave Story 的小怪與關底）：
///   狀態負責高階決策（待機 → 巡邏 → 追擊 → 出招 → 收招），
///   招式本身的節奏（前搖 → 判定 → 後搖）封裝在能力（UnitAbilityDefinition）裡，
///   所以「同一套狀態機換掉能力清單」就是另一隻完全不同的生物。
/// </summary>
[Serializable]
public class UnitStateDefinition
{
    [Tooltip("狀態名稱。轉場靠名稱指定目標狀態，同一份設定表內不可重複。")]
    public string stateName = "New State";

    [Tooltip("這個狀態要做什麼（待機 / 巡邏 / 追擊 / 逃跑 / 保持距離 / 跟隨隊長 / 出招 / 受擊 / 死亡 / 演出）。")]
    public UnitStateBehaviour behaviour = UnitStateBehaviour.Idle;

    [Tooltip("這個狀態播放的動畫名稱（對應設定表動畫清單裡的名稱）。留空 = 維持前一段動畫。\n" +
             "出招狀態通常留空，改由能力的三個階段各自指定動畫。")]
    public string clipName = "";

    [Tooltip("這個狀態持續多久的決定方式。待機 / 巡邏 / 追擊請用「不自己結束」，由轉場條件決定何時離開。")]
    public UnitDurationSource durationSource = UnitDurationSource.Infinite;

    [Tooltip("持續秒數（持續時間來源為「固定秒數」時生效；來源為動畫長度但找不到動畫時也會退回這個值）。")]
    [Min(0f)] public float duration = 1f;

    [Tooltip("移動速度倍率：乘在設定表的基礎速度上（巡邏用巡邏速度，追擊 / 逃跑 / 保持距離用追擊速度）。")]
    [Min(0f)] public float moveSpeedScale = 1f;

    [Tooltip("勾選 = 這個狀態會持續轉向面對目標。")]
    public bool faceTarget = true;

    [Tooltip("勾選 = 這個狀態鎖住面向（進來時朝哪邊就一直朝哪邊）。撲擊 / 衝刺途中不回頭時使用。")]
    public bool lockFacing = false;

    [Tooltip("勾選 = 這個狀態無敵（不會被扣血）。適合翻滾閃避、階段轉換的演出。")]
    public bool invulnerable = false;

    [Header("出招（行為 = 施放能力 時才有意義）")]
    [Tooltip("要施放的能力名稱。留空且下面勾選「由階段挑招」時，改由 Boss 階段的攻擊模式決定出哪一招。")]
    public string abilityName = "";

    [Tooltip("勾選 = 由目前 Boss 階段的攻擊模式挑一招可用的能力（沒有啟用階段時，從全部能力中挑可用的）。\n" +
             "取消 = 只用上面指定的那一招。")]
    public bool pickAbilityFromPhase = true;

    [Header("轉場（由上而下依序檢查，第一個成立的生效）")]
    [Tooltip("離開這個狀態的條件清單。順序 = 優先順序，可在生物編輯器裡用箭頭調整。")]
    public List<UnitTransition> transitions = new List<UnitTransition>();

    [Header("編輯器")]
    [Tooltip("在生物編輯器 / 狀態流程總覽上的顏色標示，方便一眼分辨狀態群組。不影響遊戲。")]
    public Color editorColor = new Color(0.45f, 0.62f, 0.85f);

    /// <summary>這個狀態是否會自己結束（不是「不自己結束」型）。</summary>
    public bool HasFiniteDuration => durationSource != UnitDurationSource.Infinite;

    /// <summary>
    /// 算出這個狀態實際要持續幾秒。
    /// </summary>
    /// <param name="clipDuration">對應動畫播完一輪的秒數（0 = 沒有這段動畫）。</param>
    public float ResolveDuration(float clipDuration)
    {
        switch (durationSource)
        {
            case UnitDurationSource.Fixed: return Mathf.Max(duration, 0f);
            case UnitDurationSource.FromClip: return clipDuration > 0.0001f ? clipDuration : Mathf.Max(duration, 0f);
            default: return Mathf.Infinity;
        }
    }
}

/// <summary>
/// 一條狀態轉場：條件成立時切換到指定狀態。
/// 條件所需的數字（距離 / 秒數 / 百分比 / 機率）統一放在 value，
/// 需要指定能力的條件（能力可用）則使用 abilityName。
/// </summary>
[Serializable]
public class UnitTransition
{
    [Tooltip("觸發條件。")]
    public UnitTransitionCondition condition = UnitTransitionCondition.StateFinished;

    [Tooltip("條件用到的數值：距離（世界單位）/ 秒數 / 生命百分比 / 每秒機率(%)，視條件而定。")]
    public float value = 0f;

    [Tooltip("條件為「能力可用」時要檢查的能力名稱。留空 = 任何一招可用即成立。")]
    public string abilityName = "";

    [Tooltip("勾選 = 反轉條件（例如 Grounded + 反轉 = 不在地面）。")]
    public bool invert = false;

    [Tooltip("條件成立後要切換到的狀態名稱。")]
    public string targetStateName = "";

    /// <summary>編輯器顯示用的一行文字描述（生物編輯器的流程總覽會用到）。</summary>
    public string Describe()
    {
        string body;
        switch (condition)
        {
            case UnitTransitionCondition.Always: body = "無條件"; break;
            case UnitTransitionCondition.StateFinished: body = "狀態跑完"; break;
            case UnitTransitionCondition.TimeInState: body = "停留超過 " + value.ToString("0.##") + " 秒"; break;
            case UnitTransitionCondition.TargetSpotted: body = "發現目標"; break;
            case UnitTransitionCondition.TargetLost: body = "失去目標"; break;
            case UnitTransitionCondition.TargetCloserThan: body = "距離 < " + value.ToString("0.##"); break;
            case UnitTransitionCondition.TargetFartherThan: body = "距離 > " + value.ToString("0.##"); break;
            case UnitTransitionCondition.AbilityReady:
                body = string.IsNullOrEmpty(abilityName) ? "任一招可用" : "「" + abilityName + "」可用"; break;
            case UnitTransitionCondition.HpBelowPercent: body = "HP < " + value.ToString("0.#") + "%"; break;
            case UnitTransitionCondition.HpAbovePercent: body = "HP > " + value.ToString("0.#") + "%"; break;
            case UnitTransitionCondition.Grounded: body = "在地面"; break;
            case UnitTransitionCondition.BlockedAhead: body = "前方是牆 / 懸崖"; break;
            case UnitTransitionCondition.DamagedSinceEnter: body = "被打過"; break;
            case UnitTransitionCondition.PhaseChanged: body = "階段剛切換"; break;
            case UnitTransitionCondition.RandomChance: body = "每秒 " + value.ToString("0.#") + "% 機率"; break;
            case UnitTransitionCondition.LeaderFartherThan: body = "離隊長 > " + value.ToString("0.##"); break;
            default: body = condition.ToString(); break;
        }

        string prefix = invert ? "非（" + body + "）" : body;
        string target = string.IsNullOrEmpty(targetStateName) ? "（未指定狀態）" : targetStateName;
        return prefix + " → " + target;
    }
}
