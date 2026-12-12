using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>The picket gate in the stone wall in front of the protagonist's house (handbook §565). The gate is part of the house's one big
    /// exterior mesh, so at runtime its triangles are cut out into their own mesh hung on a hinge pivot, the rest of the house (visual and
    /// collider) is rebuilt without them, and the leaf swings open inward when the player walks up to it and shuts when they leave.
    /// The leaf has a thin box collider that blocks while it is shut; open it is switched off. `-nogate` turns all of it off.</summary>
    public sealed class EchoHouseGate : MonoBehaviour
    {
        // all in House_Home local space (x across the facade, z towards the street, y up from the plot)
        static readonly Vector3 CutMin = new Vector3(-1.0f, -0.5f, 2.55f), CutMax = new Vector3(1.1f, 0.95f, 2.9f);
        static readonly Vector3 Hinge = new Vector3(-1.02f, 0f, 2.78f);   // the leaf's left edge, seen from the street
        static readonly int[] Subs = { 0, 9 };                            // the wood submeshes the pickets are in
        const float OpenAngle = 100f, OpenTime = 0.45f, NearOpen = 2.6f, NearClose = 3.6f;

        Transform root, pivot; EchoPlayer player; BoxCollider block; MeshRenderer body, leaf; Material[] bodyMats;
        Mesh leafMesh, ownedHouseMesh;
        float angle, want, matSync;

        public static void Boot()
        {
            if (FindFirstObjectByType<EchoHouseGate>()) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nogate") >= 0) return;
            new GameObject("HouseGate").AddComponent<EchoHouseGate>();
        }

        IEnumerator Start()
        {
            Transform model = null;
            while (!model)
            {
                yield return new WaitForSeconds(0.25f);
                var h = GameObject.Find("House_Home"); if (!h) continue; root = h.transform;
                var m = root.Find("Exterior/Model");
                var existingPivot = root.Find("GatePivot");
                var existingGate = existingPivot ? existingPivot.Find("Gate") : null;
                if (m && existingPivot && existingGate)
                {
                    body = m.GetComponent<MeshRenderer>();
                    leaf = existingGate.GetComponent<MeshRenderer>();
                    block = existingGate.GetComponent<BoxCollider>();
                    if (body && leaf && block)
                    {
                        pivot = existingPivot;
                        SyncMaterials();
                        Debug.Log("[Gate] attached prebaked GatePivot/Gate (0 runtime mesh/BakeMesh allocation)");
                        yield break;
                    }
                }
                var mf = m ? m.GetComponent<MeshFilter>() : null;
                if (mf && mf.sharedMesh && mf.sharedMesh.vertexCount > 1000 &&
                    (mf.sharedMesh.name.EndsWith("_HD2D", System.StringComparison.Ordinal) ||
                     mf.sharedMesh.name == "HouseHome_Ext_Body" || Time.timeSinceLevelLoad > 2.0f))
                    model = m;
            }
            yield return Build(model);
        }

        IEnumerator Build(Transform model)
        {
            var mf = model.GetComponent<MeshFilter>(); var mc = model.GetComponent<MeshCollider>(); body = model.GetComponent<MeshRenderer>();
            var src = mf.sharedMesh; var M = root.worldToLocalMatrix * model.localToWorldMatrix;
            var vs = src.vertices; var ns = src.normals; var ts = src.tangents; var uv = src.uv; var uv2 = src.uv2;
            var uv3 = new List<Vector4>(); src.GetUVs(3, uv3);
            var uv4 = new List<Vector4>(); src.GetUVs(4, uv4);
            bool hn = ns.Length == vs.Length, ht = ts.Length == vs.Length, hu = uv.Length == vs.Length, hu2 = uv2.Length == vs.Length, hu3 = uv3.Count == vs.Length, hu4 = uv4.Count == vs.Length;

            // 1. split the wanted submeshes' triangles into "gate" (centroid inside the cut box) and "rest"
            var gate = new List<int>[Subs.Length]; var rest = new int[Subs.Length][]; int count = 0;
            for (int k = 0; k < Subs.Length; k++)
            {
                var t = src.GetTriangles(Subs[k]); var g = new List<int>(); var r = new List<int>(t.Length);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    var c = (M.MultiplyPoint3x4(vs[t[i]]) + M.MultiplyPoint3x4(vs[t[i + 1]]) + M.MultiplyPoint3x4(vs[t[i + 2]])) / 3f;
                    bool inside = c.x > CutMin.x && c.x < CutMax.x && c.y > CutMin.y && c.y < CutMax.y && c.z > CutMin.z && c.z < CutMax.z;
                    var dst = inside ? g : r; dst.Add(t[i]); dst.Add(t[i + 1]); dst.Add(t[i + 2]);
                }
                gate[k] = g; rest[k] = r.ToArray(); count += g.Count / 3;
            }
            if (count == 0) { Debug.LogWarning("[Gate] no gate triangles found, leaving the house as it is"); Destroy(gameObject); yield break; }

            // 2. the leaf mesh: those triangles, vertices moved into hinge space
            var map = new Dictionary<int, int>(); var P = new List<Vector3>(); var N = new List<Vector3>(); var T = new List<Vector4>(); var U = new List<Vector2>(); var U2 = new List<Vector2>(); var U3 = new List<Vector4>(); var U4 = new List<Vector4>();
            leafMesh = new Mesh { name = "HouseGate_leaf", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            var tris = new List<int[]>();
            for (int k = 0; k < Subs.Length; k++)
            {
                var l = new int[gate[k].Count];
                for (int i = 0; i < l.Length; i++)
                {
                    int o = gate[k][i];
                    if (!map.TryGetValue(o, out int n))
                    {
                        n = P.Count; map[o] = n; P.Add(M.MultiplyPoint3x4(vs[o]) - Hinge);
                        if (hn) N.Add(M.MultiplyVector(ns[o]).normalized);
                        if (ht) { var d = M.MultiplyVector(new Vector3(ts[o].x, ts[o].y, ts[o].z)).normalized; T.Add(new Vector4(d.x, d.y, d.z, ts[o].w)); }
                        if (hu) U.Add(uv[o]); if (hu2) U2.Add(uv2[o]); if (hu3) U3.Add(uv3[o]); if (hu4) U4.Add(uv4[o]);
                    }
                    l[i] = n;
                }
                tris.Add(l);
            }
            leafMesh.SetVertices(P); if (hn) leafMesh.SetNormals(N); if (ht) leafMesh.SetTangents(T); if (hu) leafMesh.SetUVs(0, U); if (hu2) leafMesh.SetUVs(1, U2); if (hu3) leafMesh.SetUVs(3, U3); if (hu4) leafMesh.SetUVs(4, U4);
            leafMesh.subMeshCount = Subs.Length; for (int k = 0; k < Subs.Length; k++) leafMesh.SetTriangles(tris[k], k, false);
            leafMesh.RecalculateBounds();
            var leafBounds = leafMesh.bounds;
            leafMesh.UploadMeshData(true);

            // 3. the house without the gate: reuse the already-cloned _HD2D mesh in-place (avoiding a 2nd 183 MB copy!), cooked for physics off the main thread once
            bool canModifyInPlace = src.name.EndsWith("_HD2D", System.StringComparison.Ordinal);
            var rebuilt = canModifyInPlace ? src : Instantiate(src);
            if (!canModifyInPlace) { rebuilt.name = src.name + "_nogate"; ownedHouseMesh = rebuilt; }
            for (int k = 0; k < Subs.Length; k++) rebuilt.SetTriangles(rest[k], Subs[k], false);
            int id = rebuilt.GetInstanceID(); var opts = mc ? mc.cookingOptions : MeshColliderCookingOptions.None;
            var job = System.Threading.Tasks.Task.Run(() => Physics.BakeMesh(id, false, opts));
            while (!job.IsCompleted) yield return null;

            // 4. swap: rebuilt house, hinge pivot, leaf renderer, leaf blocker
            mf.sharedMesh = rebuilt; if (mc) mc.sharedMesh = rebuilt;
            rebuilt.UploadMeshData(true);
            pivot = new GameObject("GatePivot").transform; pivot.SetParent(root, false); pivot.localPosition = Hinge;
            var go = new GameObject("Gate"); go.transform.SetParent(pivot, false); go.layer = model.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = leafMesh; leaf = go.AddComponent<MeshRenderer>();
            leaf.shadowCastingMode = body.shadowCastingMode; leaf.receiveShadows = body.receiveShadows; leaf.lightProbeUsage = body.lightProbeUsage; leaf.reflectionProbeUsage = body.reflectionProbeUsage;
            SyncMaterials();
            block = go.AddComponent<BoxCollider>();
            block.center = new Vector3(leafBounds.center.x, 0.45f, leafBounds.center.z); block.size = new Vector3(leafBounds.size.x, 1.6f, Mathf.Max(leafBounds.size.z, 0.3f));
            Debug.Log($"[Gate] leaf built: {count} triangles, hinge {Hinge}");
        }

        void OnDestroy()
        {
            if (leafMesh) { Destroy(leafMesh); leafMesh = null; }
            if (ownedHouseMesh) { Destroy(ownedHouseMesh); ownedHouseMesh = null; }
        }

        /// <summary>Other runtime passes swap the house's materials (pixel textures, style unify); the leaf follows the body.</summary>
        void SyncMaterials()
        {
            var bm = body.sharedMaterials; var lm = new Material[Subs.Length];
            for (int k = 0; k < Subs.Length; k++) lm[k] = bm[Subs[k]];
            bool same = leaf.sharedMaterials.Length == lm.Length; if (same) { var cur = leaf.sharedMaterials; for (int k = 0; k < lm.Length; k++) if (cur[k] != lm[k]) same = false; }
            if (!same) leaf.sharedMaterials = lm;
        }

        void Update()
        {
            if (!pivot) return;
            if (!player) { player = FindFirstObjectByType<EchoPlayer>(); if (!player) return; }
            matSync -= Time.deltaTime; if (matSync <= 0f) { matSync = 1f; SyncMaterials(); }
            var p = root.InverseTransformPoint(player.transform.position);
            float dist = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(Hinge.x + 1.05f, Hinge.z));   // to the middle of the gap
            want = dist < (want > 0.5f ? NearClose : NearOpen) ? 1f : 0f;
            angle = Mathf.MoveTowards(angle, want, Time.deltaTime / OpenTime);
            float e = angle * angle * (3f - 2f * angle);
            pivot.localRotation = Quaternion.Euler(0f, OpenAngle * e, 0f);
            block.enabled = angle < 0.02f;   // while open (or opening) the way is free; it shuts only when fully closed
        }
    }
}
