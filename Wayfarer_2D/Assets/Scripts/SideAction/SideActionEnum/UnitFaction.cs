namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 生物的陣營。決定「誰是敵人」——UnitBrain 自動尋找目標時只會鎖定敵對陣營。
    ///
    /// Player：玩家方（AI 隊友）。敵人 = Enemy 陣營的生物；跟隨的隊長 = 場景中的玩家。
    /// Enemy ：敵方。敵人 = 玩家本人與 Player 陣營的隊友。
    /// Neutral：中立（村民、環境生物）。不會主動把任何人當敵人，被打才會依狀態機反應。
    /// </summary>
    public enum UnitFaction
    {
        Enemy = 0,    // 敵方（預設：新生物多半是敵人）
        Player = 1,   // 玩家方（AI 隊友）
        Neutral = 2,  // 中立
    }
}
