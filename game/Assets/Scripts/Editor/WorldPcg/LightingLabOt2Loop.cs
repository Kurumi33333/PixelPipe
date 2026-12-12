using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class Room01LightingLabEditor
    {
        private const string Ot2ProfilePath = LabFolder + "/Room01_Lab_OT2_Profile.asset";

        public struct Ot2Preset
        {
            public TonemappingMode tonemapping;
            public float sunIntensity;
            public Color sunColor;
            public Vector3 sunEuler;
            public float shadowStrength;
            public float shadowDistance;
            public Vector3 cascade4Split;
            public float cloudCoverage;
            public float cloudStrength;
            public float ambientIntensity;
            public Color ambientSky;
            public Color ambientEquator;
            public Color ambientGround;
            public Color fogColor;
            public float fogDensity;
            public float postExposure;
            public float contrast;
            public float saturation;
            public Color shadowTint;
            public Color highlightTint;
            public float splitBalance;
            public float bloomThreshold;
            public float bloomIntensity;
            public float bloomScatter;
            public Color bloomTint;
            public float vignetteIntensity;
            public float vignetteSmoothness;
            public bool dofEnabled;
            public float dofFocusDist;
            public float dofAperture;
            public float dofFocalLength;
            public Color heroBaseColor;
            public float heroRoughness;
            public float sunShaftIntensity;
        }

        [Serializable]
        private class Ot2IterReport
        {
            public string tag;
            public string tonemapping;
            public float sunIntensity;
            public float shadowStrength;
            public float shadowDistance;
            public float ambientIntensity;
            public float bloomThreshold;
            public float bloomIntensity;
            public float bloomScatter;
            public float hdrMaxLuma;
            public float hdrP90Luma;
            public float hdrP99Luma;
            public float pctAboveBloomThresh;
            public double meanMs;
            public int drawCalls;
            public int triangles;
            public int setPassCalls;
        }

        [MenuItem("Echo/Lighting/Lab/5. Run OT2 Iteration V1 (ACES vs Neutral)")]
        public static void RunOt2IterationV1()
        {
            var basePreset = CreateV1Preset(TonemappingMode.ACES);
            RunOt2Iteration("v1a_aces", basePreset, timedFrames: 150);

            basePreset.tonemapping = TonemappingMode.Neutral;
            RunOt2Iteration("v1b_neutral", basePreset, timedFrames: 150);
        }

        [MenuItem("Echo/Lighting/Lab/6. Run OT2 Iteration V2")]
        public static void RunOt2IterationV2()
        {
            RunOt2Iteration("v2", CreateV2Preset(), timedFrames: 150);
        }

        [MenuItem("Echo/Lighting/Lab/7. Run OT2 Iteration V3 (Final Polish)")]
        public static void RunOt2IterationV3()
        {
            RunOt2Iteration("v3", CreateV3Preset(), timedFrames: 300);
        }

        private static Ot2Preset CreateV3Preset()
        {
            var p = CreateV2Preset();
            p.sunIntensity = 5.3f;
            p.shadowStrength = 0.89f;
            p.cloudCoverage = 0.58f;
            p.cloudStrength = 0.94f;
            p.ambientIntensity = 0.28f;
            p.ambientSky = new Color(0.14f, 0.15f, 0.19f, 1f);
            p.ambientEquator = new Color(0.13f, 0.12f, 0.11f, 1f);
            p.ambientGround = new Color(0.09f, 0.08f, 0.07f, 1f);
            p.postExposure = 0.02f;
            p.contrast = 16f;
            p.saturation = 3f;
            p.shadowTint = new Color(0.26f, 0.22f, 0.17f, 1f);
            p.highlightTint = new Color(1.0f, 0.93f, 0.82f, 1f);
            p.splitBalance = -8f;
            p.bloomThreshold = 0.88f;
            p.bloomIntensity = 0.76f;
            p.bloomScatter = 0.84f;
            p.vignetteIntensity = 0.28f;
            p.heroBaseColor = new Color(0.52f, 0.48f, 0.42f, 1f);
            p.sunShaftIntensity = 0.58f;
            return p;
        }

        private static Ot2Preset CreateV2Preset()
        {
            var p = CreateV1Preset(TonemappingMode.Neutral);
            p.sunIntensity = 5.8f;
            p.sunColor = new Color(1.0f, 0.89f, 0.70f, 1f);
            p.shadowStrength = 0.86f;
            p.cloudCoverage = 0.57f;
            p.cloudStrength = 0.92f;
            p.ambientIntensity = 0.34f;
            p.ambientSky = new Color(0.15f, 0.16f, 0.20f, 1f);
            p.ambientEquator = new Color(0.14f, 0.13f, 0.12f, 1f);
            p.ambientGround = new Color(0.10f, 0.09f, 0.08f, 1f);
            p.postExposure = 0.14f;
            p.contrast = 15f;
            p.saturation = 3f;
            p.shadowTint = new Color(0.28f, 0.24f, 0.20f, 1f);
            p.highlightTint = new Color(1.0f, 0.93f, 0.82f, 1f);
            p.splitBalance = -6f;
            p.bloomThreshold = 0.86f;
            p.bloomIntensity = 0.72f;
            p.bloomScatter = 0.84f;
            p.bloomTint = new Color(1.0f, 0.96f, 0.88f, 1f);
            p.vignetteIntensity = 0.24f;
            p.vignetteSmoothness = 0.66f;
            p.heroBaseColor = new Color(0.50f, 0.46f, 0.41f, 1f);
            p.heroRoughness = 0.66f;
            p.sunShaftIntensity = 0.65f;
            return p;
        }

        private static Ot2Preset CreateV1Preset(TonemappingMode tm)
        {
            return new Ot2Preset
            {
                tonemapping = tm,
                sunIntensity = 5.0f,
                sunColor = new Color(1.0f, 0.84f, 0.60f, 1f),
                sunEuler = new Vector3(37f, 44f, 0f),
                shadowStrength = 0.89f,
                shadowDistance = 90f,
                cascade4Split = new Vector3(0.10f, 0.28f, 0.58f),
                cloudCoverage = 0.55f,
                cloudStrength = 0.92f,
                ambientIntensity = 0.34f,
                ambientSky = new Color(0.14f, 0.15f, 0.18f, 1f),
                ambientEquator = new Color(0.14f, 0.12f, 0.10f, 1f),
                ambientGround = new Color(0.10f, 0.08f, 0.06f, 1f),
                fogColor = new Color(0.05f, 0.045f, 0.038f, 1f),
                fogDensity = 0.0036f,
                postExposure = 0.05f,
                contrast = 14f,
                saturation = 4f,
                shadowTint = new Color(0.24f, 0.19f, 0.14f, 1f),
                highlightTint = new Color(1.0f, 0.86f, 0.64f, 1f),
                splitBalance = -8f,
                bloomThreshold = 0.90f,
                bloomIntensity = 0.62f,
                bloomScatter = 0.82f,
                bloomTint = new Color(1.0f, 0.94f, 0.82f, 1f),
                vignetteIntensity = 0.28f,
                vignetteSmoothness = 0.66f,
                dofEnabled = true,
                dofFocusDist = 28.5f,
                dofAperture = 3.8f,
                dofFocalLength = 165f,
                heroBaseColor = new Color(0.54f, 0.49f, 0.43f, 1f),
                heroRoughness = 0.64f,
                sunShaftIntensity = 0.42f
            };
        }

        private static void RunOt2Iteration(string tag, Ot2Preset preset, int timedFrames = 150, bool keepApplied = false)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.path.EndsWith("Room01_HomeHomestead.unity", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"[LightingLab] Expected Room01_HomeHomestead.unity, got '{activeScene.path}'.");
                return;
            }

            EnsureLabAssets(out int labRendererIndex);
            EnsureActiveTreesInScene();

            var cam = Camera.main;
            var camData = cam.GetUniversalAdditionalCameraData();
            int origRendererIdx = GetCameraRendererIndex(camData);
            bool prevPost = camData.renderPostProcessing;
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;

            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            float origShadowDist = urpAsset.shadowDistance;
            Vector3 origCascade4 = urpAsset.cascade4Split;

            var sun = GameObject.Find("RoomSunLight")?.GetComponent<Light>();
            float origSunInt = sun ? sun.intensity : 4.2f;
            Color origSunCol = sun ? sun.color : Color.white;
            Quaternion origSunRot = sun ? sun.transform.rotation : Quaternion.identity;
            float origShadowStr = sun ? sun.shadowStrength : 0.74f;
            float origBias = sun ? sun.shadowBias : 0.03f;
            float origNormBias = sun ? sun.shadowNormalBias : 0.25f;

            var cc = sun ? sun.GetComponent<EchoRoomCloudCookie>() : null;
            float origCov = cc ? cc.cloudCoverage : 0.5f;
            float origStr = cc ? cc.cloudStrength : 0.88f;

            var heroMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Valley/Pcg/Rooms/MatOverrides/_hero_home.mat");
            Color origHeroCol = heroMat && heroMat.HasProperty("baseColorFactor") ? heroMat.GetColor("baseColorFactor") : Color.white;
            float origHeroRough = heroMat && heroMat.HasProperty("roughnessFactor") ? heroMat.GetFloat("roughnessFactor") : 0.68f;

            var shaftMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Valley/Pcg/Rooms/Room01_SunShaftMat.mat");
            float origShaftInt = shaftMat && shaftMat.HasProperty("_Intensity") ? shaftMat.GetFloat("_Intensity") : 0.35f;

            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            var origAuthProfile = auth ? auth.profile : null;

            VolumeProfile ot2Profile = LoadOrCreateOt2Profile(preset);
            var tmpLightingProfile = ScriptableObject.CreateInstance<RoomLightingProfile>();
            tmpLightingProfile.hideFlags = HideFlags.DontSave;
            PopulateLightingProfile(tmpLightingProfile, preset, ot2Profile);

            GameObject transientVolGo = null;
            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);

            try
            {
                if (!keepApplied)
                {
                    transientVolGo = new GameObject(TransientVolumeName) { hideFlags = HideFlags.DontSave };
                    var vol = transientVolGo.AddComponent<Volume>();
                    vol.isGlobal = true; vol.priority = 60f; vol.weight = 1f; vol.sharedProfile = ot2Profile;
                }

                camData.SetRenderer(labRendererIndex);
                urpAsset.shadowDistance = preset.shadowDistance;
                urpAsset.cascade4Split = preset.cascade4Split;

                if (sun)
                {
                    sun.intensity = preset.sunIntensity;
                    sun.color = preset.sunColor;
                    sun.transform.rotation = Quaternion.Euler(preset.sunEuler);
                    sun.shadowStrength = preset.shadowStrength;
                    sun.shadowBias = 0.025f;
                    sun.shadowNormalBias = 0.22f;
                }
                if (cc)
                {
                    cc.cloudCoverage = preset.cloudCoverage;
                    cc.cloudStrength = preset.cloudStrength;
                    cc.ForceRender();
                }
                if (heroMat)
                {
                    if (heroMat.HasProperty("baseColorFactor")) heroMat.SetColor("baseColorFactor", preset.heroBaseColor);
                    if (heroMat.HasProperty("roughnessFactor")) heroMat.SetFloat("roughnessFactor", preset.heroRoughness);
                }
                if (shaftMat && shaftMat.HasProperty("_Intensity"))
                    shaftMat.SetFloat("_Intensity", preset.sunShaftIntensity);

                RefreshOptionalRoomHelpers();
                tmpLightingProfile.ApplyToScene(auth ? auth.globalVolume : null);

                // Capture 1920x1080 + benchmark
                var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                double[] roundMs = new double[3];
                int drawCalls = 0, tris = 0, setPass = 0;

                try
                {
                    camData.renderPostProcessing = true;
                    cam.targetTexture = rt;
                    for (int i = 0; i < 15; i++) cam.Render();
                    for (int r = 0; r < 3; r++)
                    {
                        var sw = Stopwatch.StartNew();
                        for (int f = 0; f < timedFrames; f++) cam.Render();
                        sw.Stop();
                        roundMs[r] = Math.Round(sw.Elapsed.TotalMilliseconds / timedFrames, 4);
                    }
                    drawCalls = UnityStats.drawCalls; tris = UnityStats.triangles; setPass = UnityStats.setPassCalls;

                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outputDir, $"ot2_iter_{tag}.png"), tex.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
                }

                // Pre-PostFX DefaultHDR stats
                var hdrRt = new RenderTexture(640, 360, 24, RenderTextureFormat.DefaultHDR);
                var hdrTex = new Texture2D(640, 360, TextureFormat.RGBAFloat, false, true);
                float hdrMax = 0f, hdrP90 = 0f, hdrP99 = 0f, pctThresh = 0f;
                try
                {
                    camData.renderPostProcessing = false;
                    cam.targetTexture = hdrRt;
                    cam.Render();
                    RenderTexture.active = hdrRt;
                    hdrTex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
                    hdrTex.Apply();
                    var px = hdrTex.GetPixels();
                    var lumas = new float[px.Length];
                    int cTh = 0;
                    for (int i = 0; i < px.Length; i++)
                    {
                        float l = 0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b;
                        lumas[i] = l;
                        if (l > hdrMax) hdrMax = l;
                        if (l >= preset.bloomThreshold) cTh++;
                    }
                    Array.Sort(lumas);
                    hdrP90 = lumas[(int)(lumas.Length * 0.90f)];
                    hdrP99 = lumas[(int)(lumas.Length * 0.99f)];
                    pctThresh = 100f * cTh / px.Length;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(hdrRt); UnityEngine.Object.DestroyImmediate(hdrTex);
                }

                var rep = new Ot2IterReport
                {
                    tag = tag, tonemapping = preset.tonemapping.ToString(),
                    sunIntensity = preset.sunIntensity, shadowStrength = preset.shadowStrength,
                    shadowDistance = preset.shadowDistance, ambientIntensity = preset.ambientIntensity,
                    bloomThreshold = preset.bloomThreshold, bloomIntensity = preset.bloomIntensity,
                    bloomScatter = preset.bloomScatter,
                    hdrMaxLuma = (float)Math.Round(hdrMax, 4), hdrP90Luma = (float)Math.Round(hdrP90, 4),
                    hdrP99Luma = (float)Math.Round(hdrP99, 4), pctAboveBloomThresh = (float)Math.Round(pctThresh, 3),
                    meanMs = Math.Round(roundMs.Average(), 4), drawCalls = drawCalls, triangles = tris, setPassCalls = setPass
                };
                File.WriteAllText(Path.Combine(outputDir, $"ot2_iter_{tag}.json"), JsonUtility.ToJson(rep, true));
                Debug.Log($"[LightingLab] OT2 Iter '{tag}' done | hdrMax={rep.hdrMaxLuma}, hdrP99={rep.hdrP99Luma}, pct>={preset.bloomThreshold}={rep.pctAboveBloomThresh}%, meanMs={rep.meanMs}");
            }
            finally
            {
                if (transientVolGo != null) UnityEngine.Object.DestroyImmediate(transientVolGo);
                UnityEngine.Object.DestroyImmediate(tmpLightingProfile);
                camData.renderPostProcessing = prevPost;
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;

                if (!keepApplied)
                {
                    SetCameraRendererIndex(camData, origRendererIdx);
                    urpAsset.shadowDistance = origShadowDist;
                    urpAsset.cascade4Split = origCascade4;
                    if (sun)
                    {
                        sun.intensity = origSunInt; sun.color = origSunCol;
                        sun.transform.rotation = origSunRot; sun.shadowStrength = origShadowStr;
                        sun.shadowBias = origBias; sun.shadowNormalBias = origNormBias;
                    }
                    if (cc) { cc.cloudCoverage = origCov; cc.cloudStrength = origStr; cc.ForceRender(); }
                    if (heroMat)
                    {
                        if (heroMat.HasProperty("baseColorFactor")) heroMat.SetColor("baseColorFactor", origHeroCol);
                        if (heroMat.HasProperty("roughnessFactor")) heroMat.SetFloat("roughnessFactor", origHeroRough);
                    }
                    if (shaftMat && shaftMat.HasProperty("_Intensity")) shaftMat.SetFloat("_Intensity", origShaftInt);
                    if (origAuthProfile != null) origAuthProfile.ApplyToScene(auth ? auth.globalVolume : null);
                }
            }
        }

        private static void EnsureActiveTreesInScene()
        {
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb != null && mb.GetType().Name == "EchoHd2dTrees" && mb.transform.childCount == 0)
                {
                    var m = mb.GetType().GetMethod("RebuildImmediate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    m?.Invoke(mb, new object[] { true });
                }
            }
        }

        private static void PopulateLightingProfile(RoomLightingProfile lp, Ot2Preset p, VolumeProfile volProf)
        {
            float scale = p.ambientIntensity / 0.22f;
            lp.ambientMode = AmbientMode.Trilight;
            lp.ambientIntensity = p.ambientIntensity;
            lp.ambientSkyColor = new Color(p.ambientSky.r * scale, p.ambientSky.g * scale, p.ambientSky.b * scale, 1f);
            lp.ambientEquatorColor = new Color(p.ambientEquator.r * scale, p.ambientEquator.g * scale, p.ambientEquator.b * scale, 1f);
            lp.ambientGroundColor = new Color(p.ambientGround.r * scale, p.ambientGround.g * scale, p.ambientGround.b * scale, 1f);
            lp.fog = true;
            lp.fogMode = FogMode.ExponentialSquared;
            lp.fogColor = p.fogColor;
            lp.fogDensity = p.fogDensity;
            lp.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Sky/EchoForestSky.mat");
            lp.reflectionIntensity = 1.15f;
            lp.globalVolumeProfile = volProf;
        }

        private static VolumeProfile LoadOrCreateOt2Profile(Ot2Preset p)
        {
            EnsureFolder(LabFolder);
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Ot2ProfilePath);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, Ot2ProfilePath);
            }
            CleanupVolumeProfileSubAssets(profile);

            var tm = GetOrAddOverride<Tonemapping>(profile);
            tm.active = true; tm.mode.Override(p.tonemapping);

            var ca = GetOrAddOverride<ColorAdjustments>(profile);
            ca.active = true; ca.postExposure.Override(p.postExposure);
            ca.contrast.Override(p.contrast); ca.saturation.Override(p.saturation);

            var st = GetOrAddOverride<SplitToning>(profile);
            st.active = true; st.shadows.Override(p.shadowTint);
            st.highlights.Override(p.highlightTint); st.balance.Override(p.splitBalance);

            var bl = GetOrAddOverride<Bloom>(profile);
            bl.active = true; bl.threshold.Override(p.bloomThreshold);
            bl.intensity.Override(p.bloomIntensity); bl.scatter.Override(p.bloomScatter);
            bl.tint.Override(p.bloomTint); bl.clamp.Override(65472f);
            bl.highQualityFiltering.Override(true);
            bl.downscale.Override(BloomDownscaleMode.Half); bl.maxIterations.Override(6);

            var vig = GetOrAddOverride<Vignette>(profile);
            vig.active = true; vig.intensity.Override(p.vignetteIntensity); vig.smoothness.Override(p.vignetteSmoothness);

            var dof = GetOrAddOverride<DepthOfField>(profile);
            dof.active = true;
            dof.mode.Override(p.dofEnabled ? DepthOfFieldMode.Bokeh : DepthOfFieldMode.Off);
            dof.focusDistance.Override(p.dofFocusDist);
            dof.aperture.Override(p.dofAperture);
            dof.focalLength.Override(p.dofFocalLength);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }
    }
}
