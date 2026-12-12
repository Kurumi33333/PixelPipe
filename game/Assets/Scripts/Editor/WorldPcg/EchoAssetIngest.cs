using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Converts imported .glb/.obj/.fbx models into normalized, BoxCollider-equipped Prefabs
    /// under Assets/Valley/Prefabs/ and refreshes PcgAssetCatalog.
    /// </summary>
    public static class EchoAssetIngest
    {
        [MenuItem("Echo/Assets/Ingest 01_木梁茅草小屋 GLB")]
        public static void IngestThatchCottage()
        {
            const string glbPath = "Assets/Valley/House/01_木梁茅草小屋.glb";
            const string prefabPath = "Assets/Valley/Prefabs/Buildings/01_木梁茅草小屋.prefab";
            IngestGlbToPrefab(glbPath, prefabPath, targetHeightMeters: 3.8f);
            PcgAssetScanner.ScanAndSave();
            EchoArchitectureGuard.ValidateAll();
        }

        [MenuItem("Echo/Assets/Ingest Downloaded GLB Pack (Cottage, Well, 13 Mossy Rocks)")]
        public static void IngestDownloadedGlbPack()
        {
            const string cottageGlb = "Assets/Valley/House/forest_cottage_house.glb";
            const string wellGlb = "Assets/Valley/Models/Props/medieval_stone_well_low_512px.glb";
            const string rocksGlb = "Assets/Valley/Models/Nature/mossy_rock_kit_13pcs_low_512px.glb";

            const string cottagePrefab = "Assets/Valley/Prefabs/Buildings/forest_cottage_house.prefab";
            const string wellPrefab = "Assets/Valley/Prefabs/Props/medieval_stone_well.prefab";
            const string rocksFolder = "Assets/Valley/Prefabs/Nature";

            var created = new List<GameObject>();

            var cottage = IngestGlbToPrefabNativeScale(cottageGlb, cottagePrefab);
            if (cottage) created.Add(cottage);

            var well = IngestGlbToPrefabNativeScale(wellGlb, wellPrefab);
            if (well) created.Add(well);

            created.AddRange(IngestGlbChildrenAsPrefabs(rocksGlb, rocksFolder, "Mossy"));

            AssetDatabase.SaveAssets();
            PcgAssetScanner.ScanAndSave();
            EchoArchitectureGuard.ValidateAll();

            Debug.Log($"[EchoAssetIngest] Downloaded GLB pack ingest complete: {created.Count} prefabs created/updated.");
        }

        public static GameObject IngestGlbToPrefabNativeScale(string glbAssetPath, string prefabAssetPath)
        {
            AssetDatabase.ImportAsset(glbAssetPath, ImportAssetOptions.ForceUpdate);
            var srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(glbAssetPath);
            if (!srcAsset)
            {
                Debug.LogError($"[EchoAssetIngest] Failed to load GLB GameObject at {glbAssetPath}");
                return null;
            }

            string dir = Path.GetDirectoryName(prefabAssetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir))
                EnsureFolder(dir);

            string stem = Path.GetFileNameWithoutExtension(prefabAssetPath);
            var root = new GameObject(stem);
            var child = PrefabUtility.InstantiatePrefab(srcAsset) as GameObject;
            if (!child)
            {
                Object.DestroyImmediate(root);
                Debug.LogError($"[EchoAssetIngest] Failed to instantiate GLB at {glbAssetPath}");
                return null;
            }
            child.transform.SetParent(root.transform, false);
            child.transform.localScale = Vector3.one;

            if (TryComputeBounds(child, out Bounds b))
                child.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);

            if (TryComputeBounds(root, out Bounds finalBounds))
            {
                var col = root.AddComponent<BoxCollider>();
                col.center = finalBounds.center - root.transform.position;
                col.size = new Vector3(
                    Mathf.Max(0.2f, finalBounds.size.x),
                    Mathf.Max(0.2f, finalBounds.size.y),
                    Mathf.Max(0.2f, finalBounds.size.z));
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabAssetPath);
            LogPrefabSummary(prefabAssetPath, root);
            Object.DestroyImmediate(root);
            return prefab;
        }

        public static List<GameObject> IngestGlbChildrenAsPrefabs(string glbAssetPath, string prefabFolder, string namePrefix)
        {
            var results = new List<GameObject>();
            AssetDatabase.ImportAsset(glbAssetPath, ImportAssetOptions.ForceUpdate);
            var srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(glbAssetPath);
            if (!srcAsset)
            {
                Debug.LogError($"[EchoAssetIngest] Failed to load GLB GameObject at {glbAssetPath}");
                return results;
            }

            EnsureFolder(prefabFolder);
            Matrix4x4 rootW2L = srcAsset.transform.worldToLocalMatrix;

            foreach (var mf in srcAsset.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf ? mf.GetComponent<MeshRenderer>() : null;
                if (!mf || !mf.sharedMesh || !mr) continue;

                string rawName = mf.gameObject.name;
                string prefabName = string.IsNullOrEmpty(namePrefix) || rawName.StartsWith(namePrefix, System.StringComparison.OrdinalIgnoreCase)
                    ? rawName
                    : namePrefix + rawName;
                string prefabPath = $"{prefabFolder.TrimEnd('/')}/{prefabName}.prefab";

                var root = new GameObject(prefabName);
                var meshHolder = new GameObject("Mesh");
                meshHolder.transform.SetParent(root.transform, false);

                Matrix4x4 rel = rootW2L * mf.transform.localToWorldMatrix;
                meshHolder.transform.localRotation = rel.rotation;
                meshHolder.transform.localScale = rel.lossyScale;

                var dstMf = meshHolder.AddComponent<MeshFilter>();
                dstMf.sharedMesh = mf.sharedMesh;
                var dstMr = meshHolder.AddComponent<MeshRenderer>();
                dstMr.sharedMaterials = mr.sharedMaterials;
                dstMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                dstMr.receiveShadows = true;

                if (TryComputeBounds(meshHolder, out Bounds b))
                    meshHolder.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);

                if (TryComputeBounds(root, out Bounds finalBounds))
                {
                    var col = root.AddComponent<BoxCollider>();
                    col.center = finalBounds.center - root.transform.position;
                    col.size = new Vector3(
                        Mathf.Max(0.2f, finalBounds.size.x),
                        Mathf.Max(0.2f, finalBounds.size.y),
                        Mathf.Max(0.2f, finalBounds.size.z));
                }

                var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                LogPrefabSummary(prefabPath, root);
                Object.DestroyImmediate(root);
                if (prefab) results.Add(prefab);
            }

            return results;
        }

        static void LogPrefabSummary(string prefabPath, GameObject instance)
        {
            int tris = 0;
            var shaders = new HashSet<string>();
            int matCount = 0;
            foreach (var mf in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf || !mf.sharedMesh) continue;
                tris += mf.sharedMesh.triangles.Length / 3;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr && mr.sharedMaterials != null)
                {
                    foreach (var m in mr.sharedMaterials)
                    {
                        if (!m) continue;
                        matCount++;
                        if (m.shader) shaders.Add(m.shader.name);
                    }
                }
            }
            TryComputeBounds(instance, out Bounds b);
            Debug.Log($"[EchoAssetIngest] Saved {prefabPath} | tris={tris}, size={b.size:F3}, minY={b.min.y:F4}, mats={matCount}, shaders=[{string.Join(", ", shaders)}]");
        }

        [MenuItem("Echo/Assets/Ingest Room01 Rocks & Props")]
        public static void IngestDietRocksAndHomesteadProps()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string dietDir = Path.Combine(repoRoot, "local", "keep", "diet");
            string fbxDir = Path.Combine(repoRoot, "local", "keep", "fantastic-village", "3d", "props");
            string fbxTexDir = Path.Combine(repoRoot, "local", "keep", "fantastic-village", "2d", "textures");

            const string tmpRel = "Assets/_TmpIngest";
            Directory.CreateDirectory(Path.GetFullPath(tmpRel));
            EnsureFolder($"{ValleyKit.PrefabRoot}/Nature");
            EnsureFolder($"{ValleyKit.MeshRoot}/Nature");
            EnsureFolder($"{ValleyKit.MatRoot}/Nature");
            EnsureFolder($"{ValleyKit.PrefabRoot}/Props");
            EnsureFolder($"{ValleyKit.MeshRoot}/Props");
            EnsureFolder($"{ValleyKit.MatRoot}/Props");
            EnsureFolder("Assets/Valley/Textures/Props");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            try
            {
                // 1. Mossy Boulders & Rocks from local/keep/diet/
                var rocks = new (string file, string outName, float targetH)[]
                {
                    ("rock_07_out.obj", "rock_07", 1.05f),
                    ("rock_09_out.obj", "rock_09", 1.25f),
                    ("rock_moss_set_01_out.obj", "rock_moss_set_01", 1.35f),
                    ("rock_moss_set_02_out.obj", "rock_moss_set_02", 1.20f),
                    ("stone_01_out.obj", "stone_01", 0.85f),
                };

                foreach (var (file, outName, targetH) in rocks)
                {
                    string src = Path.Combine(dietDir, file);
                    if (!File.Exists(src))
                    {
                        Debug.LogWarning($"[EchoAssetIngest] Missing diet rock: {src}");
                        continue;
                    }
                    string tmpAsset = $"{tmpRel}/{file}";
                    File.Copy(src, Path.GetFullPath(tmpAsset), true);
                    AssetDatabase.ImportAsset(tmpAsset, ImportAssetOptions.ForceSynchronousImport);
                    var imported = AssetDatabase.LoadAssetAtPath<GameObject>(tmpAsset);
                    if (!imported) continue;

                    var mat = NatureKit.Mat(outName);
                    if (mat)
                    {
                        mat.SetColor("_Color", new Color(0.56f, 0.54f, 0.49f, 1f));
                        mat.SetFloat("_MossMix", outName.Contains("moss") ? 0.54f : 0.24f);
                        EditorUtility.SetDirty(mat);
                    }

                    BakeMergedPrefab(
                        imported,
                        outName,
                        targetH,
                        $"{ValleyKit.MeshRoot}/Nature/{outName}.asset",
                        $"{ValleyKit.PrefabRoot}/Nature/{outName}.prefab",
                        matOverride: mat,
                        propTexDir: null);
                }

                // 2. Homestead Props from local/keep/fantastic-village/
                CopyPropTextures(fbxTexDir, "Assets/Valley/Textures/Props");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var props = new (string fbx, string outName, float targetH)[]
                {
                    ("SM_PROP_well.fbx", "Prop_Well", 1.85f),
                    ("SM_PROP_barrel_01.fbx", "Prop_Barrel", 0.92f),
                    ("SM_PROP_fence_v01_01.fbx", "Prop_Fence", 1.05f),
                    ("SM_PROP_firepit_woodpile.fbx", "Prop_Woodpile", 0.65f),
                };

                foreach (var (fbx, outName, targetH) in props)
                {
                    string src = Path.Combine(fbxDir, fbx);
                    if (!File.Exists(src))
                    {
                        Debug.LogWarning($"[EchoAssetIngest] Missing village prop: {src}");
                        continue;
                    }
                    string tmpAsset = $"{tmpRel}/{fbx}";
                    File.Copy(src, Path.GetFullPath(tmpAsset), true);
                    AssetDatabase.ImportAsset(tmpAsset, ImportAssetOptions.ForceSynchronousImport);
                    var imported = AssetDatabase.LoadAssetAtPath<GameObject>(tmpAsset);
                    if (!imported) continue;

                    BakeMultiSubmeshPrefab(
                        imported,
                        outName,
                        targetH,
                        $"{ValleyKit.MeshRoot}/Props/{outName}.asset",
                        $"{ValleyKit.PrefabRoot}/Props/{outName}.prefab",
                        "Assets/Valley/Textures/Props");
                }

                AssetDatabase.SaveAssets();
            }
            finally
            {
                AssetDatabase.DeleteAsset(tmpRel);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            PcgAssetScanner.ScanAndSave();
            EchoArchitectureGuard.ValidateAll();
        }

        static void CopyPropTextures(string srcTexDir, string dstRelDir)
        {
            string[] files =
            {
                "T_rooftiles_05_BC.png",
                "T_metal_02_BC.png",
                "T_metal_01_N.png",
                "T_wood_05_BC.png",
                "T_wood_05_N.png",
                "T_stonebrick_02_BC.png",
                "T_stonebrick_01_N.png",
                "T_wood_detail_01_BC.png",
                "T_rope.png",
                "T_wood_planks_03_BC.png",
                "T_wood_planks_05_BC.png",
                "T_wood_planks_05_N.png",
                "T_wood_06_BC.png",
                "T_wood_06_N.png",
            };

            foreach (var f in files)
            {
                string src = Path.Combine(srcTexDir, f);
                if (!File.Exists(src)) continue;
                string dstRel = $"{dstRelDir}/{f}";
                string dstFull = Path.GetFullPath(dstRel);
                if (!File.Exists(dstFull))
                {
                    File.Copy(src, dstFull, true);
                    AssetDatabase.ImportAsset(dstRel, ImportAssetOptions.ForceSynchronousImport);
                }
                if (f.EndsWith("_N.png", System.StringComparison.OrdinalIgnoreCase))
                {
                    var ti = AssetImporter.GetAtPath(dstRel) as TextureImporter;
                    if (ti && ti.textureType != TextureImporterType.NormalMap)
                    {
                        ti.textureType = TextureImporterType.NormalMap;
                        ti.SaveAndReimport();
                    }
                }
            }
        }

        static void BakeMergedPrefab(
            GameObject srcAsset,
            string name,
            float targetHeightMeters,
            string meshPath,
            string prefabPath,
            Material matOverride,
            string propTexDir)
        {
            var combines = new List<CombineInstance>();
            var w2r = srcAsset.transform.worldToLocalMatrix;
            foreach (var mf in srcAsset.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf || !mf.sharedMesh) continue;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                    combines.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = s, transform = w2r * mf.transform.localToWorldMatrix });
            }
            if (combines.Count == 0) return;

            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(combines.ToArray(), true, true);
            NormalizeMeshBottomCenter(mesh, targetHeightMeters);

            var savedMesh = SaveOrReplaceMeshAsset(mesh, meshPath);
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = matOverride;
            AddNormalizedBoxCollider(go, savedMesh.bounds);
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            Debug.Log($"[EchoAssetIngest] Saved rock prefab {prefabPath} ({savedMesh.triangles.Length / 3} tris, size {savedMesh.bounds.size})");
        }

        static void BakeMultiSubmeshPrefab(
            GameObject srcAsset,
            string name,
            float targetHeightMeters,
            string meshPath,
            string prefabPath,
            string propTexDir)
        {
            var matGroups = new List<(Material mat, List<CombineInstance> items)>();
            var matToIdx = new Dictionary<Material, int>();
            var w2r = srcAsset.transform.worldToLocalMatrix;

            foreach (var mf in srcAsset.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf ? mf.GetComponent<MeshRenderer>() : null;
                if (!mf || !mf.sharedMesh || !mr) continue;
                var shared = mr.sharedMaterials;
                int subCount = mf.sharedMesh.subMeshCount;
                for (int s = 0; s < subCount; s++)
                {
                    Material srcMat = (shared != null && s < shared.Length) ? shared[s] : null;
                    Material mapped = GetOrCreatePropMaterial(name, srcMat ? srcMat.name : $"sub_{s}", propTexDir);
                    if (!matToIdx.TryGetValue(mapped, out int idx))
                    {
                        idx = matGroups.Count;
                        matToIdx[mapped] = idx;
                        matGroups.Add((mapped, new List<CombineInstance>()));
                    }
                    matGroups[idx].items.Add(new CombineInstance
                    {
                        mesh = mf.sharedMesh,
                        subMeshIndex = s,
                        transform = w2r * mf.transform.localToWorldMatrix
                    });
                }
            }
            if (matGroups.Count == 0) return;

            var perMatCombines = new List<CombineInstance>(matGroups.Count);
            var matsOut = new Material[matGroups.Count];
            for (int i = 0; i < matGroups.Count; i++)
            {
                var subMesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                subMesh.CombineMeshes(matGroups[i].items.ToArray(), true, true);
                perMatCombines.Add(new CombineInstance { mesh = subMesh, subMeshIndex = 0, transform = Matrix4x4.identity });
                matsOut[i] = matGroups[i].mat;
            }

            var finalMesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            finalMesh.CombineMeshes(perMatCombines.ToArray(), false, false);
            for (int i = 0; i < perMatCombines.Count; i++)
                Object.DestroyImmediate(perMatCombines[i].mesh);

            NormalizeMeshBottomCenter(finalMesh, targetHeightMeters);
            var savedMesh = SaveOrReplaceMeshAsset(finalMesh, meshPath);

            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = matsOut;
            AddNormalizedBoxCollider(go, savedMesh.bounds);
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            Debug.Log($"[EchoAssetIngest] Saved prop prefab {prefabPath} ({savedMesh.triangles.Length / 3} tris, size {savedMesh.bounds.size})");
        }

        static Material GetOrCreatePropMaterial(string propName, string srcMatName, string propTexDir)
        {
            string key = (srcMatName ?? string.Empty).ToLowerInvariant();
            string diffFile = "T_wood_05_BC.png";
            string normFile = "T_wood_05_N.png";
            string slotTag = "wood05";

            if (key.Contains("rooftiles"))
            {
                diffFile = "T_rooftiles_05_BC.png";
                normFile = null;
                slotTag = "rooftiles05";
            }
            else if (key.Contains("stone"))
            {
                diffFile = "T_stonebrick_02_BC.png";
                normFile = "T_stonebrick_01_N.png";
                slotTag = "stone02";
            }
            else if (key.Contains("metal"))
            {
                diffFile = "T_metal_02_BC.png";
                normFile = "T_metal_01_N.png";
                slotTag = "metal02";
            }
            else if (key.Contains("rope"))
            {
                diffFile = "T_rope.png";
                normFile = null;
                slotTag = "rope";
            }
            else if (key.Contains("wood_detail"))
            {
                diffFile = "T_wood_detail_01_BC.png";
                normFile = "T_wood_05_N.png";
                slotTag = "wood_detail";
            }
            else if (key.Contains("planks_03") || propName == "Prop_Barrel")
            {
                diffFile = "T_wood_planks_03_BC.png";
                normFile = "T_wood_05_N.png";
                slotTag = "planks03";
            }
            else if (key.Contains("planks_05") || key.Contains("planks"))
            {
                diffFile = "T_wood_planks_05_BC.png";
                normFile = "T_wood_planks_05_N.png";
                slotTag = "planks05";
            }
            else if (key.Contains("wood_06") || propName == "Prop_Woodpile")
            {
                diffFile = "T_wood_06_BC.png";
                normFile = "T_wood_06_N.png";
                slotTag = "wood06";
            }

            string matPath = $"{ValleyKit.MatRoot}/Props/RoomProp_{slotTag}.mat";
            var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool created = !mat;
            if (created || mat.shader != sh)
            {
                if (mat) AssetDatabase.DeleteAsset(matPath);
                mat = new Material(sh) { name = $"RoomProp_{slotTag}", enableInstancing = true };
                created = true;
            }

            var diff = AssetDatabase.LoadAssetAtPath<Texture2D>($"{propTexDir}/{diffFile}");
            var norm = !string.IsNullOrEmpty(normFile) ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{propTexDir}/{normFile}") : null;
            if (diff && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", diff);
            if (norm && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", norm);
                mat.SetFloat("_BumpScale", 0.75f);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", new Color(0.70f, 0.65f, 0.58f, 1f));
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", 0.12f);

            if (created) AssetDatabase.CreateAsset(mat, matPath);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        static void NormalizeMeshBottomCenter(Mesh mesh, float targetHeightMeters)
        {
            mesh.RecalculateBounds();
            var b = mesh.bounds;
            float scale = b.size.y > 0.001f ? (targetHeightMeters / b.size.y) : 1f;
            var vs = mesh.vertices;
            Vector3 centerScaled = b.center * scale;
            float minYScaled = b.min.y * scale;
            for (int i = 0; i < vs.Length; i++)
            {
                vs[i] = vs[i] * scale;
                vs[i].x -= centerScaled.x;
                vs[i].z -= centerScaled.z;
                vs[i].y -= minYScaled;
            }
            mesh.vertices = vs;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.UploadMeshData(false);
        }

        static Mesh SaveOrReplaceMeshAsset(Mesh mesh, string meshPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing)
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, meshPath);
            return mesh;
        }

        static void AddNormalizedBoxCollider(GameObject go, Bounds b)
        {
            var col = go.AddComponent<BoxCollider>();
            col.center = b.center;
            col.size = new Vector3(Mathf.Max(0.2f, b.size.x), Mathf.Max(0.2f, b.size.y), Mathf.Max(0.2f, b.size.z));
        }

        public static GameObject IngestGlbToPrefab(string glbAssetPath, string prefabAssetPath, float targetHeightMeters)
        {
            AssetDatabase.ImportAsset(glbAssetPath, ImportAssetOptions.ForceUpdate);
            var srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(glbAssetPath);
            if (!srcAsset)
            {
                Debug.LogError($"[EchoAssetIngest] Failed to load GLB GameObject at {glbAssetPath}");
                return null;
            }

            string dir = Path.GetDirectoryName(prefabAssetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir))
                EnsureFolder(dir);

            var root = new GameObject(Path.GetFileNameWithoutExtension(prefabAssetPath));
            var child = PrefabUtility.InstantiatePrefab(srcAsset) as GameObject;
            if (!child)
            {
                Object.DestroyImmediate(root);
                Debug.LogError($"[EchoAssetIngest] Failed to instantiate GLB at {glbAssetPath}");
                return null;
            }
            child.transform.SetParent(root.transform, false);

            if (TryComputeBounds(child, out Bounds b) && b.size.y > 0.001f)
            {
                float scale = targetHeightMeters / b.size.y;
                child.transform.localScale = Vector3.one * scale;
                // Re-center XZ at 0 and ground min.y at 0
                Vector3 scaledCenter = b.center * scale;
                float scaledMinY = b.min.y * scale;
                child.transform.localPosition = new Vector3(-scaledCenter.x, -scaledMinY, -scaledCenter.z);
            }

            if (TryComputeBounds(root, out Bounds finalBounds))
            {
                var col = root.AddComponent<BoxCollider>();
                col.center = finalBounds.center - root.transform.position;
                col.size = finalBounds.size;
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabAssetPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            Debug.Log($"[EchoAssetIngest] Saved prefab {prefabAssetPath}");
            return prefab;
        }

        static bool TryComputeBounds(GameObject go, out Bounds bounds)
        {
            bounds = default;
            bool has = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!r) continue;
                if (!has) { bounds = r.bounds; has = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return has;
        }

        static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{cur}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
