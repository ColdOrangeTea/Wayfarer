namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// Boss 階段的出招順序（攻擊模式）。決定這個階段從可用招式裡「怎麼挑下一招」。
    /// </summary>
    public enum UnitPatternOrder
    {
        /// <summary>照清單順序輪流出招（固定招式表，玩家背得起來，適合可被完全破解的關底）。</summary>
        Sequence = 0,

        /// <summary>依權重隨機（每招的權重在能力設定裡調），同一招可能連續出現。</summary>
        RandomWeighted = 1,

        /// <summary>依權重隨機，但不會連續出同一招（最常用：有變化又不會卡在同一招）。</summary>
        RandomNoRepeat = 2,
    }
}
