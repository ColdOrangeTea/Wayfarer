using System;
using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 質點鏈：自寫的 Verlet 積分 + 約束鬆弛求解器，是整套物理層的核心。
    /// 不使用任何 Unity 內建動力學（Rigidbody / Joint），只用 <see cref="IEnvironmentProbe"/> 做地形「查詢」。
    ///
    /// 實作 <see cref="IReadOnlyChain"/>，外觀層只能拿到唯讀視圖 → 零回寫。
    /// 寫入 API（AddForce / ApplyImpulse / SetPin / Grab）只出現在本具體類別。
    ///
    /// 執行期零 GC：所有陣列在建構時配置並重用，Tick 內不 new。
    /// </summary>
    public sealed class VerletChain : IReadOnlyChain, IGrabbable
    {
        private readonly Vector3[] pos;
        private readonly Vector3[] prevPos;
        private readonly Vector3[] forceAccum;
        private readonly float[] invMass;
        private readonly float[] restLength;
        private readonly bool[] pinned;
        private readonly Vector3[] pinPos;

        private ChainPreset preset;
        private IEnvironmentProbe probe;
        private IWindSource wind;
        private float layerZ;

        /// <inheritdoc/>
        public int Count => pos.Length;

        /// <inheritdoc/>
        public float LayerZ => layerZ;

        /// <inheritdoc/>
        public ReadOnlySpan<Vector3> Points => pos;

        /// <inheritdoc/>
        public ReadOnlySpan<Vector3> PrevPoints => prevPos;

        /// <summary>目前使用的參數集（唯讀屬性，供除錯顯示）。</summary>
        public ChainPreset Preset => preset;

        /// <summary>
        /// 建立一條含 <paramref name="count"/> 個質點的鏈。
        /// </summary>
        /// <param name="count">質點數量（至少 2）。</param>
        /// <param name="preset">參數集。</param>
        /// <param name="layerZ">所屬 2D 圖層的 z 值。</param>
        public VerletChain(int count, ChainPreset preset, float layerZ = 0f)
        {
            count = Mathf.Max(2, count);
            pos = new Vector3[count];
            prevPos = new Vector3[count];
            forceAccum = new Vector3[count];
            invMass = new float[count];
            restLength = new float[count]; // restLength[i] = i 與 i-1 的靜止距離
            pinned = new bool[count];
            pinPos = new Vector3[count];
            this.preset = preset;
            this.layerZ = layerZ;

            float inv = preset != null ? preset.InverseMass : 1f;
            for (int i = 0; i < count; i++) invMass[i] = inv;
        }

        /// <summary>設定地形查詢器（可為 null 表示不做地形碰撞）。</summary>
        public void SetProbe(IEnvironmentProbe p) => probe = p;

        /// <summary>設定風場來源（可為 null 表示無風）。</summary>
        public void SetWind(IWindSource w) => wind = w;

        /// <summary>更換參數集並重算所有反質量。</summary>
        public void SetPreset(ChainPreset p)
        {
            preset = p;
            float inv = p != null ? p.InverseMass : 1f;
            for (int i = 0; i < pos.Length; i++)
                if (!pinned[i]) invMass[i] = inv;
        }

        /// <summary>
        /// 依一條直線初始化質點位置與靜止長度，並可指定根部（index 0）是否釘住。
        /// </summary>
        /// <param name="root">根部世界座標。</param>
        /// <param name="direction">鏈延伸方向。</param>
        /// <param name="segmentLength">每段長度。</param>
        /// <param name="pinRoot">是否釘住根部。</param>
        public void InitLine(Vector3 root, Vector3 direction, float segmentLength, bool pinRoot = true)
        {
            direction = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.up;
            for (int i = 0; i < pos.Length; i++)
            {
                Vector3 p = root + direction * (segmentLength * i);
                p.z = layerZ;
                pos[i] = p;
                prevPos[i] = p;
                restLength[i] = i == 0 ? 0f : segmentLength;
            }
            if (pinRoot) SetPin(0, root);
        }

        /// <summary>累加一個外力（世界座標），在下一個 Tick 生效。</summary>
        public void AddForce(int i, Vector3 force) => forceAccum[i] += force;

        /// <summary>對某質點施加瞬間速度變化（透過調整 prevPos 實現）。</summary>
        public void ApplyImpulse(int i, Vector3 velocityDelta)
        {
            if (invMass[i] <= 0f) return;
            prevPos[i] -= velocityDelta * FixedStepDriver.TickDelta;
        }

        /// <summary>釘住／解除釘住某質點。傳入世界座標即釘在該處；傳 null 解除。</summary>
        public void SetPin(int i, Vector3? worldPos)
        {
            if (worldPos.HasValue)
            {
                pinned[i] = true;
                Vector3 p = worldPos.Value; p.z = layerZ;
                pinPos[i] = p;
                pos[i] = p;
                prevPos[i] = p;
                invMass[i] = 0f;
            }
            else
            {
                pinned[i] = false;
                invMass[i] = preset != null ? preset.InverseMass : 1f;
            }
        }

        /// <summary>抓取某質點（等同臨時釘在目前位置，之後用 <see cref="DragTo"/> 移動）。</summary>
        public void Grab(int i) => SetPin(i, pos[i]);

        /// <summary>把已抓取／釘住的質點移到新世界座標。</summary>
        public void DragTo(int i, Vector3 worldPos)
        {
            if (!pinned[i]) return;
            Vector3 p = worldPos; p.z = layerZ;
            pinPos[i] = p;
        }

        /// <summary>釋放抓取（等同解除釘住）。</summary>
        public void Release(int i) => SetPin(i, null);

        /// <summary>某質點是否被釘住／抓取。</summary>
        public bool IsPinned(int i) => pinned[i];

        // --- IGrabbable（供 debug 抓取工具用；屬物理層操作）---
        /// <inheritdoc/>
        public int PointCount => pos.Length;
        /// <inheritdoc/>
        public Vector3 GetPoint(int index) => pos[index];

        /// <summary>設定所屬圖層 z（會在下次 Tick 的平面鎖定生效）。</summary>
        public void SetLayerZ(float z) => layerZ = z;

        /// <inheritdoc/>
        public Vector3 SampleInterpolated(int index, float alpha)
        {
            return Vector3.LerpUnclamped(prevPos[index], pos[index], alpha);
        }

        /// <summary>
        /// 推進一個固定步。執行順序：積分 → 外力 → 約束鬆弛 → 碰撞 → 平面鎖定。
        /// </summary>
        /// <param name="dt">固定步長。</param>
        /// <param name="simTime">模擬時間（供風場取樣，維持決定性）。</param>
        public void Tick(float dt, float simTime)
        {
            int n = pos.Length;
            float damping = preset != null ? preset.damping : 0.98f;
            Vector3 gravity = preset != null ? preset.gravity : new Vector3(0, -9.81f, 0);
            float windInfluence = preset != null ? preset.windInfluence : 1f;
            float dragK = preset != null ? preset.drag : 0.1f;
            float dt2 = dt * dt;

            // 1) 積分 + 2) 外力
            for (int i = 0; i < n; i++)
            {
                if (pinned[i])
                {
                    pos[i] = pinPos[i];
                    prevPos[i] = pinPos[i];
                    forceAccum[i] = Vector3.zero;
                    continue;
                }

                Vector3 accel = gravity + forceAccum[i] * invMass[i];
                if (wind != null && windInfluence > 0f)
                    accel += wind.Sample(pos[i], simTime) * windInfluence;

                Vector3 velocity = (pos[i] - prevPos[i]) * damping;
                velocity -= velocity * (dragK * dt); // 額外空氣拖曳

                Vector3 next = pos[i] + velocity + accel * dt2;
                prevPos[i] = pos[i];
                pos[i] = next;
                forceAccum[i] = Vector3.zero;
            }

            // 3) 約束鬆弛（Gauss-Seidel）
            int iterations = preset != null ? Mathf.Max(1, preset.iterations) : 8;
            float bend = preset != null ? preset.bendStiffness : 0.3f;
            float maxAngle = preset != null ? preset.maxBendAngle : 0f;
            for (int it = 0; it < iterations; it++)
            {
                for (int i = 1; i < n; i++)
                    Constraints.SolveDistance(pos, invMass, i - 1, i, restLength[i], 1f);

                if (bend > 0f)
                    for (int i = 1; i < n - 1; i++)
                        Constraints.SolveBend(pos, invMass, i - 1, i, i + 1, bend);

                if (maxAngle > 0f)
                    for (int i = 1; i < n - 1; i++)
                        Constraints.SolveAngleLimit(pos, invMass, i - 1, i, i + 1, maxAngle);

                // 釘住點在鬆弛中被推動後，硬性拉回。
                for (int i = 0; i < n; i++)
                    if (pinned[i]) pos[i] = pinPos[i];
            }

            // 4) 地形碰撞（含切向摩擦）
            if (probe != null && preset != null && preset.collisionRadius > 0f)
                ResolveCollisions();

            // 5) 平面鎖定：把 z 鎖回圖層值，維持 2D 表現。
            for (int i = 0; i < n; i++)
            {
                Vector3 p = pos[i]; p.z = layerZ; pos[i] = p;
                Vector3 pp = prevPos[i]; pp.z = layerZ; prevPos[i] = pp;
            }
        }

        private void ResolveCollisions()
        {
            float radius = preset.collisionRadius;
            float friction = preset.friction;
            int n = pos.Length;
            for (int i = 0; i < n; i++)
            {
                if (pinned[i]) continue;
                if (probe.ResolvePenetration(pos[i], radius, out Vector3 correction, out Vector3 normal))
                {
                    pos[i] += correction;
                    // 切向摩擦：把沿接觸面的速度衰減。
                    Vector3 vel = pos[i] - prevPos[i];
                    Vector3 vn = Vector3.Project(vel, normal);
                    Vector3 vt = vel - vn;
                    prevPos[i] = pos[i] - (vn + vt * (1f - friction));
                }
            }
        }
    }
}
