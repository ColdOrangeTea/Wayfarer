namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// Boss 階段的切換條件。階段清單由上到下依序檢查，成立就切到那個階段（不會往回退）。
    /// </summary>
    public enum UnitPhaseTrigger
    {
        /// <summary>生命低於「觸發數值」%（最常見的 Boss 分階段方式）。</summary>
        HpBelowPercent = 0,

        /// <summary>戰鬥開始後經過「觸發數值」秒。</summary>
        TimeElapsed = 1,

        /// <summary>目前階段已經出招「觸發數值」次（打完一輪招式表就進下一階段）。</summary>
        AbilityUseCount = 2,

        /// <summary>只由程式呼叫 UnitBrain.EnterPhase() 進入（劇情演出、關卡腳本控制）。</summary>
        Manual = 3,
    }
}
