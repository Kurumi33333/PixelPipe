using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Phase B/C/D driver for Linear color space + URP Adaptive Probe Volumes (APV) + Sky Occlusion
    /// calibration in Room01_HomeHomestead.
    /// </summary>
    public static partial class Room01LightingLabEditor
    {
        private const string LightingSettingsAssetPath = LabFolder + "/Room01_LightingSettings.lighting";
        private const string ApvBakingSetAssetPath = LabFolder + "/Room01_APV_BakingSet.asset";
        private const string ApvVolumeGoName = "[Room01_AdaptiveProbeVolume]";
        private const string ReflectionProbeGoName = "[Room01_ReflectionProbe]";

        [MenuItem("Echo/Lighting/Lab/8. Switch Linear + Enable URP APV & Capture Raw")]
        public static void SwitchLinearAndEnableApv()
        {
            if (!EnsureRoom01Active()) return;
            EnsureActiveTreesInScene();
            EnsureLabAssets(out _);

            PlayerSettings.colorSpace = ColorSpace.Linear;
            ConfigureUrpAssetForLinearApv();
            AssetDatabase.SaveAssets();

            RunOt2Iteration("linear_raw", CreateV3Preset(), timedFrames: 60, keepApplied: true);
            Debug.Log($"[LightingLab] SwitchLinearAndEnableApv done | colorSpace={PlayerSettings.colorSpace} | APV=PerPixel L2 | ReflectionProbeBoxProjection=true");
        }

        [MenuItem("Echo/Lighting/Lab/9. Setup & Bake Room 01 APV + Sky Occlusion")]
        public static void SetupAndBakeRoom01Apv()
        {
            if (!EnsureRoom01Active()) return;
            EnsureActiveTreesInScene();
            EnsureLabAssets(out _);
            ConfigureUrpAssetForLinearApv();

            Scene scene = SceneManager.GetActiveScene();
            int giCount = ConfigureStaticGiContributors(out Bounds staticBounds);
            Light sun = ConfigureSunForMixedApv();
            ConfigureAndSaveLightingSettings();
            ProbeVolume pv = ConfigureAdaptiveProbeVolume(staticBounds);
            ProbeVolumeBakingSet bakingSet = ConfigureAndAttachBakingSet(scene);

            // Apply Room01 lighting profile so APV Sky Occlusion samples the intended room atmosphere
            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            if (auth != null) auth.ApplyNow();

            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            var sw = Stopwatch.StartNew();
            bool bakeOk = Lightmapping.Bake();
            sw.Stop();

            RebakeReflectionProbeInScene();
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            long maxApvBytes = MeasureSceneApvAssetBytes(scene);
            Debug.Log($"[LightingLab] APV Bake finished | ok={bakeOk} | elapsed={sw.Elapsed.TotalSeconds:F2}s | " +
                      $"giContributors={giCount} | sunBake={(sun ? sun.lightmapBakeType.ToString() : "none")} | " +
                      $"pvSize={pv.size} | bakingSet={(bakingSet ? bakingSet.name : "null")} | " +
                      $"currentBakingSet={(ProbeReferenceVolume.instance.currentBakingSet ? ProbeReferenceVolume.instance.currentBakingSet.name : "null")} | " +
                      $"maxApvFileMB={maxApvBytes / (1024f * 1024f):F2}");

            RunOt2Iteration("linear_apv_raw", CreateV3Preset(), timedFrames: 60, keepApplied: true);
        }

        [MenuItem("Echo/Lighting/Lab/10. Run Linear + APV L1 A-B Calibration")]
        public static void RunLinearApvL1()
        {
            if (!EnsureRoom01Active()) return;
            SetEchoBounceEnabled(false);

            var l1a = CreateLinearL1Preset(TonemappingMode.ACES);
            ConfigureApvOverridesOnProfile(l1a, indirectScale: 1.0f, skyOccMult: 1.0f);
            RunOt2Iteration("l1a_aces", l1a, timedFrames: 120, keepApplied: false);

            var l1b = CreateLinearL1Preset(TonemappingMode.Neutral);
            ConfigureApvOverridesOnProfile(l1b, indirectScale: 1.0f, skyOccMult: 1.0f);
            RunOt2Iteration("l1b_neutral", l1b, timedFrames: 120, keepApplied: false);
        }

        [MenuItem("Echo/Lighting/Lab/11. Run Linear + APV L2")]
        public static void RunLinearApvL2()
        {
            RunLinearApvPreset("l2", CreateLinearL2Preset(), echoBounceEnabled: false, indirectScale: 1.0f, skyOccMult: 1.15f, timedFrames: 120, persistAsRoomDefault: false);
        }

        [MenuItem("Echo/Lighting/Lab/12. Run Linear + APV L3 Final")]
        public static void RunLinearApvL3Final()
        {
            Ot2Preset p = CreateLinearL3Preset();
            if (!EnsureRoom01Active()) return;
            SetEchoBounceEnabled(false);
            ConfigureApvOverridesOnProfile(p, indirectScale: 0.52f, skyOccMult: 0.52f);
            VolumeProfile prof = LoadOrCreateOt2Profile(p);
            ApplyLiftGammaGain(prof,
                lift: new Vector4(0.985f, 0.99f, 1.02f, -0.03f),
                gamma: new Vector4(0.99f, 0.995f, 1.01f, -0.34f),
                gain: new Vector4(1.20f, 1.18f, 1.14f, 0.62f));
            RunOt2Iteration("l3", p, timedFrames: 300, keepApplied: true);
            PersistWinningProfile(p, prof);
        }

        public static void RunLinearApvPreset(string tag, Ot2Preset preset, bool echoBounceEnabled, float indirectScale, float skyOccMult, int timedFrames, bool persistAsRoomDefault)
        {
            if (!EnsureRoom01Active()) return;
            SetEchoBounceEnabled(echoBounceEnabled);
            ConfigureApvOverridesOnProfile(preset, indirectScale, skyOccMult);
            RunOt2Iteration(tag, preset, timedFrames, keepApplied: persistAsRoomDefault);

            if (persistAsRoomDefault)
            {
                VolumeProfile ot2Profile = LoadOrCreateOt2Profile(preset);
                ApplyApvVolumeComponent(ot2Profile, indirectScale, skyOccMult);
                PersistWinningProfile(preset, ot2Profile);
            }
        }

        private static bool EnsureRoom01Active()
        {
            Scene active = SceneManager.GetActiveScene();
            if (!active.IsValid() || !active.path.EndsWith("Room01_HomeHomestead.unity", StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(Path.GetFullPath(Room01ScenePath)))
                {
                    Debug.LogError($"[LightingLab] Scene not found: {Room01ScenePath}");
                    return false;
                }
                EditorSceneManager.OpenScene(Room01ScenePath, OpenSceneMode.Single);
            }
            return true;
        }

        private static void ConfigureUrpAssetForLinearApv()
        {
            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (!urpAsset) throw new InvalidOperationException($"Missing URP asset: {UrpAssetPath}");

            var so = new SerializedObject(urpAsset);
            SetIntProp(so, "m_LightProbeSystem", 1);          // Adaptive Probe Volumes
            SetIntProp(so, "m_ShEvalMode", 3);                // Per Pixel
            SetIntProp(so, "m_ProbeVolumeSHBands", (int)ProbeVolumeSHBands.SphericalHarmonicsL2);
            SetIntProp(so, "m_ProbeVolumeMemoryBudget", (int)ProbeVolumeTextureMemoryBudget.MemoryBudgetMedium);
            SetBoolProp(so, "m_ReflectionProbeBlending", true);
            SetBoolProp(so, "m_ReflectionProbeBoxProjection", true);
            SetFloatProp(so, "m_ShadowDistance", 90f);
            so.ApplyModifiedPropertiesWithoutUndo();
            urpAsset.shadowDistance = 90f;
            EditorUtility.SetDirty(urpAsset);
        }

        private static void SetIntProp(SerializedObject so, string name, int v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.intValue = v;
        }

        private static void SetBoolProp(SerializedObject so, string name, bool v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.boolValue = v;
        }

        private static void SetFloatProp(SerializedObject so, string name, float v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.floatValue = v;
        }

        private static int ConfigureStaticGiContributors(out Bounds combinedBounds)
        {
            combinedBounds = new Bounds(Vector3.zero, new Vector3(80f, 30f, 80f));
            bool hasBounds = false;
            int count = 0;

            foreach (var mr in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!mr || !mr.enabled || !mr.gameObject.activeInHierarchy) continue;
                if (IsExcludedFromStaticGi(mr)) continue;

                StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
                GameObjectUtility.SetStaticEditorFlags(mr.gameObject, flags | StaticEditorFlags.ContributeGI);
                mr.receiveGI = ReceiveGI.LightProbes;
                EditorUtility.SetDirty(mr.gameObject);

                if (!hasBounds) { combinedBounds = mr.bounds; hasBounds = true; }
                else combinedBounds.Encapsulate(mr.bounds);
                count++;
            }
            return count;
        }

        private static bool IsExcludedFromStaticGi(MeshRenderer mr)
        {
            Transform t = mr.transform;
            while (t != null)
            {
                string n = t.name;
                if (n.IndexOf("Player", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("EchoHero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Pet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Companion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.StartsWith("Mist_", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("SunShaft_", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("[LightingLab]", StringComparison.Ordinal) ||
                    n.StartsWith("[Room01_", StringComparison.Ordinal))
                {
                    return true;
                }
                if (t.GetComponent<Animator>() != null || t.GetComponent<CharacterController>() != null) return true;
                t = t.parent;
            }

            Material mat = mr.sharedMaterial;
            if (mat && mat.shader)
            {
                if (mat.renderQueue >= 3000) return true;
                string sn = mat.shader.name;
                if (sn.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sn.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sn.IndexOf("Sky", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sn.IndexOf("Shaft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sn.IndexOf("Mist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sn.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static Light ConfigureSunForMixedApv()
        {
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l && l.type == LightType.Directional)
                {
                    l.lightmapBakeType = LightmapBakeType.Mixed;
                    EditorUtility.SetDirty(l);
                    return l;
                }
            }
            return null;
        }

        private static void ConfigureAndSaveLightingSettings()
        {
            EnsureFolder(LabFolder);
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingSettingsAssetPath);
            if (!ls)
            {
                ls = new LightingSettings { name = "Room01_LightingSettings" };
                AssetDatabase.CreateAsset(ls, LightingSettingsAssetPath);
            }
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.directSampleCount = 16;
            ls.indirectSampleCount = 128;
            ls.maxBounces = 2;
            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;
            AssetDatabase.SaveAssets();
        }

        private static ProbeVolume ConfigureAdaptiveProbeVolume(Bounds staticBounds)
        {
            var go = GameObject.Find(ApvVolumeGoName) ?? new GameObject(ApvVolumeGoName);
            go.transform.position = staticBounds.center;
            var pv = go.GetComponent<ProbeVolume>() ?? go.AddComponent<ProbeVolume>();
            pv.mode = ProbeVolume.Mode.Local;
            pv.size = staticBounds.size + new Vector3(12f, 16f, 12f);
            pv.fillEmptySpaces = false;
            pv.minRendererVolumeSize = 0.1f;
            pv.overridesSubdivLevels = false;
            EditorUtility.SetDirty(pv);
            return pv;
        }

        private static ProbeVolumeBakingSet ConfigureAndAttachBakingSet(Scene activeScene)
        {
            EnsureFolder(LabFolder);
            string sceneGuid = AssetDatabase.AssetPathToGUID(activeScene.path);
            ProbeVolumeBakingSet found = null;

            foreach (string guid in AssetDatabase.FindAssets("t:ProbeVolumeBakingSet"))
            {
                var candidate = AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(AssetDatabase.GUIDToAssetPath(guid));
                if (candidate != null && candidate.sceneGUIDs != null && candidate.sceneGUIDs.Contains(sceneGuid))
                {
                    found = candidate;
                    break;
                }
            }

            if (!found)
            {
                found = AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(ApvBakingSetAssetPath);
                if (!found)
                {
                    found = ScriptableObject.CreateInstance<ProbeVolumeBakingSet>();
                    found.name = "Room01_APV_BakingSet";
                    typeof(ProbeVolumeBakingSet).GetMethod("SetDefaults", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(found, null);
                    AssetDatabase.CreateAsset(found, ApvBakingSetAssetPath);
                }
                typeof(ProbeVolumeBakingSet).GetProperty("singleSceneMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(found, false);
                found.TryAddScene(sceneGuid);
            }

            found.minDistanceBetweenProbes = 1.0f;
            found.skyOcclusion = true;
            found.skyOcclusionBakingSamples = 128;
            found.skyOcclusionBakingBounces = 2;
            found.skyOcclusionAverageAlbedo = 0.58f;
            found.skyOcclusionBackFaceCulling = false;
            found.skyOcclusionShadingDirection = true;
            EditorUtility.SetDirty(found);
            AssetDatabase.SaveAssets();

            typeof(ProbeVolumeBakingSet).GetMethod("SyncBakingSets", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
            ProbeReferenceVolume.instance.SetActiveBakingSet(found);
            return found;
        }

        const string ProbePath = LabFolder + "/Room01_ReflectionProbe.exr";

        internal static ReflectionProbe EnsureRoomReflectionProbe()
        {
            var go = GameObject.Find(ReflectionProbeGoName) ?? new GameObject(ReflectionProbeGoName);
            if (go.TryGetComponent<ReflectionProbe>(out var existing)) return existing;
            go.transform.position = new Vector3(-1f, 3.2f, -1f);
            var probe = go.AddComponent<ReflectionProbe>();
            probe.boxProjection = true;
            probe.size = new Vector3(64f, 24f, 64f);
            probe.resolution = 256;
            probe.hdr = true;
            probe.intensity = 1.25f;
            probe.importance = 1;
            probe.blendDistance = 1f;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.nearClipPlane = 0.3f;
            probe.farClipPlane = 200f;
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Cubemap>(ProbePath);
            return probe;
        }

        private static Cubemap RebakeReflectionProbeInScene()
        {
            var probe = EnsureRoomReflectionProbe();
            probe.mode = ReflectionProbeMode.Baked;
            var ok = Lightmapping.BakeReflectionProbe(probe, ProbePath);
            if (ok) AssetDatabase.ImportAsset(ProbePath, ImportAssetOptions.ForceUpdate);
            var cubemap = ok ? AssetDatabase.LoadAssetAtPath<Cubemap>(ProbePath) : null;
            if (cubemap)
            {
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = cubemap;
            }
            else
            {
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                probe.RenderProbe();
            }
            EditorUtility.SetDirty(probe);
            var ctrl = EchoDayNightController.Instance;
            if (ctrl && ctrl.gameObject.scene == probe.gameObject.scene)
            {
                ctrl.RefreshReflectionProbes();
                ctrl.ApplyNow();
            }
            return cubemap;
        }

        private static long MeasureSceneApvAssetBytes(Scene scene)
        {
            long maxBytes = 0;
            string sceneDir = Path.GetDirectoryName(Path.GetFullPath(scene.path)) ?? string.Empty;
            string bakingDir = Path.GetDirectoryName(Path.GetFullPath(ApvBakingSetAssetPath)) ?? string.Empty;
            foreach (string dir in new[] { sceneDir, bakingDir }.Distinct())
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*.bytes", SearchOption.AllDirectories))
                {
                    long len = new FileInfo(file).Length;
                    if (len > maxBytes) maxBytes = len;
                }
            }
            return maxBytes;
        }

        private static void SetEchoBounceEnabled(bool enabled)
        {
            foreach (var eb in UnityEngine.Object.FindObjectsByType<EchoBounce>(FindObjectsSortMode.None))
            {
                if (!eb) continue;
                eb.enabled = enabled;
                if (enabled) eb.ApplyBounce();
            }
            if (!enabled) Shader.SetGlobalColor("_EchoBounce", Color.clear);
        }

        private static void ConfigureApvOverridesOnProfile(Ot2Preset preset, float indirectScale, float skyOccMult)
        {
            VolumeProfile profile = LoadOrCreateOt2Profile(preset);
            ApplyApvVolumeComponent(profile, indirectScale, skyOccMult);
        }

        private static void ApplyApvVolumeComponent(VolumeProfile profile, float indirectScale, float skyOccMult)
        {
            var pvOpt = GetOrAddOverride<ProbeVolumesOptions>(profile);
            pvOpt.intensityMultiplier.Override(Mathf.Clamp01(indirectScale));
            pvOpt.skyOcclusionIntensityMultiplier.Override(skyOccMult);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        private static void ApplyLiftGammaGain(VolumeProfile profile, Vector4 lift, Vector4 gamma, Vector4 gain)
        {
            var lgg = GetOrAddOverride<LiftGammaGain>(profile);
            lgg.active = true;
            lgg.lift.Override(lift);
            lgg.gamma.Override(gamma);
            lgg.gain.Override(gain);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        private static void PersistWinningProfile(Ot2Preset winner, VolumeProfile sourceVolumeProfile)
        {
            EnsureRoom01LightingAuthority();
            var roomProfile = AssetDatabase.LoadAssetAtPath<RoomLightingProfile>(Room01LightingProfilePath);
            if (!roomProfile) return;

            PopulateLightingProfile(roomProfile, winner, sourceVolumeProfile);
            EditorUtility.SetDirty(roomProfile);
            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            if (auth != null)
            {
                auth.profile = roomProfile;
                auth.ApplyNow();
                EditorUtility.SetDirty(auth);
            }
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
        }

        private static Ot2Preset CreateLinearL1Preset(TonemappingMode tm)
        {
            Ot2Preset p = CreateV3Preset();
            p.tonemapping = tm;
            p.sunIntensity = tm == TonemappingMode.ACES ? 4.4f : 3.2f;
            p.sunColor = new Color(1.0f, 0.88f, 0.66f, 1f);
            p.shadowStrength = 0.92f;
            p.ambientIntensity = 0.22f;
            p.ambientSky = new Color(0.036f, 0.048f, 0.068f, 1f);
            p.ambientEquator = new Color(0.032f, 0.036f, 0.026f, 1f);
            p.ambientGround = new Color(0.018f, 0.014f, 0.009f, 1f);
            p.fogColor = new Color(0.020f, 0.022f, 0.018f, 1f);
            p.fogDensity = 0.0040f;
            p.postExposure = tm == TonemappingMode.ACES ? 0.05f : -0.10f;
            p.contrast = tm == TonemappingMode.ACES ? 12f : 16f;
            p.saturation = 0f;
            p.bloomThreshold = 1.15f;
            p.bloomIntensity = 0.26f;
            p.bloomScatter = 0.65f;
            p.bloomTint = new Color(1.0f, 0.92f, 0.76f, 1f);
            p.vignetteIntensity = 0.28f;
            p.sunShaftIntensity = 0.28f;
            return p;
        }

        private static Ot2Preset CreateLinearL2Preset()
        {
            Ot2Preset p = CreateLinearL1Preset(TonemappingMode.Neutral);
            p.sunIntensity = 5.4f;
            p.sunColor = new Color(1.0f, 0.92f, 0.78f, 1f);
            p.shadowStrength = 0.92f;
            p.ambientIntensity = 0.24f;
            p.ambientSky = new Color(0.042f, 0.056f, 0.078f, 1f);
            p.ambientEquator = new Color(0.036f, 0.040f, 0.028f, 1f);
            p.ambientGround = new Color(0.020f, 0.015f, 0.010f, 1f);
            p.postExposure = 0.12f;
            p.contrast = 12f;
            p.saturation = -6f;
            p.shadowTint = new Color(0.95f, 0.92f, 0.85f, 1f);
            p.highlightTint = new Color(1.02f, 0.99f, 0.94f, 1f);
            p.bloomThreshold = 1.25f;
            p.bloomIntensity = 0.34f;
            p.bloomScatter = 0.68f;
            p.bloomTint = new Color(1.0f, 0.95f, 0.84f, 1f);
            p.vignetteIntensity = 0.26f;
            p.sunShaftIntensity = 0.24f;
            return p;
        }

        private static Ot2Preset CreateLinearL3Preset()
        {
            Ot2Preset p = CreateLinearL1Preset(TonemappingMode.Neutral);
            p.sunIntensity = 9.6f;
            p.sunColor = new Color(1.0f, 0.92f, 0.78f, 1f);
            p.shadowStrength = 0.97f;
            p.cloudCoverage = 0.58f;
            p.cloudStrength = 0.93f;
            p.ambientIntensity = 0.16f;
            p.ambientSky = new Color(0.020f, 0.026f, 0.038f, 1f);
            p.ambientEquator = new Color(0.017f, 0.019f, 0.013f, 1f);
            p.ambientGround = new Color(0.008f, 0.006f, 0.004f, 1f);
            p.fogColor = new Color(0.011f, 0.012f, 0.010f, 1f);
            p.fogDensity = 0.0034f;
            p.postExposure = 0.16f;
            p.contrast = 22f;
            p.saturation = -8f;
            p.shadowTint = new Color(0.50f, 0.48f, 0.43f, 1f);
            p.highlightTint = new Color(1.0f, 0.96f, 0.86f, 1f);
            p.splitBalance = -10f;
            p.bloomThreshold = 1.35f;
            p.bloomIntensity = 0.38f;
            p.bloomScatter = 0.70f;
            p.bloomTint = new Color(1.0f, 0.94f, 0.82f, 1f);
            p.vignetteIntensity = 0.28f;
            p.sunShaftIntensity = 0.18f;
            return p;
        }
    }
}
