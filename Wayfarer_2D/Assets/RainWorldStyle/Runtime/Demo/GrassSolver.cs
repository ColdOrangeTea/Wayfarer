using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace ProcAnim.Demo
{
    /// <summary>
    /// 草叢批次求解的參數（scalar，可直接丟進 Burst job）。
    /// </summary>
    public struct GrassParams
    {
        public int pointsPerBlade;
        public float dt;
        public float dt2;
        public float3 gravity;
        public float damping;
        public float drag;
        public float windInfluence;
        public int iterations;
        public float segLen;
        public float bendStiffness;
        public float layerZ;
        public int disturberCount;
        public float disturbRadius;
    }

    /// <summary>
    /// 草叢的 Verlet 求解：把一株草當成「根部釘住的短鏈」。
    /// <see cref="SolveBlade"/> 是純 C#、且 Burst 相容（只用 <c>float3</c> 與 <c>math.*</c>），
    /// 由純 C# 迴圈與 <see cref="GrassSolveJob"/> 共用同一段邏輯 → 兩條路徑結果一致（規格第 4 條）。
    /// </summary>
    public static class GrassSolver
    {
        /// <summary>
        /// 求解單株草（blade）。索引 blade*P 為根部（釘住），其餘為自由質點。
        /// </summary>
        public static void SolveBlade(
            int blade,
            NativeArray<float3> pos, NativeArray<float3> prevPos,
            NativeArray<float3> wind, NativeArray<float3> root, NativeArray<float4> disturbers,
            in GrassParams pr)
        {
            int P = pr.pointsPerBlade;
            int b = blade * P;
            float3 w = wind[blade];

            // 1) 積分 + 外力 + 擾動者推擠（跳過根部 j=0）
            for (int j = 1; j < P; j++)
            {
                int idx = b + j;
                float3 p = pos[idx];
                float3 pp = prevPos[idx];

                float3 vel = (p - pp) * pr.damping;
                vel -= vel * (pr.drag * pr.dt);
                float3 accel = pr.gravity + w * pr.windInfluence;
                float3 next = p + vel + accel * pr.dt2;

                for (int d = 0; d < pr.disturberCount; d++)
                {
                    float4 dd = disturbers[d];
                    float3 diff = next - new float3(dd.x, dd.y, dd.z);
                    diff.z = 0f;
                    float len = math.length(diff);
                    if (len < pr.disturbRadius && len > 1e-5f)
                    {
                        float push = (pr.disturbRadius - len) * dd.w;
                        next += (diff / len) * push;
                    }
                }

                prevPos[idx] = p;
                pos[idx] = next;
            }

            // 2) 約束鬆弛：根部釘住 + 距離約束 + 彎曲
            for (int it = 0; it < pr.iterations; it++)
            {
                pos[b] = root[blade];
                for (int j = 1; j < P; j++)
                {
                    int a = b + j - 1;
                    int c = b + j;
                    float3 delta = pos[c] - pos[a];
                    float dlen = math.length(delta);
                    if (dlen > 1e-6f)
                    {
                        float k = (dlen - pr.segLen) / dlen;
                        if (j == 1)
                        {
                            pos[c] -= delta * k; // 前一點是釘住的根部，全部修在 c 上
                        }
                        else
                        {
                            float3 off = delta * (k * 0.5f);
                            pos[a] += off;
                            pos[c] -= off;
                        }
                    }
                }

                if (pr.bendStiffness > 0f)
                {
                    for (int j = 1; j < P - 1; j++)
                    {
                        int i1 = b + j;
                        float3 mid = (pos[b + j - 1] + pos[b + j + 1]) * 0.5f;
                        pos[i1] += (mid - pos[i1]) * pr.bendStiffness;
                    }
                }
                pos[b] = root[blade];
            }

            // 3) 平面鎖定
            for (int j = 0; j < P; j++)
            {
                int idx = b + j;
                float3 p = pos[idx]; p.z = pr.layerZ; pos[idx] = p;
                float3 pp = prevPos[idx]; pp.z = pr.layerZ; prevPos[idx] = pp;
            }
        }
    }

    /// <summary>
    /// 草叢 Burst 平行求解 job。每個 iteration 處理一株草，各株索引互不重疊，
    /// 故對 pos/prevPos 加 <see cref="NativeDisableParallelForRestrictionAttribute"/>。
    /// </summary>
    [BurstCompile]
    public struct GrassSolveJob : IJobParallelFor
    {
        [NativeDisableParallelForRestriction] public NativeArray<float3> pos;
        [NativeDisableParallelForRestriction] public NativeArray<float3> prevPos;
        [ReadOnly] public NativeArray<float3> wind;
        [ReadOnly] public NativeArray<float3> root;
        [ReadOnly] public NativeArray<float4> disturbers;
        public GrassParams pr;

        /// <summary>處理第 blade 株草。</summary>
        public void Execute(int blade)
        {
            GrassSolver.SolveBlade(blade, pos, prevPos, wind, root, disturbers, pr);
        }
    }
}
