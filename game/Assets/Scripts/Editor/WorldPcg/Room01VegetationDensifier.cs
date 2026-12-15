using System;
using Bucket = EchoDemo.Editor.WorldPcg.GridRoomFoliageBuilder.Bucket;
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
        private const string DenseGrassMeshPath = "Assets/Valley/Pcg/Rooms/LightingLab/Room01_GrassCardsDenseMesh.asset";
        private const string DenseFlowerMeshPath = "Assets/Valley/Pcg/Rooms/LightingLab/Room01_FlowerCardsDenseMesh.asset";

        [MenuItem("Echo/Lighting/Environment/Densify Room 01 Vegetation & Far Pines")]
        public static void DensifyRoom01Vegetation()
        {
            var gridRoot = GameObject.Find("[GridRoom_Room01_HomeHomestead]");
            if (!gridRoot) { Debug.LogError("[VegDensifier] Room 01 root not found."); return; }

            var midRoot = gridRoot.transform.Find("04_MidPropsAndClusters");
            var bgRoot = gridRoot.transform.Find("05_BackgroundAndHorizon");
            var cookie = gridRoot.GetComponentInChildren<EchoRoomCloudCookie>();
            if (!midRoot || !bgRoot || !cookie) return;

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

            BuildDenseCards(GridRoomPlan.LoadOrCreateRoom01(), midRoot, cookie);
            RebuildHd2dTrees();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();

            Debug.Log($"[VegDensifier] Done | Shrubs={shrubs.Length} | FarPines={farTrees.Length}");
        }

        internal static void BuildDenseCards(GridRoomPlan plan, Transform midRoot, EchoRoomCloudCookie cookie)
        {
            var grassMat = AssetDatabase.LoadAssetAtPath<Material>(plan.Output(GridRoomFoliageBuilder.GrassMatPath));
            var flowerMat = AssetDatabase.LoadAssetAtPath<Material>(plan.Output(GridRoomFoliageBuilder.FlowerMatPath));
            if (!grassMat || !flowerMat || !cookie.lightingField || !cookie.groundMist)
                throw new InvalidOperationException("Bake Room01 lighting and assign both foliage atlases first.");
            Physics.SyncTransforms();
            var grassB = new Bucket();
            var flowerB = new Bucket();
            var rng = new System.Random(plan.seed + 211);
            var roots = new List<Vector3>();
            foreach (var t in midRoot.root.GetComponentsInChildren<Transform>())
                if (t.name.StartsWith("RoomTree_", StringComparison.Ordinal)) roots.Add(t.position);

            int grassVars = grassMat.mainTexture.width / grassMat.mainTexture.height;
            int flowerVars = flowerMat.mainTexture.width / flowerMat.mainTexture.height;
            var colonies = new List<Vector3>();
            var size = cookie.fieldWorldSize;
            var mist = cookie.groundMist;
            float Rand() => (float)rng.NextDouble();
            // Choose a colony first. Its members share a species and lighting,
            // but each foot still has to pass the road, slope and support tests.
            var bounds = plan.Layout.plantingBounds;
            if (bounds.width <= 0 || bounds.height <= 0)
                bounds = Rect.MinMaxRect(-size.x*.5f + .5f, .5f, size.x*.5f - .5f, size.y - .5f);
            int attempts = plan.Layout.candidates > 0 ? plan.Layout.candidates :
                Mathf.CeilToInt(bounds.width * bounds.height * 1.22f);
            for (int i = 0; i < attempts; i++)
            {
                float x = Mathf.Lerp(bounds.xMin, bounds.xMax, Rand());
                float z = Mathf.Lerp(bounds.yMin, bounds.yMax, Rand());
                if (!CanPlant(plan, x, z, out float border, out float y, out float slope)) continue;
                float u = x / size.x + .5f, v = z / size.y;
                float sun = cookie.lightingField.GetPixelBilinear(u, v).g;
                float damp = mist.GetPixelBilinear(u, v).g;
                float dx = .96f / size.x, dz = .96f / size.y;
                float high = Mathf.Max(Mathf.Max(mist.GetPixelBilinear(u+dx,v).r, mist.GetPixelBilinear(u-dx,v).r),
                    Mathf.Max(mist.GetPixelBilinear(u,v+dz).r, mist.GetPixelBilinear(u,v-dz).r));
                float foot = Mathf.InverseLerp(.22f, .96f, high - y);
                float root = 0;
                foreach (var tree in roots)
                {
                    if (Mathf.Abs(tree.y - y) > .65f) continue;
                    float dist = (tree.x-x)*(tree.x-x) + (tree.z-z)*(tree.z-z);
                    root = Mathf.Max(root, 1f - Mathf.InverseLerp(.16f, 3.6f, dist));
                }
                float shelter = Mathf.Max(foot, root);
                float meadow = GridRoomFoliageBuilder.MeadowCover(plan.seed, x, z);
                float density = Mathf.Clamp01(.025f + meadow*meadow*.76f + shelter*.8f + damp*.23f);
                if (Rand() > density * Mathf.Lerp(.55f, 1f, slope)) continue;

                // Leave exposed stone and breaks between adjacent clumps.
                var center = new Vector3(x, y, z);
                bool crowded = false;
                foreach (var other in colonies)
                    if ((other - center).sqrMagnitude < .78f) { crowded = true; break; }
                if (crowded) continue;
                colonies.Add(center);

                float shade = Mathf.Clamp01(.54f*shelter + .31f*damp + .33f*(1f-sun));
                bool fern = grassVars >= 20 && Rand() < .68f * shade * shade;
                float roadside = 1f - Mathf.InverseLerp(.45f, 2.2f, border);
                bool bloom = !fern && Rand() < (.11f + .47f*sun + .25f*roadside) * (1f - .38f*shelter);
                // The grass atlas ends with two fern fronds and a broadleaf tuft.
                int variant = bloom ? rng.Next(flowerVars) : fern ? rng.Next(18, 20) : rng.Next(Mathf.Min(16, grassVars));
                int count = rng.Next(4, 9) + Mathf.RoundToInt(3f*shelter);
                float reach = Mathf.Lerp(.56f, 1.22f, Rand());
                float orientation = Rand() * Mathf.PI;
                for (int k = 0; k < count; k++)
                {
                    float radius = Mathf.Sqrt(k / (float)count);
                    float a = k * 2.39996f + Rand()*.7f;
                    float along = Mathf.Cos(a)*radius*reach;
                    float across = Mathf.Sin(a)*radius*reach*.58f;
                    float wx = x + along*Mathf.Cos(orientation) - across*Mathf.Sin(orientation);
                    float wz = z + along*Mathf.Sin(orientation) + across*Mathf.Cos(orientation);
                    if (!CanPlant(plan, wx, wz, out float verge, out float gy, out _) || Mathf.Abs(gy-y) > .4f) continue;
                    bool flower = bloom && k % 3 != 2;
                    bool frond = fern && k % 3 != 2;
                    float scale = Mathf.Lerp(.51f, 1f, Mathf.InverseLerp(.04f, .93f, verge))
                        * (1.23f - .48f*radius) * Mathf.Lerp(.81f, 1.18f, Rand());
                    float h = (flower ? .45f : frond ? .51f : .35f + shelter*.12f) * scale;
                    float w = Mathf.Min((flower ? .40f : frond ? .59f : .48f) * scale, .18f + 2f*verge);
                    int index = k % 3 == 2 ? rng.Next(Mathf.Min(16, grassVars)) : variant;
                    EmitCardAndShadow(flower ? flowerB : grassB, wx, gy-.03f, wz, w, h,
                        flower ? flowerVars : grassVars, index, rng);
                }
            }
            CreateOrUpdateMergedObject("Swaying2D_GrassCards_Dense", grassB, grassMat, plan.Output(DenseGrassMeshPath), midRoot);
            CreateOrUpdateMergedObject("Swaying2D_FlowerCards_Dense", flowerB, flowerMat, plan.Output(DenseFlowerMeshPath), midRoot);
        }

        static bool CanPlant(GridRoomPlan plan, float x, float z, out float verge, out float y, out float slope)
        {
            verge = y = slope = 0;
            if (plan.Layout.IsClearing(x,z)) return false;
            if (!GridRoomFoliageBuilder.CanGrow(plan,x,z,1f,out verge) ||
                !TryRaycastGround(x,z,out y,out var normal) || normal.y < .8f) return false;
            slope = Mathf.InverseLerp(.8f,1f,normal.y);
            return true;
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

        private static void EmitCardAndShadow(Bucket b, float x, float y, float z, float w, float h, int variants, int varIdx, System.Random rng)
        {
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
            var mesh = GridRoomFoliageBuilder.SaveCardMesh(name, b, meshPath, false);
            var old = parent.Find(name);
            if (old && old.GetComponent<MeshFilter>().sharedMesh == mesh && old.GetComponent<MeshRenderer>().sharedMaterial == mat) return;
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
