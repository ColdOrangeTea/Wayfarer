using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// <see cref="IEnvironmentProbe"/> 的預設實作：用 3D 物理「查詢」（Physics.Raycast / OverlapSphere）
    /// 打在指定 layer 的 Collider 上。只做查詢，不建立任何 Rigidbody / Joint。
    ///
    /// 執行期零 GC：OverlapSphere 使用預先配置的 buffer 與 NonAlloc 版本。
    /// </summary>
    public sealed class Physics3DProbe : IEnvironmentProbe
    {
        private readonly LayerMask groundMask;
        private readonly Collider[] overlapBuffer;

        /// <summary>
        /// 建立一個 3D 地形查詢器。
        /// </summary>
        /// <param name="groundMask">視為地面的 layer 遮罩。</param>
        /// <param name="maxOverlaps">單次 OverlapSphere 最多處理幾個 collider（決定 buffer 大小）。</param>
        public Physics3DProbe(LayerMask groundMask, int maxOverlaps = 8)
        {
            this.groundMask = groundMask;
            overlapBuffer = new Collider[Mathf.Max(1, maxOverlaps)];
        }

        /// <inheritdoc/>
        public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out GroundHit hit)
        {
            if (Physics.Raycast(origin, direction, out RaycastHit rh, maxDistance, groundMask, QueryTriggerInteraction.Ignore))
            {
                hit.Hit = true;
                hit.Point = rh.point;
                hit.Normal = rh.normal;
                hit.Distance = rh.distance;
                return true;
            }
            hit.Hit = false;
            hit.Point = origin;
            hit.Normal = Vector3.up;
            hit.Distance = maxDistance;
            return false;
        }

        /// <inheritdoc/>
        public bool ResolvePenetration(Vector3 point, float radius, out Vector3 correction, out Vector3 normal)
        {
            correction = Vector3.zero;
            normal = Vector3.up;

            int count = Physics.OverlapSphereNonAlloc(point, radius, overlapBuffer, groundMask, QueryTriggerInteraction.Ignore);
            if (count <= 0) return false;

            bool any = false;
            for (int i = 0; i < count; i++)
            {
                Collider col = overlapBuffer[i];
                if (col == null) continue;

                Vector3 closest = col.ClosestPoint(point);
                Vector3 delta = point - closest;
                float dist = delta.magnitude;

                if (dist > 1e-5f)
                {
                    // 質點在 collider 外側但半徑內：往外推到剛好貼著表面。
                    float penetration = radius - dist;
                    if (penetration > 0f)
                    {
                        Vector3 n = delta / dist;
                        correction += n * penetration;
                        normal = n;
                        any = true;
                    }
                }
                else
                {
                    // 質點落在 collider 內部（ClosestPoint 回傳自身）：用射線估一個往上的推出方向。
                    if (Physics.Raycast(point + Vector3.up * radius, Vector3.down, out RaycastHit rh, radius * 2f, groundMask, QueryTriggerInteraction.Ignore))
                    {
                        correction += rh.normal * (radius);
                        normal = rh.normal;
                    }
                    else
                    {
                        correction += Vector3.up * radius;
                    }
                    any = true;
                }
            }
            return any;
        }
    }
}
