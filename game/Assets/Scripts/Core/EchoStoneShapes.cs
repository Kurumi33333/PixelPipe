using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Stone meshes with a proper silhouette, built here instead of the kit's stacked blocks: a turned fountain and an arched bridge. Both carry the same masonry
    /// tile data as the upgraded village (uv3 = u, v, layer, bump; tangent = tile u axis). Built in world metres, then divided by the object's scale, so the objects keep their
    /// transforms, colliders and walkways. The bridge deck follows the walkway ribbon saved in the scene.</summary>
    public static class EchoStoneShapes
    {
        const int StoneLayer = 3;

        class B
        {
            public readonly List<Vector3> v = new(), n = new(); public readonly List<Vector2> uv = new(); public readonly List<Vector4> tan = new(), tile = new(); public readonly List<int> t = new();
            public float size = 1.6f, bump = 4f; public Vector2 off;

            int Add(Vector3 p, Vector3 nrm, Vector3 tangent)
            {
                v.Add(p); n.Add(nrm); uv.Add(Vector2.zero); tan.Add(new Vector4(tangent.x, tangent.y, tangent.z, 1));
                var bit = Vector3.Cross(nrm, tangent);
                tile.Add(new Vector4(Vector3.Dot(p, tangent) / size + off.x, Vector3.Dot(p, bit) / size + off.y, StoneLayer, bump));
                return v.Count - 1;
            }

            /// <summary>A flat quad a-b-c-d in order round its edge, facing outward; the winding follows the normal asked for. u = which way the courses run.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Vector3 u)
            {
                var nn = Vector3.Cross(b - a, d - a);
                if (nn.sqrMagnitude < 1e-10f) nn = Vector3.Cross(c - b, d - b);
                nn = nn.normalized; bool flip = Vector3.Dot(nn, outward) < 0; if (flip) nn = -nn;
                var tg = Vector3.ProjectOnPlane(u, nn).normalized; if (tg.sqrMagnitude < 0.5f) tg = Vector3.Cross(nn, Vector3.right).normalized;
                int i = Add(a, nn, tg), j = Add(b, nn, tg), k = Add(c, nn, tg), l = Add(d, nn, tg);
                if (flip) { t.Add(i); t.Add(k); t.Add(j); t.Add(i); t.Add(l); t.Add(k); }
                else { t.Add(i); t.Add(j); t.Add(k); t.Add(i); t.Add(k); t.Add(l); }
            }

            /// <summary>Same with a normal per corner, for turned surfaces. Tile u/v are given by arc length and profile length, so the courses wrap a round wall evenly.</summary>
            public void Smooth(Vector3[] p, Vector3[] nrm, Vector2[] metres, Vector3[] tg)
            {
                int s = v.Count;
                for (int i = 0; i < 4; i++)
                {
                    v.Add(p[i]); n.Add(nrm[i]); uv.Add(Vector2.zero); tan.Add(new Vector4(tg[i].x, tg[i].y, tg[i].z, 1));
                    tile.Add(new Vector4(metres[i].x / size + off.x, metres[i].y / size + off.y, StoneLayer, bump));
                }
                t.Add(s); t.Add(s + 1); t.Add(s + 2); t.Add(s); t.Add(s + 2); t.Add(s + 3);
            }

            public Mesh Build(string name, Vector3 origin, Vector3 scale)
            {
                var o = new Vector3[v.Count];
                for (int i = 0; i < o.Length; i++) { var p = v[i] - origin; o[i] = new Vector3(p.x / scale.x, p.y / scale.y, p.z / scale.z); }
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(o); m.SetNormals(n); m.SetUVs(0, uv); m.SetTangents(tan); m.SetUVs(3, tile); m.SetUVs(4, new Vector4[v.Count]);
                m.SetTriangles(t, 0); m.RecalculateBounds();
                return m;
            }
        }

        // ------------------------------------------------------------------ fountain

        // (radius, height above the plaza) in metres, from the outside foot up and over each bowl to the finial. The heights keep the water tables in EchoFountainWater right.
        static readonly Vector2[] FountainProfile =
        {
            new(2.34f, -0.15f), new(2.34f, 0.16f), new(2.24f, 0.22f), new(2.10f, 0.30f), new(2.03f, 0.95f), new(2.08f, 1.03f), new(2.24f, 1.10f), new(2.27f, 1.24f), new(2.20f, 1.31f),
            new(2.02f, 1.33f), new(1.96f, 1.08f), new(1.05f, 0.98f), new(0.74f, 1.05f), new(0.56f, 1.34f), new(0.46f, 1.74f), new(0.44f, 2.08f), new(0.56f, 2.20f), new(0.92f, 2.36f),
            new(1.08f, 2.46f), new(1.11f, 2.54f), new(1.05f, 2.60f), new(0.86f, 2.58f), new(0.34f, 2.60f), new(0.26f, 2.80f), new(0.22f, 3.20f), new(0.30f, 3.34f), new(0.50f, 3.46f),
            new(0.55f, 3.54f), new(0.50f, 3.60f), new(0.34f, 3.58f), new(0.16f, 3.62f), new(0.10f, 3.78f), new(0.15f, 3.92f), new(0.10f, 4.06f), new(0.02f, 4.16f),
        };

        public static Mesh Fountain(string name, Vector3 scale)
        {
            var b = new B { size = 1.8f, bump = 4f };
            const int seg = 64;
            var pr = FountainProfile; float along = 0;
            for (int i = 0; i + 1 < pr.Length; i++)
            {
                var d = (pr[i + 1] - pr[i]).normalized; var here = new Vector2(d.y, -d.x);          // the side of the profile that faces out
                Vector2 Nrm(int k)
                {
                    if (k < 0 || k + 1 >= pr.Length) return here;
                    var e = (pr[k + 1] - pr[k]).normalized; var ne = new Vector2(e.y, -e.x);
                    return Vector2.Dot(ne, here) > 0.72f ? (ne + here).normalized : here;            // round over gentle turns, keep a crisp edge at a lip
                }
                Vector2 n0 = Nrm(i - 1), n1 = Nrm(i + 1); float len = Vector2.Distance(pr[i], pr[i + 1]);
                for (int s = 0; s < seg; s++)
                {
                    float a0 = s * Mathf.PI * 2 / seg, a1 = (s + 1) * Mathf.PI * 2 / seg;
                    var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    Vector3 P(Vector3 dir, Vector2 q) => dir * q.x + Vector3.up * q.y;
                    Vector3 N(Vector3 dir, Vector2 q) => (dir * q.x + Vector3.up * q.y).normalized;
                    Vector3 T(float a) => new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a));
                    float circ = pr[i].x > pr[i + 1].x ? pr[i].x : pr[i + 1].x, u0 = a0 * Mathf.Max(circ, 0.4f), u1 = a1 * Mathf.Max(circ, 0.4f);
                    // winding: looking from outside, bottom-left, top-left, top-right, bottom-right
                    b.Smooth(new[] { P(d0, pr[i]), P(d0, pr[i + 1]), P(d1, pr[i + 1]), P(d1, pr[i]) }, new[] { N(d0, n0), N(d0, n1), N(d1, n1), N(d1, n0) },
                        new[] { new Vector2(u0, along), new Vector2(u0, along + len), new Vector2(u1, along + len), new Vector2(u1, along) }, new[] { T(a0), T(a0), T(a1), T(a1) });
                }
                along += len;
            }
            return b.Build(name, Vector3.zero, scale);
        }

        // ------------------------------------------------------------------ bridge

        /// <summary>World height of the walkway at u metres from the bridge centre (the ribbon saved in the scene, measured).</summary>
        static float Deck(float u) => 0.17f + 0.78f * (Mathf.Cos(Mathf.PI * Mathf.Clamp(u / 5.2f, -1f, 1f)) * 0.5f + 0.5f) - 0.04f;
        const float ArchHalf = 3.3f, ArchFoot = -1.1f, ArchRise = 1.5f;
        static float Soffit(float u) { float k = u / ArchHalf; return k * k < 1 ? ArchFoot + ArchRise * Mathf.Sqrt(1 - k * k) : ArchFoot; }

        /// <summary>Single-span arch, parapets that splay at the ends, a string course, a cap, end posts and a ring of arch stones. Local x runs along the span.</summary>
        public static Mesh Bridge(string name, float originY, Vector3 scale)
        {
            var b = new B { size = 1.5f, bump = 4f };
            const float End = 5.3f, HalfDeck = 1.32f, Wall = 0.24f, Rail = 0.56f; const int N = 56;
            float Splay(float u) { float k = Mathf.Clamp01((Mathf.Abs(u) - 3.8f) / (End - 3.8f)); return k * k * 0.55f; }
            var X = Vector3.right; var Y = Vector3.up; var Z = Vector3.forward;
            for (int i = 0; i < N; i++)
            {
                float u0 = -End + i * 2 * End / N, u1 = u0 + 2 * End / N, y0 = Deck(u0), y1 = Deck(u1);
                // deck
                b.Quad(new Vector3(u0, y0, -HalfDeck), new Vector3(u0, y0, HalfDeck), new Vector3(u1, y1, HalfDeck), new Vector3(u1, y1, -HalfDeck), Y, X);
                foreach (float side in new[] { -1f, 1f })
                {
                    float in0 = side * (HalfDeck + Splay(u0)), in1 = side * (HalfDeck + Splay(u1)), out0 = in0 + side * Wall, out1 = in1 + side * Wall;
                    var o = Z * side;
                    float top0 = y0 + Rail, top1 = y1 + Rail, s0 = Soffit(u0), s1 = Soffit(u1);
                    // the spandrel below the string course, set back a little; the parapet above it
                    float band0 = y0 - 0.1f, band1 = y1 - 0.1f;
                    b.Quad(new Vector3(u0, s0, out0), new Vector3(u0, band0, out0), new Vector3(u1, band1, out1), new Vector3(u1, s1, out1), o, X);
                    b.Quad(new Vector3(u0, band0 + 0.14f, out0), new Vector3(u0, top0, out0), new Vector3(u1, top1, out1), new Vector3(u1, band1 + 0.14f, out1), o, X);
                    // string course
                    float pro = side * 0.07f;
                    b.Quad(new Vector3(u0, band0, out0 + pro), new Vector3(u0, band0 + 0.14f, out0 + pro), new Vector3(u1, band1 + 0.14f, out1 + pro), new Vector3(u1, band1, out1 + pro), o, X);
                    b.Quad(new Vector3(u0, band0 + 0.14f, out0), new Vector3(u0, band0 + 0.14f, out0 + pro), new Vector3(u1, band1 + 0.14f, out1 + pro), new Vector3(u1, band1 + 0.14f, out1), Y, X);
                    b.Quad(new Vector3(u0, band0, out0), new Vector3(u0, band0, out0 + pro), new Vector3(u1, band1, out1 + pro), new Vector3(u1, band1, out1), -Y, X);
                    // inside of the parapet and the cap over it
                    b.Quad(new Vector3(u0, y0, in0), new Vector3(u0, top0, in0), new Vector3(u1, top1, in1), new Vector3(u1, y1, in1), -o, X);
                    float over = side * 0.05f, capH = 0.09f;
                    b.Quad(new Vector3(u0, top0 + capH, in0 - over), new Vector3(u0, top0 + capH, out0 + over), new Vector3(u1, top1 + capH, out1 + over), new Vector3(u1, top1 + capH, in1 - over), Y, X);
                    b.Quad(new Vector3(u0, top0, out0 + over), new Vector3(u0, top0 + capH, out0 + over), new Vector3(u1, top1 + capH, out1 + over), new Vector3(u1, top1, out1 + over), o, X);
                    b.Quad(new Vector3(u0, top0, in0 - over), new Vector3(u0, top0 + capH, in0 - over), new Vector3(u1, top1 + capH, in1 - over), new Vector3(u1, top1, in1 - over), -o, X);
                }
                // underside of the arch
                if (Mathf.Abs(u0) < ArchHalf + 0.2f || Mathf.Abs(u1) < ArchHalf + 0.2f)
                {
                    float w0 = HalfDeck + Wall + Splay(u0), w1 = HalfDeck + Wall + Splay(u1), s0 = Soffit(u0), s1 = Soffit(u1);
                    b.Quad(new Vector3(u0, s0, -w0), new Vector3(u0, s0, w0), new Vector3(u1, s1, w1), new Vector3(u1, s1, -w1), -Y, Z);
                }
            }
            // arch stones: wedge blocks standing proud of the wall, each a little different in length
            var rng = new System.Random(5); const int Stones = 19;
            foreach (float side in new[] { -1f, 1f })
                for (int i = 0; i < Stones; i++)
                {
                    float a0 = Mathf.PI * (i + 0.04f) / Stones, a1 = Mathf.PI * (i + 0.96f) / Stones, deep = 0.3f + (float)rng.NextDouble() * 0.12f, z = side * (HalfDeck + Wall), pz = z + side * 0.05f;
                    Vector3 Rim(float a, float extra) { var e = new Vector2(Mathf.Cos(a) * (ArchHalf + extra), ArchFoot + Mathf.Sin(a) * (ArchRise + extra)); return new Vector3(e.x, e.y, pz); }
                    var o = Z * side;
                    var ia = Rim(a0, 0); var ib = Rim(a1, 0); var oa = Rim(a0, deep); var ob = Rim(a1, deep);
                    b.Quad(ia, oa, ob, ib, o, (oa - ia).normalized);
                    b.Quad(oa, oa - Z * side * 0.05f, ob - Z * side * 0.05f, ob, (oa + ob - ia - ib).normalized, X);
                    b.Quad(ia, ia - Z * side * 0.05f, oa - Z * side * 0.05f, oa, (ia - ib).normalized, Y);
                    b.Quad(ib, ib - Z * side * 0.05f, ob - Z * side * 0.05f, ob, (ib - ia).normalized, Y);
                }
            // end posts with a stepped cap
            foreach (float su in new[] { -1f, 1f })
                foreach (float side in new[] { -1f, 1f })
                {
                    var c = new Vector3(su * (End - 0.12f), 0, side * (HalfDeck + Splay(End) + Wall * 0.5f));
                    float y = Deck(su * End);
                    Box(b, c + Y * (y - 0.3f), 0.26f, y + 0.72f - (y - 0.3f));
                    Box(b, c + Y * (y + 0.72f), 0.33f, 0.09f);
                    Box(b, c + Y * (y + 0.81f), 0.2f, 0.1f);
                }
            return b.Build(name, new Vector3(0, originY, 0), scale);
        }

        static void Box(B b, Vector3 foot, float half, float height)
        {
            Vector3 P(float x, float y, float z) => foot + new Vector3(x * half, y * height, z * half);
            b.Quad(P(-1, 0, -1), P(-1, 1, -1), P(1, 1, -1), P(1, 0, -1), Vector3.back, Vector3.right);
            b.Quad(P(-1, 0, 1), P(-1, 1, 1), P(1, 1, 1), P(1, 0, 1), Vector3.forward, Vector3.right);
            b.Quad(P(-1, 0, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, 0, 1), Vector3.left, Vector3.forward);
            b.Quad(P(1, 0, -1), P(1, 1, -1), P(1, 1, 1), P(1, 0, 1), Vector3.right, Vector3.forward);
            b.Quad(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), Vector3.up, Vector3.right);
        }
    }
}
