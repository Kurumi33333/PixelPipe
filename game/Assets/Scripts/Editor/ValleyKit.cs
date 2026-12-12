using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Turns the GLB library under Assets/Valley/Models (copied from assets3d/town, glTFast-imported) into one prefab per
    /// piece: Plinth nodes dropped, multi-variant files (01a/01b/01c) split into one prefab each, every piece merged into a
    /// single mesh with one URP Lit material per source texture. The 村庄 batch has its stone plinth baked into the mesh: those
    /// triangles (below 0.385 m) are cut and the model is lowered onto y = 0.
    /// Unity -batchmode -projectPath game/EchoDemo -executeMethod EchoDemo.Editor.ValleyKit.BuildAll -quit</summary>
    public static class ValleyKit
    {
        public const string ModelRoot = "Assets/Art/Models", PrefabRoot = "Assets/Valley/Prefabs", MeshRoot = "Assets/Valley/Meshes", MatRoot = "Assets/Valley/Materials";
        const float PlinthTop = 0.385f, PlinthDrop = 0.37f;
        static readonly Regex Variant = new Regex(@"^\d+[a-z]$");
        static readonly Dictionary<string, Material> Mats = new();   // keyed by texture content: every GLB embeds its own copy of the batch atlas

        [MenuItem("Echo/Legacy/Valley/Build Kit")]
        public static void BuildAll()
        {
            AssetDatabase.Refresh();
            AssetDatabase.DeleteAsset(MatRoot);
            foreach (var d in new[] { PrefabRoot, MeshRoot, MatRoot }) Directory.CreateDirectory(d);
            Mats.Clear(); int n = 0;
            foreach (var path in Directory.GetFiles(ModelRoot, "*.glb", SearchOption.AllDirectories).Select(p => p.Replace('\\', '/')).OrderBy(p => p))
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!src) { Debug.LogWarning("[Valley] not imported " + path); continue; }
                var group = Path.GetFileName(Path.GetDirectoryName(path)); var stem = Path.GetFileNameWithoutExtension(path);
                Directory.CreateDirectory($"{PrefabRoot}/{group}"); Directory.CreateDirectory($"{MeshRoot}/{group}");
                var parts = src.transform.Cast<Transform>().Where(t => t.name != "Plinth").ToList();
                var variants = parts.Where(t => Variant.IsMatch(t.name)).ToList();
                if (variants.Count > 1)
                    foreach (var v in variants) { Make(src.transform, new[] { v }, group, $"{stem}_{v.name.Substring(v.name.Length - 1)}", true, false); n++; }
                else { Make(src.transform, parts.Count > 0 ? parts.ToArray() : new[] { src.transform }, group, stem, false, group == "村庄"); n++; }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Valley] kit built: {n} prefabs, {Mats.Count} materials");
        }

        /// <summary>Merges the given nodes (relative to the file root) into one mesh and saves it with a prefab.</summary>
        static void Make(Transform root, Transform[] nodes, string group, string name, bool centre, bool trimPlinth)
        {
            var combine = new List<CombineInstance>(); Material srcMat = null;
            var w2r = root.worldToLocalMatrix;
            foreach (var node in nodes)
                foreach (var mf in node.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mr = mf.GetComponent<MeshRenderer>(); if (!mf.sharedMesh || !mr) continue;
                    srcMat ??= mr.sharedMaterial;
                    for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                        combine.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = s, transform = w2r * mf.transform.localToWorldMatrix });
                }
            if (combine.Count == 0) { Debug.LogWarning("[Valley] no mesh in " + name); return; }
            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(combine.ToArray(), true, true);
            var vs = mesh.vertices; var tris = mesh.triangles;
            if (trimPlinth)
            {
                var keep = new List<int>(tris.Length);
                for (int i = 0; i < tris.Length; i += 3)
                    if (Mathf.Max(vs[tris[i]].y, vs[tris[i + 1]].y, vs[tris[i + 2]].y) > PlinthTop) { keep.Add(tris[i]); keep.Add(tris[i + 1]); keep.Add(tris[i + 2]); }
                for (int i = 0; i < vs.Length; i++) vs[i].y -= PlinthDrop;
                mesh.vertices = vs; mesh.triangles = keep.ToArray();
            }
            if (centre)
            {
                mesh.RecalculateBounds(); var c = mesh.bounds.center; vs = mesh.vertices;
                for (int i = 0; i < vs.Length; i++) { vs[i].x -= c.x; vs[i].z -= c.z; }
                mesh.vertices = vs;
            }
            mesh.RecalculateBounds(); mesh.UploadMeshData(false);
            var meshPath = $"{MeshRoot}/{group}/{name}.asset";
            AssetDatabase.DeleteAsset(meshPath); AssetDatabase.CreateAsset(mesh, meshPath);

            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = LitFor(srcMat);
            PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabRoot}/{group}/{name}.prefab");
            Object.DestroyImmediate(go);
        }

        /// <summary>256 px tiling noise: R fine grit and fibre, G blotches, B bump; sampled triplanar in world space by Echo/KitLit.</summary>
        static Texture2D Grain()
        {
            const string path = "Assets/Valley/Textures/grain.png"; const int N = 256;
            if (File.Exists(path)) return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Directory.CreateDirectory("Assets/Valley/Textures");
            float Hash(int a, int b, int seed) { a = ((a % 64) + 64) % 64; b = ((b % 64) + 64) % 64; return Mathf.Abs(Mathf.Sin(a * 127.1f + b * 311.7f + seed * 74.7f) * 43758.5453f) % 1f; }
            float Noise(float x, float y, int cells, int seed)
            {
                float u = x / N * cells, v = y / N * cells; int i = Mathf.FloorToInt(u), j = Mathf.FloorToInt(v); float fu = u - i, fv = v - j; fu = fu * fu * (3 - 2 * fu); fv = fv * fv * (3 - 2 * fv);
                int P = cells; float H(int a, int b) => Hash(((a % P) + P) % P, ((b % P) + P) % P, seed);
                return Mathf.Lerp(Mathf.Lerp(H(i, j), H(i + 1, j), fu), Mathf.Lerp(H(i, j + 1), H(i + 1, j + 1), fu), fv);
            }
            var t = new Texture2D(N, N, TextureFormat.RGB24, true, true); var c = new Color[N * N];
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            {
                float fine = Noise(x, y, 32, 1) * 0.35f + Noise(x, y, 16, 2) * 0.3f + Noise(x, y, 8, 3) * 0.2f + Noise(x, y, 64, 4) * 0.15f;
                float streak = Noise(x * 0.12f, y, 8, 5);                      // fibre-like streaks along y
                float grit = Mathf.Clamp01(fine * 0.8f + streak * 0.35f - 0.1f + (Hash(x, y, 9) > 0.985f ? 0.35f : 0));
                float blot = Noise(x, y, 4, 6) * 0.6f + Noise(x, y, 8, 7) * 0.4f;
                c[y * N + x] = new Color(grit, blot, Noise(x, y, 24, 8) * 0.6f + Noise(x, y, 48, 9) * 0.4f);
            }
            t.SetPixels(c); t.Apply(); File.WriteAllBytes(path, t.EncodeToPNG()); Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path); var ti = (TextureImporter)AssetImporter.GetAtPath(path); ti.sRGBTexture = false; ti.wrapMode = TextureWrapMode.Repeat; ti.mipmapEnabled = true; ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>One Echo/KitLit material per hand-painted atlas: matte, no reflections, GPU instancing on.</summary>
        static Material LitFor(Material src)
        {
            var tex = src ? (src.HasProperty("baseColorTexture") ? src.GetTexture("baseColorTexture") : src.mainTexture) : null;
            var key = tex ? tex.imageContentsHash.ToString() : "white";
            if (Mats.TryGetValue(key, out var m)) return m;
            m = new Material(Shader.Find("Echo/KitLit")) { name = tex ? tex.name : "white", enableInstancing = true };
            if (tex) m.SetTexture("_BaseMap", tex);
            m.SetTexture("_GrainTex", Grain());
            m.SetFloat("_Smoothness", 0.12f); m.SetFloat("_SpecularHighlights", 0f); m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            var p = $"{MatRoot}/{Regex.Replace(m.name, @"[^\w\-]", "_")}_{Mats.Count}.mat";
            AssetDatabase.DeleteAsset(p); AssetDatabase.CreateAsset(m, p);
            Mats[key] = m; return m;
        }

        /// <summary>Contact sheet of one group's prefabs: `-executeMethod EchoDemo.Editor.ValleyKit.Preview -group 村庄 -out x.png`
        /// (needs graphics, so no -nographics).</summary>
        public static void Preview()
        {
            var args = System.Environment.GetCommandLineArgs();
            string Arg(string k, string d) { var i = System.Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : d; }
            var group = Arg("-group", "村庄"); var outPng = Arg("-out", "kit_preview.png");
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var prefabs = Directory.GetFiles($"{PrefabRoot}/{group}", "*.prefab").OrderBy(p => p).Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p.Replace('\\', '/'))).ToArray();
            int cols = 6; const float cell = 12f;
            for (int i = 0; i < prefabs.Length; i++)
            {
                var g = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i]);
                g.transform.position = new Vector3((i % cols) * cell, 0, -(i / cols) * cell);
                g.transform.rotation = Quaternion.Euler(0, 180, 0);   // the kit's fronts face +z; the preview camera looks north
            }
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); floor.transform.localScale = Vector3.one * 30; floor.transform.position = new Vector3(30, 0, -30);
            floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.45f, 0.5f, 0.42f) };
            var sun = new GameObject("sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(45, 30, 0); sun.shadows = LightShadows.Soft;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.5f, 0.52f, 0.58f);
            int rows = (prefabs.Length + cols - 1) / cols;
            var cam = new GameObject("cam").AddComponent<Camera>(); cam.orthographic = true; cam.orthographicSize = rows * cell * 0.62f + 4;
            cam.transform.rotation = Quaternion.Euler(35, 0, 0);
            cam.transform.position = new Vector3((cols - 1) * cell / 2, 0, -(rows - 1) * cell / 2) - cam.transform.forward * 120 + Vector3.up * 2;
            cam.backgroundColor = new Color(0.4f, 0.42f, 0.46f); cam.clearFlags = CameraClearFlags.SolidColor; cam.farClipPlane = 400;
            int w = 2400, h = (int)(w * cam.orthographicSize * 2 / (cols * cell + 8)); cam.aspect = (float)w / h;
            var rt = new RenderTexture(w, h, 24); cam.targetTexture = rt; cam.Render(); cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            File.WriteAllBytes(outPng, tex.EncodeToPNG());
            Debug.Log($"[Valley] preview {group} ({prefabs.Length}) -> {outPng}");
        }

        /// <summary>Prefab by "group/name", e.g. Kit("村庄/05_乡村面包房") or Kit("道具/01_阔叶树_a").</summary>
        public static GameObject Kit(string id)
        {
            string generatedPath = id switch
            {
                "村庄/13_铁箍木桶" => "Assets/Art/Models/Props/PixelPipe/Barrel.glb",
                "村庄/17_暖光街道灯柱" => "Assets/Art/Models/Props/PixelPipe/Lamp.glb",
                _ => null,
            };
            var g = generatedPath != null ? AssetDatabase.LoadAssetAtPath<GameObject>(generatedPath) : null;
            if (!g) g = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/{id}.prefab");
            if (!g) Debug.LogWarning("[Valley] missing kit piece " + id);
            return g;
        }
    }
}
