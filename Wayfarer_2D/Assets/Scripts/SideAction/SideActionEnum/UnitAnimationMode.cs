namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 生物的動畫播放方式。
    /// 兩種都由同一份設定表的動畫清單驅動，隨時可以切換 —— 先用序列圖把手感調出來，
    /// 之後要接特效事件 / 混合樹再烘焙成 AnimatorController 即可。
    /// </summary>
    public enum UnitAnimationMode
    {
        /// <summary>
        /// 2D 序列圖（SpriteSequenceAnimator）：把圖拖進設定表就能看到結果，不必產生 .anim 與狀態機，
        /// 改動畫不用重新烘焙 —— 開發途中最好用，也是專案既有敵人的做法。
        /// </summary>
        SpriteSequence = 0,

        /// <summary>
        /// Unity AnimatorController：由生物編輯器把序列圖烘焙成 .anim 與 .controller，
        /// UnitBrain 改用整數參數切換動畫狀態。需要 Animation Event、動畫混合或 IK 時使用。
        /// </summary>
        AnimatorController = 1,

        /// <summary>
        /// 狀態動畫對應表（UnitStateAnimationSet + UnitStateAnimationBinder）：
        /// 用「狀態機動畫編輯器」把每個狀態直接對應到一段 AnimationClip 並匯出成一份對應表，
        /// UnitBrain 依狀態名稱請 Binder 播放對應的 clip。不必烘焙 .controller，也不必在 Prefab 上掛 clip。
        /// </summary>
        StateAnimationSet = 2,
    }
}
