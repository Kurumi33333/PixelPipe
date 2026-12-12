using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Edge dressing (1.75x Grand Valley): tight clusters of stones and wild grass/bush tufts hugging house walls,
    /// House_Home perimeter, TownStage timber lantern posts &amp; market pergolas, market stalls, fences, and both the crest
    /// AND foot of every terrace retaining wall / cliff drop, while keeping all stairs, cobble plazas, and roads spotless.
    /// `-nodress` disables it.</summary>
    public static class EchoEdgeDressing
    {
        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (GameObject.Find("EdgeDressing")) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nodress") >= 0) return;
            new GameObject("EdgeDressing").AddComponent<Runner>();
        }

        class Runner : MonoBehaviour
        {
            const int Cap = 2350;                // 1.75x valley budget across bases, retaining wall crests/feet, and meadow
            const int CliffCap = 750;
            const float CliffDrop = 1.35f;       // metres of drop inside CliffReach => terrace retaining wall / cliff edge
            const float CliffReach = 1.6f;
            const float CliffRadius = 215f;      // covers full 1.75x village, Eastern Quarter, and House_Home approaches
            const float RoadWeight = 0.4f;
            static readonly string[] ClumpNames = { "bush_", "06a_草丛", "06b_草丛", "06c_草丛" };
            static readonly string[] StoneNames = { "08_岩石", "09_碎石堆", "stone_01", "rock_" };
            static readonly string[] HouseNames = { "民居", "小屋", "面包房", "谷仓", "礼拜堂", "农庄", "瞭望塔", "风车", "旅舍", "公会", "药剂师", "神龛", "水井", "East_wallhouse", "East_pavilion" };
            static readonly string[] PropEdgeNames = { "市场摊", "凉棚", "围栏", "柴薪架", "木路牌" };
            static readonly string[] RoadNames = { "dirt", "cobble", "path", "road" };
            static readonly string[] DirtOnlyNames = { "dirt", "path" };

            struct Src { public Transform t; public float size; public int verts; }

            readonly List<Src> clumps = new(), stones = new();
            bool[,] paved, pavedDirtOnly;
            int aw, ah;
            Vector3 torigin, tsize;
            int count, houses, stallsAndPosts, cliffs;

            IEnumerator Start()
            {
                yield return new WaitForSeconds(2.5f);   // after terraces, TownStage (0.65s), TownKit (0.85s), and TownMaterials (1.2s+)
                if (!EchoTerrain.Active) { Debug.Log("[DRESS] no terrain"); Destroy(gameObject); yield break; }
                Sources();
                if (clumps.Count == 0 && stones.Count == 0) { Debug.Log("[DRESS] no sources"); Destroy(gameObject); yield break; }
                ReadPaved();
                Bases();
                yield return Cliffs();
                yield return Meadow();
                Debug.Log($"[DRESS] done {count} objects, {houses} house bases, {stallsAndPosts} stalls/posts/fences, {cliffs} cliff crest/foot pieces");
                Destroy(this);   // the GameObject stays: it is the single parent of every clone
            }

            /// <summary>Collect clone sources by name prefix, preferring lightweight low-vertex meshes first.</summary>
            void Sources()
            {
                var kinds = new Dictionary<string, int>();
                foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                {
                    if (!tr) continue;
                    bool clump = StartsWith(tr.name, ClumpNames), stone = !clump && StartsWith(tr.name, StoneNames);
                    if (!clump && !stone) continue;
                    if (!Sized(tr, out float size, out int verts, clump ? 4.5f : 6f)) continue;
                    if (verts > 2400) continue;
                    (clump ? clumps : stones).Add(new Src { t = tr, size = size, verts = verts });
                    kinds[tr.name] = kinds.TryGetValue(tr.name, out int n) ? n + 1 : 1;
                }
                // Prefer bush_ (upgraded to low-poly leaf-card clumps by EchoTownMaterials) & smallest pebbles first
                clumps.Sort((a, b) =>
                {
                    bool ab = a.t.name.StartsWith("bush_"), bb = b.t.name.StartsWith("bush_");
                    if (ab != bb) return ab ? -1 : 1;
                    return a.size.CompareTo(b.size);
                });
                stones.Sort((a, b) => a.size.CompareTo(b.size));
                var sb = new System.Text.StringBuilder();
                foreach (var kv in kinds) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
                Debug.Log($"[DRESS] sources {sb}clump={clumps.Count} stone={stones.Count}");
            }

            /// <summary>Dresses house walls, House_Home perimeter, TownStage timber posts/pergolas, market stalls, and fences with tight clusters.</summary>
            void Bases()
            {
                var allTr = FindObjectsByType<Transform>(FindObjectsSortMode.None);
                foreach (var tr in allTr)
                {
                    if (count >= Cap) return;
                    if (!tr) continue;

                    // 1. TownStage grounded timber lantern posts (tight 2-3 piece cluster hugging the 0.9x0.9m stone plinth)
                    if (tr.name == "LanternPostCol")
                    {
                        stallsAndPosts++;
                        Vector3 pc = tr.position;
                        int rings = 3;
                        float baseAng = Random.Range(0f, 6.28f);
                        for (int k = 0; k < rings && count < Cap; k++)
                        {
                            float ang = baseAng + k * 2.09f + Random.Range(-0.3f, 0.3f);
                            float r = Random.Range(0.50f, 0.72f);
                            PlaceCluster(pc.x + Mathf.Cos(ang) * r, pc.z + Mathf.Sin(ang) * r, 0.45f, 0.45f, 0.75f);
                        }
                        continue;
                    }

                    // 2. TownStage market pergolas (StallCol) + village market stalls & fences
                    bool isStageStall = tr.name == "StallCol";
                    bool isPropEdge = !isStageStall && PropEdge(tr, out _);
                    if (isStageStall || isPropEdge)
                    {
                        Bounds pb;
                        if (isStageStall)
                        {
                            var col = tr.GetComponent<Collider>();
                            if (!col) continue;
                            pb = col.bounds;
                        }
                        else if (!PropEdge(tr, out pb)) continue;

                        bool nestedProp = false;
                        for (var up = tr.parent; up && !nestedProp; up = up.parent) nestedProp = PropEdge(up, out _);
                        if (nestedProp) continue;

                        stallsAndPosts++;
                        DressPerimeter(pb, 0.16f, 0.38f, 1.1f, 1.9f, 0.72f, 0.45f, null);
                        continue;
                    }

                    // 3. House_Home perimeter (skip front swinging picket gate walkway)
                    if (tr.name == "House_Home" && Combined(tr, out var hb))
                    {
                        houses++;
                        DressPerimeter(hb, 0.22f, 0.48f, 1.0f, 1.75f, 0.75f, 0.50f, tr);
                        continue;
                    }

                    // 4. Village & Eastern Quarter buildings
                    if (!House(tr, out var b)) continue;
                    bool nested = false;
                    for (var up = tr.parent; up && !nested; up = up.parent) nested = House(up, out _);
                    if (nested) continue;
                    houses++;
                    DressPerimeter(b, 0.18f, 0.45f, 1.0f, 1.80f, 0.74f, 0.48f, null);
                }
                Debug.Log($"[DRESS] bases {houses} houses, {stallsAndPosts} stalls/posts/fences -> {count} objects");
            }

            void DressPerimeter(Bounds b, float m0, float m1, float step0, float step1, float hitRate, float tuftShare, Transform homeGateCheck)
            {
                float m = Random.Range(m0, m1);
                float x0 = b.min.x - m, z0 = b.min.z - m, w = b.size.x + m * 2f, d = b.size.z + m * 2f;
                float per = 2f * (w + d);
                for (float s = Random.Range(0.3f, 1.4f); s < per && count < Cap; s += Random.Range(step0, step1))
                {
                    if (Random.value > hitRate) continue;
                    Vector2 p = Along(x0, z0, w, d, s);
                    if (homeGateCheck != null)
                    {
                        // Keep House_Home front picket-gate corridor (local x in [-1.8..1.8], z in [0.5..4.5]) unobstructed
                        Vector3 lp = homeGateCheck.InverseTransformPoint(new Vector3(p.x, homeGateCheck.position.y, p.y));
                        if (lp.x > -1.8f && lp.x < 1.8f && lp.z > 0.5f && lp.z < 4.5f) continue;
                    }
                    PlaceCluster(p.x, p.y, tuftShare, 0.45f, 0.85f);
                }
            }

            /// <summary>Samples walkable height (including sculpted 3D terraces) on a 2 m grid within 215 m:
            /// wherever ground drops >= 1.35 m, dresses BOTH the retaining-wall crest AND the foot with stones &amp; wild tufts.</summary>
            IEnumerator Cliffs()
            {
                var centre = Vector2.zero;
                foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                    if (tr && (tr.name == "Plaza" || tr.name.Contains("广场") || tr.name.Contains("Plaza"))) { centre = new Vector2(tr.position.x, tr.position.z); break; }

                var spots = new List<(Vector2 pos, bool isFoot)>();
                int rows = 0;
                for (float z = centre.y - CliffRadius; z <= centre.y + CliffRadius; z += 2f)
                {
                    for (float x = centre.x - CliffRadius; x <= centre.x + CliffRadius; x += 2f)
                    {
                        if (new Vector2(x - centre.x, z - centre.y).sqrMagnitude > CliffRadius * CliffRadius) continue;
                        if (EchoTerraceScene.ShouldClearGrass(x, z)) continue;

                        float h = EchoTerrain.Height(x, z), bestDrop = 0f;
                        float bestOx = 0f, bestOz = 0f;
                        for (int k = 0; k < 4; k++)
                        {
                            float ox = k == 0 ? CliffReach : k == 1 ? -CliffReach : 0f;
                            float oz = k == 2 ? CliffReach : k == 3 ? -CliffReach : 0f;
                            if (EchoTerraceScene.ShouldClearGrass(x + ox, z + oz)) continue;
                            float d = h - EchoTerrain.Height(x + ox, z + oz);
                            if (d > bestDrop) { bestDrop = d; bestOx = ox; bestOz = oz; }
                        }
                        if (bestDrop >= CliffDrop)
                        {
                            // Crest point set slightly back onto upper shelf + Foot point at toe of retaining wall
                            spots.Add((new Vector2(x - bestOx * 0.28f, z - bestOz * 0.28f), false));
                            spots.Add((new Vector2(x + bestOx * 1.12f, z + bestOz * 1.12f), true));
                        }
                    }
                    if (++rows % 24 == 0) yield return null;
                }

                for (int i = spots.Count - 1; i > 0; i--)
                {
                    int j = Random.Range(0, i + 1);
                    (spots[i], spots[j]) = (spots[j], spots[i]);
                }

                for (int i = 0; i < spots.Count && cliffs < CliffCap && count < Cap; i++)
                {
                    if (Random.value > 0.42f) continue;
                    var sp = spots[i];
                    int added = PlaceCluster(sp.pos.x, sp.pos.y, sp.isFoot ? 0.48f : 0.42f, 0.48f, sp.isFoot ? 0.92f : 0.80f);
                    cliffs += added;
                }
                Debug.Log($"[DRESS] cliffs {spots.Count} crest+foot candidates -> {cliffs} objects");
            }

            /// <summary>Gentle open-meadow pebble &amp; wild tuft accents outside cobble plazas and roads across the 215 m valley.</summary>
            IEnumerator Meadow()
            {
                var centre = Vector2.zero;
                foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                    if (tr && (tr.name == "Plaza" || tr.name.Contains("广场") || tr.name.Contains("Plaza"))) { centre = new Vector2(tr.position.x, tr.position.z); break; }
                int placed = 0, tries = 0;
                while (placed < 240 && tries < 9500 && count < Cap)
                {
                    tries++;
                    var r = Random.insideUnitCircle * CliffRadius;
                    float x = centre.x + r.x, z = centre.y + r.y;
                    if (x * x + z * z < 24f * 24f) continue; // keep village plaza lawn uncluttered
                    float h = EchoTerrain.Height(x, z);
                    if (Mathf.Abs(h - EchoTerrain.Height(x + 1.5f, z)) > 0.55f || Mathf.Abs(h - EchoTerrain.Height(x, z + 1.5f)) > 0.55f) continue;
                    if (Physics.CheckSphere(new Vector3(x, h + 0.6f, z), 0.8f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) continue;
                    if (PlaceOne(x, z, false, 0.45f, 0.85f)) placed++;
                    if (tries % 180 == 0) yield return null;
                }
                Debug.Log($"[DRESS] meadow {placed} stones in {tries} tries");
            }

            /// <summary>Places a tight 1-2 piece stone + wild grass/bush tuft micro-cluster around (x, z).</summary>
            int PlaceCluster(float x, float z, float tuftChance, float sMin, float sMax)
            {
                int added = 0;
                bool wantTuftFirst = clumps.Count > 0 && Random.value < tuftChance;
                if (PlaceOne(x, z, wantTuftFirst, sMin, sMax)) added++;
                if (added > 0 && count < Cap && Random.value < 0.52f)
                {
                    float ang = Random.Range(0f, 6.28f), dist = Random.Range(0.24f, 0.44f);
                    if (PlaceOne(x + Mathf.Cos(ang) * dist, z + Mathf.Sin(ang) * dist, !wantTuftFirst && clumps.Count > 0, sMin * 0.85f, sMax * 0.85f))
                        added++;
                }
                return added;
            }

            bool PlaceOne(float x, float z, bool asTuft, float sMin, float sMax)
            {
                if (count >= Cap) return false;
                if (EchoTerraceScene.ShouldClearGrass(x, z)) return false;
                if (x * x + z * z < 13.8f * 13.8f) return false; // strictly outside Central Plaza curbstone ring
                float y = EchoTerrain.Height(x, z);
                if (y < EchoTerrain.WaterY + 0.12f) return false;

                float maxSlope = Mathf.Max(
                    Mathf.Max(Mathf.Abs(EchoTerrain.Height(x + 0.9f, z) - y), Mathf.Abs(EchoTerrain.Height(x - 0.9f, z) - y)),
                    Mathf.Max(Mathf.Abs(EchoTerrain.Height(x, z + 0.9f) - y), Mathf.Abs(EchoTerrain.Height(x, z - 0.9f) - y))
                );
                if (maxSlope > 0.42f) return false;
                if (Paved(x, z)) return false;

                var src = Pick(asTuft ? clumps : stones);
                if (!src) src = Pick(stones);
                if (!src) return false;

                var c = Instantiate(src.gameObject, transform, false);
                c.name = src.name;
                float sc = Random.Range(sMin, sMax) * (asTuft ? 0.78f : 1.0f);
                c.transform.localScale = src.lossyScale * sc;
                c.transform.SetPositionAndRotation(new Vector3(x, y - 0.02f, z), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                foreach (var col in c.GetComponentsInChildren<Collider>(true)) Destroy(col);
                foreach (var mr in c.GetComponentsInChildren<MeshRenderer>(true)) mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                foreach (var t in c.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
                count++;
                return true;
            }

            Transform Pick(List<Src> pool) => pool.Count == 0 ? null : pool[Random.Range(0, Mathf.Min(pool.Count, 6))].t;

            static bool House(Transform tr, out Bounds b)
            {
                b = default;
                string n = tr.name;
                if (n.StartsWith("Village") || n.Contains("群") || n.StartsWith("Kit_")) return false;
                if (!Any(n, HouseNames) || !Combined(tr, out b)) return false;
                float w = Mathf.Max(b.size.x, b.size.z);
                return w > 2f && w < 30f && b.size.y > 1.5f;
            }

            static bool PropEdge(Transform tr, out Bounds b)
            {
                b = default;
                string n = tr.name;
                if (n.StartsWith("Village") || n.Contains("群") || n.StartsWith("Kit_")) return false;
                if (!Any(n, PropEdgeNames) || !Combined(tr, out b)) return false;
                float w = Mathf.Max(b.size.x, b.size.z);
                return w > 1.0f && w < 14f && b.size.y > 0.6f;
            }

            static Vector2 Along(float x0, float z0, float w, float d, float s)
            {
                if (s < w) return new Vector2(x0 + s, z0);
                s -= w;
                if (s < d) return new Vector2(x0 + w, z0 + s);
                s -= d;
                if (s < w) return new Vector2(x0 + w - s, z0 + d);
                s -= w;
                return new Vector2(x0, z0 + Mathf.Min(s, d));
            }

            void ReadPaved()
            {
                var t = EchoTerrain.T;
                var td = t ? t.terrainData : null;
                if (!td) return;
                var layers = td.terrainLayers;
                var road = new List<int>();
                var dirt = new List<int>();
                for (int i = 0; i < layers.Length; i++)
                {
                    string ln = layers[i] ? layers[i].name.ToLowerInvariant() : "";
                    if (Any(ln, RoadNames)) road.Add(i);
                    if (Any(ln, DirtOnlyNames)) dirt.Add(i);
                }
                if (road.Count == 0) { Debug.Log("[DRESS] no road layer"); return; }
                if (dirt.Count == 0 && layers.Length > 2) dirt.Add(2);
                aw = td.alphamapWidth; ah = td.alphamapHeight;
                torigin = t.transform.position; tsize = td.size;
                var a = td.GetAlphamaps(0, 0, aw, ah);
                paved = new bool[ah, aw];
                pavedDirtOnly = new bool[ah, aw];
                int hits = 0;
                for (int zi = 0; zi < ah; zi++)
                    for (int xi = 0; xi < aw; xi++)
                    {
                        foreach (int l in road)
                            if (a[zi, xi, l] > RoadWeight) { paved[zi, xi] = true; hits++; break; }
                        foreach (int dl in dirt)
                            if (a[zi, xi, dl] > RoadWeight) { pavedDirtOnly[zi, xi] = true; break; }
                    }
                Debug.Log($"[DRESS] paved {hits} of {aw}x{ah} texels, layers {string.Join(",", road)}");
            }

            bool Paved(float x, float z)
            {
                if (paved == null) return false;
                int xi = Mathf.Clamp(Mathf.RoundToInt((x - torigin.x) / tsize.x * (aw - 1)), 0, aw - 1);
                int zi = Mathf.Clamp(Mathf.RoundToInt((z - torigin.z) / tsize.z * (ah - 1)), 0, ah - 1);
                if (EchoTerraceScene.InTerraceRegion(x, z))
                {
                    if (pavedDirtOnly != null && pavedDirtOnly[zi, xi]) return true;
                    // Sculpted dirt tracks on VillageTerraces_OT2
                    if (x >= -51f && x <= -9.5f && Mathf.Abs(z - (-4.9f + Mathf.Sin(x * 0.10f))) < 2.8f) return true;
                    if (z >= -38.5f && z <= 33.5f && Mathf.Abs(x - (-20.3f + 1.6f * Mathf.Sin(z * 0.09f))) < 2.6f) return true;
                    if (z >= -61f && z <= -2f && Mathf.Abs(x - (-56.0f + 3.0f * Mathf.Cos(z * 0.09f))) < 2.8f) return true;
                    return false;
                }
                return paved[zi, xi];
            }

            static bool Sized(Transform tr, out float size, out int verts, float max)
            {
                size = 0f;
                verts = 0;
                if (!Combined(tr, out var b)) return false;
                foreach (var mf in tr.GetComponentsInChildren<MeshFilter>(false))
                    if (mf && mf.sharedMesh) verts += mf.sharedMesh.vertexCount;
                size = Mathf.Max(b.size.x, b.size.z);
                return size > 0.05f && size <= max && b.size.y <= max * 1.5f;
            }

            static bool Combined(Transform tr, out Bounds b)
            {
                b = default; bool any = false;
                foreach (var r in tr.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
                }
                return any;
            }

            static bool StartsWith(string n, string[] keys) { foreach (var k in keys) if (n.StartsWith(k, System.StringComparison.Ordinal)) return true; return false; }
            static bool Any(string n, string[] keys) { foreach (var k in keys) if (n.Contains(k)) return true; return false; }
        }
    }
}
