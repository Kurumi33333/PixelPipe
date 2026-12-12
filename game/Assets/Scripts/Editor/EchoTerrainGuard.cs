using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Editor-only terrain guard: when Valley.unity is baked (isBakedGrandValley), preserves
    /// Assets/Valley/Baked/ValleyTerrain_Grand630.asset and its baked TerrainLayers; only restores legacy
    /// 9-layer ValleyTerrain.asset when working in an unbaked legacy scene.</summary>
    [InitializeOnLoad]
    public static class EchoTerrainGuard
    {
        const string LegacyAsset = "Assets/Valley/ValleyTerrain.asset";
        const string BakedAsset = "Assets/Valley/Baked/ValleyTerrain_Grand630.asset";
        static readonly string[] Names = { "grass", "moss", "dirt", "cobble", "soil", "rock", "snow", "bank", "wheat" };

        static EchoTerrainGuard()
        {
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredEditMode) Restore(); };
            EditorApplication.delayCall += Restore;
        }

        [MenuItem("Echo/Legacy/Debug/Restore Terrain Layers")]
        public static void Restore()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked())
            {
                var bakedData = AssetDatabase.LoadAssetAtPath<TerrainData>(BakedAsset);
                if (bakedData)
                {
                    foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                    {
                        if (t && t.gameObject.scene.name == "Valley" && t.terrainData != bakedData)
                            t.terrainData = bakedData;
                    }
                }
                return;
            }

            var d = AssetDatabase.LoadAssetAtPath<TerrainData>(LegacyAsset);
            if (!d) return;
            var ls = new TerrainLayer[Names.Length];
            for (int i = 0; i < Names.Length; i++)
            {
                ls[i] = AssetDatabase.LoadAssetAtPath<TerrainLayer>($"Assets/Valley/Textures/{Names[i]}.terrainlayer");
                if (!ls[i]) return;
            }
            var cur = d.terrainLayers;
            bool same = cur.Length == ls.Length;
            for (int i = 0; same && i < ls.Length; i++) same = cur[i] == ls[i];
            if (same) return;
            d.terrainLayers = ls;
            EditorUtility.SetDirty(d);
            AssetDatabase.SaveAssetIfDirty(d);
        }
    }
}
