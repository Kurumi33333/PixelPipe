using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>The scanned CC0 rocks and cliff faces from Poly Haven (Assets/Valley/Nature/*), made into prefabs under
    /// Assets/Valley/Prefabs/自然/: one mesh, origin at the bottom centre, real size baked in (scan metres times `Bake`), one URP Lit
    /// material per rock from its diffuse + normal map. Run: -executeMethod EchoDemo.Editor.NatureKit.BuildAll</summary>
    public static class NatureKit
    {
        const string Root = "Assets/Art/Models/Nature/PolyHaven", Group = "Nature";
        // name -> size multiplier: Poly Haven's small scans (a 17 cm stone, a 14 cm slab) become boulders of a metre or two
        static readonly (string name, float bake)[] Rocks =
        {
            ("rock_07", 7f), ("rock_09", 12f), ("stone_01", 10f), ("rock_moss_set_01", 1f), ("rock_moss_set_02", 1f), ("rock_face_01", 1f), ("rock_face_02", 1f),
        };

        [MenuItem("Echo/Legacy/Valley/Build Nature Kit")]
        public static void BuildAll()
        {
            AssetDatabase.Refresh();
            Directory.CreateDirectory($"{ValleyKit.PrefabRoot}/{Group}"); Directory.CreateDirectory($"{ValleyKit.MeshRoot}/{Group}"); Directory.CreateDirectory($"{ValleyKit.MatRoot}/{Group}");
            foreach (var (name, bake) in Rocks)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{Root}/{name}/{name}.gltf");
                if (!src) { Debug.LogWarning("[Nature] not imported " + name); continue; }
                var combine = new List<CombineInstance>(); var w2r = src.transform.worldToLocalMatrix;
                foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
                    for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                        combine.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = s, transform = w2r * mf.transform.localToWorldMatrix * Matrix4x4.Scale(Vector3.one * bake) });
                var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.CombineMeshes(combine.ToArray(), true, true);
                mesh.RecalculateBounds(); var b = mesh.bounds; var vs = mesh.vertices;
                for (int i = 0; i < vs.Length; i++) { vs[i].x -= b.center.x; vs[i].z -= b.center.z; vs[i].y -= b.min.y; }
                mesh.vertices = vs; mesh.RecalculateBounds();
                mesh = Simplify(mesh, Target(name)); mesh.name = name; mesh.RecalculateTangents(); mesh.UploadMeshData(false);
                var meshPath = $"{ValleyKit.MeshRoot}/{Group}/{name}.asset";
                var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (existingMesh)
                {
                    EditorUtility.CopySerialized(mesh, existingMesh);
                    EditorUtility.SetDirty(existingMesh);
                    Object.DestroyImmediate(mesh);
                    mesh = existingMesh;
                }
                else
                {
                    AssetDatabase.CreateAsset(mesh, meshPath);
                }

                var mat = Mat(name);
                var prefabPath = $"{ValleyKit.PrefabRoot}/{Group}/{name}.prefab";
                var go = new GameObject(name); go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                PrefabUtility.SaveAsPrefabAsset(go, prefabPath); Object.DestroyImmediate(go);
                Debug.Log($"[Nature] {name}: {mesh.triangles.Length / 3} tris, size {mesh.bounds.size}");
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>Triangle budget per scan: the normal map carries the fine detail, the silhouette needs far fewer than the raw 15 to 63 thousand.</summary>
        static int Target(string name) => name switch { "rock_face_01" or "rock_face_02" => 9000, "rock_moss_set_01" or "rock_moss_set_02" => 12000, "stone_01" => 6000, _ => 5000 };

        /// <summary>
        /// Watertight UV-seam-safe vertex clustering (§643):
        /// Positions & smooth normals are welded strictly by 3D spatial cell (XYZ only), while distinct UV islands
        /// keep separate UV indices referencing the exact same welded 3D position -> zero ripped UV seams & zero open cracks!
        /// </summary>
        static Mesh Simplify(Mesh m, int target)
        {
            var v = m.vertices; var uv = m.uv; var t = m.triangles;
            if (t.Length / 3 <= target) return m;
            float size = m.bounds.size.magnitude, lo = size / 3000f, hi = size / 3f;
            (List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t) best = default;
            for (int it = 0; it < 16; it++)
            {
                float cell = (lo + hi) * 0.5f;
                var spMap = new Dictionary<(int, int, int), int>();
                var spPos = new List<Vector3>();
                var spCnt = new List<int>();
                var spIdOfVert = new int[v.Length];

                var fullMap = new Dictionary<(int, int, int), int>();
                var ovSp = new List<int>();
                var ou = new List<Vector2>();
                var ouCnt = new List<int>();
                var idx = new int[v.Length];

                for (int i = 0; i < v.Length; i++)
                {
                    var skey = (Mathf.FloorToInt(v[i].x / cell), Mathf.FloorToInt(v[i].y / cell), Mathf.FloorToInt(v[i].z / cell));
                    if (!spMap.TryGetValue(skey, out var sid)) { sid = spPos.Count; spMap[skey] = sid; spPos.Add(Vector3.zero); spCnt.Add(0); }
                    spPos[sid] += v[i]; spCnt[sid]++; spIdOfVert[i] = sid;

                    var fkey = (sid, Mathf.FloorToInt(uv[i].x * 48f), Mathf.FloorToInt(uv[i].y * 48f));
                    if (!fullMap.TryGetValue(fkey, out var k)) { k = ovSp.Count; fullMap[fkey] = k; ovSp.Add(sid); ou.Add(Vector2.zero); ouCnt.Add(0); }
                    ou[k] += uv[i]; ouCnt[k]++; idx[i] = k;
                }

                for (int sid = 0; sid < spPos.Count; sid++) spPos[sid] /= spCnt[sid];
                var ov = new List<Vector3>(ovSp.Count);
                for (int k = 0; k < ovSp.Count; k++) { ov.Add(spPos[ovSp[k]]); ou[k] /= ouCnt[k]; }

                var ot = new List<int>();
                var spNorm = new Vector3[spPos.Count];
                for (int i = 0; i < t.Length; i += 3)
                {
                    int ia = idx[t[i]], ib = idx[t[i + 1]], ic = idx[t[i + 2]];
                    int sa = ovSp[ia], sb = ovSp[ib], sc = ovSp[ic];
                    if (sa == sb || sb == sc || sa == sc) continue;
                    ot.Add(ia); ot.Add(ib); ot.Add(ic);
                    var fn = Vector3.Cross(spPos[sb] - spPos[sa], spPos[sc] - spPos[sa]);
                    spNorm[sa] += fn; spNorm[sb] += fn; spNorm[sc] += fn;
                }
                for (int sid = 0; sid < spNorm.Length; sid++) spNorm[sid] = spNorm[sid].sqrMagnitude > 1e-12f ? spNorm[sid].normalized : Vector3.up;
                var on = new List<Vector3>(ovSp.Count);
                for (int k = 0; k < ovSp.Count; k++) on.Add(spNorm[ovSp[k]]);

                if (ot.Count / 3 > target) lo = cell; else { hi = cell; best = (ov, on, ou, ot); }
            }
            if (best.t == null) return m;
            var r = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            r.SetVertices(best.v); r.SetNormals(best.n); r.SetUVs(0, best.uv); r.SetTriangles(best.t, 0); r.RecalculateBounds(); return r;
        }

        public static void BakeMountainMaterialsInEditor()
        {
            Mat("rock_face_01");
            Mat("rock_face_02");
        }

        internal static Material Mat(string name)
        {
            var isCliff  = name.StartsWith("rock_face");
            var cliffD   = Resources.Load<Texture2D>(isCliff ? "EchoGround/mountain_rock_d" : "EchoGround/boulder_d");
            var cliffN   = Resources.Load<Texture2D>("EchoGround/boulder_n");
            var topD     = Resources.Load<Texture2D>("EchoGround/boulder_d");
            var topN     = Resources.Load<Texture2D>("EchoGround/boulder_n");
            var mossD    = Resources.Load<Texture2D>("EchoGround/moss_d");
            var mossN    = Resources.Load<Texture2D>("EchoGround/moss_n");
            var triSh    = Shader.Find("Echo/RockTriplanarLit");

            var p = $"{ValleyKit.MatRoot}/{Group}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            bool created = !m;
            if (created) m = new Material(triSh ? triSh : Shader.Find("Universal Render Pipeline/Lit")) { name = name, enableInstancing = true };
            else if (triSh) m.shader = triSh;

            if (triSh)
            {
                if (cliffD) m.SetTexture("_CliffMap", cliffD);
                if (cliffN) m.SetTexture("_CliffBump", cliffN);
                if (topD)   m.SetTexture("_TopMap", topD);
                if (topN)   m.SetTexture("_TopBump", topN);
                if (mossD)  m.SetTexture("_MossMap", mossD);
                if (mossN)  m.SetTexture("_MossBump", mossN);
                bool mossy = name.Contains("moss");
                m.SetColor("_Color", isCliff ? new Color(0.92f, 0.89f, 0.84f) : new Color(0.98f, 0.96f, 0.92f));
                m.SetFloat("_Scale", isCliff ? 10.5f : 3.2f);
                m.SetFloat("_BumpStrength", isCliff ? 0.55f : 1.05f);
                m.SetFloat("_AntiTiling", isCliff ? 1f : 0f);
                m.SetFloat("_MossMix", mossy ? 0.45f : 0.0f);
            }
            if (created) AssetDatabase.CreateAsset(m, p); else EditorUtility.SetDirty(m);
            return m;
        }

        [MenuItem("Echo/Legacy/Valley/Import Blender Watertight Rocks")]
        public static void ImportFromBlenderGlbs()
        {
            string srcDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../local/roof_fix/stageB_terraces/fixed_rocks"));
            const string tmpRel = "Assets/_TmpFixedRocks";
            Directory.CreateDirectory(tmpRel);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            try
            {
                foreach (var (name, _) in Rocks)
                {
                    string src = Path.Combine(srcDir, name + ".glb");
                    if (!File.Exists(src)) { Debug.LogWarning("[Nature] missing fixed glb: " + src); continue; }
                    string dst = $"{tmpRel}/{name}.glb";
                    File.Copy(src, dst, true);
                    AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceSynchronousImport);
                    var glb = AssetDatabase.LoadAssetAtPath<GameObject>(dst);
                    if (!glb) continue;
                    var mf = glb.GetComponentInChildren<MeshFilter>(true);
                    if (!mf || !mf.sharedMesh) continue;

                    // Bake child local transform (e.g. GltfImporter Y-up/180 alignment) cleanly matching Valley mesh space
                    var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                    var combine = new[] { new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = 0, transform = glb.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix } };
                    m.CombineMeshes(combine, true, true);
                    m.RecalculateBounds();
                    // Keep Blender's grounded y=0 origin intact so the -0.32*sz subterranean root skirt embeds cleanly below terrain!
                    var b = m.bounds; var vs = m.vertices;
                    for (int i = 0; i < vs.Length; i++) { vs[i].x -= b.center.x; vs[i].z -= b.center.z; }
                    m.vertices = vs; m.RecalculateBounds(); m.RecalculateTangents(); m.UploadMeshData(false);

                    var meshPath = $"{ValleyKit.MeshRoot}/{Group}/{name}.asset";
                    var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    if (existingMesh) { EditorUtility.CopySerialized(m, existingMesh); EditorUtility.SetDirty(existingMesh); Object.DestroyImmediate(m); m = existingMesh; }
                    else AssetDatabase.CreateAsset(m, meshPath);

                    var mat = Mat(name);
                    var go = new GameObject(name); go.AddComponent<MeshFilter>().sharedMesh = m; go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    PrefabUtility.SaveAsPrefabAsset(go, $"{ValleyKit.PrefabRoot}/{Group}/{name}.prefab");
                    Object.DestroyImmediate(go);
                    Debug.Log($"[Nature/Blender] {name}: tris={m.triangles.Length / 3} bounds={m.bounds.size}");
                }
                AssetDatabase.SaveAssets();
            }
            finally
            {
                AssetDatabase.DeleteAsset(tmpRel);
                AssetDatabase.Refresh();
            }
        }
    }
}
