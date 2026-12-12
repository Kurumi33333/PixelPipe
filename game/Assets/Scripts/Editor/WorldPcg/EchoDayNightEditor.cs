using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Editor setup and 4-state (Dawn / Day / Dusk / Night) visual verification runner
    /// for the HD-2D Day/Night lighting system on Room01_HomeHomestead.
    /// </summary>
    public static class EchoDayNightEditor
    {
        private const string ProfilePath = "Assets/Valley/Pcg/Rooms/LightingLab/Room01_DayNightProfile.asset";
        private const string SkyboxPath = "Assets/Resources/Sky/EchoForestSky.mat";
        private const string OutputDirRelative = "../local/lighting-lab";
        private const string ControllerGoName = "[Room01_DayNightController]";

        [MenuItem("Echo/Lighting/Day-Night/1. Setup Room 01 Day-Night System")]
        public static void SetupRoom01DayNightSystem()
        {
            var volume = GameObject.Find("RoomCinemaVolume")?.GetComponent<Volume>();
            var camera = Camera.main;
            if (!camera || !volume) throw new InvalidOperationException("Room camera and cinema volume are required.");
            var profile = LoadPreset(GridRoomPlan.LoadOrCreateRoom01().lightingPreset);
            ConfigureRoom(camera.GetUniversalAdditionalCameraData(), volume, RenderSettings.sun, profile);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            Debug.Log($"[DayNight] Room 01 configured with {profile.name}");
        }

        [MenuItem("Echo/Lighting/Day-Night/2. Capture 4-Time-of-Day Showcase")]
        public static void CaptureFourTimeOfDayShowcase()
        {
            var ctrl = UnityEngine.Object.FindFirstObjectByType<EchoDayNightController>();
            if (!ctrl || !ctrl.profile)
            {
                SetupRoom01DayNightSystem();
                ctrl = UnityEngine.Object.FindFirstObjectByType<EchoDayNightController>();
            }
            Camera cam = Camera.main;
            if (!ctrl || !cam) return;

            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);

            float origHour = ctrl.timeOfDay;
            var shots = new (string file, EchoTimePreset preset)[]
            {
                ("tod_01_dawn.png", EchoTimePreset.Dawn),
                ("tod_02_day.png", EchoTimePreset.Day),
                ("tod_03_dusk.png", EchoTimePreset.Dusk),
                ("tod_04_night.png", EchoTimePreset.Night)
            };

            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            try
            {
                cam.targetTexture = rt;
                foreach (var (file, preset) in shots)
                {
                    ctrl.SetPreset(preset, instant: true);
                    for (int w = 0; w < 12; w++) cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outputDir, file), tex.EncodeToPNG());
                    Debug.Log($"[DayNight] Captured {preset} ({ctrl.timeOfDay:F1}h) -> {file}");
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                ctrl.SetTimeOfDay(origHour, instant: true);
                EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
                AssetDatabase.SaveAssets();
            }
        }

        internal static readonly string[] Presets = { "Village", "Forest", "Snow", "Cave" };

        internal static EchoDayNightProfile LoadPreset(string preset, bool createDefault = true)
        {
            if (string.IsNullOrEmpty(preset)) preset = Presets[0];
            if (Array.IndexOf(Presets, preset) < 0)
                throw new ArgumentException($"Unknown lighting preset: {preset}");
            var path = preset == Presets[0] ? ProfilePath : $"Assets/Echo/Settings/DayNight_{preset}.asset";
            var profile = AssetDatabase.LoadAssetAtPath<EchoDayNightProfile>(path);
            if (!profile && createDefault && path == ProfilePath)
            {
                profile = ScriptableObject.CreateInstance<EchoDayNightProfile>();
                profile.skyboxMaterial = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
                profile.PopulateOt2Defaults();
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            if (!profile || profile.keyframes == null || profile.keyframes.Length == 0)
                throw new InvalidOperationException($"Missing lighting keyframes: {path}");
            float previous = -1f;
            foreach (var key in profile.keyframes)
            {
                if (!(key.hour >= 0f && key.hour < 24f && key.hour > previous))
                    throw new InvalidOperationException($"Expected increasing hours in [0,24): {path} at {key.hour}");
                if (!(key.reflectionIntensity >= 0f && key.reflectionIntensity <= 2f))
                    throw new InvalidOperationException($"Invalid reflection intensity: {path} at {key.hour}");
                previous = key.hour;
            }
            return profile;
        }

        internal static void ConfigureRoom(UniversalAdditionalCameraData camera, Volume volume, Light sun, EchoDayNightProfile profile)
        {
            var lighting = AssetDatabase.LoadAssetAtPath<RoomLightingProfile>(Room01LightingLabEditor.Room01LightingProfilePath);
            if (!lighting || !lighting.globalVolumeProfile)
                throw new InvalidOperationException("Missing room lighting or cinema profile.");
            var renderer = Room01LightingLabEditor.BindRoomCamera(camera);
            var authority = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            if (!authority) authority = volume.gameObject.AddComponent<EchoRoomLightingAuthority>();
            authority.profile = lighting;
            authority.globalVolume = volume;
            authority.ApplyNow();

            var ctrl = UnityEngine.Object.FindFirstObjectByType<EchoDayNightController>();
            if (!ctrl) ctrl = new GameObject(ControllerGoName).AddComponent<EchoDayNightController>();
            ctrl.profile = profile;
            ctrl.activeRenderer = renderer;
            ctrl.lightingAuthority = authority;
            ctrl.mainLight = sun;
            ctrl.ResolveReferences();
            if (!ctrl.mainLight) throw new InvalidOperationException("A directional light is required.");
            ctrl.mainLight.shadowBias = 0.025f;
            ctrl.mainLight.shadowNormalBias = 0.22f;
            ctrl.mainLight.shadowNearPlane = 0.2f;
            ctrl.ApplyNow();
        }
    }
}
