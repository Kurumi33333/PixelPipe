using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Quaternius Medieval Village MegaKit (CC0) for the HD-2D scene: imports the FBX pieces, swaps their PBR materials
    /// (MI_*) for Echo/PixelLit with the pixelized / AI-redrawn texture sets, and places pieces at the scene's scale
    /// (1 m = M world units, so a 3 m storey is ~1.75x a character).</summary>
    public static class EchoKit
    {
        public const string Dir = "Assets/ThirdParty/QuaterniusVillage", Out = "Assets/Echo/KitQ";
        public const float M = 1.35f;
        static readonly Dictionary<string, Material> Mats = new();
        static Material Interior;

        // kit material -> (texture set, tint, specular, cull)
        static readonly Dictionary<string, (string set, Color tint, float spec, float cull)> Map = new()
        {
            ["MI_WoodTrim"] = ("WoodTrim", Color.white, 0.7f, 2), ["MI_WoodTrim_Wear"] = ("WoodTrim", new Color(0.92f, 0.9f, 0.86f), 0.6f, 2),
            ["MI_Plaster"] = ("Plaster", Color.white, 0.4f, 2), ["MI_RockTrim"] = ("RockTrim", new Color(0.6f, 0.58f, 0.56f), 0.5f, 2),
            ["MI_Brick"] = ("Brick", Color.white, 1.0f, 2), ["MI_RedBrick"] = ("RedBrick", Color.white, 0.9f, 2),
            ["MI_RoundTiles"] = ("RoundTiles", Color.white, 1.5f, 2), ["MI_UnevenBrick"] = ("UnevenBrick", new Color(0.88f, 0.86f, 0.84f), 0.5f, 2),
            ["MI_MetalOrnaments"] = ("MetalOrnaments", Color.white, 1.2f, 0), ["MI_WindowGlass"] = (null, new Color(0.10f, 0.12f, 0.16f), 1.6f, 2),
            ["MI_Vine"] = ("Vine", new Color(0.32f, 0.5f, 0.22f), 0.2f, 0),
        };

        public static bool Ready;
        public static Material GlassMat => Mats.TryGetValue("MI_WindowGlass", out var m) ? m : null;
        public static Material InteriorMat => Interior;

        /// <summary>Castle on the upper terrace from kit modules: a two-storey fieldstone curtain wall with an arched gate and a
        /// stone border on top, square fieldstone towers with conical tile roofs, and a three-storey keep behind.</summary>
        public static void Castle(Transform parent)
        {
            var root = new GameObject("CastleKit").transform; root.SetParent(parent, false);
            float y = EchoDemo.EchoTerrain.T2H, zf = EchoDemo.EchoTerrain.T2Z + 2.2f;   // front face of the curtain wall
            for (int i = -5; i < 5; i++)
            {
                float x = (i + 0.5f) * 2f;   // metres
                bool gate = i == -1 || i == 0;
                string low = gate ? (i == -1 ? "Wall_UnevenBrick_Door_Round" : "Wall_UnevenBrick_Door_Round") : (i % 3 == 0 ? "Wall_UnevenBrick_Window_Thin_Round" : "Wall_UnevenBrick_Straight");
                Wall(root, low, new Vector3(x, y / M, zf / M), 0);
                Wall(root, i % 2 == 0 ? "Wall_UnevenBrick_Window_Thin_Round" : "Wall_UnevenBrick_Straight", new Vector3(x, y / M + 3, zf / M), 0);
                Piece(root, "Prop_ExteriorBorder_Straight1", new Vector3(x, y / M + 6, zf / M - 0.3f), 0);
            }
            var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, y + 3 * M, zf + 0.2f); col.size = new Vector3(20 * M, 6 * M, 0.8f);
            foreach (var tx in new[] { -12.4f * M, 12.4f * M })
                Build(root, new House { name = "tower_front", x = tx, z = zf + 2 * M, w = 4, d = 4, storeys = 3, allStone = true, tower = true, door = 9, chimney = false });
            foreach (var tx in new[] { -9f * M, 9f * M })
                Build(root, new House { name = "tower_back", x = tx, z = zf + 14 * M, w = 4, d = 4, storeys = 4, allStone = true, tower = true, door = 9, chimney = false });
            Build(root, new House { name = "keep", x = 0, z = zf + 10 * M, w = 8, d = 8, storeys = 3, allStone = true, door = 1, chimney = false });
        }

        public static void Prepare()
        {
            Ready = true;
            Directory.CreateDirectory(Out);
            AssetDatabase.Refresh();
            foreach (var p in Directory.GetFiles($"{Dir}/Pixel", "*.png"))
            {
                var path = p.Replace('\\', '/'); var ti = (TextureImporter)AssetImporter.GetAtPath(path); if (!ti) continue;
                bool nrm = path.EndsWith("_normal.png"), lin = nrm || path.EndsWith("_rough.png");
                ti.textureType = nrm ? TextureImporterType.NormalMap : TextureImporterType.Default; ti.sRGBTexture = !lin;
                ti.filterMode = FilterMode.Point; ti.mipmapEnabled = false; ti.wrapMode = TextureWrapMode.Repeat;
                ti.textureCompression = TextureImporterCompression.Uncompressed; ti.alphaIsTransparency = path.Contains("Vine");
                ti.SaveAndReimport();
            }
            Mats.Clear();
            foreach (var (k, v) in Map) Mats[k] = MakeMat(k, v);
            Interior = new Material(Shader.Find("Echo/PixelLit")) { name = "interior" }; Interior.SetColor("_Color", new Color(0.09f, 0.07f, 0.07f)); Interior.SetFloat("_Spec", 0);
            AssetDatabase.CreateAsset(Interior, $"{Out}/interior.mat");
        }

        static Texture2D Tex(string set, string kind)
        {
            // an AI redraw (<set>_ai.png) wins over the procedural pixelization when it exists
            var ai = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}/Pixel/{set}_ai.png");
            return kind == "albedo" && ai ? ai : AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}/Pixel/{set}_{kind}.png");
        }

        static Material MakeMat(string name, (string set, Color tint, float spec, float cull) v)
        {
            var m = new Material(Shader.Find("Echo/PixelLit")) { name = name };
            if (v.set != null)
            {
                m.SetTexture("_BaseMap", Tex(v.set, "albedo"));
                var n = Tex(v.set, "normal"); if (n) m.SetTexture("_NormalMap", n);
                var r = Tex(v.set, "rough"); if (r) m.SetTexture("_RoughMap", r);
            }
            else m.SetTexture("_RoughMap", Texture2D.blackTexture);
            m.SetColor("_Color", v.tint); m.SetFloat("_Spec", v.spec); m.SetFloat("_Cull", v.cull); m.SetFloat("_NormalStrength", 1.8f);
            m.SetFloat("_Edge", v.set == "Plaster" ? 0.6f : v.set == "UnevenBrick" ? 0.8f : 1.4f);
            m.SetFloat("_Cutoff", v.set == "Vine" ? 0.5f : 0f);
            AssetDatabase.CreateAsset(m, $"{Out}/{name}.mat");
            return m;
        }

        static Material Swap(Material src)
        {
            if (!src) return Mats["MI_Plaster"];
            var key = Mats.Keys.Where(k => src.name.StartsWith(k)).OrderByDescending(k => k.Length).FirstOrDefault();
            return key != null ? Mats[key] : src;
        }

        /// <summary>Instantiate a kit piece at a root-local position (metres, kit space), rotated about y, scaled to the scene.</summary>
        public static GameObject Piece(Transform parent, string name, Vector3 posM, float rotY = 0f)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/FBX/{name}.fbx");
            if (!asset) { Debug.LogWarning("[EchoKit] missing piece " + name); return null; }
            var g = (GameObject)Object.Instantiate(asset, parent, false); g.name = name;
            g.transform.localPosition = posM * M; g.transform.localRotation = Quaternion.Euler(0, rotY, 0) * asset.transform.localRotation;   // keep the FBX's Z-up fix
            g.transform.localScale = Vector3.Scale(g.transform.localScale, Vector3.one * M);
            foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
            {
                r.sharedMaterials = r.sharedMaterials.Select(Swap).ToArray();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            return g;
        }

        // ---------------------------------------------------------------- houses
        public class House
        {
            public string name = "house"; public float x, z, rotY;    // world position of the footprint centre (scene units), turn
            public int w = 4, d = 6, storeys = 2, door = 0;             // footprint in metres (even), storeys of 3 m; door cell on the front
            public bool stoneBase = true, woodGrid = true, roundDoor = true, chimney = true, balcony;
            public bool eaveFront;   // turned so a long side faces the camera; the door goes on that side
            public bool allStone, tower;   // castle parts: fieldstone on every storey; tower = conical tower roof instead of a gable
            public bool ruined, sails;     // ruined: no roof, broken top storey, rubble; sails: windmill sails on the front face
            public Color roof = Color.white;   // tile tint: terracotta (white), umber, slate, moss
            public string sign;                // decal hung beside the door (e.g. the inn sign)
        }

        public static readonly Color Umber = new(0.78f, 0.62f, 0.5f), Slate = new(0.55f, 0.66f, 0.85f), Moss = new(0.72f, 0.8f, 0.6f);
        static readonly Dictionary<Color, Material> RoofTints = new();

        static Material RoofMat(Color tint)
        {
            if (RoofTints.TryGetValue(tint, out var m) && m) return m;
            m = new Material(Mats["MI_RoundTiles"]) { name = "MI_RoundTiles_" + ColorUtility.ToHtmlStringRGB(tint) };
            m.SetColor("_Color", tint); AssetDatabase.CreateAsset(m, $"{Out}/{m.name}.mat");
            return RoofTints[tint] = m;
        }

        /// <summary>A pixel-art decal (Props/*.png, sprites pivot at the bottom) flat on a camera-facing wall at a world position.</summary>
        static void Decal(Transform parent, string name, Vector3 world)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Echo/Props/{name}.png");
            if (!sp) { Debug.LogWarning("[EchoKit] missing decal " + name); return; }
            var g = new GameObject(name); g.transform.SetParent(parent, true); g.transform.SetPositionAndRotation(world, Quaternion.identity);
            g.transform.localScale = Vector3.one * (sp.pixelsPerUnit / 32f);
            var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = EchoTown3D.SpriteMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        /// <summary>Dress the camera-facing wall (world -z) of a storey: flower boxes under windows, a lantern or sign by the
        /// door, ivy down one corner. Positions come from each wall piece's bounds, so decals sit on the stone / plaster.</summary>
        static void Dress(Transform root, House h, List<(int storey, string wall, GameObject go)> front, System.Random rng)
        {
            if (h.allStone || EchoTown3D.SpriteMat == null) return;
            foreach (var (storey, wall, go) in front)
            {
                if (!go) continue;
                var rs = go.GetComponentsInChildren<MeshRenderer>(); if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                float y0 = root.position.y + storey * 3f * M, zf = b.min.z - 0.04f, xc = b.center.x;
                if (wall.Contains("Door"))
                {
                    if (h.sign != null) Decal(root, h.sign, new Vector3(xc + 1.45f, y0 + 2.2f, zf));
                    else if (rng.NextDouble() < 0.8) Decal(root, "decal_wall_lantern", new Vector3(xc + (rng.NextDouble() < 0.5 ? -1.15f : 1.15f), y0 + 2.0f, zf));
                }
                else if (wall.Contains("Window") && rng.NextDouble() < (storey == 0 ? 0.8 : 0.55))
                    Decal(root, "decal_flowerbox", new Vector3(xc, y0 + (wall.Contains("Thin") ? 1.25f : 1.0f), zf));
            }
            if (rng.NextDouble() < 0.6)
            {
                var ground = front.Where(f => f.go && f.storey == 0).ToList(); if (ground.Count == 0) return;
                bool left = rng.NextDouble() < 0.5; var pick = left ? ground.First() : ground.Last();
                var b = pick.go.GetComponentsInChildren<MeshRenderer>()[0].bounds;
                Decal(root, "decal_ivy", new Vector3(left ? b.min.x + 0.5f : b.max.x - 0.5f, root.position.y + 0.3f, b.min.z - 0.05f));
            }
        }

        /// <summary>Door leaf / window frame that fills a wall piece's opening (same origin and rotation as the wall).</summary>
        static string Filler(string wall)
        {
            if (wall.Contains("Door_Round")) return "Door_1_Round";
            if (wall.Contains("Door_Flat")) return "Door_1_Flat";
            if (wall.Contains("Window_Wide_Round")) return "Window_Wide_Round1";
            if (wall.Contains("Window_Thin_Round")) return "Window_Thin_Round1";
            if (wall.Contains("Window_Wide_Flat")) return "Window_Wide_Flat1";
            return null;
        }

        // kit wall modules face +z (fieldstone / timber outside, plaster inside): turn them 180 so the outside faces `rot`'s -z
        public const float WallFlip = 180f;

        static GameObject Wall(Transform root, string wall, Vector3 pos, float rot)
        {
            rot += WallFlip;
            var g = Piece(root, wall, pos, rot);
            var f = Filler(wall); if (f != null) Piece(root, f, pos, rot);
            return g;
        }

        static readonly int[] RoofW = { 4, 6, 8 };

        /// <summary>Assemble a house from kit modules: per storey a ring of 2 m wall pieces (ground floor stone or plaster with
        /// a door and windows, upper floors timber-framed plaster), corner posts, a round-tile gable roof whose ridge runs
        /// front-to-back (gable faces the camera) with the gable triangles filled, a chimney. Front = local -z.</summary>
        public static GameObject Build(Transform parent, House h)
        {
            var root = new GameObject(h.name).transform; root.SetParent(parent, false);
            root.position = new Vector3(h.x, EchoDemo.EchoTerrain.Plateau(h.x, h.z), h.z); root.rotation = Quaternion.Euler(0, h.eaveFront ? -90 : h.rotY, 0);
            int nx = h.w / 2, nz = h.d / 2; float hw = h.w / 2f, hd = h.d / 2f;
            var front = new List<(int, string, GameObject)>();
            for (int s = 0; s < h.storeys; s++)
            {
                float y = s * 3f; bool ground = s == 0;
                string WallName(bool front, int i)
                {
                    if (!ground && h.allStone) return i % 2 == 0 ? "Wall_UnevenBrick_Window_Thin_Round" : "Wall_UnevenBrick_Straight";
                    if (ground && h.stoneBase) return front && i == h.door ? (h.roundDoor ? "Wall_UnevenBrick_Door_Round" : "Wall_UnevenBrick_Door_Flat") : (i % 2 == 1 ? "Wall_UnevenBrick_Window_Wide_Round" : "Wall_UnevenBrick_Straight");
                    if (ground) return front && i == h.door ? (h.roundDoor ? "Wall_Plaster_Door_Round" : "Wall_Plaster_Door_Flat") : (i % 2 == 1 ? "Wall_Plaster_Window_Wide_Round" : "Wall_Plaster_Straight");
                    return i % 2 == 0 ? "Wall_Plaster_Window_Thin_Round" : (h.woodGrid ? "Wall_Plaster_WoodGrid" : "Wall_Plaster_Window_Wide_Flat");
                }
                bool broken = h.ruined && s == h.storeys - 1;   // ruined: the top storey keeps only its left half
                for (int i = 0; i < nx; i++)
                {
                    float cx = -hw + 1 + 2 * i;
                    if (broken && i >= nx / 2) continue;
                    var fw = WallName(!h.eaveFront, i); var fg = Wall(root, fw, new Vector3(cx, y, -hd), 0);
                    if (!h.eaveFront) front.Add((s, fw, fg));
                    Wall(root, WallName(false, i + 1), new Vector3(cx, y, hd), 180);
                }
                for (int j = 0; j < nz; j++)
                {
                    float cz = -hd + 1 + 2 * j;
                    var sw = WallName(h.eaveFront, j); var sg = Wall(root, sw, new Vector3(-hw, y, cz), 90);   // eave-front: local -x faces the camera
                    if (h.eaveFront) front.Add((s, sw, sg));
                    if (!broken) Wall(root, WallName(false, j + 1), new Vector3(hw, y, cz), -90);
                }
                foreach (var (cx, cz) in new[] { (-hw, -hd), (hw, -hd), (-hw, hd), (hw, hd) })
                    if (!broken || cx < 0) Piece(root, (ground && h.stoneBase) || h.allStone ? "Corner_Exterior_Brick" : "Corner_Exterior_Wood", new Vector3(cx, y, cz), 0);
                if (!ground && h.balcony) Piece(root, "Balcony_Simple_Straight", new Vector3(-hw + 1 + 2 * (h.door % nx), y, -hd), 0);
            }
            float top = h.storeys * 3f;
            Dress(root, h, front, new System.Random(h.name.GetHashCode() & 0xffff));
            // dark interior: openings read as rooms
            var inside = GameObject.CreatePrimitive(PrimitiveType.Cube); inside.name = "interior"; Object.DestroyImmediate(inside.GetComponent<Collider>());
            inside.transform.SetParent(root, false); inside.transform.localPosition = new Vector3(0, top / 2 * M, 0);
            inside.transform.localScale = new Vector3((h.w - 0.6f) * M, (top - 0.1f) * M, (h.d - 0.6f) * M);
            inside.GetComponent<MeshRenderer>().sharedMaterial = Interior;
            if (h.ruined)
            {   // open top: the interior stops a storey lower, fallen stones on the broken wall and at its foot
                inside.transform.localScale = new Vector3((h.w - 0.6f) * M, (top - 3.1f) * M, (h.d - 0.6f) * M); inside.transform.localPosition = new Vector3(0, (top - 3f) / 2 * M, 0);
                Rubble(root, new Vector3(hw * 0.3f, top - 3f, -hd + 0.4f), 6, h.name);
                Rubble(root, new Vector3(hw + 0.8f, 0.1f, -hd - 0.6f), 8, h.name + "_foot");
            }
            else if (h.tower)
            {
                Piece(root, "Roof_Tower_RoundTiles", new Vector3(0, top, 0), 0);
                TintRoof(root, h.roof);
                if (h.sails) Sails(root, new Vector3(0, top - 1.1f, -hd - 0.45f));
            }
            if (h.ruined || h.tower)
            {
                var tc = root.gameObject.AddComponent<BoxCollider>(); tc.center = new Vector3(0, top / 2 * M, 0); tc.size = new Vector3(h.w * M, top * M, h.d * M);
                return root.gameObject;
            }
            int rw = RoofW.OrderBy(v => Mathf.Abs(v - h.w)).First();
            var roof = Piece(root, $"Roof_RoundTiles_{rw}x{h.d}", new Vector3(0, top, 0), 0) ?? Piece(root, $"Roof_RoundTiles_{rw}x{rw}", new Vector3(0, top, 0), 0);
            Piece(root, $"Roof_Front_Brick{rw}", new Vector3(0, top, -hd), 0);
            Piece(root, $"Roof_Front_Brick{rw}", new Vector3(0, top, hd), 180);
            if (h.chimney) Piece(root, "Prop_Chimney", new Vector3(hw * 0.45f, top - 1.2f, hd * 0.4f), 0);
            TintRoof(root, h.roof);
            // dusk: a warm light at the door (enabled by EchoTimeOfDay)
            var dl = new GameObject("door_light").AddComponent<Light>(); dl.transform.SetParent(root, false);
            dl.transform.localPosition = new Vector3((h.eaveFront ? 0 : -hw + 1 + 2 * (h.door % Mathf.Max(1, nx))) * M, 2.4f * M, (-hd - 1.1f) * M);
            if (h.eaveFront) dl.transform.localPosition = new Vector3((-hw - 1.1f) * M, 2.4f * M, (-hd + 1 + 2 * (h.door % Mathf.Max(1, nz))) * M);
            dl.type = LightType.Point; dl.range = 7f; dl.intensity = 3.2f; dl.color = new Color(1f, 0.66f, 0.35f); dl.shadows = LightShadows.None; dl.enabled = false;
            // the walls' box collider for walkers
            var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, top / 2 * M, 0); col.size = new Vector3(h.w * M, top * M, h.d * M);
            return root.gameObject;
        }

        static void TintRoof(Transform root, Color tint)
        {
            if (tint == Color.white) return;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                r.sharedMaterials = r.sharedMaterials.Select(m => m == Mats["MI_RoundTiles"] ? RoofMat(tint) : m).ToArray();
        }

        /// <summary>A loose heap of kit bricks around a root-local point (metres).</summary>
        static void Rubble(Transform root, Vector3 at, int n, string seed)
        {
            var rng = new System.Random(seed.GetHashCode() & 0xffff);
            for (int i = 0; i < n; i++)
            {
                var p = at + new Vector3((float)rng.NextDouble() * 1.6f - 0.8f, (float)rng.NextDouble() * 0.15f, (float)rng.NextDouble() * 1.0f - 0.5f);
                var g = Piece(root, "Prop_Brick" + (1 + rng.Next(4)), p, (float)rng.NextDouble() * 360f);
                if (g) g.transform.localScale *= 1.4f + (float)rng.NextDouble() * 0.8f;
            }
        }

        /// <summary>Four windmill sails (timber spar + cloth panel) on a hub at a root-local point (metres), turning slowly.</summary>
        static void Sails(Transform root, Vector3 hubM)
        {
            var hub = new GameObject("sails").transform; hub.SetParent(root, false); hub.localPosition = hubM * M;
            hub.gameObject.AddComponent<EchoDemo.EchoSpin>();
            Material wood = Mats["MI_WoodTrim"], cloth = Mats["MI_Plaster"];
            void Bar(string name, Vector3 c, Vector3 size, Material m, float rotZ)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = name; Object.DestroyImmediate(g.GetComponent<Collider>());
                g.transform.SetParent(hub, false); g.transform.localRotation = Quaternion.Euler(0, 0, rotZ);
                g.transform.localPosition = Quaternion.Euler(0, 0, rotZ) * c * M; g.transform.localScale = size * M;
                var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            Bar("hub", Vector3.zero, new Vector3(0.6f, 0.6f, 0.5f), wood, 45);
            for (int k = 0; k < 4; k++)
            {
                float a = k * 90 + 15;
                Bar("spar", new Vector3(0, 2.9f, 0), new Vector3(0.22f, 5.8f, 0.18f), wood, a);
                Bar("cloth", new Vector3(0.75f, 3.4f, 0.05f), new Vector3(1.3f, 4.4f, 0.06f), cloth, a);
                for (int j = 0; j < 4; j++) Bar("lath", new Vector3(0.75f, 1.6f + j * 1.2f, -0.02f), new Vector3(1.4f, 0.1f, 0.1f), wood, a);
            }
        }

        /// <summary>A free-standing run of open fieldstone arches (ruin gate / corridor), x / z = centre of its front in scene
        /// units; `broken` leaves the last bay as a stump of post and rubble.</summary>
        static void Arcade(Transform parent, string name, float x, float z, int bays, bool broken)
        {
            var root = new GameObject(name).transform; root.SetParent(parent, false);
            root.position = new Vector3(x, EchoDemo.EchoTerrain.Plateau(x, z), z);
            float hw = bays;   // 2 m per bay
            for (int i = 0; i < bays; i++)
            {
                float cx = -hw + 1 + 2 * i;
                if (broken && i == bays - 1) { Rubble(root, new Vector3(cx, 0.1f, -0.3f), 10, name); continue; }
                Piece(root, "Wall_UnevenBrick_Door_Round", new Vector3(cx, 0, 0), WallFlip);
                Piece(root, "Prop_ExteriorBorder_Straight1", new Vector3(cx, 3, -0.3f), 0);
            }
            for (int i = 0; i <= bays; i++)
                if (!(broken && i == bays)) Piece(root, "Corner_Exterior_Brick", new Vector3(-hw + 2 * i, 0, 0), 0);
            Rubble(root, new Vector3(-hw - 0.6f, 0.1f, -0.7f), 5, name + "_l");
            var col = root.gameObject.AddComponent<BoxCollider>(); col.center = new Vector3(0, 2 * M, 0); col.size = new Vector3(2 * hw * M, 4 * M, 0.8f * M);
        }

        /// <summary>Landmarks that were pixel sprites in the 2D scene, rebuilt from kit modules: the watchtower and windmill on
        /// the village flanks, the ruined tower east of the plaza (the ruin gate and corridor come from Arcade).</summary>
        public static readonly House[] Landmarks =
        {
            new House { name = "watchtower", x = -50, z = 14.7f, w = 4, d = 4, storeys = 4, allStone = true, tower = true, door = 0, chimney = false, roof = Slate },
            new House { name = "windmill", x = 50, z = 14.7f, w = 4, d = 4, storeys = 3, woodGrid = false, tower = true, sails = true, door = 0, chimney = false, roof = Umber },
            new House { name = "ruined_tower", x = 36, z = 1.0f, w = 4, d = 4, storeys = 2, allStone = true, ruined = true, door = 0, chimney = false },
        };
        static readonly (string name, float x, float z, int bays, bool broken)[] Arcades = { ("ruin_gate", 24, -1, 1, false), ("ruin_corridor", 29.5f, 3.2f, 3, true) };

        public static void BuildLandmarks(Transform parent)
        {
            foreach (var h in Landmarks) Build(parent, h);
            foreach (var a in Arcades) Arcade(parent, a.name, a.x, a.z, a.bays, a.broken);
        }

        /// <summary>The village on the lower terrace, x / z = footprint centre in scene units (front edge kept where the
        /// earlier sprite / Kenney houses stood).</summary>
        public static readonly House[] Village =
        {
            new House { name = "house_west_far", x = -38, z = 13.6f, w = 6, d = 8, storeys = 2, eaveFront = true, door = 1, roof = Umber },
            new House { name = "tavern", x = -26, z = 14.0f, w = 6, d = 8, storeys = 2, door = 1, balcony = true, stoneBase = false, sign = "decal_sign_inn" },
            new House { name = "house_small_w", x = -15, z = 12.3f, w = 4, d = 6, storeys = 1, door = 0, roof = Slate },
            new House { name = "farmhouse", x = 10, z = 12.2f, w = 4, d = 8, storeys = 1, eaveFront = true, door = 2, roof = Moss },
            new House { name = "house_small_e", x = 29, z = 13.1f, w = 6, d = 6, storeys = 2, door = 1, stoneBase = false, woodGrid = false, roof = Slate },
            new House { name = "house_east_far", x = 38, z = 13.9f, w = 4, d = 8, storeys = 2, door = 0, balcony = true, roof = Umber },
            // upper town (EchoTerrain T3): a taller second row behind the village, stepping up the hill
            new House { name = "upper_w1", x = -27.5f, z = 29f, w = 6, d = 6, storeys = 3, door = 1, balcony = true, roof = Slate },
            new House { name = "upper_w2", x = -38f, z = 30.5f, w = 4, d = 8, storeys = 2, eaveFront = true, door = 1, stoneBase = false },
            new House { name = "upper_w3", x = -49f, z = 29.5f, w = 6, d = 6, storeys = 3, door = 0, woodGrid = false, roof = Umber },
            new House { name = "upper_e1", x = 27.5f, z = 30f, w = 4, d = 6, storeys = 3, door = 0, stoneBase = false, roof = Umber },
            new House { name = "upper_e2", x = 37f, z = 29f, w = 6, d = 8, storeys = 2, door = 1, balcony = true, roof = Moss },
            new House { name = "upper_e3", x = 48f, z = 30.5f, w = 4, d = 4, storeys = 4, allStone = true, tower = true, door = 9, chimney = false },
        };

        /// <summary>Footprint test for scattering sprites (trees, flora, spawns) around the kit houses.</summary>
        public static bool Occupied(float x, float z, float pad)
        {
            foreach (var h in Village.Concat(Landmarks))
            {
                float ex = (h.eaveFront ? h.d : h.w) * M / 2 + pad, ez = (h.eaveFront ? h.w : h.d) * M / 2 + pad;
                if (Mathf.Abs(x - h.x) < ex && Mathf.Abs(z - h.z) < ez) return true;
            }
            foreach (var a in Arcades)
                if (Mathf.Abs(x - a.x) < a.bays * M + 1 + pad && Mathf.Abs(z - a.z) < 1.2f + pad) return true;
            return false;
        }

        public static void PreviewHouse()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Prepare();
            var sun = new GameObject("sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(30, 38, 0); sun.intensity = 1.6f; sun.color = new Color(1f, 0.82f, 0.6f); sun.shadows = LightShadows.Soft;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.22f, 0.24f, 0.3f);
            var g = GameObject.CreatePrimitive(PrimitiveType.Plane); g.transform.localScale = Vector3.one * 10;
            Build(null, new House { name = "a", x = -9, z = 0, w = 4, d = 6, storeys = 2, door = 0 });
            Build(null, new House { name = "b", x = 0, z = 0, w = 6, d = 8, storeys = 2, door = 1, stoneBase = false, balcony = true });
            Build(null, new House { name = "c", x = 11, z = 0, w = 6, d = 8, storeys = 1, door = 1, eaveFront = true });
            var cam = new GameObject("cam").AddComponent<Camera>(); cam.fieldOfView = 28; cam.transform.rotation = Quaternion.Euler(32, 0, 0);
            cam.transform.position = new Vector3(0, 4, 0) + Quaternion.Euler(32, 0, 0) * new Vector3(0, 0, -46); cam.backgroundColor = new Color(0.4f, 0.45f, 0.5f); cam.clearFlags = CameraClearFlags.SolidColor;
            int w = 1920, hgt = 1080; var rt = new RenderTexture(w, hgt, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(w, hgt, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, hgt), 0, 0); tex.Apply();
            File.WriteAllBytes(args("-out", "house_preview.png"), tex.EncodeToPNG());
        }

        // ---------------------------------------------------------------- preview (learn piece orientation and size)
        public static void Preview()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Prepare();
            var sun = new GameObject("sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(40, 30, 0); sun.intensity = 1.3f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.55f);
            var names = args("-pieces", "Wall_Plaster_Straight,Wall_Plaster_Door_Round,Wall_Plaster_Window_Wide_Round,Wall_UnevenBrick_Straight,Corner_Exterior_Wood,Corner_Exterior_Brick,Floor_WoodDark,Roof_RoundTiles_4x4,Roof_RoundTiles_6x8,Roof_Front_Brick4,Overhang_Plaster_Long,Balcony_Simple_Straight,Stairs_Exterior_Straight,Prop_Chimney,Prop_Crate,Prop_Wagon").Split(',');
            var root = new GameObject("pieces").transform; var lines = new List<string>(); float x = 0;
            foreach (var n in names)
            {
                var g = Piece(root, n, Vector3.zero); if (!g) continue;
                var b = new Bounds(g.transform.position, Vector3.zero); foreach (var r in g.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
                g.transform.position += new Vector3(x - b.min.x, 0, 0); x += b.size.x + 1.5f;
                lines.Add($"{n}: size {b.size} min {b.min - g.transform.position + new Vector3(x - b.size.x - 1.5f, 0, 0)} max {b.max}");
            }
            File.WriteAllLines("kit_bounds.txt", lines);
            var cam = new GameObject("cam").AddComponent<Camera>(); cam.orthographic = true; cam.orthographicSize = 9;
            cam.transform.rotation = Quaternion.Euler(28, 0, 0); cam.transform.position = new Vector3(x / 2, 14, -26);
            cam.aspect = 3.2f; cam.backgroundColor = new Color(0.4f, 0.45f, 0.5f); cam.clearFlags = CameraClearFlags.SolidColor;
            int w = 2880, h = 900; var rt = new RenderTexture(w, h, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            File.WriteAllBytes(args("-out", "kit_preview.png"), tex.EncodeToPNG());
            Debug.Log("[EchoKit] preview " + string.Join(" | ", lines));
        }

        static string args(string k, string d) { var a = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : d; }
    }
}
