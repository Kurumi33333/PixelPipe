using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo.Editor
{
    /// <summary>Builds a temporary isolated lighting scene and captures no-light, point-light, and Bloom comparisons.</summary>
    public static class M4LightLab
    {
        private static string OutputDirectory => EchoShots.OutputPath("m4lab");
        private const string ProfilePath = "Assets/Echo/PostFX.asset";

        [MenuItem("Echo/Legacy/M4/Build Scene and Capture Lighting Modes")]
        public static void BuildAndCapture()
        {
            Directory.CreateDirectory(OutputDirectory);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cameraObject = new GameObject("M4 Lab Camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(0f, 4.2f, -8f);
            camera.transform.rotation = Quaternion.Euler(22f, 0f, 0f);
            camera.fieldOfView = 48f;
            camera.allowHDR = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.1f, 0.14f);

            var sunObject = new GameObject("Lab Directional Light");
            var sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.8f;
            sun.transform.rotation = Quaternion.Euler(45f, -25f, 0f);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(2f, 1f, 2f);
            SetMaterial(ground, new Color(0.28f, 0.31f, 0.34f));
            for (int i = 0; i < 3; i++)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Test Cube " + (i + 1);
                cube.transform.position = new Vector3((i - 1) * 1.8f, 0.65f, 0.4f);
                cube.transform.localScale = new Vector3(1.1f, 1.3f, 1.1f);
                SetMaterial(cube, new Color(0.72f, 0.64f, 0.49f));
            }

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            Volume volume = null;
            Bloom bloom = null;
            if (profile != null && profile.TryGet(out bloom))
            {
                var volumeObject = new GameObject("M4 PostFX Volume");
                volume = volumeObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.sharedProfile = profile;
            }
            else Debug.LogWarning("[M4LightLab] PostFX profile/Bloom was not found; Bloom capture will match the light capture.");

            RenderTexture target = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32);
            target.antiAliasing = 2;
            camera.targetTexture = target;
            Texture2D image = new Texture2D(960, 540, TextureFormat.RGB24, false);
            try
            {
                SetPointLight(false);
                if (volume != null) volume.weight = 0f;
                Capture(camera, target, image, "m4lab_nolight.png");

                SetPointLight(true);
                if (volume != null) volume.weight = 0f;
                Capture(camera, target, image, "m4lab_light.png");

                if (volume != null) volume.weight = 1f;
                Capture(camera, target, image, "m4lab_bloom.png");
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = null;
                Object.DestroyImmediate(image);
                target.Release();
                Object.DestroyImmediate(target);
                if (volume != null) Object.DestroyImmediate(volume.gameObject);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            LogProjectFacts();
            Debug.Log("[M4LightLab] Captures saved under " + Path.GetFullPath(OutputDirectory));
        }

        private static void SetPointLight(bool enabled)
        {
            var lightObject = GameObject.Find("M4 Comparison Point Light");
            if (lightObject == null)
            {
                lightObject = new GameObject("M4 Comparison Point Light");
                lightObject.transform.position = new Vector3(0f, 2.4f, -0.4f);
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 0.46f, 0.18f);
                light.intensity = 5f;
                light.range = 7f;
                light.shadows = LightShadows.None;
            }
            lightObject.SetActive(enabled);
        }

        private static void SetMaterial(GameObject target, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader) { color = color };
            target.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static void Capture(Camera camera, RenderTexture target, Texture2D image, string filename)
        {
            camera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            image.Apply(false, false);
            File.WriteAllBytes(Path.Combine(OutputDirectory, filename), image.EncodeToPNG());
            Debug.Log("[M4LightLab] Captured " + filename);
        }

        private static void LogProjectFacts()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline != null)
                Debug.Log($"[M4LightLab] URP: HDR={pipeline.supportsHDR}, MSAA={pipeline.msaaSampleCount}, depthTexture={pipeline.supportsCameraDepthTexture}, additionalLights={pipeline.additionalLightsRenderingMode}");
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile != null && profile.TryGet(out Bloom bloom))
                Debug.Log($"[M4LightLab] Bloom: threshold={bloom.threshold.value}, intensity={bloom.intensity.value}, scatter={bloom.scatter.value}");
            Debug.Log("[M4LightLab] Renderer facts: Universal Forward renderer; active SSAO and TiltShift FullScreenPass; no 2D Renderer. Color grading mode: High Dynamic Range (project asset value 1).");
        }
    }
}
