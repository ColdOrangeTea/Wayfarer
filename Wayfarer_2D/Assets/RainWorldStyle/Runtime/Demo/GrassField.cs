using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using ProcAnim.Core;
using ProcAnim.Cosmetic;
using ProcAnim.Environment;

namespace ProcAnim.Demo
{
    /// <summary>
    /// 草叢示範：大量「根部釘住的短鏈」合併進單一動態 Mesh（一個 MeshFilter/MeshRenderer、共用材質），
    /// 受風場與擾動者（滑鼠／指定 Transform）推開，離開後彈回。500 株可維持 60fps（驗收 #5）。
    ///
    /// 物理由固定步驅動（訂閱 <see cref="FixedStepDriver.OnTick"/>）；外觀在 LateUpdate 以 Alpha 插值重建 Mesh。
    /// 提供 Burst 與純 C# 兩條求解路徑（<see cref="SimulationBackend"/>）。實作 <see cref="IGrabbable"/> 供 debug 甩動。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class GrassField : MonoBehaviour, IGrabbable, IDebugChains
    {
        /// <summary>求解後端。</summary>
        public enum SimulationBackend { Burst, PureCSharp }

        [Header("生成")]
        [SerializeField, Range(1, 5000)] private int bladeCount = 500;
        [SerializeField, Range(2, 6)] private int pointsPerBlade = 4;
        [SerializeField] private Vector2 areaSize = new Vector2(20f, 0f);
        [SerializeField, Range(0.2f, 4f)] private float bladeHeight = 1.2f;
        [SerializeField, Range(0f, 0.6f)] private float heightVariance = 0.3f;
        [SerializeField] private int seed = 20260827;
        [SerializeField] private float layerZ = 0f;

        [Header("物理參數")]
        [SerializeField] private ChainPreset preset;
        [SerializeField, Range(0.5f, 1f)] private float damping = 0.96f;
        [SerializeField] private Vector3 gravity = new Vector3(0f, -6f, 0f);
        [SerializeField, Range(0f, 4f)] private float windInfluence = 1f;
        [SerializeField, Range(1, 16)] private int iterations = 6;
        [SerializeField, Range(0f, 1f)] private float bendStiffness = 0.15f;
        [SerializeField] private SimulationBackend backend = SimulationBackend.Burst;

        [Header("擾動者")]
        [SerializeField] private bool mouseDisturber = true;
        [SerializeField, Range(0.2f, 5f)] private float disturbRadius = 1.6f;
        [SerializeField, Range(0f, 2f)] private float disturbStrength = 0.5f;
        [SerializeField] private Transform[] extraDisturbers;
        [SerializeField] private Camera viewCamera;

        [Header("外觀")]
        [SerializeField, Range(1, 16)] private int subdivisions = 5;
        [SerializeField] private AnimationCurve widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0.05f);
        [SerializeField, Range(0.005f, 0.3f)] private float bladeWidth = 0.06f;
        [SerializeField] private Gradient colorGradient;

        // --- 物理資料（NativeArray，兩條路徑共用）---
        private NativeArray<float3> pos;
        private NativeArray<float3> prevPos;
        private NativeArray<float3> wind;
        private NativeArray<float3> root;
        private NativeArray<float4> disturbers;
        private int maxDisturbers;
        private float segLen;
        private bool allocated;

        // --- 外觀緩衝（重用，零 GC）---
        private Mesh mesh;
        private readonly List<Vector3> controlPoints = new List<Vector3>(8);
        private readonly List<Vector3> verts = new List<Vector3>(4096);
        private readonly List<Vector2> uvs = new List<Vector2>(4096);
        private readonly List<Color> colors = new List<Color>(4096);
        private readonly List<int> tris = new List<int>(8192);

        private int grabbedIndex = -1;
        private float3 grabbedPos;

        private void OnEnable()
        {
            if (colorGradient == null) colorGradient = DefaultGrassGradient();
            if (viewCamera == null) viewCamera = Camera.main;
            Allocate();
            var mf = GetComponent<MeshFilter>();
            mesh = new Mesh { name = "ProcAnim_GrassField" };
            mesh.MarkDynamic();
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; // 大量頂點需 32-bit 索引
            mf.sharedMesh = mesh;

            FixedStepDriver.Instance.OnTick += OnTick;
            GrabRegistry.Register(this);
        }

        private void OnDisable()
        {
            if (FixedStepDriver.Instance != null) FixedStepDriver.Instance.OnTick -= OnTick;
            GrabRegistry.Unregister(this);
            Dispose();
            if (mesh != null) Destroy(mesh);
        }

        private void Allocate()
        {
            segLen = bladeHeight / (pointsPerBlade - 1);
            int total = bladeCount * pointsPerBlade;
            pos = new NativeArray<float3>(total, Allocator.Persistent);
            prevPos = new NativeArray<float3>(total, Allocator.Persistent);
            wind = new NativeArray<float3>(bladeCount, Allocator.Persistent);
            root = new NativeArray<float3>(bladeCount, Allocator.Persistent);
            maxDisturbers = 1 + (extraDisturbers != null ? extraDisturbers.Length : 0);
            disturbers = new NativeArray<float4>(maxDisturbers, Allocator.Persistent);

            var rng = new System.Random(seed);
            Vector3 origin = transform.position;
            for (int bld = 0; bld < bladeCount; bld++)
            {
                float rx = ((float)rng.NextDouble() - 0.5f) * areaSize.x;
                float ry = ((float)rng.NextDouble() - 0.5f) * areaSize.y;
                float h = bladeHeight * (1f + ((float)rng.NextDouble() - 0.5f) * 2f * heightVariance);
                float seg = h / (pointsPerBlade - 1);
                float3 r = new float3(origin.x + rx, origin.y + ry, layerZ);
                root[bld] = r;
                int b = bld * pointsPerBlade;
                for (int j = 0; j < pointsPerBlade; j++)
                {
                    float3 p = r + new float3(0f, seg * j, 0f);
                    pos[b + j] = p;
                    prevPos[b + j] = p;
                }
            }
            allocated = true;
        }

        private void Dispose()
        {
            if (!allocated) return;
            if (pos.IsCreated) pos.Dispose();
            if (prevPos.IsCreated) prevPos.Dispose();
            if (wind.IsCreated) wind.Dispose();
            if (root.IsCreated) root.Dispose();
            if (disturbers.IsCreated) disturbers.Dispose();
            allocated = false;
        }

        private void OnTick(float dt)
        {
            if (!allocated) return;
            float simTime = (float)FixedStepDriver.Instance.SimTime;

            // 主執行緒算風（兩條路徑共用同一份，維持一致）。
            WindField wf = WindField.Instance;
            for (int bld = 0; bld < bladeCount; bld++)
                wind[bld] = wf != null ? (float3)wf.Sample((Vector3)root[bld] + Vector3.up * bladeHeight * 0.5f, simTime) : float3.zero;

            FillDisturbers();

            var pr = new GrassParams
            {
                pointsPerBlade = pointsPerBlade,
                dt = dt,
                dt2 = dt * dt,
                gravity = gravity,
                damping = damping,
                drag = preset != null ? preset.drag : 0.1f,
                windInfluence = windInfluence,
                iterations = iterations,
                segLen = segLen,
                bendStiffness = bendStiffness,
                layerZ = layerZ,
                disturberCount = maxDisturbers,
                disturbRadius = disturbRadius,
            };

            if (backend == SimulationBackend.Burst)
            {
                var job = new GrassSolveJob { pos = pos, prevPos = prevPos, wind = wind, root = root, disturbers = disturbers, pr = pr };
                job.Schedule(bladeCount, 32).Complete();
            }
            else
            {
                for (int bld = 0; bld < bladeCount; bld++)
                    GrassSolver.SolveBlade(bld, pos, prevPos, wind, root, disturbers, pr);
            }

            // debug 抓取：把被抓的點釘到滑鼠處（物理層操作）。
            if (grabbedIndex >= 0 && grabbedIndex < pos.Length)
            {
                float3 g = grabbedPos; g.z = layerZ;
                pos[grabbedIndex] = g;
                prevPos[grabbedIndex] = g;
            }
        }

        private void FillDisturbers()
        {
            int idx = 0;
            // 0 號保留給滑鼠；未啟用時強度設 0。
            float4 mouse = new float4(0, 0, 0, 0);
            if (mouseDisturber && Mouse.current != null && viewCamera != null)
            {
                Vector3 w = ScreenToPlane(Mouse.current.position.ReadValue());
                mouse = new float4(w.x, w.y, layerZ, disturbStrength);
            }
            disturbers[idx++] = mouse;

            if (extraDisturbers != null)
                for (int i = 0; i < extraDisturbers.Length; i++)
                {
                    Transform t = extraDisturbers[i];
                    disturbers[idx++] = t != null
                        ? new float4(t.position.x, t.position.y, layerZ, disturbStrength)
                        : float4.zero;
                }
        }

        private Vector3 ScreenToPlane(Vector2 screen)
        {
            float depth = Mathf.Abs(viewCamera.transform.position.z - layerZ);
            Vector3 w = viewCamera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, depth));
            w.z = layerZ;
            return w;
        }

        private void LateUpdate()
        {
            if (!allocated || mesh == null) return;
            float alpha = FixedStepDriver.Instance.Alpha;

            verts.Clear(); uvs.Clear(); colors.Clear(); tris.Clear();
            for (int bld = 0; bld < bladeCount; bld++)
            {
                controlPoints.Clear();
                int b = bld * pointsPerBlade;
                for (int j = 0; j < pointsPerBlade; j++)
                {
                    float3 p = math.lerp(prevPos[b + j], pos[b + j], alpha);
                    controlPoints.Add((Vector3)p);
                }
                RibbonMeshBuilder.AppendRibbon(
                    controlPoints, pointsPerBlade, subdivisions,
                    widthCurve, bladeWidth, colorGradient,
                    layerZ, true, verts, uvs, colors, tris);
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0, false);
            mesh.RecalculateBounds();
        }

        // --- IGrabbable ---
        /// <inheritdoc/>
        public int PointCount => allocated ? pos.Length : 0;
        /// <inheritdoc/>
        public float LayerZ => layerZ;
        /// <inheritdoc/>
        public Vector3 GetPoint(int index) => (Vector3)pos[index];
        /// <inheritdoc/>
        public void Grab(int index) { grabbedIndex = index; grabbedPos = pos[index]; }
        /// <inheritdoc/>
        public void DragTo(int index, Vector3 worldPos) { if (grabbedIndex == index) grabbedPos = worldPos; }
        /// <inheritdoc/>
        public void Release(int index) { if (grabbedIndex == index) grabbedIndex = -1; }

        // --- IDebugChains ---
        /// <inheritdoc/>
        public int ChainCount => bladeCount;
        /// <inheritdoc/>
        public int GetChainPointCount(int chain) => pointsPerBlade;
        /// <inheritdoc/>
        public Vector3 GetChainPoint(int chain, int localIndex) => (Vector3)pos[chain * pointsPerBlade + localIndex];

        private static Gradient DefaultGrassGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.12f, 0.32f, 0.10f), 0f), new GradientColorKey(new Color(0.45f, 0.85f, 0.30f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }
    }
}
