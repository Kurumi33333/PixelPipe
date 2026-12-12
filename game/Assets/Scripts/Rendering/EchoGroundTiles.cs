using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Puts the painted ground tiles on the terrain (handbook §465, scripts/paint_ground_tiles.py): each comes with a normal map and smooth filtering,
    /// where the old tiles were soft, flat and point sampled. Layers keep their order and weights, so nothing that reads the splat maps changes. The cliff
    /// layer keeps its rock photo and gets its normal map back. `-nogroundtiles` keeps the old ones.</summary>
    public class EchoGroundTiles : MonoBehaviour
    {
        public static void Boot()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nogroundtiles") >= 0) return;
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked())
            {
                EchoWorldState.NotifyGroundTilesUpdated();
                return;
            }
            new GameObject("EchoGroundTiles").AddComponent<EchoGroundTiles>();
        }

        IEnumerator Start()
        {
            // EchoPaintedGround instantiates the terrain data and appends its layers: wait for it, so this is not overwritten
            float wait = 0f;
            while (wait < 6f)
            {
                var active = Terrain.activeTerrain;
                if (active && active.terrainData && active.terrainData.terrainLayers.Length > 9) break;
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
            foreach (var terrain in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                var data = terrain.terrainData;
                if (!data) continue;
                var layers = data.terrainLayers;
                for (int i = 0; i < layers.Length; i++)
                {
                    var old = layers[i];
                    if (!old || !old.diffuseTexture) continue;
                    var clone = Instantiate(old);
                    clone.name = old.name;
                    Apply(clone, old.diffuseTexture.name);
                    layers[i] = clone;
                }
                data.terrainLayers = layers;
                if (terrain.materialTemplate) terrain.materialTemplate.EnableKeyword("_NORMALMAP");
            }
            EchoWorldState.NotifyGroundTilesUpdated();
            Destroy(gameObject);
        }

        public static void ApplyToLayer(TerrainLayer layer, string tile) => Apply(layer, tile);

        static void Apply(TerrainLayer layer, string tile)
        {
            switch (tile)
            {
                case "grass": Tile(layer, "grass", 7.2f, 0.90f); break;
                case "moss": Tile(layer, "moss", 8.0f, 0.95f); break;
                case "dirt": Tile(layer, "dirt", 7.0f, 0.85f); break;
                case "soil": Tile(layer, "soil", 6.5f, 0.95f); break;
                case "cobble": Tile(layer, "cobble", 6.2f, 0.65f); break;
                case "bank": Tile(layer, "bank", 5.0f, 0.95f); break;
                case "rock_face_01_diff_1k":
                    Smooth(layer.diffuseTexture);
                    var n = Resources.Load<Texture2D>("EchoGround/rock_n");
                    if (n) { Smooth(n); layer.normalMapTexture = n; layer.normalScale = 1.35f; }
                    break;
            }
        }

        static void Tile(TerrainLayer layer, string name, float metres, float strength, float stretchZ = 1f)
        {
            var d = Resources.Load<Texture2D>("EchoGround/" + name + "_d");
            var n = Resources.Load<Texture2D>("EchoGround/" + name + "_n");
            if (!d) return;
            Smooth(d);
            if (n) Smooth(n);
            layer.diffuseTexture = d;
            layer.normalMapTexture = n;
            layer.normalScale = strength;
            layer.tileSize = new Vector2(metres, metres * stretchZ);
            layer.smoothness = 0f;
            layer.metallic = 0f;
        }

        public static void Smooth(Texture t)
        {
            if (!t) return;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 8;
        }
    }
}
