using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Record of a placed key structure used by PcgValidator for grounding, overlap, and BFS reachability.</summary>
    public struct PcgPlacedStructure
    {
        public string id;
        public string category;
        public Vector3 position;
        public Vector2 frontDoorXZ;
        public float yawDeg;
    }

    /// <summary>Result bundle passed from PcgSceneBuilder to PcgValidator.</summary>
    public class PcgBuildOutput
    {
        public Scene scene;
        public GameObject root;
        public PcgScenePlan plan;
        public PcgTerrainResult terrainResult;
        public PcgSpatialHash spatialHash;
        public readonly List<PcgPlacedStructure> structures = new List<PcgPlacedStructure>();
    }

    /// <summary>Builds an isolated, editable, prefab-linked Unity sandbox scene (Assets/Valley/PcgSandbox.unity)
    /// from a PcgScenePlan and PcgAssetCatalog using hierarchical constraint-based PCG.</summary>
    public static class PcgSceneBuilder
    {
        public const string SandboxScenePath = "Assets/Valley/PcgSandbox.unity";
        const string WaterMeshPath = "Assets/Valley/Pcg/PcgRiverRibbon.asset";
        const string WaterMatPath = "Assets/Valley/Pcg/PcgRiverMat.mat";
        const string CinemaProfilePath = "Assets/Valley/Pcg/PcgCinemaProfile.asset";

        public static PcgBuildOutput BuildSandboxScene(PcgScenePlan plan = null, PcgAssetCatalog catalog = null)
        {
            catalog ??= PcgAssetCatalog.LoadOrNull() ?? PcgAssetScanner.ScanAndSave();
            plan ??= PcgScenePlan.LoadOrCreateSample();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("[PCG_World]");
            SceneManager.MoveGameObjectToScene(root, scene);

            var terrainGo = new GameObject("00_Terrain");
            var riversRoadsGo = new GameObject("01_RiversAndRoads");
            var cliffCladGo = new GameObject("01b_CliffCladding");
            var landmarksGo = new GameObject("02_Landmarks");
            var buildingsGo = new GameObject("03_Buildings");
            var clustersGo = new GameObject("04_Clusters");
            var scatterGo = new GameObject("05_Scatter");
            var lightingCamGo = new GameObject("06_LightingAndCamera");

            foreach (var child in new[] { terrainGo, riversRoadsGo, cliffCladGo, landmarksGo, buildingsGo, clustersGo, scatterGo, lightingCamGo })
                child.transform.SetParent(root.transform, false);

            var rng = new System.Random(plan.seed);
            var spatialHash = new PcgSpatialHash(4f);

            // Layer 0: Terrain + hydrology + road smoothing + pad flattening
            var terResult = PcgTerrainEngine.BuildTerrain(plan, terrainGo.transform);
            var terrain = terResult.terrain;
            var masks = terResult.masks;

            var output = new PcgBuildOutput
            {
                scene = scene,
                root = root,
                plan = plan,
                terrainResult = terResult,
                spatialHash = spatialHash,
            };

            bool TryPlaceInstance(
                PcgAssetEntry entry,
                Vector3 approxPos,
                float yawDeg,
                float scale,
                string layer,
                Transform parent,
                bool ignoreMasks)
            {
                if (entry == null) return false;
                float halfMap = plan.mapSize * 0.5f - 2.5f;
                if (Mathf.Abs(approxPos.x) > halfMap || Mathf.Abs(approxPos.z) > halfMap)
                    return false;

                if (!ignoreMasks)
                {
                    if (masks.SampleExclusion(approxPos.x, approxPos.z) <= 0.1f) return false;
                    if (masks.SampleSlope(approxPos.x, approxPos.z) > entry.maxSlope) return false;
                }

                Vector2 halfExt = new Vector2(
                    Mathf.Max(0.35f, entry.size.x * 0.5f * scale),
                    Mathf.Max(0.35f, entry.size.z * 0.5f * scale));

                if (spatialHash.OverlapsAny(new Vector2(approxPos.x, approxPos.z), halfExt, yawDeg, 0.25f))
                    return false;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
                if (!prefab) return false;

                var inst = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                if (!inst) return false;

                inst.transform.SetParent(parent, true);
                inst.transform.localScale = Vector3.one * scale;
                float finalYaw = yawDeg + entry.frontYawOffset;
                inst.transform.rotation = Quaternion.Euler(0f, finalYaw, 0f);

                float groundY = terrain.SampleHeight(approxPos) + terrain.transform.position.y;
                float y = groundY - entry.minY * scale - 0.015f;
                inst.transform.position = new Vector3(approxPos.x, y, approxPos.z);

                if (!entry.hasCollider && (entry.category == "building" || entry.category == "landmark" || entry.category == "tree"))
                {
                    var box = inst.AddComponent<BoxCollider>();
                    box.size = entry.size;
                    box.center = new Vector3(0f, entry.minY + entry.size.y * 0.5f, 0f);
                }

                spatialHash.Insert(new PcgSpatialHash.Footprint
                {
                    id = entry.id,
                    layer = layer,
                    center = new Vector2(approxPos.x, approxPos.z),
                    halfExtents = halfExt,
                    yawDeg = finalYaw,
                    isSolidStructure = (layer == "building" || layer == "landmark"),
                });

                return true;
            }

            // Layer 1: River water ribbon, bridge crossings, continuous stairs, cliff cladding, roadside/riverbank clusters
            BuildRiverRibbons(terResult.riverPaths, riversRoadsGo.transform);
            PlaceBridgesAndStairs(terResult, catalog, riversRoadsGo.transform, spatialHash, masks, terrain);
            BuildCliffCladding(plan, masks, terrain, catalog, rng, cliffCladGo.transform);
            BuildVillageCourtyardWalls(plan, masks, terrain, catalog, spatialHash, clustersGo.transform);
            PcgClusterRules.SpawnRoadsideClusters(terResult.roadPaths, catalog, rng, clustersGo.transform, TryPlaceInstance);
            PcgClusterRules.SpawnRiverbankClusters(terResult.riverPaths, catalog, masks, rng, clustersGo.transform, TryPlaceInstance);

            // Layer 2: Landmarks & buildings oriented toward nearest road + front-door clearance
            void PlaceStructureList(List<PcgPlacementSpec> specs, Transform parent, string layerName)
            {
                if (specs == null) return;
                foreach (var spec in specs)
                {
                    var entry = catalog.FindBestMatch(spec.prefabKeyword, spec.category) ?? catalog.FindBestMatch(spec.prefabKeyword);
                    if (entry == null)
                    {
                        Debug.LogWarning($"[WorldPcg] Prefab not found for '{spec.prefabKeyword}' ({spec.id})");
                        continue;
                    }

                    float yaw = spec.useYawOverride
                        ? spec.yawOverride
                        : (spec.faceNearestRoad ? ComputeFacingRoadYaw(spec.x, spec.z, terResult.roadPaths) : 0f);

                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
                    if (!prefab) continue;

                    var inst = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                    if (!inst) continue;

                    float scale = spec.scale > 0f ? spec.scale : 1f;
                    inst.name = $"{spec.id}_{entry.name}";
                    inst.transform.SetParent(parent, true);
                    inst.transform.localScale = Vector3.one * scale;
                    float finalYaw = yaw + entry.frontYawOffset;
                    inst.transform.rotation = Quaternion.Euler(0f, finalYaw, 0f);

                    Vector3 worldPos = new Vector3(spec.x, 0f, spec.z);
                    float groundY = terrain.SampleHeight(worldPos) + terrain.transform.position.y;
                    worldPos.y = groundY - entry.minY * scale - 0.02f;
                    inst.transform.position = worldPos;

                    if (!entry.hasCollider)
                    {
                        var box = inst.AddComponent<BoxCollider>();
                        box.size = entry.size;
                        box.center = new Vector3(0f, entry.minY + entry.size.y * 0.5f, 0f);
                    }

                    Vector2 halfExt = new Vector2(
                        Mathf.Max(0.8f, entry.size.x * 0.5f * scale),
                        Mathf.Max(0.8f, entry.size.z * 0.5f * scale));

                    spatialHash.Insert(new PcgSpatialHash.Footprint
                    {
                        id = spec.id,
                        layer = layerName,
                        center = new Vector2(spec.x, spec.z),
                        halfExtents = halfExt,
                        yawDeg = finalYaw,
                        isSolidStructure = true,
                    });

                    masks.MarkObbExclusion(new Vector2(spec.x, spec.z), halfExt, finalYaw, 2.0f);

                    float clearance = Mathf.Max(2.5f, entry.frontClearance);
                    float rad = -finalYaw * Mathf.Deg2Rad;
                    Vector2 fwd2 = new Vector2(-Mathf.Sin(rad), Mathf.Cos(rad));
                    Vector2 doorFront = new Vector2(spec.x, spec.z) + fwd2 * (halfExt.y + 1.8f);
                    masks.MarkCapsuleExclusion(new Vector2(spec.x, spec.z), new Vector2(spec.x, spec.z) + fwd2 * (halfExt.y + clearance), 1.6f, 2.5f);

                    output.structures.Add(new PcgPlacedStructure
                    {
                        id = spec.id,
                        category = layerName,
                        position = worldPos,
                        frontDoorXZ = doorFront,
                        yawDeg = finalYaw,
                    });

                    // Layer 3: Anchor cluster around this structure
                    PcgClusterRules.SpawnAnchorCluster(
                        spec.clusterProfile,
                        worldPos,
                        finalYaw,
                        halfExt,
                        catalog,
                        masks,
                        spatialHash,
                        rng,
                        clustersGo.transform,
                        TryPlaceInstance);
                }
            }

            PlaceStructureList(plan.landmarks, landmarksGo.transform, "landmark");
            PlaceStructureList(plan.buildings, buildingsGo.transform, "building");

            // Layer 4: Mask-based Poisson-style scatter (trees -> rocks -> foliage)
            if (plan.scatterZones != null)
            {
                foreach (var zone in plan.scatterZones)
                {
                    ScatterZone(zone, plan, catalog, masks, spatialHash, rng, scatterGo.transform, clustersGo.transform, TryPlaceInstance);
                }
            }

            // Layer 5: Sun light + HD-2D 22° diorama preview camera + overview camera
            SetupLightingAndCameras(plan, lightingCamGo.transform, scene);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, SandboxScenePath);
            AssetDatabase.SaveAssets();

            Debug.Log($"[WorldPcg] Generated {SandboxScenePath} | structures={output.structures.Count}, totalFootprints={spatialHash.Items.Count}");
            return output;
        }

        static void ScatterZone(
            PcgScatterZoneSpec zone,
            PcgScenePlan plan,
            PcgAssetCatalog catalog,
            PcgMasks masks,
            PcgSpatialHash spatialHash,
            System.Random rng,
            Transform scatterParent,
            Transform clusterParent,
            PcgClusterRules.TryPlaceDelegate tryPlace)
        {
            var candidates = catalog.Filter(zone.category, null, zone.requiredTag);
            if (candidates.Count == 0) return;

            float half = plan.mapSize * 0.5f - 5f;
            float step = Mathf.Max(1.6f, zone.minSpacing);
            int cols = Mathf.FloorToInt((half * 2f) / step);

            for (int gz = 0; gz < cols; gz++)
            for (int gx = 0; gx < cols; gx++)
            {
                float wx = -half + (gx + 0.2f + 0.6f * (float)rng.NextDouble()) * step;
                float wz = -half + (gz + 0.2f + 0.6f * (float)rng.NextDouble()) * step;

                var entry = PcgAssetCatalog.PickDeterministic(candidates, rng);
                float p = masks.EvaluatePlacementProbability(wx, wz, entry, zone, plan.seed);
                if (p <= 0.12f || rng.NextDouble() > p) continue;

                float yaw = (float)rng.NextDouble() * 360f;
                float scale = Mathf.Lerp(entry.scaleMin, entry.scaleMax, (float)rng.NextDouble());
                Vector3 pos = new Vector3(wx, 0f, wz);

                if (tryPlace(entry, pos, yaw, scale, zone.category, scatterParent, false))
                {
                    if (!string.IsNullOrEmpty(zone.clusterProfile) && rng.NextDouble() < 0.45)
                    {
                        Vector2 halfExt = new Vector2(entry.size.x * 0.5f * scale, entry.size.z * 0.5f * scale);
                        PcgClusterRules.SpawnAnchorCluster(
                            zone.clusterProfile,
                            pos,
                            yaw,
                            halfExt,
                            catalog,
                            masks,
                            spatialHash,
                            rng,
                            clusterParent,
                            tryPlace);
                    }
                }
            }
        }

        static void BuildRiverRibbons(List<List<PcgRiverSample>> riverPaths, Transform parent)
        {
            if (riverPaths == null || riverPaths.Count == 0) return;

            var echoRiver = Shader.Find("Echo/River");
            var shader = echoRiver != null ? echoRiver : (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            var mat = AssetDatabase.LoadAssetAtPath<Material>(WaterMatPath);
            if (!mat || mat.shader != shader)
            {
                if (mat) AssetDatabase.DeleteAsset(WaterMatPath);
                mat = new Material(shader) { name = "PcgRiverMat" };
                AssetDatabase.CreateAsset(mat, WaterMatPath);
            }

            if (echoRiver != null && mat.shader == echoRiver)
            {
                mat.SetFloat("_WaterMode", 0f);
                mat.SetColor("_Shallow", new Color(0.84f, 0.94f, 0.86f, 1f));
                mat.SetColor("_Deep", new Color(0.03f, 0.16f, 0.25f, 1f));
                mat.SetFloat("_DepthRange", 1.5f);
                mat.SetFloat("_Flow", 0.9f);
                mat.SetFloat("_Ripple", 0.14f);
                mat.SetFloat("_Refract", 0f);
                mat.SetFloat("_GlintBoost", 1.15f);
            }
            else
            {
                mat.color = new Color(0.14f, 0.44f, 0.54f, 0.88f);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.14f, 0.44f, 0.54f, 0.88f));
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.85f);
            }
            EditorUtility.SetDirty(mat);

            var mesh = new Mesh { name = "PcgRiverRibbon" };
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            foreach (var samples in riverPaths)
            {
                if (samples.Count < 2) continue;
                int baseV = verts.Count;
                float vCoord = 0f;
                for (int i = 0; i < samples.Count; i++)
                {
                    var s = samples[i];
                    if (i > 0) vCoord += Vector3.Distance(s.worldPos, samples[i - 1].worldPos) * 0.25f;
                    Vector3 right = new Vector3(s.forward.z, 0f, -s.forward.x).normalized;
                    float hw = s.width * 0.48f;
                    verts.Add(s.worldPos - right * hw);
                    verts.Add(s.worldPos + right * hw);
                    uvs.Add(new Vector2(0f, vCoord));
                    uvs.Add(new Vector2(1f, vCoord));

                    if (i < samples.Count - 1)
                    {
                        int row = baseV + i * 2;
                        tris.Add(row); tris.Add(row + 2); tris.Add(row + 1);
                        tris.Add(row + 1); tris.Add(row + 2); tris.Add(row + 3);
                    }
                }
            }

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(WaterMeshPath);
            if (existingMesh)
            {
                EditorUtility.CopySerialized(mesh, existingMesh);
                mesh = existingMesh;
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, WaterMeshPath);
            }

            var go = new GameObject("MistCreek_Water");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        static void PlaceBridgesAndStairs(
            PcgTerrainResult terResult,
            PcgAssetCatalog catalog,
            Transform parent,
            PcgSpatialHash spatialHash,
            PcgMasks masks,
            Terrain terrain)
        {
            var bridgeEntry = catalog.FindBestMatch("低拱石桥") ?? catalog.FindBestMatch("木桥");
            if (bridgeEntry != null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(bridgeEntry.prefabPath);
                if (prefab)
                {
                    foreach (var pos in terResult.bridgeCrossings)
                    {
                        var inst = PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene) as GameObject;
                        if (!inst) continue;
                        inst.name = $"Bridge_{bridgeEntry.name}";
                        inst.transform.SetParent(parent, true);
                        float roadYaw = ComputePathTangentYaw(pos.x, pos.z, terResult.roadPaths);
                        // Valley bridge prefabs span along local +X (right), so offset -90 deg to align span with road
                        inst.transform.rotation = Quaternion.Euler(0f, roadYaw - 90f + bridgeEntry.frontYawOffset, 0f);
                        inst.transform.position = new Vector3(pos.x, pos.y - bridgeEntry.minY, pos.z);
                        masks.MarkCircleExclusion(pos.x, pos.z, 4.5f, 6.5f);
                        spatialHash.Insert(new PcgSpatialHash.Footprint
                        {
                            id = "bridge",
                            layer = "bridge",
                            center = new Vector2(pos.x, pos.z),
                            halfExtents = new Vector2(3.5f, 3.5f),
                            yawDeg = roadYaw,
                            isSolidStructure = false,
                        });
                    }
                }
            }

            var stairEntry = catalog.FindBestMatch("石阶");
            var lowWallEntry = catalog.FindBestMatch("23a_石矮墙段") ?? catalog.FindBestMatch("石矮墙段");
            if (stairEntry != null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(stairEntry.prefabPath);
                var wallPrefab = lowWallEntry != null ? AssetDatabase.LoadAssetAtPath<GameObject>(lowWallEntry.prefabPath) : null;
                if (prefab)
                {
                    int idx = 0;
                    foreach (var sz in terResult.stairZones)
                    {
                        var inst = PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene) as GameObject;
                        if (!inst) continue;
                        inst.name = $"Stairs_{++idx}";
                        inst.transform.SetParent(parent, true);
                        float yaw = Mathf.Atan2(sz.forward.x, sz.forward.z) * Mathf.Rad2Deg;
                        inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                        inst.transform.localScale = new Vector3(1.65f, 1.0f, 1.05f);
                        float gy = terrain.SampleHeight(sz.worldPos) + terrain.transform.position.y;
                        inst.transform.position = new Vector3(sz.worldPos.x, gy - stairEntry.minY - 0.10f, sz.worldPos.z);

                        if (wallPrefab && idx % 2 == 1)
                        {
                            Vector3 right = new Vector3(sz.forward.z, 0f, -sz.forward.x).normalized;
                            for (int side = -1; side <= 1; side += 2)
                            {
                                Vector3 wp = sz.worldPos + right * (side * 1.95f);
                                float wy = terrain.SampleHeight(wp) + terrain.transform.position.y;
                                var wGo = PrefabUtility.InstantiatePrefab(wallPrefab, parent.gameObject.scene) as GameObject;
                                if (!wGo) continue;
                                wGo.name = $"StairWall_{idx}_{side}";
                                wGo.transform.SetParent(parent, true);
                                wGo.transform.rotation = Quaternion.Euler(0f, yaw + 90f, 0f);
                                wGo.transform.localScale = new Vector3(0.85f, 1.0f, 0.85f);
                                wGo.transform.position = new Vector3(wp.x, wy - lowWallEntry.minY - 0.05f, wp.z);
                            }
                        }
                    }
                }
            }
        }

        static void BuildCliffCladding(
            PcgScenePlan plan,
            PcgMasks masks,
            Terrain terrain,
            PcgAssetCatalog catalog,
            System.Random rng,
            Transform parent)
        {
            var face01 = catalog.FindBestMatch("rock_face_01");
            var face02 = catalog.FindBestMatch("rock_face_02");
            var moss01 = catalog.FindBestMatch("rock_moss_set_01");
            var moss02 = catalog.FindBestMatch("rock_moss_set_02");
            var bush0 = catalog.FindBestMatch("bush_0");
            var bush1 = catalog.FindBestMatch("bush_1");

            var cliffPool = new List<PcgAssetEntry>();
            if (face01 != null) cliffPool.Add(face01);
            if (face02 != null) cliffPool.Add(face02);
            if (moss01 != null) cliffPool.Add(moss01);
            if (moss02 != null) cliffPool.Add(moss02);
            if (cliffPool.Count == 0) return;

            float half = plan.mapSize * 0.5f - 4f;
            float step = 3.8f;
            int idx = 0;

            for (float z = -half; z <= half; z += step)
            for (float x = -half; x <= half; x += step)
            {
                float wx = x + ((float)rng.NextDouble() - 0.5f) * 1.4f;
                float wz = z + ((float)rng.NextDouble() - 0.5f) * 1.4f;
                float slope = masks.SampleSlope(wx, wz);
                if (slope < 20.5f) continue;
                if (masks.SampleRoadDist(wx, wz) < 3.4f) continue;
                if (masks.SampleRiverDist(wx, wz) < 2.2f) continue;

                // Downhill gradient vector from height mask
                float hL = masks.SampleHeight(wx - 1.5f, wz);
                float hR = masks.SampleHeight(wx + 1.5f, wz);
                float hD = masks.SampleHeight(wx, wz - 1.5f);
                float hU = masks.SampleHeight(wx, wz + 1.5f);
                Vector2 downhill = new Vector2(hL - hR, hD - hU);
                if (downhill.sqrMagnitude < 1e-4f) downhill = Vector2.down;
                downhill.Normalize();

                var entry = cliffPool[rng.Next(cliffPool.Count)];
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
                if (!prefab) continue;

                var inst = PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene) as GameObject;
                if (!inst) continue;

                float yaw = Mathf.Atan2(downhill.x, downhill.y) * Mathf.Rad2Deg + (float)(rng.NextDouble() * 30.0 - 15.0);
                float scale = Mathf.Lerp(1.12f, 1.52f, (float)rng.NextDouble());
                float gy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + terrain.transform.position.y;

                inst.name = $"CliffRock_{++idx}_{entry.name}";
                inst.transform.SetParent(parent, true);
                inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                inst.transform.localScale = Vector3.one * scale;
                inst.transform.position = new Vector3(wx, gy - entry.minY * scale - 0.55f, wz);

                // Soften cliff rim/toe with lush natural shrubs
                var rimBush = (rng.NextDouble() > 0.5 ? bush0 : bush1);
                if (rimBush != null && rng.NextDouble() < 0.42)
                {
                    var bPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(rimBush.prefabPath);
                    if (bPrefab)
                    {
                        Vector3 bPos = new Vector3(wx + downhill.x * 1.4f, 0f, wz + downhill.y * 1.4f);
                        if (masks.SampleRoadDist(bPos.x, bPos.z) >= 3.2f)
                        {
                            float by = terrain.SampleHeight(bPos) + terrain.transform.position.y;
                            var bGo = PrefabUtility.InstantiatePrefab(bPrefab, parent.gameObject.scene) as GameObject;
                            if (bGo)
                            {
                                float bScale = Mathf.Lerp(0.85f, 1.15f, (float)rng.NextDouble());
                                bGo.name = $"CliffBush_{idx}";
                                bGo.transform.SetParent(parent, true);
                                bGo.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                                bGo.transform.localScale = Vector3.one * bScale;
                                bGo.transform.position = new Vector3(bPos.x, by - rimBush.minY * bScale - 0.12f, bPos.z);
                            }
                        }
                    }
                }
            }
        }

        static void BuildVillageCourtyardWalls(
            PcgScenePlan plan,
            PcgMasks masks,
            Terrain terrain,
            PcgAssetCatalog catalog,
            PcgSpatialHash spatialHash,
            Transform parent)
        {
            var wallEntry = catalog.FindBestMatch("23a_石矮墙段") ?? catalog.FindBestMatch("石矮墙段");
            if (wallEntry == null) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(wallEntry.prefabPath);
            if (!prefab) return;

            float half = plan.mapSize * 0.5f - 6f;
            float step = 3.2f;
            int idx = 0;

            for (float z = -half; z <= half; z += step)
            for (float x = -half; x <= half; x += step)
            {
                if (masks.SampleBiome(x, z) != "village") continue;
                if (masks.SampleRoadDist(x, z) < 3.6f || masks.SampleRiverDist(x, z) < 4.5f) continue;

                // Place parapet walls along village plateau overlooks where slope transitions down
                float slope = masks.SampleSlope(x, z);
                if (slope < 6.5f || slope > 19f) continue;

                float hL = masks.SampleHeight(x - 2f, z);
                float hR = masks.SampleHeight(x + 2f, z);
                float hD = masks.SampleHeight(x, z - 2f);
                float hU = masks.SampleHeight(x, z + 2f);
                Vector2 downhill = new Vector2(hL - hR, hD - hU);
                if (downhill.sqrMagnitude < 0.05f) continue;
                downhill.Normalize();

                Vector2 pos2 = new Vector2(x, z);
                float yaw = Mathf.Atan2(downhill.x, downhill.y) * Mathf.Rad2Deg;
                Vector2 halfExt = new Vector2(1.45f, 0.35f);
                if (spatialHash.OverlapsAny(pos2, halfExt, yaw, 0.3f)) continue;

                var inst = PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene) as GameObject;
                if (!inst) continue;

                float gy = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
                inst.name = $"VillageWall_{++idx}";
                inst.transform.SetParent(parent, true);
                inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                inst.transform.position = new Vector3(x, gy - wallEntry.minY - 0.05f, z);

                spatialHash.Insert(new PcgSpatialHash.Footprint
                {
                    id = inst.name,
                    layer = "cluster",
                    center = pos2,
                    halfExtents = halfExt,
                    yawDeg = yaw,
                    isSolidStructure = false,
                });
            }
        }

        static void SetupLightingAndCameras(PcgScenePlan plan, Transform parent, Scene scene)
        {
            // Match EchoLook Day Cinema Grade: 3/4 raking golden-amber sun + slate-teal ambient
            var sunGo = new GameObject("PcgSunLight");
            sunGo.transform.SetParent(parent, false);
            sunGo.transform.rotation = Quaternion.Euler(36f, 146f, 0f);
            var light = sunGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.93f, 0.80f);
            light.intensity = 2.55f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.76f;
            RenderSettings.sun = light;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.44f, 0.50f, 0.64f);
            RenderSettings.ambientEquatorColor = new Color(0.36f, 0.39f, 0.46f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.21f, 0.20f);
            RenderSettings.ambientIntensity = 0.78f;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.85f, 0.79f, 0.67f);
            RenderSettings.fogDensity = 0.0032f;

            // Global URP Cinema PostFX Volume (ACES Tonemapping + SplitToning + Bloom + Bokeh DoF)
            var profile = RepairPcgCinemaProfile();

            var volGo = new GameObject("PcgCinemaVolume");
            volGo.transform.SetParent(parent, false);
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.sharedProfile = profile;

            // Cinematic HD-2D 22 deg Diorama Camera framing plaza, village houses, rock cliffs, stairs, and river
            var dioramaGo = new GameObject("Main Camera");
            dioramaGo.tag = "MainCamera";
            dioramaGo.transform.SetParent(parent, false);
            dioramaGo.transform.position = new Vector3(-8f, 22f, -48f);
            dioramaGo.transform.rotation = Quaternion.Euler(22f, 4f, 0f);
            var cam = dioramaGo.AddComponent<Camera>();
            cam.fieldOfView = 24f;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 450f;
            cam.clearFlags = CameraClearFlags.Skybox;
            var camData = dioramaGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;

            // Top-down inspection camera (disabled by default, toggled for diagnostic capture)
            var topGo = new GameObject("PcgOverviewCam");
            topGo.transform.SetParent(parent, false);
            topGo.transform.position = new Vector3(0f, 145f, 0f);
            topGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var topCam = topGo.AddComponent<Camera>();
            topCam.fieldOfView = 55f;
            topCam.farClipPlane = 300f;
            topCam.enabled = false;
            var topData = topGo.AddComponent<UniversalAdditionalCameraData>();
            topData.renderPostProcessing = true;
        }

        static float ComputeFacingRoadYaw(float x, float z, List<List<PcgPathSample>> roadPaths)
        {
            Vector2 p = new Vector2(x, z);
            Vector2 best = p + Vector2.down;
            float minD = float.MaxValue;

            for (int r = 0; r < roadPaths.Count; r++)
            {
                var list = roadPaths[r];
                for (int i = 0; i < list.Count; i++)
                {
                    Vector2 rp = new Vector2(list[i].worldPos.x, list[i].worldPos.z);
                    float d = Vector2.Distance(p, rp);
                    if (d < minD)
                    {
                        minD = d;
                        best = rp;
                    }
                }
            }

            Vector2 dir = (best - p).normalized;
            if (dir.sqrMagnitude < 1e-4f) return 0f;
            return Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
        }

        static float ComputePathTangentYaw(float x, float z, List<List<PcgPathSample>> roadPaths)
        {
            Vector2 p = new Vector2(x, z);
            Vector3 fwd = Vector3.right;
            float minD = float.MaxValue;

            for (int r = 0; r < roadPaths.Count; r++)
            {
                var list = roadPaths[r];
                for (int i = 0; i < list.Count; i++)
                {
                    float d = Vector2.Distance(p, new Vector2(list[i].worldPos.x, list[i].worldPos.z));
                    if (d < minD)
                    {
                        minD = d;
                        fwd = list[i].forward;
                    }
                }
            }

            return Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        }

        public static VolumeProfile RepairPcgCinemaProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(CinemaProfilePath);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, CinemaProfilePath);
            }
            profile.components.Clear();
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(CinemaProfilePath))
            {
                if (sub != null && sub != profile)
                    UnityEngine.Object.DestroyImmediate(sub, true);
            }

            T AddPersisted<T>() where T : VolumeComponent
            {
                var comp = profile.Add<T>(true);
                AssetDatabase.AddObjectToAsset(comp, profile);
                EditorUtility.SetDirty(comp);
                return comp;
            }

            var tm = AddPersisted<Tonemapping>();
            tm.mode.Override(TonemappingMode.ACES);

            var ca = AddPersisted<ColorAdjustments>();
            ca.postExposure.Override(0.22f);
            ca.contrast.Override(10f);
            ca.saturation.Override(10f);

            var st = AddPersisted<SplitToning>();
            st.shadows.Override(new Color(0.44f, 0.50f, 0.63f));
            st.highlights.Override(new Color(1.0f, 0.93f, 0.80f));
            st.balance.Override(-10f);

            var bl = AddPersisted<Bloom>();
            bl.threshold.Override(1.45f);
            bl.intensity.Override(0.35f);

            var dof = AddPersisted<DepthOfField>();
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(48f);
            dof.aperture.Override(6.5f);
            dof.focalLength.Override(52f);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }
    }
}
