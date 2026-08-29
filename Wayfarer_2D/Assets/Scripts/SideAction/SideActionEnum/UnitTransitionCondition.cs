namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 狀態轉場的觸發條件。每個狀態的轉場清單由上而下依序檢查，第一個成立的生效，
    /// 所以「清單順序 = 優先順序」（在生物編輯器裡可以用箭頭調整順序）。
    /// 每條轉場都可以勾「反轉條件」，例如「不在地面」= Grounded + 反轉。
    /// </summary>
    public enum UnitTransitionCondition
    {
        /// <summary>無條件立刻成立（做「播完演出就走」的接續，或當成最後的保底轉場）。</summary>
        Always = 0,

        /// <summary>目前狀態跑完了（固定秒數 / 動畫長度走完，或能力整套施放完畢）。</summary>
        StateFinished = 1,

        /// <summary>待在此狀態已超過「數值」秒。</summary>
        TimeInState = 2,

        /// <summary>發現目標（進入偵測範圍且通過視線 / 面向檢查）。</summary>
        TargetSpotted = 3,

        /// <summary>失去目標（超出脫離範圍、目標死亡或消失）。</summary>
        TargetLost = 4,

        /// <summary>與目標的距離小於「數值」。</summary>
        TargetCloserThan = 5,

        /// <summary>與目標的距離大於「數值」。</summary>
        TargetFartherThan = 6,

        /// <summary>指定能力可以用了（冷卻完畢、距離與地面條件都符合）。能力名稱留空 = 任何一招可用即成立。</summary>
        AbilityReady = 7,

        /// <summary>自身生命低於「數值」%（殘血逃跑、狂暴化）。</summary>
        HpBelowPercent = 8,

        /// <summary>自身生命高於「數值」%。</summary>
        HpAbovePercent = 9,

        /// <summary>站在地面上。</summary>
        Grounded = 10,

        /// <summary>前方走不過去（撞牆，或站在地面時前方是懸崖）。</summary>
        BlockedAhead = 11,

        /// <summary>進入此狀態後被打過（做出「被打斷就換招」的反應）。</summary>
        DamagedSinceEnter = 12,

        /// <summary>Boss 階段剛剛切換（配合階段進場演出使用）。</summary>
        PhaseChanged = 13,

        /// <summary>隨機：每秒有「數值」%的機率成立（讓行為不要太好預測）。</summary>
        RandomChance = 14,

        /// <summary>與隊長的距離大於「數值」（AI 隊友跟不上時用）。</summary>
        LeaderFartherThan = 15,
    }
}
