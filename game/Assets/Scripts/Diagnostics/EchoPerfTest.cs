using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace EchoDemo
{
    public partial class EchoShots
    {
        public IEnumerator PerfTest(string dir)
        {
            perfRunStartedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.captureFramerate = 0;
            EchoLightFlash.Enabled = true;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[PERFTEST] config vSyncCount={0} targetFrameRate={1} captureFramerate={2} (uncapped: no vsync, no 60 FPS clamp)",
                QualitySettings.vSyncCount, Application.targetFrameRate, Time.captureFramerate));
            string reportTag = GetPerfTag(Environment.GetCommandLineArgs());
            var runSamples = new List<PerfSampleRecord>();
            yield return new WaitForSecondsRealtime(2f);

            int[] requestCases = { 1, 4, 8, 12, 4 };
            int x4Runs = 0;
            foreach (int requested in requestCases)
            {
                string sampleName = requested == 4 && x4Runs++ > 0 ? "perftest_x4_repeat" : $"perftest_x{requested}";
                bool selectionChanged = false;
                string previousSelection = EchoPerfProbe.Top4SelectionSignature();
                int peakActive = 0;
                EchoPerfProbe.Begin(sampleName);

                float sampleStart = Time.realtimeSinceStartup;
                float nextRequest = sampleStart;
                while (Time.realtimeSinceStartup - sampleStart < 2f)
                {
                    float now = Time.realtimeSinceStartup;
                    if (now >= nextRequest)
                    {
                        for (int i = 0; i < requested; i++)
                        {
                            Vector3 offset = new Vector3((i % 4) * 1.25f, 1f + (i / 4), (i / 4) * 1.25f);
                            EchoLightFlash.Fire(transform.position + offset);
                        }
                        nextRequest = now + 0.05f;
                    }

                    int active = EchoPerfProbe.ActiveLightCount();
                    if (active > peakActive) peakActive = active;
                    string selection = EchoPerfProbe.Top4SelectionSignature();
                    if (previousSelection != "NA" && selection != "NA" && selection != previousSelection) selectionChanged = true;
                    previousSelection = selection;
                    yield return null;
                }

                EchoPerfProbe.Result result = EchoPerfProbe.End();
                int top4 = EchoPerfProbe.Top4SelectionCount();
                int activeLights = EchoPerfProbe.ActiveLightCount();
                bool replacementOrFlicker = selectionChanged || peakActive > activeLights;
                if (result.frames == 0 || activeLights <= 0)
                {
                    Debug.LogError(string.Format(CultureInfo.InvariantCulture,
                        "[PERFTEST] ABORT requested={0} frames={1} activeLights={2} peakActive={3} enabled={4} captureFramerate={5}; probe must sample real Update frames and EchoLightFlash.Fire must keep lights active.",
                        requested, result.frames, activeLights, peakActive, EchoLightFlash.Enabled, Time.captureFramerate));
                    WritePerfReport("perftest", reportTag, runSamples);
                    Application.Quit();
                    yield break;
                }

                var sample = MakePerfSample(sampleName, Screen.width, Screen.height, result);
                sample.requestedLights = requested;
                runSamples.Add(sample);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[PERFTEST] sample={0} requested={1} activeLights={2} frameAvgMs={3:F3} frameP95Ms={4:F3} frameP99Ms={5:F3} frameWorstMs={6:F3} worstFrame={7} gcAtWorst={8} cpu={9} gpu={10} gcKB={11:F1} gcAlloc={12} gcAllocAvg={13} gcAllocMax={14} gcCollections={15}/{16}/{17} managedPeak={18} setPass={19:F1} batches={20:F1} triangles={21:F1} top4={22} flickerOrReplacement={23}",
                    sampleName, requested, activeLights, result.avgMs, result.p95Ms, result.p99Ms, result.worstMs,
                    result.worstFrameIndex, result.gcAllocatedAtWorstFrameBytes, result.cpuMs, result.gpuMs, result.gcKB,
                    result.gcAllocatedBytes, result.gcAllocatedAverageBytes, result.gcAllocatedMaxBytes,
                    result.gcCollections0, result.gcCollections1, result.gcCollections2,
                    result.managedPeakBytes, result.setPassCalls, result.batches, result.triangles,
                    top4 < 0 ? "NA" : top4.ToString(CultureInfo.InvariantCulture), replacementOrFlicker));
            }

            EchoPerfProbe.Begin("perftest idle");
            yield return new WaitForSecondsRealtime(5f);
            EchoPerfProbe.Result idle = EchoPerfProbe.End();
            if (idle.frames == 0)
            {
                Debug.LogError("[PERFTEST] ABORT idle baseline frames=0; probe did not sample real Update frames.");
                WritePerfReport("perftest", reportTag, runSamples);
                Application.Quit();
                yield break;
            }
            int idleTop4 = EchoPerfProbe.Top4SelectionCount();
            var idleSample = MakePerfSample("perftest_idle", Screen.width, Screen.height, idle);
            idleSample.requestedLights = 0;
            runSamples.Add(idleSample);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[PERFTEST] sample=perftest_idle requested=0 activeLights={0} frameAvgMs={1:F3} frameP95Ms={2:F3} frameP99Ms={3:F3} frameWorstMs={4:F3} worstFrame={5} gcAtWorst={6} cpu={7} gpu={8} gcKB={9:F1} gcAlloc={10} gcAllocAvg={11} gcAllocMax={12} gcCollections={13}/{14}/{15} managedPeak={16} setPass={17:F1} batches={18:F1} triangles={19:F1} top4={20} flickerOrReplacement=false",
                EchoPerfProbe.ActiveLightCount(), idle.avgMs, idle.p95Ms, idle.p99Ms, idle.worstMs,
                idle.worstFrameIndex, idle.gcAllocatedAtWorstFrameBytes, idle.cpuMs, idle.gpuMs, idle.gcKB,
                idle.gcAllocatedBytes, idle.gcAllocatedAverageBytes, idle.gcAllocatedMaxBytes,
                idle.gcCollections0, idle.gcCollections1, idle.gcCollections2, idle.managedPeakBytes,
                idle.setPassCalls, idle.batches, idle.triangles,
                idleTop4 < 0 ? "NA" : idleTop4.ToString(CultureInfo.InvariantCulture)));
            WritePerfReport("perftest", reportTag, runSamples);
            Application.Quit();
        }
    }

    /// <summary>Automatically starts the screenshot-free perf run when -perftest is present.</summary>
    public sealed class EchoPerfTestEntry : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void LaunchIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-perftest");
            if (flag < 0 || Array.IndexOf(args, "-perfscene") >= 0) return;
            var entry = new GameObject("EchoPerfTestEntry");
            entry.AddComponent<EchoPerfProbe>();
            EchoPerfTestEntry runner = entry.AddComponent<EchoPerfTestEntry>();
            runner.StartCoroutine(runner.Run());
        }

        IEnumerator Run()
        {
            EchoShots shots = FindFirstObjectByType<EchoShots>();
            while (!shots)
            {
                yield return null;
                shots = FindFirstObjectByType<EchoShots>();
            }
            yield return shots.PerfTest(string.Empty);
        }
    }
}
