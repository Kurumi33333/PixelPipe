using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Sampled river point with enforced monotonically non-increasing water elevation.</summary>
    [Serializable]
    public struct PcgRiverSample
    {
        public Vector3 worldPos;
        public Vector3 forward;
        public float width;
    }

    /// <summary>Sampled path point plus detected steep stair segments.</summary>
    [Serializable]
    public struct PcgPathSample
    {
        public string pathId;
        public bool isMain;
        public Vector3 worldPos;
        public Vector3 forward;
        public float slopeDeg;
        public float width;
    }

    /// <summary>Output metadata produced by Layer 0 terrain & hydrology synthesis.</summary>
    public class PcgTerrainResult
    {
        public Terrain terrain;
        public TerrainData terrainData;
        public PcgMasks masks;
        public readonly List<List<PcgRiverSample>> riverPaths = new List<List<PcgRiverSample>>();
        public readonly List<List<PcgPathSample>> roadPaths = new List<List<PcgPathSample>>();
        public readonly List<PcgPathSample> stairZones = new List<PcgPathSample>();
        public readonly List<Vector3> bridgeCrossings = new List<Vector3>();
    }

    /// <summary>Layer 0 HD-2D terrain generator: discrete terraces, strictly monotonic river carving,
    /// road smoothing/stamping, building pad flattening, and splatmap painting.</summary>
    public static class PcgTerrainEngine
    {
        public const string PcgDir = "Assets/Valley/Pcg";
        public const string LayersDir = "Assets/Valley/Pcg/TerrainLayers";
        public const string TerrainAssetPath = "Assets/Valley/Pcg/PcgSandboxTerrain.asset";
        const string TerrainMatPath = "Assets/Valley/Pcg/PcgTerrainMat.mat";

        const int HeightmapRes = 257;
        const int AlphamapRes = 256;

        public static PcgTerrainResult BuildTerrain(PcgScenePlan plan, Transform parent)
        {
            EnsureDirs();

            float mapSize = plan.mapSize;
            float half = mapSize * 0.5f;
            float maxH = plan.maxHeight;

            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainAssetPath);
            if (!td)
            {
                td = new TerrainData();
                AssetDatabase.CreateAsset(td, TerrainAssetPath);
            }

            td.heightmapResolution = HeightmapRes;
            td.alphamapResolution = AlphamapRes;
            td.size = new Vector3(mapSize, maxH, mapSize);
            td.terrainLayers = EnsureTerrainLayers();

            float[,] hMeters = new float[HeightmapRes, HeightmapRes];
            float cell = mapSize / (HeightmapRes - 1);

            // 1. Base gentle valley bowl + outer rim hills + subtle organic relief (never blobby noise)
            float seedOffX = (plan.seed % 997) * 0.37f;
            float seedOffZ = ((plan.seed / 997) % 997) * 0.53f;
            for (int gz = 0; gz < HeightmapRes; gz++)
            {
                float wz = -half + gz * cell;
                for (int gx = 0; gx < HeightmapRes; gx++)
                {
                    float wx = -half + gx * cell;
                    float radial = Mathf.Sqrt(wx * wx + wz * wz) / half;
                    float rim = Mathf.Pow(Mathf.Clamp01((radial - 0.62f) / 0.38f), 1.8f) * 6.5f;
                    float northBack = QuinticStep(0.32f, 0.96f, wz / half) * 5.2f;
                    float relief = (Mathf.PerlinNoise((wx + seedOffX) * 0.032f, (wz + seedOffZ) * 0.032f) - 0.5f) * 1.4f;
                    hMeters[gz, gx] = Mathf.Clamp(plan.baseHeight + rim + northBack + relief, 0.5f, maxH - 1f);
                }
            }

            var masks = new PcgMasks(mapSize, AlphamapRes);

            // 2. Blend discrete HD-2D terraces
            if (plan.terraces != null)
            {
                foreach (var t in plan.terraces)
                    ApplyTerrace(hMeters, masks, t, half, cell);
            }

            var result = new PcgTerrainResult
            {
                masks = masks,
                terrainData = td,
            };

            // 3. Carve rivers with strictly monotonic non-increasing elevation
            if (plan.rivers != null)
            {
                foreach (var river in plan.rivers)
                {
                    var samples = CarveRiver(hMeters, masks, river, half, cell);
                    if (samples.Count > 1)
                        result.riverPaths.Add(samples);
                }
            }

            // 4. Stamp walkable roads & detect stairs + river bridge crossings
            if (plan.paths != null)
            {
                foreach (var path in plan.paths)
                {
                    var samples = StampPath(hMeters, masks, path, result.riverPaths, half, cell);
                    if (samples.Count > 1)
                    {
                        result.roadPaths.Add(samples);
                        CollectStairsAndBridges(samples, result.riverPaths, result.stairZones, result.bridgeCrossings);
                    }
                }
            }

            // 5. Flatten pads under landmarks and buildings so foundations sit flush
            if (plan.landmarks != null)
            {
                foreach (var lm in plan.landmarks)
                    FlattenPad(hMeters, lm.x, lm.z, lm.padRadius, 3.0f, half, cell);
            }
            if (plan.buildings != null)
            {
                foreach (var b in plan.buildings)
                    FlattenPad(hMeters, b.x, b.z, b.padRadius, 3.5f, half, cell);
            }

            // Write normalized heights to TerrainData
            float[,] normH = new float[HeightmapRes, HeightmapRes];
            for (int gz = 0; gz < HeightmapRes; gz++)
            for (int gx = 0; gx < HeightmapRes; gx++)
                normH[gz, gx] = Mathf.Clamp01(hMeters[gz, gx] / maxH);

            td.SetHeights(0, 0, normH);

            // Populate masks (height & slope) + paint splatmap (incl. cobble plaza & forecourts)
            PopulateMasksAndSplat(td, plan, hMeters, masks, half, cell);

            // Update river/road sample Y to final terrain/water elevations
            FinalizeSampleElevations(result, hMeters, half, cell);

            // Create Terrain GameObject
            var terGo = new GameObject("PcgTerrain");
            terGo.transform.SetParent(parent, false);
            terGo.transform.position = new Vector3(-half, 0f, -half);

            var terrain = terGo.AddComponent<Terrain>();
            terrain.terrainData = td;
            terrain.materialTemplate = EnsureTerrainMaterial();
            terrain.drawInstanced = false;
            terrain.basemapDistance = 400f;
            terrain.heightmapPixelError = 3f;

            var col = terGo.AddComponent<TerrainCollider>();
            col.terrainData = td;

            EditorUtility.SetDirty(td);
            result.terrain = terrain;
            return result;
        }

        static void ApplyTerrace(float[,] h, PcgMasks masks, PcgTerraceSpec t, float half, float cell)
        {
            float rad = -t.rotationDeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            float blend = Mathf.Max(1.5f, t.blendWidth);
            float rx = Mathf.Max(2f, t.radiusX);
            float rz = Mathf.Max(2f, t.radiusZ);

            for (int gz = 0; gz < HeightmapRes; gz++)
            {
                float wz = -half + gz * cell;
                for (int gx = 0; gx < HeightmapRes; gx++)
                {
                    float wx = -half + gx * cell;
                    float dx = wx - t.centerX;
                    float dz = wz - t.centerZ;
                    float lx = dx * cos - dz * sin;
                    float lz = dx * sin + dz * cos;

                    // Super-ellipse SDF perturbed by low-frequency Perlin noise so plateaus read as natural rock shelves
                    float nx = Mathf.Abs(lx) / rx;
                    float nz = Mathf.Abs(lz) / rz;
                    float pDist = Mathf.Pow(Mathf.Pow(nx, 3.2f) + Mathf.Pow(nz, 3.2f), 1f / 3.2f);
                    float edgeNoise = (Mathf.PerlinNoise((wx + 113f) * 0.065f, (wz + 271f) * 0.065f) - 0.5f) * 5.6f;
                    float edgeMeters = (pDist - 1f) * Mathf.Min(rx, rz) + edgeNoise;

                    float w = 1f - QuinticStep(0f, blend, edgeMeters);
                    if (w > 0.001f)
                    {
                        h[gz, gx] = Mathf.Lerp(h[gz, gx], t.elevation, w);
                        if (w > 0.45f && !string.IsNullOrEmpty(t.biome))
                        {
                            masks.WorldToGrid(wx, wz, out int mgx, out int mgz);
                            masks.biome[mgz, mgx] = t.biome;
                        }
                    }
                }
            }
        }

        static List<PcgRiverSample> CarveRiver(
            float[,] h,
            PcgMasks masks,
            PcgRiverSpec river,
            float half,
            float cell)
        {
            var pts = ResamplePolyline(river.points, 1.5f);
            var samples = new List<PcgRiverSample>(pts.Count);
            if (pts.Count < 2) return samples;

            float[] waterElev = new float[pts.Count];
            float prevY = river.startElevation;
            for (int i = 0; i < pts.Count; i++)
            {
                float groundY = SampleHeightArray(h, pts[i].x, pts[i].y, half, cell);
                float segDist = i == 0 ? 0f : Vector2.Distance(pts[i], pts[i - 1]);
                if (i == 0)
                {
                    waterElev[0] = Mathf.Min(river.startElevation, groundY - 0.15f);
                }
                else
                {
                    float maxAllowed = prevY - river.minDropPerMeter * segDist;
                    // Strictly monotonic non-increasing along downstream flow
                    waterElev[i] = Mathf.Min(maxAllowed, groundY - 0.15f);
                }
                prevY = waterElev[i];
            }

            float halfW = river.width * 0.5f;
            float bankW = halfW + 3.5f;

            // Carve terrain channel & update masks
            for (int gz = 0; gz < HeightmapRes; gz++)
            {
                float wz = -half + gz * cell;
                for (int gx = 0; gx < HeightmapRes; gx++)
                {
                    float wx = -half + gx * cell;
                    FindClosestOnPolyline(new Vector2(wx, wz), pts, waterElev, out float dist, out float localWaterY);
                    if (dist < bankW)
                    {
                        float bedY = localWaterY - river.depth;
                        float t = QuinticStep(halfW * 0.65f, bankW, dist);
                        float target = Mathf.Lerp(bedY, h[gz, gx], t);
                        h[gz, gx] = Mathf.Min(h[gz, gx], target);
                    }
                }
            }

            for (int gz = 0; gz < AlphamapRes; gz++)
            for (int gx = 0; gx < AlphamapRes; gx++)
            {
                Vector2 wp = masks.GridToWorld(gx, gz);
                FindClosestOnPolyline(wp, pts, waterElev, out float dist, out _);
                masks.riverDist[gz, gx] = Mathf.Min(masks.riverDist[gz, gx], dist);
                if (dist <= halfW + 1.0f)
                    masks.exclusion[gz, gx] = 0f;
            }

            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 fwd2 = i < pts.Count - 1 ? (pts[i + 1] - pts[i]).normalized : (pts[i] - pts[i - 1]).normalized;
                samples.Add(new PcgRiverSample
                {
                    worldPos = new Vector3(pts[i].x, waterElev[i], pts[i].y),
                    forward = new Vector3(fwd2.x, 0f, fwd2.y),
                    width = river.width,
                });
            }

            return samples;
        }

        static List<PcgPathSample> StampPath(
            float[,] h,
            PcgMasks masks,
            PcgPathSpec path,
            List<List<PcgRiverSample>> rivers,
            float half,
            float cell)
        {
            var pts = ResamplePolyline(path.points, 1.5f);
            var samples = new List<PcgPathSample>(pts.Count);
            if (pts.Count < 2) return samples;

            // Sample raw heights along path and raise over any river crossing for bridge deck clearance
            float[] roadY = new float[pts.Count];
            bool[] overRiver = new bool[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                roadY[i] = SampleHeightArray(h, pts[i].x, pts[i].y, half, cell);
                if (TryGetRiverAt(pts[i], rivers, out float rDist, out float waterY) && rDist < 4.5f)
                {
                    overRiver[i] = true;
                    roadY[i] = Mathf.Max(roadY[i], waterY + 1.15f);
                }
            }

            // Smooth road longitudinal profile (3 passes) so slopes transition cleanly
            float[] smoothed = new float[pts.Count];
            for (int pass = 0; pass < 3; pass++)
            {
                smoothed[0] = roadY[0];
                smoothed[pts.Count - 1] = roadY[pts.Count - 1];
                for (int i = 1; i < pts.Count - 1; i++)
                    smoothed[i] = roadY[i - 1] * 0.25f + roadY[i] * 0.5f + roadY[i + 1] * 0.25f;
                Array.Copy(smoothed, roadY, pts.Count);
            }

            float halfW = path.width * 0.5f;
            float blendOuter = halfW + 3.2f;

            for (int gz = 0; gz < HeightmapRes; gz++)
            {
                float wz = -half + gz * cell;
                for (int gx = 0; gx < HeightmapRes; gx++)
                {
                    float wx = -half + gx * cell;
                    FindClosestOnPolyline(new Vector2(wx, wz), pts, roadY, out float dist, out float targetY);
                    if (dist < blendOuter)
                    {
                        // Do not fill in carved riverbeds under bridges
                        if (TryGetRiverAt(new Vector2(wx, wz), rivers, out float rDist, out _) && rDist < 3.6f)
                            continue;

                        float w = 1f - QuinticStep(halfW * 0.85f, blendOuter, dist);
                        h[gz, gx] = Mathf.Lerp(h[gz, gx], targetY, w);
                    }
                }
            }

            for (int gz = 0; gz < AlphamapRes; gz++)
            for (int gx = 0; gx < AlphamapRes; gx++)
            {
                Vector2 wp = masks.GridToWorld(gx, gz);
                FindClosestOnPolyline(wp, pts, roadY, out float dist, out _);
                masks.roadDist[gz, gx] = Mathf.Min(masks.roadDist[gz, gx], dist);
                if (dist <= halfW + 0.9f)
                    masks.exclusion[gz, gx] = 0f;
            }

            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 fwd2 = i < pts.Count - 1 ? (pts[i + 1] - pts[i]).normalized : (pts[i] - pts[i - 1]).normalized;
                float slopeDeg = 0f;
                if (i > 0)
                {
                    float run = Vector2.Distance(pts[i], pts[i - 1]);
                    float rise = Mathf.Abs(roadY[i] - roadY[i - 1]);
                    if (run > 0.01f) slopeDeg = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
                }

                samples.Add(new PcgPathSample
                {
                    pathId = path.id,
                    isMain = path.isMain,
                    worldPos = new Vector3(pts[i].x, roadY[i], pts[i].y),
                    forward = new Vector3(fwd2.x, 0f, fwd2.y),
                    slopeDeg = slopeDeg,
                    width = path.width,
                });
            }

            return samples;
        }

        static void CollectStairsAndBridges(
            List<PcgPathSample> samples,
            List<List<PcgRiverSample>> rivers,
            List<PcgPathSample> stairZones,
            List<Vector3> bridgeCrossings)
        {
            float lastStairDist = -99f;
            bool addedBridgeForPath = false;

            for (int i = 1; i < samples.Count; i++)
            {
                var s = samples[i];
                if (TryGetRiverAt(new Vector2(s.worldPos.x, s.worldPos.z), rivers, out float rDist, out float waterY) && rDist < 2.2f)
                {
                    if (!addedBridgeForPath)
                    {
                        bridgeCrossings.Add(new Vector3(s.worldPos.x, waterY + 0.65f, s.worldPos.z));
                        addedBridgeForPath = true;
                    }
                    continue;
                }

                if (s.slopeDeg > 9.5f)
                {
                    float distFromLast = lastStairDist < 0f ? 99f : Vector3.Distance(s.worldPos, stairZones[stairZones.Count - 1].worldPos);
                    if (distFromLast >= 1.75f)
                    {
                        stairZones.Add(s);
                        lastStairDist = 0f;
                    }
                }
            }
        }

        static void FlattenPad(float[,] h, float cx, float cz, float padRadius, float blendWidth, float half, float cell)
        {
            float padY = SampleHeightArray(h, cx, cz, half, cell);
            float outer = padRadius + blendWidth;

            int gxMin = Mathf.Max(0, Mathf.FloorToInt((cx - outer + half) / cell));
            int gxMax = Mathf.Min(HeightmapRes - 1, Mathf.CeilToInt((cx + outer + half) / cell));
            int gzMin = Mathf.Max(0, Mathf.FloorToInt((cz - outer + half) / cell));
            int gzMax = Mathf.Min(HeightmapRes - 1, Mathf.CeilToInt((cz + outer + half) / cell));

            for (int gz = gzMin; gz <= gzMax; gz++)
            {
                float wz = -half + gz * cell;
                for (int gx = gxMin; gx <= gxMax; gx++)
                {
                    float wx = -half + gx * cell;
                    float d = Mathf.Sqrt((wx - cx) * (wx - cx) + (wz - cz) * (wz - cz));
                    if (d < outer)
                    {
                        float w = 1f - QuinticStep(padRadius, outer, d);
                        h[gz, gx] = Mathf.Lerp(h[gz, gx], padY, w);
                    }
                }
            }
        }

        static void PopulateMasksAndSplat(TerrainData td, PcgScenePlan plan, float[,] h, PcgMasks masks, float half, float cell)
        {
            float[,,] splat = new float[AlphamapRes, AlphamapRes, 5];

            for (int gz = 0; gz < AlphamapRes; gz++)
            for (int gx = 0; gx < AlphamapRes; gx++)
            {
                Vector2 wp = masks.GridToWorld(gx, gz);
                float centerH = SampleHeightArray(h, wp.x, wp.y, half, cell);
                float hL = SampleHeightArray(h, wp.x - cell, wp.y, half, cell);
                float hR = SampleHeightArray(h, wp.x + cell, wp.y, half, cell);
                float hD = SampleHeightArray(h, wp.x, wp.y - cell, half, cell);
                float hU = SampleHeightArray(h, wp.x, wp.y + cell, half, cell);

                float dx = (hR - hL) / (2f * cell);
                float dz = (hU - hD) / (2f * cell);
                float slope = Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;

                masks.height[gz, gx] = centerH;
                masks.slopeDeg[gz, gx] = slope;

                float roadW = 1f - QuinticStep(1.3f, 2.8f, masks.roadDist[gz, gx]);
                float riverW = 1f - QuinticStep(2.2f, 4.8f, masks.riverDist[gz, gx]);
                float cliffW = QuinticStep(21f, 34f, slope);

                // Cobblestone plaza + forecourts under landmarks & buildings
                float cobbleW = 0f;
                float plazaD = Vector2.Distance(wp, new Vector2(-9f, -12f));
                cobbleW = Mathf.Max(cobbleW, (1f - QuinticStep(8.5f, 13.0f, plazaD)) * 0.92f);
                if (plan.buildings != null)
                {
                    foreach (var b in plan.buildings)
                    {
                        float bd = Vector2.Distance(wp, new Vector2(b.x, b.z));
                        cobbleW = Mathf.Max(cobbleW, (1f - QuinticStep(b.padRadius * 0.65f, b.padRadius * 1.1f, bd)) * 0.78f);
                    }
                }
                if (plan.landmarks != null)
                {
                    foreach (var lm in plan.landmarks)
                    {
                        float ld = Vector2.Distance(wp, new Vector2(lm.x, lm.z));
                        cobbleW = Mathf.Max(cobbleW, (1f - QuinticStep(lm.padRadius * 0.6f, lm.padRadius * 1.05f, ld)) * 0.85f);
                    }
                }
                if (cliffW > 0.3f || riverW > 0.3f) cobbleW = 0f;

                float grassW = Mathf.Max(0.05f, 1f - Mathf.Max(Mathf.Max(roadW, cobbleW), Mathf.Max(riverW, cliffW)));
                float sum = grassW + roadW + cliffW + riverW + cobbleW;

                splat[gz, gx, 0] = grassW / sum;
                splat[gz, gx, 1] = roadW / sum;
                splat[gz, gx, 2] = cliffW / sum;
                splat[gz, gx, 3] = riverW / sum;
                splat[gz, gx, 4] = cobbleW / sum;
            }

            td.SetAlphamaps(0, 0, splat);
        }

        static void FinalizeSampleElevations(PcgTerrainResult result, float[,] h, float half, float cell)
        {
            for (int p = 0; p < result.roadPaths.Count; p++)
            {
                var list = result.roadPaths[p];
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    s.worldPos.y = SampleHeightArray(h, s.worldPos.x, s.worldPos.z, half, cell);
                    list[i] = s;
                }
            }
        }

        static Material EnsureTerrainMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(TerrainMatPath);
            if (!mat)
            {
                var sh = Shader.Find("Universal Render Pipeline/Terrain/Lit") ?? Shader.Find("Nature/Terrain/Standard");
                mat = new Material(sh) { name = "PcgTerrainMat" };
                AssetDatabase.CreateAsset(mat, TerrainMatPath);
            }
            mat.EnableKeyword("_NORMALMAP");
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static TerrainLayer[] EnsureTerrainLayers()
        {
            return new[]
            {
                BuildLayer("PcgGrass", "EchoGround/grass_d", "EchoGround/grass_n", new Vector2(10f, 10f), new Color(0.45f, 0.58f, 0.35f)),
                BuildLayer("PcgDirt", "EchoGround/dirt_d", "EchoGround/dirt_n", new Vector2(8f, 8f), new Color(0.55f, 0.45f, 0.32f)),
                BuildLayer("PcgCliff", "EchoGround/mountain_rock_d", "EchoGround/boulder_n", new Vector2(24f, 24f), new Color(0.42f, 0.43f, 0.45f)),
                BuildLayer("PcgBank", "EchoGround/bank_d", "EchoGround/bank_n", new Vector2(9f, 9f), new Color(0.36f, 0.38f, 0.34f)),
                BuildLayer("PcgCobble", "EchoGround/cobble_d", "EchoGround/cobble_n", new Vector2(5.5f, 5.5f), new Color(0.58f, 0.56f, 0.54f)),
            };
        }

        static TerrainLayer BuildLayer(string layerName, string diffRes, string normRes, Vector2 tileSize, Color fallbackTint)
        {
            string assetPath = $"{LayersDir}/{layerName}.terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(assetPath);
            if (!layer)
            {
                layer = new TerrainLayer();
                AssetDatabase.CreateAsset(layer, assetPath);
            }

            var diff = Resources.Load<Texture2D>(diffRes);
            var norm = Resources.Load<Texture2D>(normRes);
            if (diff) layer.diffuseTexture = diff;
            if (norm) layer.normalMapTexture = norm;
            layer.tileSize = tileSize;
            layer.specular = fallbackTint * 0.1f;
            layer.smoothness = 0.08f;
            layer.normalScale = norm ? 0.45f : 0f;
            EditorUtility.SetDirty(layer);
            return layer;
        }

        static void EnsureDirs()
        {
            if (!AssetDatabase.IsValidFolder(PcgDir))
                AssetDatabase.CreateFolder("Assets/Valley", "Pcg");
            if (!AssetDatabase.IsValidFolder(LayersDir))
                AssetDatabase.CreateFolder(PcgDir, "TerrainLayers");
        }

        static float SampleHeightArray(float[,] h, float wx, float wz, float half, float cell)
        {
            float fx = Mathf.Clamp((wx + half) / cell, 0f, HeightmapRes - 1.001f);
            float fz = Mathf.Clamp((wz + half) / cell, 0f, HeightmapRes - 1.001f);
            int x0 = (int)fx;
            int z0 = (int)fz;
            int x1 = Mathf.Min(x0 + 1, HeightmapRes - 1);
            int z1 = Mathf.Min(z0 + 1, HeightmapRes - 1);
            float tx = fx - x0;
            float tz = fz - z0;
            float a = Mathf.Lerp(h[z0, x0], h[z0, x1], tx);
            float b = Mathf.Lerp(h[z1, x0], h[z1, x1], tx);
            return Mathf.Lerp(a, b, tz);
        }

        public static List<Vector2> ResamplePolyline(List<Vec2XZ> controlPoints, float stepMeters)
        {
            var output = new List<Vector2>();
            if (controlPoints == null || controlPoints.Count < 2) return output;

            for (int i = 0; i < controlPoints.Count - 1; i++)
            {
                Vector2 a = controlPoints[i].ToVector2();
                Vector2 b = controlPoints[i + 1].ToVector2();
                float dist = Vector2.Distance(a, b);
                int steps = Mathf.Max(1, Mathf.CeilToInt(dist / stepMeters));
                for (int s = 0; s < steps; s++)
                    output.Add(Vector2.Lerp(a, b, s / (float)steps));
            }
            output.Add(controlPoints[controlPoints.Count - 1].ToVector2());
            return output;
        }

        static void FindClosestOnPolyline(Vector2 p, List<Vector2> pts, float[] values, out float minDist, out float interpVal)
        {
            minDist = float.MaxValue;
            interpVal = values[0];

            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[i + 1];
                Vector2 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
                Vector2 proj = a + ab * t;
                float d = Vector2.Distance(p, proj);
                if (d < minDist)
                {
                    minDist = d;
                    interpVal = Mathf.Lerp(values[i], values[i + 1], t);
                }
            }
        }

        static bool TryGetRiverAt(Vector2 p, List<List<PcgRiverSample>> rivers, out float minDist, out float waterY)
        {
            minDist = float.MaxValue;
            waterY = 0f;
            bool found = false;

            for (int r = 0; r < rivers.Count; r++)
            {
                var list = rivers[r];
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    float d = Vector2.Distance(p, new Vector2(s.worldPos.x, s.worldPos.z));
                    if (d < minDist)
                    {
                        minDist = d;
                        waterY = s.worldPos.y;
                        found = true;
                    }
                }
            }
            return found;
        }

        static float QuinticStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01(Mathf.InverseLerp(a, b, x));
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }
    }
}
