namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 玩家可被「功能開關」控制的能力清單。
    /// 每個角色的參數設定表（PlayerConfigData）都能各自決定哪些能力啟用 / 停用 / 條件解鎖，
    /// 讓不同角色擁有獨一無二的能力組合；runtime 由 PlayerAbilities 依設定與解鎖進度判定是否可用。
    /// </summary>
    public enum PlayerAbility
    {
        Move = 0,          // 基本水平移動（走 / 跑）
        Jump = 1,          // 跳躍（含可變跳躍高度、土狼時間）
        Crouch = 2,        // 趴下（低姿勢、鑽矮通道）
        Dash = 3,          // 衝刺（含空中衝刺）
        WallInteract = 4,  // 爬牆：趴牆滑落 + 蹬牆跳
        MeleeAttack = 5,   // 近身揮砍
        Throw = 6,         // 投擲投擲物
        Block = 7,         // 格擋
        Grab = 8,          // 抓取與丟出場景物件
    }
}
