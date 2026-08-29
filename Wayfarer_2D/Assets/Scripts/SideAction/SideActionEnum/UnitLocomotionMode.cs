namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 生物的移動方式。同一套狀態機 / 能力系統，靠這個開關切換「怎麼把移動意圖變成實際位移」，
    /// 所以走路的人、盤旋的鳥、跳著前進的史萊姆、固定不動的砲台可以共用全部 AI 邏輯。
    /// </summary>
    public enum UnitLocomotionMode
    {
        /// <summary>地面行走：吃重力，水平加速度式移動，會偵測牆壁與懸崖（Hollow Knight 的一般小怪）。</summary>
        GroundWalker = 0,

        /// <summary>飛行：不吃重力，可自由上下移動，會維持在目標上方指定高度並上下浮動（鳥、幽靈）。</summary>
        Flyer = 1,

        /// <summary>跳躍前進：吃重力，只有著地時能起跳，空中僅有少量控制（青蛙、史萊姆）。</summary>
        Hopper = 2,

        /// <summary>固定不動：完全不移動，只轉向與施放能力（砲台、機關、種在地上的植物）。</summary>
        Stationary = 3,
    }
}
