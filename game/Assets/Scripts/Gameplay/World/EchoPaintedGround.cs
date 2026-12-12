using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Swaps the hand-painted cobble tile (Resources/painted/cobble_p, made by tools/texture_paint/paint.py) into the Echo/PixelGround
    /// material's cobble layer (_L3). `-nopainted` keeps the generated one. Dirt stays as generated (the painted dirt read no better), and the
    /// cliffs keep the rock photo (the painted stone tile on the "rock" layer looked worse, v0.479).</summary>
    public static class EchoPaintedGround
    {
        public static void Boot()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nopainted") >= 0) return;
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked())
            {
                ApplyPixelGroundCobble();
                return;
            }
            new GameObject("PaintedGround").AddComponent<Runner>();
        }

        public static void ApplyPixelGroundCobble()
        {
            var tile = Resources.Load<Texture2D>("painted/cobble_p");
            if (!tile) return;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m && m.shader && m.shader.name == "Echo/PixelGround") m.SetTexture("_L3", tile);
        }

        /// <summary>Synchronously splits the dirt terrain layer into village dirt + west farm soil + north forest soil in-place on tr.terrainData.</summary>
        public static void BakeOnTerrainInPlace(Terrain tr)
        {
            ApplyPixelGroundCobble();
            if (!tr || !tr.terrainData) return;
            var data = tr.terrainData;
            var old = data.terrainLayers;
            if (old == null || old.Length >= 11) return; // already split
            var dirt = Resources.Load<Texture2D>("PaintedTiles/dirt") ?? Resources.Load<Texture2D>("PolyHaven/Road/dirt");
            var farm = Resources.Load<Texture2D>("PaintedTiles/soil") ?? Resources.Load<Texture2D>("PolyHaven/Road/dry_mud_field_001");
            var forest = Resources.Load<Texture2D>("PaintedTiles/soil") ?? Resources.Load<Texture2D>("PolyHaven/Road/dirt_floor");
            if (!dirt || !farm || !forest) return;
            int road = System.Array.FindIndex(old, l => l && l.name.ToLowerInvariant().Contains("dirt"));
            if (road < 0) return;

            var weights = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
            var layers = new TerrainLayer[old.Length + 2];
            System.Array.Copy(old, layers, old.Length);
            layers[road] = Object.Instantiate(old[road]);
            layers[road].name = old[road].name;
            layers[road].diffuseTexture = Resources.Load<Texture2D>("EchoGround/dirt_d") ?? dirt;
            layers[old.Length] = Object.Instantiate(old[road]);
            layers[old.Length].name = "soil_farm";
            layers[old.Length].diffuseTexture = farm;
            layers[old.Length + 1] = Object.Instantiate(old[road]);
            layers[old.Length + 1].name = "soil_forest";
            layers[old.Length + 1].diffuseTexture = forest;
            data.terrainLayers = layers;

            int h = data.alphamapHeight, w = data.alphamapWidth;
            var result = new float[h, w, layers.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    for (int i = 0; i < old.Length; i++) result[y, x, i] = weights[y, x, i];
                    float worldX = tr.transform.position.x + data.size.x * x / (w - 1f);
                    float worldZ = tr.transform.position.z + data.size.z * y / (h - 1f);
                    float north = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15f, 40f, worldZ));
                    float west = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-15f, -35f, worldX)) * (1f - north);
                    float amount = weights[y, x, road];
                    result[y, x, road] = amount * (1f - north - west);
                    result[y, x, old.Length] = amount * west;
                    result[y, x, old.Length + 1] = amount * north;
                }
            data.SetAlphamaps(0, 0, result);
        }

        class Runner : MonoBehaviour
        {
            IEnumerator Start()
            {
                yield return null; yield return null;
                var tile = Resources.Load<Texture2D>("painted/cobble_p"); if (!tile) { Destroy(gameObject); yield break; }
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                    if (m.shader && m.shader.name == "Echo/PixelGround") m.SetTexture("_L3", tile);
                // §420: painted tiles (Resources/PaintedTiles, generated) instead of the PolyHaven photos, which read as photographs next to pixel art
                var dirt = Resources.Load<Texture2D>("PaintedTiles/dirt") ?? Resources.Load<Texture2D>("PolyHaven/Road/dirt");
                var farm = Resources.Load<Texture2D>("PaintedTiles/soil") ?? Resources.Load<Texture2D>("PolyHaven/Road/dry_mud_field_001");
                var forest = Resources.Load<Texture2D>("PaintedTiles/soil") ?? Resources.Load<Texture2D>("PolyHaven/Road/dirt_floor");
                if (dirt && farm && forest && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nopaintdirt") < 0)
                {
                    yield return new WaitForSeconds(1f);
                    foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                    {
                        var data = Object.Instantiate(tr.terrainData);
                        tr.terrainData = data;
                        var collider = tr.GetComponent<TerrainCollider>();
                        if (collider) collider.terrainData = data;
                        var old = data.terrainLayers;
                        int road = System.Array.FindIndex(old, l => l && l.name.ToLowerInvariant().Contains("dirt"));
                        if (road < 0) continue;
                        var weights = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
                        var layers = new TerrainLayer[old.Length + 2];
                        System.Array.Copy(old, layers, old.Length);
                        layers[road] = Object.Instantiate(old[road]); layers[road].diffuseTexture = Resources.Load<Texture2D>("EchoGround/dirt_d") ?? dirt;   // §576: the AI-painted path tile (gritty, with pebbles); the old painted tile is the fallback
                        layers[old.Length] = Object.Instantiate(old[road]); layers[old.Length].diffuseTexture = farm;
                        layers[old.Length + 1] = Object.Instantiate(old[road]); layers[old.Length + 1].diffuseTexture = forest;
                        data.terrainLayers = layers;
                        int h = data.alphamapHeight, w = data.alphamapWidth;
                        var result = new float[h, w, layers.Length];
                        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            for (int i = 0; i < old.Length; i++) result[y, x, i] = weights[y, x, i];
                            float worldX = tr.transform.position.x + data.size.x * x / (w - 1f);
                            float worldZ = tr.transform.position.z + data.size.z * y / (h - 1f);
                            float north = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15f, 40f, worldZ));
                            float west = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-15f, -35f, worldX)) * (1f - north);
                            float amount = weights[y, x, road];
                            result[y, x, road] = amount * (1f - north - west);
                            result[y, x, old.Length] = amount * west;
                            result[y, x, old.Length + 1] = amount * north;
                        }
                        data.SetAlphamaps(0, 0, result);
                    }
                }
                Destroy(gameObject);
            }
        }
    }
}
