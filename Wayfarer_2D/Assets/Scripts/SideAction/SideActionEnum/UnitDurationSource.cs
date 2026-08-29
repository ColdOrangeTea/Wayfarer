namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 一段狀態 / 能力階段「持續多久」的決定方式。
    /// 動畫還沒畫好時先用秒數把節奏調出來，美術完成後改成 FromClip，時間點就會完全對上畫面。
    /// </summary>
    public enum UnitDurationSource
    {
        /// <summary>用設定的秒數。</summary>
        Fixed = 0,

        /// <summary>用對應動畫播完一輪的長度（幀數 ÷ 幀率）；找不到動畫時自動退回設定的秒數。</summary>
        FromClip = 1,

        /// <summary>不自己結束：一直待在這個狀態，直到某條轉場條件成立（待機 / 巡邏 / 追擊用）。</summary>
        Infinite = 2,
    }
}
