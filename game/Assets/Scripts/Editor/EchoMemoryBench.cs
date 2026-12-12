using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

namespace EchoDemo.Editor
{
    /// <summary>Automated enterprise memory and frame-time benchmark suite for PixelPipe / Echo.
    /// Captures native Profiler allocations, managed heap usage, live Mesh/Texture/Material/Audio asset census,
    /// and EchoPerfProbe frame-time / GC-alloc / batch metrics across Edit Mode, Play Mode Valley, Battle, and Post-Play.</summary>
    [InitializeOnLoad]
    public static class EchoMemoryBench
    {
        const string PrefActive = "EchoMemoryBench.Active";
        const string PrefTag = "EchoMemoryBench.Tag";
        const string PrefPhase = "EchoMemoryBench.Phase";
        const string PrefPhaseStart = "EchoMemoryBench.PhaseStart";
        const string PrefReportPath = "EchoMemoryBench.ReportPath";
        const string PrefSampling = "EchoMemoryBench.Sampling";
        const string PrefSampleFrames = "EchoMemoryBench.SampleFrames";

        enum BenchPhase
        {
            Idle = 0,
            EnterPlayWait = 1,
            ValleySettle = 2,
            ValleySample = 3,
            BattleEnterWait = 4,
            BattleSample = 5,
            BattleExitWait = 6,
            PostBattleWait = 7,
            ExitPlayWait = 8,
            PostPlaySettle = 9
        }

        [Serializable]
        public sealed class CategoryEntry
        {
            public string category;
            public int count;
            public float megabytes;
        }

        [Serializable]
        public sealed class MeshEntry
        {
            public string name;
            public string assetPath;
            public int vertices;
            public bool readable;
            public float megabytes;
        }

        [Serializable]
        public sealed class TextureEntry
        {
            public string name;
            public string assetPath;
            public string type;
            public int width;
            public int height;
            public string format;
            public int mipmaps;
            public bool readable;
            public float megabytes;
        }

        [Serializable]
        public sealed class PerfSummary
        {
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
            public int gcCollections0;
            public int gcCollections1;
            public int gcCollections2;
        }

        [Serializable]
        public sealed class Snapshot
        {
            public string stage;
            public string timestampUtc;
            public bool isPlaying;
            public float totalAllocatedMB;
            public float totalReservedMB;
            public float gfxDriverMB;
            public float monoHeapMB;
            public float monoUsedBeforeCollectMB;
            public float monoUsedAfterCollectMB;
            public int meshCount;
            public float meshTotalMB;
            public int readableMeshCount;
            public float readableMeshMB;
            public int rudyHouseCloneCount;
            public float rudyHouseTotalMB;
            public int textureCount;
            public float textureTotalMB;
            public int renderTextureCount;
            public float renderTextureTotalMB;
            public int materialCount;
            public float materialTotalMB;
            public int audioClipCount;
            public float audioClipTotalMB;
            public int gameObjectCount;
            public int grassPreviewObjects;
            public int treePreviewObjects;
            public int grassComponentContainers;
            public PerfSummary perf = new PerfSummary();
            public List<CategoryEntry> textureCategories = new List<CategoryEntry>();
            public List<MeshEntry> topMeshes = new List<MeshEntry>();
            public List<TextureEntry> topTextures = new List<TextureEntry>();
        }

        [Serializable]
        public sealed class SuiteReport
        {
            public string tag;
            public string startedUtc;
            public string completedUtc;
            public string unityVersion;
            public string device;
            public string gpu;
            public List<Snapshot> snapshots = new List<Snapshot>();
        }

        static double lastStepTime;

        static EchoMemoryBench()
        {
            EditorApplication.update += Tick;
        }

        [MenuItem("Echo/Diagnostics/Capture Quick Memory Census")]
        public static void MenuQuickCensus()
        {
            var snap = CaptureSnapshot("QuickCensus", forceGc: false);
            Debug.Log(FormatSnapshotLog(snap));
        }

        [MenuItem("Echo/Diagnostics/Run Before Baseline Suite")]
        public static void MenuRunBefore() => StartSuite("before");

        [MenuItem("Echo/Diagnostics/Run After Optimization Suite")]
        public static void MenuRunAfter() => StartSuite("after");

        public static void StartSuite(string tag)
        {
            string perfDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../local/perf"));
            Directory.CreateDirectory(perfDir);
            string reportPath = Path.Combine(perfDir, $"memory_{tag}.json");

            var report = new SuiteReport
            {
                tag = tag,
                startedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                device = SystemInfo.processorType,
                gpu = SystemInfo.graphicsDeviceName
            };

            if (EditorApplication.isPlaying)
                EditorApplication.isPlaying = false;

            SaveReport(reportPath, report);
            SessionState.SetString(PrefTag, tag);
            SessionState.SetString(PrefReportPath, reportPath);
            SessionState.SetBool(PrefSampling, false);
            SessionState.SetInt(PrefSampleFrames, 0);
            SessionState.SetBool(PrefActive, true);
            SessionState.SetInt(PrefPhase, (int)BenchPhase.EnterPlayWait);
            SessionState.SetFloat(PrefPhaseStart, (float)EditorApplication.timeSinceStartup);
            lastStepTime = EditorApplication.timeSinceStartup;

            if (!EditorApplication.isPlaying)
            {
                EditorUtility.UnloadUnusedAssetsImmediate(true);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var editSnap = CaptureSnapshot("EditMode_PrePlay", forceGc: true);
                AppendSnapshot(reportPath, editSnap);
                Debug.Log("[MemoryBench] Starting suite tag=" + tag + "\n" + FormatSnapshotLog(editSnap));
                EditorApplication.isPlaying = true;
            }
        }

        static void Tick()
        {
            if (!SessionState.GetBool(PrefActive, false)) return;

            var phase = (BenchPhase)SessionState.GetInt(PrefPhase, 0);
            if (phase == BenchPhase.Idle)
            {
                SessionState.SetBool(PrefActive, false);
                return;
            }

            if (EditorApplication.isPlaying)
            {
                Application.runInBackground = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                EditorApplication.QueuePlayerLoopUpdate();
            }

            float phaseStart = SessionState.GetFloat(PrefPhaseStart, 0f);
            float now = (float)EditorApplication.timeSinceStartup;
            float elapsed = now - phaseStart;
            string reportPath = SessionState.GetString(PrefReportPath, string.Empty);

            switch (phase)
            {
                case BenchPhase.EnterPlayWait:
                {
                    if (!EditorApplication.isPlaying)
                    {
                        if (elapsed > 25f) Abort("Timed out waiting for Play Mode entry.");
                        return;
                    }
                    TransitionTo(BenchPhase.ValleySettle);
                    break;
                }
                case BenchPhase.ValleySettle:
                {
                    if (!EditorApplication.isPlaying) { Abort("Left Play Mode unexpectedly."); return; }

                    if (Time.timeSinceLevelLoad > 3.0f)
                        DismissTitleIfPresent();

                    bool houseGateReady = GameObject.Find("GatePivot") != null || Time.timeSinceLevelLoad > 12f;
                    bool mobsReady = EchoMob.All.Count > 0 || Time.timeSinceLevelLoad > 12f;
                    if (Time.timeSinceLevelLoad < 4.5f || !houseGateReady || !mobsReady) return;

                    var player = UnityEngine.Object.FindFirstObjectByType<EchoPlayer>();
                    var cam = Camera.main ? Camera.main.GetComponent<EchoCamera>() : null;
                    if (player && cam)
                    {
                        Vector3 p = new Vector3(1f, 0f, -7f);
                        p.y = EchoTerrain.Height(p.x, p.z);
                        player.transform.position = p;
                        Physics.SyncTransforms();
                    }
                    EnsurePerfProbe();
                    EchoPerfProbe.Begin("Bench_Valley");
                    SessionState.SetBool(PrefSampling, true);
                    SessionState.SetInt(PrefSampleFrames, Time.frameCount);
                    TransitionTo(BenchPhase.ValleySample);
                    break;
                }
                case BenchPhase.ValleySample:
                {
                    if (!EditorApplication.isPlaying) { Abort("Left Play Mode unexpectedly."); return; }
                    int renderedFrames = Time.frameCount - SessionState.GetInt(PrefSampleFrames, Time.frameCount);
                    if (renderedFrames < 120 && elapsed < 10f) return;

                    var res = EchoPerfProbe.End();
                    SessionState.SetBool(PrefSampling, false);
                    var snap = CaptureSnapshot("PlayMode_Valley", forceGc: false);
                    snap.perf = ConvertPerf(res);
                    AppendSnapshot(reportPath, snap);
                    Debug.Log("[MemoryBench] Valley sample done:\n" + FormatSnapshotLog(snap));

                    // Trigger Turn-Based Battle on first alive hostile EchoMob
                    EchoMob hostile = FindHostileMob();
                    var battle = UnityEngine.Object.FindFirstObjectByType<EchoBattle>();
                    if (hostile != null && battle != null)
                    {
                        var cdField = typeof(EchoBattle).GetField("cooldown", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (cdField != null) cdField.SetValue(battle, 0f);
                        EchoBattle.Ambush(hostile);
                        TransitionTo(BenchPhase.BattleEnterWait);
                    }
                    else
                    {
                        Debug.LogWarning("[MemoryBench] No alive hostile EchoMob found; skipping Battle sample.");
                        EditorApplication.isPlaying = false;
                        TransitionTo(BenchPhase.ExitPlayWait);
                    }
                    break;
                }
                case BenchPhase.BattleEnterWait:
                {
                    if (!EditorApplication.isPlaying) { Abort("Left Play Mode during battle intro."); return; }
                    if (!EchoBattle.Active && elapsed < 4f) return;
                    if (!EchoBattle.Active && elapsed >= 4f)
                    {
                        Debug.LogWarning("[MemoryBench] Battle failed to activate within 4s; skipping Battle sample.");
                        EditorApplication.isPlaying = false;
                        TransitionTo(BenchPhase.ExitPlayWait);
                        return;
                    }
                    if (!IsBattleInMenu() && elapsed < 6f) return;

                    EnsurePerfProbe();
                    EchoPerfProbe.Begin("Bench_Battle");
                    SessionState.SetInt(PrefSampleFrames, Time.frameCount);
                    TransitionTo(BenchPhase.BattleSample);
                    break;
                }
                case BenchPhase.BattleSample:
                {
                    if (!EditorApplication.isPlaying) { Abort("Left Play Mode during battle sample."); return; }
                    int renderedFrames = Time.frameCount - SessionState.GetInt(PrefSampleFrames, Time.frameCount);
                    if (EchoBattle.Active && renderedFrames < 120 && elapsed < 10f) return;

                    var res = EchoPerfProbe.End();
                    var snap = CaptureSnapshot("PlayMode_Battle", forceGc: false);
                    snap.perf = ConvertPerf(res);
                    AppendSnapshot(reportPath, snap);
                    Debug.Log("[MemoryBench] Battle sample done:\n" + FormatSnapshotLog(snap));

                    TryTriggerBattleFlee();
                    TransitionTo(BenchPhase.BattleExitWait);
                    break;
                }
                case BenchPhase.BattleExitWait:
                {
                    if (!EditorApplication.isPlaying) { Abort("Left Play Mode waiting for battle exit."); return; }
                    if (EchoBattle.Active)
                    {
                        TryTriggerBattleFlee();
                        if (elapsed > 25f)
                        {
                            Debug.LogWarning("[MemoryBench] Battle did not exit within 25s; forcing Play exit.");
                            EditorApplication.isPlaying = false;
                            TransitionTo(BenchPhase.ExitPlayWait);
                        }
                        return;
                    }
                    TransitionTo(BenchPhase.PostBattleWait);
                    break;
                }
                case BenchPhase.PostBattleWait:
                {
                    if (!EditorApplication.isPlaying) { Abort("Left Play Mode after battle exit."); return; }
                    if (elapsed < 1.5f) return;

                    var snap = CaptureSnapshot("PlayMode_PostBattle", forceGc: true);
                    AppendSnapshot(reportPath, snap);
                    Debug.Log("[MemoryBench] PostBattle snapshot:\n" + FormatSnapshotLog(snap));
                    EditorApplication.isPlaying = false;
                    TransitionTo(BenchPhase.ExitPlayWait);
                    break;
                }
                case BenchPhase.ExitPlayWait:
                {
                    if (EditorApplication.isPlaying)
                    {
                        if (elapsed > 20f) Abort("Timed out waiting for Play Mode exit.");
                        return;
                    }
                    TransitionTo(BenchPhase.PostPlaySettle);
                    break;
                }
                case BenchPhase.PostPlaySettle:
                {
                    if (EditorApplication.isPlaying) return;
                    if (elapsed < 1.5f) return;

                    var snap = CaptureSnapshot("EditMode_PostPlay", forceGc: true);
                    AppendSnapshot(reportPath, snap, completed: true);
                    Debug.Log("[MemoryBench] Suite COMPLETE report=" + reportPath + "\n" + FormatSnapshotLog(snap));
                    SessionState.SetBool(PrefActive, false);
                    SessionState.SetInt(PrefPhase, (int)BenchPhase.Idle);
                    break;
                }
            }
        }

        static void TransitionTo(BenchPhase next)
        {
            SessionState.SetInt(PrefPhase, (int)next);
            SessionState.SetFloat(PrefPhaseStart, (float)EditorApplication.timeSinceStartup);
        }

        static void Abort(string reason)
        {
            Debug.LogError("[MemoryBench] Aborted: " + reason);
            SessionState.SetBool(PrefActive, false);
            SessionState.SetInt(PrefPhase, (int)BenchPhase.Idle);
        }

        static void EnsurePerfProbe()
        {
            if (!UnityEngine.Object.FindFirstObjectByType<EchoPerfProbe>())
                new GameObject("EchoPerfProbe").AddComponent<EchoPerfProbe>();
        }

        static EchoMob FindHostileMob()
        {
            foreach (var m in EchoMob.All)
            {
                if (m && m.kind != EchoMob.Kind.Critter && m.Alive)
                    return m;
            }
            return null;
        }

        static void DismissTitleIfPresent()
        {
            var title = UnityEngine.Object.FindFirstObjectByType<EchoTitle>();
            if (!title) return;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var readyField = typeof(EchoTitle).GetField("ready", flags);
            if (readyField != null && !(bool)readyField.GetValue(title)) return;
            var finish = typeof(EchoTitle).GetMethod("Finish", flags);
            finish?.Invoke(title, null);
        }

        static bool IsBattleInMenu()
        {
            var battle = UnityEngine.Object.FindFirstObjectByType<EchoBattle>();
            if (!battle || !EchoBattle.Active) return false;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var phaseField = typeof(EchoBattle).GetField("phase", flags);
            return phaseField?.GetValue(battle)?.ToString() == "Menu";
        }

        static void TryTriggerBattleFlee()
        {
            var battle = UnityEngine.Object.FindFirstObjectByType<EchoBattle>();
            if (!battle || !EchoBattle.Active) return;

            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var phaseField = typeof(EchoBattle).GetField("phase", flags);
            var choiceField = typeof(EchoBattle).GetField("choice", flags);
            var menuPhaseValue = phaseField?.GetValue(battle)?.ToString();
            if (menuPhaseValue == "Menu" && choiceField != null)
            {
                choiceField.SetValue(battle, 4);
            }
        }

        static PerfSummary ConvertPerf(EchoPerfProbe.Result r)
        {
            return new PerfSummary
            {
                frames = r.frames,
                avgMs = r.avgMs,
                p95Ms = r.p95Ms,
                p99Ms = r.p99Ms,
                worstMs = r.worstMs,
                cpuMs = r.cpuMs,
                gpuMs = r.gpuMs,
                setPassCalls = r.setPassCalls,
                batches = r.batches,
                triangles = r.triangles,
                gcAllocatedBytes = r.gcAllocatedBytes,
                gcAllocatedAverageBytes = r.gcAllocatedAverageBytes,
                gcAllocatedMaxBytes = r.gcAllocatedMaxBytes,
                gcCollections0 = r.gcCollections0,
                gcCollections1 = r.gcCollections1,
                gcCollections2 = r.gcCollections2
            };
        }

        public static Snapshot CaptureSnapshot(string stage, bool forceGc)
        {
            long monoBefore = Profiler.GetMonoUsedSizeLong();
            long monoAfter = monoBefore;
            if (forceGc)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                monoAfter = Profiler.GetMonoUsedSizeLong();
            }

            var snap = new Snapshot
            {
                stage = stage,
                timestampUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                isPlaying = EditorApplication.isPlaying,
                totalAllocatedMB = ToMB(Profiler.GetTotalAllocatedMemoryLong()),
                totalReservedMB = ToMB(Profiler.GetTotalReservedMemoryLong()),
                gfxDriverMB = ToMB(Profiler.GetAllocatedMemoryForGraphicsDriver()),
                monoHeapMB = ToMB(Profiler.GetMonoHeapSizeLong()),
                monoUsedBeforeCollectMB = ToMB(monoBefore),
                monoUsedAfterCollectMB = ToMB(monoAfter)
            };

            // Meshes
            var meshes = Resources.FindObjectsOfTypeAll<Mesh>();
            var meshEntries = new List<MeshEntry>(meshes.Length);
            long meshBytes = 0, readableBytes = 0, rudyBytes = 0;
            int meshCount = 0, readableCount = 0, rudyCount = 0;
            foreach (var m in meshes)
            {
                if (!m) continue;
                meshCount++;
                long b = Profiler.GetRuntimeMemorySizeLong(m);
                meshBytes += b;
                if (m.isReadable) { readableCount++; readableBytes += b; }
                string mn = m.name ?? string.Empty;
                if (mn.IndexOf("RudyHouse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.StartsWith("HouseHome_", StringComparison.Ordinal) ||
                    mn == "Cube.150")
                {
                    rudyCount++;
                    rudyBytes += b;
                }
                meshEntries.Add(new MeshEntry
                {
                    name = mn,
                    assetPath = AssetDatabase.GetAssetPath(m),
                    vertices = m.vertexCount,
                    readable = m.isReadable,
                    megabytes = ToMB(b)
                });
            }
            meshEntries.Sort((a, b) => b.megabytes.CompareTo(a.megabytes));
            snap.meshCount = meshCount;
            snap.meshTotalMB = ToMB(meshBytes);
            snap.readableMeshCount = readableCount;
            snap.readableMeshMB = ToMB(readableBytes);
            snap.rudyHouseCloneCount = rudyCount;
            snap.rudyHouseTotalMB = ToMB(rudyBytes);
            for (int i = 0; i < Mathf.Min(10, meshEntries.Count); i++) snap.topMeshes.Add(meshEntries[i]);

            // Textures
            var texs = Resources.FindObjectsOfTypeAll<Texture>();
            var texCats = new Dictionary<string, (int cnt, long bytes)>(StringComparer.Ordinal);
            var texEntries = new List<TextureEntry>(texs.Length);
            long texBytes = 0, rtBytes = 0;
            int texCount = 0, rtCount = 0;
            foreach (var t in texs)
            {
                if (!t) continue;
                texCount++;
                long b = Profiler.GetRuntimeMemorySizeLong(t);
                texBytes += b;
                if (t is RenderTexture) { rtCount++; rtBytes += b; }
                string p = AssetDatabase.GetAssetPath(t);
                string cat;
                if (string.IsNullOrEmpty(p))
                    cat = "<Runtime:" + t.GetType().Name + ">";
                else
                {
                    var parts = p.Split('/');
                    cat = parts.Length >= 3 ? $"{parts[0]}/{parts[1]}/{parts[2]}" : p;
                }
                texCats.TryGetValue(cat, out var cur);
                texCats[cat] = (cur.cnt + 1, cur.bytes + b);

                var t2 = t as Texture2D;
                texEntries.Add(new TextureEntry
                {
                    name = t.name,
                    assetPath = p,
                    type = t.GetType().Name,
                    width = t.width,
                    height = t.height,
                    format = t2 ? t2.format.ToString() : "-",
                    mipmaps = t.mipmapCount,
                    readable = t.isReadable,
                    megabytes = ToMB(b)
                });
            }
            texEntries.Sort((a, b) => b.megabytes.CompareTo(a.megabytes));
            var catList = new List<CategoryEntry>(texCats.Count);
            foreach (var kv in texCats)
                catList.Add(new CategoryEntry { category = kv.Key, count = kv.Value.cnt, megabytes = ToMB(kv.Value.bytes) });
            catList.Sort((a, b) => b.megabytes.CompareTo(a.megabytes));
            snap.textureCount = texCount;
            snap.textureTotalMB = ToMB(texBytes);
            snap.renderTextureCount = rtCount;
            snap.renderTextureTotalMB = ToMB(rtBytes);
            for (int i = 0; i < Mathf.Min(15, catList.Count); i++) snap.textureCategories.Add(catList[i]);
            for (int i = 0; i < Mathf.Min(12, texEntries.Count); i++) snap.topTextures.Add(texEntries[i]);

            // Materials & Audio
            var mats = Resources.FindObjectsOfTypeAll<Material>();
            long matBytes = 0;
            foreach (var m in mats) if (m) matBytes += Profiler.GetRuntimeMemorySizeLong(m);
            snap.materialCount = mats.Length;
            snap.materialTotalMB = ToMB(matBytes);

            var clips = Resources.FindObjectsOfTypeAll<AudioClip>();
            long clipBytes = 0;
            foreach (var c in clips) if (c) clipBytes += Profiler.GetRuntimeMemorySizeLong(c);
            snap.audioClipCount = clips.Length;
            snap.audioClipTotalMB = ToMB(clipBytes);

            // Scene objects & preview leftovers
            var gos = Resources.FindObjectsOfTypeAll<GameObject>();
            snap.gameObjectCount = gos.Length;
            int grassPrev = 0, treePrev = 0;
            foreach (var go in gos)
            {
                if (!go) continue;
                if (go.name == "[EchoGrass_Preview]" || go.name == "[EchoGrass_Runtime]") grassPrev++;
                else if (go.name == "[EchoHd2dTrees_Preview]" || go.name == "[EchoHd2dTrees_Runtime]") treePrev++;
            }
            snap.grassPreviewObjects = grassPrev;
            snap.treePreviewObjects = treePrev;

            return snap;
        }

        static void SaveReport(string path, SuiteReport report)
        {
            File.WriteAllText(path, JsonUtility.ToJson(report, true), Encoding.UTF8);
        }

        static void AppendSnapshot(string path, Snapshot snap, bool completed = false)
        {
            SuiteReport report = null;
            if (File.Exists(path))
            {
                try { report = JsonUtility.FromJson<SuiteReport>(File.ReadAllText(path, Encoding.UTF8)); }
                catch { report = null; }
            }
            if (report == null) report = new SuiteReport();
            report.snapshots.Add(snap);
            if (completed) report.completedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveReport(path, report);
        }

        static float ToMB(long bytes) => Mathf.Round((bytes / 1048576f) * 100f) / 100f;

        public static string FormatSnapshotLog(Snapshot s)
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "[MemoryBench] stage={0} playing={1} | TotalAlloc={2:F1}MB TotalRes={3:F1}MB Gfx={4:F1}MB MonoHeap={5:F1}MB MonoUsed={6:F1}MB (postGC={7:F1}MB)\n",
                s.stage, s.isPlaying, s.totalAllocatedMB, s.totalReservedMB, s.gfxDriverMB, s.monoHeapMB, s.monoUsedBeforeCollectMB, s.monoUsedAfterCollectMB);
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "  Meshes={0} ({1:F1}MB, readable={2}/{3:F1}MB, RudyHouse={4}/{5:F1}MB) Textures={6} ({7:F1}MB, RTs={8}/{9:F1}MB) Mats={10} ({11:F1}MB) Audio={12} ({13:F1}MB) GrassContainers={14} TreeContainers={15}\n",
                s.meshCount, s.meshTotalMB, s.readableMeshCount, s.readableMeshMB, s.rudyHouseCloneCount, s.rudyHouseTotalMB,
                s.textureCount, s.textureTotalMB, s.renderTextureCount, s.renderTextureTotalMB,
                s.materialCount, s.materialTotalMB, s.audioClipCount, s.audioClipTotalMB,
                s.grassPreviewObjects, s.treePreviewObjects);
            if (s.perf != null && s.perf.frames > 0)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture,
                    "  Perf: frames={0} avg={1:F2}ms p95={2:F2}ms worst={3:F2}ms gcAllocAvg={4}B gcCollections={5}/{6}/{7} setPass={8:F1} batches={9:F1} tris={10:F0}\n",
                    s.perf.frames, s.perf.avgMs, s.perf.p95Ms, s.perf.worstMs, s.perf.gcAllocatedAverageBytes,
                    s.perf.gcCollections0, s.perf.gcCollections1, s.perf.gcCollections2,
                    s.perf.setPassCalls, s.perf.batches, s.perf.triangles);
            }
            return sb.ToString();
        }
    }
}
