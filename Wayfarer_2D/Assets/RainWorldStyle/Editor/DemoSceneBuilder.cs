using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using ProcAnim.Core;
using ProcAnim.Demo;
using ProcAnim.Environment;

namespace ProcAnim.EditorTools
{
    /// <summary>
    /// ProcAnim 示範場景一鍵產生工具。
    /// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
    ///
    /// 做什麼 / 產出：
    ///   Assets/RainWorldStyle/Materials/GrassRibbon.mat   草叢緞帶材質（ProcAnim/Ribbon Unlit，半透明、頂點色）
    ///   Assets/RainWorldStyle/Materials/GroundDark.mat    地面材質（URP/Unlit 深色）
    ///   Assets/RainWorldStyle/Presets/GrassPreset.asset   草叢 ChainPreset
    ///   Assets/RainWorldStyle/Scenes/ProcAnimDemo_Volume.asset  Global Volume Profile（含 Bloom）
    ///   Assets/RainWorldStyle/Scenes/ProcAnimDemo.unity   示範場景（正交相機 + 風場 + 固定步驅動 + 500 株草 + Debug 疊圖）
    ///   並自動補齊專案 Layer：Ground（沿用 SideActionSetupTool.EnsureLayer）
    ///
    /// 使用方式：Unity 選單 → Tools → ProcAnim → Build Demo Scene。
    ///
    /// 可重複執行：材質 / preset / VolumeProfile 皆載入後就地更新（GUID 不變，引用不會斷）；
    ///             場景整份重建並覆寫同一個場景檔。
    /// </summary>
    public static class DemoSceneBuilder
    {
        private const string Root = "Assets/RainWorldStyle";
        private const string MaterialsDir = Root + "/Materials";
        private const string PresetsDir = Root + "/Presets";
        private const string ScenesDir = Root + "/Scenes";
        private const string GrassMatPath = MaterialsDir + "/GrassRibbon.mat";
        private const string GroundMatPath = MaterialsDir + "/GroundDark.mat";
        private const string GrassPresetPath = PresetsDir + "/GrassPreset.asset";
        private const string VolumePath = ScenesDir + "/ProcAnimDemo_Volume.asset";
        private const string ScenePath = ScenesDir + "/ProcAnimDemo.unity";
        private const string GroundLayer = "Ground";

        [MenuItem("Tools/ProcAnim/Build Demo Scene")]
        public static void BuildDemoScene()
        {
            EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
            EnsureFolders();
            int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayer);

            Material grassMat = EnsureMaterial(GrassMatPath, "ProcAnim/Ribbon Unlit", Color.white);
            Material groundMat = EnsureUnlitMaterial(GroundMatPath, new Color(0.10f, 0.12f, 0.16f));
            ChainPreset grassPreset = EnsureGrassPreset();
            VolumeProfile volumeProfile = EnsureVolumeProfile();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Camera cam = BuildCamera();
            BuildSystems(cam);
            BuildGround(groundMat, groundLayer);
            BuildVolume(volumeProfile);
            BuildGrass(cam, grassMat, grassPreset);
            BuildDirectionalLight();

            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();

            EditorUtility.DisplayDialog("ProcAnim",
                "示範場景已建立：\n" + ScenePath +
                "\n\n草材質：" + GrassMatPath +
                "\npreset：" + GrassPresetPath +
                "\n\n按 Play 後：草會受風擺動，滑鼠左鍵可抓住草尖甩動；左上角 Debug 面板可切換疊圖與 TimeScale。", "好");
        }

        private static Camera BuildCamera()
        {
            var go = new GameObject("Main Camera");
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 5f;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            // 標準 2D-in-3D 擺法：相機在 -Z 看向 +Z，越小（越負）的 z 越靠前（前後遮擋每層 -0.01）。
            go.transform.position = new Vector3(0f, 2.5f, -10f);
            go.transform.rotation = Quaternion.identity;
            go.tag = "MainCamera";
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            return cam;
        }

        private static void BuildSystems(Camera cam)
        {
            var go = new GameObject("[ProcAnim] Systems");
            go.AddComponent<FixedStepDriver>();
            go.AddComponent<WindField>();
            var overlay = go.AddComponent<ProcAnimDebugOverlay>();
            var so = new SerializedObject(overlay);
            var camProp = so.FindProperty("viewCamera");
            if (camProp != null) camProp.objectReferenceValue = cam;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildGround(Material groundMat, int groundLayer)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(40f, 1f, 2f);
            ground.layer = groundLayer;
            var mr = ground.GetComponent<MeshRenderer>();
            mr.sharedMaterial = groundMat;
        }

        private static void BuildVolume(VolumeProfile profile)
        {
            var go = new GameObject("[ProcAnim] Global Volume");
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = profile;
        }

        private static void BuildGrass(Camera cam, Material grassMat, ChainPreset preset)
        {
            var go = new GameObject("GrassField");
            var grass = go.AddComponent<GrassField>(); // RequireComponent 會補 MeshFilter / MeshRenderer
            go.GetComponent<MeshRenderer>().sharedMaterial = grassMat;

            var so = new SerializedObject(grass);
            SetRef(so, "preset", preset);
            SetRef(so, "viewCamera", cam);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildDirectionalLight()
        {
            var go = new GameObject("Directional Light");
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        // ---------- 資產（可重複執行、就地更新）----------

        private static Material EnsureMaterial(string path, string shaderName, Color tint)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError("[DemoSceneBuilder] 找不到 shader：" + shaderName + "，請確認 ProcAnimRibbon.shader 已匯入。");
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            }
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            mat.color = tint;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureUnlitMaterial(string path, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            mat.color = color;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static ChainPreset EnsureGrassPreset()
        {
            ChainPreset preset = AssetDatabase.LoadAssetAtPath<ChainPreset>(GrassPresetPath);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<ChainPreset>();
                AssetDatabase.CreateAsset(preset, GrassPresetPath);
            }
            preset.mass = 0.5f;
            preset.damping = 0.96f;
            preset.gravity = new Vector3(0f, -6f, 0f);
            preset.iterations = 6;
            preset.bendStiffness = 0.15f;
            preset.windInfluence = 1f;
            preset.drag = 0.2f;
            preset.collisionRadius = 0f;
            EditorUtility.SetDirty(preset);
            return preset;
        }

        private static VolumeProfile EnsureVolumeProfile()
        {
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumePath);
            }
            if (!profile.TryGet(out Bloom bloom))
                bloom = profile.Add<Bloom>(true);
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.6f;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.1f;
            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static void SetRef(SerializedObject so, string prop, Object value)
        {
            var p = so.FindProperty(prop);
            if (p != null) p.objectReferenceValue = value;
        }

        private static void EnsureFolders()
        {
            EnsureFolder("Assets", "RainWorldStyle");
            EnsureFolder(Root, "Materials");
            EnsureFolder(Root, "Presets");
            EnsureFolder(Root, "Scenes");
            EnsureFolder(Root, "Prefabs");
        }

        private static void EnsureFolder(string parent, string child)
        {
            string path = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parent, child);
        }
    }
}
