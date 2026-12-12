using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Random = System.Random;

namespace EchoDemo.Editor
{
    /// <summary>The map of 雾灯谷 (Mistlamp Valley, docs/HANDBOOK.md §94-95), generated from code: a Unity Terrain shaped by
    /// H(x, z) (valley floor, the river channel, the north cliff with the observation-tower plateau, the east highlands, the
    /// west forest hills, the far mountains), painted layers, grass / wheat / flower details, the river surface, and the
    /// placed kit pieces of 01 雾灯村, 02 风车农田 and 03 河畔草甸. World units are metres; +z is north, the camera looks north.
    /// Everything except the player sits on layer 8 (the minimap camera's world); bridge decks are on EchoTerrain.WalkLayer.</summary>
    public static class ValleyMap
    {
        public const float Half = 180f;                 // the terrain spans -Half..Half on x and z
        const float TerrainY = -10f, TerrainH = 170f;   // world y of height 0 and the height range
        const int HeightRes = 513, SplatRes = 512, DetailRes = 1024;
        const float K = 1.3f;                           // kit scale: the 2.3 m sprites read right next to 1.3x kit houses
        const string Dir = "Assets/Valley";

        // ------------------------------------------------------------------ layout
        // the river, upstream (north-east gorge) to downstream (south creek valley); smoothed with Catmull-Rom
        static readonly Vector2[] RiverPts =
        {
            new(60, 190), new(44, 168), new(58, 146), new(50, 122), new(60, 100), new(46, 80), new(40, 66), new(36, 60), new(28, 34), new(21, 12), new(19.4f, -3), new(22, -20),
            new(19, -40), new(16, -56), new(27, -70), new(20, -88), new(34, -108), new(24, -128), new(36, -150), new(22, -172), new(26, -195),
        };
        // a creek from the east highlands joins the river just north of the meadow bridge; shallow ford where the meadow loop crosses it
        static readonly Vector2[] TribPts = { new(100, 14), new(86, 24), new(72, 22), new(60, 31), new(50, 28), new(44, 40), new(37, 50), new(36, 60) };
        static readonly Vector2 FordPt = new(60, 31);
        static readonly Vector2[] BridgePts = { new(19.4f, -3), new(17.6f, -47), new(30.6f, 40) };
        static readonly Vector2[][] Roads =
        {
            new Vector2[] { new(0, 0), new(-10, -2), new(-20, -9), new(-32, -10), new(-46, -22), new(-58, -20), new(-70, -30), new(-90, -26) },     // west: the farms
            new Vector2[] { new(0, 0), new(10, -2), new(19.4f, -3), new(32, -6), new(46, -12), new(62, -10) },           // east: bridge, meadow
            new Vector2[] { new(0, 0), new(0, 6), new(-5.5f, 11), new(-8, 17), new(-8, 24), new(-2, 32), new(-9, 41), new(-3, 51), new(-11, 60), new(-5, 72), new(-12, 84) },             // north: up to the tower
            new Vector2[] { new(0, 0), new(3, -12), new(8, -30), new(8.5f, -38), new(9.1f, -43.9f), new(17.6f, -47), new(25.6f, -49.9f), new(30, -52), new(44, -48) },                       // south: the second bridge
            new Vector2[] { new(32, -6), new(34, 18), new(37, 30), new(38.3f, 37.7f), new(30.6f, 40), new(22.9f, 42.3f), new(20, 54), new(6, 60) },                                       // meadow loop north
            new Vector2[] { new(37, 30), new(48, 29), new(60, 31), new(74, 24), new(88, 22) },   // east trail over the ford to the highlands
        };
        static readonly Vector2 Plaza = Vector2.zero; const float PlazaR = 9.5f;
        static readonly Rect Farm = new Rect(-68, -64, 46, 40);   // x, z, w, d

        static List<Vector2> trib;                            // creek centre line
        static float[,] mainD, tribD;                         // distance to the main river / to the creek
        static List<Vector2> river;                           // smoothed river centre line
        static float[,] riverD, roadD;                        // distance fields on a 1 m grid
        static readonly List<(Vector2 p, float r)> blocked = new();   // footprints: no trees, no grass
        static Transform root;
        static Random rng;

        public static void Build()
        {
            rng = new Random(7); blocked.Clear();
            Directory.CreateDirectory(Dir); Directory.CreateDirectory($"{Dir}/Textures");
            river = Smooth(RiverPts, 1.5f); trib = Smooth(TribPts, 1.5f);
            mainD = Field(p => Dist(p, river)); tribD = Field(p => Dist(p, trib)); riverD = Field(p => Mathf.Min(Dist(p, river), Dist(p, trib))); roadD = Field(p => { float d = 1e9f; foreach (var r in Roads) d = Mathf.Min(d, Dist(p, Smooth(r, 2f))); return d; });
            root = new GameObject("Valley").transform;
            var terrain = MakeTerrain();
            RiverMesh();
            Village(); FarmLand(); Meadow(); Riverside(); Cliffs();
            Forest();
            Details(terrain.terrainData);
            SetLayer(root, 8);
            foreach (var c in root.GetComponentsInChildren<MeshCollider>()) c.gameObject.layer = EchoTerrain.WalkLayer;
            foreach (var g in bridgeSolids) g.layer = 8;
            walkways.Clear(); bridgeSolids.Clear();
            Physics.SyncTransforms();
            Debug.Log($"[Valley] map built: {root.GetComponentsInChildren<MeshRenderer>().Length} renderers");
        }

        // ------------------------------------------------------------------ geometry helpers
        static List<Vector2> Smooth(Vector2[] pts, float step)
        {
            var o = new List<Vector2>();
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector2 p0 = pts[Mathf.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(pts.Length - 1, i + 2)];
                int n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(p1, p2) / step));
                for (int k = 0; k < n; k++)
                {
                    float t = k / (float)n, t2 = t * t, t3 = t2 * t;
                    o.Add(0.5f * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3));
                }
            }
            o.Add(pts[^1]); return o;
        }

        static float Dist(Vector2 p, List<Vector2> line)
        {
            float best = 1e9f;
            for (int i = 0; i < line.Count - 1; i++)
            {
                Vector2 a = line[i], ab = line[i + 1] - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                best = Mathf.Min(best, (a + ab * t - p).sqrMagnitude);
            }
            return Mathf.Sqrt(best);
        }

        const int FieldN = 361;   // 1 m grid over -180..180
        static float[,] Field(Func<Vector2, float> f)
        {
            var g = new float[FieldN, FieldN];
            for (int j = 0; j < FieldN; j++) for (int i = 0; i < FieldN; i++) g[i, j] = f(new Vector2(i - Half, j - Half));
            return g;
        }
        static float Sample(float[,] g, float x, float z)
        {
            float u = Mathf.Clamp(x + Half, 0, FieldN - 1.001f), v = Mathf.Clamp(z + Half, 0, FieldN - 1.001f);
            int i = (int)u, j = (int)v; float fu = u - i, fv = v - j;
            return Mathf.Lerp(Mathf.Lerp(g[i, j], g[i + 1, j], fu), Mathf.Lerp(g[i, j + 1], g[i + 1, j + 1], fu), fv);
        }
        public static float RiverDist(float x, float z) => Sample(riverD, x, z);
        static float RoadDist(float x, float z) => Sample(roadD, x, z);

        /// <summary>River half-width: 4.5 m, narrowing to 2.6 m at the bridges.</summary>
        static float RiverHalf(float x, float z)
        {
            float b = 1e9f; foreach (var p in BridgePts) b = Mathf.Min(b, Vector2.Distance(p, new Vector2(x, z)));
            float main = Mathf.Lerp(2.6f, 4.5f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(6, 20, b)));
            if (Sample(tribD, x, z) >= Sample(mainD, x, z)) return main;
            float toJoin = Vector2.Distance(TribPts[TribPts.Length - 1], new Vector2(x, z));   // the creek widens as it nears the river
            return Mathf.Lerp(main, Mathf.Lerp(1.6f, 3f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, 40, 40 - toJoin))), 1f);
        }
        static float BridgeNear(float x, float z) { float b = 1e9f; foreach (var p in BridgePts) b = Mathf.Min(b, Vector2.Distance(p, new Vector2(x, z))); return b; }

        static float Fbm(float x, float z, int oct = 4)
        {
            float s = 0, a = 0.5f, f = 1;
            for (int i = 0; i < oct; i++) { s += a * (Mathf.PerlinNoise(x * f + 31.7f * i, z * f - 17.3f * i) - 0.5f); a *= 0.5f; f *= 2.03f; }
            return s;   // about -0.5..0.5
        }
        static float SS(float a, float b, float x) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, x));

        /// <summary>North cliff edge (z) at x.</summary>
        static float CliffZ(float x) => 58 + 7 * Mathf.Sin(x * 0.045f) + 3 * Mathf.Sin(x * 0.13f + 1.3f);
        /// <summary>East highland edge (x) at z.</summary>
        static float EastX(float z) => 70 + 6 * Mathf.Sin(z * 0.05f) + 3 * Mathf.Sin(z * 0.17f);

        /// <summary>Ground height in world metres.</summary>
        public static float H(float x, float z)
        {
            float h = 0.25f + Fbm(x * 0.018f, z * 0.018f) * 1.6f;
            // the village and the farm are flat
            float flat = Mathf.Max(1 - SS(24, 36, Vector2.Distance(new Vector2(x, z), Plaza)),
                                   (1 - SS(0, 8, Mathf.Max(Farm.xMin - x, x - Farm.xMax))) * (1 - SS(0, 8, Mathf.Max(Farm.yMin - z, z - Farm.yMax))));
            h = Mathf.Lerp(h, 0.15f, flat);
            float rd = RiverDist(x, z), road = RoadDist(x, z);
            float gorge = SS(7, 20, rd);                      // cliffs open around the river
            float ramp = 1 - SS(3, 7, road);                  // and lean back along the north road into a climbable slope
            // west: rolling forest hills (鸣苔林地)
            h += SS(-62, -120, x) * (5 + Fbm(x * 0.03f, z * 0.03f) * 8);
            // north cliff and the observation-tower plateau above it
            float cz = CliffZ(x), wide = Mathf.Lerp(2.5f, 16f, ramp);
            float cliff = SS(cz - wide, cz + wide * 0.4f, z) * (13 + Fbm(x * 0.05f, 3) * 4);
            cliff += SS(cz + 26, cz + 34, z) * 9 * (1 - ramp);
            cliff += Mathf.Exp(-((x + 12) * (x + 12) + (z - 86) * (z - 86)) / 300f) * 6;   // the tower's knoll
            h += cliff * gorge;
            // far mountains
            float m = SS(118, 175, z); h += m * (40 + Fbm(x * 0.02f, z * 0.02f, 5) * 60 + Mathf.Abs(Mathf.Sin(x * 0.035f)) * 30) * gorge;
            // east highlands
            float ex = EastX(z); h += SS(ex - 2.5f, ex + 1.5f, x) * (11 + Fbm(z * 0.04f, 9) * 4) * gorge;
            // south: the creek valley drops and its banks rise into canyon walls
            float s = SS(-62, -100, z); h -= s * 2.5f; h += s * SS(14, 22, rd) * (9 + Fbm(x * 0.05f, z * 0.05f) * 4);
            // the river channel: parabolic bed under the water, banks steep at the bridges
            float hw = RiverHalf(x, z), bank = Mathf.Lerp(1.4f, 4f, SS(5, 16, BridgeNear(x, z)));
            float bed = EchoTerrain.WaterY - 1.2f + 0.85f * Mathf.Pow(Mathf.Clamp01(rd / hw), 2);
            bed = Mathf.Max(bed, Mathf.Lerp(EchoTerrain.WaterY - 0.3f, bed, SS(2, 7, Vector2.Distance(FordPt, new Vector2(x, z)))));   // the ford: a shallow gravel bed
            h = Mathf.Lerp(Mathf.Min(h, bed), h, SS(hw, hw + bank, rd));
            return h;
        }

        // ------------------------------------------------------------------ terrain
        static Terrain MakeTerrain()
        {
            var td = new TerrainData { heightmapResolution = HeightRes };
            td.size = new Vector3(Half * 2, TerrainH, Half * 2);
            var hs = new float[HeightRes, HeightRes];
            for (int j = 0; j < HeightRes; j++) for (int i = 0; i < HeightRes; i++)
            {
                float x = -Half + i * (Half * 2) / (HeightRes - 1), z = -Half + j * (Half * 2) / (HeightRes - 1);
                hs[j, i] = Mathf.Clamp01((H(x, z) - TerrainY) / TerrainH);
            }
            td.SetHeights(0, 0, hs);
            td.terrainLayers = Layers();
            td.alphamapResolution = SplatRes;
            EchoBuilder.SaveAsset(td, $"{Dir}/ValleyTerrain.asset");
            Paint(td);
            EditorUtility.SetDirty(td); AssetDatabase.SaveAssets();
            var go = Terrain.CreateTerrainGameObject(td); go.name = "Terrain"; go.transform.SetParent(root);
            go.transform.position = new Vector3(-Half, TerrainY, -Half);
            UnityEngine.Object.DestroyImmediate(go.GetComponent<TerrainCollider>());   // walkers sample heights; nothing collides with the ground
            var t = go.GetComponent<Terrain>();
            var tm = new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit")); EchoBuilder.SaveAsset(tm, $"{Dir}/TerrainLit.mat");
            t.materialTemplate = tm; t.heightmapPixelError = 3; t.basemapDistance = 400; t.drawInstanced = false; t.drawTreesAndFoliage = true;
            t.detailObjectDistance = 120; t.detailObjectDensity = 1f; t.treeDistance = 0;
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            return t;
        }

        // layer order used by Paint()
        const int LGrass = 0, LMoss = 1, LDirt = 2, LCobble = 3, LSoil = 4, LRock = 5, LSnow = 6, LBank = 7, LWheat = 8;
        static TerrainLayer[] Layers()
        {
            TerrainLayer L(string name, float tile, Func<int, int, Color> px)
            {
                var tex = Tex(name, 512, px);
                var l = new TerrainLayer { diffuseTexture = tex, tileSize = new Vector2(tile, tile), smoothness = 0, metallic = 0 };
                EchoBuilder.SaveAsset(l, $"{Dir}/Textures/{name}.terrainlayer"); return l;
            }
            // the scanned cliff photo (Poly Haven, CC0) with its normal map: bare rock on every steep part
            TerrainLayer Scan(string name, string src, float tile)
            {
                var d = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Art/Models/Nature/PolyHaven/{src}/textures/{src}_diff_1k.jpg");
                var n = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Art/Models/Nature/PolyHaven/{src}/textures/{src}_nor_gl_1k.jpg");
                var l = new TerrainLayer { diffuseTexture = d, normalMapTexture = n, normalScale = 1.2f, tileSize = new Vector2(tile, tile), smoothness = 0, metallic = 0 };
                EchoBuilder.SaveAsset(l, $"{Dir}/Textures/{name}.terrainlayer"); return l;
            }
            return new[]
            {
                L("grass", 7, (x, y) => Mix(new Color(0.3f, 0.43f, 0.16f), new Color(0.5f, 0.58f, 0.24f), Pn(x, y, 5) * 0.6f + Pn(x, y, 24) * 0.4f, (Pn(x, y, 96) - 0.5f) * 0.35f - Pn(x, y, 12) * 0.12f + Speck(x, y, 0.01f) * 0.5f)),
                L("moss", 7, (x, y) => Mix(new Color(0.17f, 0.31f, 0.15f), new Color(0.3f, 0.42f, 0.18f), Pn(x, y, 5) * 0.6f + Pn(x, y, 24) * 0.4f, (Pn(x, y, 96) - 0.5f) * 0.3f)),
                L("dirt", 5, (x, y) => Mix(new Color(0.46f, 0.36f, 0.25f), new Color(0.62f, 0.5f, 0.36f), Pn(x, y, 6) * 0.5f + Pn(x, y, 48) * 0.5f, Speck(x, y, 0.02f) * -0.3f + Speck(x + 3, y, 0.01f) * 0.25f + (Pn(x, y, 96) - 0.5f) * 0.2f)),
                L("cobble", 4, Cobble),
                L("soil", 6, (x, y) => Mix(new Color(0.46f, 0.32f, 0.2f), new Color(0.58f, 0.42f, 0.26f), 0.5f + 0.5f * Mathf.Sin(y / 512f * Mathf.PI * 2 * 6), Pn(x, y, 16) * 0.15f)),
                Scan("rock", "rock_face_01", 16f),
                L("snow", 10, (x, y) => Mix(new Color(0.82f, 0.87f, 0.95f), new Color(0.97f, 0.98f, 1f), Pn(x, y, 4), 0)),
                L("bank", 5, (x, y) => Mix(new Color(0.58f, 0.55f, 0.48f), new Color(0.7f, 0.66f, 0.58f), Pn(x, y, 8), Speck(x, y, 0.03f) * -0.2f)),
                L("wheat", 5, (x, y) => Mix(new Color(0.5f, 0.36f, 0.16f), new Color(0.72f, 0.56f, 0.26f), 0.5f + 0.5f * Mathf.Sin(x / 512f * Mathf.PI * 2 * 14) * Mathf.Sin(y / 512f * Mathf.PI * 2 * 3 + Pn(x, y, 8) * 4), Pn(x, y, 32) * 0.1f - Speck(x, y, 0.02f) * 0.2f)),
            };
        }

        static void Paint(TerrainData td)
        {
            int n = SplatRes, L = td.terrainLayers.Length; var a = new float[n, n, L];
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float x = -Half + (i + 0.5f) * (Half * 2) / n, z = -Half + (j + 0.5f) * (Half * 2) / n;
                float h = H(x, z), steep = td.GetSteepness((i + 0.5f) / n, (j + 0.5f) / n), nz = Fbm(x * 0.08f, z * 0.08f);
                var w = new float[L];
                w[LGrass] = 1;
                w[LMoss] = Mathf.Clamp01(SS(-50, -90, x) + SS(CliffZ(x) - 1, CliffZ(x) + 8, z) * 0.7f + nz * 1.6f - 0.15f);
                float plaza = 1 - SS(PlazaR - 0.6f, PlazaR + 0.6f, Vector2.Distance(new Vector2(x, z), Plaza) + nz * 2);
                float road = 1 - SS(1.4f, 2.4f, RoadDist(x, z) + nz * 1.2f);
                int plotKind = FieldPlot(x, z); float soil = plotKind == 2 ? 1 : 0, wheatK = plotKind == 1 ? 1 : 0;
                float bank = (1 - SS(0.2f, 0.9f, h - EchoTerrain.WaterY)) * (1 - SS(RiverHalf(x, z) + 1, RiverHalf(x, z) + 3, RiverDist(x, z)));
                float rock = SS(28, 40, steep);
                float snow = SS(52, 62, h + nz * 14);
                Blend(w, LDirt, road); Blend(w, LCobble, plaza); Blend(w, LSoil, soil * (1 - road)); Blend(w, LWheat, wheatK * (1 - road)); Blend(w, LBank, bank);
                Blend(w, LRock, rock); Blend(w, LSnow, snow);
                float sum = 0; foreach (var v in w) sum += v;
                for (int k = 0; k < L; k++) a[j, i, k] = w[k] / sum;
            }
            td.SetAlphamaps(0, 0, a);
        }
        static void Blend(float[] w, int layer, float k) { if (k <= 0) return; for (int i = 0; i < w.Length; i++) w[i] *= 1 - k; w[layer] += k; }

        /// <summary>Field plot at (x, z): 0 none, 1 wheat, 2 tilled soil. A 4 x 3 grid in the farm rect, cut by the west road.</summary>
        static int FieldPlot(float x, float z)
        {
            if (!Farm.Contains(new Vector2(x, z)) || RoadDist(x, z) < 3f) return 0;
            float u = (x - Farm.xMin) / 11.5f, v = (z - Farm.yMin) / 13.3f;
            int i = (int)u, j = (int)v; if (u - i > 0.86f || v - j > 0.88f) return 0;   // grass balks between plots
            if (i == 2 && j == 2) return 0;   // the windmill's plot
            return (i * 7 + j * 3) % 5 == 1 ? 2 : 1;
        }

        // ------------------------------------------------------------------ procedural textures
        /// <summary>Skip an unchanged file and survive a locked one (Win32 error 1224 while Unity still maps the texture): a rebuild must not die on it.</summary>
        static void SafeWrite(string path, byte[] png)
        {
            try { if (!File.Exists(path) || !System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), png)) File.WriteAllBytes(path, png); }
            catch (IOException e) { UnityEngine.Debug.LogWarning($"[ValleyMap] {path} locked, kept the existing file: {e.Message}"); }
        }

        static Texture2D Tex(string name, int n, Func<int, int, Color> px, bool alpha = false)
        {
            var t = new Texture2D(n, n, alpha ? TextureFormat.RGBA32 : TextureFormat.RGB24, false);
            var c = new Color[n * n]; for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) c[y * n + x] = px(x, y);
            t.SetPixels(c); t.Apply();
            var path = $"{Dir}/Textures/{name}.png"; SafeWrite(path, t.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.wrapMode = alpha ? TextureWrapMode.Clamp : TextureWrapMode.Repeat; ti.mipmapEnabled = true; ti.alphaIsTransparency = alpha; ti.isReadable = alpha;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        static Color Mix(Color a, Color b, float t, float shade) { var c = Color.Lerp(a, b, Mathf.Clamp01(t)); return new Color(Mathf.Max(0, c.r * (1 + shade)), Mathf.Max(0, c.g * (1 + shade)), Mathf.Max(0, c.b * (1 + shade))); }

        /// <summary>Tileable value noise on a 512 texture: `cells` lattice cells across.</summary>
        static float Pn(float x, float y, float cells)
        {
            int P = Mathf.Max(1, Mathf.RoundToInt(cells)); float u = x / 512f * P, v = y / 512f * P;
            int i = Mathf.FloorToInt(u), j = Mathf.FloorToInt(v); float fu = u - i, fv = v - j; fu = fu * fu * (3 - 2 * fu); fv = fv * fv * (3 - 2 * fv);
            float Hh(int a, int b) { a = ((a % P) + P) % P; b = ((b % P) + P) % P; return Mathf.Abs(Mathf.Sin(a * 127.1f + b * 311.7f) * 43758.5453f) % 1f; }
            return Mathf.Lerp(Mathf.Lerp(Hh(i, j), Hh(i + 1, j), fu), Mathf.Lerp(Hh(i, j + 1), Hh(i + 1, j + 1), fu), fv);
        }
        static float Speck(int x, int y, float p) => Mathf.Abs(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f) % 1f < p ? 1 : 0;
        static float Crack(int x, int y) => Mathf.Clamp01(1 - Mathf.Abs(Pn(x, y, 6) - 0.5f) * 30);

        static Color Cobble(int x, int y)
        {
            const int G = 8; float cell = 512f / G; float d1 = 1e9f, d2 = 1e9f; int id = 0;
            int ci = (int)(x / cell), cj = (int)(y / cell);
            for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
            {
                int i = ci + di, j = cj + dj, wi = (i + G) % G, wj = (j + G) % G;
                float jx = Mathf.Abs(Mathf.Sin(wi * 12.9f + wj * 78.2f) * 43758.5f) % 1f, jy = Mathf.Abs(Mathf.Sin(wi * 39.3f + wj * 11.1f) * 24634.6f) % 1f;
                float px = (i + 0.2f + 0.6f * jx) * cell, py = (j + 0.2f + 0.6f * jy) * cell, d = (px - x) * (px - x) + (py - y) * (py - y);
                if (d < d1) { d2 = d1; d1 = d; id = wi * 31 + wj; } else if (d < d2) d2 = d;
            }
            float edge = Mathf.Sqrt(d2) - Mathf.Sqrt(d1), tone = Mathf.Abs(Mathf.Sin(id * 7.13f)) % 1f;
            var stone = Color.Lerp(new Color(0.6f, 0.56f, 0.5f), new Color(0.76f, 0.72f, 0.64f), tone) * (0.92f + Pn(x, y, 32) * 0.16f);
            return edge < 5 ? new Color(0.36f, 0.33f, 0.3f) : stone;
        }

        // ------------------------------------------------------------------ river
        static void RiverMesh() { RiverStrip(river, "River"); RiverStrip(trib, "Creek"); }
        static void RiverStrip(List<Vector2> river, string nm)
        {
            var vs = new List<Vector3>(); var uv = new List<Vector2>(); var tris = new List<int>(); float along = 0;
            for (int i = 0; i < river.Count; i++)
            {
                var p = river[i]; var d = (i < river.Count - 1 ? river[i + 1] - p : p - river[i - 1]).normalized; var nrm = new Vector2(-d.y, d.x);
                if (i > 0) along += Vector2.Distance(river[i - 1], p);
                float w = RiverHalf(p.x, p.y) + 2.5f;
                vs.Add(new Vector3(p.x - nrm.x * w, EchoTerrain.WaterY, p.y - nrm.y * w)); vs.Add(new Vector3(p.x + nrm.x * w, EchoTerrain.WaterY, p.y + nrm.y * w));
                uv.Add(new Vector2(0, along)); uv.Add(new Vector2(1, along));
                if (i > 0) { int b = i * 2; tris.AddRange(new[] { b - 2, b, b - 1, b - 1, b, b + 1 }); }
            }
            var m = new Mesh { name = "River", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(vs); m.SetUVs(0, uv); m.SetTriangles(tris, 0); m.RecalculateNormals(); m.RecalculateBounds();
            EchoBuilder.SaveAsset(m, $"{Dir}/{nm}.asset");
            var mat = new Material(Shader.Find("Echo/River")); EchoBuilder.SaveAsset(mat, $"{Dir}/{nm}.mat");
            var go = new GameObject(nm); go.transform.SetParent(root);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------------ placement
        enum Col { None, Box, Trunk, Deck }


        /// <summary>Solid props (houses, stalls, carts, boulders) never sit on a road: slide them along the road's distance gradient until their
        /// footprint (radius r) clears the paved strip. Small things (lamps, barrels) and the plaza ring are left where they were put.</summary>
        static (float, float) OffRoad(float x, float z, float r)
        {
            if (r < 0.9f || Vector2.Distance(new Vector2(x, z), Plaza) < PlazaR + 1.5f) return (x, z);
            float need = 2.3f + r;
            for (int it = 0; it < 14; it++)
            {
                float d = RoadDist(x, z); if (d >= need) break;
                var g = new Vector2(RoadDist(x + 0.5f, z) - RoadDist(x - 0.5f, z), RoadDist(x, z + 0.5f) - RoadDist(x, z - 0.5f));
                if (g.sqrMagnitude < 1e-6f) break;
                g.Normalize(); float m = Mathf.Min(need - d + 0.1f, 3f); x += g.x * m; z += g.y * m;
            }
            return (x, z);
        }

        static Bounds BoundsInRoot(GameObject prefab)
        {
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var bounds = new Bounds(); bool hasBounds = false;
            foreach (var renderer in renderers)
            {
                if (!renderer) continue;
                var world = renderer.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        (corner & 1) == 0 ? world.min.x : world.max.x,
                        (corner & 2) == 0 ? world.min.y : world.max.y,
                        (corner & 4) == 0 ? world.min.z : world.max.z);
                    var local = prefab.transform.InverseTransformPoint(point);
                    if (!hasBounds) { bounds = new Bounds(local, Vector3.zero); hasBounds = true; }
                    else bounds.Encapsulate(local);
                }
            }
            return hasBounds ? bounds : new Bounds(Vector3.zero, Vector3.one);
        }

        /// <summary>Places a kit piece ("group/name") at (x, z) facing `face` degrees (0 = its front looks north, 180 = south, at the
        /// camera), on the lowest ground under its footprint so it never floats.</summary>
        static readonly List<Vector2> trainSpots = new();
        static GameObject Put(string id, float x, float z, float face, Transform parent, float scale = K, Col col = Col.Box, float block = -1)
        {
            var pf = ValleyKit.Kit(id); if (!pf) return null;
            var b = BoundsInRoot(pf);
            bool measuredProp = id == "村庄/13_铁箍木桶" || id == "村庄/17_暖光街道灯柱";
            float modelScale = measuredProp ? scale / K : scale;
            var g = (GameObject)PrefabUtility.InstantiatePrefab(pf, parent);
            g.transform.localScale = Vector3.one * modelScale; g.transform.rotation = Quaternion.Euler(0, face, 0);
            float ex = Mathf.Max(b.extents.x, b.extents.z) * modelScale * 0.7f;
            if (col == Col.Box && block != 0) (x, z) = OffRoad(x, z, Mathf.Max(b.extents.x, b.extents.z) * modelScale * 0.88f);
            float y = col == Col.Trunk ? H(x, z) : Mathf.Min(H(x, z), Mathf.Min(Mathf.Min(H(x - ex, z - ex), H(x + ex, z - ex)), Mathf.Min(H(x - ex, z + ex), H(x + ex, z + ex))));
            g.transform.position = new Vector3(x, Mathf.Max(y, col == Col.Deck ? EchoTerrain.WaterY : -100f) - 0.04f, z);
            switch (col)
            {
                case Col.Box: { var c = g.AddComponent<BoxCollider>(); c.center = b.center; c.size = new Vector3(b.size.x * 0.88f, b.size.y, b.size.z * 0.88f); break; }
                case Col.Trunk: { var c = g.AddComponent<BoxCollider>(); c.center = new Vector3(0, 1.5f, 0); c.size = new Vector3(0.7f, 3, 0.7f); break; }
                case Col.Deck: g.AddComponent<MeshCollider>().sharedMesh = pf.GetComponent<MeshFilter>().sharedMesh; break;
            }
            if (block != 0) blocked.Add((new Vector2(x, z), block > 0 ? block : Mathf.Max(b.extents.x, b.extents.z) * modelScale));
            return g;
        }
        /// <summary>A scanned boulder (or a mossy cluster) at (x, z); `k` scales the lot.</summary>
        static void PutRock(float x, float z, Transform t, float k)
        {
            int i = rng.Next(7);
            var (id, s) = i switch { 0 or 1 => ("Nature/rock_07", 2.2f), 2 => ("Nature/rock_09", 2.6f), 3 => ("Nature/stone_01", 2.4f), 4 => ("Nature/rock_09", 3.4f), 5 => ("Nature/rock_moss_set_01", 0.75f), _ => ("Nature/rock_moss_set_02", 0.8f) };
            Put(id, x, z, R(0, 360), t, s * k * R(0.8f, 1.25f), id.Contains("moss") ? Col.None : Col.Box);
        }
        static float Face(float x, float z, Vector2 to) => Mathf.Atan2(to.x - x, to.y - z) * Mathf.Rad2Deg;
        static Transform Group(string name) { var t = new GameObject(name).transform; t.SetParent(root); return t; }
        static float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        static void Lamp(GameObject g, float height)
        {
            if (!g) return;
            foreach (var child in g.GetComponentsInChildren<Transform>(true))
                if (child != g.transform && child.name.IndexOf("lampglow", System.StringComparison.OrdinalIgnoreCase) >= 0) return;
            var glow = new GameObject("LampGlow").transform;
            glow.SetParent(g.transform, false);
            glow.localPosition = Vector3.up * height;
        }

        static void Inspect(Transform parent, string id, string title, Vector3 p, float r)
        {
            var g = new GameObject("inspect_" + id); g.transform.SetParent(parent); g.transform.position = new Vector3(p.x, H(p.x, p.z), p.z);
            var it = g.AddComponent<EchoInteractable>(); it.id = id; it.title = title; it.verb = "调查"; it.radius = r; it.promptHeight = 2.2f;
        }

        // ------------------------------------------------------------------ 01 雾灯村
        static void Village()
        {
            var t = Group("01_雾灯村");
            Put("地标/06_公共魔法水泉", 0, 0, 180, t, 1.4f);
            Inspect(t, "fountain", "雾灯水泉", new Vector3(0, 0, 0), 4f);
            foreach (var (x, z) in new[] { (-7f, 6.5f), (7f, 6.5f), (-7.5f, -6.5f), (7.5f, -6.5f) }) Lamp(Put("地标/01_雾灯柱", x, z, Face(x, z, Plaza), t), 3.9f);
            // houses face the plaza; the chapel closes the view to the north
            Put("村庄/07_石砌礼拜堂", 0, 24, 180, t, 1.8f);
            Inspect(t, "chapel", "礼拜堂", new Vector3(0, 0, 12.2f), 2.6f);
            foreach (var (id, x, z) in new[]
            {
                ("村庄/04_双层木梁民居", -13.5f, 9f), ("村庄/05_乡村面包房", -15.5f, -3.5f), ("村庄/02_石砌灰泥小屋", -12.5f, -15f),
                ("村庄/06_药剂师小屋", 12.5f, -11f), ("地标/03_旅舍", 13f, 13f), ("村庄/01_木梁茅草小屋", -25f, 6f),
                ("地标/07_冒险者公会", -23f, 21f), ("村庄/06_药剂师小屋", -9f, 29f), ("村庄/01_木梁茅草小屋", 9f, 29f), ("村庄/04_双层木梁民居", -26f, -12f),
            })
            {   // real spacing: houses drift apart with distance from the plaza and stand 1.25x taller next to the 2.3 m sprites (east side stays off the river)
                float f = 1f + 0.55f * SS(10, 30, Mathf.Sqrt(x * x + z * z)), nx = x > 0 ? x * (1f + 0.1f * (f - 1f) / 0.55f) : x * f, nz = z * f;
                Put(id, nx, nz, Face(nx, nz, Plaza) + R(-8, 8), t, K * 1.25f);
            }
            Put("村庄/09_村庄瞭望塔", -33f, -3f, 120, t);
            // plaza and street life
            Put("村庄/10_乡村集市场摊", -5f, -10f, 175, t); Put("村庄/10_乡村集市场摊", 5.5f, -10.5f, 190, t);
            Put("村庄/11_石砌茅草水井", -12f, 18f, 160, t); Inspect(t, "well", "水井", new Vector3(-12f, 0, 18f), 2.8f);
            Put("村庄/19_木制长椅", 9.5f, 1.5f, -90, t); Put("村庄/19_木制长椅", -9.8f, 3.2f, 90, t);
            Put("村庄/24_手泵石水槽", 5.5f, 11f, 200, t);
            Put("村庄/18_空白木路牌", -18f, -1.5f, 150, t); Inspect(t, "sign", "路牌", new Vector3(-18f, 0, -1.5f), 2.2f);
            Put("道具/19_告示牌_a", 9.5f, -4.5f, -70, t);
            Put("村庄/23_带棚柴薪架", -29.5f, 8.5f, 100, t);
            Put("道具/21_晾衣架", -18.5f, 14.5f, 140, t);
            foreach (var (id, x, z, f) in new[]
            {
                ("村庄/13_铁箍木桶", -11.5f, -7.5f, 0f), ("道具/16_木桶堆", -11f, -9.5f, 30f), ("道具/13_麻袋堆", -10f, 2.8f, 0f),
                ("村庄/14_加固货箱", 8.2f, 7.2f, 20f), ("道具/17_木板条箱叠", 9.6f, 8.8f, -15f), ("道具/14_陶罐_a", 7.6f, -8f, 0f),
                ("村庄/12_木制手推车", -20.5f, -8f, 70f), ("道具/15_干草垛_a", -30f, -9f, 0f), ("道具/18_圆木桌椅", 17f, 8f, 0f),
            })
                Put(id, x, z, f, t);
            // street lamps along the roads, flower beds against the houses
            foreach (var (x, z) in new[] { (-24f, -5.5f), (13.5f, -0.5f), (2.5f, -20f), (-3.5f, 22f), (-37f, -13f) }) Lamp(Put("村庄/17_暖光街道灯柱", x, z, Face(x, z, Plaza), t), 3.3f);
            // garden fences
            foreach (var (x, z, f) in new[] { (-20.5f, 13f, 90f), (-20.5f, 8f, 90f), (-31f, 12f, 0f), (17f, -15f, 60f), (-17f, -19.5f, 0f) })
                Put("村庄/15_村庄围栏段", x, z, f, t);
            foreach (var (x, z) in new[] { (-3f, 25f), (19f, -20f), (-18f, -22f), (16f, 23f), (-31f, 18f) })
                Put("Nature/tree_b" + rng.Next(4), x, z, R(0, 360), t, R(0.55f, 0.75f), Col.Trunk, 2.5f);
            Put("村庄/21_古代石神龛", -7.5f, 44f, 180, t);
            blocked.Add((Plaza, PlazaR));
        }

        // ------------------------------------------------------------------ 02 风车农田
        static void FarmLand()
        {
            var t = Group("02_风车农田");
            Put("地标/02_雾灯谷风车", -39f, -30.5f, 160, t, 1.5f);
            Inspect(t, "windmill", "雾灯谷风车", new Vector3(-39f, 0, -25f), 5f);
            Put("村庄/08_木构谷仓", -15.5f, -36f, -70, t);
            Put("村庄/03_宽敞农庄", -56f, -13f, 175, t);
            Put("村庄/12_木制手推车", -20f, -28f, 30, t);
            Put("道具/15_干草垛_a", -19.5f, -42.5f, 0, t); Put("道具/15_干草垛_b", -22f, -44.5f, 40, t); Put("道具/15_干草垛_a", -47f, -12f, 10, t);
            Put("道具/13_麻袋堆", -36f, -26.5f, 0, t); Put("道具/16_木桶堆", -50f, -11f, 0, t);
            // fences along the farm's outer edges, haystacks in the stubble
            for (float x = Farm.xMin + 2; x < Farm.xMax - 2; x += 4.6f) Put("村庄/15_村庄围栏段", x, Farm.yMin - 1.2f, 0, t, 1.2f);
            for (float z = Farm.yMin + 2; z < Farm.yMax - 6; z += 4.6f) Put("村庄/15_村庄围栏段", Farm.xMin - 1.2f, z, 90, t, 1.2f);
            for (int k = 0; k < 10; k++)
            {
                float x = R(Farm.xMin, Farm.xMax), z = R(Farm.yMin, Farm.yMax);
                if (FieldPlot(x, z) == 2) Put("道具/15_干草垛_" + "ab"[rng.Next(2)], x, z, R(0, 360), t, K * 0.9f);
            }
            Lamp(Put("地标/01_雾灯柱", -31f, -20f, 30, t), 3.9f);
        }

        // ------------------------------------------------------------------ 03 河畔草甸
        // ------------------------------------------------------------------ north cliff and the observation tower
        static void Cliffs()
        {
            var t = Group("07_北部崖壁");
            for (float x = -115; x <= 105; x += R(5f, 8f))
            {
                float z0 = CliffZ(x) - 30, hf = H(x, z0), zf = z0, zt = z0 + 60; bool foot = false;
                for (float z = z0; z < z0 + 90; z += 0.5f)
                {
                    float h = H(x, z) - hf;
                    if (!foot && h > 2f) { zf = z; foot = true; }
                    if (foot && h > 10f) { zt = z; break; }
                }
                if (!foot || RoadDist(x, zf) < 13 || RoadDist(x, zt) < 13 || RiverDist(x, zf) < 8) continue;
                Put("Nature/rock_face_0" + (rng.Next(2) + 1), x, zf + 1.5f, R(160, 200), t, R(3.4f, 4.4f), Col.None, 0);
                // upper courses: set into the slope at the height where it crosses 3.5, 7.5, 11.5 m above the foot, front sticking out a little
                foreach (float hh in new[] { 3.5f, 7.5f, 11.5f })
                {
                    float zc = zf; for (float z = zf; z < zf + 60; z += 0.5f) if (H(x, z) - hf > hh) { zc = z; break; }
                    var g = Put("Nature/rock_face_0" + (rng.Next(2) + 1), x + R(-3, 3), zc + 2.8f, R(155, 205), t, R(2.6f, 3.4f), Col.None, 0);
                    if (g) g.transform.position = new Vector3(g.transform.position.x, hf + hh - 2.4f, g.transform.position.z);
                }
                if (rng.NextDouble() < 0.5) PutRock(x + R(-4, 4), zf - R(1, 4), t, 1.8f);
            }
            // 旧观测塔 on its knoll at the end of the north road
            var tw = Put("Nature/obs_tower", -12f, 86f, 20f, t, 1f, Col.None, 7f);
            if (tw) { var cc = tw.AddComponent<CapsuleCollider>(); cc.center = new Vector3(0, 7, 0); cc.radius = 4.5f; cc.height = 14; }
            for (int i = 0; i < 9; i++) PutRock(-12f + R(-14, 14), 86f + R(-14, 12), t, 1.2f);
        }

        static void Meadow()
        {
            var t = Group("03_河畔草甸");
            Put("村庄/22_风化古拱门", 57f, -22f, 200, t);
            Put("地标/24_共鸣晶簇", 53f, -30f, 0, t, 1.2f);
            Put("地标/04_古道入口标石", 62f, -9f, 230, t);
            for (int k = 0; k < 26; k++)
            {
                float x = R(28, 66), z = R(-46, 30); if (RiverDist(x, z) < 8 || RoadDist(x, z) < 3) continue;
                var pick = rng.Next(3);
                if (pick == 0) PutRock(x, z, t, 1f);
                else Put("Nature/bush_" + rng.Next(3), x, z, R(0, 360), t, R(0.8f, 1.2f), Col.None);
            }
            // a traveller's rest stop by the east road, groves, wildflower beds, stumps and rubble: the meadow was a bare lawn
            Put("地标/10_商队凉棚", 52f, -17.5f, 160, t); Put("村庄/12_木制手推车", 47.5f, -16f, 100, t); Put("村庄/13_铁箍木桶", 55.5f, -15.5f, 0, t);
            Put("道具/13_麻袋堆", 56f, -19f, 20, t); Put("道具/15_干草垛_b", 48f, -19.5f, 40, t);
            var herbs = new[] { new Vector2(39, -9), new Vector2(49, 5), new Vector2(45, -27) };
            bool Free(float x, float z, float gap = 3f)
            {
                if (RiverDist(x, z) < 8 || RoadDist(x, z) < gap || Vector2.Distance(new Vector2(x, z), new Vector2(52, -17.5f)) < 7) return false;
                foreach (var h in herbs) if (Vector2.Distance(h, new Vector2(x, z)) < 4) return false;
                return true;
            }
            foreach (var (cx, cz) in new[] { (34f, 14f), (60f, 20f), (38f, -38f), (60f, -36f), (66f, -2f) })
                for (int k = 0, placed = 0; k < 30 && placed < 6; k++)
                {
                    float a2 = R(0, 6.283f), r = R(1.5f, 7f), x = cx + Mathf.Cos(a2) * r, z = cz + Mathf.Sin(a2) * r; if (!Free(x, z, 4f)) continue;
                    Put("Nature/tree_b" + rng.Next(4), x, z, R(0, 360), t, R(0.55f, 0.8f), Col.Trunk, 2.5f); placed++;
                    if (rng.NextDouble() < 0.5) Put("Nature/bush_" + rng.Next(3), x + R(-2, 2), z + R(-2, 2), R(0, 360), t, R(0.7f, 1f), Col.None);
                }
            foreach (var id in new[] { "道具/07_树桩与原木", "道具/09_碎石堆", "道具/03_枯树", "道具/07_树桩与原木", "道具/09_碎石堆" })
                for (int k = 0; k < 4; k++) { float x = R(28, 66), z = R(-46, 30); if (Free(x, z)) { Put(id, x, z, R(0, 360), t, K * R(0.85f, 1.15f), id.Contains("枯树") ? Col.Trunk : Col.Box); break; } }
            // training stumps (the slash's first targets, F): three spots in the open meadow, clear of every placed solid, road and river
            {
                int made = 0;
                for (float r = 0; r < 14 && made < 3; r += 1.5f)
                    for (float a2 = 0; a2 < 360 && made < 3; a2 += 20)
                    {
                        float x = 42 + Mathf.Cos(a2 * Mathf.Deg2Rad) * r, z = -3 + Mathf.Sin(a2 * Mathf.Deg2Rad) * r;
                        if (!Free(x, z, 4.5f)) continue;
                        bool clear = true; foreach (var (bp, br) in blocked) if (Vector2.Distance(bp, new Vector2(x, z)) < br + 3.2f) { clear = false; break; }
                        foreach (var pt in trainSpots) if (Vector2.Distance(pt, new Vector2(x, z)) < 3.5f) clear = false;
                        if (!clear) continue;
                        trainSpots.Add(new Vector2(x, z)); made++;
                        var st = Put("道具/07_树桩与原木", x, z, 0, t, K * 1.4f, Col.Box); if (st) { st.name = "训练桩"; st.AddComponent<EchoTarget>(); }
                    }
            }
            // a campfire at the rest stop (water magic puts it out) and light barrels / crates near the stumps (water shoves them)
            {
                var cf = new GameObject("篝火"); cf.transform.SetParent(t); cf.transform.position = new Vector3(50.5f, H(50.5f, -23.5f), -23.5f); cf.AddComponent<EchoFire>();
                for (int k = 0; k < 7; k++) { float ang = k * 51.4f * Mathf.Deg2Rad; Put("Nature/stone_01", 50.5f + Mathf.Cos(ang) * 0.85f, -23.5f + Mathf.Sin(ang) * 0.85f, R(0, 360), t, 0.5f, Col.None, 0); }
                blocked.Add((new Vector2(50.5f, -23.5f), 1.4f));
                int made = 0; var ids = new[] { "村庄/13_铁箍木桶", "道具/14_加固货箱", "村庄/13_铁箍木桶", "道具/14_加固货箱", "村庄/13_铁箍木桶" };
                for (float r = 3; r < 16 && made < ids.Length; r += 1.5f)
                    for (float a2 = 0; a2 < 360 && made < ids.Length; a2 += 25)
                    {
                        float x = 40 + Mathf.Cos(a2 * Mathf.Deg2Rad) * r, z = 4 + Mathf.Sin(a2 * Mathf.Deg2Rad) * r;
                        if (!Free(x, z, 4f)) continue;
                        bool clear = true; foreach (var (bp, br) in blocked) if (Vector2.Distance(bp, new Vector2(x, z)) < br + 1.8f) { clear = false; break; }
                        foreach (var pt in trainSpots) if (Vector2.Distance(pt, new Vector2(x, z)) < 2.8f) clear = false;
                        if (!clear) continue;
                        var pg = Put(ids[made], x, z, R(0, 360), t, K * 0.8f, Col.Box); if (pg) { pg.name = "轻物_" + made; pg.AddComponent<EchoPushable>(); trainSpots.Add(new Vector2(x, z)); made++; }
                    }
            }
            // echo herbs: glowing pickups for the first quest
            foreach (var (x, z) in new[] { (39f, -9f), (49f, 5f), (45f, -27f) })
            {
                var g = new GameObject("echo_herb"); g.transform.SetParent(t); g.transform.position = new Vector3(x, H(x, z), z);
                var l = new GameObject("herb_glow").AddComponent<Light>(); l.transform.SetParent(g.transform, false); l.transform.localPosition = Vector3.up * 0.9f;
                l.type = LightType.Point; l.color = new Color(0.4f, 1f, 0.9f); l.range = 4.5f; l.intensity = 2.6f; l.shadows = LightShadows.None;
                var it = g.AddComponent<EchoInteractable>(); it.id = "herb"; it.pickupCounter = "herb"; it.pickupFlag = "herbs_done"; it.pickupName = "回响草"; it.pickupGoal = 3; it.promptHeight = 1.6f;
            }
        }

        /// <summary>The kit bridges are stepped arches with parapets: ray-casting the mesh gives 0.5 m ledges and parapet tops, which the walker
        /// (rightly) refuses. So the walkable surface is a smooth ribbon on WalkLayer laid along the bridge's long axis (the kit's x), following
        /// the deck height along its centre line and blending into the bank at both ends; the bridge mesh itself stays solid on a normal layer so
        /// the parapets still block sideways.</summary>
        static void Walkway(GameObject bridge)
        {
            if (!bridge) return;
            var mc = bridge.GetComponent<MeshCollider>(); if (!mc) return;
            Physics.SyncTransforms();
            var lb = mc.sharedMesh.bounds; var tr = bridge.transform;
            float len = lb.size.x * tr.localScale.x; var c3 = tr.TransformPoint(lb.center);
            var axis = new Vector2(tr.right.x, tr.right.z).normalized; var perp = new Vector2(-axis.y, axis.x); var c = new Vector2(c3.x, c3.z);
            const float step = 0.25f, half = 1.0f, ramp = 2.5f;
            int n = Mathf.CeilToInt((len + 2 * ramp) / step) + 1; var ys = new float[n]; var ps = new Vector2[n]; var raw = new float[n];
            for (int i = 0; i < n; i++)
            {
                float u = -len / 2 - ramp + i * step; ps[i] = c + axis * u; float g = H(ps[i].x, ps[i].y);
                raw[i] = mc.Raycast(new Ray(new Vector3(ps[i].x, mc.bounds.max.y + 3, ps[i].y), Vector3.down), out var hit, 20f) ? hit.point.y : g;
            }
            for (int i = 0; i < n; i++)   // smooth the stepped deck over ~1.5 m, then never dip below the bank
            {
                float sum = 0; int k = 0; for (int j = Mathf.Max(0, i - 6); j <= Mathf.Min(n - 1, i + 6); j++) { sum += raw[j]; k++; }
                ys[i] = Mathf.Max(sum / k, H(ps[i].x, ps[i].y)) + 0.02f;
            }
            var vs = new List<Vector3>(); var tris = new List<int>();
            for (int i = 0; i < n; i++)
            {
                vs.Add(new Vector3(ps[i].x - perp.x * half, ys[i], ps[i].y - perp.y * half)); vs.Add(new Vector3(ps[i].x + perp.x * half, ys[i], ps[i].y + perp.y * half));
                if (i > 0) { int b = i * 2; tris.AddRange(new[] { b - 2, b - 1, b, b - 1, b + 1, b }); }
            }
            var m = new Mesh { name = bridge.name + "_walk" }; m.SetVertices(vs); m.SetTriangles(tris, 0); m.RecalculateNormals(); m.RecalculateBounds(); EchoBuilder.SaveAsset(m, $"{Dir}/Walk_{walkways.Count}.asset");
            var go = new GameObject("walkway"); go.transform.SetParent(bridge.transform.parent, true);
            go.AddComponent<MeshCollider>().sharedMesh = m; go.layer = EchoTerrain.WalkLayer;
            walkways.Add(go);
            // the bridge mesh stops being a collider (its deck ends would snag the walker); two solid rails along the sides replace its parapets
            UnityEngine.Object.DestroyImmediate(mc);
            float lo = float.MaxValue, hi = float.MinValue; foreach (var y in ys) { lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
            var rot = Quaternion.LookRotation(new Vector3(axis.x, 0, axis.y));
            foreach (float side in new[] { -1f, 1f })
            {
                var r = new GameObject("rail"); r.transform.SetParent(bridge.transform.parent, true); r.layer = 8;
                var mid = c + perp * (side * (half + 0.85f));
                r.transform.SetPositionAndRotation(new Vector3(mid.x, (lo + hi) / 2 + 0.55f, mid.y), rot);
                r.AddComponent<BoxCollider>().size = new Vector3(0.5f, hi - lo + 1.5f, len);
            }
        }
        static readonly List<GameObject> walkways = new(), bridgeSolids = new();

        // ------------------------------------------------------------------ river furniture
        static void Riverside()
        {
            var t = Group("河岸");
            // bridges span east-west across the north-south river: their long axis is the kit's x
            Walkway(Put("村庄/20_低拱石桥", BridgePts[0].x, BridgePts[0].y, 0, t, 1.55f, Col.Deck));
            Inspect(t, "bridge", "石桥", new Vector3(BridgePts[0].x, 0, BridgePts[0].y), 3.5f);
            Walkway(Put("村庄/20_低拱石桥", BridgePts[1].x, BridgePts[1].y, 20, t, 1.55f, Col.Deck));
            Walkway(Put("道具/24_木桥", BridgePts[2].x, BridgePts[2].y, 17, t, 1.7f, Col.Deck));
            Put("水岸/22_水车", 22.5f, 13.5f, 90, t, 1.4f);
            Put("水岸/20_木码头", 16.8f, -21f, 90, t, K, Col.Deck); Put("水岸/21_小木船", 20.5f, -24f, 15, t, K, Col.None);
            // reeds and lilies along both banks
            for (int i = 2; i < river.Count - 2; i += 3)
            {
                if (rng.NextDouble() < 0.45) continue;
                var p = river[i]; var d = (river[i + 1] - p).normalized; var nrm = new Vector2(-d.y, d.x) * (rng.Next(2) == 0 ? 1 : -1);
                if (BridgeNear(p.x, p.y) < 7) continue;
                var q = p + nrm * (RiverHalf(p.x, p.y) + R(-0.6f, 0.8f));
                Put("水岸/23" + "abc"[rng.Next(3)] + "_芦苇与睡莲", q.x, q.y, R(0, 360), t, K, Col.None, 0);
            }
        }

        // ------------------------------------------------------------------ forest
        static void Forest()
        {
            var t = Group("林木");
            const float cell = 4.2f; int n = 0;
            for (float z = -Half + 4; z < Half - 4; z += cell)
                for (float x = -Half + 4; x < Half - 4; x += cell)
                {
                    float px = x + R(-1.6f, 1.6f), pz = z + R(-1.6f, 1.6f);
                    float h = H(px, pz); if (h > 70) continue;
                    float vill = Vector2.Distance(new Vector2(px, pz), Plaza);
                    float p = 0.55f + Fbm(px * 0.03f, pz * 0.03f) * 0.9f;                      // clumps and clearings
                    p *= SS(30, 44, vill);                                                    // the village is open
                    if (Farm.Contains(new Vector2(px, pz)) || (px > Farm.xMin - 6 && px < Farm.xMax + 8 && pz > Farm.yMin - 6 && pz < Farm.yMax + 4)) p *= 0.05f;
                    if (px > 26 && px < 68 && pz > -48 && pz < 32) p *= 0.12f;              // the meadow
                    p *= SS(3.5f, 6, RoadDist(px, pz)) * SS(RiverHalf(px, pz) + 1.5f, RiverHalf(px, pz) + 4, RiverDist(px, pz));
                    if (px < -60) p = Mathf.Max(p, 0.75f * SS(3.5f, 6, RoadDist(px, pz)));     // 鸣苔林地: dense
                    if (rng.NextDouble() > p) continue;
                    // no trees on cliff faces or in a footprint
                    if (Mathf.Abs(H(px + 1.5f, pz) - H(px - 1.5f, pz)) > 2.2f || Mathf.Abs(H(px, pz + 1.5f) - H(px, pz - 1.5f)) > 2.2f) continue;
                    bool hit = false; foreach (var (bp, br) in blocked) if (Vector2.Distance(bp, new Vector2(px, pz)) < br + 2.5f) { hit = true; break; }
                    if (hit) continue;
                    bool conifer = rng.NextDouble() < (h > 6 || px < -60 ? 0.7f : 0.3f);
                    Put(conifer ? "Nature/tree_c" + rng.Next(3) : "Nature/tree_b" + rng.Next(4), px, pz, R(0, 360), t, conifer ? R(0.75f, 1.05f) : R(0.5f, 0.8f), Col.Trunk, 1.6f);
                    n++;
                    if (rng.NextDouble() < 0.12) Put("Nature/bush_" + rng.Next(3), px + R(-3, 3), pz + R(-3, 3), R(0, 360), t, R(0.8f, 1.3f), Col.None, 0);
                    if (rng.NextDouble() < 0.05) PutRock(px + R(-3, 3), pz + R(-3, 3), t, 1.6f);
                }
            Debug.Log($"[Valley] trees {n}");
        }

        // ------------------------------------------------------------------ grass, wheat, flowers
        static void Details(TerrainData td)
        {
            var grass = Tex("detail_grass", 128, (x, y) => Blades(x, y, 11, new Color(0.38f, 0.56f, 0.2f), new Color(0.62f, 0.74f, 0.3f), false), true);
            var wheat = Tex("detail_wheat", 128, (x, y) => Blades(x, y, 8, new Color(0.74f, 0.58f, 0.24f), new Color(0.98f, 0.84f, 0.42f), true), true);
            var flower = Tex("detail_flower", 128, Flowers, true);
            Material M(string name, Texture2D tex, Color root, Color tip, float wind)
            {
                var m = new Material(Shader.Find("Echo/Grass")) { name = name }; m.SetTexture("_MainTex", tex); m.SetColor("_Root", root); m.SetColor("_Tip", tip); m.SetFloat("_Wind", wind);
                EchoBuilder.SaveAsset(m, $"{Dir}/{name}.mat"); return m;
            }
            // density map over the terrain: R grass, G wheat, B flowers (the runtime EchoGrass turns it into tufts)
            int n = 1024; var px = new Color32[n * n];
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float x = -Half + (i + 0.5f) * (Half * 2) / n, z = -Half + (j + 0.5f) * (Half * 2) / n;
                float h = H(x, z); if (h < EchoTerrain.WaterY + 0.25f || h > 40) continue;
                if (Mathf.Abs(H(x + 1, z) - H(x - 1, z)) > 1.2f || Mathf.Abs(H(x, z + 1) - H(x, z - 1)) > 1.2f) continue;
                if (RoadDist(x, z) < 2.2f || Vector2.Distance(new Vector2(x, z), Plaza) < PlazaR + 0.5f) continue;
                bool hit = false; foreach (var (bp, br) in blocked) if (br > 2f && Vector2.Distance(bp, new Vector2(x, z)) < br * 0.9f) { hit = true; break; }
                if (hit) continue;
                int plot = FieldPlot(x, z);
                if (plot == 1) { px[j * n + i] = new Color32(0, 255, 0, 255); continue; }
                if (plot == 2) continue;
                float nz = Fbm(x * 0.06f, z * 0.06f);
                bool meadow = x > 26 && x < 70 && z > -48 && z < 32;
                float gd = nz > -0.08f ? (meadow ? 1f : 0.55f) : 0.22f;
                float fl = rng.NextDouble() < (meadow ? 0.06f : 0.014f) * (1 + nz * 3) ? 1f : 0f;
                px[j * n + i] = new Color32((byte)(gd * 255), 0, (byte)(fl * 255), 255);
            }
            var dt = new Texture2D(n, n, TextureFormat.RGBA32, false, true); dt.SetPixels32(px); dt.Apply();
            var dpath = $"{Dir}/Textures/grass_density.png"; SafeWrite(dpath, dt.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(dt);
            AssetDatabase.ImportAsset(dpath);
            var ti = (TextureImporter)AssetImporter.GetAtPath(dpath); ti.sRGBTexture = false; ti.isReadable = true; ti.mipmapEnabled = false; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.filterMode = FilterMode.Point; ti.SaveAndReimport();
            var go = new GameObject("Grass"); go.transform.SetParent(root);
            var eg = go.AddComponent<EchoGrass>(); eg.density = AssetDatabase.LoadAssetAtPath<Texture2D>(dpath); eg.half = Half;
            eg.grass = M("Grass", grass, new Color(0.5f, 0.58f, 0.34f), new Color(1.05f, 1.05f, 0.85f), 0.12f);
            eg.wheat = M("Wheat", wheat, new Color(0.28f, 0.21f, 0.11f), new Color(0.56f, 0.44f, 0.24f), 0.16f);
            eg.flower = M("Flowers", flower, new Color(0.6f, 0.7f, 0.42f), Color.white, 0.1f);
        }

        /// <summary>A tuft of tapered blades on a transparent card; wheat gets ears on top.</summary>
        static Color Blades(int x, int y, int count, Color dark, Color light, bool ears)
        {
            float u = x / 128f, v = y / 128f; Color c = new Color(0, 0, 0, 0);
            for (int b = 0; b < count; b++)
            {
                float bx = 0.12f + 0.76f * ((b * 0.618f) % 1f), lean = (((b * 0.37f) % 1f) - 0.5f) * 0.25f, top = ears ? 0.95f : 0.6f + 0.38f * ((b * 0.71f) % 1f);
                float cx = bx + lean * v, wdt = 0.035f * (1 - v / top) + 0.004f;
                if (v < top && Mathf.Abs(u - cx) < wdt) c = Color.Lerp(dark, light, v / top);
                if (ears && v > 0.72f && v < 0.97f && Mathf.Abs(u - (bx + lean * 0.85f)) < 0.03f) c = Color.Lerp(light, new Color(1f, 0.92f, 0.6f), (v - 0.72f) * 3);
            }
            return c;
        }
        static Color Flowers(int x, int y)
        {
            var c = Blades(x, y, 5, new Color(0.34f, 0.52f, 0.2f), new Color(0.5f, 0.66f, 0.26f), false);
            Color[] petals = { new Color(1f, 0.95f, 0.85f), new Color(1f, 0.85f, 0.3f), new Color(0.95f, 0.55f, 0.7f), new Color(0.6f, 0.7f, 1f) };
            for (int k = 0; k < 4; k++)
            {
                float fx = 20 + k * 27 + (k % 2) * 6, fy = 70 + (k * 17) % 40;
                if ((x - fx) * (x - fx) + (y - fy) * (y - fy) < 60) c = petals[k];
            }
            return c;
        }

        static void SetLayer(Transform t, int layer) { t.gameObject.layer = layer; foreach (Transform c in t) SetLayer(c, layer); }
    }
}
