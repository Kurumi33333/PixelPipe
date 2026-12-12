using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace EchoDemo.Editor
{
    /// <summary>Idempotent WYSIWYG Scene Baker for Valley.unity:
    /// Bakes the 1.75x (630x630m) Grand Valley Terrain, Blender 3D stone terraces, TownStage landmarks,
    /// waterfalls, fountain water, 22 cloth banners, horizon vista, EchoTownMaterials, URP/PostFX/Haze/SSAO,
    /// [Systems] live lighting/DoF authority, and 22 deg / 29.5m Golden Diorama Camera directly onto disk.</summary>
    public static class EchoValleyBaker
    {
        const string ValleyScenePath = "Assets/Valley/Valley.unity";
        const string LegacyTerrainPath = "Assets/Valley/ValleyTerrain.asset";
        const string BakedDir = "Assets/Valley/Baked";
        const string BakedTerrainLayersDir = "Assets/Valley/Baked/TerrainLayers";
        const string BakedTerrainPath = "Assets/Valley/Baked/ValleyTerrain_Grand630.asset";
        const string BakedTilesPngPath = "Assets/Valley/Baked/EchoTiles_Array.png";
        const string BakedTexturesPath = "Assets/Valley/Baked/ValleyBakedTextures.asset";
        const string BakedMaterialsPath = "Assets/Valley/Baked/ValleyBakedMaterials.asset";
        const string BakedMeshesPath = "Assets/Valley/Baked/ValleyBakedMeshes.asset";
        const string BakedMeshesBuildingsPrefix = "Assets/Valley/Baked/ValleyBakedMeshes_Buildings";
        const string LegacyBakedMeshesBuildingsPath = "Assets/Valley/Baked/ValleyBakedMeshes_Buildings.asset";
        const string BakedMeshesPropsPath = "Assets/Valley/Baked/ValleyBakedMeshes_Props.asset";
        const long MaxBuildingShardEstBytes = 7L * 1024L * 1024L;
        const string RenderConfigDir = "Assets/Echo/Settings";
        const string RenderConfigPath = "Assets/Echo/Settings/EchoRenderConfig.asset";

        [MenuItem("Echo/Legacy/World/Bake Valley Scene (WYSIWYG)")]
        public static void BakeValleyScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[EchoValleyBaker] Cannot bake Valley.unity while in Play Mode. Exit Play Mode first.");
                return;
            }

            var sw = Stopwatch.StartNew();
            EnsureDirectories();

            if (SceneManager.GetActiveScene().path != ValleyScenePath || SceneManager.sceneCount > 1)
            {
                EditorSceneManager.OpenScene(ValleyScenePath, OpenSceneMode.Single);
            }

            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ValleyScenePath)
            {
                Debug.LogError($"[EchoValleyBaker] Failed to open {ValleyScenePath}.");
                return;
            }

            // 1. Clear transient Edit Mode previews before inspecting or baking scene renderers
            ClearTransientPreviews();

            var valleyGo = FindRootInScene(scene, "Valley");
            if (!valleyGo)
            {
                Debug.LogError("[EchoValleyBaker] Root GameObject 'Valley' not found in Valley.unity.");
                return;
            }

            var manifest = valleyGo.GetComponent<EchoValleySceneManifest>();
            if (!manifest) manifest = valleyGo.AddComponent<EchoValleySceneManifest>();
            bool alreadyBaked = manifest.isBakedGrandValley;

            // Remove previous [World_Generated] container cleanly on re-bake
            var oldWorldGen = FindRootInScene(scene, "[World_Generated]");
            if (oldWorldGen) Object.DestroyImmediate(oldWorldGen);

            // Re-enable active source tree/bush renderers temporarily so EchoGiants can sample bounds cleanly on re-bake
            if (alreadyBaked) RestoreActiveTreeRenderersForBake(valleyGo.transform);

            // 2. Ensure authoritative EchoRenderConfig.asset exists on disk
            var renderConfig = EnsureRenderConfigAsset();
            manifest.renderConfig = renderConfig;

            // 3. Create fresh [World_Generated] container in Valley.unity
            var worldGenRoot = new GameObject("[World_Generated]");
            SceneManager.MoveGameObjectToScene(worldGenRoot, scene);

            // 4. Bake 1.75x (630x630m) Grand Valley Terrain & TerrainLayers
            var terrain = valleyGo.GetComponentInChildren<Terrain>(true);
            if (!terrain)
            {
                Debug.LogError("[EchoValleyBaker] Terrain component not found under Valley.");
                return;
            }

            // Never allow TerrainCollider on Layer 0 (EchoTerrain.CanStep checks ~(1 << 9))
            var strayTerrainCollider = terrain.GetComponent<TerrainCollider>();
            if (strayTerrainCollider) Object.DestroyImmediate(strayTerrainCollider);

            BakeGrandTerrainAndTerraces(terrain, worldGenRoot.transform, alreadyBaked);
            EchoSnowMountainTexture.BakeInEditor(terrain);
            NatureKit.BakeMountainMaterialsInEditor();
            RebuildBridgeWalkways(valleyGo.transform, worldGenRoot.transform, terrain);

            // Update EchoPlayer bounds to match 630x630m Grand Valley
            var player = Object.FindFirstObjectByType<EchoPlayer>();
            if (player)
            {
                player.bounds = new Vector2(300f, 300f);
                EditorUtility.SetDirty(player);
            }

            EchoTerrain.RefreshActiveTerrain();
            Physics.SyncTransforms();

            // 5. Build or load 8x1 Linear Texture2DArray (EchoTiles_Array.png)
            var tilesArray = EnsureEchoTilesArrayAsset();
            if (!tilesArray)
            {
                Debug.LogError("[EchoValleyBaker] Failed to build or load Assets/Valley/Baked/EchoTiles_Array.png as Texture2DArray.");
                return;
            }

            // 6. Execute synchronous world builders cleanly under [World_Generated]
            EchoGroundProps.ApplyNow();
            EchoRiverFlow.RebuildAllSceneRivers();
            EchoWoodland.BakeInEditor(worldGenRoot.transform);
            EchoGuide.BakeInEditor(worldGenRoot.transform);
            EchoRuins.BakeInEditor(worldGenRoot.transform);
            EchoGiants.BuildNow(worldGenRoot.transform);
            EchoPolyHaven.BakeRoofsAndReflectionsInEditor();
            EchoTownKit.BakeInEditor(worldGenRoot.transform);
            EchoTownStage.BakeInEditor(worldGenRoot.transform, tilesArray);
            EchoFountainWater.BakeInEditor(worldGenRoot.transform);
            EchoWaterfalls.BakeInEditor(worldGenRoot.transform);
            EchoBanners.BakeInEditor(worldGenRoot.transform, tilesArray);
            EchoJourneyDressing.BakeInEditor(worldGenRoot.transform);
            EchoLandmark.BuildVistaNow(worldGenRoot.transform);
            // Final contact pass after every static generator: late-created props use the same mesh-base rule.
            EchoGroundProps.ApplyNow();
            int hiddenTrees = EchoHd2dTrees.BakeHideSourceRenderersInEditor();
            EchoTownMaterials.BakeInEditor(tilesArray);

            // 7. Wire [Systems], Sun, TimeOfDay, Main Camera, URP, RendererFeatures, Haze & PostFX
            ConfigureSystemsLightingAndCamera(scene, valleyGo, renderConfig);
            BakeUrpAndPostFxAssets(renderConfig);

            // Apply unified material polish (matte stone relief + haze color sync) before saving material sub-assets
            EchoStyleUnify.Apply();
            if (EchoLook.Instance) EchoLook.Instance.Apply();

            // 8. Persist all non-persistent Texture2D, Material & Mesh sub-assets referenced by Valley.unity (skipping House_Home & DontSave previews)
            var counts = PersistSceneSubAssets(scene);

            // 9. Stamp EchoValleySceneManifest & save all assets + Valley.unity cleanly
            manifest.isBakedGrandValley = true;
            manifest.bakedScale = EchoTerraceScene.MapScale;
            manifest.renderConfig = renderConfig;
            EditorUtility.SetDirty(manifest);

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            // 10. Activate clean DontSave Edit Mode previews (75k grass + 1,208 HD-2D trees + DoF + SceneView PostFX) WITHOUT dirtying scene
            EchoEditViewClean.Apply();
            var grass = Object.FindFirstObjectByType<EchoGrass>();
            if (grass) grass.RebuildNow();
            var hdTrees = Object.FindFirstObjectByType<EchoHd2dTrees>();
            if (hdTrees) hdTrees.RebuildImmediate(isPreview: true);
            if (EchoDof.Instance) EchoDof.Instance.UpdateFocusImmediate();
            SceneView.RepaintAll();

            sw.Stop();
            Debug.Log(
                $"[EchoValleyBaker] Bake complete in {sw.ElapsedMilliseconds} ms (alreadyBaked={alreadyBaked}): " +
                $"terrain={terrain.terrainData.size.x:F0}x{terrain.terrainData.size.z:F0}m, " +
                $"persisted=({counts.texCount} tex, {counts.matCount} mat, {counts.meshCount} mesh), " +
                $"hidden3DTrees={hiddenTrees}, previewGrass={(grass != null)}, previewHd2dTrees={EchoHd2dTrees.ActiveTreeCount}, " +
                $"sceneDirty={scene.isDirty}.");
        }

        static void EnsureDirectories()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Echo")) AssetDatabase.CreateFolder("Assets", "Echo");
            if (!AssetDatabase.IsValidFolder(RenderConfigDir)) AssetDatabase.CreateFolder("Assets/Echo", "Settings");
            if (!AssetDatabase.IsValidFolder(BakedDir)) AssetDatabase.CreateFolder("Assets/Valley", "Baked");
            if (!AssetDatabase.IsValidFolder(BakedTerrainLayersDir)) AssetDatabase.CreateFolder(BakedDir, "TerrainLayers");
        }

        static void ClearTransientPreviews()
        {
            foreach (var g in Object.FindObjectsByType<EchoGrass>(FindObjectsSortMode.None))
                if (g) g.ClearGenerated();
            foreach (var t in Object.FindObjectsByType<EchoHd2dTrees>(FindObjectsSortMode.None))
                if (t) t.CleanupRuntimeObjects();

            var all = Resources.FindObjectsOfTypeAll<GameObject>();
            for (int i = 0; i < all.Length; i++)
            {
                var go = all[i];
                if (!go || EditorUtility.IsPersistent(go)) continue;
                string n = go.name;
                if (n == "[EchoGrass_Preview]" || n == "[EchoGrass_Runtime]" ||
                    n == "[EchoHd2dTrees_Preview]" || n == "[EchoHd2dTrees_Runtime]" ||
                    n == "[EchoDof_Volume]")
                {
                    Object.DestroyImmediate(go);
                }
            }
        }

        static GameObject FindRootInScene(Scene scene, string name)
        {
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                if (roots[i] && roots[i].name == name) return roots[i];
            return null;
        }

        static void RestoreActiveTreeRenderersForBake(Transform valleyRoot)
        {
            var all = valleyRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var tr = all[i];
                if (!tr || !tr.gameObject.activeInHierarchy) continue;
                string n = tr.name;
                if (!n.StartsWith("tree_", StringComparison.OrdinalIgnoreCase) &&
                    !n.StartsWith("bush_", StringComparison.OrdinalIgnoreCase))
                    continue;
                var mrs = tr.GetComponentsInChildren<MeshRenderer>(true);
                for (int r = 0; r < mrs.Length; r++)
                    if (mrs[r]) mrs[r].enabled = true;
            }
        }

        static EchoRenderConfig EnsureRenderConfigAsset()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<EchoRenderConfig>(RenderConfigPath);
            if (!cfg)
            {
                cfg = ScriptableObject.CreateInstance<EchoRenderConfig>();
                AssetDatabase.CreateAsset(cfg, RenderConfigPath);
                EditorUtility.SetDirty(cfg);
            }
            return cfg;
        }

        static void RebuildBridgeWalkways(Transform valleyRoot, Transform worldGenRoot, Terrain terrain)
        {
            // Remove legacy mis-scaled walkways (which sat at 1/1.75x coordinates)
            var oldWalkways = new List<GameObject>();
            foreach (var tr in valleyRoot.GetComponentsInChildren<Transform>(true))
            {
                if (tr && tr.name == "walkway") oldWalkways.Add(tr.gameObject);
            }
            for (int i = 0; i < oldWalkways.Count; i++) Object.DestroyImmediate(oldWalkways[i]);

            var bridges = new List<Transform>();
            foreach (var tr in valleyRoot.GetComponentsInChildren<Transform>(true))
            {
                if (tr && (tr.name == "20_低拱石桥" || tr.name == "24_木桥"))
                    bridges.Add(tr);
            }

            const float step = 0.30f, halfWidth = 1.45f, ramp = 3.2f;
            int idx = 0;
            foreach (var br in bridges)
            {
                var mr = br.GetComponent<MeshRenderer>();
                var mf = br.GetComponent<MeshFilter>();
                if (!mr || !mf || !mf.sharedMesh) continue;

                // Ensure bridge visual mesh has no blocking MeshCollider on Layer 8
                var oldMc = br.GetComponent<MeshCollider>();
                if (oldMc) Object.DestroyImmediate(oldMc);

                // Temporary MeshCollider on bridge to raycast true arch deck height along its centerline
                var tempMc = br.gameObject.AddComponent<MeshCollider>();
                tempMc.sharedMesh = mf.sharedMesh;
                Physics.SyncTransforms();

                var b = mr.bounds;
                Vector3 axis3 = br.right; axis3.y = 0f;
                Vector2 axis = axis3.sqrMagnitude > 0.001f ? new Vector2(axis3.x, axis3.z).normalized : Vector2.right;
                Vector2 perp = new Vector2(-axis.y, axis.x);
                // Project world bounds onto bridge local axis to get true world span
                float len = Mathf.Max(8f, Mathf.Abs(b.size.x * axis.x) + Mathf.Abs(b.size.z * axis.y));
                Vector2 center = new Vector2(b.center.x, b.center.z);

                int n = Mathf.CeilToInt((len + 2f * ramp) / step) + 1;
                var ps = new Vector2[n];
                var raw = new float[n];
                var ys = new float[n];
                float tBaseY = terrain.transform.position.y;

                for (int i = 0; i < n; i++)
                {
                    float u = -len * 0.5f - ramp + i * step;
                    ps[i] = center + axis * u;
                    float g = tBaseY + terrain.SampleHeight(new Vector3(ps[i].x, 0f, ps[i].y));
                    if (tempMc.Raycast(new Ray(new Vector3(ps[i].x, b.max.y + 3f, ps[i].y), Vector3.down), out var hit, 18f))
                    {
                        // Bridge parapet peaks are taller than deck; deck sits near center-top without parapet spikes
                        float deckEstimate = hit.point.y;
                        if (tempMc.Raycast(new Ray(new Vector3(ps[i].x + perp.x * 0.35f, b.max.y + 3f, ps[i].y + perp.y * 0.35f), Vector3.down), out var hitL, 18f))
                            deckEstimate = Mathf.Min(deckEstimate, hitL.point.y);
                        if (tempMc.Raycast(new Ray(new Vector3(ps[i].x - perp.x * 0.35f, b.max.y + 3f, ps[i].y - perp.y * 0.35f), Vector3.down), out var hitR, 18f))
                            deckEstimate = Mathf.Min(deckEstimate, hitR.point.y);
                        raw[i] = Mathf.Max(deckEstimate, g);
                    }
                    else
                    {
                        raw[i] = g;
                    }
                }

                Object.DestroyImmediate(tempMc);

                for (int i = 0; i < n; i++)
                {
                    float sum = 0f; int cnt = 0;
                    for (int j = Mathf.Max(0, i - 5); j <= Mathf.Min(n - 1, i + 5); j++) { sum += raw[j]; cnt++; }
                    float g = tBaseY + terrain.SampleHeight(new Vector3(ps[i].x, 0f, ps[i].y));
                    ys[i] = Mathf.Max(sum / cnt, g) + 0.04f;
                }

                var vs = new List<Vector3>(n * 2);
                var tris = new List<int>((n - 1) * 6);
                for (int i = 0; i < n; i++)
                {
                    vs.Add(new Vector3(ps[i].x - perp.x * halfWidth, ys[i], ps[i].y - perp.y * halfWidth));
                    vs.Add(new Vector3(ps[i].x + perp.x * halfWidth, ys[i], ps[i].y + perp.y * halfWidth));
                    if (i > 0)
                    {
                        int v = i * 2;
                        tris.Add(v - 2); tris.Add(v - 1); tris.Add(v);
                        tris.Add(v - 1); tris.Add(v + 1); tris.Add(v);
                    }
                }

                var mesh = new Mesh { name = br.name + "_walk_" + idx };
                mesh.SetVertices(vs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                string meshPath = $"{BakedDir}/BridgeWalk_{idx}.asset";
                if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath)) AssetDatabase.DeleteAsset(meshPath);
                AssetDatabase.CreateAsset(mesh, meshPath);
                AssetDatabase.SaveAssets();
                var diskMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) ?? mesh;

                var walkGo = new GameObject("walkway");
                walkGo.transform.SetParent(worldGenRoot, false);
                walkGo.layer = EchoTerrain.WalkLayer;
                var walkMc = walkGo.AddComponent<MeshCollider>();
                walkMc.sharedMesh = diskMesh;
                idx++;
            }

            Debug.Log($"[EchoValleyBaker] Rebuilt {idx} aligned WalkLayer bridge walkways (map 1.75x space).");
        }

        static void BakeGrandTerrainAndTerraces(Terrain terrain, Transform worldGenRoot, bool alreadyBaked)
        {
            if (!alreadyBaked)
            {
                if (AssetDatabase.LoadAssetAtPath<TerrainData>(BakedTerrainPath))
                    AssetDatabase.DeleteAsset(BakedTerrainPath);
                if (!AssetDatabase.CopyAsset(LegacyTerrainPath, BakedTerrainPath))
                    throw new InvalidOperationException($"Failed to copy {LegacyTerrainPath} -> {BakedTerrainPath}");

                var grandData = AssetDatabase.LoadAssetAtPath<TerrainData>(BakedTerrainPath);
                terrain.terrainData = grandData;

                // 1.75x Grand Valley heightmap/alphamap expansion + village snap + Blender 3D stone terraces
                EchoTerraceScene.BakeInEditor(terrain, worldGenRoot, alreadyScaled: false);

                // Split dirt into dirt + soil_farm + soil_forest
                EchoPaintedGround.BakeOnTerrainInPlace(terrain);

                // Upgrade all TerrainLayers with EchoGround diffuse + normal maps and persist under Assets/Valley/Baked/TerrainLayers
                PersistBakedTerrainLayers(grandData);

                if (terrain.materialTemplate)
                {
                    terrain.materialTemplate.EnableKeyword("_NORMALMAP");
                    EditorUtility.SetDirty(terrain.materialTemplate);
                }
                EditorUtility.SetDirty(grandData);
                EditorUtility.SetDirty(terrain);
            }
            else
            {
                var grandData = AssetDatabase.LoadAssetAtPath<TerrainData>(BakedTerrainPath);
                if (grandData && terrain.terrainData != grandData)
                {
                    terrain.terrainData = grandData;
                    EditorUtility.SetDirty(terrain);
                }
                EchoTerraceScene.BakeInEditor(terrain, worldGenRoot, alreadyScaled: true);
                EchoPaintedGround.ApplyPixelGroundCobble();
            }
        }

        static void PersistBakedTerrainLayers(TerrainData grandData)
        {
            var rawLayers = grandData.terrainLayers;
            if (rawLayers == null || rawLayers.Length == 0) return;

            var savedLayers = new TerrainLayer[rawLayers.Length];
            for (int i = 0; i < rawLayers.Length; i++)
            {
                var src = rawLayers[i];
                if (!src) continue;

                var clone = Object.Instantiate(src);
                string baseName = SanitizeAssetName(string.IsNullOrEmpty(src.name) ? $"layer_{i}" : src.name);
                clone.name = baseName;

                string tileKey = ResolveGroundTileKey(src);
                if (!string.IsNullOrEmpty(tileKey))
                    EchoGroundTiles.ApplyToLayer(clone, tileKey);

                string layerPath = $"{BakedTerrainLayersDir}/Layer_{i:D2}_{baseName}.terrainlayer";
                var existing = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
                if (existing)
                {
                    EditorUtility.CopySerialized(clone, existing);
                    Object.DestroyImmediate(clone);
                    EditorUtility.SetDirty(existing);
                    savedLayers[i] = existing;
                }
                else
                {
                    AssetDatabase.CreateAsset(clone, layerPath);
                    EditorUtility.SetDirty(clone);
                    savedLayers[i] = clone;
                }
            }

            grandData.terrainLayers = savedLayers;
        }

        static string ResolveGroundTileKey(TerrainLayer layer)
        {
            string ln = (layer.name ?? string.Empty).ToLowerInvariant();
            string tn = layer.diffuseTexture ? layer.diffuseTexture.name.ToLowerInvariant() : string.Empty;

            if (ln.Contains("grass") || tn.StartsWith("grass")) return "grass";
            if (ln.Contains("moss") || tn.StartsWith("moss")) return "moss";
            if (ln.Contains("cobble") || tn.StartsWith("cobble")) return "cobble";
            if (ln.Contains("soil") || tn.StartsWith("soil") || tn.Contains("mud") || tn.Contains("dirt_floor")) return "soil";
            if (ln.Contains("dirt") || tn.StartsWith("dirt")) return "dirt";
            if (ln.Contains("bank") || tn.StartsWith("bank")) return "bank";
            if (ln.Contains("rock") || tn.Contains("rock"))
            {
                var rockPhoto = Resources.Load<Texture2D>("PolyHaven/Rock/rock_face_01_diff_1k");
                if (rockPhoto) layer.diffuseTexture = rockPhoto;
                return "rock_face_01_diff_1k";
            }
            return tn;
        }

        static Texture2DArray EnsureEchoTilesArrayAsset()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2DArray>(BakedTilesPngPath);
            if (existing && existing.depth == 8 && existing.width == 1024 && existing.height == 1024)
                return existing;

            string[] names = { "plaster", "beam", "planks", "stone", "shingle", "plaster_mask", "thatch", "cloth" };
            const int tileSize = 1024;
            var strip = new Texture2D(tileSize * names.Length, tileSize, TextureFormat.RGBA32, false, true);
            var temp = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);

            try
            {
                for (int i = 0; i < names.Length; i++)
                {
                    string relPath = $"Assets/Resources/EchoMaterials/tile_{names[i]}.png";
                    string fullPath = Path.GetFullPath(relPath);
                    if (!File.Exists(fullPath))
                        throw new FileNotFoundException($"Missing source tile PNG: {fullPath}");

                    byte[] rawPng = File.ReadAllBytes(fullPath);
                    if (!ImageConversion.LoadImage(temp, rawPng, false))
                        throw new InvalidOperationException($"Failed to decode PNG: {relPath}");

                    if (temp.width != tileSize || temp.height != tileSize)
                        throw new InvalidOperationException($"Expected {tileSize}x{tileSize} tile for {relPath}, got {temp.width}x{temp.height}");

                    var slicePx = temp.GetPixels32();
                    strip.SetPixels32(i * tileSize, 0, tileSize, tileSize, slicePx);
                }

                strip.Apply(false, false);
                byte[] outPng = strip.EncodeToPNG();
                File.WriteAllBytes(Path.GetFullPath(BakedTilesPngPath), outPng);
            }
            finally
            {
                Object.DestroyImmediate(temp);
                Object.DestroyImmediate(strip);
            }

            AssetDatabase.ImportAsset(BakedTilesPngPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Texture2DArray>(BakedTilesPngPath);
        }

        static void ConfigureSystemsLightingAndCamera(Scene scene, GameObject valleyGo, EchoRenderConfig cfg)
        {
            // 1. [Systems] root GameObject holding live [ExecuteAlways] authorities
            var systemsGo = FindRootInScene(scene, "[Systems]");
            if (!systemsGo)
            {
                systemsGo = new GameObject("[Systems]");
                SceneManager.MoveGameObjectToScene(systemsGo, scene);
            }

            var look = systemsGo.GetComponent<EchoLook>() ?? systemsGo.AddComponent<EchoLook>();
            look.config = cfg;
            EditorUtility.SetDirty(look);

            var dofComp = systemsGo.GetComponent<EchoDof>() ?? systemsGo.AddComponent<EchoDof>();
            dofComp.config = cfg;
            EditorUtility.SetDirty(dofComp);

            var bounce = systemsGo.GetComponent<EchoBounce>() ?? systemsGo.AddComponent<EchoBounce>();
            EditorUtility.SetDirty(bounce);

            var hd2dTrees = systemsGo.GetComponent<EchoHd2dTrees>() ?? systemsGo.AddComponent<EchoHd2dTrees>();
            EditorUtility.SetDirty(hd2dTrees);

            // 2. Sun directional light
            Light sun = RenderSettings.sun;
            if (!sun)
            {
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l && l.type == LightType.Directional) { sun = l; break; }
            }
            if (sun)
            {
                sun.transform.rotation = Quaternion.Euler(cfg.daySunEuler);
                sun.color = cfg.daySunColor;
                sun.intensity = cfg.daySunIntensity;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = cfg.daySunShadowStrength;
                RenderSettings.sun = sun;
                EditorUtility.SetDirty(sun);
                EditorUtility.SetDirty(sun.transform);
            }

            // 3. TimeOfDay wired to EchoRenderConfig & Day (blend = 0)
            var tod = Object.FindFirstObjectByType<EchoTimeOfDay>();
            if (!tod) tod = systemsGo.AddComponent<EchoTimeOfDay>();
            tod.config = cfg;
            if (sun) tod.sun = sun;
            tod.Set(false, instant: true);
            EditorUtility.SetDirty(tod);

            // 4. Scene RenderSettings (Trilight + ExponentialSquared Fog + Skybox)
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = cfg.dayAmbIntensity;
            RenderSettings.ambientSkyColor = cfg.dayAmbSky;
            RenderSettings.ambientEquatorColor = cfg.dayAmbEquator;
            RenderSettings.ambientGroundColor = cfg.dayAmbGround;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = cfg.dayNearHaze;
            RenderSettings.fogDensity = cfg.dayFogDensity;
            EchoSky.Apply();

            // 5. Main Camera: Golden Diorama 22 deg pitch, 29.5m distance, +2.8m shift, FOV 22 deg, Far 850m
            var mainCam = Camera.main;
            if (!mainCam)
            {
                var camGo = GameObject.Find("Main Camera");
                if (camGo) mainCam = camGo.GetComponent<Camera>();
            }
            if (mainCam)
            {
                mainCam.fieldOfView = cfg.cameraFov;
                mainCam.nearClipPlane = 0.5f;
                mainCam.farClipPlane = cfg.cameraFarClip;
                mainCam.allowHDR = true;
                mainCam.allowMSAA = false;

                var camData = mainCam.GetComponent<UniversalAdditionalCameraData>()
                              ?? mainCam.gameObject.AddComponent<UniversalAdditionalCameraData>();
                camData.renderPostProcessing = true;
                camData.antialiasing = AntialiasingMode.None;
                EditorUtility.SetDirty(camData);

                var echoCam = mainCam.GetComponent<EchoCamera>();
                Vector3 heroPos = Vector3.zero;
                var hero = EchoWorldState.ResolveHero();
                if (!hero)
                {
                    var p = Object.FindFirstObjectByType<EchoPlayer>();
                    if (p) hero = p.transform;
                }
                if (hero) heroPos = hero.position;

                Vector3 bakedOffset = cfg.ComputeCameraOffset();
                if (echoCam)
                {
                    if (hero) echoCam.target = hero;
                    echoCam.offset = bakedOffset;
                    EditorUtility.SetDirty(echoCam);
                }

                mainCam.transform.rotation = Quaternion.Euler(cfg.cameraPitch, 0f, 0f);
                mainCam.transform.position = heroPos + bakedOffset;
                EditorUtility.SetDirty(mainCam);
                EditorUtility.SetDirty(mainCam.transform);
            }

            bounce.ApplyBounce();
        }

        static void BakeUrpAndPostFxAssets(EchoRenderConfig cfg)
        {
            // 1. EchoURP.asset
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Echo/EchoURP.asset");
            if (urp)
            {
                urp.supportsHDR = true;
                urp.supportsCameraDepthTexture = true;
                urp.supportsCameraOpaqueTexture = true;
                urp.maxAdditionalLightsCount = 8;
                urp.shadowDistance = 135f;
                urp.shadowCascadeCount = 4;
                var soUrp = new SerializedObject(urp);
                var softProp = soUrp.FindProperty("m_SoftShadowsSupported");
                if (softProp != null) softProp.boolValue = true;
                var msaaProp = soUrp.FindProperty("m_MSAA");
                if (msaaProp != null) msaaProp.intValue = 1;
                soUrp.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(urp);
            }

            // 2. EchoRenderer.asset (Painterly OFF, TiltShift OFF, EchoHaze ON, SSAO ON)
            var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Echo/EchoRenderer.asset");
            if (rendererData)
            {
                const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                foreach (var f in rendererData.rendererFeatures)
                {
                    if (!f) continue;
                    if (f is ScreenSpaceAmbientOcclusion ao)
                    {
                        var sf = ao.GetType().GetField("m_Settings", BindingFlags.NonPublic | BindingFlags.Instance);
                        var st = sf?.GetValue(ao);
                        if (st != null)
                        {
                            var sty = st.GetType();
                            sty.GetField("Radius", any)?.SetValue(st, 0.38f);
                            sty.GetField("Intensity", any)?.SetValue(st, 1.45f);
                            sty.GetField("DirectLightingStrength", any)?.SetValue(st, 0.30f);
                            sty.GetField("Falloff", any)?.SetValue(st, 85f);
                            sf.SetValue(ao, st);
                        }
                        ao.SetActive(true);
                        EditorUtility.SetDirty(ao);
                    }
                    else if (f is FullScreenPassRendererFeature fs)
                    {
                        string sname = fs.passMaterial && fs.passMaterial.shader ? fs.passMaterial.shader.name : string.Empty;
                        if (f.name == "Painterly" || f.name == "TiltShift" || sname == "Echo/TiltShift")
                        {
                            f.SetActive(false);
                        }
                        else if (f.name == "EchoHaze" || sname == "Echo/Haze")
                        {
                            f.SetActive(true);
                        }
                        EditorUtility.SetDirty(f);
                    }
                }
                rendererData.SetDirty();
                EditorUtility.SetDirty(rendererData);
            }

            // 3. EchoHaze.mat
            var hazeMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Echo/EchoHaze.mat");
            if (hazeMat)
            {
                Vector3 sunDir = -(Quaternion.Euler(cfg.daySunEuler) * Vector3.forward);
                hazeMat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
                hazeMat.SetColor("_HazeColor", cfg.dayNearHaze);
                hazeMat.SetColor("_FarColor", cfg.dayFarHaze);
                if (hazeMat.HasProperty("_NearStart")) hazeMat.SetFloat("_NearStart", cfg.dayHazeNearStart);
                hazeMat.SetFloat("_Density", cfg.dayHazeDensity);
                hazeMat.SetFloat("_Scatter", cfg.dayScatter);
                hazeMat.SetFloat("_FarMix", 0.72f);
                hazeMat.SetFloat("_BaseAO", 0f);
                hazeMat.SetFloat("_Grime", 0f);
                hazeMat.SetFloat("_Facade", 0f);
                hazeMat.SetFloat("_Masonry", 0f);
                hazeMat.SetFloat("_Dapple", 0f);
                hazeMat.SetFloat("_Ridge", 0f);
                hazeMat.SetFloat("_EdgeLight", 0f);
                hazeMat.SetFloat("_GrassVar", 0.22f);
                EditorUtility.SetDirty(hazeMat);
            }

            // 4. PostFX.asset (ACES + Day Cinema Grade + Bokeh DoF fallback)
            var postFx = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Echo/PostFX.asset");
            if (postFx)
            {
                // Scrub any dangling/null component slots so Volume.profile instantiation in Play Mode never throws MissingReferenceException.
                if (postFx.components != null)
                {
                    for (int ci = postFx.components.Count - 1; ci >= 0; ci--)
                    {
                        if (!postFx.components[ci])
                            postFx.components.RemoveAt(ci);
                    }
                }
                if (postFx.Has<DepthOfField>())
                {
                    var oldDof = default(DepthOfField);
                    if (postFx.TryGet(out oldDof) && oldDof)
                    {
                        postFx.Remove<DepthOfField>();
                        if (AssetDatabase.Contains(oldDof))
                            AssetDatabase.RemoveObjectFromAsset(oldDof);
                        Object.DestroyImmediate(oldDof, true);
                    }
                }

                if (!postFx.TryGet(out Tonemapping tm)) tm = postFx.Add<Tonemapping>(true);
                EnsureVolumeSubAsset(postFx, tm);
                tm.active = true;
                tm.mode.Override(TonemappingMode.ACES);
                EditorUtility.SetDirty(tm);

                if (!postFx.TryGet(out ColorAdjustments ca)) ca = postFx.Add<ColorAdjustments>(true);
                EnsureVolumeSubAsset(postFx, ca);
                ca.active = true;
                ca.colorFilter.Override(Color.white);
                ca.postExposure.Override(cfg.dayPostExposure);
                ca.contrast.Override(cfg.dayContrast);
                ca.saturation.Override(cfg.saturation);
                EditorUtility.SetDirty(ca);

                if (!postFx.TryGet(out SplitToning st)) st = postFx.Add<SplitToning>(true);
                EnsureVolumeSubAsset(postFx, st);
                st.active = true;
                st.shadows.Override(cfg.dayShadowTone);
                st.highlights.Override(cfg.dayHighlightTone);
                st.balance.Override(cfg.splitBalance);
                EditorUtility.SetDirty(st);

                if (!postFx.TryGet(out LiftGammaGain lg)) lg = postFx.Add<LiftGammaGain>(true);
                EnsureVolumeSubAsset(postFx, lg);
                lg.active = true;
                lg.lift.Override(new Vector4(1f, 1f, 1f, 0.008f));
                lg.gamma.Override(new Vector4(1f, 1f, 1f, 0.01f));
                EditorUtility.SetDirty(lg);

                if (!postFx.TryGet(out Bloom bl)) bl = postFx.Add<Bloom>(true);
                EnsureVolumeSubAsset(postFx, bl);
                bl.active = true;
                bl.threshold.Override(cfg.dayBloomThreshold);
                bl.intensity.Override(cfg.dayBloomIntensity);
                bl.scatter.Override(cfg.bloomScatter);
                bl.clamp.Override(cfg.bloomClamp);
                EditorUtility.SetDirty(bl);

                if (!postFx.TryGet(out Vignette vg)) vg = postFx.Add<Vignette>(true);
                EnsureVolumeSubAsset(postFx, vg);
                vg.active = true;
                vg.color.Override(Color.black);
                vg.intensity.Override(cfg.vignetteIntensity);
                vg.smoothness.Override(cfg.vignetteSmoothness);
                vg.rounded.Override(true);
                EditorUtility.SetDirty(vg);

                EditorUtility.SetDirty(postFx);
            }
        }

        static void EnsureVolumeSubAsset(VolumeProfile profile, VolumeComponent comp)
        {
            if (profile && comp && !EditorUtility.IsPersistent(comp))
                AssetDatabase.AddObjectToAsset(comp, profile);
        }

        static (int texCount, int matCount, int meshCount) PersistSceneSubAssets(Scene scene)
        {
            var referencedMeshes = new HashSet<Object>();
            var referencedMats = new HashSet<Object>();
            var referencedTexs = new HashSet<Object>();

            var homeGo = GameObject.Find("House_Home");
            var homeTr = homeGo ? homeGo.transform : null;

            var roots = scene.GetRootGameObjects();
            for (int r = 0; r < roots.Length; r++)
            {
                var root = roots[r];
                if (!root || IsDontSave(root)) continue;

                var transforms = root.GetComponentsInChildren<Transform>(true);
                for (int t = 0; t < transforms.Length; t++)
                {
                    var tr = transforms[t];
                    if (!tr || IsDontSave(tr.gameObject)) continue;
                    if (homeTr && tr.IsChildOf(homeTr)) continue;

                    var mf = tr.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh && !IsDontSave(mf.sharedMesh))
                        referencedMeshes.Add(mf.sharedMesh);

                    var mc = tr.GetComponent<MeshCollider>();
                    if (mc && mc.sharedMesh && !IsDontSave(mc.sharedMesh))
                        referencedMeshes.Add(mc.sharedMesh);

                    var ren = tr.GetComponent<Renderer>();
                    if (ren)
                    {
                        var mats = ren.sharedMaterials;
                        if (mats != null)
                        {
                            for (int m = 0; m < mats.Length; m++)
                            {
                                var mat = mats[m];
                                if (!mat || IsDontSave(mat)) continue;
                                referencedMats.Add(mat);
                                CollectMaterialTextures(mat, referencedTexs);
                            }
                        }
                    }
                }
            }

            var stageMeshes = new HashSet<Object>();
            var buildingMeshes = new HashSet<Object>();
            var propMeshes = new HashSet<Object>();
            foreach (var obj in referencedMeshes)
            {
                if (!obj) continue;
                string mn = obj.name ?? string.Empty;
                if (mn.Contains("PolyHaven Roof Split") || mn.Contains("House details") || mn.Contains("Window "))
                    buildingMeshes.Add(obj);
                else if (mn.Contains("(Tiles)"))
                    propMeshes.Add(obj);
                else
                    stageMeshes.Add(obj);
            }

            int texCount = SyncBakedContainer(BakedTexturesPath, "Textures", referencedTexs);
            int matCount = SyncBakedContainer(BakedMaterialsPath, "Materials", referencedMats);
            int meshCount = SyncBakedContainer(BakedMeshesPath, "Meshes_Stage", stageMeshes)
                          + SyncShardedMeshContainers(scene, BakedMeshesBuildingsPrefix, "Meshes_Buildings", buildingMeshes, LegacyBakedMeshesBuildingsPath)
                          + SyncBakedContainer(BakedMeshesPropsPath, "Meshes_Props", propMeshes);

            return (texCount, matCount, meshCount);
        }

        static long EstimateMeshBytes(Mesh m)
        {
            if (!m) return 0L;
            long vBytes = (long)m.vertexCount * 64L;
            long iBytes = 0L;
            for (int s = 0; s < m.subMeshCount; s++)
                iBytes += (long)m.GetIndexCount(s) * 4L;
            return vBytes + iBytes + 4096L;
        }

        static int SyncShardedMeshContainers(Scene scene, string pathPrefix, string category, HashSet<Object> buildingMeshes, string legacyPath)
        {
            var sorted = new List<Mesh>(buildingMeshes.Count);
            foreach (var obj in buildingMeshes)
            {
                if (obj is Mesh m) sorted.Add(m);
            }
            sorted.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            var buckets = new List<HashSet<Object>>();
            var targetShardByMesh = new Dictionary<Mesh, int>();
            var cur = new HashSet<Object>();
            long curBytes = 0L;

            foreach (var m in sorted)
            {
                long est = EstimateMeshBytes(m);
                if (cur.Count > 0 && curBytes + est > MaxBuildingShardEstBytes)
                {
                    buckets.Add(cur);
                    cur = new HashSet<Object>();
                    curBytes = 0L;
                }
                targetShardByMesh[m] = buckets.Count;
                cur.Add(m);
                curBytes += est;
            }
            if (cur.Count > 0 || buckets.Count == 0) buckets.Add(cur);

            // If any persistent mesh currently lives in a different asset (e.g., legacy unsharded file or another shard),
            // clone it in memory and rebind scene MeshFilters/MeshColliders BEFORE deleting the old container asset.
            var cloneMap = new Dictionary<Mesh, Mesh>();
            for (int i = 0; i < sorted.Count; i++)
            {
                var m = sorted[i];
                int shardIdx = targetShardByMesh[m];
                string targetPath = $"{pathPrefix}_{shardIdx}.asset";
                string existingPath = EditorUtility.IsPersistent(m) ? AssetDatabase.GetAssetPath(m) : string.Empty;
                if (!string.IsNullOrEmpty(existingPath) && existingPath != targetPath)
                {
                    var clone = Object.Instantiate(m);
                    clone.name = m.name;
                    clone.hideFlags = HideFlags.None;
                    cloneMap[m] = clone;
                    buckets[shardIdx].Remove(m);
                    buckets[shardIdx].Add(clone);
                }
            }

            if (cloneMap.Count > 0)
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (!root) continue;
                    foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf && mf.sharedMesh && cloneMap.TryGetValue(mf.sharedMesh, out var rep))
                        {
                            mf.sharedMesh = rep;
                            EditorUtility.SetDirty(mf);
                        }
                    }
                    foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true))
                    {
                        if (mc && mc.sharedMesh && cloneMap.TryGetValue(mc.sharedMesh, out var rep))
                        {
                            mc.sharedMesh = rep;
                            EditorUtility.SetDirty(mc);
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(legacyPath) && File.Exists(Path.GetFullPath(legacyPath)))
                AssetDatabase.DeleteAsset(legacyPath);

            for (int s = 0; s < 16; s++)
            {
                string sp = $"{pathPrefix}_{s}.asset";
                if (s >= buckets.Count && File.Exists(Path.GetFullPath(sp)))
                    AssetDatabase.DeleteAsset(sp);
            }

            int total = 0;
            for (int i = 0; i < buckets.Count; i++)
            {
                string shardPath = $"{pathPrefix}_{i}.asset";
                total += SyncBakedContainer(shardPath, $"{category}_{i}", buckets[i]);
            }
            return total;
        }

        static void CollectMaterialTextures(Material mat, HashSet<Object> referencedTexs)
        {
            if (!mat || !mat.shader) return;
            var propIds = mat.GetTexturePropertyNameIDs();
            for (int i = 0; i < propIds.Length; i++)
            {
                var tex = mat.GetTexture(propIds[i]);
                if (!tex || IsDontSave(tex)) continue;
                if (tex is Texture2D t2d)
                    referencedTexs.Add(t2d);
            }
        }

        static int SyncBakedContainer(string assetPath, string category, HashSet<Object> referencedObjects)
        {
            var container = AssetDatabase.LoadAssetAtPath<EchoBakedContainer>(assetPath);
            if (!container)
            {
                container = ScriptableObject.CreateInstance<EchoBakedContainer>();
                container.name = Path.GetFileNameWithoutExtension(assetPath);
                container.category = category;
                AssetDatabase.CreateAsset(container, assetPath);
            }

            // Prune stale sub-assets from earlier bakes so file size never grows on re-bake
            var existingSubAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (int i = 0; i < existingSubAssets.Length; i++)
            {
                var sub = existingSubAssets[i];
                if (!sub || sub == container) continue;
                if (!referencedObjects.Contains(sub))
                {
                    AssetDatabase.RemoveObjectFromAsset(sub);
                    Object.DestroyImmediate(sub, true);
                }
            }

            int persistedCount = 0;
            int idx = 0;
            foreach (var obj in referencedObjects)
            {
                if (!obj) continue;
                if (!EditorUtility.IsPersistent(obj))
                {
                    if (string.IsNullOrWhiteSpace(obj.name))
                        obj.name = $"{category}_{idx}";
                    obj.hideFlags = HideFlags.None;
                    AssetDatabase.AddObjectToAsset(obj, container);
                    EditorUtility.SetDirty(obj);
                    persistedCount++;
                }
                else if (AssetDatabase.GetAssetPath(obj) == assetPath)
                {
                    EditorUtility.SetDirty(obj);
                    persistedCount++;
                }
                idx++;
            }

            EditorUtility.SetDirty(container);
            return persistedCount;
        }

        static bool IsDontSave(Object obj)
        {
            if (!obj) return true;
            return (obj.hideFlags & (HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave)) != 0;
        }

        static string SanitizeAssetName(string raw)
        {
            var chars = raw.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
                    chars[i] = '_';
            }
            return new string(chars);
        }
    }
}
