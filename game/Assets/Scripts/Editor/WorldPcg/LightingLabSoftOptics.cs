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
    /// Cumulative A/B driver for the 5 Soft-Optics / Veiling-Glare HD-2D layers in Room 01:
    /// S1 Wide Veiling Bloom -> S2 TAA + Micro-Bump Softening -> S3 Diorama Tilt-Shift ->
    /// S4 Soft Velvet Shadows -> S5 Exponential Height + Mie Atmosphere -> S6 Final Polish.
    /// </summary>
    public static partial class Room01LightingLabEditor
    {
        private const string LabHazeMatPath = LabFolder + "/Room01_Lab_Haze.mat";
        private const string LabTiltMatPath = LabFolder + "/Room01_Lab_TiltShift.mat";

        private struct SoftOpticsSpec
        {
            public string tag;
            public float bloomThreshold, bloomIntensity, bloomScatter;
            public int bloomIterations;
            public BloomDownscaleMode bloomDownscale;
            public Color bloomTint;
            public AntialiasingMode aaMode;
            public float taaBlend, taaCas;
            public float splatBump, cliffBump, cliffBlendBump, rockBump;
            public float postExposure, contrast, saturation;
            public Vector4 lift, gamma, gain;
            public bool tiltShiftOn;
            public float tiltBand, tiltSoft, tiltRadius, tiltBias, tiltTop, tiltDepth, tiltDepthStart;
            public int softShadowQuality;
            public Vector3 cascade4Split;
            public float sunShadowStrength, sunIntensity, shaftIntensity;
            public bool hazeOn;
            public float hazeNear, hazeDensity, hazeScatter, hazeFarMix;
            public Color hazeColor, hazeFarColor, fogColor;
            public float fogDensity;
        }

        [Serializable]
        private class SoftOpticsReport
        {
            public string tag;
            public float hdrMaxLuma, hdrP90Luma, hdrP99Luma, pctAboveBloomThresh;
            public double meanMs;
            public int drawCalls, triangles, setPassCalls;
        }

        [MenuItem("Echo/Lighting/Lab/13. Run Soft-Optics A-B Suite (S1-S5)")]
        public static void RunSoftOpticsSuite()
        {
            if (!EnsureRoom01Active()) return;
            EnsureActiveTreesInScene();
            EnsureLabAssets(out _);
            foreach (var spec in BuildS1ToS5Specs())
                CaptureSoftOpticsStep(spec, timedFrames: 60, persist: false);
            Debug.Log("[LightingLab] Soft-Optics A/B Suite (S1-S5) completed.");
        }

        [MenuItem("Echo/Lighting/Lab/14. Run Soft-Optics Final S6 (3x300 + Persist)")]
        public static void RunSoftOpticsFinalS6()
        {
            if (!EnsureRoom01Active()) return;
            EnsureActiveTreesInScene();
            EnsureLabAssets(out _);
            CaptureSoftOpticsStep(CreateSoftS6Spec(), timedFrames: 300, persist: true);
        }

        private static SoftOpticsSpec[] BuildS1ToS5Specs()
        {
            var s1 = CreateSoftBaseSpec("s1_bloom");

            var s2 = s1; s2.tag = "s2_taa_micro";
            s2.aaMode = AntialiasingMode.TemporalAntiAliasing; s2.taaBlend = 0.88f; s2.taaCas = 0.0f;
            s2.splatBump = 0.55f; s2.cliffBump = 0.65f; s2.cliffBlendBump = 0.45f; s2.rockBump = 0.58f;
            s2.postExposure = 0.14f; s2.contrast = 8f; s2.saturation = -6f;
            s2.lift = new Vector4(0.995f, 0.995f, 1.005f, 0.008f);
            s2.gamma = new Vector4(0.995f, 0.995f, 1.005f, -0.18f);
            s2.gain = new Vector4(1.16f, 1.14f, 1.10f, 0.48f);

            var s3 = s2; s3.tag = "s3_tiltshift";
            s3.tiltShiftOn = true;

            var s4 = s3; s4.tag = "s4_shadows";
            s4.softShadowQuality = 3;
            s4.cascade4Split = new Vector3(0.20f, 0.44f, 0.72f);
            s4.sunShadowStrength = 0.85f;

            var s5 = s4; s5.tag = "s5_atmo";
            s5.hazeOn = true;
            s5.fogColor = new Color(0.055f, 0.048f, 0.036f, 1f);
            s5.fogDensity = 0.0036f;
            s5.shaftIntensity = 0.08f;

            return new[] { s1, s2, s3, s4, s5 };
        }

        private static SoftOpticsSpec CreateSoftBaseSpec(string tag)
        {
            return new SoftOpticsSpec
            {
                tag = tag,
                bloomThreshold = 0.52f, bloomIntensity = 0.28f, bloomScatter = 0.90f,
                bloomIterations = 8, bloomDownscale = BloomDownscaleMode.Quarter,
                bloomTint = new Color(1.0f, 0.94f, 0.80f, 1f),
                aaMode = AntialiasingMode.None, taaBlend = 0.88f, taaCas = 0f,
                splatBump = 1.0f, cliffBump = 1.15f, cliffBlendBump = 0.75f, rockBump = 1.05f,
                postExposure = 0.16f, contrast = 22f, saturation = -8f,
                lift = new Vector4(0.985f, 0.99f, 1.02f, -0.03f),
                gamma = new Vector4(0.99f, 0.995f, 1.01f, -0.34f),
                gain = new Vector4(1.20f, 1.18f, 1.14f, 0.62f),
                tiltShiftOn = false,
                tiltBand = 0.10f, tiltSoft = 0.34f, tiltRadius = 11.5f, tiltBias = 1.35f,
                tiltTop = 1.05f, tiltDepth = 0.45f, tiltDepthStart = 0.22f,
                softShadowQuality = 2, cascade4Split = new Vector3(0.10f, 0.28f, 0.58f),
                sunShadowStrength = 0.97f, sunIntensity = 9.6f, shaftIntensity = 0.18f,
                hazeOn = false,
                hazeNear = 10f, hazeDensity = 0.0085f, hazeScatter = 0.72f, hazeFarMix = 0.45f,
                hazeColor = new Color(0.55f, 0.46f, 0.33f, 1f),
                hazeFarColor = new Color(0.30f, 0.36f, 0.46f, 1f),
                fogColor = new Color(0.011f, 0.012f, 0.010f, 1f), fogDensity = 0.0034f
            };
        }

        private static SoftOpticsSpec CreateSoftS6Spec()
        {
            var s = CreateSoftBaseSpec("s6_final");
            s.bloomThreshold = 0.48f; s.bloomIntensity = 0.30f; s.bloomScatter = 0.92f;
            s.bloomIterations = 8; s.bloomDownscale = BloomDownscaleMode.Quarter;
            s.aaMode = AntialiasingMode.TemporalAntiAliasing; s.taaBlend = 0.88f; s.taaCas = 0.0f;
            s.splatBump = 0.44f; s.cliffBump = 0.54f; s.cliffBlendBump = 0.38f; s.rockBump = 0.48f;
            s.postExposure = 0.14f; s.contrast = 12f; s.saturation = -6f;
            s.lift = new Vector4(0.996f, 0.996f, 1.004f, 0.0005f);
            s.gamma = new Vector4(0.995f, 0.995f, 1.005f, -0.32f);
            s.gain = new Vector4(1.20f, 1.18f, 1.14f, 0.62f);
            s.tiltShiftOn = true;
            s.tiltBand = 0.08f; s.tiltSoft = 0.40f; s.tiltRadius = 9.5f; s.tiltBias = 1.25f;
            s.tiltTop = 0.95f; s.tiltDepth = 0.35f; s.tiltDepthStart = 0.24f;
            s.softShadowQuality = 3; s.cascade4Split = new Vector3(0.20f, 0.44f, 0.72f);
            s.sunShadowStrength = 0.86f; s.sunIntensity = 9.6f; s.shaftIntensity = 0.08f;
            s.hazeOn = true;
            s.hazeNear = 18f; s.hazeDensity = 0.0042f; s.hazeScatter = 0.78f; s.hazeFarMix = 0.45f;
            s.hazeColor = new Color(0.24f, 0.19f, 0.13f, 1f);
            s.hazeFarColor = new Color(0.16f, 0.20f, 0.28f, 1f);
            s.fogColor = new Color(0.014f, 0.012f, 0.009f, 1f); s.fogDensity = 0.0028f;
            return s;
        }

        private static void CaptureSoftOpticsStep(SoftOpticsSpec s, int timedFrames, bool persist)
        {
            EnsureLabAssets(out int labRendererIndex);
            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            var labRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(LabRendererPath);
            Camera cam = Camera.main;
            var camData = cam ? cam.GetComponent<UniversalAdditionalCameraData>() : null;
            if (!urpAsset || !labRenderer || !cam || !camData) return;

            Ot2Preset basePreset = CreateLinearL3Preset();
            basePreset.sunIntensity = s.sunIntensity;
            basePreset.shadowStrength = s.sunShadowStrength;
            basePreset.cascade4Split = s.cascade4Split;
            basePreset.fogColor = s.fogColor;
            basePreset.fogDensity = s.fogDensity;
            basePreset.postExposure = s.postExposure;
            basePreset.contrast = s.contrast;
            basePreset.saturation = s.saturation;
            basePreset.bloomThreshold = s.bloomThreshold;
            basePreset.bloomIntensity = s.bloomIntensity;
            basePreset.bloomScatter = s.bloomScatter;
            basePreset.bloomTint = s.bloomTint;
            basePreset.dofEnabled = false;
            basePreset.sunShaftIntensity = s.shaftIntensity;

            VolumeProfile ot2Prof = LoadOrCreateOt2Profile(basePreset);
            ApplySoftVolumeOverrides(ot2Prof, s);

            var auth = UnityEngine.Object.FindFirstObjectByType<EchoRoomLightingAuthority>();
            RoomLightingProfile origRoomProf = auth ? auth.profile : null;
            var tmpRoomProf = ScriptableObject.CreateInstance<RoomLightingProfile>();
            tmpRoomProf.hideFlags = HideFlags.DontSave;
            PopulateLightingProfile(tmpRoomProf, basePreset, ot2Prof);

            int origRendererIdx = GetCameraRendererIndex(camData);
            bool origPost = camData.renderPostProcessing;
            AntialiasingMode origAa = camData.antialiasing;
            float origTaaBlend = camData.taaSettings.baseBlendFactor;
            float origTaaCas = camData.taaSettings.contrastAdaptiveSharpening;
            Vector3 origCasc4 = urpAsset.cascade4Split;
            int origSoftQual = GetSoftShadowQuality(urpAsset);
            Light sun = FindDirectionalSun();
            float origSunStr = sun ? sun.shadowStrength : 0.97f;
            float origSunInt = sun ? sun.intensity : 9.6f;
            var origBumps = SnapshotMaterialFloats();
            Material shaftMat = FindShaftMaterial();
            float origShaft = shaftMat && shaftMat.HasProperty("_Intensity") ? shaftMat.GetFloat("_Intensity") : 0.18f;

            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);

            try
            {
                SetEchoBounceEnabled(false);
                camData.SetRenderer(labRendererIndex);
                camData.renderPostProcessing = true;
                camData.antialiasing = s.aaMode;
                camData.taaSettings.baseBlendFactor = s.taaBlend;
                camData.taaSettings.contrastAdaptiveSharpening = s.taaCas;

                urpAsset.cascade4Split = s.cascade4Split;
                SetSoftShadowQuality(urpAsset, s.softShadowQuality);
                if (sun) { sun.intensity = s.sunIntensity; sun.shadowStrength = s.sunShadowStrength; }
                ApplyBumpScales(s);
                if (shaftMat && shaftMat.HasProperty("_Intensity")) shaftMat.SetFloat("_Intensity", s.shaftIntensity);

                Material hazeMat = EnsureLabHazeMaterial(s, sun);
                Material tiltMat = EnsureLabTiltMaterial(s);
                SetLabFeatures(labRenderer, s.hazeOn, hazeMat, s.tiltShiftOn, tiltMat);
                Shader.SetGlobalFloat("_EchoTiltOff", s.tiltShiftOn ? 0f : 1f);
                Shader.SetGlobalFloat("_EchoFocusY", 0.50f);
                Shader.SetGlobalFloat("_EchoFocusDist", 30.38f);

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
                    File.WriteAllBytes(Path.Combine(outputDir, $"soft_{s.tag}.png"), tex.EncodeToPNG());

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
                File.WriteAllText(Path.Combine(outputDir, $"soft_{s.tag}.json"), JsonUtility.ToJson(rep, true));
                Debug.Log($"[LightingLab] Soft '{s.tag}' | hdrMax={rep.hdrMaxLuma} meanMs={rep.meanMs} dc={dc}");

                if (persist)
                {
                    PersistWinningProfile(basePreset, ot2Prof);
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
                    if (sun) { sun.shadowStrength = origSunStr; sun.intensity = origSunInt; }
                    RestoreMaterialFloats(origBumps);
                    if (shaftMat && shaftMat.HasProperty("_Intensity")) shaftMat.SetFloat("_Intensity", origShaft);
                    SetLabFeatures(labRenderer, false, null, false, null);
                    Shader.SetGlobalFloat("_EchoTiltOff", 1f);
                    if (origRoomProf != null) origRoomProf.ApplyToScene(auth ? auth.globalVolume : null);
                }
            }
        }

        private static void ApplySoftVolumeOverrides(VolumeProfile prof, SoftOpticsSpec s)
        {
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
            dof.active = false;
            dof.mode.Override(DepthOfFieldMode.Off);

            ApplyApvVolumeComponent(prof, indirectScale: 0.52f, skyOccMult: 0.52f);
            ApplyLiftGammaGain(prof, s.lift, s.gamma, s.gain);
        }

        private static Material EnsureLabHazeMaterial(SoftOpticsSpec s, Light sun)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(LabHazeMatPath);
            if (!mat)
            {
                mat = new Material(Shader.Find("Echo/Haze"));
                AssetDatabase.CreateAsset(mat, LabHazeMatPath);
            }
            Vector3 sunDir = sun ? -sun.transform.forward : new Vector3(0.541f, 0.588f, 0.601f);
            mat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            mat.SetColor("_HazeColor", s.hazeColor);
            mat.SetFloat("_NearStart", s.hazeNear);
            mat.SetFloat("_Density", s.hazeDensity);
            mat.SetFloat("_Scatter", s.hazeScatter);
            mat.SetColor("_FarColor", s.hazeFarColor);
            mat.SetFloat("_FarMix", s.hazeFarMix);
            foreach (string zeroProp in new[] { "_Dapple", "_EdgeLight", "_BaseAO", "_Masonry", "_Grime", "_Facade", "_Ridge", "_GrassVar" })
                mat.SetFloat(zeroProp, 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureLabTiltMaterial(SoftOpticsSpec s)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(LabTiltMatPath);
            if (!mat)
            {
                mat = new Material(Shader.Find("Echo/TiltShift"));
                AssetDatabase.CreateAsset(mat, LabTiltMatPath);
            }
            mat.SetFloat("_Band", s.tiltBand);
            mat.SetFloat("_Soft", s.tiltSoft);
            mat.SetFloat("_Radius", s.tiltRadius);
            mat.SetFloat("_Bias", s.tiltBias);
            mat.SetFloat("_Top", s.tiltTop);
            mat.SetFloat("_Depth", s.tiltDepth);
            mat.SetFloat("_DepthStart", s.tiltDepthStart);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetLabFeatures(UniversalRendererData rd, bool hazeOn, Material hazeMat, bool tiltOn, Material tiltMat)
        {
            foreach (var f in rd.rendererFeatures)
            {
                var fs = f as FullScreenPassRendererFeature;
                if (!fs) continue;
                if (fs.name == "EchoHaze") { fs.SetActive(hazeOn); if (hazeMat) fs.passMaterial = hazeMat; }
                else if (fs.name == "TiltShift") { fs.SetActive(tiltOn); if (tiltMat) fs.passMaterial = tiltMat; }
            }
            EditorUtility.SetDirty(rd);
        }

        private static Light FindDirectionalSun()
        {
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l && l.type == LightType.Directional) return l;
            return null;
        }

        private static Material FindShaftMaterial()
        {
            var go = GameObject.Find("SunShaft_UpperGlade");
            var mr = go ? go.GetComponent<Renderer>() : null;
            return mr ? mr.sharedMaterial : null;
        }

        private static int GetSoftShadowQuality(UniversalRenderPipelineAsset urp)
        {
            var p = new SerializedObject(urp).FindProperty("m_SoftShadowQuality");
            return p != null ? p.intValue : 2;
        }

        private static void SetSoftShadowQuality(UniversalRenderPipelineAsset urp, int q)
        {
            var so = new SerializedObject(urp);
            var p = so.FindProperty("m_SoftShadowQuality");
            if (p != null) { p.intValue = q; so.ApplyModifiedPropertiesWithoutUndo(); }
        }

        private static string[] BumpMatPaths => new[]
        {
            "Assets/Valley/Pcg/Rooms/Room01_TerraceSplatMat.mat",
            "Assets/Valley/Pcg/Rooms/MatOverrides/Room01_TerraceCliffBlendMat.mat",
            "Assets/Valley/Materials/Nature/rock_07.mat",
            "Assets/Valley/Materials/Nature/rock_09.mat",
            "Assets/Valley/Materials/Nature/rock_moss_set_01.mat",
            "Assets/Valley/Materials/Nature/rock_moss_set_02.mat",
            "Assets/Valley/Materials/Nature/stone_01.mat",
            "Assets/Valley/Pcg/Rooms/MatOverrides/stone_01_prop_dk.mat"
        };

        private static List<(Material m, string prop, float val)> SnapshotMaterialFloats()
        {
            var list = new List<(Material, string, float)>();
            foreach (string path in BumpMatPaths)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) continue;
                foreach (string p in new[] { "_BumpStrength", "_CliffBumpStrength", "_BumpScale" })
                    if (m.HasProperty(p)) list.Add((m, p, m.GetFloat(p)));
            }
            return list;
        }

        private static void ApplyBumpScales(SoftOpticsSpec s)
        {
            foreach (string path in BumpMatPaths)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) continue;
                if (m.name.Contains("TerraceSplat"))
                {
                    if (m.HasProperty("_BumpStrength")) m.SetFloat("_BumpStrength", s.splatBump);
                    if (m.HasProperty("_CliffBumpStrength")) m.SetFloat("_CliffBumpStrength", s.cliffBump);
                }
                else if (m.name.Contains("TerraceCliffBlend"))
                {
                    if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", s.cliffBlendBump);
                }
                else if (m.HasProperty("_BumpStrength"))
                {
                    m.SetFloat("_BumpStrength", s.rockBump);
                }
                EditorUtility.SetDirty(m);
            }
        }

        private static void RestoreMaterialFloats(List<(Material m, string prop, float val)> snap)
        {
            foreach (var (m, prop, val) in snap)
                if (m && m.HasProperty(prop)) m.SetFloat(prop, val);
        }
    }
}
