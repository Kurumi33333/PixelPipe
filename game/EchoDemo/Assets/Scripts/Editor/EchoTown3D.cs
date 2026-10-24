using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>3D scenery for the HD-2D comparison scene: houses assembled from the Kenney Fantasy Town Kit (CC0) wall
    /// modules plus a procedural gable roof, textured with AI-generated tileable pixel-art materials through
    /// Echo/PixelTriplanar. Kit meshes are split by the colour they sample from the kit's colormap, so every part gets a
    /// material class (plaster, stone, timber, ...) and all surfaces share one texel density with the sprites.</summary>
    public static class EchoTown3D
    {
        const string KitDir = "Assets/ThirdParty/KenneyFantasyTown", OutDir = "Assets/Echo/Kit3D", MatTexDir = "Assets/Echo/Materials";
        public const float S = 4f;   // one kit module (1 unit) = 4 world units: a storey is ~1.7x a character, a door ~1.35x

        public enum Cls { Plaster, Stone, Timber, WoodLight, RoofRed, RoofSlate, Flat }

        // kit colormap swatches -> material class (others fall back to Flat with a remapped vertex colour)
        static readonly (Color32 c, Cls k)[] Swatches =
        {
            (new Color32(160, 168, 201, 255), Cls.Plaster), (new Color32(255, 255, 255, 255), Cls.Plaster),
            (new Color32(134, 139, 161, 255), Cls.Stone),
            (new Color32(176, 96, 65, 255), Cls.Timber), (new Color32(154, 89, 66, 255), Cls.Timber), (new Color32(197, 130, 98, 255), Cls.Timber),
            (new Color32(241, 151, 108, 255), Cls.WoodLight), (new Color32(242, 191, 153, 255), Cls.WoodLight), (new Color32(238, 186, 136, 255), Cls.WoodLight), (new Color32(253, 228, 199, 255), Cls.WoodLight),
            (new Color32(207, 83, 79, 255), Cls.RoofRed), (new Color32(195, 73, 92, 255), Cls.RoofRed),
        };
        static readonly Dictionary<Color32, Color32> FlatRemap = new()
        {
            [new Color32(103, 148, 217, 255)] = new Color32(48, 60, 86, 255),     // window glass: dark blue
            [new Color32(208, 232, 255, 255)] = new Color32(120, 170, 205, 255),  // water / light glass
            [new Color32(79, 82, 96, 255)] = new Color32(58, 54, 60, 255),        // iron, dark trims
            [new Color32(56, 56, 61, 255)] = new Color32(40, 36, 42, 255),
        };

        static readonly Dictionary<Cls, Material> Mats = new();
        public static Material MatOf(Cls k) => Mats[k];
        static readonly Dictionary<string, (Mesh mesh, Material[] mats)> Cache = new();

        public static void Prepare()
        {
            Directory.CreateDirectory(OutDir); Directory.CreateDirectory(MatTexDir);
            AssetDatabase.Refresh();
            var cm = (TextureImporter)AssetImporter.GetAtPath($"{KitDir}/Textures/colormap.png");
            if (cm && !cm.isReadable) { cm.isReadable = true; cm.SaveAndReimport(); }
            foreach (var p in Directory.GetFiles(MatTexDir, "*.png"))
            {
                var ti = (TextureImporter)AssetImporter.GetAtPath(p.Replace('\\', '/'));
                ti.textureType = TextureImporterType.Default; ti.filterMode = FilterMode.Point; ti.mipmapEnabled = false;
                ti.wrapMode = TextureWrapMode.Repeat; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.npotScale = TextureImporterNPOTScale.None;
                ti.SaveAndReimport();
            }
            Mats.Clear(); Cache.Clear(); decorRng = new System.Random(5); ground = null; stairMat = null;
            foreach (Cls k in System.Enum.GetValues(typeof(Cls))) Mats[k] = MakeMat(k);
            Interior = new Material(Shader.Find("Echo/PixelTriplanar")); Interior.SetColor("_Color", new Color32(34, 26, 30, 255));
            AssetDatabase.CreateAsset(Interior, $"{OutDir}/mat_interior.mat");
        }
        static Material Interior;

        static Material MakeMat(Cls k)
        {
            var m = new Material(Shader.Find("Echo/PixelTriplanar"));
            string file = k switch { Cls.Plaster => "plaster", Cls.Stone => "stone", Cls.Timber => "timber", Cls.WoodLight => "wood_light", Cls.RoofRed => "roof_red", Cls.RoofSlate => "roof_slate", _ => null };
            var tex = file != null ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{MatTexDir}/{file}.png") : null;
            Color fallback = k switch
            {
                Cls.Plaster => new Color32(236, 222, 196, 255), Cls.Stone => new Color32(150, 150, 162, 255), Cls.Timber => new Color32(112, 72, 48, 255),
                Cls.WoodLight => new Color32(190, 142, 92, 255), Cls.RoofRed => new Color32(188, 82, 56, 255), Cls.RoofSlate => new Color32(72, 86, 116, 255), _ => Color.white,
            };
            if (tex) m.SetTexture("_MainTex", tex); else m.SetColor("_Color", fallback);
            if (k == Cls.Flat) m.SetFloat("_UseVertexColor", 1f);
            m.SetFloat("_Wrap", 0.45f);
            AssetDatabase.CreateAsset(m, $"{OutDir}/mat_{k}.mat");
            if (!tex && file != null) Debug.LogWarning($"[Echo3D] material texture {file}.png missing, flat colour used");
            return m;
        }

        // ---------------------------------------------------------------- kit pieces
        static Cls Classify(Color32 c, out Color32 flat)
        {
            int best = int.MaxValue; Cls k = Cls.Flat;
            foreach (var (s, kk) in Swatches)
            {
                int d = (c.r - s.r) * (c.r - s.r) + (c.g - s.g) * (c.g - s.g) + (c.b - s.b) * (c.b - s.b);
                if (d < best) { best = d; k = kk; }
            }
            flat = FlatRemap.TryGetValue(c, out var r) ? r : c;
            return best <= 60 ? k : Cls.Flat;
        }

        /// <summary>The kit mesh split into one submesh per material class (cached as an asset).</summary>
        public static (Mesh mesh, Material[] mats) Piece(string name)
        {
            if (Cache.TryGetValue(name, out var hit)) return hit;
            var src = AssetDatabase.LoadAllAssetsAtPath($"{KitDir}/{name}.obj").OfType<Mesh>().FirstOrDefault();
            if (!src) { Debug.LogWarning("[Echo3D] missing kit piece " + name); return (null, null); }
            var cmap = AssetDatabase.LoadAssetAtPath<Texture2D>($"{KitDir}/Textures/colormap.png");
            var v = src.vertices; var n = src.normals; var uv = src.uv; var tris = src.triangles;
            var cols = new Color32[v.Length];
            var byCls = new Dictionary<Cls, List<int>>();
            for (int i = 0; i < tris.Length; i += 3)
            {
                var u = (uv[tris[i]] + uv[tris[i + 1]] + uv[tris[i + 2]]) / 3f;
                Cls k; Color32 flat;
                if (u.x < 0 || u.x > 1 || u.y < 0 || u.y > 1) { k = Cls.Flat; flat = new Color32(84, 146, 192, 255); }   // tiled water surface
                else k = Classify((Color32)cmap.GetPixel((int)(u.x * cmap.width), (int)(u.y * cmap.height)), out flat);
                for (int j = 0; j < 3; j++) cols[tris[i + j]] = flat;
                if (!byCls.TryGetValue(k, out var list)) byCls[k] = list = new List<int>();
                list.AddRange(new[] { tris[i], tris[i + 1], tris[i + 2] });
            }
            var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = v; m.normals = n; m.colors32 = cols;
            var keys = byCls.Keys.OrderBy(k => k).ToArray();
            m.subMeshCount = keys.Length;
            for (int s = 0; s < keys.Length; s++) m.SetTriangles(byCls[keys[s]], s);
            m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, $"{OutDir}/{name}.asset");
            var res = (m, keys.Select(k => Mats[k]).ToArray());
            Cache[name] = res;
            return res;
        }

        /// <summary>Place a kit piece; it is rotated so that its outward side (the side its geometry sits on) faces `outward`.</summary>
        static Dictionary<Cls, Cls> Remap;   // material class swap for the building being assembled (e.g. plaster -> stone)

        static GameObject Place(Transform parent, string piece, Vector3 localPos, Vector3 outward, float scale = S, Cls? overrideAll = null)
        {
            var (mesh, mats) = Piece(piece);
            if (!mesh) return null;
            var g = new GameObject(piece); g.transform.SetParent(parent, false);
            var c = mesh.bounds.center; var baseOut = Mathf.Abs(c.x) >= Mathf.Abs(c.z) ? new Vector3(Mathf.Sign(c.x), 0, 0) : new Vector3(0, 0, Mathf.Sign(c.z));
            if (c.sqrMagnitude < 1e-4f) baseOut = Vector3.right;
            g.transform.localRotation = outward == Vector3.zero ? Quaternion.identity : Quaternion.Euler(0, Vector3.SignedAngle(baseOut, outward, Vector3.up), 0);
            g.transform.localPosition = localPos; g.transform.localScale = Vector3.one * scale;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = g.AddComponent<MeshRenderer>();
            r.sharedMaterials = overrideAll.HasValue ? Enumerable.Repeat(Mats[overrideAll.Value], mats.Length).ToArray()
                : Remap == null ? mats : mats.Select(m => Remap.Where(kv => Mats[kv.Key] == m).Select(kv => Mats[kv.Value]).FirstOrDefault() ?? m).ToArray();
            return g;
        }

        // ---------------------------------------------------------------- houses
        public class House
        {
            public string name = "house"; public float x, z; public int w = 2, d = 1, storeys = 1, door = 0;
            public bool timberUpper, chimney = true, gableFront, stone, inn; public Cls roof = Cls.RoofRed;   // stone: plaster walls become cut stone   // gableFront: turned 90 deg, gable + door face the camera
        }

        public static GameObject Build(Transform parent, House h)
        {
            float W = h.w * S, D = h.d * S;
            // pivot at the footprint centre; its front edge sits at z = h.z whichever way the house is turned
            var pivot = new GameObject(h.name).transform; pivot.SetParent(parent, false);
            pivot.position = new Vector3(h.x, EchoDemo.EchoTerrain.Plateau(h.x, h.z + 0.5f), h.z + (h.gableFront ? W : D) / 2f);
            Remap = h.stone ? new Dictionary<Cls, Cls> { [Cls.Plaster] = Cls.Stone } : null;
            pivot.rotation = Quaternion.Euler(0, h.gableFront ? -90 : 0, 0);
            var root = new GameObject("house").transform; root.SetParent(pivot, false);
            root.localPosition = new Vector3(-W / 2f, 0, -D / 2f);   // origin = front-left corner, front (eave side) faces local -z
            for (int st = 0; st < h.storeys; st++)
            {
                bool timber = h.timberUpper && st > 0; string wall = timber ? "wall-wood" : "wall";
                float y = st * S;
                for (int i = 0; i < h.w; i++)
                {
                    float cx = (i + 0.5f) * S;
                    string front = st == 0 && i == h.door ? wall + "-door" : wall + "-window-shutters";
                    Place(root, front, new Vector3(cx, y, S / 2f), Vector3.back);
                    if (!h.gableFront) Decor(root, h, new Vector3(cx, y, S / 2f), Vector3.back, st, front.EndsWith("-door"), i == 0 || i == h.w - 1);
                    Place(root, wall + (i % 2 == 0 ? "-window-small" : ""), new Vector3(cx, y, D - S / 2f), Vector3.forward);
                }
                for (int j = 0; j < h.d; j++)
                {
                    float cz = (j + 0.5f) * S;
                    string left = h.gableFront && st == 0 && j == h.d / 2 ? wall + "-door" : wall + (h.gableFront || (h.d > 1 && j == 0) ? "-window-shutters" : "");
                    Place(root, left, new Vector3(S / 2f, y, cz), Vector3.left);
                    if (h.gableFront) Decor(root, h, new Vector3(S / 2f, y, cz), Vector3.left, st, left.EndsWith("-door"), j == 0 || j == h.d - 1);
                    Place(root, wall + (j == h.d - 1 ? "-window-small" : ""), new Vector3(W - S / 2f, y, cz), Vector3.right);
                }
            }
            // dark interior so window and door openings read as rooms, not as holes to the other side
            var inside = GameObject.CreatePrimitive(PrimitiveType.Cube); inside.name = "interior";   // its box collider blocks walkers
            inside.transform.SetParent(root, false); inside.transform.localPosition = new Vector3(W / 2f, h.storeys * S / 2f, D / 2f);
            inside.transform.localScale = new Vector3(W - 0.9f, h.storeys * S - 0.05f, D - 0.9f);
            inside.GetComponent<MeshRenderer>().sharedMaterial = Interior;
            float top = h.storeys * S, rise = D / 2f * 0.95f;
            Roof(root, W, D, top, rise, h.roof, h.stone ? Cls.Stone : h.timberUpper ? Cls.Timber : Cls.Plaster);
            if (h.chimney) Place(root, "chimney", new Vector3(W * 0.72f, top + rise * (1f - Mathf.Abs(0.7f * D - D / 2f) / (D / 2f)) - 0.4f, D * 0.7f), Vector3.zero, S * 0.75f);   // base just under the back slope
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Remap = null;
            return pivot.gameObject;
        }

        /// <summary>Gable roof with the ridge along x: two slopes with overhang, eave fascia + barge boards, gable triangles.</summary>
        static void Roof(Transform root, float W, float D, float top, float rise, Cls roofMat, Cls gableMat)
        {
            float o = 0.6f, ox = 0.5f, th = 0.3f, k = rise / (D / 2f);
            var verts = new List<Vector3>(); var subs = new[] { new List<int>(), new List<int>(), new List<int>() }; // roof, wood, gable
            void Quad(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 d2) { int i = verts.Count; verts.AddRange(new[] { a, b, c, d2 }); subs[s].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 }); }
            void Tri(int s, Vector3 a, Vector3 b, Vector3 c) { int i = verts.Count; verts.AddRange(new[] { a, b, c }); subs[s].AddRange(new[] { i, i + 1, i + 2 }); }
            float x0 = -ox, x1 = W + ox, ze0 = -o, ze1 = D + o, zr = D / 2f, ye = top - o * k, yr = top + rise;
            Quad(0, new Vector3(x0, ye, ze0), new Vector3(x0, yr, zr), new Vector3(x1, yr, zr), new Vector3(x1, ye, ze0));       // front slope
            Quad(0, new Vector3(x1, ye, ze1), new Vector3(x1, yr, zr), new Vector3(x0, yr, zr), new Vector3(x0, ye, ze1));       // back slope
            Quad(1, new Vector3(x0, ye - th, ze0), new Vector3(x0, ye, ze0), new Vector3(x1, ye, ze0), new Vector3(x1, ye - th, ze0)); // front fascia
            Quad(1, new Vector3(x1, ye - th, ze1), new Vector3(x1, ye, ze1), new Vector3(x0, ye, ze1), new Vector3(x0, ye - th, ze1));
            foreach (var (xe, sgn) in new[] { (x0, -1f), (x1, 1f) })                                                         // barge boards
            {
                var a = new Vector3(xe, ye, ze0); var b = new Vector3(xe, yr, zr); var c = new Vector3(xe, ye, ze1); var dn = new Vector3(0, -th, 0);
                if (sgn < 0) { Quad(1, a + dn, b + dn, b, a); Quad(1, b + dn, c + dn, c, b); }
                else { Quad(1, a, b, b + dn, a + dn); Quad(1, b, c, c + dn, b + dn); }
            }
            Tri(2, new Vector3(0.01f, top, D), new Vector3(0.01f, yr, zr), new Vector3(0.01f, top, 0));                       // gable ends
            Tri(2, new Vector3(W - 0.01f, top, 0), new Vector3(W - 0.01f, yr, zr), new Vector3(W - 0.01f, top, D));
            var m = new Mesh { name = "roof" }; m.SetVertices(verts); m.subMeshCount = 3;
            for (int s = 0; s < 3; s++) m.SetTriangles(subs[s], s);
            m.RecalculateNormals(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/roof.asset"));
            var g = new GameObject("roof"); g.transform.SetParent(root, false);
            g.AddComponent<MeshFilter>().sharedMesh = m;
            g.AddComponent<MeshRenderer>().sharedMaterials = new[] { Mats[roofMat], Mats[Cls.Timber], Mats[gableMat] };
        }

        public static GameObject Fountain(Transform parent, float x, float z)
        {
            var root = new GameObject("fountain3d").transform; root.SetParent(parent, false); root.position = new Vector3(x, 0, z);
            Place(root, "fountain-round", Vector3.zero, Vector3.zero, 2.6f);
            Place(root, "fountain-center", Vector3.zero, Vector3.zero, 2.6f);
            return root.gameObject;
        }

        // ---------------------------------------------------------------- wall decals
        public static Material SpriteMat;   // Echo/SpriteLit, set by the scene builder
        static System.Random decorRng = new System.Random(5);

        /// <summary>A flat pixel-art decal (Props/decal_*.png, 1:1 density) flush on a wall, bottom-centre at `pos` (root-local).</summary>
        static void Decal(Transform root, string name, Vector3 pos, Vector3 outward)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Echo/Props/{name}.png");
            if (!sp) { Debug.LogWarning("[Echo3D] missing decal " + name); return; }
            var g = new GameObject(name); g.transform.SetParent(root, false);
            g.transform.localPosition = pos + outward * 0.07f;
            g.transform.localRotation = Quaternion.LookRotation(-outward);
            g.transform.localScale = Vector3.one * (sp.pixelsPerUnit / 32f);
            var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = SpriteMat;
        }

        /// <summary>Dress one camera-facing wall slot: flower boxes under windows, a lantern (or the inn sign) by the door,
        /// ivy on end walls. `slot` is the wall piece's cell centre; the wall face is S/2 out along `outward`.</summary>
        static void Decor(Transform root, House h, Vector3 slot, Vector3 outward, int storey, bool door, bool end)
        {
            if (h.stone) return;   // castle keep: dressed by Castle() instead
            var face = slot + outward * (S / 2f); var along = Vector3.Cross(Vector3.up, outward).normalized;
            if (door)
            {
                if (h.inn) Decal(root, "decal_sign_inn", face + along * 1.55f + Vector3.up * 1.9f, outward);
                else if (decorRng.NextDouble() < 0.7) Decal(root, "decal_wall_lantern", face + along * 1.45f + Vector3.up * 2.1f, outward);
            }
            else if (decorRng.NextDouble() < (storey == 0 ? 0.75 : 0.45))
                Decal(root, "decal_flowerbox", face + Vector3.up * 0.95f, outward);   // just under the window sill
            if (end && storey == 0 && decorRng.NextDouble() < 0.45)
                Decal(root, "decal_ivy", face + along * (decorRng.NextDouble() < 0.5 ? -1.45f : 1.45f) + Vector3.up * 0.55f, outward);   // hangs from just under the eave
        }

        // ---------------------------------------------------------------- terrain, stairs, castle
        static Material Grass, Tread;

        /// <summary>Box mesh (no bottom): submesh 0 = top, submesh 1 = sides. Faces wind so their normal points outward.</summary>
        static Mesh BoxMesh(Vector3 lo, Vector3 hi)
        {
            var v = new List<Vector3>(); var top = new List<int>(); var side = new List<int>();
            void Q(List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d) { int i = v.Count; v.AddRange(new[] { a, b, c, d }); t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 }); }
            float x0 = lo.x, y0 = lo.y, z0 = lo.z, x1 = hi.x, y1 = hi.y, z1 = hi.z;
            Q(top, new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0));
            Q(side, new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0));
            Q(side, new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1));
            Q(side, new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0));
            Q(side, new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1));
            var m = new Mesh(); m.SetVertices(v); m.subMeshCount = 2; m.SetTriangles(top, 0); m.SetTriangles(side, 1);
            m.RecalculateNormals(); m.RecalculateBounds(); return m;
        }

        static GameObject Box(Transform parent, string name, Vector3 lo, Vector3 hi, Material topMat, Material sideMat, bool collide = false)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false);
            var m = BoxMesh(lo, hi); AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/box.asset"));
            g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterials = new[] { topMat, sideMat };
            if (collide) { var c = g.AddComponent<BoxCollider>(); c.center = (lo + hi) / 2f; c.size = hi - lo; }
            return g;
        }

        /// <summary>Terraces (grass top, stone retaining wall with a ledge) and stepped stone stairs, from EchoTerrain.</summary>
        public static void Terrain(Transform parent)
        {
            var root = new GameObject("Terrain3D").transform; root.SetParent(parent, false);
            root.gameObject.AddComponent<EchoDemo.EchoTerrainActive>();
            Grass = GroundMat();
            // retaining-wall faces: the AI fieldstone redraw, world-projected (sunk kit wall modules showed their plaster
            // band above the terrace line, so the terrace sides carry the stone themselves; the kit border caps them)
            var stone = new Material(Shader.Find("Echo/PixelTriplanar")) { name = "retaining" };
            stone.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{EchoKit.Dir}/Pixel/UnevenBrick_ai.png"));
            stone.SetFloat("_TexelsPerUnit", 44f); stone.SetFloat("_Wrap", 0.35f); stone.SetColor("_Color", new Color(0.85f, 0.83f, 0.8f));
            AssetDatabase.CreateAsset(stone, $"{OutDir}/mat_retaining.mat");
            Tread = new Material(Shader.Find("Echo/PixelTriplanar"));
            Tread.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{MatTexDir}/cobble.png")); Tread.SetFloat("_Wrap", 0.45f);
            AssetDatabase.CreateAsset(Tread, $"{OutDir}/mat_tread.mat");
            float h1 = EchoDemo.EchoTerrain.T1H, h2 = EchoDemo.EchoTerrain.T2H, z1 = EchoDemo.EchoTerrain.T1Z, z2 = EchoDemo.EchoTerrain.T2Z, x2 = EchoDemo.EchoTerrain.T2X;
            Box(root, "terrace1", new Vector3(-400, -0.5f, z1), new Vector3(400, h1, 400), Grass, stone);   // runs out under the far ridges
            Box(root, "terrace2", new Vector3(-x2, h1 - 0.5f, z2), new Vector3(x2, h2, 80), Grass, stone);
            Box(root, "ledge1", new Vector3(-400, h1 - 0.02f, z1 - 0.18f), new Vector3(400, h1 + 0.14f, z1 + 0.3f), stone, stone);
            Box(root, "ledge2", new Vector3(-x2 - 0.18f, h2 - 0.02f, z2 - 0.18f), new Vector3(x2 + 0.18f, h2 + 0.14f, z2 + 0.3f), stone, stone);
            Levels(root, stone);
            // kit stairs (one 2 m module per cell) and kit retaining walls (fieldstone wall sunk so its top meets the
            // terrace, a stone border on top) along every terrace edge in view; cells with stairs stay open
            var kit = new GameObject("KitTerrain").transform; kit.SetParent(root, false);
            float C = EchoDemo.EchoTerrain.Cell, wallH = 3f * EchoKit.M;
            foreach (var st in EchoDemo.EchoTerrain.Stairs)
                for (float x = st.x0 + C / 2; x < st.x1; x += C)
                {
                    var sg = EchoKit.Piece(kit, "Stairs_Exterior_Straight", new Vector3(x, st.h0, st.z0 + C / 2) / EchoKit.M, StairRot);
                    // the kit's smooth slab trim reads as a blank wedge: stairs take world-projected AI flagstones instead
                    if (sg) foreach (var r in sg.GetComponentsInChildren<MeshRenderer>()) r.sharedMaterials = r.sharedMaterials.Select(_ => StairMat()).ToArray();
                }
            bool Stair(float x, float z) => EchoDemo.EchoTerrain.Stairs.Any(s => x > s.x0 && x < s.x1 && Mathf.Abs(z - s.z1) < 0.1f);
            void Edge(float x, float z, float h, float rot)
            {
                EchoKit.Piece(kit, "Prop_ExteriorBorder_Straight1", new Vector3(x, h - 0.05f, z) / EchoKit.M, rot);
            }
            for (int i = -26; i < 26; i++) { float x = (i + 0.5f) * C; if (!Stair(x, z1)) Edge(x, z1, h1, 0); }
            for (int i = -8; i < 8; i++) { float x = (i + 0.5f) * C; if (!Stair(x, z2)) Edge(x, z2, h2, 0); }
            for (int j = 0; j < 12; j++) { float z = z2 + (j + 0.5f) * C; Edge(-x2, z, h2, 90); Edge(x2, z, h2, -90); }
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        public static float StairRot = 180f;   // kit stairs face +z when turned 180 (they climb away from the camera)

        /// <summary>The levels below and above the original terraces: the plaza level as boxes whose front face is a jogging
        /// retaining wall down to the canal walk (flagstone towpath, a stone-banked canal, the far bank), a footbridge, and
        /// the upper town (T3) beside the castle. Wall tops get hanging grass and kit vines, wall feet boulders.</summary>
        static void Levels(Transform root, Material stone)
        {
            float low = EchoDemo.EchoTerrain.LowH, ch = EchoDemo.EchoTerrain.CanalH, cz0 = EchoDemo.EchoTerrain.CanalZ0, cz1 = EchoDemo.EchoTerrain.CanalZ1;
            float t1z = EchoDemo.EchoTerrain.T1Z, t3z = EchoDemo.EchoTerrain.T3Z, t3h = EchoDemo.EchoTerrain.T3H, x2 = EchoDemo.EchoTerrain.T2X;
            foreach (var c in EchoDemo.EchoTerrain.Cut)
            {
                Box(root, "plaza_level", new Vector3(c.x0, low - 0.3f, c.z), new Vector3(c.x1, 0, t1z + 0.5f), Grass, stone);
                Box(root, "cut_ledge", new Vector3(c.x0, -0.02f, c.z - 0.16f), new Vector3(c.x1, 0.1f, c.z + 0.25f), stone, stone);
            }
            float cmax = EchoDemo.EchoTerrain.Cut.Max(c => c.z);
            Box(root, "towpath", new Vector3(-400, ch - 0.6f, cz1), new Vector3(400, low, cmax + 0.2f), Grass, stone);
            Box(root, "towpath_kerb", new Vector3(-400, low - 0.02f, cz1 - 0.12f), new Vector3(400, low + 0.12f, cz1 + 0.3f), stone, stone);
            Box(root, "far_bank", new Vector3(-400, ch - 0.6f, -400), new Vector3(400, low, cz0), Grass, stone);
            Box(root, "canal", new Vector3(-400, ch - 0.4f, cz0 - 0.05f), new Vector3(400, ch, cz1 + 0.05f), Grass, stone);
            foreach (var sx in new[] { 1f, -1f })   // upper town beside the castle terrace
            {
                float a = sx * x2, b = sx * 400f;
                Box(root, "terrace3", new Vector3(Mathf.Min(a, b), EchoDemo.EchoTerrain.T1H - 0.5f, t3z), new Vector3(Mathf.Max(a, b), t3h, 400), Grass, stone);
                Box(root, "ledge3", new Vector3(Mathf.Min(a, b), t3h - 0.02f, t3z - 0.16f), new Vector3(Mathf.Max(a, b), t3h + 0.1f, t3z + 0.25f), stone, stone);
            }

            // footbridge over the canal: plank deck on two beams, kit fence rails
            var br = new GameObject("Footbridge").transform; br.SetParent(root, false);
            float bx0 = EchoDemo.EchoTerrain.BridgeX0, bx1 = EchoDemo.EchoTerrain.BridgeX1;
            Box(br, "deck", new Vector3(bx0, low - 0.1f, cz0 - 0.5f), new Vector3(bx1, low + 0.1f, cz1 + 0.5f), Mats[Cls.WoodLight], Mats[Cls.Timber]);
            foreach (var x in new[] { bx0 + 0.25f, bx1 - 0.25f })
                Box(br, "beam", new Vector3(x - 0.15f, ch - 0.1f, cz0 - 0.4f), new Vector3(x + 0.15f, low - 0.1f, cz1 + 0.4f), Mats[Cls.Timber], Mats[Cls.Timber]);
            foreach (var x in new[] { bx0 + 0.08f, bx1 - 0.08f })
                EchoKit.Piece(br, "Prop_WoodenFence_Single", new Vector3(x, low + 0.1f, (cz0 + cz1) / 2) / EchoKit.M, 90);

            // hanging grass over the wall tops that have no kerb stones, vines over the plaza-level and village walls
            foreach (var c in EchoDemo.EchoTerrain.Cut)
            {
                float x0 = Mathf.Max(c.x0, -70), x1 = Mathf.Min(c.x1, 70);
                foreach (var st in EchoDemo.EchoTerrain.Stairs.Where(s => Mathf.Abs(s.z1 - c.z) < 0.1f && s.x1 > x0 && s.x0 < x1))
                {   // leave the stair cell open
                    Fringe(root, new Vector3(x0, 0.1f, c.z - 0.17f), new Vector3(st.x0, 0.1f, c.z - 0.17f), Vector3.back);
                    x0 = st.x1;
                }
                Fringe(root, new Vector3(x0, 0.1f, c.z - 0.17f), new Vector3(x1, 0.1f, c.z - 0.17f), Vector3.back);
            }
            var cuts = EchoDemo.EchoTerrain.Cut;
            for (int i = 0; i + 1 < cuts.Length; i++)
            {   // the jog's exposed side face: fringe along its top, ivy down it, so it does not read as a black wedge
                var (a, b) = (cuts[i], cuts[i + 1]); float jx = a.x1, zf = Mathf.Min(a.z, b.z), zb = Mathf.Max(a.z, b.z);
                var outward = a.z < b.z ? Vector3.right : Vector3.left;
                Fringe(root, new Vector3(jx, 0.1f, zf), new Vector3(jx, 0.1f, zb), outward);
                EchoKit.Piece(root, "Prop_Vine4", new Vector3(jx + outward.x * 0.05f, -0.45f, (zf + zb) / 2) / EchoKit.M, outward.x > 0 ? 90 : 270);
            }
            foreach (var sx in new[] { 1f, -1f })
            {
                Fringe(root, new Vector3(sx * x2, t3h + 0.1f, t3z - 0.17f), new Vector3(sx * 70, t3h + 0.1f, t3z - 0.17f), Vector3.back);
                Fringe(root, new Vector3(sx * x2, t3h + 0.1f, t3z), new Vector3(sx * x2, t3h + 0.1f, 60), new Vector3(-sx, 0, 0));
            }
            var vr = new System.Random(31); string[] vines = { "Prop_Vine1", "Prop_Vine4", "Prop_Vine6" };
            for (float x = -60; x < 60; x += 2.4f + (float)vr.NextDouble() * 4f)
            {
                if (vr.NextDouble() < 0.5) continue;
                float cz = EchoDemo.EchoTerrain.CutZ(x);
                if (!EchoDemo.EchoTerrain.OnStairs(x, cz - 0.5f, 1.4f) && Mathf.Abs(cz - EchoDemo.EchoTerrain.CutZ(x - 1.2f)) + Mathf.Abs(cz - EchoDemo.EchoTerrain.CutZ(x + 1.2f)) < 0.01f)
                    EchoKit.Piece(root, vines[vr.Next(3)], new Vector3(x, -0.45f, cz - 0.05f) / EchoKit.M, 180);
                if (vr.NextDouble() < 0.5 && !EchoDemo.EchoTerrain.OnStairs(x, t1z - 0.5f, 1.4f))
                    EchoKit.Piece(root, vines[vr.Next(3)], new Vector3(x, EchoDemo.EchoTerrain.T1H - 0.45f, t1z - 0.05f) / EchoKit.M, 180);
            }

            // boulders: at wall feet, along the far canal bank, a few in the fields and the ruins
            var rm = new Material(Shader.Find("Echo/PixelTriplanar")) { name = "rock" };
            rm.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{MatTexDir}/rock.png")); rm.SetFloat("_TexelsPerUnit", 40f); rm.SetFloat("_Wrap", 0.4f);
            AssetDatabase.CreateAsset(rm, $"{OutDir}/mat_rock.mat");
            var rr = new System.Random(17); var rocks = new GameObject("Rocks").transform; rocks.SetParent(root, false);
            void R(float x, float z, float size) { if (!EchoDemo.EchoTerrain.OnStairs(x, z, 1.2f) && !EchoKit.Occupied(x, z, 0.5f)) Rock(rocks, new Vector3(x, EchoDemo.EchoTerrain.Plateau(x, z), z), size, rr, rm); }
            for (int i = 0; i < 26; i++) { float x = (float)(rr.NextDouble() * 90 - 45); R(x, EchoDemo.EchoTerrain.CutZ(x) - 0.55f, 0.35f + (float)rr.NextDouble() * 0.5f); }
            for (int i = 0; i < 24; i++) { float x = (float)(rr.NextDouble() * 90 - 45); if (x < bx0 - 1 || x > bx1 + 1) R(x, cz0 - 0.4f - (float)rr.NextDouble() * 1.6f, 0.4f + (float)rr.NextDouble() * 0.8f); }
            for (int i = 0; i < 18; i++) { float x = (float)(rr.NextDouble() * 120 - 60); if (Mathf.Abs(x) > x2 + 1) R(x, t3z - 0.6f, 0.4f + (float)rr.NextDouble() * 0.6f); }
            foreach (var (x, z, s) in new[] { (-17f, -2.5f, 1.1f), (-24f, 1.5f, 1.5f), (-15.5f, -9.6f, 0.6f), (17.5f, -8.8f, 0.9f), (33f, -6f, 1.6f), (35f, -3.5f, 1.0f), (26f, -3f, 0.7f), (-30f, -3f, 1.2f), (-29f, -1.2f, 0.6f) })
                R(x, z, s);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        static Material fringeMat;

        /// <summary>A strip of pixel grass blades hanging over a wall top from a to b (same height), on the `outward` side.</summary>
        static void Fringe(Transform parent, Vector3 a, Vector3 b, Vector3 outward)
        {
            if ((b - a).magnitude < 0.3f) return;
            if (!fringeMat)
            {
                fringeMat = new Material(Shader.Find("Echo/PixelLit")) { name = "fringe" };
                fringeMat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{MatTexDir}/fringe_grass.png"));
                fringeMat.SetTexture("_RoughMap", Texture2D.blackTexture); fringeMat.SetFloat("_Spec", 0.15f); fringeMat.SetFloat("_Cutoff", 0.5f);
                fringeMat.SetFloat("_Cull", 0); fringeMat.SetFloat("_Edge", 0); fringeMat.SetFloat("_Translucency", 0.3f);
                AssetDatabase.CreateAsset(fringeMat, $"{OutDir}/mat_fringe.mat");
            }
            const float tw = 128 / 48f, th = 28 / 48f;   // ground texel density: 48 per unit
            var o = outward * 0.06f; var d = Vector3.down * th; var len = (b - a).magnitude;
            var m = new Mesh { name = "fringe" };
            m.SetVertices(new List<Vector3> { a + o, b + o, b + o + d, a + o + d });
            m.SetUVs(0, new List<Vector2> { new(0, 1), new(len / tw, 1), new(len / tw, 0), new(0, 0) });
            m.SetNormals(Enumerable.Repeat(outward, 4).ToList());
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0); m.RecalculateBounds(); m.RecalculateTangents();
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/fringe.asset"));
            var g = new GameObject("fringe"); g.transform.SetParent(parent, false);
            g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = fringeMat;
        }

        /// <summary>A faceted boulder: a lumpy, squashed sphere with a flat base, flat-shaded under the pixel rock material.</summary>
        static void Rock(Transform parent, Vector3 pos, float size, System.Random rng, Material mat)
        {
            int nu = 9, nv = 6; var ring = new Vector3[nv + 1, nu];
            float sq = 0.55f + (float)rng.NextDouble() * 0.3f, ph = (float)rng.NextDouble() * 6.28f;
            for (int j = 0; j <= nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    float th = Mathf.PI * j / nv, phi = 2 * Mathf.PI * i / nu + ph;
                    var dir = new Vector3(Mathf.Sin(th) * Mathf.Cos(phi), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(phi));
                    float r = size * (0.8f + 0.35f * (float)rng.NextDouble());
                    var p = dir * r; p.y = Mathf.Max(p.y * sq, -0.12f * size);
                    ring[j, i] = p;
                }
            var v = new List<Vector3>(); var t = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c) { int k = v.Count; v.Add(a); v.Add(b); v.Add(c); t.Add(k); t.Add(k + 1); t.Add(k + 2); }
            for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    int i1 = (i + 1) % nu;
                    if (j > 0) Tri(ring[j, i], ring[j, i1], ring[j + 1, i]);
                    if (j < nv - 1) Tri(ring[j, i1], ring[j + 1, i1], ring[j + 1, i]);
                }
            var m = new Mesh { name = "rock" }; m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/rock.asset"));
            var g = new GameObject("rock"); g.transform.SetParent(parent, false); g.transform.position = pos + Vector3.up * 0.1f * size;
            g.transform.rotation = Quaternion.Euler(0, (float)rng.NextDouble() * 360, 0);
            g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>Organic ground (Echo/PixelGround): one layer map, AI pixel-art grass / dry grass / dirt / flagstone / sand.</summary>
        public static Material GroundMat()
        {
            if (ground) return ground;
            var sp = "Assets/Echo/ground_splat.png";
            var ti = (TextureImporter)AssetImporter.GetAtPath(sp);
            if (ti) { ti.textureType = TextureImporterType.Default; ti.sRGBTexture = false; ti.filterMode = FilterMode.Point; ti.mipmapEnabled = false; ti.wrapMode = TextureWrapMode.Clamp; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.npotScale = TextureImporterNPOTScale.None; ti.SaveAndReimport(); }
            ground = new Material(Shader.Find("Echo/PixelGround")) { name = "ground" };
            ground.SetTexture("_Splat", AssetDatabase.LoadAssetAtPath<Texture2D>(sp));
            string[] layers = { "ground_grass", "ground_grass_dry", "ground_dirt", "ground_flagstone", "ground_sand" };
            for (int i = 0; i < layers.Length; i++)
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{MatTexDir}/{layers[i]}.png");
                if (t) ground.SetTexture("_L" + i, t); else Debug.LogWarning("[Echo3D] missing ground layer " + layers[i]);
            }
            AssetDatabase.CreateAsset(ground, $"{OutDir}/mat_ground.mat");
            return ground;
        }
        static Material ground, stairMat;

        static Material StairMat()
        {
            if (stairMat) return stairMat;
            stairMat = new Material(Shader.Find("Echo/PixelTriplanar")) { name = "stairs" };
            stairMat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{MatTexDir}/ground_flagstone.png"));
            stairMat.SetFloat("_TexelsPerUnit", 40f); stairMat.SetFloat("_Wrap", 0.4f); stairMat.SetColor("_Color", new Color(0.92f, 0.9f, 0.86f));
            AssetDatabase.CreateAsset(stairMat, $"{OutDir}/mat_stairs.mat");
            return stairMat;
        }

        static Mesh PrismMesh(int sides, float r, float h, bool cone)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2 / sides, a1 = (i + 1) * Mathf.PI * 2 / sides;
                var p0 = new Vector3(Mathf.Cos(a0) * r, 0, Mathf.Sin(a0) * r); var p1 = new Vector3(Mathf.Cos(a1) * r, 0, Mathf.Sin(a1) * r);
                int k = v.Count;
                if (cone) { v.AddRange(new[] { p0, new Vector3(0, h, 0), p1 }); t.AddRange(new[] { k, k + 1, k + 2 }); }
                else { v.AddRange(new[] { p0, p0 + Vector3.up * h, p1 + Vector3.up * h, p1 }); t.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 }); }
            }
            if (!cone)
            {
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2 / sides, a1 = (i + 1) * Mathf.PI * 2 / sides;
                    int k = v.Count; v.Add(new Vector3(Mathf.Cos(a0) * r, h, Mathf.Sin(a0) * r)); v.Add(new Vector3(0, h, 0)); v.Add(new Vector3(Mathf.Cos(a1) * r, h, Mathf.Sin(a1) * r));
                    t.AddRange(new[] { k, k + 1, k + 2 });
                }
            }
            var m = new Mesh(); m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/prism.asset"));
            return m;
        }

        static GameObject MeshObj(Transform parent, string name, Mesh m, Material mat, Vector3 pos)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.localPosition = pos;
            g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return g;
        }

        static void Merlons(Transform parent, Vector3 from, Vector3 to, float y, Material mat)
        {
            float len = Vector3.Distance(from, to); int n = Mathf.Max(1, Mathf.FloorToInt(len / 1.6f));
            var dir = (to - from).normalized; var side = Vector3.Cross(Vector3.up, dir) * 0.45f;
            for (int i = 0; i <= n; i++)
            {
                var c = from + dir * (len * i / n);
                var a = c - dir * 0.4f - side; var b = c + dir * 0.4f + side;
                Box(parent, "merlon", new Vector3(Mathf.Min(a.x, b.x), y, Mathf.Min(a.z, b.z)), new Vector3(Mathf.Max(a.x, b.x), y + 0.8f, Mathf.Max(a.z, b.z)), mat, mat);
            }
        }

        static void Tower(Transform parent, float x, float z, float y, float r, float h)
        {
            var stone = Mats[Cls.Stone];
            var body = MeshObj(parent, "tower", PrismMesh(10, r, h, false), stone, new Vector3(x, y, z));
            var col = body.AddComponent<CapsuleCollider>(); col.radius = r; col.height = h; col.center = new Vector3(0, h / 2, 0);
            MeshObj(parent, "tower_roof", PrismMesh(10, r + 0.5f, h * 0.55f, true), Mats[Cls.RoofSlate], new Vector3(x, y + h, z));
            // arrow slits: dark recessed strips on the camera side
            for (int i = 0; i < 2; i++)
                Box(parent, "slit", new Vector3(x - 0.18f, y + h * (0.35f + i * 0.3f), z - r - 0.02f), new Vector3(x + 0.18f, y + h * (0.35f + i * 0.3f) + 1.0f, z - r + 0.2f), Interior, Interior);
        }

        /// <summary>The castle on the upper terrace: front curtain wall with a gate, round towers, the keep behind.</summary>
        public static void Castle(Transform parent)
        {
            if (EchoKit.Ready) { EchoKit.Castle(parent); return; }
            var root = new GameObject("Castle3D").transform; root.SetParent(parent, false);
            var stone = Mats[Cls.Stone]; float y = EchoDemo.EchoTerrain.T2H, zf = EchoDemo.EchoTerrain.T2Z + 1.5f, zb = zf + 14f, xw = 15f, wh = 5.5f, th = 1.0f, gate = 2.4f;
            Box(root, "wall_front_l", new Vector3(-xw, y, zf), new Vector3(-gate, y + wh, zf + th), stone, stone, true);
            Box(root, "wall_front_r", new Vector3(gate, y, zf), new Vector3(xw, y + wh, zf + th), stone, stone, true);
            Box(root, "gate_lintel", new Vector3(-gate, y + 4.2f, zf), new Vector3(gate, y + wh, zf + th), stone, stone);
            Box(root, "gate_dark", new Vector3(-gate, y, zf + th * 0.6f), new Vector3(gate, y + 4.2f, zf + th), Interior, Interior, true);
            Box(root, "wall_side_l", new Vector3(-xw - th, y, zf), new Vector3(-xw, y + wh, zb), stone, stone, true);
            Box(root, "wall_side_r", new Vector3(xw, y, zf), new Vector3(xw + th, y + wh, zb), stone, stone, true);
            Merlons(root, new Vector3(-xw, 0, zf + 0.2f), new Vector3(-gate, 0, zf + 0.2f), y + wh, stone);
            Merlons(root, new Vector3(gate, 0, zf + 0.2f), new Vector3(xw, 0, zf + 0.2f), y + wh, stone);
            foreach (var tx in new[] { -xw, xw }) { Tower(root, tx, zf + 0.5f, y, 2.6f, 9.5f); Tower(root, tx, zb, y, 2.6f, 11f); }
            foreach (var bx in new[] { -9f, -5.5f, 5.5f, 9f }) Decal(root, "decal_banner_wall", new Vector3(bx, y + wh - 3.1f, zf), Vector3.back);
            Tower(root, -gate - 1.2f, zf + 0.3f, y, 1.5f, 7.2f); Tower(root, gate + 1.2f, zf + 0.3f, y, 1.5f, 7.2f);
            Build(root, new House { name = "keep", x = 0, z = zf + 4f, w = 4, d = 3, storeys = 3, stone = true, roof = Cls.RoofSlate, chimney = false, door = 1 });
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        /// <summary>True where sprites (trees, bushes, flora, spawns) must not stand: inside houses or the castle, on stairs,
        /// or on a terrace edge.</summary>
        public static bool Blocked(float x, float z, float pad)
        {
            if (EchoKit.Occupied(x, z, pad)) return true;   // houses are kit-built now (EchoKit.Village)
            if (Mathf.Abs(x) < 17.5f + pad && z > EchoDemo.EchoTerrain.T2Z - 0.5f - pad) return true;
            if (EchoDemo.EchoTerrain.OnStairs(x, z, 0.6f + pad)) return true;
            if (EchoDemo.EchoTerrain.Active)
            {   // the canal walk stays clear (towpath, canal), as do the plaza level's front edge and the upper town's edge
                float cz = EchoDemo.EchoTerrain.CutZ(x);
                if (z < cz + 0.6f + pad * 0.5f && z > EchoDemo.EchoTerrain.CanalZ0 - 0.4f - pad) return true;
                if (Mathf.Abs(x) > EchoDemo.EchoTerrain.T2X - 0.6f - pad && Mathf.Abs(z - EchoDemo.EchoTerrain.T3Z) < 0.6f + pad * 0.5f) return true;
                if (Mathf.Abs(Mathf.Abs(x) - EchoDemo.EchoTerrain.T2X) < 0.6f + pad * 0.5f && z > EchoDemo.EchoTerrain.T3Z) return true;
            }
            if (Mathf.Abs(z - EchoDemo.EchoTerrain.T1Z) < 0.6f + pad * 0.5f) return true;
            return Mathf.Abs(x) < EchoDemo.EchoTerrain.T2X + 0.7f && Mathf.Abs(z - EchoDemo.EchoTerrain.T2Z) < 0.6f + pad * 0.5f;
        }

        /// <summary>The comparison layout: the same village block as the sprite scene, rebuilt in 3D at true scale.</summary>
        public static readonly House[] Village =
        {
            new House { name = "house_small_w", x = -15, z = 8.2f, w = 2, d = 1 },
            new House { name = "house_large", x = -38, z = 9.5f, w = 3, d = 2, storeys = 2, timberUpper = true, door = 1 },
            new House { name = "tavern", x = -26, z = 8.6f, w = 3, d = 2, storeys = 2, timberUpper = true, roof = Cls.RoofSlate, gableFront = true, inn = true },
            new House { name = "farmhouse", x = 10, z = 9.5f, w = 3, d = 1, door = 1 },
            new House { name = "house_small_e", x = 29, z = 9, w = 2, d = 2, roof = Cls.RoofSlate, gableFront = true },
            new House { name = "house_large_e", x = 38, z = 8.5f, w = 2, d = 2, storeys = 2, timberUpper = true },
        };
    }
}
