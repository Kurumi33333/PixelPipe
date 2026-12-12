using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Clump broadleaf (§458, §459). The old crown scatters leaf cards evenly, so it shades as one dark ball. Here the crown is built from a handful of separate leaf clumps:
    /// each clump's normals point out of the clump and its top is painted lighter than its belly, so sunlight picks out every clump and the gaps between them go dark.</summary>
    public static class EchoClumpTree
    {
        public static Mesh Build(string name, int seed, float height)
        {
            var r = new System.Random(seed); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var bark = new List<int>(); var leaf = new List<int>();

            float crownY = height * 0.64f, ry = height * 0.30f, rxz = height * 0.46f;
            var crown = new Vector3(0, crownY, 0);

            // clumps: one cap, an upper ring and a lower, wider ring
            var clumps = new List<(Vector3 c, float rad)>();
            clumps.Add((crown + new Vector3(F(-0.3f, 0.3f), ry * 0.72f, F(-0.3f, 0.3f)), height * 0.20f));
            int upper = 5, lower = 6; float a0 = F(0, 6.28f);
            for (int i = 0; i < upper; i++) { float a = a0 + i * 6.283f / upper + F(-0.25f, 0.25f); clumps.Add((crown + new Vector3(Mathf.Cos(a) * rxz * 0.62f, ry * F(0.05f, 0.4f), Mathf.Sin(a) * rxz * 0.62f), height * F(0.13f, 0.17f))); }
            for (int i = 0; i < lower; i++) { float a = a0 + 0.4f + i * 6.283f / lower + F(-0.25f, 0.25f); clumps.Add((crown + new Vector3(Mathf.Cos(a) * rxz * F(0.85f, 1.05f), -ry * F(0.25f, 0.65f), Mathf.Sin(a) * rxz * F(0.85f, 1.05f)), height * F(0.11f, 0.15f))); }

            // trunk, with one limb to each clump
            float trunkR = height * 0.042f;
            Vector3 fork = new Vector3(F(-0.15f, 0.15f), height * 0.42f, F(-0.15f, 0.15f));
            Tube(v, n, uv, col, bark, new[] { new Vector3(0, -0.2f, 0), new Vector3(0, height * 0.14f, 0), (fork + new Vector3(0, height * 0.14f, 0)) * 0.5f, fork }, new[] { trunkR * 1.5f, trunkR * 1.08f, trunkR * 0.95f, trunkR * 0.82f });
            foreach (var cl in clumps)
            {
                var mid = Vector3.Lerp(fork, cl.c, 0.5f) + new Vector3(F(-0.2f, 0.2f), F(0.05f, 0.35f), F(-0.2f, 0.2f));
                Tube(v, n, uv, col, bark, new[] { fork, mid, cl.c }, new[] { trunkR * 0.46f, trunkR * 0.27f, trunkR * 0.07f });
            }
            // an inner low ring, so the fork is covered from a raised camera instead of showing between the lower clumps
            for (int i = 0; i < 5; i++) { float a = a0 + 0.9f + i * 6.283f / 5 + F(-0.2f, 0.2f); clumps.Add((new Vector3(Mathf.Cos(a) * rxz * 0.42f, height * F(0.43f, 0.48f), Mathf.Sin(a) * rxz * 0.42f), height * F(0.1f, 0.13f))); }

            // dark core: stops the sky showing through and gives the gaps between clumps their depth
            for (int i = 0; i < 44; i++)
            {
                var d = Random3(r); var p = crown + new Vector3(d.x * rxz * 0.5f, d.y * ry * 0.5f, d.z * rxz * 0.5f);
                AddCard(v, n, uv, col, leaf, r, p, F(1.5f, 2.1f), (p - crown).normalized, F(0.42f, 0.52f));
            }
            foreach (var cl in clumps)
            {
                int cards = 32;
                for (int i = 0; i < cards; i++)
                {
                    var d = Random3(r).normalized;
                    if (d.y < -0.5f && F(0, 1) < 0.6f) d.y = -d.y;       // fewer cards underneath
                    float depth = F(0.55f, 1f);
                    var p = cl.c + new Vector3(d.x * 1.25f, d.y * 0.85f, d.z * 1.25f) * cl.rad * depth * 1.15f;
                    var radial = (p - cl.c).normalized; var fromCrown = (p - crown).normalized;
                    var normal = (radial * 0.7f + fromCrown * 0.25f + Vector3.up * 0.6f).normalized;
                    float top = 0.5f + 0.5f * radial.y;                  // belly to crown of the clump
                    float shade = Mathf.Lerp(0.72f, 1f, Mathf.SmoothStep(0, 1, top)) * Mathf.Lerp(0.9f, 1f, (depth - 0.55f) / 0.45f) * F(0.9f, 1f);
                    AddCard(v, n, uv, col, leaf, r, p, F(1.5f, 2.1f) * height * 0.13f, normal, shade);
                }
            }

            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(col);
            m.subMeshCount = 2; m.SetTriangles(bark, 0); m.SetTriangles(leaf, 1); m.RecalculateBounds();
            return m;
        }

        /// <summary>Bush: a few overlapping leaf clumps inside the old bush's bounds (the old one was 14 flat cards). foot = the bottom centre of those bounds.</summary>
        public static Mesh BuildBush(string name, int seed, Vector3 size, Vector3 foot)
        {
            var r = new System.Random(seed); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var leaf = new List<int>();
            float hx = size.x * 0.5f, hz = size.z * 0.5f, h = size.y, rad = Mathf.Min(Mathf.Min(hx, hz), h) * 0.62f;
            var centre = foot + Vector3.up * h * 0.45f;
            var clumps = new List<(Vector3 c, float rad)> { (foot + Vector3.up * h * 0.68f, rad) };
            float a0 = F(0, 6.28f); const int ring = 5;
            for (int i = 0; i < ring; i++) { float a = a0 + i * 6.283f / ring + F(-0.3f, 0.3f); clumps.Add((foot + new Vector3(Mathf.Cos(a) * hx * 0.58f, h * F(0.3f, 0.48f), Mathf.Sin(a) * hz * 0.58f), rad * F(0.72f, 0.92f))); }
            foreach (var cl in clumps)
                for (int i = 0; i < 20; i++)
                {
                    var d = Random3(r).normalized; if (d.y < -0.2f) d.y = -d.y * 0.5f;
                    float depth = F(0.55f, 1f);
                    var p = cl.c + d * cl.rad * depth;
                    var radial = (p - cl.c).normalized; var normal = (radial * 0.7f + (p - centre).normalized * 0.25f + Vector3.up * 0.65f).normalized;
                    float shade = Mathf.Lerp(0.66f, 1f, Mathf.SmoothStep(0, 1, 0.5f + 0.5f * radial.y)) * Mathf.Lerp(0.88f, 1f, (depth - 0.55f) / 0.45f) * F(0.9f, 1f);
                    AddCard(v, n, uv, col, leaf, r, p, cl.rad * F(1.15f, 1.55f), normal, shade);
                }
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(col);
            m.subMeshCount = 2; m.SetTriangles(new int[0], 0); m.SetTriangles(leaf, 1); m.RecalculateBounds();
            return m;
        }

        /// <summary>Fir: tiers of drooping boughs, each card dark at the trunk and light at the tip, so every tier throws a shadow band on the one below.
        /// About 500 triangles against the old fir's 300. y0 = bottom of the old mesh. worldScale: the giants are this mesh scaled 3.66 times, so they get more, smaller sprays
        /// (about 3000 triangles, six giants) to keep the needles the same size on screen.</summary>
        public static Mesh BuildFir(string name, int seed, float height, float radius, float y0, float worldScale = 1f)
        {
            var r = new System.Random(seed); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var bark = new List<int>(); var leaf = new List<int>();
            float tr = height * 0.024f; var foot = Vector3.up * y0;
            Tube(v, n, uv, col, bark, new[] { foot - Vector3.up * 0.2f, foot + Vector3.up * height * 0.3f, foot + Vector3.up * height * 0.97f }, new[] { tr * 1.35f, tr, tr * 0.12f });
            int tiers = Mathf.Clamp(Mathf.RoundToInt(height * worldScale / 1.6f), 14, 30); float a0 = F(0, 6.28f);
            float denser = Mathf.Clamp(radius * worldScale / 7f, 1f, 2f);
            for (int t = 0; t < tiers; t++)
            {
                float f = t / (tiers - 1f), y = y0 + height * Mathf.Lerp(0.17f, 0.95f, f) + F(-0.08f, 0.08f);
                float reach = radius * Mathf.Pow(1f - f * 0.9f, 0.8f) * F(0.94f, 1.06f);
                int boughs = Mathf.RoundToInt(Mathf.Lerp(11, 4, f) * denser); a0 += 2.4f;
                float lit = Mathf.Lerp(0.9f, 1f, f);                   // the skirt sits in the shade of everything above it
                for (int j = 0; j < boughs; j++)
                {
                    float a = a0 + j * 6.283f / boughs + F(-0.18f, 0.18f);
                    var o = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    float len = reach * F(1.02f, 1.28f), wid = Mathf.Max(0.5f, len * 0.86f / denser);
                    var dir = (o - Vector3.up * Mathf.Lerp(0.55f, 0.32f, f) * F(0.75f, 1.2f)).normalized;
                    var side = (Vector3.Cross(Vector3.up, dir).normalized + Vector3.up * F(-0.28f, 0.28f)).normalized;
                    var root = new Vector3(0, y, 0) + o * reach * 0.02f;
                    var normal = (o * 0.5f + Vector3.up * 0.85f).normalized;
                    byte inner = (byte)(255 * 0.62f * lit), outer = (byte)(255 * lit * F(0.92f, 1f)), wind = (byte)r.Next(256);
                    // overlapping sprays along each bough: one big card magnifies the needles into a coarse zigzag when the camera is close
                    int sprays = Mathf.Clamp(Mathf.RoundToInt(len * worldScale / 3.5f), 2, 5);
                    float seg = 1.35f / sprays;
                    for (int q = 0; q < sprays; q++)
                    {
                        float t0 = (1f - seg) * q / (sprays - 1f), t1 = t0 + seg;
                        Spray(root + dir * len * t0, dir * len * seg, side * wid * 0.8f * Mathf.Lerp(0.6f, 1f, t1), (byte)Mathf.Lerp(inner, outer, t0), (byte)Mathf.Lerp(inner, outer, t1));
                    }
                    void Spray(Vector3 from, Vector3 along, Vector3 across, byte c0, byte c1)
                    {
                        int i = v.Count;
                        v.Add(from - across * 0.34f); v.Add(from + across * 0.34f); v.Add(from + along + across * 0.5f); v.Add(from + along - across * 0.5f);
                        uv.Add(new Vector2(0.18f, 0)); uv.Add(new Vector2(0.82f, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
                        for (int k = 0; k < 4; k++) n.Add(normal);
                        col.Add(new Color32(c0, c0, c0, wind)); col.Add(new Color32(c0, c0, c0, wind)); col.Add(new Color32(c1, c1, c1, wind)); col.Add(new Color32(c1, c1, c1, wind));
                        leaf.Add(i); leaf.Add(i + 1); leaf.Add(i + 2); leaf.Add(i); leaf.Add(i + 2); leaf.Add(i + 3);
                    }
                }
            }
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(col);
            m.subMeshCount = 2; m.SetTriangles(bark, 0); m.SetTriangles(leaf, 1); m.RecalculateBounds();
            return m;
        }

        /// <summary>Flower bed: low leaves with small flowers over them, inside the old faceted bed's bounds. Submesh 0 = leaves, 1 = flowers.</summary>
        public static Mesh BuildFlowerBed(string name, int seed, Vector3 size, Vector3 foot)
        {
            var r = new System.Random(seed); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var leaf = new List<int>(); var bloom = new List<int>();
            float hx = size.x * 0.5f, hz = size.z * 0.5f, h = Mathf.Max(size.y, 0.3f), card = Mathf.Max(0.32f, Mathf.Min(hx, hz) * 0.62f);
            for (int i = 0; i < 16; i++)
            {
                var d = Random3(r);
                var p = foot + new Vector3(d.x * hx * 0.9f, h * F(0.08f, 0.45f), d.z * hz * 0.9f);
                AddCard(v, n, uv, col, leaf, r, p, card * F(0.9f, 1.35f), Vector3.up, F(0.72f, 1f));
            }
            for (int i = 0; i < 9; i++)
            {
                var d = Random3(r);
                var p = foot + new Vector3(d.x * hx * 0.85f, h * F(0.4f, 0.75f), d.z * hz * 0.85f);
                AddCard(v, n, uv, col, bloom, r, p, card * F(0.6f, 0.9f), Vector3.up, F(0.88f, 1f));
            }
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(col);
            m.subMeshCount = 2; m.SetTriangles(leaf, 0); m.SetTriangles(bloom, 1); m.RecalculateBounds();
            return m;
        }

        /// <summary>Grass tuft: crossed upright blade cards, dark at the root and light at the tip, inside the old faceted tuft's bounds. About 14 triangles against its 200.
        /// Submesh 0 = blades, 1 = small flowers on top when blooms &gt; 0.</summary>
        public static Mesh BuildGrassTuft(string name, int seed, Vector3 size, Vector3 foot, int blooms)
        {
            var r = new System.Random(seed); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var blade = new List<int>(); var bloom = new List<int>();
            float w = Mathf.Max(size.x, size.z) * 0.62f, h = Mathf.Max(size.y, 0.25f) * 1.15f, a0 = F(0, 3.14f); const int cards = 7;
            for (int i = 0; i < cards; i++)
            {
                float ang = a0 + i * 3.1416f * 2 / cards * 1.5f + F(-0.25f, 0.25f);
                var side = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * w * F(0.8f, 1.1f) * 0.5f;
                var c = foot + new Vector3(Mathf.Sin(ang * 2.3f) * size.x * 0.22f, -0.02f, Mathf.Cos(ang * 1.7f) * size.z * 0.22f);
                var up = Vector3.up * h * F(0.8f, 1.1f) + new Vector3(F(-0.1f, 0.1f), 0, F(-0.1f, 0.1f)) * h;
                var nn = (Vector3.up + new Vector3(-side.z, 0, side.x).normalized * 0.3f).normalized;
                byte root = (byte)(F(0.5f, 0.62f) * 255), tip = (byte)(F(0.9f, 1f) * 255), wind = (byte)r.Next(256);
                bool flip = r.NextDouble() < 0.5; int s = v.Count;
                v.Add(c - side); v.Add(c - side + up); v.Add(c + side + up); v.Add(c + side);
                uv.Add(new Vector2(flip ? 1 : 0, 0)); uv.Add(new Vector2(flip ? 1 : 0, 1)); uv.Add(new Vector2(flip ? 0 : 1, 1)); uv.Add(new Vector2(flip ? 0 : 1, 0));
                for (int k = 0; k < 4; k++) n.Add(nn);
                col.Add(new Color32(root, root, root, wind)); col.Add(new Color32(tip, tip, tip, wind)); col.Add(new Color32(tip, tip, tip, wind)); col.Add(new Color32(root, root, root, wind));
                blade.Add(s); blade.Add(s + 1); blade.Add(s + 2); blade.Add(s); blade.Add(s + 2); blade.Add(s + 3);
            }
            for (int i = 0; i < blooms; i++)
            {
                var p = foot + new Vector3(F(-0.3f, 0.3f) * size.x, h * F(0.55f, 0.8f), F(-0.3f, 0.3f) * size.z);
                AddCard(v, n, uv, col, bloom, r, p, F(0.24f, 0.34f), Vector3.up, F(0.88f, 1f));
            }
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(col);
            m.subMeshCount = 2; m.SetTriangles(blade, 0); m.SetTriangles(bloom, 1); m.RecalculateBounds();
            return m;
        }

        static Vector3 Random3(System.Random r)
        {
            while (true)
            {
                var p = new Vector3((float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1);
                if (p.sqrMagnitude <= 1f && p.sqrMagnitude > 0.01f) return p;
            }
        }

        static void AddCard(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<Color32> c, List<int> t, System.Random r, Vector3 p, float size, Vector3 normal, float shade)
        {
            // a wide spread leaves cards nearly edge-on to the raised camera, and those stretch into long streaks up close
            var fw = (normal + new Vector3((float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f) * 0.7f).normalized;
            var a = Vector3.Cross(fw, Mathf.Abs(fw.y) > 0.9f ? Vector3.right : Vector3.up).normalized; var b = Vector3.Cross(fw, a);
            float s = (float)r.NextDouble() * 6.28f, cs = Mathf.Cos(s) * size * 0.5f, sn = Mathf.Sin(s) * size * 0.5f;
            var ax = a * cs + b * sn; var ay = b * cs - a * sn;
            int i = v.Count; byte sh = (byte)(Mathf.Clamp01(shade) * 255); var col = new Color32(sh, sh, sh, (byte)r.Next(256));
            v.Add(p - ax - ay); v.Add(p - ax + ay); v.Add(p + ax + ay); v.Add(p + ax - ay);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
            for (int k = 0; k < 4; k++) { n.Add(normal); c.Add(col); }
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        static void Tube(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<Color32> c, List<int> t, Vector3[] pts, float[] rad)
        {
            const int sides = 7; int start = v.Count; float len = 0;
            for (int i = 0; i < pts.Length; i++)
            {
                var dir = (pts[Mathf.Min(i + 1, pts.Length - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                var a = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized; var b = Vector3.Cross(dir, a);
                if (i > 0) len += Vector3.Distance(pts[i], pts[i - 1]);
                for (int s = 0; s <= sides; s++)
                {
                    float ang = s * 6.283f / sides; var nn = a * Mathf.Cos(ang) + b * Mathf.Sin(ang);
                    v.Add(pts[i] + nn * rad[i]); n.Add(nn); uv.Add(new Vector2(s / (float)sides * Mathf.Max(1, rad[i] * 6f), len * 0.6f)); c.Add(new Color32(255, 255, 255, 0));
                }
            }
            for (int i = 0; i < pts.Length - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int p = start + i * (sides + 1) + s, q = p + sides + 1;
                    t.Add(p); t.Add(q); t.Add(p + 1); t.Add(p + 1); t.Add(q); t.Add(q + 1);
                }
        }
    }
}
