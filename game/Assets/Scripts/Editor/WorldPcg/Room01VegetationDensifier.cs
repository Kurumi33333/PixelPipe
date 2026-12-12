using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Adds lush, performance-lean HD-2D vegetation density to Room01_HomeHomestead without touching
    /// terrain generation: 2 merged meshes (Swaying2D_GrassCards_Dense + Swaying2D_FlowerCards_Dense = +2 Draw Calls)
    /// plus curated foreground/terrace shrubs and far-horizon pine silhouettes via EchoHd2dTrees.
    /// </summary>
    public static class Room01VegetationDensifier
    {
        private const string GrassMatPath = "Assets/Valley/Pcg/Rooms/Room01_GrassCardsMat.mat";
        private const string FlowerMatPath = "Assets/Valley/Pcg/Rooms/Room01_FlowerCardsMat.mat";
        private const string DenseGrassMeshPath = "Assets/Valley/Pcg/Rooms/LightingLab/Room01_GrassCardsDenseMesh.asset";
        private const string DenseFlowerMeshPath = "Assets/Valley/Pcg/Rooms/LightingLab/Room01_FlowerCardsDenseMesh.asset";

        private sealed class Bucket
        {
            public readonly List<Vector3> verts = new List<Vector3>();
            public readonly List<Vector3> norms = new List<Vector3>();
            public readonly List<Vector2> uvs = new List<Vector2>();
            public readonly List<Color32> colors = new List<Color32>();
            public readonly List<int> tris = new List<int>();
        }

        [MenuItem("Echo/Lighting/Environment/Densify Room 01 Vegetation & Far Pines")]
        public static void DensifyRoom01Vegetation()
        {
            var gridRoot = GameObject.Find("[GridRoom_Room01_HomeHomestead]");
            if (!gridRoot) { Debug.LogError("[VegDensifier] Room 01 root not found."); return; }

            var midRoot = gridRoot.transform.Find("04_MidPropsAndClusters");
            var bgRoot = gridRoot.transform.Find("05_BackgroundAndHorizon");
            var grassMat = AssetDatabase.LoadAssetAtPath<Material>(GrassMatPath);
            var flowerMat = AssetDatabase.LoadAssetAtPath<Material>(FlowerMatPath);
            if (!midRoot || !bgRoot || !grassMat || !flowerMat) return;

            var grassTex = grassMat.mainTexture as Texture2D;
            var flowerTex = flowerMat.mainTexture as Texture2D;
            int grassVars = grassTex ? Mathf.Max(1, grassTex.width / Mathf.Max(1, grassTex.height)) : 4;
            int flowerVars = flowerTex ? Mathf.Max(1, flowerTex.width / Mathf.Max(1, flowerTex.height)) : 4;

            var grassB = new Bucket();
            var flowerB = new Bucket();
            var rng = new System.Random(20261211);

            // 1. Dense multi-height grass & wildflower scatter across foreground, terrace shoulders, and far upper meadow
            Vector2 campfirePos = new Vector2(-4.2f, 10.6f);
            Vector2 heroPos = new Vector2(-1.0f, 11.4f);

            // A) Foreground & mid meadow lush clusters (-30% density vs v1: 1680)
            ScatterZone(grassB, flowerB, grassVars, flowerVars, rng, -14.5f, 14.5f, 2.2f, 15.2f, 1680, 0.09f, campfirePos, heroPos, 0.28f, 0.52f, 0.22f, 0.40f);
            // B) Terrace stone wall foot & upper lip (-30% density: 665)
            ScatterZone(grassB, flowerB, grassVars, flowerVars, rng, -13.5f, 14.5f, 15.2f, 21.5f, 665, 0.10f, campfirePos, heroPos, 0.30f, 0.54f, 0.24f, 0.42f);
            // C) Upper glade & far valley slope (-30% density: 1155)
            ScatterZone(grassB, flowerB, grassVars, flowerVars, rng, -15.5f, 15.5f, 21.5f, 35.2f, 1155, 0.10f, campfirePos, heroPos, 0.32f, 0.56f, 0.24f, 0.44f);

            // D) Curated wildflower pockets (-30% count per pocket: 10)
            Vector2[] flowerCenters =
            {
                new Vector2(-6.2f, 8.6f), new Vector2(-2.2f, 8.2f), new Vector2(2.6f, 9.2f),
                new Vector2(7.8f, 11.6f), new Vector2(9.2f, 14.2f), new Vector2(-7.8f, 15.8f),
                new Vector2(3.8f, 16.5f), new Vector2(-3.2f, 23.8f), new Vector2(4.4f, 24.5f),
                new Vector2(-6.8f, 28.5f), new Vector2(6.5f, 29.2f)
            };
            foreach (var fc in flowerCenters)
            {
                for (int k = 0; k < 10; k++)
                {
                    float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float r = (float)(rng.NextDouble() * 1.9);
                    float wx = fc.x + Mathf.Cos(a) * r;
                    float wz = fc.y + Mathf.Sin(a) * r;
                    if (IsBlockedPoint(wx, wz, campfirePos, heroPos, allowShoulder: true)) continue;
                    if (!TryRaycastGround(wx, wz, out float gy, out Vector3 nrm) || nrm.y < 0.72f) continue;
                    float w = Mathf.Lerp(0.24f, 0.38f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(0.20f, 0.34f, (float)rng.NextDouble());
                    EmitCardAndShadow(flowerB, wx, gy - 0.03f, wz, w, h, flowerVars, rng);
                }
            }

            CreateOrUpdateMergedObject("Swaying2D_GrassCards_Dense", grassB, grassMat, DenseGrassMeshPath, midRoot);
            CreateOrUpdateMergedObject("Swaying2D_FlowerCards_Dense", flowerB, flowerMat, DenseFlowerMeshPath, midRoot);

            // 2. Curated HD-2D shrubs & far-horizon pine silhouettes (using existing EchoHd2dTrees system)
            CleanupOldDenseAnchors(midRoot);
            CleanupOldDenseAnchors(bgRoot);

            // Curated shrubs (-30%: 10 clean framing & terrace accents)
            var shrubs = new (string name, float x, float z, float s)[]
            {
                ("RoomTree_shrub_Dense_FgR1",  9.8f,  3.4f,  0.80f),
                ("RoomTree_shrub_Dense_FgR2", 11.4f,  4.8f,  0.74f),
                ("RoomTree_shrub_Dense_FgL1", -9.6f,  3.2f, -0.70f),
                ("RoomTree_shrub_Dense_FgL2", -11.4f, 4.6f,  0.76f),
                ("RoomTree_shrub_Dense_Mid1", -8.2f, 14.5f,  0.52f),
                ("RoomTree_shrub_Dense_Mid3",  4.2f, 16.8f,  0.50f),
                ("RoomTree_shrub_Dense_Mid5", 11.2f, 14.8f,  0.52f),
                ("RoomTree_shrub_Dense_Up1",  -6.4f, 22.8f,  0.56f),
                ("RoomTree_shrub_Dense_Up2",   3.2f, 22.4f, -0.52f),
                ("RoomTree_shrub_Dense_Up4",   5.6f, 27.6f,  0.58f),
            };
            foreach (var sh in shrubs) SpawnTreeAnchor(midRoot, sh.name, sh.x, sh.z, sh.s);

            // Far-horizon pine & cedar silhouettes flanking the upper dirt trail (emerge from >36.5m blue aerial mist!)
            var farTrees = new (string name, float x, float z, float s)[]
            {
                ("RoomTree_pine_Dense_Far1",  -6.2f, 33.4f,  1.15f),
                ("RoomTree_cedar_Dense_Far2", -9.4f, 31.8f, -1.08f),
                ("RoomTree_pine_Dense_Far3",   3.6f, 34.2f, -1.18f),
                ("RoomTree_pine_Dense_Far4",   7.8f, 32.6f,  1.12f),
                ("RoomTree_cedar_Dense_Far5", -3.4f, 35.6f,  1.02f),
            };
            foreach (var ft in farTrees) SpawnTreeAnchor(bgRoot, ft.name, ft.x, ft.z, ft.s);

            RebuildHd2dTrees();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();

            Debug.Log($"[VegDensifier] Done | DenseGrassTris={grassB.tris.Count / 3} | DenseFlowerTris={flowerB.tris.Count / 3} | Shrubs={shrubs.Length} | FarPines={farTrees.Length}");
        }

        private static void ScatterZone(
            Bucket grassB, Bucket flowerB, int grassVars, int flowerVars, System.Random rng,
            float minX, float maxX, float minZ, float maxZ, int attempts, float flowerChance,
            Vector2 campfirePos, Vector2 heroPos, float wMin, float wMax, float hMin, float hMax)
        {
            for (int i = 0; i < attempts; i++)
            {
                float wx = Mathf.Lerp(minX, maxX, (float)rng.NextDouble());
                float wz = Mathf.Lerp(minZ, maxZ, (float)rng.NextDouble());
                if (IsBlockedPoint(wx, wz, campfirePos, heroPos, allowShoulder: false)) continue;
                if (!TryRaycastGround(wx, wz, out float gy, out Vector3 nrm)) continue;
                if (nrm.y < 0.78f) continue; // skip steep cliff faces

                bool isFlower = rng.NextDouble() < flowerChance;
                float w = Mathf.Lerp(isFlower ? 0.22f : wMin, isFlower ? 0.34f : wMax, (float)rng.NextDouble());
                float h = Mathf.Lerp(isFlower ? 0.18f : hMin, isFlower ? 0.30f : hMax, (float)rng.NextDouble());
                EmitCardAndShadow(isFlower ? flowerB : grassB, wx, gy - 0.03f, wz, w, h, isFlower ? flowerVars : grassVars, rng);
            }
        }

        private static bool IsBlockedPoint(float wx, float wz, Vector2 campfirePos, Vector2 heroPos, bool allowShoulder)
        {
            var p = new Vector2(wx, wz);
            if (Vector2.Distance(p, campfirePos) < 1.85f) return true;
            if (Vector2.Distance(p, heroPos) < 1.25f) return true;
            // Keep left cottage footprint & cobblestone apron clean
            if (wx < -8.2f && wz > 9.0f && wz < 17.5f) return true;
            // Respect dirt road spline (allow sparse border grass right on the shoulder)
            if (GridRoomMeshBuilder.TrySampleRoom01RoadSpline(p, out float sDist, out _, out float effHalfW))
            {
                float margin = allowShoulder ? 0.88f : 0.96f;
                if (Mathf.Abs(sDist) < effHalfW * margin) return true;
            }
            return false;
        }

        private static bool TryRaycastGround(float wx, float wz, out float y, out Vector3 normal)
        {
            if (Physics.Raycast(new Vector3(wx, 18f, wz), Vector3.down, out var hit, 32f, ~0, QueryTriggerInteraction.Ignore))
            {
                string n = hit.collider.name;
                if (n.Contains("GridStageMesh") || n.Contains("Terrace") || n.Contains("DistantValleyTerrain"))
                {
                    y = hit.point.y;
                    normal = hit.normal;
                    return true;
                }
            }
            y = 0f; normal = Vector3.up;
            return false;
        }

        private static void EmitCardAndShadow(Bucket b, float x, float y, float z, float w, float h, int variants, System.Random rng)
        {
            int varIdx = rng.Next(variants);
            float du = 1f / variants;
            float ua = varIdx * du + 0.002f;
            float ub = (varIdx + 1) * du - 0.002f;
            if (rng.NextDouble() < 0.5) { float tmp = ua; ua = ub; ub = tmp; }

            float ang = (float)(rng.NextDouble() * 0.50 - 0.25);
            byte rCol = (byte)Mathf.Clamp(175 + rng.Next(65), 0, 255);
            byte gCol = (byte)Mathf.Clamp(205 + rng.Next(50), 0, 255);
            byte bCol = (byte)Mathf.Clamp(155 + rng.Next(60), 0, 255);
            byte aCol = (byte)Mathf.Clamp(120 + rng.Next(135), 0, 255);
            var col = new Color32(rCol, gCol, bCol, aCol);

            float dx = Mathf.Cos(ang) * w * 0.5f;
            float dz = Mathf.Sin(ang) * w * 0.5f;
            var nrm = new Vector3(Mathf.Sin(ang), 0f, -Mathf.Cos(ang));

            int o = b.verts.Count;
            b.verts.Add(new Vector3(x - dx, y, z - dz));
            b.verts.Add(new Vector3(x + dx, y, z + dz));
            b.verts.Add(new Vector3(x - dx, y + h, z - dz));
            b.verts.Add(new Vector3(x + dx, y + h, z + dz));
            for (int i = 0; i < 4; i++) { b.norms.Add(nrm); b.colors.Add(col); }
            b.uvs.Add(new Vector2(ua, 0f)); b.uvs.Add(new Vector2(ub, 0f));
            b.uvs.Add(new Vector2(ua, 1f)); b.uvs.Add(new Vector2(ub, 1f));
            AddQuadTris(b.tris, o);

            int so = b.verts.Count;
            float gy = y + 0.05f;
            float hw = w * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                b.verts.Add(new Vector3(x, gy, z));
                b.norms.Add(new Vector3((i & 1) == 0 ? -hw : hw, h, 0f));
                b.colors.Add(col);
            }
            b.uvs.Add(new Vector2(ua, -0.02f)); b.uvs.Add(new Vector2(ub, -0.02f));
            b.uvs.Add(new Vector2(ua, -1f)); b.uvs.Add(new Vector2(ub, -1f));
            AddQuadTris(b.tris, so);
        }

        private static void AddQuadTris(List<int> tris, int o)
        {
            tris.Add(o); tris.Add(o + 2); tris.Add(o + 1);
            tris.Add(o + 1); tris.Add(o + 2); tris.Add(o + 3);
        }

        private static void CreateOrUpdateMergedObject(string name, Bucket b, Material mat, string meshPath, Transform parent)
        {
            var mesh = new Mesh { name = name, indexFormat = b.verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(b.verts);
            mesh.SetNormals(b.norms);
            mesh.SetUVs(0, b.uvs);
            mesh.SetColors(b.colors);
            mesh.SetTriangles(b.tris, 0);
            mesh.RecalculateBounds();

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing) { EditorUtility.CopySerialized(mesh, existing); EditorUtility.SetDirty(existing); mesh = existing; }
            else { AssetDatabase.CreateAsset(mesh, meshPath); }

            var old = parent.Find(name);
            var go = old ? old.gameObject : new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            var mf = go.GetComponent<MeshFilter>();
            if (!mf) mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            if (!mr) mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            EditorUtility.SetDirty(go);
        }

        private static void CleanupOldDenseAnchors(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var c = parent.GetChild(i);
                if (c.name.Contains("_Dense_"))
                    UnityEngine.Object.DestroyImmediate(c.gameObject);
            }
        }

        private static void SpawnTreeAnchor(Transform parent, string name, float x, float z, float scaleX)
        {
            float y = TryRaycastGround(x, z, out float gy, out _) ? gy : 0f;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(x, y, z);
            float absS = Mathf.Abs(scaleX);
            go.transform.localScale = new Vector3(scaleX, absS, absS);
            EditorUtility.SetDirty(go);
        }

        private static void RebuildHd2dTrees()
        {
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb != null && mb.GetType().Name == "EchoHd2dTrees")
                {
                    var m = mb.GetType().GetMethod("RebuildImmediate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    m?.Invoke(mb, new object[] { true });
                }
            }
        }
    }
}
