using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    public static class PcgSceneBuilder
    {
        const string CinemaProfilePath = "Assets/Valley/Pcg/PcgCinemaProfile.asset";

        public static VolumeProfile RepairPcgCinemaProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(CinemaProfilePath);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, CinemaProfilePath);
            }
            profile.components.Clear();
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(CinemaProfilePath))
            {
                if (sub != null && sub != profile)
                    UnityEngine.Object.DestroyImmediate(sub, true);
            }

            T AddPersisted<T>() where T : VolumeComponent
            {
                var comp = profile.Add<T>(true);
                AssetDatabase.AddObjectToAsset(comp, profile);
                EditorUtility.SetDirty(comp);
                return comp;
            }

            var tm = AddPersisted<Tonemapping>();
            tm.mode.Override(TonemappingMode.ACES);

            var ca = AddPersisted<ColorAdjustments>();
            ca.postExposure.Override(0.22f);
            ca.contrast.Override(10f);
            ca.saturation.Override(10f);

            var st = AddPersisted<SplitToning>();
            st.shadows.Override(new Color(0.44f, 0.50f, 0.63f));
            st.highlights.Override(new Color(1.0f, 0.93f, 0.80f));
            st.balance.Override(-10f);

            var bl = AddPersisted<Bloom>();
            bl.threshold.Override(1.45f);
            bl.intensity.Override(0.35f);

            var dof = AddPersisted<DepthOfField>();
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(48f);
            dof.aperture.Override(6.5f);
            dof.focalLength.Override(52f);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }
    }
}
