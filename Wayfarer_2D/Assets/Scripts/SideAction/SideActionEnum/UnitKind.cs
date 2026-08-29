namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 生物的種類標籤（UnitDefinition 用）。
    /// 只影響編輯器上的分類、圖示與預設範本，不影響執行時邏輯 ——
    /// 實際行為一律由狀態機、能力與移動模式決定，所以同一個標籤底下也能做出完全不同的生物。
    /// </summary>
    public enum UnitKind
    {
        Humanoid = 0,   // 人型（士兵、盜賊、村民）
        Beast = 1,      // 野獸（四足、爬行）
        Flying = 2,     // 飛行生物（鳥、蟲、幽靈）
        Ally = 3,       // AI 隊友（跟隨玩家並協同作戰）
        Boss = 4,       // 頭目（多階段行為模式）
        Critter = 5,    // 小型雜兵 / 環境生物
        Turret = 6,     // 固定不動的砲台 / 機關
    }
}
