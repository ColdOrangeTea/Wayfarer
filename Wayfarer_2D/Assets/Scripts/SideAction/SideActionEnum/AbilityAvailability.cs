namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 單一能力的可用性（功能開關的三態）。
    ///
    /// 注意：Enabled 特意設為 0，讓「既有的參數設定表資產」在新增能力開關欄位後，
    /// 反序列化預設值（0）會是「啟用」，維持向後相容 —— 舊角色不會突然失去所有能力。
    /// </summary>
    public enum AbilityAvailability
    {
        Enabled = 0,              // 啟用：角色一開始就擁有此能力
        Disabled = 1,             // 停用：角色永遠沒有此能力
        LockedUntilCondition = 2, // 條件解鎖：預設沒有，觸發指定條件（unlockConditionId）後才擁有
    }
}
