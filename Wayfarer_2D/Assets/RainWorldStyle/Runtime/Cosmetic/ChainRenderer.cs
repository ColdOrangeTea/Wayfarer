using System.Collections.Generic;
using UnityEngine;
using ProcAnim.Core;

namespace ProcAnim.Cosmetic
{
    /// <summary>
    /// 可提供一條唯讀物理鏈給外觀層的元件（生物/裝飾自行實作）。
    /// </summary>
    public interface IChainProvider
    {
        /// <summary>要被繪製的唯讀鏈。</summary>
        IReadOnlyChain Chain { get; }
    }

    /// <summary>
    /// 單條 Verlet 鏈的外觀繪製器：每「幀」（非每 tick）以 <see cref="FixedStepDriver.Alpha"/> 在
    /// prevPos↔pos 之間插值取得平滑控制點，再用 <see cref="RibbonMeshBuilder"/> 生成緞帶 Mesh。
    ///
    /// 【物理／外觀分離】本元件的來源型別是唯讀的 <see cref="IReadOnlyChain"/>，永不回寫物理層。
    /// 關閉本元件不影響任何玩法邏輯（驗收 #1）。Mesh 每幀重建但重用同一份與緩衝 List → 零 GC。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ChainRenderer : MonoBehaviour
    {
        [Header("來源（唯讀）")]
        [Tooltip("提供唯讀鏈的元件；留空則嘗試從同物件上尋找 IChainProvider。")]
        [SerializeField] private MonoBehaviour providerBehaviour;

        [Header("外觀")]
        [Tooltip("每段細分數（1~32）。8 個物理點 × 8 ≈ 60 個視覺點。")]
        [SerializeField, Range(1, 32)] private int subdivisionsPerSegment = 8;

        [Tooltip("沿長度 0~1 的半寬曲線（根粗末細常見）。")]
        [SerializeField] private AnimationCurve widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0.2f);

        [Tooltip("半寬縮放（世界單位）。")]
        [SerializeField, Range(0.001f, 2f)] private float widthScale = 0.1f;

        [Tooltip("沿長度的顏色漸層。")]
        [SerializeField] private Gradient colorGradient = DefaultGradient();

        [Tooltip("末端是否收尖。")]
        [SerializeField] private bool taperEnd = true;

        private IReadOnlyChain source;
        private Mesh mesh;
        private MeshFilter meshFilter;

        private readonly List<Vector3> controlPoints = new List<Vector3>(64);
        private readonly List<Vector3> verts = new List<Vector3>(512);
        private readonly List<Vector2> uvs = new List<Vector2>(512);
        private readonly List<Color> colors = new List<Color>(512);
        private readonly List<int> tris = new List<int>(1024);

        /// <summary>以程式指定唯讀鏈來源。</summary>
        public void SetSource(IReadOnlyChain chain) => source = chain;

        private void Awake()
        {
            meshFilter = GetComponent<MeshFilter>();
            mesh = new Mesh { name = "ProcAnim_ChainRibbon" };
            mesh.MarkDynamic();
            meshFilter.sharedMesh = mesh;

            if (source == null && providerBehaviour is IChainProvider p)
                source = p.Chain;
        }

        private void LateUpdate()
        {
            if (source == null)
            {
                if (providerBehaviour is IChainProvider p) source = p.Chain;
                if (source == null) return;
            }

            float alpha = FixedStepDriver.Instance.Alpha;
            int count = source.Count;

            controlPoints.Clear();
            for (int i = 0; i < count; i++)
                controlPoints.Add(source.SampleInterpolated(i, alpha));

            verts.Clear(); uvs.Clear(); colors.Clear(); tris.Clear();
            RibbonMeshBuilder.AppendRibbon(
                controlPoints, count, subdivisionsPerSegment,
                widthCurve, widthScale, colorGradient,
                source.LayerZ, taperEnd,
                verts, uvs, colors, tris);

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0, false);
            mesh.RecalculateBounds();
        }

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
        }

        private static Gradient DefaultGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.15f, 0.4f, 0.12f), 0f), new GradientColorKey(new Color(0.4f, 0.8f, 0.25f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }
    }
}
