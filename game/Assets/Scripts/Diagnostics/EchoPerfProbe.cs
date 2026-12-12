using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Unity.Profiling;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Measures unscaled frame times and percentiles, CPU/GPU frame cost (FrameTimingManager first,
    /// ProfilerRecorder as fallback), per-frame render counters (SetPass/batches/triangles), GC allocated bytes,
    /// managed memory and total texture memory over a Begin/End window.</summary>
    public sealed class EchoPerfProbe : MonoBehaviour
    {
        public struct Result
        {
            public int frames;
            public float avgMs, p95Ms, p99Ms, worstMs, gcKB;
            public float setPassCalls, batches, triangles;
            public string cpuMs, gpuMs;
            public long gcAllocatedBytes, gcAllocatedAverageBytes, gcAllocatedMaxBytes, gcAllocatedAtWorstFrameBytes;
            public int worstFrameIndex, gcCollections0, gcCollections1, gcCollections2;
            public long managedStartBytes, managedEndBytes, managedPeakBytes;
            public long textureMemoryBytes;
        }

        /// <summary>Accumulates a ProfilerRecorder marker frame by frame (never a single end-of-window LastValue).
        /// Reports -1 / "NA" style negatives whenever the recorder could not be started.</summary>
        sealed class FrameCounter
        {
            readonly ProfilerCategory[] categories;
            readonly string[] names;
            ProfilerRecorder recorder;
            bool started;
            long samples;
            double sum;
            long last;
            long max;

            public FrameCounter(ProfilerCategory[] categories, params string[] names)
            {
                this.categories = categories;
                this.names = names;
            }

            public long Samples => samples;
            public double Sum => sum;
            public long Total => samples == 0 ? -1L : (long)sum;
            public long MaxSample => samples == 0 ? -1L : max;
            public long LastSample => samples == 0 ? -1L : last;
            public float Average => samples == 0 ? -1f : (float)(sum / samples);
            public double AverageMs => samples == 0 ? -1.0 : sum / samples / 1_000_000.0;

            public void Start()
            {
                Dispose();
                samples = 0;
                sum = 0;
                last = 0;
                max = long.MinValue;
                for (int c = 0; c < categories.Length && !started; c++)
                {
                    for (int n = 0; n < names.Length; n++)
                    {
                        ProfilerRecorder candidate = default;
                        try
                        {
                            candidate = ProfilerRecorder.StartNew(categories[c], names[n], 1);
                            if (candidate.Valid) { recorder = candidate; started = true; break; }
                        }
                        catch { }
                        try { if (candidate.Valid) candidate.Dispose(); } catch { }
                    }
                }
            }

            public void Sample()
            {
                if (!started || !recorder.Valid) return;
                long value;
                try { value = recorder.LastValue; }
                catch { return; }
                if (value < 0) return;
                samples++;
                sum += value;
                last = value;
                if (value > max) max = value;
            }

            public void Dispose()
            {
                try { if (started && recorder.Valid) recorder.Dispose(); } catch { }
                recorder = default;
                started = false;
            }
        }

        static bool measuring;
        static string measureLabel;
        static readonly List<float> frameSamples = new List<float>(4096);
        static readonly FrameTiming[] frameTimingBuffer = new FrameTiming[1];
        static readonly FrameCounter cpuCounter = new FrameCounter(new[] { ProfilerCategory.Internal }, "CPU Main Thread Frame Time");
        static readonly FrameCounter gpuCounter = new FrameCounter(new[] { ProfilerCategory.Internal }, "GPU Frame Time");
        static readonly FrameCounter setPassCounter = new FrameCounter(new[] { ProfilerCategory.Render }, "SetPass Calls Count");
        static readonly FrameCounter batchesCounter = new FrameCounter(new[] { ProfilerCategory.Render }, "Batches Count");
        static readonly FrameCounter trianglesCounter = new FrameCounter(new[] { ProfilerCategory.Render }, "Triangles Count");
        static readonly FrameCounter gcAllocCounter = new FrameCounter(new[] { ProfilerCategory.Memory, ProfilerCategory.Internal }, "GC Allocated In Frame");
        static long memoryStart;
        static long managedPeak;
        static int startFrame;
        static bool frameTimingEnabled;
        static float worstFrameSeconds;
        static int worstFrameIndex;
        static long gcAllocatedAtWorstFrame;
        static int gcCollections0Start, gcCollections1Start, gcCollections2Start;
        static long cpuTimingSamples, gpuTimingSamples;
        static double cpuTimingSum, gpuTimingSum;

        public static void Begin(string label)
        {
            if (measuring) End();
            frameSamples.Clear();
            measureLabel = string.IsNullOrEmpty(label) ? "(unnamed)" : label;
            startFrame = Time.frameCount;
            worstFrameSeconds = 0f;
            worstFrameIndex = -1;
            gcAllocatedAtWorstFrame = -1L;
            gcCollections0Start = GC.CollectionCount(0);
            gcCollections1Start = GC.CollectionCount(1);
            gcCollections2Start = GC.CollectionCount(2);

            cpuCounter.Start();
            gpuCounter.Start();
            setPassCounter.Start();
            batchesCounter.Start();
            trianglesCounter.Start();
            gcAllocCounter.Start();

            cpuTimingSamples = 0;
            gpuTimingSamples = 0;
            cpuTimingSum = 0;
            gpuTimingSum = 0;
            frameTimingEnabled = FrameTimingAvailable();
            if (frameTimingEnabled) RequestFrameTiming();

            memoryStart = GC.GetTotalMemory(false);
            managedPeak = memoryStart;
            measuring = true;
        }

        public static Result End()
        {
            if (!measuring) return default;
            measuring = false;
            int frames = Mathf.Max(0, Time.frameCount - startFrame);
            long memoryEnd = GC.GetTotalMemory(false);
            float[] sorted = frameSamples.ToArray();
            Array.Sort(sorted);
            var result = new Result
            {
                frames = frames,
                avgMs = Sanitize(Average(frameSamples) * 1000f),
                p95Ms = Sanitize(Percentile(sorted, 0.95f) * 1000f),
                p99Ms = Sanitize(Percentile(sorted, 0.99f) * 1000f),
                worstMs = sorted.Length == 0 ? 0f : Sanitize(sorted[sorted.Length - 1] * 1000f),
                gcKB = (memoryEnd - memoryStart) / 1024f,
                setPassCalls = setPassCounter.Average,
                batches = batchesCounter.Average,
                triangles = trianglesCounter.Average,
                cpuMs = TimingValue(cpuTimingSamples, cpuTimingSum, cpuCounter),
                gpuMs = TimingValue(gpuTimingSamples, gpuTimingSum, gpuCounter),
                gcAllocatedBytes = gcAllocCounter.Total,
                gcAllocatedAverageBytes = gcAllocCounter.Total < 0 || gcAllocCounter.Samples == 0 ? -1L : gcAllocCounter.Total / gcAllocCounter.Samples,
                gcAllocatedMaxBytes = gcAllocCounter.MaxSample,
                gcAllocatedAtWorstFrameBytes = gcAllocatedAtWorstFrame,
                worstFrameIndex = worstFrameIndex,
                gcCollections0 = GC.CollectionCount(0) - gcCollections0Start,
                gcCollections1 = GC.CollectionCount(1) - gcCollections1Start,
                gcCollections2 = GC.CollectionCount(2) - gcCollections2Start,
                managedStartBytes = memoryStart,
                managedEndBytes = memoryEnd,
                managedPeakBytes = managedPeak,
                textureMemoryBytes = MeasureTextureMemoryBytes()
            };
            DisposeCounters();
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[PERF] {0} frames={1} avgMs={2:F3} p95Ms={3:F3} p99Ms={4:F3} worstMs={5:F3} worstFrame={6} gcAtWorst={7} cpu={8} gpu={9} gcKB={10:F1} gcAlloc={11} gcAllocAvg={12} gcAllocMax={13} gcCollections={14}/{15}/{16} managed={17}->{18} managedPeak={19} setPass={20:F1} batches={21:F1} tris={22:F1} tex={23}",
                measureLabel, result.frames, result.avgMs, result.p95Ms, result.p99Ms, result.worstMs,
                result.worstFrameIndex, result.gcAllocatedAtWorstFrameBytes, result.cpuMs, result.gpuMs,
                result.gcKB, result.gcAllocatedBytes, result.gcAllocatedAverageBytes, result.gcAllocatedMaxBytes,
                result.gcCollections0, result.gcCollections1, result.gcCollections2,
                result.managedStartBytes, result.managedEndBytes, result.managedPeakBytes,
                result.setPassCalls, result.batches, result.triangles, result.textureMemoryBytes));
            return result;
        }

        void Update()
        {
            if (!measuring) return;
            float frameTime = Time.unscaledDeltaTime;
            frameSamples.Add(frameTime);
            long managed = GC.GetTotalMemory(false);
            if (managed > managedPeak) managedPeak = managed;

            cpuCounter.Sample();
            gpuCounter.Sample();
            setPassCounter.Sample();
            batchesCounter.Sample();
            trianglesCounter.Sample();
            gcAllocCounter.Sample();

            if (frameTime > worstFrameSeconds)
            {
                worstFrameSeconds = frameTime;
                worstFrameIndex = frameSamples.Count - 1;
                gcAllocatedAtWorstFrame = gcAllocCounter.LastSample;
            }
            if (frameTimingEnabled) SampleFrameTiming();
        }

        public IEnumerator RunLightStress(int requests, float interval)
        {
            requests = Mathf.Max(0, requests);
            interval = Mathf.Max(0f, interval);
            Begin($"EchoLightFlash x{requests}");
            for (int i = 0; i < requests; i++)
            {
                EchoLightFlash.Fire(transform.position + Vector3.up * (i % 4));
                if (interval > 0f) yield return new WaitForSeconds(interval);
                else yield return null;
            }
            yield return new WaitForSeconds(0.4f);
            End();
            Debug.Log($"[PERF] lightStress requests={requests} activeLights={ActiveLightCount()}");
        }

        public static int ActiveLightCount()
        {
            try
            {
                FieldInfo poolField = typeof(EchoLightFlash).GetField("pool", BindingFlags.Static | BindingFlags.NonPublic);
                Array pool = poolField?.GetValue(null) as Array;
                if (pool == null) return 0;
                int active = 0;
                foreach (object flash in pool)
                {
                    if (flash == null) continue;
                    FieldInfo activeField = flash.GetType().GetField("active", BindingFlags.Instance | BindingFlags.Public);
                    if (activeField != null && (bool)activeField.GetValue(flash)) active++;
                }
                return active;
            }
            catch { return -1; }
        }

        public static int Top4SelectionCount()
        {
            try
            {
                FieldInfo field = typeof(EchoLightFlash).GetField("selected", BindingFlags.Static | BindingFlags.NonPublic);
                int[] selected = field?.GetValue(null) as int[];
                if (selected == null) return -1;
                int count = 0;
                for (int i = 0; i < selected.Length; i++) if (selected[i] >= 0) count++;
                return count;
            }
            catch { return -1; }
        }

        public static string Top4SelectionSignature()
        {
            try
            {
                FieldInfo field = typeof(EchoLightFlash).GetField("selected", BindingFlags.Static | BindingFlags.NonPublic);
                int[] selected = field?.GetValue(null) as int[];
                return selected == null ? "NA" : string.Join(",", selected);
            }
            catch { return "NA"; }
        }

        static bool FrameTimingAvailable()
        {
            try { return FrameTimingManager.IsFeatureEnabled(); }
            catch { return false; }
        }

        static void RequestFrameTiming()
        {
            try { FrameTimingManager.CaptureFrameTimings(); }
            catch { frameTimingEnabled = false; }
        }

        static void SampleFrameTiming()
        {
            try
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, frameTimingBuffer) == 0) return;
                FrameTiming timing = frameTimingBuffer[0];
                if (timing.cpuFrameTime > 0)
                {
                    cpuTimingSum += timing.cpuFrameTime;
                    cpuTimingSamples++;
                }
                if (timing.gpuFrameTime > 0)
                {
                    gpuTimingSum += timing.gpuFrameTime;
                    gpuTimingSamples++;
                }
            }
            catch { frameTimingEnabled = false; }
        }

        static string TimingValue(long timingSamples, double timingSum, FrameCounter fallback)
        {
            if (timingSamples > 0 && timingSum > 0)
            {
                double ms = timingSum / timingSamples;
                if (IsFinite(ms) && ms > 0) return ms.ToString("F3", CultureInfo.InvariantCulture);
            }
            if (fallback.Samples > 0)
            {
                double ms = fallback.AverageMs;
                if (IsFinite(ms) && ms > 0) return ms.ToString("F3", CultureInfo.InvariantCulture);
            }
            return "NA";
        }

        static void DisposeCounters()
        {
            cpuCounter.Dispose();
            gpuCounter.Dispose();
            setPassCounter.Dispose();
            batchesCounter.Dispose();
            trianglesCounter.Dispose();
            gcAllocCounter.Dispose();
        }

        static long MeasureTextureMemoryBytes()
        {
            try
            {
                long total = 0;
                foreach (Texture texture in Resources.FindObjectsOfTypeAll<Texture>())
                    if (texture) total += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture);
                return total;
            }
            catch { return -1L; }
        }

        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        static float Sanitize(float value) => IsFinite(value) ? value : 0f;

        static float Average(List<float> samples)
        {
            if (samples.Count == 0) return 0f;
            double total = 0;
            for (int i = 0; i < samples.Count; i++) total += samples[i];
            return (float)(total / samples.Count);
        }

        static float Percentile(float[] sorted, float percentile)
        {
            if (sorted.Length == 0) return 0f;
            int index = Mathf.Clamp(Mathf.CeilToInt(sorted.Length * percentile) - 1, 0, sorted.Length - 1);
            return sorted[index];
        }
    }
}
