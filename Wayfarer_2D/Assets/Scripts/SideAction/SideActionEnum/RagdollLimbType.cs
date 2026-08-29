namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 布娃娃角色的身體部位（火柴人骨架）。
    /// 順序即 RagdollBody2D 內部查表的索引順序，Editor 生成工具會依此順序填入部位。
    /// Front / Back 指的是「面向方向的前腳 / 後腳」（前側部位畫在身體前面）。
    /// </summary>
    public enum RagdollLimbType
    {
        Hip = 0,            // 骨盆（核心，移動與平衡的施力點）
        Torso = 1,          // 軀幹
        Head = 2,           // 頭（圓形）
        ArmUpperFront = 3,  // 前側上臂
        ArmLowerFront = 4,  // 前側前臂
        ArmUpperBack = 5,   // 後側上臂
        ArmLowerBack = 6,   // 後側前臂
        LegUpperFront = 7,  // 前側大腿（踢擊用）
        LegLowerFront = 8,  // 前側小腿（踢擊判定掛在這）
        LegUpperBack = 9,   // 後側大腿
        LegLowerBack = 10,  // 後側小腿
    }
}
