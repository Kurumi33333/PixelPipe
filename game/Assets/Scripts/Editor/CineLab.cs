using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Builds the isolated M3 lab scene (handbook §232): a dummy target, a CinemachineCamera with Follow +
    /// ImpulseListener, an ImpulseSource, and CineLabRunner. Also builds a standalone player so the test runs in PlayMode
    /// without touching the main game scene or EchoCamera.</summary>
    public static class CineLab
    {
        public const string ScenePath = "Assets/Valley/CineLab.unity";

        [MenuItem("Echo/Legacy/M3/Build Cine Lab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 28f; cam.nearClipPlane = 0.3f; cam.farClipPlane = 200f;
            camGo.AddComponent<CinemachineBrain>();
            camGo.tag = "MainCamera";

            var lightGo = new GameObject("Sun");
            var light = lightGo.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.2f; lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(4f, 1f, 4f);

            var target = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            target.name = "Target";
            target.transform.position = new Vector3(0f, 1f, 0f);
            target.transform.localScale = Vector3.one * 1.6f;
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.9f, 0.6f, 0.3f) };
            target.GetComponent<Renderer>().sharedMaterial = mat;

            var vcamGo = new GameObject("CM Follow");
            var vcam = vcamGo.AddComponent<CinemachineCamera>();
            vcam.Follow = target.transform;
            var follow = vcamGo.AddComponent<CinemachineFollow>();
            follow.FollowOffset = new Vector3(0f, 5f, -7f);
            vcamGo.AddComponent<CinemachineImpulseListener>();
            vcam.LookAt = target.transform;
            vcamGo.AddComponent<CinemachineHardLookAt>();
            vcamGo.transform.position = new Vector3(0f, 6f, -7f);
            var lens = vcam.Lens; lens.FieldOfView = 28f; vcam.Lens = lens;

            var impulseGo = new GameObject("Impulse Source");
            var source = impulseGo.AddComponent<CinemachineImpulseSource>();
            source.DefaultVelocity = new Vector3(0.2f, -0.6f, 0.3f);

            var runnerGo = new GameObject("CineLabRunner");
            var runner = runnerGo.AddComponent<CineLabRunner>();
            runner.vcam = vcam; runner.impulse = source; runner.target = target.transform;

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[CineLab] scene saved {ScenePath}");
        }

        [MenuItem("Echo/Legacy/M3/Build Cine Lab Player")]
        public static void BuildPlayer()
        {
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Build/CineLab.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };
            var rep = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[CineLab] player build {rep.summary.result}");
        }

        [MenuItem("Echo/Legacy/M3/Run Lab (build scene + player)")]
        public static void BuildAll() { BuildScene(); BuildPlayer(); }
    }
}
