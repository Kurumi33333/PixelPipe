using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Production player and shared GridRoom asset utilities.</summary>
    public static class EchoBuilder
    {
        public const string PlayerId = EchoLife.CharacterId;
        public const string BootPath = "Assets/Valley/Boot.unity";
        internal static string[] ProductionScenes => new[] { BootPath, WorldPcg.GridRoomBuilder.Room01ScenePath };

        internal static T SaveOrReplaceAsset<T>(T value, string path) where T : Object
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (!existing)
            {
                AssetDatabase.CreateAsset(value, path);
                return value;
            }
            if (existing.GetType() != value.GetType())
                throw new System.InvalidOperationException($"Unexpected asset type at {path}");
            if (existing == value) return value;
            EditorUtility.CopySerialized(value, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(value);
            return (T)existing;
        }

        /// <summary>The standing height in pixels: the tallest idle sheet. Every clip is drawn at this one scale (§514).</summary>
        public static float StandingPx(EchoKeepHeight kh)
        {
            float m = 0; for (int i = 0; i < kh.clips.Length; i++) if (kh.clips[i] && kh.clips[i].name.StartsWith("idle_") && kh.heightPx[i] > m) m = kh.heightPx[i];
            return m;
        }
        /// <summary>Re-bake every EchoKeepHeight in the open scene from the current PNGs (the saved scene holds serialized copies).</summary>
        [MenuItem("Echo/Legacy/Rebake character heights")]
        public static void RebakeHeights()
        {
            int n = 0;
            foreach (var kh in Object.FindObjectsByType<EchoKeepHeight>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (kh.clips == null) continue;
                kh.heightPx = kh.clips.Select(t => t ? OpaqueHeight(AssetDatabase.GetAssetPath(t)) : 0f).ToArray(); kh.refPx = StandingPx(kh);
                EditorUtility.SetDirty(kh); n++;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
            Debug.Log($"Rebaked {n} EchoKeepHeight");
        }
        /// <summary>Opaque pixel rows of a clip sheet (all frames in one row): the drawn character's height in pixels.</summary>
        static float OpaqueHeight(string png)
        {
            var t = new Texture2D(2, 2); if (!t.LoadImage(File.ReadAllBytes(png))) return 0;
            var px = t.GetPixels32(); int top = -1, bot = -1;
            for (int y = 0; y < t.height; y++) for (int x = 0; x < t.width; x++) if (px[y * t.width + x].a > 127) { if (bot < 0) bot = y; top = y; break; }
            Object.DestroyImmediate(t); return top < 0 ? 0 : top - bot + 1;
        }

        public static void BuildPlayer()
        {
            var report = EchoArchitectureGuard.ValidateProductionScenes();
            if (!report.StartsWith("PASS")) throw new System.InvalidOperationException(report);
            var args = System.Environment.GetCommandLineArgs();
            var i = System.Array.IndexOf(args, "-out");
            var exe = i >= 0 ? args[i + 1] : "Build/Echo.exe";
            PlayerSettings.defaultScreenWidth = 1920; PlayerSettings.defaultScreenHeight = 1080; PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow; PlayerSettings.resizableWindow = true;
            // Direct3D 12 on this laptop (RTX 4070, hybrid) showed ~150 ms stalls every 10-20 s even on an idle scene and ~20% lower frame rate; Direct3D 11 does not (handbook §285).
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
            var rep = BuildPipeline.BuildPlayer(ProductionScenes, exe, BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("[Echo] player build " + rep.summary.result);
            if (rep.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new System.InvalidOperationException("Player build failed: " + rep.summary.result);
        }
    }
}
