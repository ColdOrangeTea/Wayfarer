namespace Assets.Scripts.SideAction
{
    /// <summary>
    /// 彈力球的重量決定方式（BouncyBallConfigData 用）。
    /// 分成兩種是因為「調大小」時，多數情況會希望重量跟著變，但有時又想要保齡球 / 氣球那種違反直覺的手感。
    /// </summary>
    public enum BallMassMode
    {
        /// <summary>
        /// 直接指定質量：不管球多大多小，質量都是設定表上的固定值。
        /// 可做出「超大但很輕（海灘球）」或「超小但很重（鉛珠）」的對比。
        /// </summary>
        FixedMass = 0,

        /// <summary>
        /// 依密度自動換算：質量 = 密度 × π × 半徑²（2D 的「面積」即體積）。
        /// 大球自然比小球重，撞在一起的推擠結果最符合直覺 —— 預設值。
        /// </summary>
        ByDensity = 1,
    }
}
