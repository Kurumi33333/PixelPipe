using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo.Editor
{
    /// <summary>Offline zero-clone pre-baker for House_Home (Rudy's childhood cottage).
    /// Strips courtyard ghost trees and studio base slab, splits the animated front picket gate,
    /// computes _ECHO_MATTILES tangents + UV3/UV4 once offline, compacts unused vertices (~300k removed),
    /// packs attributes to 52 B/vert (Float16 for Tangent/UV0/UV3/UV4), sets m_IsReadable = false,
    /// generates a lightweight ground-level MeshCollider, and persists everything into Assets/Valley/House/Baked/
    /// so Play Mode has 0 MB VertexData cloning and 0 runtime Physics.BakeMesh spikes.</summary>
    public static class EchoHouseBaker
    {
        const string ScenePath = "Assets/Valley/Valley.unity";
        const string SrcExtMeshPath = "Assets/Valley/House/RudyHouse_upright.asset";
        const string SrcIntGlbPath = "Assets/Valley/House/鲁迪童年住宅_一层剖切.glb";
        const string BakedDir = "Assets/Valley/House/Baked";

        const string OutBodyPath = BakedDir + "/HouseHome_Ext_Body.asset";
        const string OutLeafPath = BakedDir + "/HouseHome_Ext_GateLeaf.asset";
        const string OutColPath = BakedDir + "/HouseHome_Ext_Collider.asset";
        const string OutIntPath = BakedDir + "/HouseHome_Int_HD2D.asset";

        // Must match EchoHouseGate constants exactly
        static readonly Vector3 CutMin = new Vector3(-1.0f, -0.5f, 2.55f);
        static readonly Vector3 CutMax = new Vector3(1.1f, 0.95f, 2.9f);
        static readonly Vector3 Hinge = new Vector3(-1.02f, 0f, 2.78f);
        static readonly int[] GateSubs = { 0, 9 };

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct CompactHouseVertex
        {
            public Vector3 pos;
            public Vector3 norm;
            public ushort tx, ty, tz, tw;
            public ushort u0x, u0y;
            public ushort u3x, u3y, u3z, u3w;
            public ushort u4x, u4y, u4z, u4w;
        }

        static readonly VertexAttributeDescriptor[] CompactLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float16, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.Float16, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord4, VertexAttributeFormat.Float16, 4),
        };

        [MenuItem("Echo/Legacy/Valley/Bake House_Home (Zero-Clone HD-2D)")]
        public static void Bake()
        {
            EnsureDir(BakedDir);

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var houseHome = GameObject.Find("House_Home");
            if (!houseHome) { Debug.LogError("[EchoHouseBaker] Missing House_Home in Valley.unity"); return; }

            var extTr = houseHome.transform.Find("Exterior");
            var modelTr = extTr ? extTr.Find("Model") : null;
            var intTr = houseHome.transform.Find("Interior");
            if (!modelTr) { Debug.LogError("[EchoHouseBaker] Missing House_Home/Exterior/Model"); return; }

            if (PrefabUtility.IsPartOfPrefabInstance(modelTr.gameObject))
            {
                var rootPrefab = PrefabUtility.GetNearestPrefabInstanceRoot(modelTr.gameObject);
                if (rootPrefab) PrefabUtility.UnpackPrefabInstance(rootPrefab, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }
            if (intTr && PrefabUtility.IsPartOfPrefabInstance(intTr.gameObject))
            {
                var rootPrefab = PrefabUtility.GetNearestPrefabInstanceRoot(intTr.gameObject);
                if (rootPrefab) PrefabUtility.UnpackPrefabInstance(rootPrefab, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }

            var srcExt = AssetDatabase.LoadAssetAtPath<Mesh>(SrcExtMeshPath);
            if (!srcExt || !srcExt.isReadable || srcExt.subMeshCount != 51)
            {
                Debug.LogError($"[EchoHouseBaker] Invalid source exterior mesh at {SrcExtMeshPath} (loaded={(bool)srcExt}, readable={srcExt && srcExt.isReadable}, subMeshes={(srcExt ? srcExt.subMeshCount : 0)})");
                return;
            }

            int srcVertCount = srcExt.vertexCount;
            long srcExtAssetBytes = new FileInfo(Path.GetFullPath(SrcExtMeshPath)).Length;

            // 1. Build working exterior copy in memory and compute _ECHO_MATTILES UV3/UV4 + Tangents
            var workExt = UnityEngine.Object.Instantiate(srcExt);
            workExt.name = "WorkExtTemp";
            EchoTownMaterials.PopulateHouseHomeTileStreams(workExt, houseHome.transform, modelTr, isInterior: false);

            var vs = workExt.vertices;
            var ns = workExt.normals;
            var ts = workExt.tangents;
            var uv0 = workExt.uv;
            var uv3 = new List<Vector4>(srcVertCount); workExt.GetUVs(3, uv3);
            var uv4 = new List<Vector4>(srcVertCount); workExt.GetUVs(4, uv4);

            Matrix4x4 toHome = houseHome.transform.worldToLocalMatrix * modelTr.localToWorldMatrix;

            // 2. Filter ghost trees/slab and split gate triangles from body triangles in a single pass
            var bodySubTris = new List<int>[51];
            var gateSubTris = new List<int>[GateSubs.Length];
            for (int i = 0; i < GateSubs.Length; i++) gateSubTris[i] = new List<int>(1024);
            var colliderTris = new List<int>(srcExt.triangles.Length / 4);

            Vector2 t0 = new Vector2(-8.85f, -8.20f);
            Vector2 t1 = new Vector2(9.10f, -6.05f);
            Vector2 t2 = new Vector2(8.10f, -8.65f);

            int keptExtTris = 0;
            int gateTriCount = 0;

            for (int sub = 0; sub < 51; sub++)
            {
                if (sub == 25)
                {
                    bodySubTris[sub] = new List<int>(0);
                    continue;
                }

                var raw = workExt.GetTriangles(sub);
                var kept = new List<int>(raw.Length);
                int gateSlot = Array.IndexOf(GateSubs, sub);
                bool isCanopySub = sub >= 27 && sub <= 32;
                bool isWoodGateSub = sub == 0 || sub == 9;
                bool skipColliderSub = (sub >= 13 && sub <= 23) || isCanopySub;

                for (int i = 0; i + 2 < raw.Length; i += 3)
                {
                    int i0 = raw[i], i1 = raw[i + 1], i2 = raw[i + 2];
                    Vector3 cMesh = (vs[i0] + vs[i1] + vs[i2]) * (1f / 3f);

                    if (isCanopySub)
                    {
                        bool isCourtyardCanopy = cMesh.y > 0.85f && Mathf.Abs(cMesh.x) > 5.4f && cMesh.z < -4.0f;
                        if (isCourtyardCanopy) continue;
                    }
                    else if (isWoodGateSub)
                    {
                        Vector2 xz = new Vector2(cMesh.x, cMesh.z);
                        bool highBranch = cMesh.y > 2.62f && Mathf.Abs(cMesh.x) > 6.2f && cMesh.z < -4.5f;
                        bool leftGhostTrunk = cMesh.y > 0.05f && (xz - t0).sqrMagnitude < 0.75f;
                        bool rightGhostTrunk = cMesh.y > 0.05f && ((xz - t1).sqrMagnitude < 0.18f || (xz - t2).sqrMagnitude < 0.16f);
                        if (highBranch || leftGhostTrunk || rightGhostTrunk) continue;
                    }

                    Vector3 cHome = toHome.MultiplyPoint3x4(cMesh);
                    if (gateSlot >= 0 &&
                        cHome.x > CutMin.x && cHome.x < CutMax.x &&
                        cHome.y > CutMin.y && cHome.y < CutMax.y &&
                        cHome.z > CutMin.z && cHome.z < CutMax.z)
                    {
                        gateSubTris[gateSlot].Add(i0);
                        gateSubTris[gateSlot].Add(i1);
                        gateSubTris[gateSlot].Add(i2);
                        gateTriCount++;
                        continue;
                    }

                    kept.Add(i0);
                    kept.Add(i1);
                    kept.Add(i2);
                    keptExtTris++;

                    if (!skipColliderSub)
                    {
                        Vector3 p0H = toHome.MultiplyPoint3x4(vs[i0]);
                        Vector3 p1H = toHome.MultiplyPoint3x4(vs[i1]);
                        Vector3 p2H = toHome.MultiplyPoint3x4(vs[i2]);
                        float minY = Mathf.Min(p0H.y, Mathf.Min(p1H.y, p2H.y));
                        float maxY = Mathf.Max(p0H.y, Mathf.Max(p1H.y, p2H.y));
                        if (minY < 3.6f && maxY > -0.6f)
                        {
                            colliderTris.Add(i0);
                            colliderTris.Add(i1);
                            colliderTris.Add(i2);
                        }
                    }
                }

                bodySubTris[sub] = kept;
            }

            // 3. Compact & save Exterior Body mesh (52B/vert, m_IsReadable = false)
            var bodyMesh = BuildCompactMesh("HouseHome_Ext_Body", srcVertCount, vs, ns, ts, uv0, uv3, uv4, bodySubTris, null);
            SaveNonReadableMeshAsset(bodyMesh, OutBodyPath);

            // 4. Compact & save Gate Leaf mesh in Hinge local space (m_IsReadable = false)
            var gateMesh = BuildCompactMesh("HouseHome_Ext_GateLeaf", srcVertCount, vs, ns, ts, uv0, uv3, uv4, gateSubTris,
                idx =>
                {
                    Vector3 p = toHome.MultiplyPoint3x4(vs[idx]) - Hinge;
                    Vector3 n = (idx < ns.Length ? toHome.MultiplyVector(ns[idx]).normalized : Vector3.up);
                    Vector4 t4 = idx < ts.Length ? ts[idx] : new Vector4(1f, 0f, 0f, 1f);
                    Vector3 tv = toHome.MultiplyVector(new Vector3(t4.x, t4.y, t4.z));
                    tv = tv.sqrMagnitude > 1e-6f ? tv.normalized : Vector3.right;
                    return (p, n, new Vector4(tv.x, tv.y, tv.z, t4.w));
                });
            SaveNonReadableMeshAsset(gateMesh, OutLeafPath);
            Bounds leafBounds = gateMesh.bounds;

            // 5. Build & save lightweight Ground Collider mesh (12B Position-only vertices, m_IsReadable = false)
            var colMesh = BuildPositionOnlyColliderMesh("HouseHome_Ext_Collider", srcVertCount, vs, colliderTris);
            SaveNonReadableMeshAsset(colMesh, OutColPath);

            // Wire Exterior/Model MeshFilter & MeshCollider
            var extMf = modelTr.GetComponent<MeshFilter>();
            var extMr = modelTr.GetComponent<MeshRenderer>();
            var extMc = modelTr.GetComponent<MeshCollider>();
            if (extMf)
            {
                extMf.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(OutBodyPath);
                EditorUtility.SetDirty(extMf);
                PrefabUtility.RecordPrefabInstancePropertyModifications(extMf);
            }
            if (extMc)
            {
                extMc.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(OutColPath);
                EditorUtility.SetDirty(extMc);
                PrefabUtility.RecordPrefabInstancePropertyModifications(extMc);
            }

            // Wire or replace GatePivot/Gate under House_Home
            var oldPivot = houseHome.transform.Find("GatePivot");
            if (oldPivot) UnityEngine.Object.DestroyImmediate(oldPivot.gameObject);
            var pivotGo = new GameObject("GatePivot");
            pivotGo.transform.SetParent(houseHome.transform, false);
            pivotGo.transform.localPosition = Hinge;
            var gateGo = new GameObject("Gate");
            gateGo.transform.SetParent(pivotGo.transform, false);
            gateGo.layer = modelTr.gameObject.layer;
            gateGo.AddComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(OutLeafPath);
            var gateMr = gateGo.AddComponent<MeshRenderer>();
            if (extMr)
            {
                gateMr.shadowCastingMode = extMr.shadowCastingMode;
                gateMr.receiveShadows = extMr.receiveShadows;
                gateMr.lightProbeUsage = extMr.lightProbeUsage;
                gateMr.reflectionProbeUsage = extMr.reflectionProbeUsage;
                var bm = extMr.sharedMaterials;
                var lm = new Material[GateSubs.Length];
                for (int i = 0; i < GateSubs.Length; i++)
                    if (bm != null && GateSubs[i] < bm.Length) lm[i] = bm[GateSubs[i]];
                gateMr.sharedMaterials = lm;
            }
            var box = gateGo.AddComponent<BoxCollider>();
            box.center = new Vector3(leafBounds.center.x, 0.45f, leafBounds.center.z);
            box.size = new Vector3(leafBounds.size.x, 1.6f, Mathf.Max(leafBounds.size.z, 0.3f));

            // 6. Bake Interior mesh if present
            int intSrcVerts = 0, intBakedVerts = 0;
            if (intTr)
            {
                var intSrc = AssetDatabase.LoadAllAssetsAtPath(SrcIntGlbPath).OfType<Mesh>().FirstOrDefault();
                var intMf = intTr.GetComponent<MeshFilter>();
                var intMc = intTr.GetComponent<MeshCollider>();
                if (intSrc && intMf)
                {
                    intSrcVerts = intSrc.vertexCount;
                    var workInt = UnityEngine.Object.Instantiate(intSrc);
                    workInt.name = "WorkIntTemp";
                    EchoTownMaterials.PopulateHouseHomeTileStreams(workInt, houseHome.transform, intTr, isInterior: true);

                    var ivs = workInt.vertices;
                    var ins = workInt.normals;
                    var its = workInt.tangents;
                    var iuv0 = workInt.uv;
                    var iuv3 = new List<Vector4>(intSrcVerts); workInt.GetUVs(3, iuv3);
                    var iuv4 = new List<Vector4>(intSrcVerts); workInt.GetUVs(4, iuv4);
                    var iSubs = new List<int>[workInt.subMeshCount];
                    for (int s = 0; s < workInt.subMeshCount; s++) iSubs[s] = new List<int>(workInt.GetTriangles(s));

                    var bakedInt = BuildCompactMesh("HouseHome_Int_HD2D", intSrcVerts, ivs, ins, its, iuv0, iuv3, iuv4, iSubs, null);
                    intBakedVerts = bakedInt.vertexCount;
                    SaveNonReadableMeshAsset(bakedInt, OutIntPath);

                    var savedInt = AssetDatabase.LoadAssetAtPath<Mesh>(OutIntPath);
                    intMf.sharedMesh = savedInt;
                    EditorUtility.SetDirty(intMf);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(intMf);
                    if (intMc)
                    {
                        intMc.sharedMesh = savedInt;
                        EditorUtility.SetDirty(intMc);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(intMc);
                    }
                    UnityEngine.Object.DestroyImmediate(workInt);
                }
            }

            UnityEngine.Object.DestroyImmediate(workExt);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            srcExt = null;
            EditorUtility.UnloadUnusedAssetsImmediate(true);
            GC.Collect();

            long extBodyBytes = FileSize(OutBodyPath);
            long extColBytes = FileSize(OutColPath);
            long leafBytes = FileSize(OutLeafPath);
            long intBytes = FileSize(OutIntPath);

            Debug.Log(
                $"[EchoHouseBaker] COMPLETE | " +
                $"ExtSource={srcVertCount} verts ({srcExtAssetBytes / (1024f * 1024f):F2} MB) -> " +
                $"Body={bodyMesh.vertexCount} verts / {keptExtTris} tris ({extBodyBytes / (1024f * 1024f):F2} MB, m_IsReadable=0) + " +
                $"Gate={gateMesh.vertexCount} verts / {gateTriCount} tris ({leafBytes / 1024f:F1} KB) + " +
                $"Col={colMesh.vertexCount} verts / {colliderTris.Count / 3} tris ({extColBytes / (1024f * 1024f):F2} MB) | " +
                $"Int={intSrcVerts}->{intBakedVerts} verts ({intBytes / (1024f * 1024f):F2} MB)");
        }

        static Mesh BuildCompactMesh(
            string name,
            int srcVertCount,
            Vector3[] vs,
            Vector3[] ns,
            Vector4[] ts,
            Vector2[] uv0,
            List<Vector4> uv3,
            List<Vector4> uv4,
            List<int>[] subTris,
            Func<int, (Vector3 pos, Vector3 norm, Vector4 tan)> transformVertex)
        {
            var remap = new int[srcVertCount];
            Array.Fill(remap, -1);
            var usedIndices = new List<int>(srcVertCount);

            for (int s = 0; s < subTris.Length; s++)
            {
                var tris = subTris[s];
                for (int i = 0; i < tris.Count; i++)
                {
                    int v = tris[i];
                    if (remap[v] < 0)
                    {
                        remap[v] = usedIndices.Count;
                        usedIndices.Add(v);
                    }
                }
            }

            int newCount = usedIndices.Count;
            var packed = new CompactHouseVertex[newCount];
            for (int i = 0; i < newCount; i++)
            {
                int o = usedIndices[i];
                Vector3 p = vs[o];
                Vector3 n = o < ns.Length ? ns[o] : Vector3.up;
                Vector4 t = o < ts.Length ? ts[o] : new Vector4(1f, 0f, 0f, 1f);
                if (transformVertex != null) (p, n, t) = transformVertex(o);

                Vector2 u0 = o < uv0.Length ? uv0[o] : Vector2.zero;
                Vector4 u3 = o < uv3.Count ? uv3[o] : Vector4.zero;
                Vector4 u4 = o < uv4.Count ? uv4[o] : Vector4.zero;

                packed[i] = new CompactHouseVertex
                {
                    pos = p,
                    norm = n,
                    tx = Mathf.FloatToHalf(t.x),
                    ty = Mathf.FloatToHalf(t.y),
                    tz = Mathf.FloatToHalf(t.z),
                    tw = Mathf.FloatToHalf(t.w),
                    u0x = Mathf.FloatToHalf(u0.x),
                    u0y = Mathf.FloatToHalf(u0.y),
                    u3x = Mathf.FloatToHalf(u3.x),
                    u3y = Mathf.FloatToHalf(u3.y),
                    u3z = Mathf.FloatToHalf(u3.z),
                    u3w = Mathf.FloatToHalf(u3.w),
                    u4x = Mathf.FloatToHalf(u4.x),
                    u4y = Mathf.FloatToHalf(u4.y),
                    u4z = Mathf.FloatToHalf(u4.z),
                    u4w = Mathf.FloatToHalf(u4.w),
                };
            }

            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertexBufferParams(newCount, CompactLayout);
            mesh.SetVertexBufferData(packed, 0, 0, newCount);
            mesh.subMeshCount = subTris.Length;

            for (int s = 0; s < subTris.Length; s++)
            {
                var raw = subTris[s];
                var arr = new int[raw.Count];
                for (int i = 0; i < raw.Count; i++) arr[i] = remap[raw[i]];
                mesh.SetTriangles(arr, s, false);
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildPositionOnlyColliderMesh(string name, int srcVertCount, Vector3[] vs, List<int> tris)
        {
            var remap = new int[srcVertCount];
            Array.Fill(remap, -1);
            var verts = new List<Vector3>(tris.Count / 2);
            var idx = new int[tris.Count];
            for (int i = 0; i < tris.Count; i++)
            {
                int o = tris[i];
                int n = remap[o];
                if (n < 0)
                {
                    n = verts.Count;
                    remap[o] = n;
                    verts.Add(vs[o]);
                }
                idx[i] = n;
            }
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(idx, 0, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void SaveNonReadableMeshAsset(Mesh mesh, string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath))
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(mesh, assetPath);
            var so = new SerializedObject(mesh);
            var prop = so.FindProperty("m_IsReadable");
            if (prop != null)
            {
                prop.boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(mesh);
        }

        static void EnsureDir(string assetDir)
        {
            var parts = assetDir.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        static long FileSize(string assetPath)
        {
            string full = Path.GetFullPath(assetPath);
            return File.Exists(full) ? new FileInfo(full).Length : 0L;
        }
    }
}
