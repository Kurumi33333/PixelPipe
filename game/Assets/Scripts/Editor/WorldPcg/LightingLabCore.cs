using System;
using System.IO;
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
    /// Core infrastructure for Room 01 HD-2D Lighting Lab: isolated URP Renderer,
    /// persisted VolumeProfiles, RoomLightingProfile authority, and asset/folder migration.
    /// </summary>
    public static partial class Room01LightingLabEditor
    {
        private const string UrpAssetPath = "Assets/Echo/EchoURP.asset";
        private const string SourceRendererPath = "Assets/Echo/EchoRenderer.asset";
        private const string Room01ScenePath = "Assets/Valley/Rooms/Room01_HomeHomestead.unity";
        private const string LabFolder = "Assets/Valley/Pcg/Rooms/LightingLab";
        private const string LabRendererPath = LabFolder + "/Room01LabRenderer_Clean.asset";
        private const string LabCleanProfilePath = LabFolder + "/Room01_Lab_CleanBaseline_Profile.asset";
        internal const string Room01LightingProfilePath = LabFolder + "/Room01_LightingProfile.asset";
        private const string TransientVolumeName = "[Room01_LightingLab_Volume]";
        private const string OutputDirRelative = "../local/lighting-lab";

        private struct RenderSettingsSnapshot
        {
            public AmbientMode ambientMode;
            public Color ambientSkyColor;
            public Color ambientEquatorColor;
            public Color ambientGroundColor;
            public float ambientIntensity;
            public bool fog;
            public FogMode fogMode;
            public Color fogColor;
            public float fogDensity;

            public static RenderSettingsSnapshot Capture()
            {
                return new RenderSettingsSnapshot
                {
                    ambientMode = RenderSettings.ambientMode,
                    ambientSkyColor = RenderSettings.ambientSkyColor,
                    ambientEquatorColor = RenderSettings.ambientEquatorColor,
                    ambientGroundColor = RenderSettings.ambientGroundColor,
                    ambientIntensity = RenderSettings.ambientIntensity,
                    fog = RenderSettings.fog,
                    fogMode = RenderSettings.fogMode,
                    fogColor = RenderSettings.fogColor,
                    fogDensity = RenderSettings.fogDensity
                };
            }

            public void Apply()
            {
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientSkyColor = ambientSkyColor;
                RenderSettings.ambientEquatorColor = ambientEquatorColor;
                RenderSettings.ambientGroundColor = ambientGroundColor;
                RenderSettings.ambientIntensity = ambientIntensity;
                RenderSettings.fog = fog;
                RenderSettings.fogMode = fogMode;
                RenderSettings.fogColor = fogColor;
                RenderSettings.fogDensity = fogDensity;
            }
        }

        [MenuItem("Echo/Lighting/Lab/0. Revert Lab Renderer From EchoURP")]
        public static void RevertLabRendererFromUrp()
        {
            GameObject existingTransient = GameObject.Find(TransientVolumeName);
            if (existingTransient != null)
                UnityEngine.Object.DestroyImmediate(existingTransient);

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                var camData = mainCam.GetUniversalAdditionalCameraData();
                if (camData != null)
                    SetCameraRendererIndex(camData, -1);
            }

            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            var labRenderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(LabRendererPath);
            if (urpAsset != null)
            {
                var urpSo = new SerializedObject(urpAsset);
                var listProp = urpSo.FindProperty("m_RendererDataList");
                urpSo.FindProperty("m_DefaultRendererIndex").intValue = 0;

                if (labRenderer != null)
                {
                    for (int i = listProp.arraySize - 1; i >= 1; i--)
                    {
                        if (listProp.GetArrayElementAtIndex(i).objectReferenceValue == labRenderer)
                            listProp.DeleteArrayElementAtIndex(i);
                    }
                }
                urpSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(urpAsset);
                AssetDatabase.SaveAssets();
            }

            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            Debug.Log("[LightingLab] Reverted EchoURP to Index 0 only and reset Main Camera renderer index to Default (-1).");
        }

        [MenuItem("Echo/Lighting/Lab/1. Setup Isolated Lab Assets")]
        public static void SetupLabAssets()
        {
            EnsureLabAssets(out int rendererIndex);
            Debug.Log($"[LightingLab] Isolated Round 1 assets ready. LabRendererIndex={rendererIndex}, Path={LabRendererPath}, Profile={LabCleanProfilePath}");
        }

        [MenuItem("Echo/Lighting/Lab/Toggle Clean Baseline In Viewport")]
        public static void ToggleCleanBaselineInViewport()
        {
            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                Debug.LogError("[LightingLab] Camera.main not found.");
                return;
            }

            EnsureLabAssets(out int labRendererIndex);
            var camData = mainCam.GetUniversalAdditionalCameraData();
            GameObject existing = GameObject.Find(TransientVolumeName);

            if (existing != null)
            {
                UnityEngine.Object.DestroyImmediate(existing);
                SetCameraRendererIndex(camData, -1);
                Debug.Log("[LightingLab] Clean Baseline OFF (restored Default Renderer & RoomCinemaVolume).");
            }
            else
            {
                VolumeProfile cleanProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(LabCleanProfilePath);
                var go = new GameObject(TransientVolumeName) { hideFlags = HideFlags.DontSave };
                var vol = go.AddComponent<Volume>();
                vol.isGlobal = true;
                vol.priority = 50f;
                vol.weight = 1f;
                vol.sharedProfile = cleanProfile;

                camData.SetRenderer(labRendererIndex);
                Debug.Log($"[LightingLab] Clean Baseline ON (Renderer {labRendererIndex}, transient Volume priority 50).");
            }

            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        [MenuItem("Echo/Lighting/Fix All VolumeProfile Serialization")]
        public static void FixVolumeProfileSerialization()
        {
            EnsureFolder(LabFolder);
            var cleanProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(LabCleanProfilePath);
            if (!cleanProfile)
            {
                cleanProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(cleanProfile, LabCleanProfilePath);
            }
            CleanupVolumeProfileSubAssets(cleanProfile);
            ConfigureCleanBaselineProfile(cleanProfile);
            EditorUtility.SetDirty(cleanProfile);

            const string cinemaPath = "Assets/Valley/Pcg/Rooms/Room01CinemaProfile.asset";
            var cinemaProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(cinemaPath);
            if (!cinemaProfile)
            {
                cinemaProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(cinemaProfile, cinemaPath);
            }
            CleanupVolumeProfileSubAssets(cinemaProfile);

            var tm = GetOrAddOverride<Tonemapping>(cinemaProfile);
            tm.active = true;
            tm.mode.Override(TonemappingMode.ACES);

            var ca = GetOrAddOverride<ColorAdjustments>(cinemaProfile);
            ca.active = true;
            ca.postExposure.Override(-0.08f);
            ca.contrast.Override(9f);
            ca.saturation.Override(2f);

            var vig = GetOrAddOverride<Vignette>(cinemaProfile);
            vig.active = true;
            vig.intensity.Override(0.20f);
            vig.smoothness.Override(0.68f);

            var bl = GetOrAddOverride<Bloom>(cinemaProfile);
            bl.active = true;
            bl.highQualityFiltering.Override(true);
            bl.threshold.Override(0.88f);
            bl.intensity.Override(0.55f);
            bl.scatter.Override(0.76f);

            var dof = GetOrAddOverride<DepthOfField>(cinemaProfile);
            dof.active = true;
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(33.85f);
            dof.aperture.Override(2.8f);
            dof.focalLength.Override(235f);

            EditorUtility.SetDirty(cinemaProfile);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(LabCleanProfilePath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(cinemaPath, ImportAssetOptions.ForceUpdate);

            EchoZoneVolumeEditor.RepairAllZoneProfiles();
            PcgSceneBuilder.RepairPcgCinemaProfile();

            Debug.Log("[LightingLab] Fixed VolumeProfile sub-asset serialization across CleanBaseline, Room01CinemaProfile, Zone_Outdoor, Zone_Forest, and PcgCinemaProfile.");
        }

        [MenuItem("Echo/Assets/Migrate Nature Folders & Repair Profiles")]
        public static void MigrateNatureFoldersAndRepairProfiles()
        {
            MoveFolderIfNeeded("Assets/Valley/Prefabs/自然", "Assets/Valley/Prefabs/Nature");
            MoveFolderIfNeeded("Assets/Valley/Materials/自然", "Assets/Valley/Materials/Nature");
            MoveFolderIfNeeded("Assets/Valley/Meshes/自然", "Assets/Valley/Meshes/Nature");

            FixVolumeProfileSerialization();
            EnsureRoom01LightingAuthority();
            PcgAssetScanner.ScanAndSave();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[LightingLab] Migrated Nature folders, repaired all VolumeProfiles, attached Room01LightingAuthority, and refreshed AssetCatalog.");
        }

        public static void EnsureRoom01LightingAuthority()
        {
            EnsureFolder(LabFolder);
            var lightingProfile = AssetDatabase.LoadAssetAtPath<RoomLightingProfile>(Room01LightingProfilePath);
            if (!lightingProfile)
            {
                lightingProfile = ScriptableObject.CreateInstance<RoomLightingProfile>();
                lightingProfile.ambientMode = AmbientMode.Trilight;
                lightingProfile.ambientIntensity = 0.22f;
                lightingProfile.ambientSkyColor = new Color(0.11f, 0.14f, 0.16f, 1f);
                lightingProfile.ambientEquatorColor = new Color(0.10f, 0.12f, 0.10f, 1f);
                lightingProfile.ambientGroundColor = new Color(0.06f, 0.06f, 0.05f, 1f);
                lightingProfile.fog = true;
                lightingProfile.fogMode = FogMode.ExponentialSquared;
                lightingProfile.fogColor = new Color(0.05f, 0.06f, 0.05f, 1f);
                lightingProfile.fogDensity = 0.0042f;
                lightingProfile.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Sky/EchoForestSky.mat");
                lightingProfile.reflectionIntensity = 1.0f;
                lightingProfile.globalVolumeProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Ot2ProfilePath);
                AssetDatabase.CreateAsset(lightingProfile, Room01LightingProfilePath);
                EditorUtility.SetDirty(lightingProfile);
                AssetDatabase.SaveAssets();
            }

            Scene active = SceneManager.GetActiveScene();
            if (!active.IsValid() || !active.path.EndsWith("Room01_HomeHomestead.unity", StringComparison.OrdinalIgnoreCase))
                active = EditorSceneManager.OpenScene(Room01ScenePath, OpenSceneMode.Single);

            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            if (!auth)
            {
                var authGo = new GameObject("[Room01_LightingAuthority]");
                auth = authGo.AddComponent<EchoRoomLightingAuthority>();
            }
            auth.profile = lightingProfile;
            var roomVolGo = GameObject.Find("RoomCinemaVolume");
            if (roomVolGo) auth.globalVolume = roomVolGo.GetComponent<Volume>();
            auth.ApplyNow();
            EditorUtility.SetDirty(auth);
            EditorSceneManager.SaveScene(active);
        }

        private static void MoveFolderIfNeeded(string src, string dst)
        {
            if (AssetDatabase.IsValidFolder(src) && !AssetDatabase.IsValidFolder(dst))
            {
                string err = AssetDatabase.MoveAsset(src, dst);
                if (!string.IsNullOrEmpty(err))
                    Debug.LogError($"[LightingLab] MoveAsset {src} -> {dst} failed: {err}");
                else
                    Debug.Log($"[LightingLab] Moved {src} -> {dst}");
            }
        }

        private static void EnsureLabAssets(out int labRendererIndex)
        {
            EnsureFolder(LabFolder);

            if (AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(LabRendererPath) == null)
            {
                if (!AssetDatabase.CopyAsset(SourceRendererPath, LabRendererPath))
                    throw new InvalidOperationException($"Failed to copy {SourceRendererPath} to {LabRendererPath}");
                AssetDatabase.ImportAsset(LabRendererPath, ImportAssetOptions.ForceUpdate);
            }

            var labRenderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(LabRendererPath);
            if (labRenderer == null)
                throw new InvalidOperationException($"Failed to load {LabRendererPath}");

            foreach (var feature in labRenderer.rendererFeatures)
            {
                if (feature == null) continue;
                if (feature.name == "SSAO" || feature.name == "EchoHaze" || feature.name == "TiltShift" || feature.name == "Painterly")
                {
                    feature.SetActive(false);
                    EditorUtility.SetDirty(feature);
                }
            }
            EditorUtility.SetDirty(labRenderer);

            labRendererIndex = EnsureRendererIndex(labRenderer);

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(LabCleanProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, LabCleanProfilePath);
            }

            CleanupVolumeProfileSubAssets(profile);
            ConfigureCleanBaselineProfile(profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        private static int EnsureRendererIndex(ScriptableRendererData labRenderer)
        {
            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (urpAsset == null)
                throw new InvalidOperationException($"Failed to load {UrpAssetPath}");

            var urpSo = new SerializedObject(urpAsset);
            var listProp = urpSo.FindProperty("m_RendererDataList");
            int labRendererIndex = -1;
            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (listProp.GetArrayElementAtIndex(i).objectReferenceValue == labRenderer)
                {
                    labRendererIndex = i;
                    break;
                }
            }

            if (labRendererIndex < 0)
            {
                labRendererIndex = listProp.arraySize;
                listProp.InsertArrayElementAtIndex(labRendererIndex);
                listProp.GetArrayElementAtIndex(labRendererIndex).objectReferenceValue = labRenderer;
                urpSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(urpAsset);
            }

            return labRendererIndex;
        }

        // Reuse the registered room renderer without running the lab's feature reset.
        internal static UniversalRendererData BindRoomCamera(UniversalAdditionalCameraData camera)
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(LabRendererPath);
            if (!renderer) throw new InvalidOperationException($"Missing room renderer: {LabRendererPath}");
            camera.SetRenderer(EnsureRendererIndex(renderer));
            camera.renderShadows = true;
            camera.renderPostProcessing = true;
            camera.requiresDepthOption = CameraOverrideOption.On;
            camera.requiresColorOption = CameraOverrideOption.On;
            camera.antialiasing = AntialiasingMode.TemporalAntiAliasing;
            camera.taaSettings.baseBlendFactor = 0.82f;
            camera.taaSettings.varianceClampScale = 0.9f;
            camera.taaSettings.contrastAdaptiveSharpening = 0.18f;
            return renderer;
        }

        private static void ConfigureCleanBaselineProfile(VolumeProfile profile)
        {
            var tm = GetOrAddOverride<Tonemapping>(profile);
            tm.active = true;
            tm.mode.Override(TonemappingMode.ACES);

            var ca = GetOrAddOverride<ColorAdjustments>(profile);
            ca.active = true;
            ca.postExposure.Override(0f);
            ca.contrast.Override(0f);
            ca.saturation.Override(0f);

            var bloom = GetOrAddOverride<Bloom>(profile);
            bloom.active = true;
            bloom.threshold.Override(0.88f);
            bloom.intensity.Override(0.55f);
            bloom.scatter.Override(0.76f);
            bloom.clamp.Override(65472f);
            bloom.highQualityFiltering.Override(true);
            bloom.downscale.Override(BloomDownscaleMode.Half);
            bloom.maxIterations.Override(6);

            var dof = GetOrAddOverride<DepthOfField>(profile);
            dof.active = true;
            dof.mode.Override(DepthOfFieldMode.Off);

            var vig = GetOrAddOverride<Vignette>(profile);
            vig.active = true;
            vig.intensity.Override(0f);
            vig.smoothness.Override(0.68f);
        }

        private static void CleanupVolumeProfileSubAssets(VolumeProfile profile)
        {
            profile.components.RemoveAll(c => c == null);
            string path = AssetDatabase.GetAssetPath(profile);
            if (!string.IsNullOrEmpty(path))
            {
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (sub == null || sub == profile) continue;
                    if (!profile.components.Contains(sub as VolumeComponent))
                        UnityEngine.Object.DestroyImmediate(sub, true);
                }
            }
        }

        private static T GetOrAddOverride<T>(VolumeProfile profile) where T : VolumeComponent
        {
            profile.components.RemoveAll(c => c == null);
            if (!profile.TryGet<T>(out var comp) || comp == null)
                comp = profile.Add<T>(true);
            if (!AssetDatabase.Contains(comp) && AssetDatabase.Contains(profile))
                AssetDatabase.AddObjectToAsset(comp, profile);
            EditorUtility.SetDirty(comp);
            EditorUtility.SetDirty(profile);
            return comp;
        }

        private static void EnsureFolder(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static int GetCameraRendererIndex(UniversalAdditionalCameraData camData)
        {
            var so = new SerializedObject(camData);
            var prop = so.FindProperty("m_RendererIndex");
            return prop != null ? prop.intValue : 0;
        }

        private static void SetCameraRendererIndex(UniversalAdditionalCameraData camData, int rendererIndex)
        {
            var so = new SerializedObject(camData);
            var prop = so.FindProperty("m_RendererIndex");
            if (prop != null)
            {
                prop.intValue = rendererIndex;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static float ComputeAmbientProbeL0Sum()
        {
            var p = RenderSettings.ambientProbe;
            return p[0, 0] + p[1, 0] + p[2, 0];
        }

        private static void RefreshOptionalRoomHelpers()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (string typeName in new[] { "EchoRoomCloudCookie", "EchoBounce" })
                {
                    Type t = asm.GetType(typeName) ?? asm.GetType("EchoDemo." + typeName) ?? asm.GetType("EchoDemo.Rendering." + typeName);
                    if (t == null) continue;
                    var comp = UnityEngine.Object.FindFirstObjectByType(t);
                    if (comp == null) continue;
                    MethodInfo m = t.GetMethod("ForceRender", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                ?? t.GetMethod("ApplyBounce", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (m != null)
                    {
                        var parms = m.GetParameters();
                        object[] args = parms.Length == 0 ? null : new object[parms.Length];
                        m.Invoke(comp, args);
                    }
                }
            }
        }
    }
}
