using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>Start-up display policy and the player-facing graphics settings (handbook §285, §291).
    /// A 1280x720 window (never full screen); frame-rate cap, vsync, render scale, shadows, MSAA and the fps overlay are
    /// remembered in PlayerPrefs and applied at start. Explicit `-screen-width` / `-perf` on the command line (the screenshot
    /// and perf runs) win and keep their own settings; `-fpscap N` forces a cap for one run (0 = uncapped) without saving it.</summary>
    public static class EchoDisplay
    {
        /// <summary>0 = uncapped. 60 is the default; 24 / 30 save power, 90+ are for high-refresh monitors.</summary>
        public static readonly int[] FpsChoices = { 24, 30, 60, 90, 120, 144, 0 };
        public static readonly float[] ScaleChoices = { 1.5f, 1f, 0.85f, 0.7f, 0.5f };   // §462: default 100% at the screen's own resolution; 150% stays selectable for spare GPU
        public static readonly string[] ShadowNames = { "远", "中", "近", "关" };
        static readonly float[] ShadowFactor = { 1f, 0.5f, 0.25f, 0f };
        public static readonly int[] MsaaChoices = { 1, 2, 4 };

        const string KFps = "echo.fpsCap", KVsync = "echo.vsync", KScale = "echo.renderScale", KShadow = "echo.shadow", KMsaa = "echo.msaa", KShow = "echo.showFps";
        static bool forced;
        static int cliCap = -1;
        static float baseShadowDistance = -1;

        public static int FpsCap { get { int v = cliCap >= 0 ? cliCap : PlayerPrefs.GetInt(KFps, 60); return Array.IndexOf(FpsChoices, v) >= 0 ? v : 60; } }
        public static bool Vsync => PlayerPrefs.GetInt(KVsync, 0) == 1;
        public static int ScaleIndex => Mathf.Clamp(PlayerPrefs.GetInt(KScale, 1), 0, ScaleChoices.Length - 1);
        public static int ShadowIndex => Mathf.Clamp(PlayerPrefs.GetInt(KShadow, 0), 0, ShadowNames.Length - 1);
        public static int MsaaIndex { get { int v = PlayerPrefs.GetInt(KMsaa, -1); return v >= 0 ? Mathf.Clamp(v, 0, MsaaChoices.Length - 1) : Array.IndexOf(MsaaChoices, Mathf.Max(1, Pipeline ? Pipeline.msaaSampleCount : 1)) is var i && i >= 0 ? i : 0; } }
        public static bool ShowFps => PlayerPrefs.GetInt(KShow, 1) == 1;

        static UniversalRenderPipelineAsset Pipeline => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

        public static string FpsName(int fps) => fps == 0 ? "不限" : fps + " 帧";

        public static void SetFpsCap(int fps) { if (Array.IndexOf(FpsChoices, fps) < 0) fps = 60; PlayerPrefs.SetInt(KFps, fps); cliCap = -1; Commit(); }
        public static void SetVsync(bool on) { PlayerPrefs.SetInt(KVsync, on ? 1 : 0); Commit(); }
        public static void SetScale(int i) { PlayerPrefs.SetInt(KScale, Mathf.Clamp(i, 0, ScaleChoices.Length - 1)); Commit(); }
        public static void SetShadow(int i) { PlayerPrefs.SetInt(KShadow, Mathf.Clamp(i, 0, ShadowNames.Length - 1)); Commit(); }
        public static void SetMsaa(int i) { PlayerPrefs.SetInt(KMsaa, Mathf.Clamp(i, 0, MsaaChoices.Length - 1)); Commit(); }
        public static void SetShowFps(bool on) { PlayerPrefs.SetInt(KShow, on ? 1 : 0); PlayerPrefs.Save(); }

        static void Commit() { PlayerPrefs.Save(); Apply(); EchoFrameStats.Reset(); }

        public static string Sig => $"{FpsCap}{Vsync}{ScaleIndex}{ShadowIndex}{MsaaIndex}{ShowFps}";

        /// <summary>vsync on: the display decides (the cap is ignored by Unity on desktop). vsync off: Application.targetFrameRate is
        /// the limiter (-1 = uncapped). Unity's docs prefer vsync for smooth pacing on desktop, but a software cap allows 24 / 30 / 90.</summary>
        public static void Enforce()
        {
            int want = FpsCap == 0 ? -1 : FpsCap, vs = Vsync ? 1 : 0;
            if (Application.targetFrameRate != want || QualitySettings.vSyncCount != vs) { QualitySettings.vSyncCount = vs; Application.targetFrameRate = want; }
        }

        static void Apply()
        {
            QualitySettings.vSyncCount = Vsync ? 1 : 0;
            Application.targetFrameRate = FpsCap == 0 ? -1 : FpsCap;
            var rp = Pipeline;
            if (!rp || Application.isEditor) return;   // the editor would write the change into the shared URP asset
            if (baseShadowDistance < 0) baseShadowDistance = rp.shadowDistance;
            rp.renderScale = ScaleChoices[ScaleIndex];
            rp.shadowDistance = baseShadowDistance * ShadowFactor[ShadowIndex];
            rp.msaaSampleCount = MsaaChoices[MsaaIndex];
        }

        static bool initialized;
        public static void Init()
        {
            if (initialized) return;
            initialized = true;
            var args = Environment.GetCommandLineArgs();
            forced = Array.IndexOf(args, "-screen-width") >= 0 || Array.IndexOf(args, "-perf") >= 0;   // only keeps the window size of capture runs
            int ci = Array.IndexOf(args, "-fpscap");
            if (ci >= 0 && ci + 1 < args.Length && int.TryParse(args[ci + 1], out int c)) { cliCap = c; forced = false; }
            if (!forced) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);   // §462: a 720p window left the 3D with too few pixels
            Apply();   // the cap holds in every run, capture and perf runs included; only `-fpscap 0` lifts it
            var g = new GameObject("EchoDisplayGuard") { hideFlags = HideFlags.HideAndDontSave }; UnityEngine.Object.DontDestroyOnLoad(g); g.AddComponent<EchoDisplayGuard>();
            if (Array.IndexOf(args, "-fpsprobe") >= 0) new GameObject("EchoFpsProbe").AddComponent<EchoFpsProbeRun>();
        }
    }

    /// <summary>Test and capture scripts set targetFrameRate / vSync themselves (uncapped, 120, ...): this re-applies the player's cap
    /// every frame so nothing can silently lift it.</summary>
    sealed class EchoDisplayGuard : MonoBehaviour
    {
        void LateUpdate() => EchoDisplay.Enforce();
    }

    /// <summary>Rolling frame-time statistics, the same numbers a benchmark reports: average fps, 1 % / 0.1 % low, worst frame,
    /// plus CPU / GPU frame cost from FrameTimingManager when the player has frame timing stats on.</summary>
    public static class EchoFrameStats
    {
        const int N = 600;
        static readonly float[] dt = new float[N];
        static readonly float[] tmp = new float[N];
        static int head, count, lastFrame = -1;
        static readonly FrameTiming[] ft = new FrameTiming[1];

        public static float Fps, Avg, Low1, Low01, WorstMs, CpuMs = -1, GpuMs = -1;

        /// <summary>Call once per frame (EchoHud.Update). Cheap: a ring write; the percentile sort runs 4 times a second.</summary>
        public static void Tick()
        {
            if (lastFrame == Time.frameCount) return; lastFrame = Time.frameCount;
            float d = Time.unscaledDeltaTime; if (d <= 0) return;
            dt[head] = d; head = (head + 1) % N; count = Mathf.Min(count + 1, N); Fps = 1f / d;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, ft) > 0) { CpuMs = (float)ft[0].cpuFrameTime; GpuMs = (float)ft[0].gpuFrameTime; if (GpuMs <= 0) GpuMs = -1; }
            if (Time.frameCount % 15 == 0) Recompute();
        }

        public static void Reset() { head = count = 0; }

        /// <summary>The newest dst.Length frame times in seconds, oldest first (0 where there is no sample yet).</summary>
        public static void Recent(float[] dst) { for (int i = 0; i < dst.Length; i++) { int k = count - dst.Length + i; dst[i] = k < 0 ? 0 : dt[(head - count + k + N * 2) % N]; } }

        static void Recompute()
        {
            if (count < 10) return;
            double sum = 0; float worst = 0;
            for (int i = 0; i < count; i++) { tmp[i] = dt[i]; sum += dt[i]; if (dt[i] > worst) worst = dt[i]; }
            Avg = (float)(count / sum); WorstMs = worst * 1000f;
            Array.Sort(tmp, 0, count);                       // ascending: slowest frames are at the end
            Low1 = 1f / MeanOfTop(Mathf.Max(1, count / 100)); Low01 = 1f / MeanOfTop(Mathf.Max(1, count / 1000));
        }

        static float MeanOfTop(int k) { double s = 0; for (int i = 0; i < k; i++) s += tmp[count - 1 - i]; return (float)(s / k); }
    }

    /// <summary>`Echo.exe -fpsprobe [-fpscap N]`: waits 12 s (loading), measures 8 s, logs the stats to the player log and quits.</summary>
    sealed class EchoFpsProbeRun : MonoBehaviour
    {
        float t0; bool measuring;
        void Update()
        {
            EchoFrameStats.Tick();
            if (!measuring && Time.realtimeSinceStartup > 12f) { measuring = true; t0 = Time.realtimeSinceStartup; EchoFrameStats.Reset(); }
            if (measuring && Time.realtimeSinceStartup - t0 > 8f)
            {
                Debug.Log($"[FPSPROBE] cap={EchoDisplay.FpsCap} vsyncCount={QualitySettings.vSyncCount} target={Application.targetFrameRate} avg={EchoFrameStats.Avg:F1} low1={EchoFrameStats.Low1:F1} low01={EchoFrameStats.Low01:F1} worstMs={EchoFrameStats.WorstMs:F1} cpuMs={EchoFrameStats.CpuMs:F2} gpuMs={EchoFrameStats.GpuMs:F2} res={Screen.width}x{Screen.height}");
                Application.Quit();
            }
        }
    }
}
