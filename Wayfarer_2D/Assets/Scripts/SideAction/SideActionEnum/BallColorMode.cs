namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 彈力球的配色方式（BouncyBallConfigData 用）。
    /// 球池裡幾十顆球疊在一起時，顏色有差異才看得出各顆球的碰撞與滾動。
    /// </summary>
    public enum BallColorMode
    {
        /// <summary>全部使用設定表上的 baseColor 單一顏色。</summary>
        Fixed = 0,

        /// <summary>從設定表的調色盤（palette）隨機抽一個顏色 —— 預設值，顏色最協調。</summary>
        RandomFromPalette = 1,

        /// <summary>隨機色相（飽和度與亮度沿用 baseColor），顏色最繽紛但比較雜。</summary>
        RandomHue = 2,
    }
}
