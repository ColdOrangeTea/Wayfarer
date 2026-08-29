using System;
using UnityEngine;

namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 單一能力的「功能開關」設定：可用性（啟用 / 停用 / 條件解鎖）與條件解鎖用的條件代號。
    /// 由 PlayerConfigData 內每個能力各持有一份，讓企劃在設定表上就能決定角色能力組合，不需改程式。
    ///
    /// 條件解鎖：availability 設為 LockedUntilCondition 時，角色一開始沒有此能力，
    /// 直到 runtime 呼叫 PlayerAbilities.UnlockByCondition(unlockConditionId) 才解鎖
    /// （可對應劇情旗標、撿到道具、達成成就…等觸發點）。
    /// </summary>
    [Serializable]
    public struct PlayerAbilityGate
    {
        [Tooltip("此能力的可用性：啟用（一開始就有）/ 停用（永遠沒有）/ 條件解鎖（觸發條件後才有）。")]
        public AbilityAvailability availability;

        [Tooltip("條件解鎖用的條件代號（字串 ID）。availability 為「條件解鎖」時才有意義：\n" +
                 "runtime 呼叫 PlayerAbilities.UnlockByCondition(此代號) 即解鎖此能力。\n" +
                 "可用於劇情旗標、道具、成就等；留空代表只能由程式直接 Unlock(能力) 解鎖。")]
        public string unlockConditionId;

        /// <summary>是否為「一開始就啟用」。</summary>
        public bool InnatelyEnabled => availability == AbilityAvailability.Enabled;

        /// <summary>是否為「條件解鎖」（需觸發條件才擁有）。</summary>
        public bool IsConditional => availability == AbilityAvailability.LockedUntilCondition;

        /// <summary>建立一個指定可用性的開關（條件代號可選）。</summary>
        public static PlayerAbilityGate Of(AbilityAvailability availability, string unlockConditionId = "")
        {
            return new PlayerAbilityGate { availability = availability, unlockConditionId = unlockConditionId };
        }
    }
}
