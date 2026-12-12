using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    public partial class EchoShots
    {
        static string perfRunStartedUtc;

        [Serializable]
        public sealed class PerfReport
        {
            public string tag;
            public string kind;
            public string startedUtc;
            public string completedUtc;
            public string unityVersion;
            public string platform;
            public string processor;
            public string graphicsDevice;
            public string graphicsDeviceType;
            public int graphicsMemoryMb;
            public int systemMemoryMb;
            public int vSyncCount;
            public int targetFrameRate;
            public int captureFramerate;
            public float sceneLoadMs;
            public List<PerfSampleRecord> samples = new();
        }

        [Serializable]
        public sealed class PerfSampleRecord
        {
            public string scenario;
            public int width;
            public int height;
            public int requestedWidth;
            public int requestedHeight;
            public int requestedLights = -1;
            public int frames;
            public float avgMs;
            public float p95Ms;
            public float p99Ms;
            public float worstMs;
            public string cpuMs;
            public string gpuMs;
            public float setPassCalls;
            public float batches;
            public float triangles;
            public long gcAllocatedBytes;
            public long gcAllocatedAverageBytes;
            public long gcAllocatedMaxBytes;
            public long gcAllocatedAtWorstFrameBytes;
            public int worstFrameIndex;
            public int gcCollections0;
            public int gcCollections1;
            public int gcCollections2;
            public long managedStartBytes;
            public long managedEndBytes;
            public long managedPeakBytes;
            public long textureMemoryBytes;
        }

        public IEnumerator PerfScene(string dir)
        {
            perfRunStartedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.captureFramerate = 0;
            EchoLightFlash.Enabled = true;

            var player = FindFirstObjectByType<EchoPlayer>();
            var mainCamera = Camera.main;
            var cam = mainCamera ? mainCamera.GetComponent<EchoCamera>() : null;
            if (!player || !cam)
            {
                Debug.LogError("[PERFSCENE] FAIL no player/camera");
                WritePerfReport("perfscene", GetPerfTag(Environment.GetCommandLineArgs()), new List<PerfSampleRecord>());
                Application.Quit();
                yield break;
            }

            if (!FindFirstObjectByType<EchoPerfProbe>())
                new GameObject("EchoPerfProbe").AddComponent<EchoPerfProbe>();

            // Create the pooled lights before any timed sample so pool construction is not charged to a camera location.
            EchoLightFlash.Fire(player.transform.position + Vector3.up);
            yield return new WaitForSecondsRealtime(1f);

            var samples = new List<PerfSampleRecord>(8);
            var points = new (string label, Vector3 position)[]
            {
                ("plaza", new Vector3(1f, 0f, -7f)),             // EchoShots: village
                ("forest_edge", new Vector3(96f, 0f, -16f)),      // EchoShots: forest encounter
                ("waterside", new Vector3(10f, 0f, -40f)),       // EchoShots: river_south
            };
            Vector3 combatPosition = CombatPosition();
            var reportTag = GetPerfTag(Environment.GetCommandLineArgs());

            foreach (int width in new[] { 1280, 1920 })
            {
                int height = width == 1280 ? 720 : 1080;
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
                float resolutionDeadline = Time.realtimeSinceStartup + 8f;
                while ((Screen.width != width || Screen.height != height) && Time.realtimeSinceStartup < resolutionDeadline)
                    yield return null;
                yield return new WaitForSecondsRealtime(0.75f);
                Debug.Log($"[PERFSCENE] resolution requested={width}x{height} actual={Screen.width}x{Screen.height}");

                foreach (var point in points)
                    yield return Sample(point.label, point.position, width, height, player, cam, samples, false);
                yield return Sample("combat", combatPosition, width, height, player, cam, samples, true);

                if (width == 1280)
                {
                    var painterly = FindPainterlyFeature();
                    if (painterly)
                    {
                        bool wasActive = painterly.isActive;
                        painterly.SetActive(false);
                        yield return Sample("painterly_off", points[0].position, width, height, player, cam, samples, false);
                        yield return new WaitForEndOfFrame();
                        ScreenCapture.CaptureScreenshot(Path.Combine(PerfPreviewDirectory(), $"perf_{reportTag}_painterly_off.png"));
                        yield return null;
                        painterly.SetActive(true);
                        yield return Sample("painterly_on_cold", points[0].position, width, height, player, cam, samples, false, 0f);
                        yield return Sample("painterly_on_warm", points[0].position, width, height, player, cam, samples, false);
                        yield return new WaitForEndOfFrame();
                        ScreenCapture.CaptureScreenshot(Path.Combine(PerfPreviewDirectory(), $"perf_{reportTag}_painterly_on.png"));
                        yield return null;
                        painterly.SetActive(wasActive);
                        Debug.Log($"[PERFSCENE] Painterly active restored={wasActive}");
                    }
                    else Debug.LogWarning("[PERFSCENE] Painterly renderer feature not found; shader on/off samples skipped");
                }
            }

            WritePerfReport("perfscene", reportTag, samples);
            Debug.Log($"[PERFSCENE] done samples={samples.Count} uncapped={QualitySettings.vSyncCount == 0 && Application.targetFrameRate < 0}");
            Application.Quit();
        }

        IEnumerator Sample(string label, Vector3 at, int requestedWidth, int requestedHeight,
            EchoPlayer player, EchoCamera cam, List<PerfSampleRecord> samples, bool combat, float settleSeconds = 1.2f)
        {
            at.y = EchoTerrain.Height(at.x, at.z);
            player.transform.position = at;
            cam.follow = 100f;
            yield return new WaitForSecondsRealtime(settleSeconds);

            string measureName = $"{label}_{requestedWidth}x{requestedHeight}";
            EchoPerfProbe.Begin(measureName);
            float end = Time.realtimeSinceStartup + 8f;
            float nextBurst = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup < end)
            {
                if (combat && Time.realtimeSinceStartup >= nextBurst)
                {
                    EchoLightFlash.Fire(player.transform.position + Vector3.up);
                    nextBurst = Time.realtimeSinceStartup + 0.55f;
                }
                yield return null;
            }

            EchoPerfProbe.Result result = EchoPerfProbe.End();
            var sample = MakePerfSample(measureName, Screen.width, Screen.height, result);
            sample.requestedWidth = requestedWidth;
            sample.requestedHeight = requestedHeight;
            samples.Add(sample);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[PERFSCENE] {0} requested={1}x{2} actual={3}x{4} frames={5} avg={6:F3} p95={7:F3} p99={8:F3} worst={9:F3} worstFrame={10} gcAtWorst={11} cpu={12} gpu={13} setPass={14:F1} batches={15:F1} triangles={16:F1} gcAlloc={17} gcAllocAvg={18} gcAllocMax={19} gcCollections={20}/{21}/{22} managed={23}->{24} managedPeak={25} textureBytes={26}",
                label, requestedWidth, requestedHeight, Screen.width, Screen.height, result.frames,
                result.avgMs, result.p95Ms, result.p99Ms, result.worstMs, result.worstFrameIndex,
                result.gcAllocatedAtWorstFrameBytes, result.cpuMs, result.gpuMs,
                result.setPassCalls, result.batches, result.triangles, result.gcAllocatedBytes,
                result.gcAllocatedAverageBytes, result.gcAllocatedMaxBytes,
                result.gcCollections0, result.gcCollections1, result.gcCollections2,
                result.managedStartBytes, result.managedEndBytes, result.managedPeakBytes,
                result.textureMemoryBytes));
        }

        static ScriptableRendererFeature FindPainterlyFeature()
        {
            foreach (var renderer in Resources.FindObjectsOfTypeAll<UniversalRendererData>())
            {
                if (!renderer) continue;
                foreach (var feature in renderer.rendererFeatures)
                    if (feature && feature.name == "Painterly") return feature;
            }
            return null;
        }

        static Vector3 CombatPosition()
        {
            foreach (var enemy in EchoEnemy.All)
                if (enemy) return enemy.transform.position + new Vector3(-2.6f, 0f, 0f);
            foreach (var target in FindObjectsByType<EchoTarget>(FindObjectsSortMode.None))
                if (target && target.name.StartsWith("训练桩", StringComparison.Ordinal))
                    return target.transform.position + new Vector3(-2.6f, 0f, 0f);
            return new Vector3(41f, 0f, -3f);
        }

        static PerfSampleRecord MakePerfSample(string scenario, int width, int height, EchoPerfProbe.Result result)
        {
            return new PerfSampleRecord
            {
                scenario = scenario,
                width = width,
                height = height,
                requestedWidth = width,
                requestedHeight = height,
                frames = result.frames,
                avgMs = result.avgMs,
                p95Ms = result.p95Ms,
                p99Ms = result.p99Ms,
                worstMs = result.worstMs,
                cpuMs = result.cpuMs,
                gpuMs = result.gpuMs,
                setPassCalls = result.setPassCalls,
                batches = result.batches,
                triangles = result.triangles,
                gcAllocatedBytes = result.gcAllocatedBytes,
                gcAllocatedAverageBytes = result.gcAllocatedAverageBytes,
                gcAllocatedMaxBytes = result.gcAllocatedMaxBytes,
                gcAllocatedAtWorstFrameBytes = result.gcAllocatedAtWorstFrameBytes,
                worstFrameIndex = result.worstFrameIndex,
                gcCollections0 = result.gcCollections0,
                gcCollections1 = result.gcCollections1,
                gcCollections2 = result.gcCollections2,
                managedStartBytes = result.managedStartBytes,
                managedEndBytes = result.managedEndBytes,
                managedPeakBytes = result.managedPeakBytes,
                textureMemoryBytes = result.textureMemoryBytes
            };
        }

        static string GetPerfTag(string[] args)
        {
            int index = Array.IndexOf(args, "-perftag");
            if (index >= 0 && index + 1 < args.Length && !string.IsNullOrWhiteSpace(args[index + 1]))
                return SafeTag(args[index + 1]);
            return DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        }

        static string SafeTag(string tag)
        {
            var chars = tag.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_') chars[i] = '_';
            return new string(chars);
        }

        static string PerfPreviewDirectory()
        {
            string path = EchoShots.OutputPath("perf");
            Directory.CreateDirectory(path);
            return path;
        }

        static PerfReport NewPerfReport(string kind, string tag)
        {
            return new PerfReport
            {
                tag = tag,
                kind = kind,
                startedUtc = string.IsNullOrEmpty(perfRunStartedUtc) ? DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) : perfRunStartedUtc,
                completedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                platform = Application.platform.ToString(),
                processor = SystemInfo.processorType,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                graphicsMemoryMb = SystemInfo.graphicsMemorySize,
                systemMemoryMb = SystemInfo.systemMemorySize,
                vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate,
                captureFramerate = Time.captureFramerate,
                sceneLoadMs = EchoPerfSceneEntry.SceneLoadMs
            };
        }

        static void WritePerfReport(string kind, string tag, List<PerfSampleRecord> samples)
        {
            try
            {
                var report = NewPerfReport(kind, tag);
                report.samples = samples;
                string path = Path.Combine(PerfPreviewDirectory(), $"perf_{tag}.json");
                File.WriteAllText(path, JsonUtility.ToJson(report, true));
                Debug.Log($"[PERF] report={path}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[PERF] failed to write JSON report: {ex}");
            }
        }
    }

    /// <summary>Starts standalone `Echo.exe -perfscene` without requiring the screenshot `-shots` argument.</summary>
    public sealed class EchoPerfSceneEntry : MonoBehaviour
    {
        static float sceneLoadStart;
        public static float SceneLoadMs { get; private set; } = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void MarkSceneLoadStart() => sceneLoadStart = Time.realtimeSinceStartup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void MarkSceneReady() => SceneLoadMs = Mathf.Max(0f, (Time.realtimeSinceStartup - sceneLoadStart) * 1000f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void LaunchIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-perfscene") < 0 || Array.IndexOf(args, "-shots") >= 0 || Array.IndexOf(args, "-perftest") >= 0)
                return;
            var host = new GameObject("EchoPerfSceneEntry");
            DontDestroyOnLoad(host);
            host.AddComponent<EchoPerfProbe>();
            host.AddComponent<EchoPerfSceneEntry>();
        }

        IEnumerator Start()
        {
            EchoShots shots = FindFirstObjectByType<EchoShots>();
            while (!shots)
            {
                yield return null;
                shots = FindFirstObjectByType<EchoShots>();
            }
            yield return shots.PerfScene(string.Empty);
        }
    }
}
