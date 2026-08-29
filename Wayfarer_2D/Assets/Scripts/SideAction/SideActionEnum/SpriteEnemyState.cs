namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 序列圖敵人（SpriteEnemyController）的行為狀態。
    /// 攻擊刻意拆成四個階段，做出「先停在原地 → 微微往後拉開 → 往前撲擊 → 收招」的節奏，
    /// 每個階段都對應一段獨立的 2D 序列圖動畫，方便美術分別繪製。
    /// </summary>
    public enum SpriteEnemyState
    {
        Idle = 0,             // 原地待機
        Patrol = 1,           // 在出生點附近來回巡邏
        Chase = 2,            // 發現目標，走過去
        AttackAnticipate = 3, // 攻擊第 1 階段：煞停在原地蓄力（預備動作）
        AttackBackstep = 4,   // 攻擊第 2 階段：微微往後位移（拉弓感）
        AttackLunge = 5,      // 攻擊第 3 階段：往前撲擊（判定生效）
        AttackRecover = 6,    // 攻擊第 4 階段：收招後搖
        Hurt = 7,             // 受擊硬直
        Dead = 8,             // 死亡
    }
}
