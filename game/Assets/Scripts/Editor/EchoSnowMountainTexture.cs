using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Gives steep terrain non-directional rock layers. Snowy slopes keep a separate, quieter variant;
    /// the baked splat weights are split once, so this is repeatable and survives every WYSIWYG rebake.</summary>
    public static class EchoSnowMountainTexture
    {
        const string LayerAsset = "Assets/Valley/Baked/TerrainLayers/SnowRock.terrainlayer";

        public static void BakeInEditor(Terrain terrain)
        {
            if (!terrain || !terrain.terrainData) return;
            var data = terrain.terrainData;
            var layers = data.terrainLayers;
            int rock = FindLayer(layers, "rock");
            int snow = FindLayer(layers, "snow");
            if (rock < 0 || snow < 0)
            {
                Debug.LogWarning("[SNOW] Snow-rock split skipped: base rock/snow layer not found.");
                return;
            }

            ConfigureOrdinaryRock(layers[rock]);
            int snowRock = FindSnowRock(layers);
            var layer = snowRock >= 0 ? layers[snowRock] : AssetDatabase.LoadAssetAtPath<TerrainLayer>(LayerAsset);
            if (!layer)
            {
                layer = Object.Instantiate(layers[rock]);
                layer.name = "SnowRock";
                Configure(layer);
                AssetDatabase.CreateAsset(layer, LayerAsset);
            }
            else
            {
                Configure(layer);
                EditorUtility.SetDirty(layer);
            }

            int migrated = 0;
            int previousSnowRock = snowRock;
            if (snowRock < 0) snowRock = layers.Length;
            if (previousSnowRock < 0)
            {
                var expandedLayers = new TerrainLayer[layers.Length + 1];
                for (int i = 0; i < layers.Length; i++) expandedLayers[i] = layers[i];
                expandedLayers[snowRock] = layer;
                data.terrainLayers = expandedLayers;
            }
            else
            {
                layers[snowRock] = layer;
                data.terrainLayers = layers;
            }

            int h = data.alphamapHeight, w = data.alphamapWidth;
            var oldWeights = data.GetAlphamaps(0, 0, w, h);
            var result = previousSnowRock < 0 ? new float[h, w, layers.Length + 1] : oldWeights;
            for (int y = 0; y < h; y++)
            {
                float worldZ = terrain.transform.position.z + data.size.z * y / (h - 1f);
                // Snow begins at Z~244; include its continuous southern rock face down to the terrace foot.
                float northFace = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(198f, 244f, worldZ));
                for (int x = 0; x < w; x++)
                {
                    if (previousSnowRock < 0)
                        for (int i = 0; i < layers.Length; i++) result[y, x, i] = oldWeights[y, x, i];
                    float allRock = oldWeights[y, x, rock] + (previousSnowRock >= 0 ? oldWeights[y, x, previousSnowRock] : 0f);
                    float snowCover = Mathf.Max(Mathf.Clamp01(oldWeights[y, x, snow]), northFace);
                    float snowyRock = allRock * snowCover;
                    result[y, x, rock] = allRock - snowyRock;
                    result[y, x, snowRock] = snowyRock;
                    if (snowyRock > 0.0001f) migrated++;
                }
            }
            data.SetAlphamaps(0, 0, result);

            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(terrain);
            Debug.Log($"[MOUNTAIN] Rock layers relaxed: ordinary=mountain_rock_d 32x38m, snow=snow_rock_d 23x29m; snowRockIndex={snowRock}, migrated={migrated} splat cells.");
        }

        static int FindLayer(TerrainLayer[] layers, string name)
        {
            for (int i = 0; i < layers.Length; i++)
                if (layers[i] && layers[i].name.Equals(name, System.StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        static int FindSnowRock(TerrainLayer[] layers)
        {
            for (int i = 0; i < layers.Length; i++)
                if (layers[i] && (layers[i].name.Equals("snow_rock", System.StringComparison.OrdinalIgnoreCase) ||
                                  layers[i].name.Equals("SnowRock", System.StringComparison.OrdinalIgnoreCase))) return i;
            return -1;
        }

        static void ConfigureOrdinaryRock(TerrainLayer layer)
        {
            var diffuse = Resources.Load<Texture2D>("EchoGround/mountain_rock_d");
            var normal = Resources.Load<Texture2D>("EchoGround/boulder_n");
            if (diffuse) { EchoGroundTiles.Smooth(diffuse); layer.diffuseTexture = diffuse; }
            if (normal) { EchoGroundTiles.Smooth(normal); layer.normalMapTexture = normal; }
            layer.normalScale = 0.16f;
            layer.tileSize = new Vector2(32f, 38f);
            layer.tileOffset = new Vector2(3.1f, 7.9f);
            layer.smoothness = 0f;
            layer.metallic = 0f;
            EditorUtility.SetDirty(layer);
        }

        static void Configure(TerrainLayer layer)
        {
            layer.name = "SnowRock";
            var diffuse = Resources.Load<Texture2D>("EchoGround/snow_rock_d");
            var normal = Resources.Load<Texture2D>("EchoGround/boulder_n");
            if (diffuse) { EchoGroundTiles.Smooth(diffuse); layer.diffuseTexture = diffuse; }
            if (normal) { EchoGroundTiles.Smooth(normal); layer.normalMapTexture = normal; }
            layer.normalScale = 0.55f;
            layer.tileSize = new Vector2(23f, 29f);
            layer.tileOffset = new Vector2(7.3f, 11.7f);
            layer.smoothness = 0f;
            layer.metallic = 0f;
        }
    }
}
