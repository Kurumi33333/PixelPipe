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
            Mats.Clear(); Cache.Clear();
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
            r.sharedMaterials = overrideAll.HasValue ? Enumerable.Repeat(Mats[overrideAll.Value], mats.Length).ToArray() : mats;
            return g;
        }

        // ---------------------------------------------------------------- houses
        public class House
        {
            public string name = "house"; public float x, z; public int w = 2, d = 1, storeys = 1, door = 0;
            public bool timberUpper, chimney = true, gableFront; public Cls roof = Cls.RoofRed;   // gableFront: turned 90 deg, gable + door face the camera
        }

        public static GameObject Build(Transform parent, House h)
        {
            float W = h.w * S, D = h.d * S;
            // pivot at the footprint centre; its front edge sits at z = h.z whichever way the house is turned
            var pivot = new GameObject(h.name).transform; pivot.SetParent(parent, false);
            pivot.position = new Vector3(h.x, 0, h.z + (h.gableFront ? W : D) / 2f);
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
                    Place(root, wall + (i % 2 == 0 ? "-window-small" : ""), new Vector3(cx, y, D - S / 2f), Vector3.forward);
                }
                for (int j = 0; j < h.d; j++)
                {
                    float cz = (j + 0.5f) * S;
                    string left = h.gableFront && st == 0 && j == h.d / 2 ? wall + "-door" : wall + (h.gableFront || (h.d > 1 && j == 0) ? "-window-shutters" : "");
                    Place(root, left, new Vector3(S / 2f, y, cz), Vector3.left);
                    Place(root, wall + (j == h.d - 1 ? "-window-small" : ""), new Vector3(W - S / 2f, y, cz), Vector3.right);
                }
            }
            // dark interior so window and door openings read as rooms, not as holes to the other side
            var inside = GameObject.CreatePrimitive(PrimitiveType.Cube); inside.name = "interior"; Object.DestroyImmediate(inside.GetComponent<Collider>());
            inside.transform.SetParent(root, false); inside.transform.localPosition = new Vector3(W / 2f, h.storeys * S / 2f, D / 2f);
            inside.transform.localScale = new Vector3(W - 0.9f, h.storeys * S - 0.05f, D - 0.9f);
            inside.GetComponent<MeshRenderer>().sharedMaterial = Interior;
            float top = h.storeys * S, rise = D / 2f * 0.95f;
            Roof(root, W, D, top, rise, h.roof, h.timberUpper ? Cls.Timber : Cls.Plaster);
            if (h.chimney) Place(root, "chimney", new Vector3(W * 0.72f, top + rise * 0.35f, D * 0.7f), Vector3.zero, S * 0.75f);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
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

        /// <summary>The comparison layout: the same village block as the sprite scene, rebuilt in 3D at true scale.</summary>
        public static readonly House[] Village =
        {
            new House { name = "house_small_w", x = -24, z = 6, w = 2, d = 1 },
            new House { name = "house_large", x = -14, z = 9.5f, w = 3, d = 2, storeys = 2, timberUpper = true, door = 1 },
            new House { name = "tavern", x = -3, z = 11, w = 3, d = 2, storeys = 2, timberUpper = true, roof = Cls.RoofSlate, gableFront = true },
            new House { name = "farmhouse", x = 8, z = 10.5f, w = 3, d = 1, door = 1 },
            new House { name = "house_small_e", x = 18, z = 9, w = 2, d = 2, roof = Cls.RoofSlate, gableFront = true },
            new House { name = "house_large_e", x = 31, z = 8, w = 2, d = 2, storeys = 2, timberUpper = true },
        };
    }
}
