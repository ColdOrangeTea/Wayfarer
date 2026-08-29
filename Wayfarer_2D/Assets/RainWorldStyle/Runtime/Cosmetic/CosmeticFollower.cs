using UnityEngine;
using ProcAnim.Core;

namespace ProcAnim.Cosmetic
{
    /// <summary>
    /// 甩尾感的來源：對鏈上各點做指數平滑／臨界阻尼跟隨，製造「根部貼合、末端遲滯」的鞭打延遲。
    ///
    /// 【物理／外觀分離】本類別只「讀」物理鏈（透過 <see cref="IReadOnlyChain"/>）並在自己的緩衝內平滑，
    /// 永不把結果寫回物理層。緩衝在建構時配置、Step 內不 new → 零 GC。
    /// </summary>
    public sealed class CosmeticFollower
    {
        private readonly Vector3[] smoothed;
        private readonly Vector3[] velocity; // 臨界阻尼模式用
        private bool initialized;

        /// <summary>平滑後的點（唯讀給外觀繪製用）。</summary>
        public Vector3[] Points => smoothed;

        /// <summary>點數。</summary>
        public int Count => smoothed.Length;

        /// <summary>沿鏈長的響應係數曲線：0＝根部（貼合、係數大），1＝末端（遲滯、係數小）。</summary>
        public AnimationCurve ResponseCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f);

        /// <summary>基礎響應強度（越大越貼合、越小越拖曳）。</summary>
        public float ResponseStrength = 14f;

        /// <summary>是否使用臨界阻尼彈簧（允許少量過衝，強調鞭打）。</summary>
        public bool UseSpring = false;

        /// <summary>彈簧剛性（UseSpring 時有效）。</summary>
        public float SpringStiffness = 120f;

        /// <summary>彈簧阻尼比（1＝臨界阻尼，&lt;1 會過衝）。</summary>
        public float SpringDamping = 0.85f;

        /// <summary>建立可容納 <paramref name="count"/> 個點的跟隨器。</summary>
        public CosmeticFollower(int count)
        {
            smoothed = new Vector3[Mathf.Max(1, count)];
            velocity = new Vector3[smoothed.Length];
        }

        /// <summary>
        /// 依來源鏈的插值位置更新平滑點。
        /// </summary>
        /// <param name="source">唯讀來源鏈。</param>
        /// <param name="alpha">tick 插值比例。</param>
        /// <param name="dt">畫面時間步（Time.deltaTime）。</param>
        public void Step(IReadOnlyChain source, float alpha, float dt)
        {
            int n = Mathf.Min(smoothed.Length, source.Count);
            if (!initialized)
            {
                for (int i = 0; i < n; i++) { smoothed[i] = source.SampleInterpolated(i, alpha); velocity[i] = Vector3.zero; }
                initialized = true;
                return;
            }

            for (int i = 0; i < n; i++)
            {
                Vector3 target = source.SampleInterpolated(i, alpha);
                float along = n > 1 ? (float)i / (n - 1) : 0f;
                float response = ResponseStrength * Mathf.Max(0.001f, ResponseCurve.Evaluate(along));

                if (UseSpring)
                {
                    // 半隱式的阻尼彈簧積分。
                    Vector3 toTarget = target - smoothed[i];
                    Vector3 accel = toTarget * SpringStiffness - velocity[i] * (2f * SpringDamping * Mathf.Sqrt(SpringStiffness));
                    velocity[i] += accel * dt;
                    smoothed[i] += velocity[i] * dt;
                }
                else
                {
                    float k = 1f - Mathf.Exp(-response * dt);
                    smoothed[i] = Vector3.Lerp(smoothed[i], target, k);
                }
            }
        }
    }
}
