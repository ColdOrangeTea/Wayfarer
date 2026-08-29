using System.Collections.Generic;
using UnityEngine;

namespace ProcAnim.Cosmetic
{
    /// <summary>
    /// 把一串控制點細分成 Catmull-Rom 曲線，並沿曲線左右撐出寬度、組成 ribbon（緞帶）三角形，
    /// 附加到呼叫端提供的緩衝 List。單一 Mesh 可容納很多條 ribbon（草叢批次合併即靠此）。
    ///
    /// 純外觀工具：只讀控制點資料、不回寫任何物理層。零 GC（不 new，全部寫進傳入的 List）。
    /// </summary>
    public static class RibbonMeshBuilder
    {
        /// <summary>
        /// 追加一條 ribbon 到緩衝。
        /// </summary>
        /// <param name="cp">控制點清單（世界座標，已完成插值）。</param>
        /// <param name="cpCount">實際使用的控制點數量（取 cp 的前 cpCount 個）。</param>
        /// <param name="subdivisions">每段細分數（1~32），越大越平滑。</param>
        /// <param name="widthCurve">沿長度 0~1 的半寬曲線。</param>
        /// <param name="widthScale">半寬縮放（世界單位）。</param>
        /// <param name="gradient">沿長度的顏色漸層。</param>
        /// <param name="z">ribbon 所在平面 z。</param>
        /// <param name="taperEnd">末端是否收尖。</param>
        /// <param name="verts">頂點緩衝。</param>
        /// <param name="uvs">UV 緩衝。</param>
        /// <param name="colors">頂點顏色緩衝。</param>
        /// <param name="tris">三角形索引緩衝。</param>
        public static void AppendRibbon(
            List<Vector3> cp, int cpCount, int subdivisions,
            AnimationCurve widthCurve, float widthScale, Gradient gradient,
            float z, bool taperEnd,
            List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris)
        {
            if (cpCount < 2) return;
            subdivisions = Mathf.Clamp(subdivisions, 1, 32);

            int segments = cpCount - 1;
            int totalSamples = segments * subdivisions + 1;
            int baseVertex = verts.Count;
            int sampleIndex = 0;

            for (int seg = 0; seg < segments; seg++)
            {
                // 取四個控制點（端點用外插 guard）。
                Vector3 p1 = cp[seg];
                Vector3 p2 = cp[seg + 1];
                Vector3 p0 = seg > 0 ? cp[seg - 1] : SplineUtil.EndpointGuard(p1, p2);
                Vector3 p3 = seg < segments - 1 ? cp[seg + 2] : SplineUtil.EndpointGuard(p2, p1);

                // 每段取 subdivisions 個樣本；最後一段多取一個收尾樣本。
                int steps = seg == segments - 1 ? subdivisions + 1 : subdivisions;
                for (int s = 0; s < steps; s++)
                {
                    float t = (float)s / subdivisions;
                    Vector3 center = SplineUtil.CatmullRom(p0, p1, p2, p3, t);
                    Vector3 tangent = SplineUtil.CatmullRomTangent(p0, p1, p2, p3, t);
                    if (tangent.sqrMagnitude < 1e-8f) tangent = p2 - p1;
                    tangent.Normalize();

                    Vector3 normal = Vector3.Cross(tangent, Vector3.forward).normalized;

                    float along = totalSamples > 1 ? (float)sampleIndex / (totalSamples - 1) : 0f;
                    float halfWidth = widthScale * (widthCurve != null ? widthCurve.Evaluate(along) : 1f);
                    if (taperEnd) halfWidth *= 1f - Mathf.SmoothStep(0.75f, 1f, along);

                    center.z = z;
                    Vector3 left = center + normal * halfWidth;
                    Vector3 right = center - normal * halfWidth;
                    left.z = z; right.z = z;

                    Color col = gradient != null ? gradient.Evaluate(along) : Color.white;

                    verts.Add(left);
                    verts.Add(right);
                    uvs.Add(new Vector2(0f, along));
                    uvs.Add(new Vector2(1f, along));
                    colors.Add(col);
                    colors.Add(col);

                    sampleIndex++;
                }
            }

            // 依序把相鄰兩排頂點縫成三角形（cull off，故不在意繞序）。
            int rows = sampleIndex;
            for (int r = 0; r < rows - 1; r++)
            {
                int l0 = baseVertex + r * 2;
                int r0 = l0 + 1;
                int l1 = l0 + 2;
                int r1 = l0 + 3;

                tris.Add(l0); tris.Add(r0); tris.Add(l1);
                tris.Add(r0); tris.Add(r1); tris.Add(l1);
            }
        }
    }
}
