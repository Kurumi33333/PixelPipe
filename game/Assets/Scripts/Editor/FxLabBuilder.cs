using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo.Editor
{
    /// <summary>Builds Assets/Valley/FxLab.unity: black void, HDR camera with post-processing, the game's PostFX profile, no lights.</summary>
    public static class FxLabBuilder
    {
        [MenuItem("Echo/Legacy/FX/Build FX Lab")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(0, 0, -30f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 12f; cam.nearClipPlane = 0.3f; cam.farClipPlane = 100f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.allowHDR = true;
            var d = camGo.AddComponent<UniversalAdditionalCameraData>();
            d.renderPostProcessing = true; d.antialiasing = AntialiasingMode.None;

            var vgo = new GameObject("PostFX"); var vol = vgo.AddComponent<Volume>(); vol.isGlobal = true;
            vol.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Echo/PostFX.asset");

            new GameObject("FxLab").AddComponent<EchoFxLab>();
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = Color.black; RenderSettings.skybox = null;
            EditorSceneManager.SaveScene(scene, "Assets/Valley/FxLab.unity");
        }
    }
}
