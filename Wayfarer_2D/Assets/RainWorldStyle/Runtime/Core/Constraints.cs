using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 約束求解的純函式集合（Gauss-Seidel 鬆弛）。直接就地修改傳入的 <c>pos</c> 陣列，執行期零 GC。
    /// 全部依 invMass 加權，invMass=0 的質點視為釘住不動。
    /// </summary>
    public static class Constraints
    {
        /// <summary>
        /// 距離約束：把相鄰兩點拉回 restLength，依 invMass 分配修正量。
        /// </summary>
        public static void SolveDistance(Vector3[] pos, float[] invMass, int a, int b, float restLength, float stiffness)
        {
            Vector3 delta = pos[b] - pos[a];
            float dist = delta.magnitude;
            if (dist < 1e-6f) return;

            float wSum = invMass[a] + invMass[b];
            if (wSum <= 0f) return;

            float diff = (dist - restLength) / dist;
            Vector3 offset = delta * (diff * stiffness);

            pos[a] += offset * (invMass[a] / wSum);
            pos[b] -= offset * (invMass[b] / wSum);
        }

        /// <summary>
        /// 彎曲約束：讓 (i0, i1, i2) 趨向共線，把中間點往兩端連線中點拉，stiffness 越大越挺。
        /// 這是「樹枝硬、觸手軟」的來源；長度由距離約束維持，彎曲只影響挺直程度。
        /// </summary>
        public static void SolveBend(Vector3[] pos, float[] invMass, int i0, int i1, int i2, float stiffness)
        {
            if (invMass[i1] <= 0f || stiffness <= 0f) return;

            Vector3 mid = (pos[i0] + pos[i2]) * 0.5f;
            Vector3 correction = (mid - pos[i1]) * stiffness;
            pos[i1] += correction;
        }

        /// <summary>
        /// 角度限制：若 (i0, i1, i2) 的夾角小於 (180 - maxBendAngle)（即彎得太厲害），
        /// 把兩端往「張開」方向推，避免鏈條自我打結。maxBendAngle&lt;=0 時不作用。
        /// </summary>
        public static void SolveAngleLimit(Vector3[] pos, float[] invMass, int i0, int i1, int i2, float maxBendAngleDeg)
        {
            if (maxBendAngleDeg <= 0f) return;

            Vector3 a = pos[i0] - pos[i1];
            Vector3 b = pos[i2] - pos[i1];
            float la = a.magnitude;
            float lb = b.magnitude;
            if (la < 1e-6f || lb < 1e-6f) return;

            a /= la; b /= lb;
            float cos = Mathf.Clamp(Vector3.Dot(a, b), -1f, 1f);
            float angle = Mathf.Acos(cos) * Mathf.Rad2Deg;

            float minAllowed = 180f - maxBendAngleDeg;
            if (angle >= minAllowed) return;

            // 需要張開的角度差，平均分給兩端（依 invMass 加權）。
            float deficitRad = (minAllowed - angle) * Mathf.Deg2Rad * 0.5f;
            Vector3 axis = Vector3.Cross(a, b);
            if (axis.sqrMagnitude < 1e-10f) axis = Vector3.forward;
            axis.Normalize();

            float w0 = invMass[i0];
            float w2 = invMass[i2];
            float wSum = w0 + w2;
            if (wSum <= 0f) return;

            // 把 i0 沿 -axis、i2 沿 +axis 各旋轉一部分，張開夾角。
            Vector3 na = Quaternion.AngleAxis(-deficitRad * Mathf.Rad2Deg * (w0 / wSum), axis) * a;
            Vector3 nb = Quaternion.AngleAxis(deficitRad * Mathf.Rad2Deg * (w2 / wSum), axis) * b;

            pos[i0] = pos[i1] + na * la;
            pos[i2] = pos[i1] + nb * lb;
        }
    }
}
