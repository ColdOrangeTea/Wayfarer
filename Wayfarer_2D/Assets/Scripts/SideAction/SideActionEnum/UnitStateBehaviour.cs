namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 狀態機中「一個狀態要做什麼」的行為原型。
    /// 狀態負責高階決策（待機 / 巡邏 / 追擊 / 逃跑 / 出招…），
    /// 招式本身的節奏（前搖 → 判定 → 後搖）則封裝在能力（UnitAbilityDefinition）裡。
    /// </summary>
    public enum UnitStateBehaviour
    {
        Idle = 0,          // 原地待機
        Patrol = 1,        // 以出生點為中心來回巡邏（撞牆 / 懸崖會轉身）
        Chase = 2,         // 朝目標移動，接近到停止距離就停下
        Flee = 3,          // 遠離目標（怕生的生物、殘血逃跑）
        KeepDistance = 4,  // 保持理想距離：太近後退、太遠前進（遠程射手、風箏戰法）
        FollowLeader = 5,  // 跟隨隊長（AI 隊友；超過跟隨距離才移動）
        UseAbility = 6,    // 施放能力（指定一招，或由 Boss 階段的攻擊模式挑招）
        Hurt = 7,          // 受擊硬直
        Dead = 8,          // 死亡
        Intro = 9,         // 登場 / 階段轉換演出（原地不動，可設為無敵）
    }
}
