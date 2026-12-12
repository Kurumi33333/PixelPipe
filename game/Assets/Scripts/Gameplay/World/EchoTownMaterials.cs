using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Material upgrade of the whole village (§458, §459). Buildings and props keep their atlas colours; each flat face is told which painted tile
    /// to use and which way it runs (uv3 + tangent). Broadleaf trees and bushes get clump crowns, firs get tiers of boughs. Everything is swapped in place on the
    /// existing objects, so occlusion, near-fade, culling and colliders keep working.</summary>
    public partial class EchoTownMaterials : MonoBehaviour
    {
        public static void Boot()
        {
            if (FindFirstObjectByType<EchoTownMaterials>()) return;
            new GameObject("EchoTownMaterials").AddComponent<EchoTownMaterials>();
        }

#if UNITY_EDITOR
        public static void BakeInEditor(Texture2DArray bakedTiles)
        {
            if (!bakedTiles) return;
            var hostGo = new GameObject("EchoTownMaterials_BakeTemp");
            var host = hostGo.AddComponent<EchoTownMaterials>();
            host.tiles = bakedTiles;
            host.isEditorBake = true;
            host.PassImmediate(skipHouseHome: true);
            host.AttachHdLanternsImmediate();
            DestroyImmediate(hostGo);
        }
#endif

        // tile array layers
        const int Plaster = 0, Beam = 1, Planks = 2, Stone = 3, Shingle = 4, Thatch = 6, ClothTile = 7;
        // classes that are not a layer
        const int None = -1, Glass = -2, Iron = -3, WoodAny = 100, Cloth = 101;

        class Atlas { public int grid; public System.Func<int, Vector3, int> classify; public int woodCell, soilCell, stoneCell, shutterCell, ironCell; }

        static readonly Dictionary<string, Atlas> Atlases = new()
        {
            ["cottage_atlas"] = new Atlas { grid = 4, classify = CottageClass, woodCell = 2, soilCell = 12, stoneCell = 9, shutterCell = 13, ironCell = 12 },
            ["异界回响_共享手绘贴图_512"] = new Atlas { grid = 8, classify = YijieClass, woodCell = 1, soilCell = 4 * 8 + 4, stoneCell = 35, shutterCell = 41, ironCell = 42 },
            ["暖镇水岸与地面_共享手绘贴图_512"] = new Atlas { grid = 8, classify = WaterClass, woodCell = 3 * 8 + 4, soilCell = 3 * 8 + 4 },
            ["暖镇通用道具_修订共享贴图_512"] = new Atlas { grid = 8, classify = (c, n) => Stone, woodCell = 0, soilCell = 0 },
        };

        // cell = row * grid + col, rows from the top of the image
        static int CottageClass(int cell, Vector3 n)
        {
            switch (cell)
            {
                case 0: case 1: return Plaster;
                case 2: case 3: case 4: case 5: case 13: case 15: return WoodAny;
                case 6: case 7: return Thatch;
                case 8: case 9: case 10: case 14: return Stone;
                case 11: return Mathf.Abs(n.y) < 0.3f ? Glass : Shingle;   // blue swatch: window panes when upright, slates when sloped
                case 12: return Mathf.Abs(n.y) < 0.9f ? Iron : None;       // dark swatch: wrought iron hardware vs flat soil top
                default: return None;
            }
        }

        static int YijieClass(int cell, Vector3 n)
        {
            switch (cell)
            {
                case 0: return Plaster;
                case 1: case 2: case 5: case 14: case 16: case 21: case 37: return WoodAny;
                case 3: case 8: return Shingle;
                case 4: case 6: case 7: case 18: case 19: case 31: case 35: case 36: case 39: return Stone;
                case 9: case 10: case 11: case 12: case 13: return Cloth;  // awnings and windmill sails
                case 40: return Glass;
                case 42: return Iron;
                default: return None;                                      // crystal, moss, lamp metal
            }
        }

        static int WaterClass(int cell, Vector3 n)
        {
            switch (cell) { case 14: case 15: case 28: case 29: return WoodAny; default: return None; }
        }

        // left on the old look: flowers, reeds and sacks have no flat faces worth a tile
        static readonly string[] Skip = { "花丛", "芦苇", "麻袋", "枯树" };
        // faceted sacks: same mesh with rounded shading
        static readonly string[] Lumps = { "麻袋" };
        static readonly string[] Hay = { "干草垛" };
        static readonly string[] Stalls = { "市场摊" };
        static readonly string[] WindowBoxHouses = { "旅舍", "公会", "小屋", "民居", "农庄", "面包房" };

        class Swap { public MeshRenderer r; public MeshFilter f; public Mesh newMesh; public Material[] newMats; }
        class Built { public Mesh mesh, boxes, leaves, flowers, details, baseLeaves; public Material boxMat; }

        readonly HashSet<int> seen = new();                         // renderers already handled
        readonly HashSet<Mesh> ours = new();                        // meshes made here: clones of upgraded objects need no second pass
        readonly HashSet<Material> ourMats = new();
        readonly Dictionary<string, Built> built = new();
        readonly Dictionary<Material, Material> matClones = new();
        readonly Dictionary<string, Mesh> treeMeshes = new();
        readonly Dictionary<Material, Material> leafClones = new();
        readonly Dictionary<Material, Material> houseMatClones = new();
        Material leafSource, barkSource;
        bool houseHomeUpgraded;
        bool isEditorBake;
        Texture2DArray tiles;

        IEnumerator Start()
        {
            bool baked = EchoValleySceneManifest.IsAnyLoadedValleyBaked();
            if (baked)
            {
                foreach (var a in Resources.FindObjectsOfTypeAll<Texture2DArray>())
                    if (a && (a.name == "EchoTiles" || a.name == "EchoTiles_Array")) { tiles = a; break; }
            }
            if (!tiles) tiles = LoadTiles();
            if (!tiles) { Debug.LogWarning("[TownMaterials] tiles missing"); yield break; }

            if (baked)
            {
                // Preserve 100% of user Scene-edited models & materials in baked Valley.unity;
                // only upgrade House_Home (kept unbaked on disk due to 116 MB source mesh size).
                yield return new WaitForSecondsRealtime(0.1f);
                var fresh = new List<Swap>();
                var freshExtras = new List<GameObject>();
                LeafSource();
                BarkSource();
                SanitizeAndUpgradeHouseHome(fresh, freshExtras);
                foreach (var s in fresh) if (s.r) { s.f.sharedMesh = s.newMesh; s.r.sharedMaterials = s.newMats; }
                foreach (var g in freshExtras) g.SetActive(true);
                yield break;
            }

            yield return new WaitForSecondsRealtime(1.45f);
            yield return Pass();

            foreach (float wait in new[] { 7f, 17f, 6f })
            {
                yield return new WaitForSeconds(wait);
                yield return Pass();
            }
        }

        static Texture2DArray LoadTiles()
        {
            string[] names = { "plaster", "beam", "planks", "stone", "shingle", "plaster_mask", "thatch", "cloth" };
            Texture2DArray arr = null;
            for (int i = 0; i < names.Length; i++)
            {
                var t = Resources.Load<Texture2D>("EchoMaterials/tile_" + names[i]);
                if (!t) return null;
                if (!arr) { arr = new Texture2DArray(t.width, t.height, names.Length, t.format, true, true) { name = "EchoTiles", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 }; }
                Graphics.CopyTexture(t, 0, arr, i);
            }
            return arr;
        }

        // ------------------------------------------------------------------ pass

        static bool IsAlreadyUpgraded(MeshRenderer r, MeshFilter f)
        {
            var m = f ? f.sharedMesh : null;
            if (!m) return true;
            string mn = m.name ?? string.Empty;
            if (mn.EndsWith(" (Clumps)") || mn.EndsWith(" (Boughs)") || mn.EndsWith(" (Tuft)") ||
                mn.EndsWith(" (Bed)") || mn.EndsWith(" (Round)") || mn.EndsWith(" (Arch)") || mn.EndsWith(" (Turned)"))
                return true;
            var mats = r.sharedMaterials;
            if (mats != null)
            {
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] && mats[i].IsKeywordEnabled("_ECHO_MATTILES"))
                        return true;
            }
            return false;
        }

        void PassImmediate(bool skipHouseHome)
        {
            var total = System.Diagnostics.Stopwatch.StartNew();
            var fresh = new List<Swap>(); var freshExtras = new List<GameObject>(); int newMeshes = built.Count;
            LeafSource();
            BarkSource();
            TuneStandingGrass();
            var homeGo = skipHouseHome ? GameObject.Find("House_Home") : null;
            var homeTr = homeGo ? homeGo.transform : null;
            if (!skipHouseHome) SanitizeAndUpgradeHouseHome(fresh, freshExtras);

            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || !seen.Add(r.GetInstanceID())) continue;
                if (homeTr && r.transform.IsChildOf(homeTr)) continue;
                if (!r.enabled && (r.name.StartsWith("tree_") || r.name.StartsWith("bush_") || r.name == "CampTree")) continue;
                var f = r.GetComponent<MeshFilter>();
                if (!f || !f.sharedMesh || ours.Contains(f.sharedMesh) || IsAlreadyUpgraded(r, f)) continue;

                if (r.name.StartsWith("tree_b")) UpgradeTree(r, f, fresh);
                else if (r.name.StartsWith("tree_c")) UpgradeFir(r, f, fresh);
                else if (r.name.StartsWith("bush_")) UpgradeBush(r, f, fresh);
                else if (r.name.StartsWith("Kit_shrub")) UpgradeKitShrub(r, f, fresh);
                else if (r.name.StartsWith("20_低拱石桥") || r.name.StartsWith("06_公共魔法水泉")) UpgradeStoneShape(r, f, fresh);
                else if (r.name.StartsWith("Kit_grass")) UpgradeGrass(r, f, fresh);
                else if (r.name.StartsWith("05_花丛")) UpgradeFlowerBed(r, f, fresh);
                else if (r.name.StartsWith("MushroomModel")) UpgradeLump(r, f, fresh);
                else if (Any(r.name, Lumps)) UpgradeLump(r, f, fresh);
                else if (r.name.StartsWith("Kit_plinth_stone") || r.name.StartsWith("Kit_doorstep_stone") || r.name.StartsWith("Kit_curbstone") || r.name.StartsWith("Kit_chimney") || r.name.StartsWith("ruins_stone_")) UpgradeStone(r, f, fresh);
                else UpgradeProp(r, f, fresh, freshExtras);
            }
            foreach (var s in fresh) if (s.r) { s.f.sharedMesh = s.newMesh; s.r.sharedMaterials = s.newMats; }
            foreach (var g in freshExtras) g.SetActive(true);
            Debug.Log($"[TownMaterials] bake +{fresh.Count} objects, {built.Count - newMeshes} new meshes, {freshExtras.Count} extras, {total.ElapsedMilliseconds} ms");
        }

        IEnumerator Pass()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); var total = System.Diagnostics.Stopwatch.StartNew();
            var fresh = new List<Swap>(); var freshExtras = new List<GameObject>(); int newMeshes = built.Count;
            LeafSource();
            BarkSource();
            TuneStandingGrass();
            SanitizeAndUpgradeHouseHome(fresh, freshExtras);
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || !seen.Add(r.GetInstanceID())) continue;
                if (!r.enabled && (r.name.StartsWith("tree_") || r.name.StartsWith("bush_") || r.name == "CampTree")) continue;
                var f = r.GetComponent<MeshFilter>();
                if (!f || !f.sharedMesh || ours.Contains(f.sharedMesh) || IsAlreadyUpgraded(r, f)) continue;
                if (r.name.StartsWith("tree_b")) UpgradeTree(r, f, fresh);
                else if (r.name.StartsWith("tree_c")) UpgradeFir(r, f, fresh);
                else if (r.name.StartsWith("bush_")) UpgradeBush(r, f, fresh);
                else if (r.name.StartsWith("Kit_shrub")) UpgradeKitShrub(r, f, fresh);
                else if (r.name.StartsWith("20_低拱石桥") || r.name.StartsWith("06_公共魔法水泉")) UpgradeStoneShape(r, f, fresh);
                else if (r.name.StartsWith("Kit_grass")) UpgradeGrass(r, f, fresh);
                else if (r.name.StartsWith("05_花丛")) UpgradeFlowerBed(r, f, fresh);
                else if (r.name.StartsWith("MushroomModel")) UpgradeLump(r, f, fresh);
                else if (Any(r.name, Lumps)) UpgradeLump(r, f, fresh);
                else if (r.name.StartsWith("Kit_plinth_stone") || r.name.StartsWith("Kit_doorstep_stone") || r.name.StartsWith("Kit_curbstone") || r.name.StartsWith("Kit_chimney") || r.name.StartsWith("ruins_stone_")) UpgradeStone(r, f, fresh);
                else UpgradeProp(r, f, fresh, freshExtras);
                if (clock.ElapsedMilliseconds > 8) { yield return null; clock.Restart(); }
            }
            // all at once, so nothing changes piecemeal while the player watches
            foreach (var s in fresh) if (s.r) { s.f.sharedMesh = s.newMesh; s.r.sharedMaterials = s.newMats; }
            foreach (var g in freshExtras) g.SetActive(true);
            Debug.Log($"[TownMaterials] t={Time.time:F1} +{fresh.Count} objects, {built.Count - newMeshes} new meshes, {freshExtras.Count} extras, {total.ElapsedMilliseconds} ms");
        }

        static bool Any(string n, string[] keys) { foreach (var k in keys) if (n.Contains(k)) return true; return false; }

        void UpgradeProp(MeshRenderer r, MeshFilter f, List<Swap> fresh, List<GameObject> freshExtras)
        {
            var src = f.sharedMesh; if (!src.isReadable || src.vertexCount > 100000 || Any(r.name, Skip)) return;
            var mats = r.sharedMaterials; var atlases = new Atlas[mats.Length]; var roofs = new bool[mats.Length]; Atlas main = null; int mainSub = -1;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i]; if (!m || !m.shader || m.shader.name != "Echo/KitLit" || !m.HasProperty("_BaseMap")) continue;
                var t = m.GetTexture("_BaseMap"); if (!t) continue;
                // EchoPixelTextures may still have its shrunken copy in place (EchoStyleUnify restores the original at 4 s)
                var tn = t.name.EndsWith("_pix") ? t.name.Substring(0, t.name.Length - 4) : t.name;
                if (tn.Contains("roof")) roofs[i] = true;
                else if (Atlases.TryGetValue(tn, out var a)) { atlases[i] = a; if (main == null) { main = a; mainSub = i; } }
            }
            if (main == null) return;

            // Instances share a mesh when they differ only by position and turn. Tile u/v are metres, so scale matters; so does the height of the
            // object's origin above the ground, because the stone base of a plaster wall sits at its foot.
            var tr = r.transform; var up = tr.rotation * Vector3.up; bool upright = up.y > 0.995f;
            var frame = upright ? Matrix4x4.Scale(tr.lossyScale) : Matrix4x4.TRS(Vector3.zero, tr.rotation, tr.lossyScale);
            float tall = r.bounds.size.y;
            float lift = tall > 3f && EchoTerrain.Active ? Mathf.Round((tr.position.y - EchoTerrain.Ground(r.bounds.center.x, r.bounds.center.z)) * 2f) / 2f : 0f;
            var s = tr.lossyScale;
            string key = $"{src.GetInstanceID()}|{s.x:F2},{s.y:F2},{s.z:F2}|{lift:F1}|" + (upright ? "" : tr.rotation.ToString("F2"));
            bool hay = Any(r.name, Hay);
            if (!built.TryGetValue(key, out var b))
            {
                var glass = new List<Face>(); var parts = new List<Part>();
                bool stall = Any(r.name, Stalls); float awningY = src.bounds.max.y * s.y * 0.6f;
                int Classify(int sub, int cell, Vector3 n, float y)
                {
                    if (sub < atlases.Length && roofs[sub]) return Shingle;
                    if (sub >= atlases.Length || atlases[sub] == null) return None;
                    if (hay) return Thatch;
                    if (stall && y > awningY && cell != 2 && cell != 3) return Cloth;   // striped awning: the same swatches as timber lower down
                    return atlases[sub].classify(cell, n);
                }
                b = new Built { mesh = Faces(src, frame, sub => sub < atlases.Length && atlases[sub] != null ? atlases[sub].grid : 8, Classify, lift, glass, parts) };
                if (upright && Any(r.name, WindowBoxHouses)) { WindowBoxes(b, glass, main, lift, r.name); HouseDetails(b, parts, main, lift, r.name); }
                built[key] = b; ours.Add(b.mesh);
            }

            var nm = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++) nm[i] = atlases[i] != null || roofs[i] ? TileMat(mats[i], roofs[i]) : mats[i];
            fresh.Add(new Swap { r = r, f = f, newMesh = b.mesh, newMats = nm });

            if (b.details && mainSub >= 0) AddExtra("House details", tr, b.details, freshExtras, b.details.subMeshCount > 1 ? new[] { nm[mainSub], RidgeMat() } : new[] { nm[mainSub] });
            if (b.baseLeaves && mainSub >= 0)
            {
                var leaf = LeafSource();
                if (leaf) AddExtra("Wall foot leaves", tr, b.baseLeaves, freshExtras, new[] { LeafClone(leaf) });
            }
            if (b.boxes && mainSub >= 0)
            {
                AddExtra("Window boxes", tr, b.boxes, freshExtras, new[] { nm[mainSub] });
                var leaf = LeafSource();
                if (leaf)
                {
                    AddExtra("Window leaves", tr, b.leaves, freshExtras, new[] { LeafClone(leaf) });
                    if (!flowerMat) { flowerMat = EchoLeaf(leaf, "flower_clump"); flowerMat.SetColor("_Tint", Color.white); }
                    AddExtra("Window flowers", tr, b.flowers, freshExtras, new[] { flowerMat });
                }
            }
        }
        Material flowerMat, ridgeMat;
        Material RidgeMat() => ridgeMat ? ridgeMat : (ridgeMat = StoneMat(new Color(0.28f, 0.29f, 0.33f)));

        // House plinths, doorsteps and the ruin stones were one flat colour with no surface (§465): they take the masonry tile the houses already use.
        readonly Dictionary<Color, Material> stoneMats = new();
        static void EnablePbr(Material m)
        {
            m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 1f);
            if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 1f);
        }

        Material StoneMat(Color colour)
        {
            if (stoneMats.TryGetValue(colour, out var mat)) return mat;
            Material kit = null;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (m && m.shader && m.shader.name == "Echo/KitLit") { kit = m; break; }
            if (!kit) return null;
            mat = new Material(kit) { name = "Echo stone (Tiles)" };
            mat.EnableKeyword("_ECHO_MATTILES"); mat.SetTexture("_EchoTiles", tiles);
            mat.SetTexture("_BaseMap", Texture2D.whiteTexture); mat.SetColor("_BaseColor", colour);
            EnablePbr(mat);
            stoneMats[colour] = mat; ourMats.Add(mat);
            return mat;
        }

        // The kit's bridge and fountain are stacks of blocks with a toothed outline: both become built shapes (EchoStoneShapes) on the same objects, so colliders and walkways stay.
        void UpgradeStoneShape(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var mat = StoneMat(new Color(0.50f, 0.47f, 0.44f)); if (!mat) return;
            var tr = r.transform; var s = tr.lossyScale; bool bridge = r.name.StartsWith("20_");
            string key = $"shape|{(bridge ? "bridge" : "fountain")}|{s.x:F2}";
            if (!built.TryGetValue(key, out var b))
            {
                b = new Built { mesh = bridge ? EchoStoneShapes.Bridge(r.name + " (Arch)", tr.position.y, s) : EchoStoneShapes.Fountain(r.name + " (Turned)", s) };
                built[key] = b; ours.Add(b.mesh);
            }
            fresh.Add(new Swap { r = r, f = f, newMesh = b.mesh, newMats = new[] { mat } });
        }

        void UpgradeStone(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var src = f.sharedMesh; if (!src.isReadable) return;
            var old = r.sharedMaterial; if (!old) return;
            var colour = r.name.StartsWith("Kit_chimney_brick") ? new Color(0.62f, 0.41f, 0.33f)
                       : r.name.StartsWith("Kit_curbstone") ? new Color(0.57f, 0.54f, 0.49f)
                       : old.HasProperty("baseColorFactor") ? new Color(0.50f, 0.47f, 0.44f) : old.color;
            var mat = StoneMat(colour); if (!mat) return;
            var tr = r.transform; var s = tr.lossyScale; bool upright = (tr.rotation * Vector3.up).y > 0.995f;
            string key = $"stone|{src.GetInstanceID()}|{s.x:F2},{s.y:F2},{s.z:F2}|" + (upright ? "" : tr.rotation.ToString("F2"));
            if (!built.TryGetValue(key, out var b))
            {
                var frame = upright ? Matrix4x4.Scale(s) : Matrix4x4.TRS(Vector3.zero, tr.rotation, s);
                b = new Built { mesh = Faces(src, frame, sub => 8, (sub, cell, n, y) => Stone, 0f, null) };
                built[key] = b; ours.Add(b.mesh);
            }
            fresh.Add(new Swap { r = r, f = f, newMesh = b.mesh, newMats = new[] { mat } });
        }

        Material TileMat(Material src, bool roof)
        {
            if (ourMats.Contains(src)) return src;
            if (matClones.TryGetValue(src, out var m)) return m;
            m = new Material(src) { name = src.name + " (Tiles)" };
            m.EnableKeyword("_ECHO_MATTILES"); m.SetTexture("_EchoTiles", tiles);
            EnablePbr(m);
            if (roof)
            {
                // Deepen roof shingle tint (avoid EchoPolyHaven's HDR 1.7x bleaching into chalky pale grey)
                bool clay = src.name != null && src.name.IndexOf("Clay", System.StringComparison.OrdinalIgnoreCase) >= 0;
                var rawMean = MeanColor(src.GetTexture("_BaseMap"));
                if (!clay && rawMean.r > rawMean.b * 1.15f) clay = true;
                Color roofCol = clay ? new Color(0.48f, 0.30f, 0.22f, 1f) : new Color(0.30f, 0.33f, 0.38f, 1f);
                m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                m.SetColor("_BaseColor", roofCol);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
            }
            matClones[src] = m; ourMats.Add(m);
            return m;
        }

        void AddExtra(string name, Transform parent, Mesh mesh, List<GameObject> list, Material[] mats)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(parent.position, parent.rotation);
            go.transform.SetParent(parent, true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            go.SetActive(false); list.Add(go);
        }

        static Color MeanColor(Texture tex)
        {
            var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(tex, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var o = new Texture2D(64, 64, TextureFormat.RGBA32, false); o.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            Vector4 sum = Vector4.zero; var px = o.GetPixels32(); foreach (var c in px) sum += new Vector4(c.r, c.g, c.b, 255);
            EchoWorldState.SafeDestroy(o);
            sum /= px.Length * 255f;
            return new Color(sum.x, sum.y, sum.z, 1);
        }

        // ------------------------------------------------------------------ faces

        class Face { public Vector3 min = Vector3.one * 1e9f, max = Vector3.one * -1e9f, n; public Vector3 centre => (min + max) * 0.5f; }

        /// <summary>Rebuilds a mesh with one vertex per triangle corner, keeping colour uv and normals, and adds tile data: uv3 = (u, v, layer, bump), tangent = the tile's u axis.
        /// frame turns the mesh into upright metres. Triangles sharing an edge, a swatch and (nearly) a plane form one face. Timber runs along the long side of its face, so grain
        /// follows a beam whichever way it lies. Plaster's v is height above the ground in tile units, which the shader uses for the stone base and damp at the wall foot.</summary>
        static Mesh Faces(Mesh src, Matrix4x4 frame, System.Func<int, int> gridOf, System.Func<int, int, Vector3, float, int> classify, float lift, List<Face> glass, List<Part> parts = null)
        {
            var v = src.vertices; var nrm = src.normals; var uv = src.uv; var inv = frame.inverse;
            var outV = new List<Vector3>(); var outN = new List<Vector3>(); var outUv = new List<Vector2>(); var outT = new List<Vector4>(); var outTile = new List<Vector4>(); var outFace = new List<Vector4>();
            var outSubs = new List<int[]>();
            var ids = new Dictionary<Vector3Int, int>();
            int Weld(Vector3 p) { var k = new Vector3Int(Mathf.RoundToInt(p.x * 500), Mathf.RoundToInt(p.y * 500), Mathf.RoundToInt(p.z * 500)); if (!ids.TryGetValue(k, out var id)) ids[k] = id = ids.Count; return id; }
            var rng = new System.Random(17);

            for (int sub = 0; sub < src.subMeshCount; sub++)
            {
                var t = src.GetTriangles(sub); int n = t.Length / 3; int G = gridOf(sub);
                var cls = new int[n]; var cell = new int[n]; var fn = new Vector3[n]; var parent = new int[n]; var wp = new Vector3[t.Length];
                int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
                var edges = new Dictionary<long, int>();
                for (int i = 0; i < n; i++)
                {
                    parent[i] = i;
                    Vector3 a = wp[i * 3] = frame.MultiplyPoint3x4(v[t[i * 3]]), b = wp[i * 3 + 1] = frame.MultiplyPoint3x4(v[t[i * 3 + 1]]), c = wp[i * 3 + 2] = frame.MultiplyPoint3x4(v[t[i * 3 + 2]]);
                    fn[i] = Vector3.Cross(b - a, c - a).normalized;
                    var u = (uv[t[i * 3]] + uv[t[i * 3 + 1]] + uv[t[i * 3 + 2]]) / 3f;
                    int col = Mathf.Clamp(Mathf.FloorToInt(u.x * G), 0, G - 1), row = Mathf.Clamp(Mathf.FloorToInt((1 - u.y) * G), 0, G - 1);
                    cell[i] = row * G + col; cls[i] = classify(sub, cell[i], fn[i], (a.y + b.y + c.y) / 3f);
                    int ia = Weld(a), ib = Weld(b), ic = Weld(c);
                    foreach (var e in new[] { (ia, ib), (ib, ic), (ic, ia) })
                    {
                        long key = e.Item1 < e.Item2 ? ((long)e.Item1 << 32) | (uint)e.Item2 : ((long)e.Item2 << 32) | (uint)e.Item1;
                        if (edges.TryGetValue(key, out var other)) { if (cell[other] == cell[i] && Vector3.Dot(fn[other], fn[i]) > 0.985f) parent[Find(i)] = Find(other); }
                        else edges[key] = i;
                    }
                }
                var groups = new Dictionary<int, List<int>>();
                for (int i = 0; i < n; i++) { int g = Find(i); if (!groups.TryGetValue(g, out var l)) groups[g] = l = new List<int>(); l.Add(i); }

                var idx = new int[t.Length]; int w = 0;
                foreach (var g in groups.Values)
                {
                    int c0 = cls[g[0]];
                    Vector3 nA = Vector3.zero; foreach (var i in g) nA += fn[i] * Vector3.Cross(wp[i * 3 + 1] - wp[i * 3], wp[i * 3 + 2] - wp[i * 3]).magnitude;
                    nA = nA.sqrMagnitude > 1e-12f ? nA.normalized : fn[g[0]];
                    Vector3 e1 = Mathf.Abs(nA.y) > 0.9f ? Vector3.ProjectOnPlane(Vector3.right, nA).normalized : Vector3.Cross(Vector3.up, nA).normalized;
                    Vector3 e2 = Vector3.Cross(nA, e1);
                    Vector3 tan = e1; int layer = c0; float size = 3f, bump = 4f;
                    var off = new Vector2((float)rng.NextDouble(), (float)rng.NextDouble());
                    if (c0 == WoodAny)
                    {
                        // long axis of the face: principal direction of its corners in the plane
                        float sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0; int m = 0;
                        foreach (var i in g) for (int k = 0; k < 3; k++) { float x = Vector3.Dot(wp[i * 3 + k], e1), y = Vector3.Dot(wp[i * 3 + k], e2); sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y; m++; }
                        sxx -= sx * sx / m; syy -= sy * sy / m; sxy -= sx * sy / m;
                        float ang = 0.5f * Mathf.Atan2(2 * sxy, sxx - syy);
                        tan = (e1 * Mathf.Cos(ang) + e2 * Mathf.Sin(ang)).normalized;
                        var bt = Vector3.Cross(nA, tan); float lo = 1e9f, hi = -1e9f;
                        foreach (var i in g) for (int k = 0; k < 3; k++) { float d = Vector3.Dot(wp[i * 3 + k], bt); lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d); }
                        layer = hi - lo >= 0.55f ? Planks : Beam;
                        bump = layer == Planks ? 4f : 6f;
                    }
                    else if (c0 == Plaster) { size = 6f; off.y = lift / size; bump = 2f; }
                    else if (c0 == Cloth) { layer = ClothTile; size = 2f; bump = 2f; }
                    else if (c0 == Shingle) bump = 3f;
                    else if (c0 == Thatch) bump = 5f;
                    Vector3 bit = Vector3.Cross(nA, tan);
                    float fLo = 1e9f, fHi = -1e9f, fTop = -1e9f, fBot = 1e9f;
                    float gMinY = 1e9f, gMaxY = -1e9f;
                    foreach (var i in g) for (int k = 0; k < 3; k++) { var q = wp[i * 3 + k]; float d = Vector3.Dot(q, tan), h = Vector3.Dot(q, bit); fLo = Mathf.Min(fLo, d); fHi = Mathf.Max(fHi, d); fTop = Mathf.Max(fTop, h); fBot = Mathf.Min(fBot, h); gMinY = Mathf.Min(gMinY, q.y); gMaxY = Mathf.Max(gMaxY, q.y); }
                    float fw = fHi - fLo, fh = fTop - fBot;
                    float worldFaceH = gMaxY - gMinY;
                    // Prevent thin roof eave fascia / gable trim strips (cell 11 slate swatch with |n.y| < 0.3) from being classified as glowing Glass windows!
                    if (c0 == Glass && (Mathf.Abs(nA.y) >= 0.18f || worldFaceH < 0.42f || fw < 0.28f || fw > worldFaceH * 2.8f))
                    {
                        c0 = Shingle;
                        layer = Shingle;
                        bump = 3f;
                    }
                    if (c0 == Glass && glass != null)
                    {
                        var face = new Face { n = nA };
                        foreach (var i in g) for (int k = 0; k < 3; k++) { face.min = Vector3.Min(face.min, wp[i * 3 + k]); face.max = Vector3.Max(face.max, wp[i * 3 + k]); }
                        glass.Add(face);
                    }
                    if (parts != null)
                    {
                        var part = new Part { n = nA, cls = c0 };
                        foreach (var i in g) for (int k = 0; k < 3; k++) part.tri.Add(wp[i * 3 + k]);
                        parts.Add(part);
                    }
                    // Plaster walls compose stone, damp and stains per face (§463): x across the face, distance below its top, width, on/off.
                    // Sails and small panels stay plain; a curved tower's narrow facets get no side edges, or each facet would show a dirty stripe.
                    bool structured = c0 == Plaster && Mathf.Abs(nA.y) < 0.3f && fw * fh >= 6f;
                    bool narrow = fw < 1.6f;
                    var tOS = inv.MultiplyVector(tan).normalized;
                    bool plain = c0 < 0;
                    foreach (var i in g) for (int k = 0; k < 3; k++)
                    {
                        int vi = t[i * 3 + k]; var p = wp[i * 3 + k];
                        idx[w++] = outV.Count;
                        outV.Add(v[vi]); outN.Add(nrm[vi]); outUv.Add(uv[vi]); outT.Add(new Vector4(tOS.x, tOS.y, tOS.z, 1));
                        outTile.Add(plain ? new Vector4(0f, 0f, c0, 0f) : new Vector4(Vector3.Dot(p, tan) / size + off.x, Vector3.Dot(p, bit) / size + off.y, layer, bump));
                        outFace.Add(structured ? new Vector4(narrow ? 500f : Vector3.Dot(p, tan) - fLo, fTop - Vector3.Dot(p, bit), narrow ? 1000f : fw, 1f) : Vector4.zero);
                    }
                }
                outSubs.Add(idx);
            }
            var mesh = new Mesh { name = src.name + " (Tiles)", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(outV); mesh.SetNormals(outN); mesh.SetUVs(0, outUv); mesh.SetTangents(outT); mesh.SetUVs(3, outTile); mesh.SetUVs(4, outFace);
            mesh.subMeshCount = outSubs.Count;
            for (int i = 0; i < outSubs.Count; i++) mesh.SetTriangles(outSubs[i], i, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ------------------------------------------------------------------ window boxes

        void WindowBoxes(Built built_, List<Face> glass, Atlas atlas, float lift, string name)
        {
            // Window panes come as several faces: merge those close together in one plane.
            var wins = new List<Face>();
            foreach (var g in glass)
            {
                Face hit = null;
                foreach (var w in wins)
                {
                    if (Vector3.Dot(w.n, g.n) < 0.95f) continue;
                    var d = g.centre - w.centre; if (Mathf.Abs(Vector3.Dot(d, w.n)) > 0.3f) continue;
                    var sep = Vector3.ProjectOnPlane(d, w.n); if (sep.magnitude < (w.max - w.min).magnitude * 0.5f + 0.5f) { hit = w; break; }
                }
                if (hit == null) wins.Add(new Face { n = g.n, min = g.min, max = g.max }); else { hit.min = Vector3.Min(hit.min, g.min); hit.max = Vector3.Max(hit.max, g.max); }
            }
            var box = new List<Vector3>(); var boxN = new List<Vector3>(); var boxUv = new List<Vector2>(); var boxT = new List<int>();
            var leaf = new List<Vector3>(); var leafN = new List<Vector3>(); var leafUv = new List<Vector2>(); var leafC = new List<Color32>(); var leafT = new List<int>();
            var bloom = new List<Vector3>(); var bloomN = new List<Vector3>(); var bloomUv = new List<Vector2>(); var bloomC = new List<Color32>(); var bloomT = new List<int>();
            var rng = new System.Random(name.GetHashCode()); float F(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            Vector2 CellUv(int cell) => new Vector2((cell % atlas.grid + 0.5f) / atlas.grid, 1 - (cell / atlas.grid + 0.5f) / atlas.grid);
            Vector2 wood = CellUv(atlas.woodCell), soil = CellUv(atlas.soilCell);
            int count = 0;
            foreach (var w in wins)
            {
                var n = new Vector3(w.n.x, 0, w.n.z).normalized; var right = Vector3.Cross(Vector3.up, n).normalized;
                var size = w.max - w.min; float width = Mathf.Abs(size.x * right.x) + Mathf.Abs(size.z * right.z);
                if (width < 0.5f || width > 4f || size.y < 0.4f || w.min.y + lift < 0.6f) continue;
                if (rng.NextDouble() > 0.65) continue;                  // not every sill has one
                var c = w.centre; c.y = w.min.y - 0.17f; c += n * 0.17f;
                float bw = width + 0.2f; const float bd = 0.3f, bh = 0.22f;
                Box(box, boxN, boxUv, boxT, c, right, Vector3.up, n, new Vector3(bw, bh, bd), wood);
                Box(box, boxN, boxUv, boxT, c + Vector3.up * bh * 0.42f, right, Vector3.up, n, new Vector3(bw - 0.05f, bh * 0.2f, bd - 0.05f), soil);
                foreach (float sgn in new[] { -0.36f, 0.36f })
                    Box(box, boxN, boxUv, boxT, c + right * bw * sgn - Vector3.up * (bh * 0.5f + 0.06f) - n * 0.03f, right, Vector3.up, n, new Vector3(0.07f, 0.13f, bd * 0.8f), wood);
                int cards = Mathf.RoundToInt(bw * 11);
                for (int i = 0; i < cards; i++)
                {
                    var p = c + right * F(-bw * 0.48f, bw * 0.48f) + n * F(-0.1f, 0.15f) + Vector3.up * (bh * 0.5f + F(0.04f, 0.18f));
                    Card(leaf, leafN, leafUv, leafC, leafT, p, F(0.26f, 0.42f), n, F(0, 6.28f), F(0.62f, 1f), rng);
                }
                for (int i = 0; i < cards; i++)
                {
                    var p = c + right * F(-bw * 0.48f, bw * 0.48f) + n * F(-0.02f, 0.2f) + Vector3.up * (bh * 0.5f + F(0.1f, 0.26f));
                    Card(bloom, bloomN, bloomUv, bloomC, bloomT, p, F(0.2f, 0.32f), n, F(0, 6.28f), F(0.85f, 1f), rng);
                }
                count++;
            }
            Debug.Log($"[TownMaterials] {name}: {glass.Count} panes, {wins.Count} windows, {count} window boxes");
            if (count == 0) return;
            var bm = new Mesh { name = "Window boxes", indexFormat = IndexFormat.UInt32 };
            bm.SetVertices(box); bm.SetNormals(boxN); bm.SetUVs(0, boxUv); bm.SetTriangles(boxT, 0); bm.RecalculateBounds();
            built_.boxes = Faces(bm, Matrix4x4.identity, s => atlas.grid, (s, cell, nn, y) => atlas.classify(cell, nn), 0f, null);
            built_.leaves = PlainMesh("Window leaves", leaf, leafN, leafUv, leafC, leafT);
            built_.flowers = PlainMesh("Window flowers", bloom, bloomN, bloomUv, bloomC, bloomT);
        }

        static Mesh PlainMesh(string name, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<Color32> c, List<int> t)
        {
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(c); m.SetTriangles(t, 0); m.RecalculateBounds(); return m;
        }

        static void Box(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, Vector3 c, Vector3 r, Vector3 u, Vector3 f, Vector3 s, Vector2 cell)
        {
            Vector3 hx = r * s.x * 0.5f, hy = u * s.y * 0.5f, hz = f * s.z * 0.5f;
            void Q(Vector3 nn, Vector3 a, Vector3 b)
            {
                int i = v.Count; var o = c + nn;
                v.Add(o - a - b); v.Add(o - a + b); v.Add(o + a + b); v.Add(o + a - b);
                for (int k = 0; k < 4; k++) { n.Add(nn.normalized); uv.Add(cell); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            Q(hz, hx, hy); Q(-hz, -hx, hy); Q(hx, -hz, hy); Q(-hx, hz, hy); Q(hy, -hx, hz); Q(-hy, hx, hz);
        }

        static void Card(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<Color32> c, List<int> t, Vector3 p, float size, Vector3 normal, float spin, float shade, System.Random rng)
        {
            var nn = (normal + Vector3.up * 0.6f).normalized;
            var fw = (nn + new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 0.9f).normalized;
            var a = Vector3.Cross(fw, Mathf.Abs(fw.y) > 0.9f ? Vector3.right : Vector3.up).normalized; var b = Vector3.Cross(fw, a);
            float cs = Mathf.Cos(spin) * size * 0.5f, sn = Mathf.Sin(spin) * size * 0.5f;
            var ax = a * cs + b * sn; var ay = b * cs - a * sn;
            int i = v.Count; byte sh = (byte)(shade * 255); var col = new Color32(sh, sh, sh, (byte)rng.Next(256));
            v.Add(p - ax - ay); v.Add(p - ax + ay); v.Add(p + ax + ay); v.Add(p + ax - ay);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
            for (int k = 0; k < 4; k++) { n.Add(nn); c.Add(col); }
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        // ------------------------------------------------------------------ trees and bushes

        const int TreeVariants = 3;

        void UpgradeTree(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var mats = r.sharedMaterials; Material leaf = null, bark = null;
            foreach (var m in mats) { if (m && m.shader.name == "Echo/Foliage") leaf = m; else if (m) bark = m; }
            if (!leaf || !bark) return;
            // the object's turn, scale and collider stay; only its mesh changes. Variant from position, so a clone in the same spot is the same tree.
            var src = f.sharedMesh; var p = r.transform.position;
            int variant = Mathf.Abs(Mathf.RoundToInt(p.x * 7.3f) + Mathf.RoundToInt(p.z * 3.1f)) % TreeVariants;
            string key = src.GetInstanceID() + "|" + variant;
            if (!treeMeshes.TryGetValue(key, out var mesh))
            {
                mesh = EchoClumpTree.Build(src.name + " (Clumps)", 11 + treeMeshes.Count * 7, src.bounds.size.y);
                mesh.RecalculateTangents();
                treeMeshes[key] = mesh; ours.Add(mesh);
            }
            var lm = LeafClone(leaf);
            lm.SetColor("_Tint", new Color(0.54f, 0.68f, 0.42f, 1f));
            lm.SetFloat("_Wind", 0.11f);
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = new[] { BarkClone(bark, "tile_bark_oak"), lm } });
        }

        void UpgradeFir(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var mats = r.sharedMaterials; Material leaf = null, bark = null;
            foreach (var m in mats) { if (m && m.shader.name == "Echo/Foliage") leaf = m; else if (m) bark = m; }
            if (!leaf || !bark) return;
            var src = f.sharedMesh; var p = r.transform.position;
            float scale = r.transform.lossyScale.y; if (scale < 2f) scale = 1f;   // ordinary firs share meshes; only the giants need their own
            int variant = Mathf.Abs(Mathf.RoundToInt(p.x * 7.3f) + Mathf.RoundToInt(p.z * 3.1f)) % TreeVariants;
            string key = src.GetInstanceID() + "|" + variant + "|" + scale.ToString("F1");
            if (!treeMeshes.TryGetValue(key, out var mesh))
            {
                var b = src.bounds;
                mesh = EchoClumpTree.BuildFir(src.name + " (Boughs)", 23 + treeMeshes.Count * 5, b.size.y, Mathf.Max(b.size.x, b.size.z) * 0.5f, b.min.y, scale);
                mesh.RecalculateTangents();
                treeMeshes[key] = mesh; ours.Add(mesh);
            }
            if (!firClones.TryGetValue(leaf, out var fm))
            {
                fm = EchoLeaf(leaf, "fir_bough");
                fm.SetColor("_Tint", new Color(0.46f, 0.62f, 0.48f, 1f));
                fm.SetFloat("_Wind", 0.07f);
                firClones[leaf] = fm; ourMats.Add(fm);
            }
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = new[] { BarkClone(bark, "tile_bark_pine"), fm } });
        }
        readonly Dictionary<Material, Material> firClones = new();
        readonly Dictionary<string, Material> barkClones = new();
        readonly Dictionary<string, Texture2D> barkNormals = new();

        void UpgradeFlowerBed(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var leaf = LeafSource(); if (!leaf) return;
            var src = f.sharedMesh; var p = r.transform.position;
            int variant = Mathf.Abs(Mathf.RoundToInt(p.x * 7.3f) + Mathf.RoundToInt(p.z * 3.1f)) % TreeVariants;
            string key = src.GetInstanceID() + "|" + variant;
            if (!treeMeshes.TryGetValue(key, out var mesh))
            {
                var b = src.bounds;
                mesh = EchoClumpTree.BuildFlowerBed(src.name + " (Bed)", 41 + treeMeshes.Count * 3, b.size, new Vector3(b.center.x, b.min.y, b.center.z));
                treeMeshes[key] = mesh; ours.Add(mesh);
            }
            if (!flowerMat) { flowerMat = EchoLeaf(leaf, "flower_clump"); flowerMat.SetColor("_Tint", new Color(0.5f, 0.46f, 0.46f)); }
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = new[] { LeafClone(leaf), flowerMat } });
        }

        // Standing grass & flowers (Echo/Grass): deep grounded olive-moss roots + sunlit golden-meadow tips + crisp 10-band HD-2D palette.
        static void TuneStandingGrass()
        {
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader || m.shader.name != "Echo/Grass") continue;
                m.SetFloat("_PixelLevels", 10f);
                if (m.name.StartsWith("Grass")) { m.SetColor("_Root", new Color(0.22f, 0.31f, 0.16f, 1f)); m.SetColor("_Tip", new Color(0.56f, 0.66f, 0.34f, 1f)); }
                else if (m.name.StartsWith("Flowers")) { m.SetColor("_Root", new Color(0.26f, 0.35f, 0.18f, 1f)); m.SetColor("_Tip", new Color(0.62f, 0.66f, 0.52f, 1f)); }
            }
        }

        // The town kit's grass tufts are bright faceted blades; they become soft upright cards in the colours of the painted ground.
        void UpgradeGrass(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var leaf = LeafSource(); if (!leaf) return;
            var src = f.sharedMesh; var p = r.transform.position;
            int variant = Mathf.Abs(Mathf.RoundToInt(p.x * 7.3f) + Mathf.RoundToInt(p.z * 3.1f)) % TreeVariants;
            string key = src.GetInstanceID() + "|" + variant;
            if (!treeMeshes.TryGetValue(key, out var mesh))
            {
                var b = src.bounds;
                mesh = EchoClumpTree.BuildGrassTuft(src.name + " (Tuft)", 67 + treeMeshes.Count * 3, b.size, new Vector3(b.center.x, b.min.y, b.center.z), r.name.Contains("flower") ? 4 : 0);
                treeMeshes[key] = mesh; ours.Add(mesh);
            }
            if (!grassMat)
            {
                grassMat = EchoLeaf(leaf, "grass_tuft"); grassMat.SetColor("_Tint", new Color(0.44f, 0.56f, 0.32f, 1f)); ourMats.Add(grassMat);
                grassMat.GetTexture("_MainTex").wrapMode = TextureWrapMode.Clamp;
            }
            if (!flowerMat) { flowerMat = EchoLeaf(leaf, "flower_clump"); flowerMat.SetColor("_Tint", new Color(0.5f, 0.46f, 0.46f)); }
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = new[] { grassMat, flowerMat } });
        }
        Material grassMat;

        // The town kit's shrubs are faceted balls; they become the same clump bush as the valley's.
        void UpgradeKitShrub(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var leaf = LeafSource(); if (!leaf) return;
            var src = f.sharedMesh; var p = r.transform.position;
            int variant = Mathf.Abs(Mathf.RoundToInt(p.x * 7.3f) + Mathf.RoundToInt(p.z * 3.1f)) % TreeVariants;
            string key = src.GetInstanceID() + "|" + variant;
            if (!treeMeshes.TryGetValue(key, out var mesh))
            {
                var b = src.bounds;
                mesh = EchoClumpTree.BuildBush(src.name + " (Clumps)", 53 + treeMeshes.Count * 3, b.size, new Vector3(b.center.x, b.min.y, b.center.z));
                treeMeshes[key] = mesh; ours.Add(mesh);
            }
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = new[] { r.sharedMaterial, LeafClone(leaf) } });
        }

        void UpgradeLump(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var src = f.sharedMesh; if (!src.isReadable || src.vertexCount > 100000) return;
            if (!lumpMeshes.TryGetValue(src, out var mesh))
            {
                mesh = Instantiate(src); mesh.name = src.name + " (Round)";
                var v = mesh.vertices; var sum = new Dictionary<Vector3Int, Vector3>();
                Vector3Int K(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 500), Mathf.RoundToInt(p.y * 500), Mathf.RoundToInt(p.z * 500));
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var t = mesh.GetTriangles(sub);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        var fn = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);   // length = area weight
                        for (int k = 0; k < 3; k++) { var key = K(v[t[i + k]]); sum.TryGetValue(key, out var a); sum[key] = a + fn; }
                    }
                }
                var nrm = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) nrm[i] = sum.TryGetValue(K(v[i]), out var a) && a.sqrMagnitude > 0 ? a.normalized : Vector3.up;
                mesh.normals = nrm;
                lumpMeshes[src] = mesh; ours.Add(mesh);
            }
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = r.sharedMaterials });
        }
        readonly Dictionary<Mesh, Mesh> lumpMeshes = new();

        // Clumps of the same leaf card as the trees, so bushes and crowns read as one plant family.
        void UpgradeBush(MeshRenderer r, MeshFilter f, List<Swap> fresh)
        {
            var mats = r.sharedMaterials; var nm = new Material[mats.Length]; bool any = false;
            for (int i = 0; i < mats.Length; i++)
            {
                nm[i] = mats[i];
                if (mats[i] && mats[i].shader.name == "Echo/Foliage") { nm[i] = LeafClone(mats[i]); any = true; }
                else if (mats[i]) nm[i] = BarkClone(mats[i], "tile_bark_oak");
            }
            if (!any || mats.Length != 2) return;
            var src = f.sharedMesh; var p = r.transform.position;
            int variant = Mathf.Abs(Mathf.RoundToInt(p.x * 7.3f) + Mathf.RoundToInt(p.z * 3.1f)) % TreeVariants;
            string key = src.GetInstanceID() + "|" + variant;
            if (!treeMeshes.TryGetValue(key, out var mesh))
            {
                var b = src.bounds;
                mesh = EchoClumpTree.BuildBush(src.name + " (Clumps)", 37 + treeMeshes.Count * 3, b.size, new Vector3(b.center.x, b.min.y, b.center.z));
                treeMeshes[key] = mesh; ours.Add(mesh);
            }
            fresh.Add(new Swap { r = r, f = f, newMesh = mesh, newMats = nm });
        }

        Material LeafSource()
        {
            if (leafSource) return leafSource;
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r.name.StartsWith("tree_b")) continue;
                foreach (var m in r.sharedMaterials) if (m && m.shader && m.shader.name == "Echo/Foliage" && !ourMats.Contains(m)) return leafSource = m;
            }
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m && m.shader && m.shader.name == "Echo/Foliage" && !ourMats.Contains(m)) return leafSource = m;
            return null;
        }

        Material BarkSource()
        {
            if (barkSource) return barkSource;
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r.name.StartsWith("tree_b")) continue;
                foreach (var m in r.sharedMaterials) if (m && m.shader && m.shader.name != "Echo/Foliage" && !ourMats.Contains(m)) return barkSource = m;
            }
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Echo/KitLit");
            return lit ? (barkSource = new Material(lit) { name = "EchoBarkFallback" }) : null;
        }

        Material LeafClone(Material src)
        {
            if (ourMats.Contains(src)) return src;
            if (leafClones.TryGetValue(src, out var m)) return m;
            m = EchoLeaf(src, "leaf_clump");
            m.SetColor("_Tint", new Color(0.54f, 0.68f, 0.42f, 1f));
            leafClones[src] = m; ourMats.Add(m);
            return m;
        }

        Material BarkClone(Material src, string texName)
        {
            if (!src || ourMats.Contains(src)) return src;
            string key = src.GetInstanceID() + "|" + texName;
            if (barkClones.TryGetValue(key, out var m)) return m;
            m = new Material(src) { name = src.name + " " + texName };
            var t = Resources.Load<Texture2D>("EchoMaterials/" + texName);
            if (t)
            {
                t.wrapMode = TextureWrapMode.Repeat;
                t.filterMode = FilterMode.Point;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", t);

                // Runtime Sobel 3x3 height-to-normal map from bark luminance so trunks have deep crisp fissures in sunlight
                var norm = GetOrBuildBarkNormal(texName, t);
                if (norm && m.HasProperty("_BumpMap"))
                {
                    m.SetTexture("_BumpMap", norm);
                    if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1.15f);
                    m.EnableKeyword("_NORMALMAP");
                }
            }
            else if (m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", null);
                m.DisableKeyword("_NORMALMAP");
            }
            EnablePbr(m);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.06f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.92f, 0.86f, 0.78f, 1f));
            barkClones[key] = m; ourMats.Add(m);
            return m;
        }

        Texture2D GetOrBuildBarkNormal(string texName, Texture2D src)
        {
            if (barkNormals.TryGetValue(texName, out var cached) && cached) return cached;
            int w = src.width, h = src.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            var prevFilter = src.filterMode;
            src.filterMode = FilterMode.Point;
            Color32[] px;
            Texture2D tmp = null;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tmp.Apply(false, false);
                px = tmp.GetPixels32();
            }
            finally
            {
                src.filterMode = prevFilter;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (tmp) EchoWorldState.SafeDestroy(tmp);
            }

            var lum = new float[w * h];
            for (int i = 0; i < px.Length; i++)
                lum[i] = (0.299f * px[i].r + 0.587f * px[i].g + 0.114f * px[i].b) / 255f;

            const float Strength = 3.2f;
            var outPx = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                int ym = (y - 1 + h) % h, yp = (y + 1) % h;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x - 1 + w) % w, xp = (x + 1) % w;
                    float dX = (lum[ym * w + xp] + 2f * lum[y * w + xp] + lum[yp * w + xp])
                             - (lum[ym * w + xm] + 2f * lum[y * w + xm] + lum[yp * w + xm]);
                    float dY = (lum[yp * w + xm] + 2f * lum[yp * w + x] + lum[yp * w + xp])
                             - (lum[ym * w + xm] + 2f * lum[ym * w + x] + lum[ym * w + xp]);
                    Vector3 n = new Vector3(-dX * Strength, -dY * Strength, 1f).normalized;
                    outPx[y * w + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            var norm = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                name = texName + "_sobel_n",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            norm.SetPixels32(outPx);
            norm.Apply(true, Application.isPlaying);
            barkNormals[texName] = norm;
            return norm;
        }

        static Material EchoLeaf(Material src, string tex)
        {
            var m = new Material(src) { name = src.name + " " + tex };
            var t = Resources.Load<Texture2D>("EchoMaterials/" + tex);
            if (t) t.filterMode = FilterMode.Point;
            m.SetTexture("_MainTex", t); m.SetFloat("_Soft", 0f); m.SetFloat("_PixelLevels", 9f);
            return m;
        }

        // ------------------------------------------------------------------ House_Home & corrupted normal-map repair

        static void ClearCorruptedBumpMap(Material m)
        {
            if (!m || !m.HasProperty("_BumpMap")) return;
            var bump = m.GetTexture("_BumpMap");
            if (!bump) return;
            var baseTex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
            var mainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            string bn = (bump.name ?? string.Empty).ToLowerInvariant();
            bool validNormal = bn.EndsWith("_n") || bn.Contains("norm") || bn.Contains("bump") || bn.Contains("_nor");
            if (bump == baseTex || bump == mainTex || !validNormal)
            {
                m.SetTexture("_BumpMap", null);
                m.DisableKeyword("_NORMALMAP");
            }
        }

        void SanitizeAndUpgradeHouseHome(List<Swap> fresh, List<GameObject> freshExtras)
        {
            // 1. Globally clear sRGB diffuse textures mistakenly bound into _BumpMap on Echo/KitLit or URP/Lit
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader || ourMats.Contains(m)) continue;
                string sn = m.shader.name;
                if (sn == "Echo/KitLit" || sn == "Universal Render Pipeline/Lit")
                    ClearCorruptedBumpMap(m);
            }

            var houseHome = GameObject.Find("House_Home");
            if (!houseHome) return;

            // 2. Repair House_Home/Exterior/Model (undo EchoPolyHaven's HDR white roof/leaf split & replace the 3 chalk-white courtyard trees with EchoClumpTrees)
            if (!houseHomeUpgraded)
            {
                houseHomeUpgraded = true;
                var ext = houseHome.transform.Find("Exterior");
                var modelTr = ext ? ext.Find("Model") : null;
                if (modelTr)
                {
                    var mf = modelTr.GetComponent<MeshFilter>();
                    var mr = modelTr.GetComponent<MeshRenderer>();
                    var mc = modelTr.GetComponent<MeshCollider>();

                    if (mf && mr && mf.sharedMesh && mf.sharedMesh.name == "HouseHome_Ext_Body")
                    {
                        var curMats = mr.sharedMaterials;
                        if (curMats.Length > mf.sharedMesh.subMeshCount)
                        {
                            var trimmed = new Material[mf.sharedMesh.subMeshCount];
                            System.Array.Copy(curMats, trimmed, mf.sharedMesh.subMeshCount);
                            curMats = trimmed;
                        }
                        mr.sharedMaterials = BuildHouseHomeMaterials(curMats);
                        seen.Add(mr.GetInstanceID());
                        if (ext.Find("HouseHome_Tree_0") == null)
                            SpawnHouseHomeYardTrees(houseHome.transform, ext, modelTr);
                    }
                    else
                    {
                        Mesh cleanSrc = null;
                        if (mc && mc.sharedMesh && mc.sharedMesh.isReadable && mc.sharedMesh.subMeshCount == 51)
                            cleanSrc = mc.sharedMesh;
                        else if (mf && mf.sharedMesh && mf.sharedMesh.isReadable && mf.sharedMesh.subMeshCount == 51)
                            cleanSrc = mf.sharedMesh;
                        else
                        {
                            foreach (var asset in Resources.FindObjectsOfTypeAll<Mesh>())
                                if (asset && asset.name == "RudyHouse_upright" && asset.isReadable && asset.subMeshCount == 51)
                                { cleanSrc = asset; break; }
                        }

                        if (cleanSrc && mf && mr)
                        {
                            var curMats = mr.sharedMaterials;
                            if (curMats.Length > cleanSrc.subMeshCount)
                            {
                                var trimmed = new Material[cleanSrc.subMeshCount];
                                System.Array.Copy(curMats, trimmed, cleanSrc.subMeshCount);
                                curMats = trimmed;
                            }

                            var vs = cleanSrc.vertices;
                            var rebuilt = Instantiate(cleanSrc);
                            rebuilt.name = "RudyHouse_upright_HD2D";

                            // Strip the 3 courtyard ghost trees' untextured leaf canopies (submeshes 27..32) while keeping front-wall climbing ivy
                            for (int sub = 27; sub <= 32 && sub < rebuilt.subMeshCount; sub++)
                            {
                                var tris = cleanSrc.GetTriangles(sub);
                                var kept = new List<int>(tris.Length / 4);
                                for (int i = 0; i + 2 < tris.Length; i += 3)
                                {
                                    Vector3 c = (vs[tris[i]] + vs[tris[i + 1]] + vs[tris[i + 2]]) * (1f / 3f);
                                    bool isCourtyardCanopy = c.y > 0.85f && Mathf.Abs(c.x) > 5.4f && c.z < -4.0f;
                                    if (!isCourtyardCanopy) { kept.Add(tris[i]); kept.Add(tris[i + 1]); kept.Add(tris[i + 2]); }
                                }
                                rebuilt.SetTriangles(kept, sub, false);
                            }

                            // Strip bare stick trunks & upper twigs of the 3 courtyard trees from BOTH submesh 0 and submesh 9 (safe from |x| >= 9.5 picket fence & |x| <= 8.2 house)
                            Vector2 t0 = new Vector2(-8.85f, -8.20f), t1 = new Vector2(9.10f, -6.05f), t2 = new Vector2(8.10f, -8.65f);
                            foreach (int wSub in new[] { 0, 9 })
                            {
                                if (wSub >= rebuilt.subMeshCount) continue;
                                var trisW = cleanSrc.GetTriangles(wSub);
                                var keptW = new List<int>(trisW.Length);
                                for (int i = 0; i + 2 < trisW.Length; i += 3)
                                {
                                    Vector3 c = (vs[trisW[i]] + vs[trisW[i + 1]] + vs[trisW[i + 2]]) * (1f / 3f);
                                    Vector2 xz = new Vector2(c.x, c.z);
                                    bool highBranch = c.y > 2.62f && Mathf.Abs(c.x) > 6.2f && c.z < -4.5f;
                                    bool leftGhostTrunk = c.y > 0.05f && (xz - t0).sqrMagnitude < 0.75f;
                                    bool rightGhostTrunk = c.y > 0.05f && ((xz - t1).sqrMagnitude < 0.18f || (xz - t2).sqrMagnitude < 0.16f);
                                    if (!highBranch && !leftGhostTrunk && !rightGhostTrunk)
                                    {
                                        keptW.Add(trisW[i]); keptW.Add(trisW[i + 1]); keptW.Add(trisW[i + 2]);
                                    }
                                }
                                rebuilt.SetTriangles(keptW, wSub, false);
                            }

                            PopulateHouseHomeTileStreams(rebuilt, houseHome.transform, modelTr, isInterior: false);
                            mf.sharedMesh = rebuilt;
                            bool gateWillBuild = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nogate") < 0;
                            if (mc && !gateWillBuild) mc.sharedMesh = rebuilt;
                            mr.sharedMaterials = BuildHouseHomeMaterials(curMats);
                            ours.Add(rebuilt);
                            seen.Add(mr.GetInstanceID());
                            if (!gateWillBuild) rebuilt.UploadMeshData(true);

                            SpawnHouseHomeYardTrees(houseHome.transform, ext, modelTr);
                        }
                    }
                }
            }

            // 3. Upgrade House_Home/Interior, standalone child trees/bushes & runtime-cloned HouseHome materials
            var leafSrc = LeafSource();
            var barkSrc = BarkSource();
            foreach (var r in houseHome.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r) continue;
                var f = r.GetComponent<MeshFilter>();
                if (f && f.sharedMesh && !ours.Contains(f.sharedMesh) && leafSrc && barkSrc)
                {
                    string rn = (r.name ?? string.Empty).ToLowerInvariant();
                    if (rn.Contains("tree") || rn.Contains("leaf") || rn.Contains("leaves") || rn.Contains("foliage") || rn.Contains("bush") || rn.Contains("canopy"))
                    {
                        var b = f.sharedMesh.bounds;
                        bool isBush = rn.Contains("bush") || b.size.y < 2.2f;
                        var cMesh = isBush
                            ? EchoClumpTree.BuildBush(r.name + " (Clumps)", 401 + r.GetInstanceID() % 97, b.size, new Vector3(b.center.x, b.min.y, b.center.z))
                            : EchoClumpTree.Build(r.name + " (Clumps)", 401 + Mathf.Abs(r.GetInstanceID() % 97), Mathf.Max(b.size.y, 3.5f));
                        cMesh.RecalculateTangents();
                        cMesh.UploadMeshData(true);
                        ours.Add(cMesh);
                        f.sharedMesh = cMesh;
                        r.sharedMaterials = new[] { BarkClone(barkSrc, "tile_bark_oak"), LeafClone(leafSrc) };
                        seen.Add(r.GetInstanceID());
                        continue;
                    }
                }

                if (f && f.sharedMesh && r.name == "Interior" && !ours.Contains(f.sharedMesh) &&
                    f.sharedMesh.name != "HouseHome_Int_HD2D" && f.sharedMesh.isReadable)
                {
                    var intClone = Instantiate(f.sharedMesh);
                    intClone.name = f.sharedMesh.name + "_HD2D";
                    PopulateHouseHomeTileStreams(intClone, houseHome.transform, r.transform, isInterior: true);
                    intClone.UploadMeshData(true);
                    f.sharedMesh = intClone;
                    ours.Add(intClone);
                }

                r.sharedMaterials = BuildHouseHomeMaterials(r.sharedMaterials);
                seen.Add(r.GetInstanceID());
            }
        }

        static (int tileClass, float size, float bump) ClassifyHouseHomeSubmesh(int sub, bool isInterior)
        {
            if (isInterior)
            {
                switch (sub)
                {
                    case 0: case 5:
                        return (Plaster, 6f, 2.0f);
                    case 1:
                        return (Stone, 3f, 4.0f);
                    case 2: case 6:
                        return (Beam, 3f, 4.5f);
                    case 3: case 4: case 10: case 13: case 19:
                        return (Planks, 3f, 3.5f);
                    case 7: case 8:
                        return (Iron, 1f, 0f);
                    case 9: case 11: case 12: case 15: case 16: case 17: case 18:
                        return (ClothTile, 2.2f, 1.8f);
                    default:
                        return (None, 1f, 0f);
                }
            }

            switch (sub)
            {
                case 7: case 39:
                    return (Plaster, 6f, 2.2f);
                case 0: case 6:
                    return (Beam, 3f, 4.8f);
                case 9: case 37: case 38: case 41: case 44: case 50:
                    return (Planks, 3f, 3.8f);
                case 1: case 2: case 3: case 4: case 5: case 24:
                    return (Stone, 3f, 4.2f);
                case 13:
                    return (Shingle, 3.0f, 3.0f);
                case 14: case 15: case 16: case 17: case 18: case 19: case 20:
                    return (Thatch, 2.8f, 2.4f);
                case 8:
                    return (Glass, 1f, 0f);
                case 40: case 42: case 43: case 46: case 47: case 48: case 49:
                    return (ClothTile, 2.2f, 1.8f);
                case 10: case 11: case 12:
                    return (Iron, 1f, 0f);
                default:
                    return (None, 1f, 0f);
            }
        }

        void SpawnHouseHomeYardTrees(Transform homeRoot, Transform ext, Transform modelTr)
        {
            var leaf = LeafSource();
            var bark = BarkSource();
            if (!leaf || !bark) return;
            var barkMat = BarkClone(bark, "tile_bark_oak");
            var leafMat = LeafClone(leaf);
            var spots = new (Vector3 localPos, float height, int seed)[]
            {
                (new Vector3(-12.4f, 0f, -6.5f), 5.6f, 307),
                (new Vector3( 12.6f, 0f, -5.8f), 5.3f, 313),
                (new Vector3(  6.8f, 0f, -14.2f), 4.9f, 331),
            };
            for (int ti = 0; ti < spots.Length; ti++)
            {
                var treeMesh = EchoClumpTree.Build($"HouseHome_ClumpTreeMesh_{ti}", spots[ti].seed, spots[ti].height);
                treeMesh.RecalculateTangents();
                treeMesh.UploadMeshData(true);
                ours.Add(treeMesh);
                Vector3 wp = homeRoot.TransformPoint(spots[ti].localPos);
                if (EchoTerrain.Active) wp.y = EchoTerrain.Height(wp.x, wp.z);
                var tgo = new GameObject($"HouseHome_Tree_{ti}");
                tgo.transform.SetPositionAndRotation(wp, Quaternion.Euler(0f, ti * 117f, 0f));
                tgo.transform.SetParent(ext, true);
                tgo.layer = modelTr.gameObject.layer;
                tgo.AddComponent<MeshFilter>().sharedMesh = treeMesh;
                var tmr = tgo.AddComponent<MeshRenderer>();
                tmr.sharedMaterials = new[] { barkMat, leafMat };
                tmr.shadowCastingMode = ShadowCastingMode.On;
                tmr.receiveShadows = true;
                seen.Add(tmr.GetInstanceID());
            }
        }

        public static void PopulateHouseHomeTileStreams(Mesh mesh, Transform homeRoot, Transform meshTr, bool isInterior)
        {
            if (!mesh) return;
            var vs = mesh.vertices;
            var nrms = mesh.normals;
            int vCount = vs.Length;
            if (vCount == 0 || nrms == null || nrms.Length != vCount) return;

            Matrix4x4 toHome = homeRoot.worldToLocalMatrix * meshTr.localToWorldMatrix;
            Matrix4x4 toObj = toHome.inverse;

            var tileArr = new Vector4[vCount];
            var faceArr = new Vector4[vCount];
            var existingTan = mesh.tangents;
            var tanArr = existingTan != null && existingTan.Length == vCount ? existingTan : new Vector4[vCount];
            if (existingTan == null || existingTan.Length != vCount)
                for (int i = 0; i < vCount; i++) tanArr[i] = new Vector4(1f, 0f, 0f, 1f);

            int subCount = mesh.subMeshCount;
            for (int sub = 0; sub < subCount; sub++)
            {
                var (tileClass, size, bump) = ClassifyHouseHomeSubmesh(sub, isInterior);
                var tris = mesh.GetTriangles(sub);
                if (tris == null || tris.Length < 3) continue;

                if (tileClass < 0)
                {
                    Vector4 plainTile = (tileClass == Iron || tileClass == Glass) ? new Vector4(0f, 0f, tileClass, 0f) : Vector4.zero;
                    for (int t = 0; t < tris.Length; t++)
                    {
                        int vi = tris[t];
                        tileArr[vi] = plainTile;
                        faceArr[vi] = Vector4.zero;
                    }
                    continue;
                }

                bool woodGrain = tileClass == Beam || tileClass == Planks;
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                    bool verticalWood = false;
                    if (woodGrain)
                    {
                        Vector3 p0 = toHome.MultiplyPoint3x4(vs[i0]);
                        Vector3 p1 = toHome.MultiplyPoint3x4(vs[i1]);
                        Vector3 p2 = toHome.MultiplyPoint3x4(vs[i2]);
                        float dx = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x)) - Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x));
                        float dy = Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y)) - Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y));
                        float dz = Mathf.Max(p0.z, Mathf.Max(p1.z, p2.z)) - Mathf.Min(p0.z, Mathf.Min(p1.z, p2.z));
                        verticalWood = dy > Mathf.Max(dx, dz) * 1.15f;
                    }

                    for (int k = 0; k < 3; k++)
                    {
                        int vi = tris[i + k];
                        Vector3 pH = toHome.MultiplyPoint3x4(vs[vi]);
                        Vector3 nH = toHome.MultiplyVector(nrms[vi]);
                        if (nH.sqrMagnitude < 1e-6f) nH = Vector3.up;
                        else nH.Normalize();

                        Vector3 refAxis;
                        if (verticalWood && Mathf.Abs(nH.y) < 0.8f)
                            refAxis = Vector3.up;
                        else if (Mathf.Abs(nH.y) > 0.85f)
                            refAxis = Vector3.right;
                        else
                            refAxis = Mathf.Abs(nH.x) > Mathf.Abs(nH.z)
                                ? new Vector3(0f, 0f, Mathf.Sign(nH.x))
                                : new Vector3(-Mathf.Sign(nH.z), 0f, 0f);

                        Vector3 tanH = Vector3.ProjectOnPlane(refAxis, nH);
                        if (tanH.sqrMagnitude < 1e-6f)
                            tanH = Vector3.Cross(nH, Mathf.Abs(nH.z) < 0.85f ? Vector3.forward : Vector3.right);
                        tanH.Normalize();

                        Vector3 bitH = Vector3.Cross(nH, tanH);
                        if (bitH.sqrMagnitude < 1e-6f)
                            bitH = Vector3.up;
                        else
                            bitH.Normalize();

                        if (!verticalWood && Mathf.Abs(nH.y) < 0.85f && bitH.y < 0f)
                        {
                            tanH = -tanH;
                            bitH = -bitH;
                        }

                        if (tileClass == Plaster && Mathf.Abs(nH.y) < 0.35f)
                        {
                            float u = Vector3.Dot(pH, tanH) / size;
                            float v = Mathf.Max(0f, pH.y) / size;
                            tileArr[vi] = new Vector4(u, v, Plaster, bump);
                            faceArr[vi] = new Vector4(2.5f, Mathf.Max(0.58f, 6.2f - pH.y), 5.0f, 1f);
                        }
                        else
                        {
                            tileArr[vi] = new Vector4(Vector3.Dot(pH, tanH) / size, Vector3.Dot(pH, bitH) / size, tileClass, bump);
                            faceArr[vi] = Vector4.zero;
                        }

                        Vector3 tOS = toObj.MultiplyVector(tanH);
                        if (tOS.sqrMagnitude < 1e-6f) tOS = Vector3.right;
                        else tOS.Normalize();
                        tanArr[vi] = new Vector4(tOS.x, tOS.y, tOS.z, 1f);
                    }
                }
            }

            mesh.SetTangents(tanArr);
            mesh.SetUVs(3, tileArr);
            mesh.SetUVs(4, faceArr);
        }

        Material[] BuildHouseHomeMaterials(Material[] srcMats)
        {
            if (srcMats == null) return null;
            var res = new Material[srcMats.Length];
            for (int i = 0; i < srcMats.Length; i++)
                res[i] = BuildHouseHomeMaterial(srcMats[i]);
            return res;
        }

        Material BuildHouseHomeMaterial(Material src)
        {
            if (!src || !src.shader) return src;
            string mn = src.name ?? string.Empty;
            if (mn == "Hidden" || src.shader.name == "Sprites/Default") return src;
            if (ourMats.Contains(src)) return src;
            if (houseMatClones.TryGetValue(src, out var cached) && cached) return cached;

            var m = new Material(src) { name = mn + " (HouseHD2D)" };
            ClearCorruptedBumpMap(m);
            houseMatClones[src] = m;
            ourMats.Add(m);

            bool hasBaseCol = m.HasProperty("_BaseColor");
            Color col = hasBaseCol ? m.GetColor("_BaseColor") : (m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
            bool hasBaseMap = m.HasProperty("_BaseMap");

            if (m.shader.name == "Echo/KitLit")
            {
                EnablePbr(m);
                m.EnableKeyword("_ECHO_MATTILES");
                m.SetTexture("_EchoTiles", tiles);
            }

            // 1. Window glass panes (Exterior_8, double-sided slate-blue glass so inward-facing panes never cull out)
            if (mn.StartsWith("Exterior_8"))
            {
                if (hasBaseMap) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.72f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.05f);
                if (hasBaseCol) m.SetColor("_BaseColor", new Color(0.24f, 0.33f, 0.44f, 1f));
                return m;
            }

            // 2. Wrought iron & window lead muntins
            if (mn.StartsWith("Exterior_10") || mn.StartsWith("Exterior_11") || mn.StartsWith("Exterior_12") ||
                mn.StartsWith("Interior_7") || mn.StartsWith("Interior_8"))
            {
                if (hasBaseMap) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.28f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.55f);
                if (hasBaseCol) m.SetColor("_BaseColor", mn.StartsWith("Exterior_10") ? new Color(0.32f, 0.33f, 0.32f, 1f) : new Color(0.27f, 0.27f, 0.26f, 1f));
                return m;
            }

            // 3. Garden dirt bed (Exterior_26): preserve authored dirt map
            if (mn.StartsWith("Exterior_26"))
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.02f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                if (hasBaseCol) m.SetColor("_BaseColor", new Color(0.76f, 0.68f, 0.58f, 1f));
                return m;
            }

            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.04f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (hasBaseMap) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            if (!hasBaseCol) return m;

            // 4. Stucco / plaster walls (warm parchment stucco matching 01_雾灯村)
            if (mn.StartsWith("Exterior_7") || mn.StartsWith("Exterior_39") || mn.StartsWith("Interior_0") || mn.StartsWith("Interior_5"))
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.03f);
                Color plasterCol = (mn.StartsWith("Exterior_39") || mn.StartsWith("Interior_5"))
                    ? new Color(0.87f, 0.80f, 0.66f, 1f)
                    : new Color(0.90f, 0.84f, 0.70f, 1f);
                m.SetColor("_BaseColor", plasterCol);
            }
            // 5. Main timber beams & window/door wood frames
            else if (mn.StartsWith("Exterior_0 ") || mn == "Exterior_0" || mn.StartsWith("Exterior_6") ||
                     mn.StartsWith("Interior_2") || mn.StartsWith("Interior_6"))
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.05f);
                Color beamCol = (mn.StartsWith("Exterior_6") || mn.StartsWith("Interior_6"))
                    ? new Color(0.48f, 0.34f, 0.24f, 1f)
                    : new Color(0.54f, 0.39f, 0.27f, 1f);
                m.SetColor("_BaseColor", beamCol);
            }
            // 6. Picket fence, gate, shutters & interior planks
            else if (mn.StartsWith("Exterior_9") || mn.StartsWith("Exterior_37") || mn.StartsWith("Exterior_38") ||
                     mn.StartsWith("Exterior_41") || mn.StartsWith("Exterior_44") || mn.StartsWith("Exterior_50") ||
                     mn.StartsWith("Interior_3 ") || mn == "Interior_3" || mn.StartsWith("Interior_4 ") || mn == "Interior_4" ||
                     mn.StartsWith("Interior_10") || mn.StartsWith("Interior_13") || mn.StartsWith("Interior_19"))
            {
                Color plankCol = mn.StartsWith("Exterior_9")
                    ? new Color(0.58f, 0.42f, 0.28f, 1f)
                    : new Color(Mathf.Clamp(col.r, 0.50f, 0.68f), Mathf.Clamp(col.g, 0.37f, 0.52f), Mathf.Clamp(col.b, 0.25f, 0.38f), 1f);
                m.SetColor("_BaseColor", plankCol);
            }
            // 7. Fieldstone garden wall, plinth & chimney
            else if (mn.StartsWith("Exterior_1 ") || mn == "Exterior_1" || mn.StartsWith("Exterior_2 ") || mn == "Exterior_2" ||
                     mn.StartsWith("Exterior_3 ") || mn == "Exterior_3" || mn.StartsWith("Exterior_4 ") || mn == "Exterior_4" ||
                     mn.StartsWith("Exterior_5 ") || mn == "Exterior_5" || mn.StartsWith("Exterior_24") ||
                     mn.StartsWith("Interior_1 ") || mn == "Interior_1")
            {
                float sv = 1.0f;
                char last = mn.Length > 0 ? mn[mn.Length - 1] : '1';
                if (last >= '1' && last <= '5') sv = Mathf.Clamp(0.96f + 0.02f * (last - '1'), 0.94f, 1.04f);
                m.SetColor("_BaseColor", new Color(0.64f * sv, 0.62f * sv, 0.56f * sv, 1f));
            }
            // 8. Roof deck (Exterior_13) & 3D thatch/shake roof courses (Exterior_14..20)
            else if (mn.StartsWith("Exterior_13"))
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.03f);
                m.SetColor("_BaseColor", new Color(0.54f, 0.39f, 0.27f, 1f));
            }
            else if (mn.StartsWith("Exterior_14") || mn.StartsWith("Exterior_15") || mn.StartsWith("Exterior_16") ||
                     mn.StartsWith("Exterior_17") || mn.StartsWith("Exterior_18") || mn.StartsWith("Exterior_19") || mn.StartsWith("Exterior_20"))
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.03f);
                int idx = 0;
                if (mn.Length >= 11 && int.TryParse(mn.Substring(9, 2), out int parsed)) idx = Mathf.Clamp(parsed - 14, 0, 6);
                float tv = 0.93f + 0.025f * idx;
                m.SetColor("_BaseColor", new Color(0.60f * tv, 0.45f * tv, 0.31f * tv, 1f));
            }
            // 9. Roof moss tufts (Exterior_21..23)
            else if (mn.StartsWith("Exterior_21") || mn.StartsWith("Exterior_22") || mn.StartsWith("Exterior_23"))
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.03f);
                m.SetColor("_BaseColor", new Color(0.36f, 0.44f, 0.23f, 1f));
            }
            // 10. Front-wall climbing ivy (Exterior_27..32, Exterior_45, Interior_14)
            else if (mn.StartsWith("Exterior_27") || mn.StartsWith("Exterior_28") || mn.StartsWith("Exterior_29") ||
                     mn.StartsWith("Exterior_30") || mn.StartsWith("Exterior_31") || mn.StartsWith("Exterior_32") ||
                     mn.StartsWith("Exterior_45") || mn.StartsWith("Interior_14"))
            {
                int iv = 2;
                if (mn.StartsWith("Exterior_") && mn.Length >= 11 && int.TryParse(mn.Substring(9, 2), out int parsed))
                    iv = Mathf.Clamp(parsed - 27, 0, 5);
                m.SetColor("_BaseColor", new Color(0.23f + iv * 0.018f, 0.39f + iv * 0.022f, 0.16f + iv * 0.010f, 1f));
            }
            // 11. Remaining flowerbeds & interior fabric props
            else
            {
                m.SetColor("_BaseColor", new Color(col.r * 0.92f, col.g * 0.90f, col.b * 0.86f, col.a));
            }

            return m;
        }

        void OnDestroy()
        {
            if (isEditorBake || !Application.isPlaying) return;
            foreach (var mesh in ours) if (mesh) Destroy(mesh);
            foreach (var mesh in lumpMeshes.Values) if (mesh) Destroy(mesh);
            foreach (var mat in ourMats) if (mat) Destroy(mat);
            if (flowerMat) { Destroy(flowerMat); flowerMat = null; }
            if (grassMat) { Destroy(grassMat); grassMat = null; }
            ours.Clear();
            ourMats.Clear();
            built.Clear();
            matClones.Clear();
            treeMeshes.Clear();
            leafClones.Clear();
            houseMatClones.Clear();
            lumpMeshes.Clear();
        }
    }
}
