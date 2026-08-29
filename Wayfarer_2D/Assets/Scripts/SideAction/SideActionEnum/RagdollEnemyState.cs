namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 布娃娃敵人的行為狀態。此敵人沒有蹲下姿勢（設計上只有移動 / 跳躍 / 踢擊）。
    /// </summary>
    public enum RagdollEnemyState
    {
        Idle = 0,     // 原地待機（微幅晃動）
        Patrol = 1,   // 在出生點附近來回巡邏
        Chase = 2,    // 發現目標，追過去
        Kick = 3,     // 踢擊中（收腿 → 踢出 → 收回）
        Stagger = 4,  // 受擊硬直（全身驅動力大幅下降，看起來被打得東倒西歪）
        Dead = 5,     // 死亡（完全放棄驅動，癱軟在地）
    }
}
