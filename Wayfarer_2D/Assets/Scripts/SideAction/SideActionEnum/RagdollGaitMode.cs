namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 布娃娃敵人的步態模式（決定 RagdollEnemyController 用哪一套走路姿勢演算法）。
    /// 同一具骨架、同一個控制器，只靠參數設定表切換，所以殭屍與正常人可以共用所有 AI / 踢擊 / 死亡邏輯。
    /// </summary>
    public enum RagdollGaitMode
    {
        /// <summary>
        /// 殭屍拖行：大腿以正弦波前後擺、膝蓋永遠半彎，相位只跟「速度比例」走。
        /// 腳不會真的踩在地上（會滑步），看起來鬆垮拖沓 —— 這是最初的布娃娃敵人手感。
        /// </summary>
        Zombie = 0,

        /// <summary>
        /// 正常行走：相位由「實際位移」推進（支撐腳踩住地面不打滑），
        /// 落腳點用二連桿 IK 反解大腿 / 膝蓋角度，支撐腿伸直、擺盪腿抬起跨步，
        /// 骨盆隨步伐上下起伏，手臂與腿反向自然擺動。
        /// </summary>
        Walk = 1,
    }
}
