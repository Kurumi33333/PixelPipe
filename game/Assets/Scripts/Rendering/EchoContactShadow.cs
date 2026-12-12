using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Contact shadows under everything that stands on the ground (§448, widened in §449). The sun shadow only falls to one side, so a
    /// house, wall, crate or tree that stands on bare ground reads as a toy put down on a table. Each object gets a soft dark skirt that hugs
    /// its footprint and fades out: a small mesh in the object's own frame (rotated things stay square), every vertex dropped on the terrain,
    /// vertex-colour alpha for the falloff, drawn with the plain sprite shader. Houses, fences, props, rocks and bushes use their footprint,
    /// trees a small disc round the trunk. All skirts of a pass are merged into a few big meshes. It only darkens locally; it does not touch
    /// the colour grade. `-nocontact` disables it.</summary>
    public static class EchoContactShadow
    {
        const float Lift = 0.04f;      // above the terrain, to avoid z-fighting
        const float InFade = 0.65f;    // tight inward fade under actual wall base (never a wide hollow ring!)

        enum Kind { House, Fence, Prop, Rock, Bush, Tree }
        struct Look { public float reach, peak, min, max; }

        static readonly string[] HouseNames = { "民居", "小屋", "面包房", "谷仓", "礼拜堂", "农庄", "瞭望塔", "风车", "obs_tower" };
        static readonly string[] FenceNames = { "围栏", "Fence" };
        static readonly string[] PropNames = { "Lamp", "雾灯柱", "Crate", "货箱", "Barrel", "干草垛", "长椅", "摊", "圆木桌椅", "晾衣架", "训练桩", "树桩", "原木", "泉", "拱门", "标石", "石桥" };
        static readonly string[] RockNames = { "rock_moss_set", "rock", "Rock", "stone", "碎石堆" };
        static readonly string[] BushNames = { "bush", "Bush" };
        static readonly string[] TreeNames = { "tree_", "GiantTree" };

        static Look LookOf(Kind k)
        {
            switch (k)
            {
                case Kind.House: return new Look { reach = 0.65f, peak = 0.22f, min = 2f, max = 30f };
                case Kind.Fence: return new Look { reach = 0.55f, peak = 0.40f, min = 0.5f, max = 30f };
                case Kind.Prop: return new Look { reach = 0.9f, peak = 0.42f, min = 0.3f, max = 16f };
                case Kind.Rock: return new Look { reach = 0.8f, peak = 0.45f, min = 0.6f, max = 14f };
                case Kind.Bush: return new Look { reach = 0.6f, peak = 0.30f, min = 0.5f, max = 8f };
                default: return new Look { reach = 1.1f, peak = 0.40f, min = 0f, max = 60f };
            }
        }

        public static void Boot()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nocontact") >= 0) return;
            if (GameObject.Find("ContactShadow")) return;
            new GameObject("ContactShadow").AddComponent<Runner>();
        }

        static bool Any(string n, string[] keys) { foreach (var k in keys) if (n.Contains(k)) return true; return false; }

        static bool Classify(Transform t, out Kind kind)
        {
            kind = Kind.Prop; string n = t.name;
            if (n.StartsWith("Skirt_") || n.StartsWith("Village") || n.Contains("群") || n.Contains("rock_face") || n.Contains("Model")) return false;
            if (t.parent && t.parent.name == "EdgeDressing") return false;   // pebbles and clumps: far too small, SSAO covers them
            if (Any(n, HouseNames)) kind = Kind.House;
            else if (Any(n, FenceNames)) kind = Kind.Fence;
            else if (Any(n, TreeNames)) kind = Kind.Tree;
            else if (Any(n, BushNames)) kind = Kind.Bush;
            else if (Any(n, RockNames)) kind = Kind.Rock;
            else if (Any(n, PropNames)) kind = Kind.Prop;
            else return false;
            return true;
        }

        class Runner : MonoBehaviour
        {
            readonly HashSet<int> done = new HashSet<int>();
            readonly List<Vector3> verts = new List<Vector3>(); readonly List<Color32> cols = new List<Color32>(); readonly List<int> tris = new List<int>();
            Material mat; int meshes, count; readonly int[] perKind = new int[6]; int floating; float worst;

            IEnumerator Start()
            {
                yield return new WaitForSeconds(5f);
                if (!EchoTerrain.Active) { Destroy(gameObject); yield break; }
                mat = new Material(Shader.Find("Sprites/Default")) { name = "ContactShadow", renderQueue = 2450 };
                yield return Pass();
                yield return new WaitForSeconds(21f);   // woodland and sites are created late
                yield return Pass();
                Debug.Log($"[CONTACT] {count} skirts in {meshes} meshes: houses {perKind[0]}, fences {perKind[1]}, props {perKind[2]}, rocks {perKind[3]}, bushes {perKind[4]}, trees {perKind[5]}; "
                          + $"{floating} houses stand >5 cm above the terrain at a footprint corner (worst {worst:F2} m)");
            }

            IEnumerator Pass()
            {
                int budget = 0;
                // §508: walk the objects cell by cell (48 m) and close a mesh at each cell border. Before, every mesh held skirts from
                // all over the map, so none could be culled and a million triangles were drawn every frame.
                var all = FindObjectsByType<Transform>(FindObjectsSortMode.None); var keys = new int[all.Length];
                for (int q = 0; q < all.Length; q++) { var ap = all[q].position; keys[q] = Mathf.FloorToInt(ap.x / 48f) * 4096 + Mathf.FloorToInt(ap.z / 48f); }
                System.Array.Sort(keys, all); int lastCell = int.MinValue;
                for (int q = 0; q < all.Length; q++)
                {
                    var tr = all[q];
                    if (keys[q] != lastCell) { if (verts.Count > 0) Flush(); lastCell = keys[q]; }
                    if (!tr || done.Contains(tr.GetInstanceID()) || !Classify(tr, out var kind)) continue;
                    bool nested = false;   // part of a bigger thing that gets one skirt as a whole (a group that merely has a house-like name does not count)
                    for (var up = tr.parent; up && !nested; up = up.parent) nested = Qualifies(up);
                    if (nested) continue;
                    done.Add(tr.GetInstanceID());
                    if (!LocalBounds(tr, out var lb)) continue;
                    var look = LookOf(kind); float s = Mathf.Max(0.0001f, tr.lossyScale.x);
                    float w = Mathf.Max(lb.size.x, lb.size.z) * s;
                    float reach = look.reach;
                    if (kind == Kind.Tree)
                    {
                        float half = Mathf.Clamp(w * 0.06f, 0.25f, 1.5f);                 // trunk, not the canopy
                        lb = new Bounds(new Vector3(0f, lb.center.y, 0f), new Vector3(half * 2f / s, lb.size.y, half * 2f / s));
                        reach = Mathf.Max(look.reach, half * 2.5f);
                    }
                    else
                    {
                        if (w < look.min || w > look.max) continue;
                        if (kind == Kind.Rock) reach = Mathf.Clamp(w * 0.25f, 0.5f, 1.2f);
                    }
                    float floorY = tr.TransformPoint(new Vector3(0f, lb.min.y, 0f)).y, gap = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        var cp = tr.TransformPoint(new Vector3(k % 2 == 0 ? lb.min.x : lb.max.x, 0f, k < 2 ? lb.min.z : lb.max.z));
                        gap = Mathf.Max(gap, floorY - EchoTerrain.Height(cp.x, cp.z));
                    }
                    if (kind != Kind.House && floorY - EchoTerrain.Height(tr.position.x, tr.position.z) > 1.2f) continue;   // sits on something else
                    if (kind == Kind.Prop && w > 5f)
                    {
                        // a cluster (camp logs, a market row): one box over everything would be a big dark slab, so every mesh gets its own skirt
                        foreach (var r in tr.GetComponentsInChildren<MeshRenderer>())
                            if (r.enabled && LocalBounds(r.transform, out var rb)) Add(r.transform, rb, reach, look.peak);
                    }
                    else Add(tr, lb, reach, look.peak, kind == Kind.House);
                    count++; perKind[(int)kind]++;
                    if (kind == Kind.House) { if (gap > 0.05f) floating++; worst = Mathf.Max(worst, gap); }
                    if (verts.Count > 60000) Flush();
                    if (++budget % 60 == 0) yield return null;
                }
                Flush();
            }

            readonly Dictionary<int, bool> qual = new Dictionary<int, bool>();
            bool Qualifies(Transform t)
            {
                int id = t.GetInstanceID();
                if (qual.TryGetValue(id, out bool q)) return q;
                Bounds lb = default;
                q = Classify(t, out var kind) && LocalBounds(t, out lb);
                if (q && kind != Kind.Tree)
                {
                    var look = LookOf(kind); float w = Mathf.Max(lb.size.x, lb.size.z) * Mathf.Max(0.0001f, t.lossyScale.x);
                    q = w >= look.min && w <= look.max;
                }
                qual[id] = q; return q;
            }

            /// <summary>Footprint of the object's meshes in its own local frame (uses mesh bounds, not rotated world AABB, and wall base for houses).</summary>
            static bool LocalBounds(Transform tr, out Bounds lb)
            {
                lb = default; bool any = false;
                bool isHouse = Classify(tr, out var k) && k == Kind.House;
                foreach (var r in tr.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!r.enabled || r.name == "House details" || r.name.Contains("leaves") || r.name.Contains("flowers") || r.name.Contains("boxes")) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    var m = mf ? mf.sharedMesh : null;
                    if (m != null)
                    {
                        Bounds mb = m.bounds;
                        if (isHouse && m.isReadable)
                        {
                            // Measure ground-floor wall base (lowest 22% height) so wide roof eaves never cast a rectangular ring outside walls!
                            float yCut = mb.min.y + mb.size.y * 0.22f;
                            var verts = m.vertices;
                            bool anyBase = false; Bounds baseB = default;
                            for (int vi = 0; vi < verts.Length; vi++)
                            {
                                if (verts[vi].y > yCut) continue;
                                if (!anyBase) { baseB = new Bounds(verts[vi], Vector3.zero); anyBase = true; }
                                else baseB.Encapsulate(verts[vi]);
                            }
                            if (anyBase) mb = baseB;
                        }
                        for (int i = 0; i < 8; i++)
                        {
                            var lc = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                            var p = tr.InverseTransformPoint(r.transform.TransformPoint(lc));
                            if (!any) { lb = new Bounds(p, Vector3.zero); any = true; } else lb.Encapsulate(p);
                        }
                        continue;
                    }
                    var wb = r.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var p = tr.InverseTransformPoint(c);
                        if (!any) { lb = new Bounds(p, Vector3.zero); any = true; } else lb.Encapsulate(p);
                    }
                }
                return any;
            }

            /// <summary>Appends one skirt to the batch: a grid in the object's frame, vertices on the terrain, alpha falling off with distance from the footprint.</summary>
            void Add(Transform tr, Bounds lb, float reach, float peak, bool hollow = false)
            {
                float s = Mathf.Max(0.0001f, tr.lossyScale.x), step = Mathf.Min(0.5f, reach / 3f), rl = reach / s, st = step / s;
                float x0 = lb.min.x - rl, z0 = lb.min.z - rl;
                int nx = Mathf.CeilToInt((lb.size.x + rl * 2f) / st) + 1, nz = Mathf.CeilToInt((lb.size.z + rl * 2f) / st) + 1, b0 = verts.Count;
                var under = hollow ? new bool[nx * nz] : null;   // §562: inside a house's footprint the skirt is hidden by the house itself, so those cells are not built
                for (int j = 0; j < nz; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        float lx = x0 + i * st, lz = z0 + j * st;
                        var wp = tr.TransformPoint(new Vector3(lx, 0f, lz));
                        verts.Add(new Vector3(wp.x, EchoTerrain.Height(wp.x, wp.z) + Lift, wp.z));
                        float dx = Mathf.Max(lb.min.x - lx, 0f, lx - lb.max.x), dz = Mathf.Max(lb.min.z - lz, 0f, lz - lb.max.z);
                        float d = Mathf.Sqrt(dx * dx + dz * dz) * s;                       // metres outside the footprint
                        float din = hollow && dx <= 0f && dz <= 0f ? Mathf.Min(Mathf.Min(lx - lb.min.x, lb.max.x - lx), Mathf.Min(lz - lb.min.z, lb.max.z - lz)) * s : -1f;   // metres inside the footprint
                        if (hollow) under[j * nx + i] = din > InFade;
                        float t = Mathf.Clamp01(1f - d / reach), core = Mathf.Clamp01(1f - d / (reach * 0.3f));   // soft body + tight dark line at the foot
                        float a = peak * (0.65f * t * t + 0.35f * core * core);
                        if (din >= 0f) a *= 1f - din / InFade;   // §577: the footprint box can be bigger than the walls (porch, eaves): fade inwards instead of a hard step on the road
                        cols.Add(new Color32(0, 0, 0, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f)));
                    }
                for (int j = 0; j < nz - 1; j++)
                    for (int i = 0; i < nx - 1; i++)
                    {
                        int a = b0 + j * nx + i, b = a + 1, c = a + nx, d = c + 1;
                        if (hollow && under[a - b0] && under[b - b0] && under[c - b0] && under[d - b0]) continue;
                        tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d);
                    }
            }

            void Flush()
            {
                if (verts.Count == 0) return;
                var mesh = new Mesh { name = "ContactShadow", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(verts); mesh.SetColors(cols); mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
                var go = new GameObject("Skirt_" + (++meshes));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                verts.Clear(); cols.Clear(); tris.Clear();
            }
        }
    }
}
