namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 能力各階段（前搖 / 判定 / 後搖）的移動意圖。
    /// 招式的位移感就是靠這個做出來的：前搖微微後撤（拉弓）、判定往前撲、後搖煞停不動。
    /// </summary>
    public enum UnitMoveIntent
    {
        /// <summary>煞停在原地（速度直接歸零，做得出「唰」一聲停住的預備動作）。</summary>
        Hold = 0,

        /// <summary>不干涉：維持目前的速度（想保留慣性 / 滑步時用）。</summary>
        Keep = 1,

        /// <summary>朝面向前方移動（速度用該階段的移動速度）。</summary>
        Forward = 2,

        /// <summary>朝面向後方移動（後撤步、擊退自己）。</summary>
        Backward = 3,

        /// <summary>朝目標移動（會追著目標修正方向）。</summary>
        TowardTarget = 4,

        /// <summary>遠離目標（拉開距離）。</summary>
        AwayFromTarget = 5,

        /// <summary>往目標方向跳撲（一次性給水平 + 向上初速，之後交給重力做拋物線）。</summary>
        LeapTowardTarget = 6,
    }
}
