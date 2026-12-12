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
    public static partial class Room01LightingLabEditor
    {
        [Serializable]
        private class CaptureMetrics
        {
            public string label;
            public string imagePath;
            public int rendererIndex;
            public bool volumeOverrideActive;
            public float ambientIntensity;
            public string fogColor;
            public float fogDensity;
            public double msPerFrame;
            public int drawCalls;
            public int batches;
            public int triangles;
            public int setPassCalls;
        }

        [Serializable]
        private class Round1Report
        {
            public string scenePath;
            public string colorSpace;
            public int width;
            public int height;
            public int warmupFrames;
            public int timedFrames;
            public int labRendererIndex;
            public string labRendererPath;
            public string labProfilePath;
            public List<CaptureMetrics> captures = new List<CaptureMetrics>();
        }

        [Serializable]
        private class FullRenderSettingsAudit
        {
            public bool sceneIsDirty;
            public string ambientMode;
            public float ambientIntensity;
            public string ambientSkyColor;
            public string ambientEquatorColor;
            public string ambientGroundColor;
            public string ambientLight;
            public string subtractiveShadowColor;
            public bool fog;
            public string fogMode;
            public string fogColor;
            public float fogDensity;
            public float fogStartDistance;
            public float fogEndDistance;
            public string skyboxPath;
            public string sunName;
            public string defaultReflectionMode;
            public int defaultReflectionResolution;
            public float reflectionIntensity;
            public int reflectionBounces;
            public string customReflectionTexture;
            public float ambientProbeL0Sum;
        }

        [Serializable]
        private class FixedSunShadowAudit
        {
            public string sunName;
            public float sunIntensity;
            public string sunColor;
            public string sunRotationEuler;
            public float shadowStrength;
            public float shadowBias;
            public float shadowNormalBias;
            public string cookieName;
            public float cookieSize;
            public float cloudCoverage;
            public float cloudTiling;
            public float cloudEditModeTime;
            public float urpShadowDistance;
            public int urpShadowCascadeCount;
            public string urpCascade4Split;
        }

        [Serializable]
        private class AmbientSweepEntry
        {
            public string tag;
            public float targetAmbientIntensity;
            public float colorScaleFrom022;
            public string ambientSkyColor;
            public string ambientEquatorColor;
            public string ambientGroundColor;
            public float[] ambientProbeL0Rgb;
            public float ambientProbeL0Sum;
            public string imagePath;
            public double[] roundMs;
            public double meanMs;
            public double minMs;
            public double maxMs;
            public int drawCalls;
            public int batches;
            public int triangles;
            public int setPassCalls;
        }

        [Serializable]
        private class Round2Step1Report
        {
            public string benchmarkEnvironment;
            public string playerBuildNote;
            public string scenePath;
            public string colorSpace;
            public int width;
            public int height;
            public int warmupFrames;
            public int timedFramesPerRound;
            public int benchmarkRounds;
            public int urpDefaultRendererIndex;
            public List<string> urpRendererList = new List<string>();
            public int labRendererIndex;
            public string revertMenuPath;
            public FullRenderSettingsAudit preFixRenderSettings;
            public FullRenderSettingsAudit postFixRenderSettings;
            public float trilightRawIntensity022ShL0Sum;
            public float trilightRawIntensity076ShL0Sum;
            public string trilightScalingNote;
            public FixedSunShadowAudit fixedSunAndShadow;
            public List<AmbientSweepEntry> sweep = new List<AmbientSweepEntry>();
        }

        [MenuItem("Echo/Lighting/Lab/2. Run Round 1 Clean Baseline A-B Capture")]
        public static void RunRound1CleanBaselineCapture()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.path.EndsWith("Room01_HomeHomestead.unity", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"[LightingLab] Expected Room01_HomeHomestead.unity to be active, got '{activeScene.path}'. Aborting.");
                return;
            }

            Camera mainCam = Camera.main;
            if (mainCam == null) { Debug.LogError("[LightingLab] Camera.main not found."); return; }

            EnsureLabAssets(out int labRendererIndex);
            RefreshOptionalRoomHelpers();

            var camData = mainCam.GetUniversalAdditionalCameraData();
            int originalRendererIndex = GetCameraRendererIndex(camData);
            RenderSettingsSnapshot originalEnv = RenderSettingsSnapshot.Capture();
            GameObject existingTransient = GameObject.Find(TransientVolumeName);
            if (existingTransient != null) UnityEngine.Object.DestroyImmediate(existingTransient);

            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);

            var report = new Round1Report
            {
                scenePath = activeScene.path,
                colorSpace = PlayerSettings.colorSpace.ToString(),
                width = 1920,
                height = 1080,
                warmupFrames = 3,
                timedFrames = 20,
                labRendererIndex = labRendererIndex,
                labRendererPath = LabRendererPath,
                labProfilePath = LabCleanProfilePath
            };

            GameObject transientVolumeGo = null;
            try
            {
                camData.SetRenderer(originalRendererIndex);
                originalEnv.Apply();
                report.captures.Add(BenchmarkAndCapture(mainCam, "before", Path.Combine(outputDir, "r01_round1_before.png"),
                    originalRendererIndex, false, report.width, report.height, report.warmupFrames, report.timedFrames));

                VolumeProfile cleanProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(LabCleanProfilePath);
                transientVolumeGo = new GameObject(TransientVolumeName) { hideFlags = HideFlags.DontSave };
                var vol = transientVolumeGo.AddComponent<Volume>();
                vol.isGlobal = true; vol.priority = 50f; vol.weight = 1f; vol.sharedProfile = cleanProfile;

                camData.SetRenderer(labRendererIndex);
                originalEnv.Apply();
                report.captures.Add(BenchmarkAndCapture(mainCam, "clean_raw", Path.Combine(outputDir, "r01_round1_clean_raw.png"),
                    labRendererIndex, true, report.width, report.height, report.warmupFrames, report.timedFrames));

                var room01Env = new RenderSettingsSnapshot
                {
                    ambientMode = AmbientMode.Trilight,
                    ambientSkyColor = new Color(0.11f, 0.14f, 0.16f, 1f),
                    ambientEquatorColor = new Color(0.10f, 0.12f, 0.10f, 1f),
                    ambientGroundColor = new Color(0.06f, 0.06f, 0.05f, 1f),
                    ambientIntensity = 0.22f,
                    fog = true, fogMode = FogMode.ExponentialSquared,
                    fogColor = new Color(0.05f, 0.06f, 0.05f, 1f), fogDensity = 0.0042f
                };
                room01Env.Apply();
                report.captures.Add(BenchmarkAndCapture(mainCam, "clean_roomEnv", Path.Combine(outputDir, "r01_round1_clean_roomEnv.png"),
                    labRendererIndex, true, report.width, report.height, report.warmupFrames, report.timedFrames));

                string reportPath = Path.Combine(outputDir, "round1_report.json");
                File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                Debug.Log($"[LightingLab] Round 1 capture complete. Report saved to {reportPath}");
            }
            finally
            {
                if (transientVolumeGo != null) UnityEngine.Object.DestroyImmediate(transientVolumeGo);
                SetCameraRendererIndex(camData, originalRendererIndex);
                originalEnv.Apply();
            }
        }

        [MenuItem("Echo/Lighting/Lab/3. Run Round 2 Step 0-1 Ambient Sweep")]
        public static void RunRound2AmbientSweep()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.path.EndsWith("Room01_HomeHomestead.unity", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"[LightingLab] Expected Room01_HomeHomestead.unity to be active, got '{activeScene.path}'. Aborting.");
                return;
            }

            FullRenderSettingsAudit preFixAudit = CaptureFullRenderSettingsAudit();
            activeScene = EditorSceneManager.OpenScene(Room01ScenePath, OpenSceneMode.Single);
            DynamicGI.UpdateEnvironment();

            Camera mainCam = Camera.main;
            if (mainCam == null) { Debug.LogError("[LightingLab] Camera.main not found."); return; }

            EnsureLabAssets(out int labRendererIndex);
            RefreshOptionalRoomHelpers();

            var camData = mainCam.GetUniversalAdditionalCameraData();
            int originalCamRendererIdx = GetCameraRendererIndex(camData);
            FullRenderSettingsAudit postFixAudit = CaptureFullRenderSettingsAudit();

            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            var urpSo = new SerializedObject(urpAsset);
            var listProp = urpSo.FindProperty("m_RendererDataList");
            var urpRendererList = new List<string>();
            for (int i = 0; i < listProp.arraySize; i++)
            {
                var obj = listProp.GetArrayElementAtIndex(i).objectReferenceValue;
                urpRendererList.Add($"{i}: {(obj != null ? AssetDatabase.GetAssetPath(obj) : "null")}");
            }

            Color baseSky = new Color(0.11f, 0.14f, 0.16f, 1f);
            Color baseEq = new Color(0.10f, 0.12f, 0.10f, 1f);
            Color baseGnd = new Color(0.06f, 0.06f, 0.05f, 1f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = baseSky;
            RenderSettings.ambientEquatorColor = baseEq;
            RenderSettings.ambientGroundColor = baseGnd;
            RenderSettings.ambientIntensity = 0.22f;
            DynamicGI.UpdateEnvironment();
            float raw022Sh = ComputeAmbientProbeL0Sum();
            RenderSettings.ambientIntensity = 0.76f;
            DynamicGI.UpdateEnvironment();
            float raw076Sh = ComputeAmbientProbeL0Sum();
            RenderSettings.ambientIntensity = 0.22f;
            DynamicGI.UpdateEnvironment();

            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);

            var report = new Round2Step1Report
            {
                benchmarkEnvironment = $"UnityEditor ({Application.unityVersion}, 1920x1080 offscreen RenderTexture, Gamma)",
                playerBuildNote = "Editor benchmark only; Player Build performance is separated and not measured in Round 2 Step 1.",
                scenePath = activeScene.path,
                colorSpace = PlayerSettings.colorSpace.ToString(),
                width = 1920, height = 1080, warmupFrames = 20, timedFramesPerRound = 300, benchmarkRounds = 3,
                urpDefaultRendererIndex = urpSo.FindProperty("m_DefaultRendererIndex").intValue,
                urpRendererList = urpRendererList,
                labRendererIndex = labRendererIndex,
                revertMenuPath = "Echo/Lighting/Lab/0. Revert Lab Renderer From EchoURP",
                preFixRenderSettings = preFixAudit,
                postFixRenderSettings = postFixAudit,
                trilightRawIntensity022ShL0Sum = raw022Sh,
                trilightRawIntensity076ShL0Sum = raw076Sh,
                trilightScalingNote = "In Unity 6.3 AmbientMode.Trilight, RenderSettings.ambientIntensity alone does not scale ambientProbe SH; Step 1 scales Room01 base Trilight colors uniformly by (target / 0.22).",
                fixedSunAndShadow = CaptureFixedSunShadowAudit(urpAsset)
            };

            GameObject transientVolumeGo = null;
            try
            {
                VolumeProfile cleanProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(LabCleanProfilePath);
                transientVolumeGo = new GameObject(TransientVolumeName) { hideFlags = HideFlags.DontSave };
                var vol = transientVolumeGo.AddComponent<Volume>();
                vol.isGlobal = true; vol.priority = 50f; vol.weight = 1f; vol.sharedProfile = cleanProfile;

                camData.SetRenderer(labRendererIndex);
                RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.05f, 1f); RenderSettings.fogDensity = 0.0042f;

                var levels = new (string tag, float target)[] { ("022", 0.22f), ("035", 0.35f), ("050", 0.50f), ("065", 0.65f), ("076", 0.76f) };
                foreach (var (tag, target) in levels)
                {
                    float scale = target / 0.22f;
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientIntensity = target;
                    RenderSettings.ambientSkyColor = new Color(baseSky.r * scale, baseSky.g * scale, baseSky.b * scale, 1f);
                    RenderSettings.ambientEquatorColor = new Color(baseEq.r * scale, baseEq.g * scale, baseEq.b * scale, 1f);
                    RenderSettings.ambientGroundColor = new Color(baseGnd.r * scale, baseGnd.g * scale, baseGnd.b * scale, 1f);
                    DynamicGI.UpdateEnvironment();

                    string pngPath = Path.Combine(outputDir, $"r01_round2_amb_{tag}.png");
                    report.sweep.Add(BenchmarkMultiRoundAndCapture(mainCam, tag, target, scale, pngPath,
                        report.width, report.height, report.warmupFrames, report.timedFramesPerRound, report.benchmarkRounds));
                }

                string reportPath = Path.Combine(outputDir, "round2_step1_ambient_report.json");
                File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                Debug.Log($"[LightingLab] Round 2 Step 0-1 Ambient Sweep complete. Report saved to {reportPath}");
            }
            finally
            {
                if (transientVolumeGo != null) UnityEngine.Object.DestroyImmediate(transientVolumeGo);
                SetCameraRendererIndex(camData, originalCamRendererIdx);
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = baseSky; RenderSettings.ambientEquatorColor = baseEq; RenderSettings.ambientGroundColor = baseGnd;
                RenderSettings.ambientIntensity = 0.22f;
                RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.05f, 1f); RenderSettings.fogDensity = 0.0042f;
                DynamicGI.UpdateEnvironment();
            }
        }

        private static CaptureMetrics BenchmarkAndCapture(Camera cam, string label, string pngPath, int rendererIndex, bool volumeOverrideActive, int width, int height, int warmupFrames, int timedFrames)
        {
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                cam.targetTexture = rt;
                for (int i = 0; i < warmupFrames; i++) cam.Render();
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < timedFrames; i++) cam.Render();
                sw.Stop();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                return new CaptureMetrics
                {
                    label = label, imagePath = pngPath, rendererIndex = rendererIndex, volumeOverrideActive = volumeOverrideActive,
                    ambientIntensity = RenderSettings.ambientIntensity, fogColor = ColorUtility.ToHtmlStringRGBA(RenderSettings.fogColor),
                    fogDensity = RenderSettings.fogDensity, msPerFrame = Math.Round(sw.Elapsed.TotalMilliseconds / timedFrames, 3),
                    drawCalls = UnityStats.drawCalls, batches = UnityStats.batches, triangles = UnityStats.triangles, setPassCalls = UnityStats.setPassCalls
                };
            }
            finally
            {
                cam.targetTexture = prevTarget; RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static FullRenderSettingsAudit CaptureFullRenderSettingsAudit()
        {
            var p = RenderSettings.ambientProbe;
            return new FullRenderSettingsAudit
            {
                sceneIsDirty = SceneManager.GetActiveScene().isDirty,
                ambientMode = RenderSettings.ambientMode.ToString(),
                ambientIntensity = RenderSettings.ambientIntensity,
                ambientSkyColor = RenderSettings.ambientSkyColor.ToString("F4"),
                ambientEquatorColor = RenderSettings.ambientEquatorColor.ToString("F4"),
                ambientGroundColor = RenderSettings.ambientGroundColor.ToString("F4"),
                ambientLight = RenderSettings.ambientLight.ToString("F4"),
                subtractiveShadowColor = RenderSettings.subtractiveShadowColor.ToString("F4"),
                fog = RenderSettings.fog, fogMode = RenderSettings.fogMode.ToString(),
                fogColor = RenderSettings.fogColor.ToString("F4"), fogDensity = RenderSettings.fogDensity,
                fogStartDistance = RenderSettings.fogStartDistance, fogEndDistance = RenderSettings.fogEndDistance,
                skyboxPath = RenderSettings.skybox != null ? AssetDatabase.GetAssetPath(RenderSettings.skybox) : "null",
                sunName = RenderSettings.sun != null ? RenderSettings.sun.name : "null",
                defaultReflectionMode = RenderSettings.defaultReflectionMode.ToString(),
                defaultReflectionResolution = RenderSettings.defaultReflectionResolution,
                reflectionIntensity = RenderSettings.reflectionIntensity, reflectionBounces = RenderSettings.reflectionBounces,
                customReflectionTexture = RenderSettings.customReflectionTexture != null ? RenderSettings.customReflectionTexture.name : "null",
                ambientProbeL0Sum = (float)Math.Round(p[0, 0] + p[1, 0] + p[2, 0], 5)
            };
        }

        private static FixedSunShadowAudit CaptureFixedSunShadowAudit(UniversalRenderPipelineAsset urpAsset)
        {
            var sun = GameObject.Find("RoomSunLight")?.GetComponent<Light>();
            float cov = 0f, tiling = 0f, editTime = 0f;
            if (sun != null)
            {
                foreach (var mb in sun.GetComponents<MonoBehaviour>())
                {
                    if (mb != null && mb.GetType().Name == "EchoRoomCloudCookie")
                    {
                        var t = mb.GetType();
                        cov = Convert.ToSingle(t.GetField("cloudCoverage")?.GetValue(mb) ?? 0f);
                        tiling = Convert.ToSingle(t.GetField("cloudTiling")?.GetValue(mb) ?? 0f);
                        editTime = Convert.ToSingle(t.GetField("editModeTime")?.GetValue(mb) ?? 0f);
                    }
                }
            }
            return new FixedSunShadowAudit
            {
                sunName = sun != null ? sun.name : "null",
                sunIntensity = sun != null ? sun.intensity : 0f,
                sunColor = sun != null ? sun.color.ToString("F4") : "null",
                sunRotationEuler = sun != null ? sun.transform.eulerAngles.ToString("F2") : "null",
                shadowStrength = sun != null ? sun.shadowStrength : 0f,
                shadowBias = sun != null ? sun.shadowBias : 0f,
                shadowNormalBias = sun != null ? sun.shadowNormalBias : 0f,
                cookieName = sun != null && sun.cookie != null ? sun.cookie.name : "null",
                cookieSize = sun != null ? sun.cookieSize2D.x : 0f,
                cloudCoverage = cov, cloudTiling = tiling, cloudEditModeTime = editTime,
                urpShadowDistance = urpAsset.shadowDistance,
                urpShadowCascadeCount = urpAsset.shadowCascadeCount,
                urpCascade4Split = urpAsset.cascade4Split.ToString("F4")
            };
        }

        private static AmbientSweepEntry BenchmarkMultiRoundAndCapture(Camera cam, string tag, float targetAmbientIntensity, float scale, string pngPath, int width, int height, int warmupFrames, int timedFramesPerRound, int rounds)
        {
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                cam.targetTexture = rt;
                for (int i = 0; i < warmupFrames; i++) cam.Render();
                double[] roundMs = new double[rounds];
                for (int r = 0; r < rounds; r++)
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    for (int f = 0; f < timedFramesPerRound; f++) cam.Render();
                    sw.Stop();
                    roundMs[r] = Math.Round(sw.Elapsed.TotalMilliseconds / timedFramesPerRound, 4);
                }
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                var p = RenderSettings.ambientProbe;
                return new AmbientSweepEntry
                {
                    tag = tag, targetAmbientIntensity = targetAmbientIntensity, colorScaleFrom022 = (float)Math.Round(scale, 4),
                    ambientSkyColor = RenderSettings.ambientSkyColor.ToString("F4"),
                    ambientEquatorColor = RenderSettings.ambientEquatorColor.ToString("F4"),
                    ambientGroundColor = RenderSettings.ambientGroundColor.ToString("F4"),
                    ambientProbeL0Rgb = new[] { (float)Math.Round(p[0, 0], 5), (float)Math.Round(p[1, 0], 5), (float)Math.Round(p[2, 0], 5) },
                    ambientProbeL0Sum = (float)Math.Round(p[0, 0] + p[1, 0] + p[2, 0], 5),
                    imagePath = pngPath, roundMs = roundMs,
                    meanMs = Math.Round(roundMs.Average(), 4), minMs = roundMs.Min(), maxMs = roundMs.Max(),
                    drawCalls = UnityStats.drawCalls, batches = UnityStats.batches, triangles = UnityStats.triangles, setPassCalls = UnityStats.setPassCalls
                };
            }
            finally
            {
                cam.targetTexture = prevTarget; RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
