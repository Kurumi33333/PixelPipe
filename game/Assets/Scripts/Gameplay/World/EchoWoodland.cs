using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Opens up the all-forest valley at load time without touching the scene file (docs/PLAN_INTERIOR_AND_MAP.md part 2/3):
    /// thins the trees with distance from the village (deterministic, ~60% kept), clears forest glades, and places the Echo sites
    /// (ring gate, bell frame, lost stone door, time column, resonance crystals, waystones) in them, each with a faint glow that
    /// rises at dusk and a one-time discovery toast. Sites are not enemy spawns: they are quiet places.</summary>
    public class EchoWoodland : MonoBehaviour
    {
        class Site { public string model, label, text; public Vector2 target; public float clear, scale = 1f; public Color glow; public bool micro; }
        static readonly Site[] Sites =
        {
            new Site { model = "23_", label = "回响环门",   text = "林间空地里立着一圈古老的石环，风穿过时有回声",       target = new Vector2(115, 30),  clear = 16, scale = 1.1f, glow = new Color(0.45f, 0.8f, 1f) },
            new Site { model = "13_", label = "鸣苔钟架",   text = "苔藓覆盖的钟架，只在某个时辰才会响",                 target = new Vector2(-120, 40), clear = 14, scale = 1.0f, glow = new Color(0.6f, 1f, 0.75f) },
            new Site { model = "14_", label = "失落石门",   text = "一扇关着的石门，门后什么都没有，却有风声",           target = new Vector2(-105, -60),  clear = 15, scale = 1.0f, glow = new Color(0.8f, 0.7f, 1f) },
            new Site { model = "22_", label = "错时石钟柱", text = "柱上的钟走得和村里的钟不一样",                       target = new Vector2(60, -110), clear = 12, scale = 1.0f, glow = new Color(1f, 0.85f, 0.5f) },
            new Site { model = "24_", label = "共鸣晶簇",   text = "晶簇在微微发光，像是在回应什么",                     target = new Vector2(-60, -120), clear = 10, scale = 1.0f, glow = new Color(0.5f, 0.9f, 1f) },
            new Site { model = "24_", label = "共鸣晶簇",   text = "晶簇在微微发光，像是在回应什么",                     target = new Vector2(125, -40),  clear = 10, scale = 1.0f, glow = new Color(0.5f, 0.9f, 1f) },
            new Site { model = "04_", label = "古道标石",   text = "标石夜里会发出很淡的光",                             target = new Vector2(0, -78),   clear = 4, scale = 0.9f, glow = new Color(0.55f, 0.85f, 1f), micro = true },
            new Site { model = "04_", label = "古道标石",   text = "标石夜里会发出很淡的光",                             target = new Vector2(-78, 6),   clear = 4, scale = 0.9f, glow = new Color(0.55f, 0.85f, 1f), micro = true },
            new Site { model = "04_", label = "古道标石",   text = "标石夜里会发出很淡的光",                             target = new Vector2(76, -4),   clear = 4, scale = 0.9f, glow = new Color(0.55f, 0.85f, 1f), micro = true },
        };

        public static void Boot()
        {
            if (FindFirstObjectByType<EchoWoodland>()) return;
            new GameObject("EchoWoodland").AddComponent<EchoWoodland>();
        }

#if UNITY_EDITOR
        public static void BakeInEditor(Transform worldGenRoot)
        {
            var treeGo = GameObject.Find("林木");
            if (!treeGo || !EchoTerrain.Active) return;
            var hostGo = new GameObject("EchoWoodland_BakeTemp");
            var host = hostGo.AddComponent<EchoWoodland>();
            host.treeRoot = treeGo;
            host.mountParent = worldGenRoot;
            host.isEditorBake = true;
            host.Run();
            DestroyImmediate(hostGo);
        }
#endif

        class Placed { public Site s; public Transform t; public Light light; public bool found; }
        readonly List<Placed> placed = new(); EchoPlayer player; float tryAgain;
        Light bakedCampFireLight; float bakedCampFireBase = 2.2f;
        bool done; GameObject treeRoot; Transform mountParent; bool isEditorBake;

        IEnumerator Start()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked())
            {
                BindBakedSites();
                done = true;
                yield break;
            }
            for (int i = 0; i < 40 && !done; i++)
            {
                yield return new WaitForSeconds(0.5f);
                treeRoot = GameObject.Find("林木");
                if (treeRoot && EchoTerrain.Active) { Run(); done = true; }
            }
        }

        void BindBakedSites()
        {
            placed.Clear();
            var used = new HashSet<Transform>();
            foreach (var s in Sites)
            {
                string wantName = "EchoSite_" + s.label;
                Transform best = null;
                float bestDist = float.MaxValue;
                Vector2 targetWorld = s.target * EchoTerraceScene.MapScale;
                foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                {
                    if (!tr || tr.name != wantName || used.Contains(tr)) continue;
                    float d = Vector2.Distance(new Vector2(tr.position.x, tr.position.z), targetWorld);
                    if (d < bestDist) { bestDist = d; best = tr; }
                }
                if (!best) continue;
                used.Add(best);
                var glowTr = best.Find("Glow");
                var l = glowTr ? glowTr.GetComponent<Light>() : null;
                if (l) placed.Add(new Placed { s = s, t = best, light = l });
            }
            var campGo = GameObject.Find("EchoGlade_Camp");
            if (campGo)
            {
                var cf = campGo.transform.Find("CampFire");
                if (cf) { bakedCampFireLight = cf.GetComponent<Light>(); if (bakedCampFireLight) bakedCampFireBase = bakedCampFireLight.intensity; }
            }
        }

        void Run()
        {
            var trees = new List<Transform>();
            foreach (Transform c in treeRoot.transform) if (c.gameObject.activeSelf && c.name.StartsWith("tree_")) trees.Add(c);
            int before = trees.Count, kept = 0;
            foreach (var t in trees)
            {
                var p = t.position; float r = new Vector2(p.x, p.z).magnitude / EchoTerraceScene.MapScale;
                float keep = r < 100 ? 0.3f : r < 130 ? 0.5f : r < 160 ? 0.65f : 0.8f;
                if (Hash(p.x, p.z) > keep) t.gameObject.SetActive(false); else kept++;
            }
            var kit = EchoInteriorKit.LoadSites();
            int n = 0;
            foreach (var s in Sites)
            {
                var pf = kit ? kit.Get(s.model) : null; if (!pf) continue;
                if (!Pick(s, out var pos)) { Debug.Log($"[Woodland] no spot for {s.label} near {s.target}"); continue; }
                // clear the glade (trees and the undergrowth that share the group)
                foreach (Transform c in treeRoot.transform)
                {
                    if (!c.gameObject.activeSelf) continue;
                    var d = new Vector2(c.position.x - pos.x, c.position.z - pos.z);
                    if (d.magnitude < s.clear * EchoTerraceScene.MapScale) c.gameObject.SetActive(false);
                }
                var g = Instantiate(pf, pos, Quaternion.Euler(0, Mathf.Atan2(-pos.x, -pos.z) * Mathf.Rad2Deg, 0), mountParent);   // faces the village
                g.name = "EchoSite_" + s.label; g.transform.localScale *= s.scale * (s.micro ? 1.3f : 1.8f);
                var lightGo = new GameObject("Glow"); lightGo.transform.SetParent(g.transform, false); lightGo.transform.localPosition = Vector3.up * 1.8f;
                var l = lightGo.AddComponent<Light>(); l.type = LightType.Point; l.range = s.micro ? 4f : 9f; l.color = s.glow; l.intensity = 0f; l.shadows = LightShadows.None;
                placed.Add(new Placed { s = s, t = g.transform, light = l });
                n++;
            }
            Glade(new Vector2(-110, 34) * EchoTerraceScene.MapScale, new Vector2(-62, 6) * EchoTerraceScene.MapScale);
            Debug.Log($"[Woodland] trees {before} -> {kept}, echo sites {n}");
        }


        /// <summary>One hand-composed sample scene: a travellers' camp in the west glade, reached by a winding dirt path from the road.
        /// Focal point (fire, warm light) with a ring of logs, supplies behind it, a lamp on the rim, rocks/flowers/bushes in the
        /// front, and a cleared corridor so the path reads from the village.</summary>
        void Glade(Vector2 c, Vector2 from)
        {
            var kit = EchoInteriorKit.LoadProps(); if (!kit) return;
            var spot = new Vector3(c.x, EchoTerrain.Ground(c.x, c.y), c.y);
            var root = new GameObject("EchoGlade_Camp").transform;
            if (mountParent) root.SetParent(mountParent, false);
            // clear trees: a disc at the camp and a corridor along the path
            Vector2 dir = (from - c).normalized, nrm = new Vector2(-dir.y, dir.x); float len = Vector2.Distance(from, c);
            System.Func<float, float> bend = t => Mathf.Sin(t * Mathf.PI * 2.2f) * 4.5f * Mathf.Min(1f, t * 3f);
            foreach (Transform t in treeRoot.transform)
            {
                if (!t.gameObject.activeSelf) continue;
                var q = new Vector2(t.position.x - c.x, t.position.z - c.y); if (q.magnitude < (q.y < 0 ? 11f : 7.5f)) { t.gameObject.SetActive(false); continue; }
                float along = Vector2.Dot(q, dir), side = Vector2.Dot(q, nrm);
                if (along > 0 && along < len && Mathf.Abs(side - bend(along / len)) < 3.2f) t.gameObject.SetActive(false);
            }
            System.Action<string, Vector2, float, float, float> put = (key, p2, yaw, scale, lift) =>
            {
                var pf = kit.Get(key); if (!pf) return;
                float h = EchoTerrain.Ground(p2.x, p2.y);
                var g = Instantiate(pf, new Vector3(p2.x, h + lift, p2.y), Quaternion.Euler(0, yaw, 0), root); g.transform.localScale *= scale;
            };
            // the scene's own trees and bushes (same foliage shader as the forest) instead of the flat-shaded kit ones
            var treeSrc = new List<Transform>(); var bushSrc = new List<Transform>();
            foreach (Transform t in treeRoot.transform) { if (t.name.StartsWith("tree_b")) treeSrc.Add(t); else if (t.name.StartsWith("bush_")) bushSrc.Add(t); }
            System.Action<List<Transform>, Vector2, float, float> clone = (src, p2, yaw, scale) =>
            {
                if (src.Count == 0) return; var o = src[Mathf.Abs((int)(Hash(p2.x, p2.y) * 997f)) % src.Count];
                var g = Instantiate(o.gameObject, new Vector3(p2.x, EchoTerrain.Ground(p2.x, p2.y), p2.y), Quaternion.Euler(0, yaw, 0), root); g.SetActive(true); g.transform.localScale = o.localScale * scale; g.name = "CampTree";
            };
            // winding dirt path and packed earth: soft-edged brown blobs laid on the ground (no hard-edged slabs)
            // minimal quality sample: the ground is painted into a private copy of the terrain splat map (clean grass, one dirt clearing,
            // one path with crisp edges) instead of stacking soft blobs on a grass/moss mix, which read as dirty noise
            if (isEditorBake) PaintGround(c, dir, nrm, len, bend, cloneData: false);
            else StartCoroutine(PaintGroundLater(c, dir, nrm, len, bend));
            // focal point: fire pit (stones) with logs around it, facing the camera side (south)
            put("09_", c, 0f, 0.8f, 0f);
            for (int i = 0; i < 3; i++) { float a = (200f + i * 65f) * Mathf.Deg2Rad; var lp = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 2.5f; put("07_", lp, -a * Mathf.Rad2Deg + 90f, 1f, 0f); }
            if (Sample) { clone(treeSrc, c + new Vector2(5.5f, 7f), 40f, 1f); Fire(root, spot, c); return; }
            // supplies behind the fire, table and lamp on the rim
            put("17_", c + new Vector2(-1.8f, 4.2f), 10f, 1f, 0f);
            put("16_", c + new Vector2(0.6f, 4.8f), -6f, 1f, 0f);
            put("13_", c + new Vector2(2.4f, 4.1f), 25f, 1f, 0f);
            put("15_", c + new Vector2(4.2f, 3.2f), 40f, 1f, 0f);
            put("18_", c + new Vector2(-4.2f, 1.2f), 80f, 1f, 0f);
            put("20_", c + new Vector2(3.6f, -2.4f), 180f, 1f, 0f);
            // rocks, flowers, bushes framing the front and the sides (varied sizes and spacing, not a ring)
            var deco = new (string k, float x, float z, float s)[]
            {
                
                ("05_", -2.2f, -3.2f, 1f), ("05_", 1.5f, -4.0f, 1.2f), ("05_", 4.4f, -1.0f, 0.9f), ("05_", -4.0f, 3.6f, 1f),
                
                ("06a", -1.0f, -4.8f, 1f), ("06a", 3.0f, -3.4f, 1f), ("06b", -3.4f, -4.0f, 1f), ("06c", 5.0f, 3.4f, 1f),
                ("09_", 2.2f, -1.6f, 0.7f), 
            };
            foreach (var d in deco) put(d.k, c + new Vector2(d.x, d.z), Hash(d.x, d.z) * 360f, d.s, 0f);
            // trees framing the glade at uneven distances (big near ones on the camera side give a blurred foreground), plus dense ground cover
            // dense woodland wall behind and to the sides (overlapping canopies at several distances), south (camera side) kept open
            for (int i = 0; i < 34; i++)
            {
                float a = (i * 11f + 25f * Hash(i, 3)) * Mathf.Deg2Rad;
                if (Mathf.Sin(a) < -0.15f) continue;
                float r = 8f + 9f * Hash(i, 9) * Hash(i, 13) + (i % 3) * 2.2f;
                clone(treeSrc, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, Hash(i, 1) * 360f, 0.8f + 0.5f * Hash(i, 5));
            }
            for (int i = 0; i < 26; i++)
            {
                float a = Hash(i, 23) * Mathf.PI * 2f, r = 5.5f + 7f * Hash(i, 29); var bp = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                if (Vector2.Distance(bp, c + new Vector2(0f, -3f)) < 4f) continue;
                clone(bushSrc, bp, Hash(i, 4) * 360f, 0.8f + 0.6f * Hash(i, 8));
            }
            // break up the bare lawn: moss and leaf-litter patches
            var moss = Blob(new Color(0.10f, 0.2f, 0.09f), 11, 0.8f); var litter = Blob(new Color(0.30f, 0.20f, 0.10f), 13, 0.9f);
            for (int i = 0; i < 16; i++) { float a = Hash(i, 31) * Mathf.PI * 2f, r = 4f + 10f * Hash(i, 37); Lay(root, i % 3 == 0 ? litter : moss, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, 3.5f + 4f * Hash(i, 41), Hash(i, 43) * 360f, 0.03f); }
            // grass and flowers in clumps, not a scatter
            string[] gk = { "06a", "06b", "06c", "05_" };
            for (int gI = 0; gI < 12; gI++)
            {
                float a = Hash(gI, 51) * Mathf.PI * 2f, r = 4.5f + 7f * Hash(gI, 53); var gc = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                for (int k = 0; k < 5; k++) put(gk[(gI + k) % 4], gc + new Vector2(Hash(gI, k) - 0.5f, Hash(k, gI) - 0.5f) * 2.2f, Hash(k, gI + 7) * 360f, 0.9f + 0.5f * Hash(k, gI), 0f);
            }
            Fire(root, spot, c);
        }

        const bool Sample = true;   // true: only ground + one tree + fire/logs + player; no cover, supplies, flowers (expand only once this reads well)

        /// <summary>Warm point light plus a small hard-edged three-tone flame (no soft glow blob: that blew out into glare).</summary>
        void Fire(Transform root, Vector3 spot, Vector2 c)
        {
            var fire = new GameObject("CampFire"); fire.transform.SetParent(root, false); fire.transform.position = spot + Vector3.up * 0.9f;
            var l = fire.AddComponent<Light>(); l.type = LightType.Point; l.range = 12f; l.color = new Color(1f, 0.6f, 0.28f); l.intensity = 2.2f; l.shadows = LightShadows.None;
            if (!isEditorBake) fire.AddComponent<CampPulse>();
            string[] rows = { "....o....", "...ooo...", "..oorro..", "..orrro..", ".oorryro.", ".orryyyro", ".orryyyro", "..ryyyr..", "..rrrrr.." };
            var tex = new Texture2D(9, 9, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 9; y++) for (int x = 0; x < 9; x++)
            {
                char ch = rows[y][x]; Color col = ch == 'o' ? new Color(0.9f, 0.35f, 0.1f) : ch == 'r' ? new Color(1f, 0.55f, 0.15f) : ch == 'y' ? new Color(1f, 0.85f, 0.4f) : Color.clear;
                tex.SetPixel(x, 8 - y, col);
            }
            tex.Apply();
            var go = new GameObject("Flame"); go.transform.SetParent(root, false); go.transform.position = spot + Vector3.up * 0.75f;
            var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = Sprite.Create(tex, new Rect(0, 0, 9, 9), new Vector2(0.5f, 0f), 9f, 0, SpriteMeshType.FullRect);
            sr.sharedMaterial = new Material(Shader.Find("Sprites/Default")); go.transform.localScale = Vector3.one * 0.9f;
            go.AddComponent<EchoBillboard>();
        }

        class Billboard : MonoBehaviour { void LateUpdate() { var cam = Camera.main; if (cam) transform.rotation = cam.transform.rotation; } }

        /// <summary>Repaints the terrain splat map around the camp on a private copy of the terrain data (the asset is never touched).</summary>
        IEnumerator PaintGroundLater(Vector2 c, Vector2 dir, Vector2 nrm, float len, System.Func<float, float> bend)
        {
            yield return new WaitForSeconds(5f);   // EchoPaintedGround (about 3 s in) moves the dirt weight onto its own extra layers; paint after it
            PaintGround(c, dir, nrm, len, bend, cloneData: true);
        }

        void PaintGround(Vector2 c, Vector2 dir, Vector2 nrm, float len, System.Func<float, float> bend, bool cloneData)
        {
            var terr = Terrain.activeTerrain; if (!terr) return;
            var td = cloneData ? Instantiate(terr.terrainData) : terr.terrainData;
            if (cloneData) { terr.terrainData = td; var tc = terr.GetComponent<TerrainCollider>(); if (tc) tc.terrainData = td; }
            // the painted layer textures are fine; what made them look soft was minification at a grazing angle with no anisotropy
            foreach (var tl in td.terrainLayers) if (tl && tl.diffuseTexture) tl.diffuseTexture.anisoLevel = 16;
            int W = td.alphamapWidth, H = td.alphamapHeight, L = td.alphamapLayers; var org = terr.transform.position;
            float sx = td.size.x / W, sz = td.size.z / H;
            int x0 = Mathf.Max(0, (int)((c.x - 40f - org.x) / sx)), x1 = Mathf.Min(W - 1, (int)((c.x + 40f - org.x) / sx));
            int z0 = Mathf.Max(0, (int)((c.y - 40f - org.z) / sz)), z1 = Mathf.Min(H - 1, (int)((c.y + 40f - org.z) / sz));
            var a = td.GetAlphamaps(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            int grass = 0, dirt = L - 1;   // last layer = the forest soil slot that EchoPaintedGround appends; every other layer goes to 0 in the clearing
            for (int zi = 0; zi <= z1 - z0; zi++) for (int xi = 0; xi <= x1 - x0; xi++)
            {
                var p = new Vector2(org.x + (x0 + xi + 0.5f) * sx, org.z + (z0 + zi + 0.5f) * sz); float dc = Vector2.Distance(p, c);
                if (dc > 36f) continue;
                float fade = Mathf.Clamp01((36f - dc) / 10f);          // outside this radius the scene's own painting stays
                var q = p - c; float along = Vector2.Dot(q, dir), side = Vector2.Dot(q, nrm);
                float dPath = along > 0f && along < len ? Mathf.Abs(side - bend(along / len)) : 99f;
                float clear = Mathf.Max(1f - Mathf.SmoothStep(0f, 1f, (dc - 4.6f) / 0.7f), 1f - Mathf.SmoothStep(0f, 1f, (dPath - 1.25f) / 0.6f));
                for (int k = 0; k < L; k++)
                {
                    float target = k == grass ? 1f - clear : k == dirt ? clear : 0f;
                    a[zi, xi, k] = Mathf.Lerp(a[zi, xi, k], target, fade);
                }
            }
            td.SetAlphamaps(x0, z0, a);
        }

        static Sprite Blob(Color col, int seed, float noise)
        {
            const int N = 128; var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f; float r = Mathf.Sqrt(u * u + v * v);
                float n = Mathf.PerlinNoise(x * 0.09f + seed * 7.3f, y * 0.09f + seed * 3.1f);
                float a = Mathf.Clamp01(1f - r - noise * (n - 0.35f)); a = Mathf.SmoothStep(0f, 1f, a * 1.6f);
                float sh = 0.9f + 0.2f * Mathf.PerlinNoise(x * 0.25f + seed, y * 0.25f);
                tex.SetPixel(x, y, new Color(col.r * sh, col.g * sh, col.b * sh, a * col.a));
            }
            tex.Apply(); return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N, 0, SpriteMeshType.FullRect);
        }
        SpriteRenderer Lay(Transform parent, Sprite sp, Vector2 p, float size, float yaw, float lift)
        {
            float h = EchoTerrain.Ground(p.x, p.y);
            var n = new Vector3(EchoTerrain.Ground(p.x - 1, p.y) - EchoTerrain.Ground(p.x + 1, p.y), 2f, EchoTerrain.Ground(p.x, p.y - 1) - EchoTerrain.Ground(p.x, p.y + 1)).normalized;
            var go = new GameObject("Ground"); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(p.x, h + lift, p.y); go.transform.localScale = Vector3.one * size;
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(90f, yaw, 0f);
            var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = sp; sr.sortingOrder = -5;
            sr.sharedMaterial = new Material(Shader.Find("Sprites/Default")); return sr;
        }
        class CampPulse : MonoBehaviour
        {
            Light l; float b;
            void Start() { l = GetComponent<Light>(); b = l.intensity; }
            void Update() { l.intensity = b * (0.88f + 0.12f * Mathf.Sin(Time.time * 7f) * Mathf.Sin(Time.time * 2.3f + 1f)); }
        }

        /// <summary>Nearest dry, level, unobstructed spot to the site's target (searched in rings), at village height.</summary>
        bool Pick(Site s, out Vector3 pos)
        {
            pos = default;
            for (float rad = 0; rad <= 70; rad += 4)
                for (int k = 0; k < (rad == 0 ? 1 : Mathf.CeilToInt(rad * 0.7f)); k++)
                {
                    float a = k / (float)Mathf.Max(1, Mathf.CeilToInt(rad * 0.7f)) * Mathf.PI * 2f;
                    float x = s.target.x * EchoTerraceScene.MapScale + Mathf.Cos(a) * rad, z = s.target.y * EchoTerraceScene.MapScale + Mathf.Sin(a) * rad;
                    if (Mathf.Abs(x) > 290 || Mathf.Abs(z) > 290) continue;
                    float h = EchoTerrain.Ground(x, z);
                    if (h < 0.3f || h > 12f) continue;
                    float slope = Mathf.Max(Mathf.Abs(EchoTerrain.Ground(x + 3, z) - h), Mathf.Abs(EchoTerrain.Ground(x, z + 3) - h), Mathf.Abs(EchoTerrain.Ground(x - 3, z) - h), Mathf.Abs(EchoTerrain.Ground(x, z - 3) - h));
                    if (slope > (rad > 40 ? 2.2f : 1.2f)) continue;
                    // no rock or building (trees do not count: the glade is cleared afterwards)
                    var hits = Physics.OverlapSphere(new Vector3(x, h + 1.5f, z), 2.2f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    foreach (var c in hits) if (!(treeRoot && c.transform.IsChildOf(treeRoot.transform) && c.name.StartsWith("tree_"))) { blocked = true; break; }
                    if (blocked) continue;
                    pos = new Vector3(x, h, z); return true;
                }
            return false;
        }

        static float Hash(float x, float z)
        {
            float v = Mathf.Sin(x * 12.9898f + z * 78.233f) * 43758.5453f; return v - Mathf.Floor(v);
        }

        void Update()
        {
            if (bakedCampFireLight)
                bakedCampFireLight.intensity = bakedCampFireBase * (0.88f + 0.12f * Mathf.Sin(Time.time * 7f) * Mathf.Sin(Time.time * 2.3f + 1f));
            if (placed.Count == 0) return;
            if (!player) { player = FindFirstObjectByType<EchoPlayer>(); if (!player) return; }
            // glow rises at dusk and night (the scene's TimeOfDay darkens the sun)
            float night = 1f - Mathf.Clamp01(RenderSettings.ambientIntensity * 1.2f);
            var sun = RenderSettings.sun; if (sun) night = Mathf.Max(night, 1f - Mathf.Clamp01(sun.intensity));
            float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 1.7f);
            foreach (var p in placed)
            {
                if (!p.t) continue;
                p.light.intensity = Mathf.Lerp(p.light.intensity, (p.s.micro ? 1.2f : 2.4f) * (0.35f + night) * pulse, Time.deltaTime * 2f);
                if (!p.found && !EchoInterior.Inside && Vector2.Distance(new Vector2(p.t.position.x, p.t.position.z), new Vector2(player.transform.position.x, player.transform.position.z)) < (p.s.micro ? 3.2f : 7f))
                {
                    p.found = true; EchoHud.Toast(p.s.label + "  " + p.s.text);
                }
            }
        }
    }
}
