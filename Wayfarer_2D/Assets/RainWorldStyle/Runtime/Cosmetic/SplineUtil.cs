using UnityEngine;

namespace ProcAnim.Cosmetic
{
    /// <summary>
    /// Catmull-Rom 樣條的純函式工具：取樣位置與切線。無配置、零 GC。
    /// 外觀層專用；只讀資料、不觸碰物理層。
    /// </summary>
    public static class SplineUtil
    {
        /// <summary>
        /// 在四個控制點 (p0,p1,p2,p3) 決定的 Catmull-Rom 段上，取 t∈[0,1] 的位置。
        /// 曲線通過 p1、p2。
        /// </summary>
        public static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        /// <summary>
        /// 對應 <see cref="CatmullRom"/> 的切線（一階導數，未正規化）。
        /// </summary>
        public static Vector3 CatmullRomTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            return 0.5f * (
                (-p0 + p2) +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * (2f * t) +
                (-p0 + 3f * p1 - 3f * p2 + p3) * (3f * t2));
        }

        /// <summary>
        /// 依端點外插，取得「虛擬前一點」，讓開放曲線兩端也能用 Catmull-Rom。
        /// </summary>
        public static Vector3 EndpointGuard(Vector3 a, Vector3 b) => a + (a - b);
    }
}
