using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Procedural trees with real volume: a tapered, branching trunk (bark from Poly Haven CC0 scans) carrying clusters of leaf
    /// cards, or a straight conifer trunk with drooping needle sprays. The cards carry crown-radial normals (Echo/Foliage), so the crown
    /// shades as one round mass. Prefabs land in Assets/Valley/Prefabs/自然/: tree_b0..3 (broadleaf), tree_c0..2 (conifer), bush_0..2.
    /// Run: -executeMethod EchoDemo.Editor.TreeGen.BuildAll</summary>
    public static class TreeGen
    {
        const string Dir = "Assets/Valley", Group = "Nature";

        class MB
        {
            public List<Vector3> v = new(), n = new(); public List<Vector2> uv = new(); public List<Color32> c = new();
            public List<int> bark = new(), leaf = new();
            public List<(int start, Vector3 centre)> cards = new();
            public List<Vector3> tips = new();
        }

        [MenuItem("Echo/Legacy/Valley/Build Trees")]
        public static void BuildAll()
        {
            Directory.CreateDirectory($"{ValleyKit.PrefabRoot}/{Group}"); Directory.CreateDirectory($"{ValleyKit.MeshRoot}/{Group}"); Directory.CreateDirectory($"{ValleyKit.MatRoot}/{Group}");
            var leafTex = Leaves(); var firTex = Fir();
            var leafMat = FoliageMat("leaf", leafTex, 0.5f, 0.09f); var firMat = FoliageMat("fir", firTex, 0.45f, 0.06f);
            var barks = new[] { NatureKit.Mat("bark_brown_02"), NatureKit.Mat("bark_willow"), NatureKit.Mat("pine_bark") };
            foreach (var b in barks) b.SetColor("_BaseColor", new Color(0.78f, 0.74f, 0.7f));

            for (int i = 0; i < 4; i++) Save($"tree_b{i}", Broadleaf(100 + i * 17), barks[i % 2], leafMat);
            for (int i = 0; i < 3; i++) Save($"tree_c{i}", Conifer(200 + i * 13), barks[2], firMat);
            for (int i = 0; i < 3; i++) Save($"bush_{i}", Bush(300 + i * 7), barks[0], leafMat);
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ broadleaf
        static MB Broadleaf(int seed)
        {
            var r = new System.Random(seed); var m = new MB(); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            float trunkLen = F(3.2f, 4.2f), trunkR = F(0.3f, 0.4f);
            Branch(m, r, Vector3.zero, Vector3.up, trunkLen, trunkR, 0);
            Vector3 centre = Vector3.zero; foreach (var t in m.tips) centre += t; centre /= Mathf.Max(1, m.tips.Count);
            Crown(m, centre, 0.35f);
            return m;
        }

        static void Branch(MB m, System.Random r, Vector3 p, Vector3 dir, float len, float rad, int depth)
        {
            float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            int segs = depth == 0 ? 6 : 4; var pts = new List<Vector3> { p }; var rs = new List<float>();
            for (int i = 0; i < segs; i++)
            {
                rs.Add(rad * (1 - i / (float)segs * 0.72f) * (depth == 0 && i == 0 ? 1.35f : 1f));
                dir = (dir + new Vector3(F(-1, 1), F(-0.4f, 0.6f), F(-1, 1)) * (depth == 0 ? 0.11f : 0.2f) + Vector3.up * (depth > 0 ? 0.07f : 0)).normalized;
                p += dir * len / segs; pts.Add(p);
            }
            rs.Add(rad * 0.28f);
            Tube(m, pts, rs, 7);
            if (depth == 0)
            {
                int limbs = r.Next(4, 6); float az0 = F(0, 360);
                for (int i = 0; i < limbs; i++)
                    Branch(m, r, p, Tilt(dir, F(30, 62), az0 + i * 360f / limbs + F(-25, 25)), F(3.0f, 4.0f), rad * 0.5f, 1);
                // a low side limb or two, lifting the lowest leaves clear of the ground
                for (int i = 0; i < 2; i++)
                {
                    int k = (int)(segs * F(0.55f, 0.8f)); Branch(m, r, pts[k], Tilt(dir, F(55, 75), F(0, 360)), F(2.2f, 3.0f), rs[k] * 0.55f, 1);
                }
            }
            else if (depth == 1)
            {
                int twigs = r.Next(2, 4);
                for (int i = 0; i < twigs; i++) Branch(m, r, p, Tilt(dir, F(25, 55), F(0, 360)), F(1.6f, 2.4f), rad * 0.5f, 2);
                int mid = segs / 2; Branch(m, r, pts[mid], Tilt(dir, F(50, 80), F(0, 360)), F(1.3f, 1.9f), rs[mid] * 0.5f, 2);
            }
            else { m.tips.Add(p); m.tips.Add(Vector3.Lerp(pts[segs / 2], p, 0.5f)); }
        }

        /// <summary>`dir` rotated `deg` away from itself, around it by `az` degrees.</summary>
        static Vector3 Tilt(Vector3 dir, float deg, float az)
        {
            var side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.95f ? Vector3.right : Vector3.up).normalized;
            side = Quaternion.AngleAxis(az, dir) * side; return (Quaternion.AngleAxis(deg, Vector3.Cross(dir, side)) * dir).normalized;
        }

        /// <summary>Leaf-card clusters at every twig tip; normals point out of the crown's centre, tint falls off towards the inside.</summary>
        static void Crown(MB m, Vector3 centre, float up)
        {
            var r = new System.Random(m.tips.Count * 31 + 7); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            var tips = new List<Vector3>(m.tips);
            // a few fillers deep in the crown so there is no see-through hole
            for (int i = 0; i < 6; i++) tips.Add(centre + new Vector3(F(-1.8f, 1.8f), F(-0.4f, 1.6f), F(-1.8f, 1.8f)));
            foreach (var tip in tips) for (int k = 0; k < 9; k++)
            {
                var c = tip + new Vector3(F(-0.9f, 0.9f), F(-0.5f, 0.8f), F(-0.9f, 0.9f)); Card(m, r, c, F(1.9f, 2.7f), F(0f, 1f));
            }
            Finish(m, centre, up);
        }

        // ------------------------------------------------------------------ conifer
        static MB Conifer(int seed)
        {
            var r = new System.Random(seed); var m = new MB(); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            float H = F(10f, 13f), baseR = F(0.28f, 0.36f); var lean = new Vector3(F(-0.06f, 0.06f), 1, F(-0.06f, 0.06f)).normalized;
            var pts = new List<Vector3>(); var rs = new List<float>(); int n = 9;
            for (int i = 0; i <= n; i++) { float t = i / (float)n; pts.Add(lean * H * t + new Vector3(Mathf.Sin(t * 5 + seed) * 0.08f, 0, 0)); rs.Add(baseR * Mathf.Pow(1 - t, 0.9f) * (i == 0 ? 1.3f : 1) + 0.015f); }
            Tube(m, pts, rs, 7);
            float y0 = 1.7f; int whorl = 0;
            for (float y = y0; y < H - 0.4f; y += F(0.42f, 0.56f), whorl++)
            {
                float t = (y - y0) / (H - y0); int cnt = Mathf.RoundToInt(Mathf.Lerp(7, 3, Mathf.Pow(t, 0.8f))); float L = Mathf.Lerp(3.3f, 0.7f, Mathf.Pow(t, 0.85f)) * F(0.85f, 1.1f), az0 = F(0, 6.28f);
                var axis = lean * y;
                for (int i = 0; i < cnt; i++)
                {
                    float a = az0 + i * Mathf.PI * 2 / cnt + F(-0.35f, 0.35f), droop = Mathf.Lerp(-0.42f, 0.35f, Mathf.Pow(t, 2f)) + F(-0.08f, 0.08f);
                    var dir = new Vector3(Mathf.Cos(a), droop, Mathf.Sin(a)).normalized; var b = axis + dir * 0.12f; var tip = b + dir * L;
                    Spray(m, b, tip, L * F(0.75f, 0.95f), new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)), Mathf.Lerp(0.78f, 1f, t) * Mathf.Lerp(0.8f, 1f, F(0, 1)), axis);
                }
            }
            // a short leader on top
            for (int i = 0; i < 3; i++)
            {
                float a = i * 2.09f + F(0, 1); var dir = new Vector3(Mathf.Cos(a) * 0.35f, 1, Mathf.Sin(a) * 0.35f).normalized; var b = lean * (H - 0.9f);
                Spray(m, b, b + dir * 1.3f, 0.55f, new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)), 1f, lean * (H - 0.9f));
            }
            return m;
        }

        /// <summary>One needle spray: a card from `b` to `tip`, `wd` wide, edges lifted into a shallow V. Normal = out of the trunk, a little up.</summary>
        static void Spray(MB m, Vector3 b, Vector3 tip, float wd, Vector3 radial, float shade, Vector3 axisPoint)
        {
            var dir = (tip - b).normalized; var side = Vector3.Cross(dir, Vector3.up).normalized; var w = (side + Vector3.up * 0.4f).normalized * wd * 0.5f;
            var nrm = (radial + Vector3.up * 0.55f).normalized; float ao = Mathf.Clamp01(shade);
            int o = m.v.Count; m.cards.Add((o, (b + tip) * 0.5f));
            m.v.Add(b - w * 0.55f); m.v.Add(b + w * 0.55f); m.v.Add(tip - w * 0.3f); m.v.Add(tip + w * 0.3f);
            m.uv.Add(new Vector2(0, 0)); m.uv.Add(new Vector2(1, 0)); m.uv.Add(new Vector2(0, 1)); m.uv.Add(new Vector2(1, 1));
            for (int i = 0; i < 4; i++)
            {
                m.n.Add(nrm); float v = i < 2 ? 0.62f : 1f;   // the near-trunk end is the shaded one
                m.c.Add(new Color(ao * v, ao * v, ao * v, UnityEngine.Random.value));
            }
            m.leaf.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 });
        }

        // ------------------------------------------------------------------ bush
        static MB Bush(int seed)
        {
            var r = new System.Random(seed); var m = new MB(); float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
            for (int i = 0; i < 14; i++)
            {
                float a = F(0, 6.28f), rad = F(0.1f, 1.0f), h = F(0.25f, 1.05f) * Mathf.Lerp(1.1f, 0.6f, rad); var c = new Vector3(Mathf.Cos(a) * rad, h, Mathf.Sin(a) * rad); Card(m, r, c, F(1.1f, 1.6f), F(0, 1));
            }
            Finish(m, new Vector3(0, 0.3f, 0), 0.5f);
            return m;
        }

        // ------------------------------------------------------------------ shared pieces
        /// <summary>A quad of random orientation (lying more than standing) of edge `s` at `c`. Normal / tint are fixed up in Finish.</summary>
        static void Card(MB m, System.Random r, Vector3 c, float s, float phase)
        {
            Vector3 up = new Vector3((float)r.NextDouble() - 0.5f, (float)r.NextDouble() * 0.9f + 0.1f, (float)r.NextDouble() - 0.5f).normalized;   // card normal-ish
            var a = Vector3.Cross(up, Vector3.right + Vector3.forward * (float)r.NextDouble()).normalized; var b = Vector3.Cross(up, a);
            a *= s * 0.5f; b *= s * 0.5f; int o = m.v.Count; m.cards.Add((o, c));
            m.v.Add(c - a - b); m.v.Add(c + a - b); m.v.Add(c - a + b); m.v.Add(c + a + b);
            m.uv.Add(new Vector2(0, 0)); m.uv.Add(new Vector2(1, 0)); m.uv.Add(new Vector2(0, 1)); m.uv.Add(new Vector2(1, 1));
            for (int i = 0; i < 4; i++) { m.n.Add(up); m.c.Add(new Color(1, 1, 1, phase)); }
            m.leaf.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 });
        }

        /// <summary>Crown-radial normals (blended with up by `up`) and an inner-shade / hue tint on every leaf card of the mesh.</summary>
        static void Finish(MB m, Vector3 centre, float up)
        {
            float far = 0.001f; foreach (var (_, c) in m.cards) far = Mathf.Max(far, (c - centre).magnitude);
            var r = new System.Random(5);
            foreach (var (start, c) in m.cards)
            {
                var d = c - centre; float t = Mathf.Clamp01(d.magnitude / far); var n = (d.normalized * 1.0f + Vector3.up * up).normalized;
                float h = (float)r.NextDouble(), ao = Mathf.Lerp(0.5f, 1.08f, Mathf.Pow(t, 0.8f)) * Mathf.Lerp(0.86f, 1.06f, Mathf.Clamp01((c.y - centre.y) / far * 0.6f + 0.5f));
                var tint = Color.Lerp(new Color(0.95f, 1f, 0.8f), new Color(1.08f, 1f, 0.92f), h);
                for (int i = 0; i < 4; i++) { float ph = m.c[start + i].a; m.n[start + i] = n; m.c[start + i] = new Color(tint.r * ao, tint.g * ao, tint.b * ao, ph); }
            }
        }

        /// <summary>Tapered tube along `pts` (radius per point), `sides` around; u wraps the circumference, v runs along the length.</summary>
        static void Tube(MB m, List<Vector3> pts, List<float> rs, int sides)
        {
            float v = 0; int first = m.v.Count;
            for (int i = 0; i < pts.Count; i++)
            {
                var t = (i < pts.Count - 1 ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1]).normalized; if (i > 0 && i < pts.Count - 1) t = (pts[i + 1] - pts[i - 1]).normalized;
                var a = Vector3.Cross(t, Mathf.Abs(t.y) > 0.9f ? Vector3.right : Vector3.up).normalized; var b = Vector3.Cross(t, a);
                if (i > 0) v += Vector3.Distance(pts[i], pts[i - 1]);
                float circ = Mathf.Max(1f, Mathf.Round(rs[i] * Mathf.PI * 2));
                for (int k = 0; k <= sides; k++)
                {
                    float ang = k / (float)sides * Mathf.PI * 2; var nrm = a * Mathf.Cos(ang) + b * Mathf.Sin(ang);
                    m.v.Add(pts[i] + nrm * rs[i]); m.n.Add(nrm); m.uv.Add(new Vector2(k / (float)sides * circ, v / 1.1f)); m.c.Add(new Color(1, 1, 1, 0));
                }
            }
            int row = sides + 1;
            for (int i = 0; i < pts.Count - 1; i++) for (int k = 0; k < sides; k++)
            {
                int p = first + i * row + k; m.bark.AddRange(new[] { p, p + row, p + 1, p + 1, p + row, p + row + 1 });
            }
        }

        // ------------------------------------------------------------------ assets
        static void Save(string name, MB m, Material bark, Material leaf)
        {
            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, subMeshCount = 2 };
            mesh.SetVertices(m.v); mesh.SetNormals(m.n); mesh.SetUVs(0, m.uv); mesh.SetColors(m.c);
            mesh.SetTriangles(m.bark, 0); mesh.SetTriangles(m.leaf, 1); mesh.RecalculateBounds(); mesh.RecalculateTangents();
            var meshPath = $"{ValleyKit.MeshRoot}/{Group}/{name}.asset"; AssetDatabase.DeleteAsset(meshPath); AssetDatabase.CreateAsset(mesh, meshPath);
            var go = new GameObject(name); go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterials = new[] { bark, leaf };
            PrefabUtility.SaveAsPrefabAsset(go, $"{ValleyKit.PrefabRoot}/{Group}/{name}.prefab"); UnityEngine.Object.DestroyImmediate(go);
            Debug.Log($"[Tree] {name}: {mesh.triangles.Length / 3} tris, size {mesh.bounds.size}");
        }

        static Material FoliageMat(string name, Texture2D tex, float cutoff, float wind)
        {
            var m = new Material(Shader.Find("Echo/Foliage")) { name = name, enableInstancing = true };
            m.SetTexture("_MainTex", tex); m.SetFloat("_Cutoff", cutoff); m.SetFloat("_Wind", wind);
            var p = $"{ValleyKit.MatRoot}/{Group}/{name}.mat"; AssetDatabase.DeleteAsset(p); AssetDatabase.CreateAsset(m, p); return m;
        }

        static Texture2D Bake(string name, int w, int h, Color[] px)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false); t.SetPixels(px); t.Apply();
            var path = $"{Dir}/Textures/{name}.png"; File.WriteAllBytes(path, t.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(t); AssetDatabase.ImportAsset(path);
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.wrapMode = TextureWrapMode.Clamp; ti.alphaIsTransparency = true; ti.mipmapEnabled = true; ti.mipMapsPreserveCoverage = true; ti.alphaTestReferenceValue = 0.5f; ti.sRGBTexture = true;
            ti.SaveAndReimport(); return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>A blob of ~120 overlapping leaves (alpha) on a 256 square; each leaf a shaded ellipse with a lighter midrib.</summary>
        static Texture2D Leaves()
        {
            const int N = 256; var px = new Color[N * N]; var r = new System.Random(3);
            for (int i = 0; i < px.Length; i++) px[i] = new Color(0.22f, 0.32f, 0.1f, 0);
            float F() => (float)r.NextDouble();
            for (int l = 0; l < 130; l++)
            {
                float ang = F() * 6.28f, rad = Mathf.Sqrt(F()) * 100f; float cx = N / 2 + Mathf.Cos(ang) * rad, cy = N / 2 + Mathf.Sin(ang) * rad;
                float th = F() * Mathf.PI, a = 15 + F() * 7, b = 6 + F() * 3, ct = Mathf.Cos(th), st = Mathf.Sin(th), shade = 0.62f + F() * 0.55f;
                var baseC = Color.Lerp(new Color(0.26f, 0.4f, 0.1f), new Color(0.5f, 0.6f, 0.16f), F() * F());
                for (int dy = -24; dy <= 24; dy++) for (int dx = -24; dx <= 24; dx++)
                {
                    float u = (dx * ct + dy * st) / a, v = (-dx * st + dy * ct) / b; // leaf pointed at both ends: width narrows with |u|
                    if (Mathf.Abs(u) > 1 || Mathf.Abs(v) > (1 - u * u * 0.85f)) continue;
                    int x = Mathf.RoundToInt(cx + dx), y = Mathf.RoundToInt(cy + dy); if (x < 0 || y < 0 || x >= N || y >= N) continue;
                    float rib = Mathf.Abs(v) < 0.12f ? 1.18f : 1f, g = shade * rib * (0.9f + 0.18f * (u * 0.5f + 0.5f));
                    px[y * N + x] = new Color(baseC.r * g, baseC.g * g, baseC.b * g, 1);
                }
            }
            return Bake("leaf_cluster", N, N, px);
        }

        /// <summary>A fir spray, base at v = 0, tip at v = 1 (256 high, 128 wide): a stem with needles raked forwards, long at the base.</summary>
        static Texture2D Fir()
        {
            const int W = 128, H = 256; var px = new Color[W * H]; var r = new System.Random(9);
            for (int i = 0; i < px.Length; i++) px[i] = new Color(0.1f, 0.2f, 0.09f, 0);
            float F() => (float)r.NextDouble();
            void Dot(float x, float y, float rad, Color c)
            {
                for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++)
                {
                    if (dx * dx + dy * dy > rad * rad) continue; int xx = Mathf.RoundToInt(x) + dx, yy = Mathf.RoundToInt(y) + dy; if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue; px[yy * W + xx] = c;
                }
            }
            for (int y = 0; y < H; y++) Dot(W / 2f, y, 1.3f, new Color(0.26f, 0.17f, 0.09f, 1));
            for (int y = 0; y < H - 6; y += 2) for (int side = -1; side <= 1; side += 2)
            {
                float t = y / (float)H, len = 58f * Mathf.Pow(1 - t, 0.75f) * (0.75f + 0.3f * F()) + 5, ang = Mathf.Deg2Rad * (50 + F() * 14);
                float dx = side * Mathf.Sin(ang), dy = Mathf.Cos(ang);
                for (float s = 0; s < len; s += 1f)
                {
                    float k = s / len, sh = Mathf.Lerp(0.55f, 1.1f, k) * (0.85f + 0.2f * F());
                    Dot(W / 2f + dx * s, y + dy * s, 1.5f, new Color(0.1f * sh * 1.5f, 0.24f * sh * 1.5f, 0.1f * sh * 1.5f, 1));
                }
            }
            return Bake("fir_spray", W, H, px);
        }
    }
}
