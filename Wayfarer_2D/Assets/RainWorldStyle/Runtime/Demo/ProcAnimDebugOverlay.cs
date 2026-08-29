using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.InputSystem;
using ProcAnim.Core;
using ProcAnim.Environment;

namespace ProcAnim.Demo
{
    /// <summary>
    /// 執行期 Debug 疊圖與互動工具（IMGUI + GL）：
    ///   - 切換疊圖：物理質點 / 約束線 / 風向 / 外觀點；
    ///   - Time.timeScale 滑桿（0.05~2），驗證渲染插值在慢動作下平滑（驗收 #3）；
    ///   - 幀率與「本幀 GC 配置量」顯示；
    ///   - 滑鼠可抓住任何一條鏈的任一點並甩動（驗證外觀延遲與約束穩定性，驗收 #6）。
    /// 抓取是物理層操作（透過 <see cref="IGrabbable"/>），不影響外觀層分離。
    /// </summary>
    public sealed class ProcAnimDebugOverlay : MonoBehaviour
    {
        [Header("疊圖開關")]
        [SerializeField] private bool showPhysicsPoints = true;
        [SerializeField] private bool showConstraints = true;
        [SerializeField] private bool showWind = false;
        [SerializeField] private bool showCosmeticPoints = false;

        [Header("互動")]
        [SerializeField] private Camera viewCamera;
        [SerializeField, Range(0.1f, 3f)] private float grabRadius = 0.8f;
        [SerializeField] private float planeZ = 0f;

        private IGrabbable grabbed;
        private int grabbedIndex = -1;

        private Material lineMat;
        private float fpsSmooth;
        private long lastGcBytes;
        private long gcPerFrame;

        private void Awake()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            lastGcBytes = System.GC.GetTotalMemory(false);
        }

        private void OnEnable()
        {
            // URP 使用 SRP 迴圈，不呼叫 OnRenderObject，改掛到相機渲染結束事件畫 GL 疊圖。
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        }

        private void Update()
        {
            // FPS 平滑與 GC/frame 估計。
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f) fpsSmooth = Mathf.Lerp(fpsSmooth, 1f / dt, 0.1f);
            long now = System.GC.GetTotalMemory(false);
            gcPerFrame = Mathf.Max(0, (int)(now - lastGcBytes));
            lastGcBytes = now;

            HandleGrab();
        }

        private void HandleGrab()
        {
            var mouse = Mouse.current;
            if (mouse == null || viewCamera == null) return;
            Vector3 world = ScreenToPlane(mouse.position.ReadValue());

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (GrabRegistry.FindNearest(world, grabRadius, out IGrabbable t, out int i))
                {
                    grabbed = t; grabbedIndex = i; grabbed.Grab(i);
                }
            }
            else if (mouse.leftButton.isPressed && grabbed != null)
            {
                grabbed.DragTo(grabbedIndex, world);
            }
            else if (mouse.leftButton.wasReleasedThisFrame && grabbed != null)
            {
                grabbed.Release(grabbedIndex);
                grabbed = null; grabbedIndex = -1;
            }
        }

        private Vector3 ScreenToPlane(Vector2 screen)
        {
            float depth = Mathf.Abs(viewCamera.transform.position.z - planeZ);
            Vector3 w = viewCamera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, depth));
            w.z = planeZ;
            return w;
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(10, 10, 260, 320), GUI.skin.box);
            GUILayout.Label("<b>ProcAnim Debug</b>", RichLabel());
            GUILayout.Label($"FPS: {fpsSmooth:0.0}   GC/frame: {gcPerFrame} B");

            showPhysicsPoints = GUILayout.Toggle(showPhysicsPoints, " 物理質點");
            showConstraints = GUILayout.Toggle(showConstraints, " 約束線");
            showWind = GUILayout.Toggle(showWind, " 風向");
            showCosmeticPoints = GUILayout.Toggle(showCosmeticPoints, " 外觀點（後續階段）");

            GUILayout.Space(6);
            GUILayout.Label($"TimeScale: {Time.timeScale:0.00}");
            Time.timeScale = GUILayout.HorizontalSlider(Time.timeScale, 0.05f, 2f);

            GUILayout.Space(6);
            GUILayout.Label("滑鼠左鍵：抓住最近的鏈點並甩動");
            GUILayout.EndArea();
        }

        private static GUIStyle richStyle;
        private static GUIStyle RichLabel()
        {
            if (richStyle == null) richStyle = new GUIStyle(GUI.skin.label) { richText = true };
            return richStyle;
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (viewCamera != null && cam != viewCamera) return;
            if (!showPhysicsPoints && !showConstraints && !showWind && !showCosmeticPoints) return;

            EnsureMaterial();
            lineMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadProjectionMatrix(cam.projectionMatrix);
            GL.modelview = cam.worldToCameraMatrix;
            GL.Begin(GL.LINES);

            var targets = GrabRegistry.Targets;
            for (int t = 0; t < targets.Count; t++)
            {
                if (targets[t] is IDebugChains dc)
                {
                    int chains = dc.ChainCount;
                    for (int c = 0; c < chains; c++)
                    {
                        int pc = dc.GetChainPointCount(c);
                        for (int i = 0; i < pc; i++)
                        {
                            Vector3 p = dc.GetChainPoint(c, i);
                            if (showConstraints && i > 0)
                            {
                                GL.Color(new Color(0.2f, 0.9f, 1f, 0.6f));
                                Vector3 prev = dc.GetChainPoint(c, i - 1);
                                GL.Vertex(prev); GL.Vertex(p);
                            }
                            if (showPhysicsPoints)
                                DrawCross(p, 0.04f, i == 0 ? Color.red : Color.yellow);
                        }
                    }
                }
            }

            if (showWind && WindField.Instance != null)
                DrawWind(WindField.Instance);

            GL.End();
            GL.PopMatrix();
        }

        private void DrawWind(WindField wf)
        {
            GL.Color(new Color(1f, 1f, 1f, 0.4f));
            float time = FixedStepDriver.Instance != null ? (float)FixedStepDriver.Instance.SimTime : Time.time;
            for (float x = -10f; x <= 10f; x += 2.5f)
                for (float y = 0f; y <= 6f; y += 2f)
                {
                    Vector3 p = new Vector3(x, y, planeZ);
                    Vector3 w = wf.Sample(p, time);
                    Vector3 tip = p + Vector3.ClampMagnitude(w, 1.2f) * 0.4f;
                    GL.Vertex(p); GL.Vertex(tip);
                }
        }

        private void DrawCross(Vector3 p, float s, Color col)
        {
            GL.Color(col);
            GL.Vertex(p + new Vector3(-s, 0, 0)); GL.Vertex(p + new Vector3(s, 0, 0));
            GL.Vertex(p + new Vector3(0, -s, 0)); GL.Vertex(p + new Vector3(0, s, 0));
        }

        private void EnsureMaterial()
        {
            if (lineMat != null) return;
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            lineMat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            lineMat.SetInt("_ZWrite", 0);
            lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        }

        private void OnDestroy()
        {
            if (lineMat != null) Destroy(lineMat);
        }
    }
}
