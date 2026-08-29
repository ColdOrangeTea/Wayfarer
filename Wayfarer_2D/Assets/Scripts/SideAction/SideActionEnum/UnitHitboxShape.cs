namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 傷害判定的形狀（UnitAttackHitbox 用）。
    /// </summary>
    public enum UnitHitboxShape
    {
        /// <summary>圓形：半徑用判定尺寸的 X。適合拳腳、爆炸這種各方向差不多的判定。</summary>
        Circle = 0,

        /// <summary>方形：寬高用判定尺寸的 X / Y。適合橫向揮砍、長矛突刺這種有明確方向的判定。</summary>
        Box = 1,
    }
}
