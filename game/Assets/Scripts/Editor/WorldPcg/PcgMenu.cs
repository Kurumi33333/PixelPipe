using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Editor menu entries for the Reference-Guided Hierarchical PCG pipeline (V0.1-V0.3).</summary>
    public static class PcgMenu
    {


        [MenuItem("Echo/Assets/1. Scan Asset Catalog (V0.1)")]
        public static void ScanAssetCatalog()
        {
            PcgAssetScanner.ScanAndSave();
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
