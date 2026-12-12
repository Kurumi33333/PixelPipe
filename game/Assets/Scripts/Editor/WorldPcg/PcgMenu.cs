using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Editor menu entries for the Reference-Guided Hierarchical PCG pipeline (V0.1-V0.3).</summary>
    public static class PcgMenu
    {
        static PcgBuildOutput lastBuild;

        [MenuItem("Echo/Assets/1. Scan Asset Catalog (V0.1)")]
        public static void ScanAssetCatalog()
        {
            PcgAssetScanner.ScanAndSave();
        }

        [MenuItem("Echo/Build/2. Generate Sample Sandbox Scene (V0.2-V0.3)")]
        public static void GenerateSampleSandboxScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[WorldPcg] Exit Play Mode before generating sandbox scene.");
                return;
            }

            var catalog = PcgAssetCatalog.LoadOrNull() ?? PcgAssetScanner.ScanAndSave();
            var plan = PcgScenePlan.LoadOrCreateSample();
            lastBuild = PcgSceneBuilder.BuildSandboxScene(plan, catalog);
            PcgValidator.Validate(lastBuild);
        }

        [MenuItem("Echo/Diagnostics/3. Validate Active PCG Scene")]
        public static void ValidateActiveScene()
        {
            PcgValidator.Validate(lastBuild);
        }

        [MenuItem("Echo/Build/4. Generate Room 01 Homestead (GridRoom)")]
        public static void GenerateRoom01Homestead()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[GridRoom] Exit Play Mode before generating Room 01.");
                return;
            }
            GridRoomBuilder.BuildRoom01();
        }
    }
}
