using UnityEngine;
using ProcAnim.Core;

namespace ProcAnim.Environment
{
    /// <summary>
    /// 全域風場：基礎定向風 + Perlin 陣風（gust）。實作 <see cref="IWindSource"/>，供 Verlet 鏈取樣。
    /// 取樣以「模擬時間」為參數 → 相同時間輸入得到相同結果，維持不同 fps 下的決定性。
    /// 無狀態、零 GC。
    /// </summary>
    [DefaultExecutionOrder(-900)]
    public sealed class WindField : MonoBehaviour, IWindSource
    {
        [Header("基礎風")]
        [Tooltip("恆定風向與強度（世界座標）。")]
        [SerializeField] private Vector3 baseWind = new Vector3(1.2f, 0f, 0f);

        [Header("陣風（Perlin）")]
        [Tooltip("陣風最大額外強度。")]
        [SerializeField, Range(0f, 10f)] private float gustAmplitude = 2.5f;

        [Tooltip("陣風時間變化速度（越大越急促）。")]
        [SerializeField, Range(0f, 5f)] private float gustSpeed = 0.6f;

        [Tooltip("陣風空間尺度（越小，相鄰位置差異越大、越破碎）。")]
        [SerializeField, Range(0.01f, 2f)] private float gustSpatialScale = 0.15f;

        [Tooltip("陣風主要吹拂方向（會被正規化）。")]
        [SerializeField] private Vector3 gustDirection = new Vector3(1f, 0.35f, 0f);

        private static WindField instance;

        /// <summary>場景中的全域風場（可能為 null）。</summary>
        public static WindField Instance => instance;

        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(this); return; }
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        /// <inheritdoc/>
        public Vector3 Sample(Vector3 worldPos, float time)
        {
            // 用 3 個相位不同的 Perlin 取樣構成連續變化的陣風強度。
            float t = time * gustSpeed;
            float nx = worldPos.x * gustSpatialScale;
            float ny = worldPos.y * gustSpatialScale;

            float gust = Mathf.PerlinNoise(nx + t, ny) * 2f - 1f;          // -1~1
            float swirl = Mathf.PerlinNoise(ny - t * 0.7f, nx + 13.37f);   // 0~1

            Vector3 dir = gustDirection.sqrMagnitude > 1e-6f ? gustDirection.normalized : Vector3.right;
            Vector3 gustVec = dir * (gust * gustAmplitude);
            // 加一點垂直擾動讓草不會整片同方向。
            gustVec.y += (swirl - 0.5f) * gustAmplitude * 0.5f;

            return baseWind + gustVec;
        }

        /// <summary>目前基礎風向（供 debug 疊圖顯示箭頭）。</summary>
        public Vector3 BaseWind => baseWind;
    }
}
