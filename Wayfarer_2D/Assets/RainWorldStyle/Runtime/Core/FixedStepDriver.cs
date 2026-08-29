using System;
using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 固定步長（預設 40Hz）驅動器：累積 <see cref="Time.deltaTime"/>，以固定 dt 推進所有程序化生物的物理邏輯。
    ///
    /// 設計重點：
    ///   - 所有 <c>ProceduralCreature</c>／<c>GrassField</c> 都訂閱 <see cref="OnTick"/>，不各自在 FixedUpdate 跑，
    ///     確保同一幀內所有物理以相同 dt、相同順序推進 → 不同 fps 下軌跡一致（驗收 #2）。
    ///   - 單幀最多補 <see cref="maxTicksPerFrame"/> 個 tick，避免低幀率時的「死亡螺旋」。
    ///   - 對外提供 <see cref="Alpha"/>（本幀落在兩個 tick 之間的比例）供外觀層插值，
    ///     所以 timeScale 很低時畫面仍平滑（驗收 #3）。
    ///   - <see cref="SimTime"/> 是「模擬時間」，只在 tick 內累加，供風場等取樣以維持決定性。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class FixedStepDriver : MonoBehaviour
    {
        /// <summary>邏輯更新頻率（Hz）。</summary>
        public const float TickRate = 40f;

        /// <summary>固定步長（秒），等於 1/40。</summary>
        public const float TickDelta = 1f / TickRate;

        [Header("固定步長設定")]
        [SerializeField, Range(1, 10)]
        [Tooltip("單幀最多補幾個 tick，避免卡頓後一次補太多造成死亡螺旋。")]
        private int maxTicksPerFrame = 5;

        /// <summary>每個固定步觸發一次，參數為固定 dt（秒）。訂閱者在此推進物理。</summary>
        public event Action<float> OnTick;

        /// <summary>本幀處於兩個 tick 之間的比例（0~1），外觀層用它做 prevPos↔pos 插值。</summary>
        public float Alpha { get; private set; }

        /// <summary>累加的模擬時間（秒），只在 tick 中前進，供決定性取樣使用。</summary>
        public double SimTime { get; private set; }

        private float accumulator;

        private static FixedStepDriver instance;

        /// <summary>
        /// 全域唯一的驅動器；若場景中不存在會自動建立一個隱藏物件，方便生物在任何情況下都能訂閱。
        /// </summary>
        public static FixedStepDriver Instance
        {
            get
            {
                if (instance != null) return instance;
                instance = FindObjectOfType<FixedStepDriver>();
                if (instance == null)
                {
                    var go = new GameObject("[ProcAnim] FixedStepDriver");
                    instance = go.AddComponent<FixedStepDriver>();
                }
                return instance;
            }
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private void Update()
        {
            // Time.deltaTime 已包含 timeScale，因此慢動作時 tick 自然變稀、Alpha 平滑推進。
            accumulator += Time.deltaTime;

            int ticks = 0;
            while (accumulator >= TickDelta && ticks < maxTicksPerFrame)
            {
                OnTick?.Invoke(TickDelta);
                SimTime += TickDelta;
                accumulator -= TickDelta;
                ticks++;
            }

            // 若已達單幀上限仍有剩餘，捨棄多餘累積量，避免死亡螺旋。
            if (accumulator > TickDelta)
                accumulator %= TickDelta;

            Alpha = Mathf.Clamp01(accumulator / TickDelta);
        }
    }
}
