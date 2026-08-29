using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 地形查詢的結果。這是純資料，物理層讀完即用，不保留參考。
    /// </summary>
    public struct GroundHit
    {
        /// <summary>是否命中地面。</summary>
        public bool Hit;
        /// <summary>命中點世界座標。</summary>
        public Vector3 Point;
        /// <summary>命中點法線。</summary>
        public Vector3 Normal;
        /// <summary>從查詢原點到命中點的距離。</summary>
        public float Distance;
    }

    /// <summary>
    /// 地形查詢介面。把「碰撞查詢」抽象在此後面，方便日後從 3D Physics 換成 2D 或 tilemap 實作，
    /// 而不動到 Verlet 求解器。注意：這裡只做「查詢」，不使用任何內建動力學模擬。
    /// </summary>
    public interface IEnvironmentProbe
    {
        /// <summary>
        /// 從 <paramref name="origin"/> 沿 <paramref name="direction"/> 射線查詢地面。
        /// </summary>
        /// <param name="origin">起點世界座標。</param>
        /// <param name="direction">射線方向（不需正規化）。</param>
        /// <param name="maxDistance">最大距離。</param>
        /// <param name="hit">輸出命中資訊。</param>
        /// <returns>命中回傳 true。</returns>
        bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out GroundHit hit);

        /// <summary>
        /// 查詢半徑為 <paramref name="radius"/> 的球是否插入地形，若是則回傳把它推出表面所需的修正向量。
        /// 供 Verlet 質點做地形碰撞（含法線，呼叫端可據此做切向摩擦）。
        /// </summary>
        /// <param name="point">質點世界座標。</param>
        /// <param name="radius">質點碰撞半徑。</param>
        /// <param name="correction">輸出：把質點推出地形所需的位移；未插入時為 0。</param>
        /// <param name="normal">輸出：接觸面法線；未插入時為 <see cref="Vector3.up"/>。</param>
        /// <returns>有插入（需要修正）回傳 true。</returns>
        bool ResolvePenetration(Vector3 point, float radius, out Vector3 correction, out Vector3 normal);
    }
}
