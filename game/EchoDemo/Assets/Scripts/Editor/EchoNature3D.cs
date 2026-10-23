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
        const float CamDist = 22f;   // camera-to-player distance at which 1 texel = 1/32 unit is the reference pixel size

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

        /// <summary>One ridge layer: a faceted heightfield strip, submeshes grass / rock / snow.</summary>
        static void Ridge(Transform parent, string name, float z0, float depth, float height, float halfLen, int seed, float dist, bool snow)
        {
            int nx = 120, nz = 10;
            float H(float x, float z)
            {
                float zc = z0 + depth * 0.35f, w = depth * 0.42f;
                float bell = Mathf.Exp(-Mathf.Pow((z - zc) / w, 2));
                float ridge = 0.35f + 0.65f * Mathf.Pow(Noise(x / (height * 2.2f), seed), 1.6f);
                return height * ridge * bell * (0.85f + 0.3f * Noise(x / 9f + z / 7f, seed + 3));
            }
            var v = new List<Vector3>(); var subs = new[] { new List<int>(), new List<int>(), new List<int>() };
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    float x0 = -halfLen + 2 * halfLen * i / nx, x1 = -halfLen + 2 * halfLen * (i + 1) / nx;
                    float za = z0 + depth * j / nz, zb = z0 + depth * (j + 1) / nz;
                    var p00 = new Vector3(x0, H(x0, za), za); var p10 = new Vector3(x1, H(x1, za), za);
                    var p01 = new Vector3(x0, H(x0, zb), zb); var p11 = new Vector3(x1, H(x1, zb), zb);
                    foreach (var (a, b, c) in new[] { (p00, p01, p11), (p00, p11, p10) })
                    {
                        var n = Vector3.Cross(b - a, c - a).normalized; float y = (a.y + b.y + c.y) / 3f;
                        int s = snow && y > height * 0.62f ? 2 : n.y < 0.72f ? 1 : 0;
                        int k = v.Count; v.AddRange(new[] { a, b, c }); subs[s].AddRange(new[] { k, k + 1, k + 2 });
                    }
                }
            var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v); m.subMeshCount = 3; for (int s = 0; s < 3; s++) m.SetTriangles(subs[s], s);
            m.RecalculateNormals(); m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, $"{OutDir}/{name}.asset");
            var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.localPosition = new Vector3(0, EchoDemo.EchoTerrain.T1H - 0.1f, 0);
            g.AddComponent<MeshFilter>().sharedMesh = m;
            var r = g.AddComponent<MeshRenderer>(); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.sharedMaterials = new[]
            {
                LayerMat("Assets/Echo/Props/tile_grass.png", dist, new Color(0.92f, 1f, 0.92f)),
                LayerMat($"{MatTexDir}/rock.png", dist, new Color(0.95f, 0.95f, 1.0f)),
                LayerMat($"{MatTexDir}/plaster.png", dist, new Color(1.05f, 1.08f, 1.15f)),
            };
        }

        public static void Backdrop(Transform parent)
        {
            var root = new GameObject("Backdrop3D").transform; root.SetParent(parent, false);
            Ridge(root, "ridge_hills", 34f, 30f, 7f, 220f, 1, 62f, false);
            Ridge(root, "ridge_mid", 62f, 50f, 22f, 260f, 2, 95f, false);
            Ridge(root, "ridge_far", 105f, 75f, 48f, 320f, 3, 150f, true);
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
                float z = 150f + (float)rng.NextDouble() * 110f, dist = z + 20f, k = Mathf.Round(dist / CamDist);
                var g = new GameObject(sp.name); g.transform.SetParent(root, false);
                g.transform.position = new Vector3((float)(rng.NextDouble() * 520 - 260), 34f + (float)rng.NextDouble() * 40f, z);
                g.transform.localScale = Vector3.one * (k * sp.pixelsPerUnit / 32f);
                var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var d = g.AddComponent<EchoDemo.EchoDrift>(); d.speed = 0.6f + (float)rng.NextDouble() * 0.8f; d.wrap = 280f;
            }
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
        public static GameObject Tree(Transform parent, float x, float z, bool conifer, System.Random rng, Material leafMat, Material bark)
        {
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
