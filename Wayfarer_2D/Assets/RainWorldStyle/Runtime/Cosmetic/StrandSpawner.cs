using System.Collections.Generic;
using UnityEngine;
using ProcAnim.Core;

namespace ProcAnim.Cosmetic
{
    /// <summary>
    /// 沿一條唯讀鏈生成純裝飾的長毛／長葉 strand（例如樹梢葉片、老鼠背毛）。
    /// 每根 strand 帶各自的相位偏移，用低頻擺動做細碎抖動；只讀鏈資料、不回寫物理層。
    ///
    /// 產出直接寫進呼叫端的 Mesh 緩衝 List（可與主體共用同一 Mesh），零 GC。
    /// </summary>
    public sealed class StrandSpawner
    {
        private readonly float[] phase;   // 每根 strand 的相位
        private readonly float[] along;   // 每根 strand 沿鏈的位置 0~1
        private readonly float[] side;    // -1/1 左右偏
        private readonly int count;

        /// <summary>strand 數量。</summary>
        public int Count => count;

        /// <summary>strand 長度（世界單位）。</summary>
        public float Length = 0.25f;

        /// <summary>strand 半寬。</summary>
        public float Width = 0.03f;

        /// <summary>抖動角度幅度（度）。</summary>
        public float FlutterAngle = 12f;

        /// <summary>抖動頻率。</summary>
        public float FlutterSpeed = 3f;

        /// <summary>顏色。</summary>
        public Color Color = new Color(0.35f, 0.7f, 0.25f, 1f);

        /// <summary>
        /// 建立固定數量的裝飾 strand，並用種子決定其分布與相位（決定性）。
        /// </summary>
        public StrandSpawner(int count, int seed = 12345)
        {
            this.count = Mathf.Max(0, count);
            phase = new float[this.count];
            along = new float[this.count];
            side = new float[this.count];
            var rng = new System.Random(seed);
            for (int i = 0; i < this.count; i++)
            {
                phase[i] = (float)rng.NextDouble() * Mathf.PI * 2f;
                along[i] = Mathf.Clamp01((float)rng.NextDouble());
                side[i] = rng.Next(2) == 0 ? -1f : 1f;
            }
        }

        /// <summary>
        /// 依來源鏈目前姿態，把所有 strand 生成為 quad 追加到 Mesh 緩衝。
        /// </summary>
        /// <param name="source">唯讀來源鏈。</param>
        /// <param name="alpha">tick 插值比例。</param>
        /// <param name="time">時間（用於抖動相位）。</param>
        /// <param name="z">所在平面 z。</param>
        public void Append(IReadOnlyChain source, float alpha, float time, float z,
            List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris)
        {
            int n = source.Count;
            if (n < 2) return;

            for (int i = 0; i < count; i++)
            {
                // 依 along 找到鏈上的錨點與局部切線。
                float f = along[i] * (n - 1);
                int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, n - 2);
                float lt = f - i0;
                Vector3 a = source.SampleInterpolated(i0, alpha);
                Vector3 b = source.SampleInterpolated(i0 + 1, alpha);
                Vector3 anchor = Vector3.Lerp(a, b, lt);
                Vector3 tangent = (b - a).normalized;
                Vector3 outward = Vector3.Cross(tangent, Vector3.forward).normalized * side[i];

                float flutter = Mathf.Sin(time * FlutterSpeed + phase[i]) * FlutterAngle;
                Vector3 dir = Quaternion.AngleAxis(flutter, Vector3.forward) * outward;

                Vector3 tip = anchor + dir * Length;
                Vector3 perp = Vector3.Cross(dir, Vector3.forward).normalized * Width;

                anchor.z = z; tip.z = z;
                int baseV = verts.Count;
                verts.Add(anchor - perp); verts.Add(anchor + perp);
                verts.Add(tip - perp * 0.3f); verts.Add(tip + perp * 0.3f);
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0));
                uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1));
                colors.Add(Color); colors.Add(Color); colors.Add(Color); colors.Add(Color);

                tris.Add(baseV); tris.Add(baseV + 1); tris.Add(baseV + 2);
                tris.Add(baseV + 1); tris.Add(baseV + 3); tris.Add(baseV + 2);
            }
        }
    }
}
