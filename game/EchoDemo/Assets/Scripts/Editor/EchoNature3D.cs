using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>3D backdrop and trees for the 3D-scenery scene: layered mountain ridges (grass / rock / snow by slope and
    /// height), a procedural sky, drifting pixel clouds, and trees made of a 3D trunk with a crown of pixel leaf clumps.
    /// Far geometry keeps the characters' on-screen pixel size: texel density (and cloud sprite scale) follows distance.</summary>
    public static class EchoNature3D
    {
        const string OutDir = "Assets/Echo/Kit3D", MatTexDir = "Assets/Echo/Materials";
        const float CamDist = 46f, CamBack = 39f;   // follow-camera distance to the player (1 texel = 1/32 unit there) and how far behind it the camera sits (z)

        static Material LayerMat(string tex, float dist, Color tint)
        {
            var m = new Material(Shader.Find("Echo/PixelTriplanar"));
            m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
            m.SetFloat("_TexelsPerUnit", 32f * CamDist / dist); m.SetFloat("_Wrap", 0.5f); m.SetColor("_Color", tint);
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/mat_layer.mat"));
            return m;
        }

        static float Noise(float x, int seed)
        {
            float v = 0, a = 1, f = 1, n = 0;
            for (int o = 0; o < 4; o++) { v += a * (Mathf.PerlinNoise(x * f + seed * 13.1f, seed * 7.7f + o * 3.3f) - 0.5f); n += a; a *= 0.5f; f *= 2.1f; }
            return v / n + 0.5f;
        }

        /// <summary>One ridge layer: a smooth heightfield strip (shared vertices, smooth normals, so it no longer reads as
        /// low-poly facets) split into grass / rock / snow by slope and height, with conifer silhouettes scattered on its
        /// gentler slopes. Texel density and tree sprite scale follow the distance from the camera.</summary>
        static void Ridge(Transform parent, string name, float z0, float depth, float height, float halfLen, int seed, bool snow, Material treeMat)
        {
            int nx = 280, nz = 24;
            float H(float x, float z)
            {
                float zc = z0 + depth * 0.35f, w = depth * 0.42f;
                float bell = Mathf.Exp(-Mathf.Pow((z - zc) / w, 2));
                float ridge = 0.35f + 0.65f * Mathf.Pow(Noise(x / (height * 2.2f), seed), 1.6f);
                return height * ridge * bell * (0.85f + 0.3f * Noise(x / 9f + z / 7f, seed + 3)) + (Noise(x / 2.5f + z / 3.1f, seed + 7) - 0.5f) * height * 0.04f;
            }
            float baseY = EchoDemo.EchoTerrain.T1H - 0.1f, dist = z0 + depth * 0.35f + CamBack;
            var v = new List<Vector3>(); var subs = new[] { new List<int>(), new List<int>(), new List<int>() };
            for (int j = 0; j <= nz; j++)
                for (int i = 0; i <= nx; i++)
                {
                    float x = -halfLen + 2 * halfLen * i / nx, z = z0 + depth * j / nz;
                    v.Add(new Vector3(x, H(x, z), z));
                }
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int a = j * (nx + 1) + i, b = a + nx + 1, c = b + 1, d = a + 1;
                    foreach (var (p, q, r) in new[] { (a, b, c), (a, c, d) })
                    {
                        var n = Vector3.Cross(v[q] - v[p], v[r] - v[p]).normalized; float y = (v[p].y + v[q].y + v[r].y) / 3f;
                        int s = snow && y > height * 0.62f ? 2 : n.y < 0.72f ? 1 : 0;
                        subs[s].AddRange(new[] { p, q, r });
                    }
                }
            var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v); m.subMeshCount = 3; for (int s = 0; s < 3; s++) m.SetTriangles(subs[s], s);
            m.RecalculateNormals(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, $"{OutDir}/{name}.asset");
            var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.localPosition = new Vector3(0, baseY, 0);
            g.AddComponent<MeshFilter>().sharedMesh = m;
            var rr = g.AddComponent<MeshRenderer>(); rr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rr.sharedMaterials = new[]
            {
                LayerMat($"{MatTexDir}/ground_grass.png", dist, new Color(0.9f, 0.98f, 0.88f)),
                LayerMat($"{MatTexDir}/rock.png", dist, new Color(0.95f, 0.95f, 1.0f)),
                LayerMat($"{MatTexDir}/plaster.png", dist, new Color(1.05f, 1.08f, 1.15f)),
            };
            // conifer silhouettes on the gentle, lower slopes (forest edges read from far away)
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Echo/Props/tree_b.png"); if (!sp || !treeMat) return;
            var trees = new GameObject(name + "_trees").transform; trees.SetParent(parent, false);
            var rng = new System.Random(seed * 31);
            int want = (int)(halfLen * 1.6f), made = 0;
            for (int tries = 0; tries < want * 8 && made < want; tries++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1) * halfLen, z = z0 + (float)rng.NextDouble() * depth * 0.6f;
                float y = H(x, z), slope = (Mathf.Abs(H(x + 1, z) - H(x - 1, z)) + Mathf.Abs(H(x, z + 1) - H(x, z - 1))) * 0.5f;
                if (slope > 0.55f || y > height * 0.55f || Noise(x / 14f, seed + 11) < 0.45f) continue;   // in clumps, off the cliffs
                float k = Mathf.Max(1f, Mathf.Round((z + CamBack) / CamDist));
                var t = new GameObject("t"); t.transform.SetParent(trees, false); t.transform.position = new Vector3(x, baseY + y - 0.3f, z);
                t.transform.localScale = Vector3.one * (k * sp.pixelsPerUnit / 32f * (0.7f + 0.5f * (float)rng.NextDouble()));
                var r = t.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = treeMat; r.color = new Color(0.8f, 0.85f, 0.85f);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                made++;
            }
        }

        public static void Backdrop(Transform parent, Material treeMat = null)
        {
            var root = new GameObject("Backdrop3D").transform; root.SetParent(parent, false);
            Ridge(root, "ridge_hills", 34f, 30f, 7f, 220f, 1, false, treeMat);
            Ridge(root, "ridge_mid", 62f, 50f, 22f, 260f, 2, false, treeMat);
            Ridge(root, "ridge_far", 105f, 75f, 48f, 320f, 3, true, null);
            // sky: procedural gradient; fog fades the far ridges into its horizon colour
            var sky = new Material(Shader.Find("Skybox/Procedural"));
            sky.SetFloat("_SunSize", 0.025f); sky.SetFloat("_AtmosphereThickness", 0.85f); sky.SetFloat("_Exposure", 1.15f);
            sky.SetColor("_SkyTint", new Color(0.52f, 0.66f, 0.9f)); sky.SetColor("_GroundColor", new Color(0.62f, 0.7f, 0.78f));
            AssetDatabase.CreateAsset(sky, $"{OutDir}/sky.mat");
            RenderSettings.skybox = sky;
            RenderSettings.fogColor = new Color(0.74f, 0.83f, 0.93f); RenderSettings.fogStartDistance = 45; RenderSettings.fogEndDistance = 260;
        }

        /// <summary>Pixel clouds high above the far ridges; their scale grows with distance so a cloud texel stays the size
        /// of a character pixel on screen. They drift slowly (EchoDrift).</summary>
        public static void Clouds(Transform parent, Material mat)
        {
            var root = new GameObject("Clouds").transform; root.SetParent(parent, false);
            mat = new Material(mat); mat.SetFloat("_HazeMax", 0.3f); AssetDatabase.CreateAsset(mat, $"{OutDir}/mat_cloud.mat");   // clouds stay bright
            var rng = new System.Random(9); var names = new[] { "sky_cloud_a", "sky_cloud_b", "sky_cloud_c" };
            for (int i = 0; i < 14; i++)
            {
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Echo/Props/{names[i % 3]}.png");
                if (!sp) { Debug.LogWarning("[Echo3D] missing cloud " + names[i % 3]); return; }
                float z = 150f + (float)rng.NextDouble() * 110f, dist = z + CamBack, k = Mathf.Round(dist / CamDist);
                var g = new GameObject(sp.name); g.transform.SetParent(root, false);
                g.transform.position = new Vector3((float)(rng.NextDouble() * 520 - 260), 34f + (float)rng.NextDouble() * 40f, z);
                g.transform.localScale = Vector3.one * (k * sp.pixelsPerUnit / 32f);
                var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var d = g.AddComponent<EchoDemo.EchoDrift>(); d.speed = 0.6f + (float)rng.NextDouble() * 0.8f; d.wrap = 280f;
            }
        }

        // ---------------------------------------------------------------- village life: bunting, clotheslines
        static Material ropeMat;

        static void Rope(Transform parent, Vector3 a, Vector3 b, float sag, int segs, System.Func<float, Vector3, int> each = null)
        {
            if (!ropeMat) { ropeMat = new Material(Shader.Find("Echo/PixelTriplanar")) { name = "rope" }; ropeMat.SetColor("_Color", new Color(0.32f, 0.24f, 0.17f)); AssetDatabase.CreateAsset(ropeMat, $"{OutDir}/mat_rope.mat"); }
            Vector3 P(float t) => Vector3.Lerp(a, b, t) - Vector3.up * sag * 4 * t * (1 - t);
            for (int i = 0; i < segs; i++)
            {
                Vector3 p0 = P(i / (float)segs), p1 = P((i + 1) / (float)segs);
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = "rope"; Object.DestroyImmediate(g.GetComponent<Collider>());
                g.transform.SetParent(parent, false); g.transform.position = (p0 + p1) / 2; g.transform.rotation = Quaternion.LookRotation(p1 - p0);
                g.transform.localScale = new Vector3(0.06f, 0.06f, (p1 - p0).magnitude + 0.02f);
                g.GetComponent<MeshRenderer>().sharedMaterial = ropeMat;
            }
            if (each != null) for (float t = 0.04f; t < 0.97f;) { int adv = each(t, P(t)); t += adv / 100f; }
        }

        static GameObject Hang(Transform parent, string sprite, Vector3 top, Material mat, bool sway)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Echo/Props/{sprite}.png"); if (!sp) { Debug.LogWarning("[Echo3D] missing " + sprite); return null; }
            var g = new GameObject(sprite); g.transform.SetParent(parent, false);
            float s = sp.pixelsPerUnit / 32f; g.transform.localScale = Vector3.one * s;
            g.transform.position = top - Vector3.up * sp.rect.height / 32f;   // sprites pivot at the bottom: hang from the top edge
            var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (sway) g.AddComponent<EchoDemo.EchoSway>();
            return g;
        }

        /// <summary>Strings of pixel pennants across the plaza and the terrace street, and clotheslines with AI-drawn laundry.</summary>
        public static void VillageLife(Transform parent, Material spriteMat)
        {
            var root = new GameObject("VillageLife").transform; root.SetParent(parent, false);
            float t1 = EchoDemo.EchoTerrain.T1H;
            int fi = 0;
            int Flag(float t, Vector3 p) { Hang(root, "flag_" + (fi++ % 5), p + Vector3.down * 0.02f, spriteMat, false); return 7; }
            Rope(root, new Vector3(-5.5f, 3.35f, 5.5f), new Vector3(5.5f, 3.35f, 5.5f), 0.7f, 18, Flag);
            Rope(root, new Vector3(-12.2f, t1 + 3.7f, 9.0f), new Vector3(7.2f, t1 + 3.5f, 9.6f), 1.2f, 30, Flag);
            Rope(root, new Vector3(-31f, t1 + 3.9f, 9.2f), new Vector3(-21.2f, t1 + 3.9f, 9.4f), 0.9f, 18, Flag);
            string[] laundry = { "decal_laundry_shirt", "decal_laundry_sheet", "decal_laundry_pants" };
            foreach (var (a, b) in new[] { (new Vector3(15.5f, t1, 9.9f), new Vector3(21.5f, t1, 9.9f)), (new Vector3(-20.5f, 0, -3.2f), new Vector3(-15f, 0, -3.6f)) })
            {
                foreach (var p in new[] { a, b })
                {
                    var post = GameObject.CreatePrimitive(PrimitiveType.Cube); post.name = "post"; post.transform.SetParent(root, false);
                    post.transform.position = p + Vector3.up * 1.15f; post.transform.localScale = new Vector3(0.16f, 2.3f, 0.16f);
                    post.GetComponent<MeshRenderer>().sharedMaterial = EchoTown3D.MatOf(EchoTown3D.Cls.Timber);
                }
                int li = 0;
                Rope(root, a + Vector3.up * 2.2f, b + Vector3.up * 2.2f, 0.3f, 10, (t, p) => { Hang(root, laundry[li++ % 3], p + Vector3.down * 0.03f, spriteMat, false); return 30; });
            }
        }

        // ---------------------------------------------------------------- atmosphere
        static Mesh QuadMesh(Vector3 c, Vector3 right, Vector3 up, float w, float l)
        {
            var m = new Mesh();
            m.SetVertices(new List<Vector3> { c - right * w / 2 - up * l / 2, c - right * w / 2 + up * l / 2, c + right * w / 2 + up * l / 2, c + right * w / 2 - up * l / 2 });
            m.SetUVs(0, new List<Vector2> { new(0, 0), new(0, 1), new(1, 1), new(1, 0) });
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/atmo.asset"));
            return m;
        }

        static GameObject Card(Transform parent, string name, Mesh m, Material mat)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false);
            g.AddComponent<MeshFilter>().sharedMesh = m; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            return g;
        }

        /// <summary>Sun shafts slanting toward the sun onto the plaza, streets and tree clusters, and low ground mist over the
        /// pond, the meadow and the castle terrace (Echo/LightShaft, additive, pixel-stepped).</summary>
        public static void Atmosphere(Transform parent, Vector3 sunForward, float camPitch)
        {
            var root = new GameObject("Atmosphere").transform; root.SetParent(parent, false);
            var shaft = new Material(Shader.Find("Echo/LightShaft")) { name = "shaft" };
            shaft.SetColor("_Color", new Color(1f, 0.82f, 0.55f)); shaft.SetFloat("_Intensity", 0.5f); shaft.SetVector("_Cells", new Vector4(16, 120, 0, 0));
            AssetDatabase.CreateAsset(shaft, $"{OutDir}/mat_shaft.mat");
            var mist = new Material(Shader.Find("Echo/LightShaft")) { name = "mist" };
            mist.SetColor("_Color", new Color(0.78f, 0.84f, 0.9f)); mist.SetFloat("_Intensity", 0.16f); mist.SetFloat("_Mode", 1); mist.SetVector("_Cells", new Vector4(64, 40, 0, 0));
            AssetDatabase.CreateAsset(mist, $"{OutDir}/mat_mist.mat");
            var up = -sunForward.normalized;
            var toCam = new Vector3(0, Mathf.Sin(camPitch * Mathf.Deg2Rad), -Mathf.Cos(camPitch * Mathf.Deg2Rad));
            var n = (toCam - Vector3.Dot(toCam, up) * up).normalized; var right = Vector3.Cross(up, n).normalized;
            var rng = new System.Random(3);
            foreach (var (x, z) in new[] { (-6f, 2f), (4.5f, -1f), (14f, 4f), (-18f, 3f), (9f, 11f), (-5f, 12.5f), (22f, -3f), (-12f, -6f) })
            {
                var p = new Vector3(x, EchoDemo.EchoTerrain.Plateau(x, z), z); float L = 20f, w = 2.2f + (float)rng.NextDouble() * 2.2f;
                Card(root, "shaft", QuadMesh(p + up * L / 2, right, up, w, L), shaft);
            }
            foreach (var (x, y, z, w, d) in new[] { (12f, 0.35f, -14f, 15f, 9f), (-15f, 0.4f, -12f, 20f, 10f), (0f, 3.1f, 21f, 34f, 8f), (24f, 0.4f, -4f, 14f, 8f) })
                Card(root, "mist", QuadMesh(new Vector3(x, y, z), Vector3.right, Vector3.forward, w, d), mist);
        }

        // ---------------------------------------------------------------- trees
        static Mesh trunkMesh;

        static Mesh Trunk()
        {
            if (trunkMesh) return trunkMesh;
            // tapered 7-sided trunk with a slight flare at the root
            var v = new List<Vector3>(); var t = new List<int>(); int sides = 7; float h = 1f;
            float R(float y) => Mathf.Lerp(1f, 0.62f, y) + (y < 0.12f ? (0.12f - y) * 3f : 0f);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2 / sides, a1 = (i + 1) * Mathf.PI * 2 / sides;
                for (int seg = 0; seg < 3; seg++)
                {
                    float y0 = seg / 3f * h, y1 = (seg + 1) / 3f * h;
                    Vector3 P(float a, float y) => new Vector3(Mathf.Cos(a) * R(y), y, Mathf.Sin(a) * R(y));
                    int k = v.Count; v.AddRange(new[] { P(a0, y0), P(a0, y1), P(a1, y1), P(a1, y0) });
                    t.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                }
            }
            trunkMesh = new Mesh { name = "trunk" }; trunkMesh.SetVertices(v); trunkMesh.SetTriangles(t, 0);
            trunkMesh.RecalculateNormals(); trunkMesh.RecalculateBounds();
            AssetDatabase.CreateAsset(trunkMesh, $"{OutDir}/trunk.asset");
            return trunkMesh;
        }

        static void Clump(Transform root, string sprite, Vector3 pos, float shade, Material mat)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Echo/Props/{sprite}.png"); if (!sp) return;
            var g = new GameObject("clump"); g.transform.SetParent(root, false); g.transform.localPosition = pos;
            g.transform.localScale = Vector3.one * (sp.pixelsPerUnit / 32f);
            var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = mat; r.color = new Color(shade, shade, shade * 0.98f, 1f);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.flipX = pos.x < 0;
            g.AddComponent<EchoDemo.EchoBillboard>();
        }

        /// <summary>A broadleaf tree (3D trunk + leaf-clump crown) or a conifer (short trunk + stacked pine tiers). All sprites
        /// at 1:1 density; the size comes from the arrangement, not from scaling.</summary>
        static Material leafBroad, leafBroad2, leafPine;

        static Material LeafMat(string name)
        {
            var path = $"Assets/Echo/Leaves/{name}.png";
            var ti = (TextureImporter)AssetImporter.GetAtPath(path); if (!ti) return null;
            ti.textureType = TextureImporterType.Default; ti.alphaIsTransparency = true; ti.filterMode = FilterMode.Point; ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.npotScale = TextureImporterNPOTScale.None; ti.SaveAndReimport();
            var m = new Material(Shader.Find("Echo/PixelLit")) { name = name };
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path)); m.SetFloat("_Cutoff", 0.5f); m.SetFloat("_Cull", 0);
            m.SetFloat("_Spec", 0.15f); m.SetFloat("_Edge", 0f); m.SetFloat("_Wrap", 0.55f); m.SetTexture("_RoughMap", Texture2D.whiteTexture);
            m.SetFloat("_ShadowFloor", 0.5f); m.SetFloat("_Translucency", 0.35f);
            m.SetFloat("_Sway", name == "leaf_pine" ? 0.09f : 0.14f); m.SetFloat("_SwayHeight", 7f); m.SetColor("_Color", new Color(1.25f, 1.25f, 1.15f));
            AssetDatabase.CreateAsset(m, $"{OutDir}/mat_{name}.mat");
            return m;
        }

        /// <summary>Crown made of leaf cards: each card sits on an ellipsoid shell, faces mostly toward the camera with a random
        /// turn, and its vertex normals point out from the crown centre, so the crown shades as one round volume (lit side,
        /// self-shadowed underside) while every card stays crisp pixel art. Card size keeps the leaf texture at 32 texels/unit.</summary>
        static Mesh CrownMesh(System.Random rng, Texture2D tex, Vector3 c, Vector3 radii, int cards, float camPitch, float droop)
        {
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float w = tex.width / 32f, h = tex.height / 32f;
            var toCam = new Vector3(0, Mathf.Sin(camPitch * Mathf.Deg2Rad), -Mathf.Cos(camPitch * Mathf.Deg2Rad));
            for (int i = 0; i < cards; i++)
            {
                var d = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1).normalized;
                float r = 0.55f + 0.45f * (float)rng.NextDouble();
                var p = c + Vector3.Scale(d, radii) * r;
                var face = (toCam * 1.4f + d).normalized;
                var right = Vector3.Cross(Vector3.up, face).normalized; if (right.sqrMagnitude < 0.1f) right = Vector3.right;
                var up = Vector3.Cross(face, right).normalized;
                float roll = ((float)rng.NextDouble() - 0.5f) * 0.9f;
                var rr = right * Mathf.Cos(roll) + up * Mathf.Sin(roll); var uu = Vector3.Cross(face, rr).normalized;
                uu = (uu - Vector3.up * droop).normalized;
                float s = 0.8f + 0.4f * (float)rng.NextDouble();
                int k = v.Count;
                var corners = new[] { p - rr * w * s / 2 - uu * h * s / 2, p - rr * w * s / 2 + uu * h * s / 2, p + rr * w * s / 2 + uu * h * s / 2, p + rr * w * s / 2 - uu * h * s / 2 };
                bool flip = rng.NextDouble() < 0.5;
                foreach (var q in corners) { v.Add(q); nrm.Add(((q - c).normalized + Vector3.up * 0.35f).normalized); }
                uv.AddRange(flip ? new[] { new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), new Vector2(0, 0) } : new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
                t.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            }
            var m = new Mesh { name = "crown" }; m.SetVertices(v); m.SetNormals(nrm); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateTangents(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/crown.asset"));
            return m;
        }

        public static float CamPitch = 32f;

        static GameObject Mesh3D(Transform parent, string name, Mesh m, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = scale;
            g.AddComponent<MeshFilter>().sharedMesh = m; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return g;
        }

        /// <summary>A 3D tree: tapered trunk with a few branches and a leaf-card crown (broadleaf), or a short trunk with stacked
        /// needle tiers (conifer). Falls back to the sprite-clump tree when the leaf textures are missing.</summary>
        public static GameObject Tree(Transform parent, float x, float z, bool conifer, System.Random rng, Material leafMat, Material bark)
        {
            if (leafBroad == null) { leafBroad = LeafMat("leaf_broad"); leafBroad2 = LeafMat("leaf_broad2"); leafPine = LeafMat("leaf_pine"); }
            if (leafBroad && leafPine)
            {
                var root3 = new GameObject(conifer ? "pine3d" : "tree3d").transform; root3.SetParent(parent, false);
                root3.position = new Vector3(x, EchoDemo.EchoTerrain.Height(x, z), z);
                root3.rotation = Quaternion.Euler(0, (float)rng.NextDouble() * 360, 0);
                float sz = 0.85f + 0.35f * (float)rng.NextDouble();
                if (conifer)
                {
                    Mesh3D(root3, "trunk", Trunk(), bark, Vector3.zero, Quaternion.identity, new Vector3(0.3f, 2.2f, 0.3f) * sz);
                    var tex = (Texture2D)leafPine.GetTexture("_BaseMap");
                    for (int i = 0; i < 5; i++)
                    {
                        float y = (1.4f + i * 1.25f) * sz, r = (2.3f - i * 0.42f) * sz;
                        Mesh3D(root3, "tier", CrownMesh(rng, tex, new Vector3(0, y, 0), new Vector3(r, 0.45f, r), 9 - i, CamPitch, 0.25f), leafPine, Vector3.zero, Quaternion.identity, Vector3.one);
                    }
                }
                else
                {
                    float th = (3.0f + (float)rng.NextDouble() * 0.8f) * sz;
                    Mesh3D(root3, "trunk", Trunk(), bark, Vector3.zero, Quaternion.identity, new Vector3(0.42f * sz, th, 0.42f * sz));
                    for (int b = 0; b < 3; b++)
                        Mesh3D(root3, "branch", Trunk(), bark, new Vector3(0, th * (0.65f + 0.1f * b), 0), Quaternion.Euler(0, b * 120 + (float)rng.NextDouble() * 40, 48), new Vector3(0.16f, 1.6f * sz, 0.16f));
                    var mat = rng.NextDouble() < 0.5 ? leafBroad : (leafBroad2 ? leafBroad2 : leafBroad);
                    var tex = (Texture2D)mat.GetTexture("_BaseMap");
                    Mesh3D(root3, "crown", CrownMesh(rng, tex, new Vector3(0, th + 1.5f * sz, 0), new Vector3(2.5f, 2.0f, 2.5f) * sz, 46, CamPitch, 0f), mat, Vector3.zero, Quaternion.identity, Vector3.one);
                }
                var col = root3.gameObject.AddComponent<CapsuleCollider>(); col.radius = 0.5f; col.height = 3f; col.center = new Vector3(0, 1.5f, 0);
                return root3.gameObject;
            }
            var root = new GameObject(conifer ? "pine3d" : "tree3d").transform; root.SetParent(parent, false);
            root.position = new Vector3(x, EchoDemo.EchoTerrain.Height(x, z), z);
            float j() => (float)rng.NextDouble() - 0.5f;
            var trunk = new GameObject("trunk"); trunk.transform.SetParent(root, false);
            trunk.AddComponent<MeshFilter>().sharedMesh = Trunk(); trunk.AddComponent<MeshRenderer>().sharedMaterial = bark;
            if (conifer)
            {
                trunk.transform.localScale = new Vector3(0.28f, 1.4f, 0.28f);
                Clump(root, "tree_b", new Vector3(0, 0.7f, 0.05f), 0.86f, leafMat);
                Clump(root, "tree_b", new Vector3(j() * 0.2f, 2.3f, -0.05f), 1f, leafMat);
            }
            else
            {
                float th = 2.6f + j() * 0.6f;
                trunk.transform.localScale = new Vector3(0.36f, th, 0.36f);
                string Big() => rng.NextDouble() < 0.6 ? "scatter_1" : "scatter_3";
                // back row darker, front row lit: the crown reads as a volume
                Clump(root, Big(), new Vector3(-1.2f + j() * 0.3f, th - 0.6f, 0.45f), 0.78f, leafMat);
                Clump(root, Big(), new Vector3(1.2f + j() * 0.3f, th - 0.5f, 0.45f), 0.78f, leafMat);
                Clump(root, Big(), new Vector3(j() * 0.4f, th + 1.1f, 0.4f), 0.85f, leafMat);
                Clump(root, "scatter_2", new Vector3(-0.8f + j() * 0.3f, th - 0.3f, -0.1f), 0.95f, leafMat);
                Clump(root, "scatter_2", new Vector3(0.9f + j() * 0.3f, th + 0.2f, -0.1f), 1f, leafMat);
                Clump(root, "scatter_2", new Vector3(j() * 0.3f, th + 2.0f, 0.1f), 1.04f, leafMat);
            }
            return root.gameObject;
        }
    }
}
