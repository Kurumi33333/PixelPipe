using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>The ruined 旧观测塔 as a prefab (自然/obs_tower): a round tower of individually jittered stone blocks, 12 to a course, with a
    /// stepped plinth, a south door, arrow-slit windows, a broken crown (one side still tall), an inner floor ledge, and rubble round the foot.
    /// Blocks are separate hexahedra with planar UVs, shaded with the cliff scan (rock_face_01). Run: -executeMethod EchoDemo.Editor.TowerGen.Build</summary>
    public static class TowerGen
    {
        const string Group = "Nature";
        const float Radius = 3.7f, Thick = 0.95f, Course = 0.75f;
        const int Sectors = 12, Courses = 21;

        class MB { public List<Vector3> v = new(), n = new(); public List<Vector2> uv = new(); public List<int> t = new(); }

        [MenuItem("Echo/Legacy/Valley/Build Tower")]
        public static void Build()
        {
            var r = new System.Random(77); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var m = new MB();
            // how tall the wall still stands at each sector: the north-east side keeps its stump of a crown, the south-west has crumbled
            var top = new float[Sectors];
            for (int s = 0; s < Sectors; s++)
            {
                float a = s * Mathf.PI * 2 / Sectors; top[s] = Mathf.Lerp(9, 20.5f, Mathf.Pow(Mathf.Clamp01(0.5f + 0.5f * Mathf.Cos(a - 0.9f)), 1.4f)) + F(-1.2f, 1.2f);
            }
            // plinth: two stepped octagon-ish rings of big blocks, flush with the ground
            for (int ring = 0; ring < 2; ring++)
                for (int s = 0; s < 16; s++)
                    Block(m, r, 16, s, 0, Radius + 1.5f - ring * 0.55f, Radius + 0.1f - ring * 0.5f, ring * 0.45f - 0.3f, ring * 0.45f + 0.45f);
            for (int c = 0; c < Courses; c++)
            {
                float y0 = 0.15f + c * Course, y1 = y0 + Course; float off = (c % 2) * 0.5f;
                for (int s = 0; s < Sectors; s++)
                {
                    float sa = (s + off) / Sectors; // fraction of the circle at the block's centre
                    int sector = Mathf.RoundToInt(s) % Sectors;
                    if (y1 > top[sector] + F(-0.6f, 0.2f)) continue;                          // crumbled away
                    bool door = c < 4 && (s == 0 || (s == Sectors - 1 && c % 2 == 1) || (s == 1 && c % 2 == 1 && false));
                    bool slit = (c == 9 || c == 10) && (s == 3 || s == 7 || s == 11);
                    bool broad = (c == 14 || c == 15) && (s == 1 || s == 5 || s == 9);
                    if (door || slit || broad) continue;
                    if (c > 12 && r.NextDouble() < 0.12) continue;                            // missing stones
                    Block(m, r, Sectors, s, off, Radius, Radius + Thick, y0, y1);
                }
                // lintel over the door
                if (c == 4) for (int s = -1; s <= 1; s++) Block(m, r, Sectors, (s + Sectors) % Sectors, 0.0f, Radius, Radius + Thick, y0, y1);
            }
            // inner floor ledge: a ring of corbel stones at the 4th floor
            for (int s = 0; s < Sectors; s++) if (top[s] > 11) Block(m, r, Sectors, s, 0, Radius - 0.7f, Radius + 0.05f, 6.9f, 7.45f);
            // rubble: fallen blocks and slabs around the foot, biased to the crumbled south-west
            for (int i = 0; i < 26; i++)
            {
                float a = F(0, 6.28f) + (r.NextDouble() < 0.6 ? 3.6f : 0), d = F(Radius + 1.8f, Radius + 7.5f), s = F(0.5f, 1.3f);
                var c = new Vector3(Mathf.Cos(a) * d, s * 0.28f, Mathf.Sin(a) * d); Slab(m, r, c, s, F(0, 360));
            }
            Save(m);
        }

        /// <summary>One wall block: sector `s` of `n` (shifted by `off` of a sector), radii r0..r1, heights y0..y1, corners jittered a little.</summary>
        static void Block(MB m, System.Random r, int n, int s, float off, float r0, float r1, float y0, float y1)
        {
            float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            float a0 = (s + off) * Mathf.PI * 2 / n + 0.012f, a1 = (s + off + 1) * Mathf.PI * 2 / n - 0.012f;
            float rj = F(-0.07f, 0.07f), yj = F(-0.03f, 0.03f), inset = F(0, 0.05f);
            var p = new Vector3[8]; int k = 0;
            foreach (float y in new[] { y0 + 0.02f + yj, y1 - 0.02f + yj })
                foreach (float rad in new[] { r0 + inset + rj * 0.5f, r1 - inset + rj })
                    foreach (float a in new[] { a0, a1 })
                        p[k++] = new Vector3(Mathf.Cos(a) * rad + F(-0.03f, 0.03f), y + F(-0.02f, 0.02f), Mathf.Sin(a) * rad + F(-0.03f, 0.03f));
            var cen = Vector3.zero; foreach (var q in p) cen += q / 8f;
            // index = y*4 + rad*2 + a ;  faces:
            Quad(m, r, p[2], p[3], p[7], p[6], true, cen);    // outer
            Quad(m, r, p[1], p[0], p[4], p[5], true, cen);    // inner
            Quad(m, r, p[4], p[6], p[7], p[5], false, cen);   // top
            Quad(m, r, p[0], p[1], p[3], p[2], false, cen);   // bottom
            Quad(m, r, p[0], p[2], p[6], p[4], true, cen);    // side a0
            Quad(m, r, p[3], p[1], p[5], p[7], true, cen);    // side a1
        }

        /// <summary>A tilted box lying on the ground.</summary>
        static void Slab(MB m, System.Random r, Vector3 c, float s, float yaw)
        {
            float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var q = Quaternion.Euler(F(-12, 12), yaw, F(-12, 12)); var h = new Vector3(s * F(0.7f, 1.1f), s * F(0.35f, 0.6f), s * F(0.6f, 0.9f)) * 0.5f;
            var p = new Vector3[8]; int k = 0;
            for (int y = -1; y <= 1; y += 2) for (int x = -1; x <= 1; x += 2) for (int z = -1; z <= 1; z += 2) p[k++] = c + q * new Vector3(x * h.x * F(0.92f, 1f), y * h.y, z * h.z * F(0.92f, 1f));
            // k = (y<0?0:4) + (x<0?0:2) + (z<0?0:1)
            Quad(m, r, p[1], p[0], p[2], p[3], false, c); Quad(m, r, p[4], p[5], p[7], p[6], false, c);
            Quad(m, r, p[0], p[4], p[6], p[2], true, c); Quad(m, r, p[3], p[7], p[5], p[1], true, c);
            Quad(m, r, p[2], p[6], p[7], p[3], true, c); Quad(m, r, p[1], p[5], p[4], p[0], true, c);
        }

        /// <summary>A flat-shaded quad (corners in order a b c d around, normal by the winding) with planar UVs: walls by horizontal run and height, tops by x/z.</summary>
        static void Quad(MB m, System.Random r, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool wall, Vector3 centre)
        {
            var nrm = Vector3.Cross(b - a, d - a).normalized; if (Vector3.Dot(nrm, (a + b + c + d) * 0.25f - centre) < 0) nrm = -nrm;   // always away from the block
            int o = m.v.Count; var ps = new[] { a, b, c, d }; float ox = (float)r.NextDouble(), oy = (float)r.NextDouble();
            foreach (var p in ps)
            {
                m.v.Add(p); m.n.Add(nrm);
                var dh = Vector2.Perpendicular(new Vector2(nrm.x, nrm.z)).normalized; if (dh.sqrMagnitude < 0.01f) dh = Vector2.right;
                m.uv.Add(wall ? new Vector2((p.x * dh.x + p.z * dh.y) / 2.4f + ox, p.y / 2.4f + oy) : new Vector2(p.x / 2.4f + ox, p.z / 2.4f + oy));
            }
            m.t.AddRange(new[] { o, o + 1, o + 2, o, o + 2, o + 3 });
        }

        static void Save(MB m)
        {
            // a quad's winding was written for the normal (b-a)x(d-a); make the triangles agree with it
            for (int i = 0; i < m.t.Count; i += 3)
            {
                var a = m.v[m.t[i]]; var b = m.v[m.t[i + 1]]; var c = m.v[m.t[i + 2]];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), m.n[m.t[i]]) < 0) { (m.t[i + 1], m.t[i + 2]) = (m.t[i + 2], m.t[i + 1]); }
            }
            var mesh = new Mesh { name = "obs_tower", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(m.v); mesh.SetNormals(m.n); mesh.SetUVs(0, m.uv); mesh.SetTriangles(m.t, 0); mesh.RecalculateBounds(); mesh.RecalculateTangents();
            Directory.CreateDirectory($"{ValleyKit.PrefabRoot}/{Group}"); Directory.CreateDirectory($"{ValleyKit.MeshRoot}/{Group}");
            var mp = $"{ValleyKit.MeshRoot}/{Group}/obs_tower.asset"; AssetDatabase.DeleteAsset(mp); AssetDatabase.CreateAsset(mesh, mp);
            var mat = new Material(NatureKit.Mat("rock_face_01")); mat.name = "obs_tower"; mat.SetColor("_BaseColor", new Color(0.82f, 0.8f, 0.76f));
            var path = $"{ValleyKit.MatRoot}/{Group}/obs_tower.mat"; AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(mat, path);
            var go = new GameObject("obs_tower"); go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            PrefabUtility.SaveAsPrefabAsset(go, $"{ValleyKit.PrefabRoot}/{Group}/obs_tower.prefab"); Object.DestroyImmediate(go);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Tower] {mesh.triangles.Length / 3} tris, size {mesh.bounds.size}");
        }
    }
}
