using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo.Editor
{
    /// <summary>
    /// Creates pre-configured HD-2D URP Zone Volumes (Outdoor / Indoor / Forest / Cave)
    /// with independent Color Grading, Bloom, Bokeh DOF, and Vignette profiles that blend smoothly via BoxCollider.
    /// </summary>
    public static class EchoZoneVolumeEditor
    {
        const string ZonesProfileDir = "Assets/Echo/Settings/Zones";

        [MenuItem("Echo/Lighting/Zone Volumes/Create Outdoor Zone")]
        public static void CreateOutdoor() => CreateZone(EchoZoneKind.Outdoor);

        [MenuItem("Echo/Lighting/Zone Volumes/Create Indoor Zone")]
        public static void CreateIndoor() => CreateZone(EchoZoneKind.Indoor);

        [MenuItem("Echo/Lighting/Zone Volumes/Create Forest Zone")]
        public static void CreateForest() => CreateZone(EchoZoneKind.Forest);

        [MenuItem("Echo/Lighting/Zone Volumes/Create Cave Zone")]
        public static void CreateCave() => CreateZone(EchoZoneKind.Cave);

        public static VolumeProfile GetOrCreateProfile(EchoZoneKind kind)
        {
            EnsureFolder(ZonesProfileDir);
            string profilePath = $"{ZonesProfileDir}/Zone_{kind}.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, profilePath);
            }

            bool needsRepair = profile.components.Count == 0 || profile.components.Exists(c => c == null);
            if (needsRepair)
            {
                ConfigureProfile(profile, kind);
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }
            return profile;
        }

        public static void RepairAllZoneProfiles()
        {
            foreach (EchoZoneKind kind in new[] { EchoZoneKind.Outdoor, EchoZoneKind.Forest })
            {
                string profilePath = $"{ZonesProfileDir}/Zone_{kind}.asset";
                var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
                if (!profile)
                {
                    EnsureFolder(ZonesProfileDir);
                    profile = ScriptableObject.CreateInstance<VolumeProfile>();
                    AssetDatabase.CreateAsset(profile, profilePath);
                }
                ConfigureProfile(profile, kind);
                EditorUtility.SetDirty(profile);
            }
            AssetDatabase.SaveAssets();
        }

        public static EchoZoneVolume CreateZone(EchoZoneKind kind)
        {
            var profile = GetOrCreateProfile(kind);

            var go = new GameObject($"ZoneVolume_{kind}");
            var sv = SceneView.lastActiveSceneView;
            if (sv) go.transform.position = sv.pivot;

            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = kind == EchoZoneKind.Indoor ? new Vector3(12f, 6f, 10f) : new Vector3(20f, 8f, 16f);

            var vol = go.AddComponent<Volume>();
            vol.isGlobal = false;
            vol.sharedProfile = profile;

            var zone = go.AddComponent<EchoZoneVolume>();
            zone.zoneKind = kind;
            zone.blendDistance = kind == EchoZoneKind.Indoor ? 2.0f : 4.0f;
            zone.priority = kind == EchoZoneKind.Outdoor ? 15f : 25f;
            zone.ApplySettings();

            Undo.RegisterCreatedObjectUndo(go, $"Create {kind} Zone Volume");
            Selection.activeGameObject = go;
            return zone;
        }

        static void ConfigureProfile(VolumeProfile profile, EchoZoneKind kind)
        {
            profile.components.Clear();
            string path = AssetDatabase.GetAssetPath(profile);
            if (!string.IsNullOrEmpty(path))
            {
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (sub != null && sub != profile)
                        Object.DestroyImmediate(sub, true);
                }
            }

            T AddPersisted<T>() where T : VolumeComponent
            {
                var comp = profile.Add<T>(true);
                if (AssetDatabase.Contains(profile))
                    AssetDatabase.AddObjectToAsset(comp, profile);
                EditorUtility.SetDirty(comp);
                return comp;
            }

            var tm = AddPersisted<Tonemapping>();
            tm.mode.Override(TonemappingMode.ACES);

            var ca = AddPersisted<ColorAdjustments>();
            var st = AddPersisted<SplitToning>();
            var bl = AddPersisted<Bloom>();
            var dof = AddPersisted<DepthOfField>();
            var vig = AddPersisted<Vignette>();

            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(27.5f);

            switch (kind)
            {
                case EchoZoneKind.Outdoor:
                    ca.postExposure.Override(0.05f);
                    ca.contrast.Override(10f);
                    ca.saturation.Override(10f);
                    st.shadows.Override(new Color(0.36f, 0.43f, 0.54f));
                    st.highlights.Override(new Color(1.0f, 0.93f, 0.80f));
                    st.balance.Override(-6f);
                    bl.highQualityFiltering.Override(true);
                    bl.threshold.Override(0.88f);
                    bl.intensity.Override(0.46f);
                    bl.scatter.Override(0.68f);
                    dof.focalLength.Override(215f);
                    dof.aperture.Override(2.6f);
                    vig.intensity.Override(0.22f);
                    vig.smoothness.Override(0.52f);
                    break;

                case EchoZoneKind.Indoor:
                    ca.postExposure.Override(-0.15f);
                    ca.contrast.Override(12f);
                    ca.saturation.Override(8f);
                    st.shadows.Override(new Color(0.28f, 0.24f, 0.32f));
                    st.highlights.Override(new Color(1.0f, 0.84f, 0.60f));
                    st.balance.Override(8f);
                    bl.threshold.Override(0.85f);
                    bl.intensity.Override(0.55f);
                    bl.scatter.Override(0.68f);
                    dof.focalLength.Override(150f);
                    dof.aperture.Override(3.2f);
                    vig.intensity.Override(0.35f);
                    vig.smoothness.Override(0.55f);
                    break;

                case EchoZoneKind.Forest:
                    ca.postExposure.Override(-0.08f);
                    ca.contrast.Override(14f);
                    ca.saturation.Override(12f);
                    st.shadows.Override(new Color(0.22f, 0.38f, 0.36f));
                    st.highlights.Override(new Color(0.92f, 0.96f, 0.78f));
                    st.balance.Override(-10f);
                    bl.highQualityFiltering.Override(true);
                    bl.threshold.Override(0.86f);
                    bl.intensity.Override(0.56f);
                    bl.scatter.Override(0.74f);
                    dof.focalLength.Override(200f);
                    dof.aperture.Override(2.0f);
                    vig.intensity.Override(0.28f);
                    vig.smoothness.Override(0.54f);
                    break;

                case EchoZoneKind.Cave:
                    ca.postExposure.Override(-0.45f);
                    ca.contrast.Override(18f);
                    ca.saturation.Override(-5f);
                    st.shadows.Override(new Color(0.18f, 0.24f, 0.38f));
                    st.highlights.Override(new Color(1.0f, 0.78f, 0.50f));
                    st.balance.Override(-14f);
                    bl.threshold.Override(0.75f);
                    bl.intensity.Override(0.65f);
                    bl.scatter.Override(0.72f);
                    dof.focalLength.Override(160f);
                    dof.aperture.Override(2.8f);
                    vig.intensity.Override(0.42f);
                    vig.smoothness.Override(0.60f);
                    break;
            }

            EditorUtility.SetDirty(profile);
        }

        static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{cur}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
