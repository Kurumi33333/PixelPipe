using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    /// Unified 9-defect HD-2D lighting &amp; rendering driver on unmodified Room01_HomeHomestead:
    /// balanced Linear radiance + APV L2 + ACES (no LiftGammaGain crush) + physical cloud transmittance +
    /// differentiated PBR relief/spec + 32-step Volumetric Sun + &gt;33m Aerial Perspective + true 3D Bokeh DoF.
    /// </summary>
    public static partial class Room01LightingLabEditor
    {
        private const string LabVolSunMatPath = LabFolder + "/Room01_Lab_VolumetricSun.mat";
        private const string RigRootName = "[Room01_DioramaLightingRig]";

        private struct UnifiedSpec
        {
            public string tag;
            public float sunIntensity, sunShadowStrength, sunBounce;
            public Color sunColor;
            public int shadowRes;
            public float shadowDist, cascadeBorder;
            public Vector3 cascade4Split;
            public float ambientIntensity;
            public Color ambientSky, ambientEquator, ambientGround;
            public float apvIntensity, apvSkyOcc;
            public float postExposure, contrast, saturation;
            public float bloomThreshold, bloomIntensity, bloomScatter;
            public int bloomIterations;
            public BloomDownscaleMode bloomDownscale;
            public Color bloomTint;
            public bool dofEnabled;
            public float dofFocusDist, dofFocalLength, dofAperture, dofBladeCurvature;
            public int dofBladeCount;
            public float vignetteIntensity, vignetteSmoothness;
            public float taaBlend, taaCas;
            public float cloudCov, cloudStr;
            public bool volEnabled;
            public float volIntensity, volAniso, volMaxDist, volHeightBase, volHeightFalloff;
            public float aerialStart, aerialDensity, aerialMaxMix;
            public Color aerialCool, aerialWarm;
        }

        [MenuItem("Echo/Lighting/Lab/15. Cleanup Props & Rebake Clean Room 01 APV")]
        public static void CleanupAndRebakeOriginalRoom01()
        {
            if (!EnsureRoom01Active()) return;
            EnsureActiveTreesInScene();
            EnsureLabAssets(out _);

            var labRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(LabRendererPath);
            if (!labRenderer) throw new InvalidOperationException($"Missing {LabRendererPath}");

            var spec = CreateUnifiedSpec("u1", finalPass: false);
            CleanupDioramaRigAndTuneSceneLights(spec);
            RestoreUnifiedPbrRelief();
            ConfigureLabRendererUnified(labRenderer, spec);

            EnsureRoom01LightingAuthority();
            var roomProf = AssetDatabase.LoadAssetAtPath<RoomLightingProfile>(Room01LightingProfilePath);
            var ot2Prof = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Ot2ProfilePath);
            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            if (roomProf)
            {
                PopulateUnifiedRoomProfile(roomProf, spec, ot2Prof ? ot2Prof : roomProf.globalVolumeProfile);
                EditorUtility.SetDirty(roomProf);
                if (auth != null)
                {
                    auth.profile = roomProf;
                    auth.ApplyNow();
                    EditorUtility.SetDirty(auth);
                }
            }

            Scene scene = SceneManager.GetActiveScene();
            int giCount = ConfigureStaticGiContributors(out Bounds staticBounds);
            ConfigureSunForMixedApv();
            Light sun = FindDirectionalSun();
            if (sun)
            {
                sun.intensity = spec.sunIntensity;
                sun.color = spec.sunColor;
                sun.shadowStrength = spec.sunShadowStrength;
                sun.bounceIntensity = spec.sunBounce;
                EditorUtility.SetDirty(sun);
            }
            ConfigureAndSaveLightingSettings();
            ProbeVolume pv = ConfigureAdaptiveProbeVolume(staticBounds);
            ProbeVolumeBakingSet bakingSet = ConfigureAndAttachBakingSet(scene);

            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            var sw = Stopwatch.StartNew();
            bool bakeOk = Lightmapping.Bake();
            sw.Stop();

            RebakeReflectionProbeWithIntensity(1.25f);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            long maxApvBytes = MeasureSceneApvAssetBytes(scene);
            Debug.Log($"[LightingLab] Unified APV Rebake done | ok={bakeOk} | elapsed={sw.Elapsed.TotalSeconds:F2}s | " +
                      $"giContributors={giCount} | pvSize={pv.size} | bakingSet={(bakingSet ? bakingSet.name : "null")} | " +
                      $"maxApvFileMB={maxApvBytes / (1024f * 1024f):F2}");
        }

        [MenuItem("Echo/Lighting/Lab/16. Run Layer 1 Pure Lighting (No Fog-Vol-DoF)")]
        public static void RunLayer1PureLighting()
        {
            CaptureUnifiedPass(CreateLayer1Spec("layer1_pure"), timedFrames: 120, persist: true);
        }

        [MenuItem("Echo/Lighting/Lab/17. Run Layer 2 Far-Only Aerial Perspective")]
        public static void RunLayer2AerialOnly()
        {
            var s = CreateLayer1Spec("layer2_aerial");
            s.volEnabled = true;
            s.volIntensity = 0f;
            s.aerialStart = 36.5f;
            s.aerialDensity = 0.055f;
            s.aerialMaxMix = 0.52f;
            s.aerialCool = new Color(0.095f, 0.135f, 0.185f, 1f);
            s.aerialWarm = new Color(0.24f, 0.21f, 0.14f, 1f);
            CaptureUnifiedPass(s, timedFrames: 120, persist: false);
        }

        private static UnifiedSpec CreateLayer1Spec(string tag)
        {
            return new UnifiedSpec
            {
                tag = tag,
                sunIntensity = 6.5f,
                sunShadowStrength = 1.0f,
                sunBounce = 0.35f,
                sunColor = new Color(1.0f, 0.91f, 0.75f, 1f),
                shadowRes = 4096,
                shadowDist = 68f,
                cascadeBorder = 0.15f,
                cascade4Split = new Vector3(0.42f, 0.62f, 0.82f),
                ambientIntensity = 0.12f,
                ambientSky = new Color(0.018f, 0.028f, 0.046f, 1f),
                ambientEquator = new Color(0.014f, 0.016f, 0.013f, 1f),
                ambientGround = new Color(0.008f, 0.006f, 0.004f, 1f),
                apvIntensity = 0.55f,
                apvSkyOcc = 0.90f,
                postExposure = 0.04f,
                contrast = 10f,
                saturation = 4f,
                bloomThreshold = 1.05f,
                bloomIntensity = 0.22f,
                bloomScatter = 0.72f,
                bloomIterations = 7,
                bloomDownscale = BloomDownscaleMode.Half,
                bloomTint = new Color(1.0f, 0.94f, 0.82f, 1f),
                dofEnabled = false,
                dofFocusDist = 30.8f,
                dofFocalLength = 240f,
                dofAperture = 2.8f,
                dofBladeCount = 7,
                dofBladeCurvature = 0.85f,
                vignetteIntensity = 0.10f,
                vignetteSmoothness = 0.50f,
                taaBlend = 0.82f,
                taaCas = 0.18f,
                cloudCov = 0.52f,
                cloudStr = 0.85f,
                volEnabled = false,
                volIntensity = 0f,
                volAniso = 0.80f,
                volMaxDist = 72f,
                volHeightBase = 1.0f,
                volHeightFalloff = 0.12f,
                aerialStart = 36f,
                aerialDensity = 0f,
                aerialMaxMix = 0f,
                aerialCool = new Color(0.15f, 0.21f, 0.29f, 1f),
                aerialWarm = new Color(0.42f, 0.34f, 0.22f, 1f)
            };
        }

        private static UnifiedSpec CreateUnifiedSpec(string tag, bool finalPass) => CreateLayer1Spec(tag);

        private static void CaptureUnifiedPass(UnifiedSpec s, int timedFrames, bool persist)
        {
            if (!EnsureRoom01Active()) return;
            EnsureActiveTreesInScene();
            EnsureLabAssets(out int labRendererIndex);

            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            var labRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(LabRendererPath);
            Camera cam = Camera.main;
            var camData = cam ? cam.GetComponent<UniversalAdditionalCameraData>() : null;
            if (!urpAsset || !labRenderer || !cam || !camData) return;

            VolumeProfile ot2Prof = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Ot2ProfilePath);
            if (!ot2Prof)
            {
                ot2Prof = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(ot2Prof, Ot2ProfilePath);
            }
            ApplyUnifiedVolumeProfile(ot2Prof, s);

            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            RoomLightingProfile origRoomProf = auth ? auth.profile : null;
            var tmpRoomProf = ScriptableObject.CreateInstance<RoomLightingProfile>();
            tmpRoomProf.hideFlags = HideFlags.DontSave;
            PopulateUnifiedRoomProfile(tmpRoomProf, s, ot2Prof);

            int origRendererIdx = GetCameraRendererIndex(camData);
            bool origPost = camData.renderPostProcessing;
            AntialiasingMode origAa = camData.antialiasing;
            float origTaaBlend = camData.taaSettings.baseBlendFactor;
            float origTaaCas = camData.taaSettings.contrastAdaptiveSharpening;
            Vector3 origCasc4 = urpAsset.cascade4Split;
            int origSoftQual = GetSoftShadowQuality(urpAsset);
            Light sun = FindDirectionalSun();
            float origSunInt = sun ? sun.intensity : s.sunIntensity;
            float origSunStr = sun ? sun.shadowStrength : s.sunShadowStrength;
            var cc = UnityEngine.Object.FindFirstObjectByType<EchoRoomCloudCookie>();
            float origCov = cc ? cc.cloudCoverage : s.cloudCov;
            float origStr = cc ? cc.cloudStrength : s.cloudStr;

            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);

            try
            {
                SetEchoBounceEnabled(false);
                camData.SetRenderer(labRendererIndex);
                camData.renderPostProcessing = true;
                camData.antialiasing = AntialiasingMode.TemporalAntiAliasing;
                camData.taaSettings.baseBlendFactor = s.taaBlend;
                camData.taaSettings.contrastAdaptiveSharpening = s.taaCas;

                urpAsset.mainLightShadowmapResolution = s.shadowRes;
                urpAsset.shadowDistance = s.shadowDist;
                urpAsset.cascadeBorder = s.cascadeBorder;
                urpAsset.cascade4Split = s.cascade4Split;
                SetSoftShadowQuality(urpAsset, 3);
                if (sun)
                {
                    sun.intensity = s.sunIntensity;
                    sun.color = s.sunColor;
                    sun.shadowStrength = s.sunShadowStrength;
                }
                if (cc) { cc.cloudCoverage = s.cloudCov; cc.cloudStrength = s.cloudStr; cc.ForceRender(); }

                ConfigureLabRendererUnified(labRenderer, s);
                Shader.SetGlobalFloat("_EchoTiltOff", 1f);
                RefreshOptionalRoomHelpers();
                tmpRoomProf.ApplyToScene(auth ? auth.globalVolume : null);

                var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                var hdrRt = new RenderTexture(640, 360, 24, RenderTextureFormat.DefaultHDR);
                var hdrTex = new Texture2D(640, 360, TextureFormat.RGBAFloat, false, true);
                RenderTexture prevTarget = cam.targetTexture;
                RenderTexture prevActive = RenderTexture.active;
                double[] roundMs = new double[3];
                float hdrMax = 0f, hdrP90 = 0f, hdrP99 = 0f, pctThresh = 0f;
                int dc = 0, tris = 0, sp = 0;

                try
                {
                    cam.targetTexture = rt;
                    for (int w = 0; w < 18; w++) cam.Render();

                    for (int r = 0; r < 3; r++)
                    {
                        var sw = Stopwatch.StartNew();
                        for (int f = 0; f < timedFrames; f++) cam.Render();
                        sw.Stop();
                        roundMs[r] = sw.Elapsed.TotalMilliseconds / timedFrames;
                    }
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outputDir, $"{s.tag}.png"), tex.EncodeToPNG());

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
                        if (l >= s.bloomThreshold) cTh++;
                    }
                    Array.Sort(lumas);
                    hdrP90 = lumas[(int)(lumas.Length * 0.90f)];
                    hdrP99 = lumas[(int)(lumas.Length * 0.99f)];
                    pctThresh = 100f * cTh / px.Length;
                    dc = UnityStats.drawCalls; tris = UnityStats.triangles; sp = UnityStats.setPassCalls;
                }
                finally
                {
                    cam.targetTexture = prevTarget;
                    RenderTexture.active = prevActive;
                    camData.renderPostProcessing = origPost;
                    UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(hdrRt); UnityEngine.Object.DestroyImmediate(hdrTex);
                }

                var rep = new SoftOpticsReport
                {
                    tag = s.tag, hdrMaxLuma = (float)Math.Round(hdrMax, 4),
                    hdrP90Luma = (float)Math.Round(hdrP90, 4), hdrP99Luma = (float)Math.Round(hdrP99, 4),
                    pctAboveBloomThresh = (float)Math.Round(pctThresh, 3),
                    meanMs = Math.Round(roundMs.Average(), 4), drawCalls = dc, triangles = tris, setPassCalls = sp
                };
                File.WriteAllText(Path.Combine(outputDir, $"{s.tag}.json"), JsonUtility.ToJson(rep, true));
                Debug.Log($"[LightingLab] Unified '{s.tag}' | hdrMax={rep.hdrMaxLuma} meanMs={rep.meanMs} dc={dc}");

                if (persist)
                {
                    EnsureRoom01LightingAuthority();
                    var roomProf = AssetDatabase.LoadAssetAtPath<RoomLightingProfile>(Room01LightingProfilePath);
                    if (roomProf)
                    {
                        PopulateUnifiedRoomProfile(roomProf, s, ot2Prof);
                        EditorUtility.SetDirty(roomProf);
                        if (auth != null) { auth.profile = roomProf; auth.ApplyNow(); EditorUtility.SetDirty(auth); }
                    }
                    if (cc) EditorUtility.SetDirty(cc);
                    if (sun) EditorUtility.SetDirty(sun);
                    EditorUtility.SetDirty(ot2Prof);
                    EditorUtility.SetDirty(urpAsset);
                    EditorUtility.SetDirty(labRenderer);
                    EditorUtility.SetDirty(camData);
                    EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
                    AssetDatabase.SaveAssets();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpRoomProf);
                if (!persist)
                {
                    SetCameraRendererIndex(camData, origRendererIdx);
                    camData.antialiasing = origAa;
                    camData.taaSettings.baseBlendFactor = origTaaBlend;
                    camData.taaSettings.contrastAdaptiveSharpening = origTaaCas;
                    urpAsset.cascade4Split = origCasc4;
                    SetSoftShadowQuality(urpAsset, origSoftQual);
                    if (sun) { sun.intensity = origSunInt; sun.shadowStrength = origSunStr; }
                    if (cc) { cc.cloudCoverage = origCov; cc.cloudStrength = origStr; cc.ForceRender(); }
                    if (origRoomProf != null) origRoomProf.ApplyToScene(auth ? auth.globalVolume : null);
                }
            }
        }

        private static void PopulateUnifiedRoomProfile(RoomLightingProfile lp, UnifiedSpec s, VolumeProfile volProf)
        {
            lp.ambientMode = AmbientMode.Trilight;
            lp.ambientIntensity = s.ambientIntensity;
            lp.ambientSkyColor = s.ambientSky;
            lp.ambientEquatorColor = s.ambientEquator;
            lp.ambientGroundColor = s.ambientGround;
            lp.fog = false;
            lp.fogMode = FogMode.ExponentialSquared;
            lp.fogColor = Color.black;
            lp.fogDensity = 0f;
            lp.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Sky/EchoForestSky.mat");
            lp.reflectionIntensity = 1.25f;
            lp.globalVolumeProfile = volProf;
        }

        private static void ApplyUnifiedVolumeProfile(VolumeProfile prof, UnifiedSpec s)
        {
            CleanupVolumeProfileSubAssets(prof);

            var tm = GetOrAddOverride<Tonemapping>(prof);
            tm.active = true; tm.mode.Override(TonemappingMode.ACES);

            var lgg = GetOrAddOverride<LiftGammaGain>(prof);
            lgg.active = false;

            var st = GetOrAddOverride<SplitToning>(prof);
            st.active = false;

            var ca = GetOrAddOverride<ColorAdjustments>(prof);
            ca.active = true;
            ca.postExposure.Override(s.postExposure);
            ca.contrast.Override(s.contrast);
            ca.saturation.Override(s.saturation);
            ca.colorFilter.Override(Color.white);

            var bl = GetOrAddOverride<Bloom>(prof);
            bl.active = true;
            bl.threshold.Override(s.bloomThreshold);
            bl.intensity.Override(s.bloomIntensity);
            bl.scatter.Override(s.bloomScatter);
            bl.tint.Override(s.bloomTint);
            bl.downscale.Override(s.bloomDownscale);
            bl.maxIterations.Override(s.bloomIterations);
            bl.highQualityFiltering.Override(true);

            var dof = GetOrAddOverride<DepthOfField>(prof);
            dof.active = s.dofEnabled;
            dof.mode.Override(s.dofEnabled ? DepthOfFieldMode.Bokeh : DepthOfFieldMode.Off);
            dof.focusDistance.Override(s.dofFocusDist);
            dof.focalLength.Override(s.dofFocalLength);
            dof.aperture.Override(s.dofAperture);
            dof.bladeCount.Override(s.dofBladeCount);
            dof.bladeCurvature.Override(s.dofBladeCurvature);
            dof.bladeRotation.Override(0f);
            dof.highQualitySampling.Override(true);

            var vg = GetOrAddOverride<Vignette>(prof);
            vg.active = s.vignetteIntensity > 0.001f;
            vg.intensity.Override(s.vignetteIntensity);
            vg.smoothness.Override(s.vignetteSmoothness);

            ApplyApvVolumeComponent(prof, indirectScale: s.apvIntensity, skyOccMult: s.apvSkyOcc);
            EditorUtility.SetDirty(prof);
        }

        private static void CleanupDioramaRigAndTuneSceneLights(UnifiedSpec spec)
        {
            var rig = GameObject.Find(RigRootName);
            if (rig) UnityEngine.Object.DestroyImmediate(rig);

            var cottageGo = GameObject.Find("01_木梁茅草小屋");
            var mr = cottageGo ? cottageGo.GetComponentInChildren<MeshRenderer>() : null;
            if (mr && mr.sharedMaterial && mr.sharedMaterial.HasProperty("baseColorFactor"))
            {
                mr.sharedMaterial.SetColor("baseColorFactor", Color.white);
                EditorUtility.SetDirty(mr.sharedMaterial);
            }

            TunePointLight("Light_hero_home", 2.2f, 5.2f, new Color(1.0f, 0.72f, 0.36f, 1f), 0.45f);
            TunePointLight("Light_hero_home_window", 1.4f, 3.8f, new Color(1.0f, 0.72f, 0.36f, 1f), 0.35f);

            foreach (string oldShaft in new[] { "SunShaft_UpperGlade", "SunShaft_HeroHomestead" })
            {
                var go = GameObject.Find(oldShaft);
                if (go) { go.SetActive(false); EditorUtility.SetDirty(go); }
            }
        }

        private static void TunePointLight(string name, float intensity, float range, Color color, float bounce)
        {
            var l = GameObject.Find(name)?.GetComponent<Light>();
            if (!l) return;
            l.intensity = intensity;
            l.range = range;
            l.color = color;
            l.bounceIntensity = bounce;
            l.shadows = LightShadows.None;
            EditorUtility.SetDirty(l);
        }

        private static void RestoreUnifiedPbrRelief()
        {
            SetMatFloat("Assets/Valley/Pcg/Rooms/Room01_TerraceSplatMat.mat", "_BumpStrength", 0.78f, "_CliffBumpStrength", 0.92f, null, 0f);
            SetMatFloat("Assets/Valley/Pcg/Rooms/MatOverrides/Room01_TerraceCliffBlendMat.mat", "_BumpScale", 0.72f, null, 0f, null, 0f);
            foreach (string p in new[]
            {
                "Assets/Valley/Materials/Nature/rock_07.mat",
                "Assets/Valley/Materials/Nature/rock_09.mat",
                "Assets/Valley/Materials/Nature/rock_moss_set_01.mat",
                "Assets/Valley/Materials/Nature/rock_moss_set_02.mat",
                "Assets/Valley/Materials/Nature/stone_01.mat",
                "Assets/Valley/Pcg/Rooms/MatOverrides/stone_01_prop_dk.mat"
            })
            {
                SetMatFloat(p, "_BumpStrength", 0.82f, null, 0f, null, 0f);
            }
            SetMatFloat("Assets/Valley/Pcg/Rooms/Room01_GrassCardsMat.mat", "_NormalStrength", 0.72f, "_TipSpec", 0.38f, "_Translucency", 0.72f);
        }

        private static void SetMatFloat(string path, string p1, float v1, string p2, float v2, string p3, float v3)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) return;
            if (!string.IsNullOrEmpty(p1) && m.HasProperty(p1)) m.SetFloat(p1, v1);
            if (!string.IsNullOrEmpty(p2) && m.HasProperty(p2)) m.SetFloat(p2, v2);
            if (!string.IsNullOrEmpty(p3) && m.HasProperty(p3)) m.SetFloat(p3, v3);
            EditorUtility.SetDirty(m);
        }

        private static void RebakeReflectionProbeWithIntensity(float intensity)
        {
            var go = GameObject.Find(ReflectionProbeGoName);
            var probe = go ? go.GetComponent<ReflectionProbe>() : UnityEngine.Object.FindFirstObjectByType<ReflectionProbe>();
            if (probe)
            {
                probe.intensity = intensity;
                probe.boxProjection = true;
                EditorUtility.SetDirty(probe);
            }
            RebakeReflectionProbeInScene();
        }

        private static void ConfigureLabRendererUnified(UniversalRendererData labRenderer, UnifiedSpec s)
        {
            Material volMat = AssetDatabase.LoadAssetAtPath<Material>(LabVolSunMatPath);
            if (!volMat)
            {
                Shader sh = Shader.Find("Echo/VolumetricSun");
                if (!sh) throw new InvalidOperationException("Shader not found: Echo/VolumetricSun");
                volMat = new Material(sh);
                AssetDatabase.CreateAsset(volMat, LabVolSunMatPath);
            }

            var volFeat = labRenderer.rendererFeatures.OfType<EchoVolumetricSunFeature>().FirstOrDefault();
            if (!volFeat)
            {
                volFeat = ScriptableObject.CreateInstance<EchoVolumetricSunFeature>();
                volFeat.name = "EchoVolumetricSun";
                AssetDatabase.AddObjectToAsset(volFeat, labRenderer);
                int tiltIdx = labRenderer.rendererFeatures.FindIndex(f => f != null && f.name == "TiltShift");
                if (tiltIdx >= 0) labRenderer.rendererFeatures.Insert(tiltIdx, volFeat);
                else labRenderer.rendererFeatures.Add(volFeat);
            }
            volFeat.SetActive(s.volEnabled);
            volFeat.settings.material = volMat;
            volFeat.settings.intensity = s.volIntensity;
            volFeat.settings.anisotropy = s.volAniso;
            volFeat.settings.maxDistance = s.volMaxDist;
            volFeat.settings.heightBase = s.volHeightBase;
            volFeat.settings.heightFalloff = s.volHeightFalloff;
            volFeat.settings.tint = new Color(1.0f, 0.87f, 0.64f, 1f);
            volFeat.settings.aerialStart = s.aerialStart;
            volFeat.settings.aerialDensity = s.aerialDensity;
            volFeat.settings.aerialMaxMix = s.aerialMaxMix;
            volFeat.settings.aerialCoolColor = s.aerialCool;
            volFeat.settings.aerialWarmColor = s.aerialWarm;
            EditorUtility.SetDirty(volFeat);

            foreach (var f in labRenderer.rendererFeatures)
            {
                if (!f) continue;
                if (f.name == "SSAO")
                {
                    f.SetActive(true);
                    var so = new SerializedObject(f);
                    SetSsaoBool(so, "m_Settings.AfterOpaque", false);
                    SetSsaoBool(so, "m_Settings.Downsample", false);
                    SetSsaoFloat(so, "m_Settings.Intensity", 1.18f);
                    SetSsaoFloat(so, "m_Settings.DirectLightingStrength", 0.36f);
                    SetSsaoFloat(so, "m_Settings.Radius", 0.43f);
                    SetSsaoFloat(so, "m_Settings.Falloff", 65f);
                    SetSsaoInt(so, "m_Settings.Samples", 1);
                    SetSsaoInt(so, "m_Settings.BlurQuality", 0);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(f);
                }
                else if (f.name == "EchoHaze" || f.name == "TiltShift")
                {
                    f.SetActive(false);
                    EditorUtility.SetDirty(f);
                }
            }

            labRenderer.SetDirty();
            EditorUtility.SetDirty(labRenderer);
            AssetDatabase.SaveAssets();
        }

        private static void SetSsaoBool(SerializedObject so, string path, bool v) { var p = so.FindProperty(path); if (p != null) p.boolValue = v; }
        private static void SetSsaoFloat(SerializedObject so, string path, float v) { var p = so.FindProperty(path); if (p != null) p.floatValue = v; }
        private static void SetSsaoInt(SerializedObject so, string path, int v) { var p = so.FindProperty(path); if (p != null) p.intValue = v; }
    }
}
