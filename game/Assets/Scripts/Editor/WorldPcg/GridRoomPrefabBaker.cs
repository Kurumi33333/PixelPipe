using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Permanently bakes Valley's HD-2D material &amp; architectural enhancement pipeline
    /// (EchoPolyHaven PBR roof split + EchoTownMaterials 8-layer _ECHO_MATTILES UV3/UV4/tangents +
    /// 3D window flower boxes, roof ridges, wall-foot leaves &amp; HD lanterns) directly into
    /// self-contained Prefabs under Assets/Valley/Pcg/BakedPrefabs/.
    /// Result: 100% WYSIWYG in Edit Mode, Scene View, and Play Mode with zero runtime material-swap scripts.</summary>
    public static class GridRoomPrefabBaker
    {
        public const string BakedPrefabsDir = "Assets/Valley/Pcg/BakedPrefabs";
        const string BakedDataDir = BakedPrefabsDir + "/Data";
        const string VillagePrefabsDir = "Assets/Valley/Prefabs/村庄";
        const string RoomEchoTilesArrayPath = BakedDataDir + "/Room_EchoTiles_Array.png";
        const string FallbackEchoTilesArrayPath = "Assets/Valley/Baked/EchoTiles_Array.png";

        static readonly string[] TargetVillagePrefabs =
        {
            "01_木梁茅草小屋",
            "02_石砌灰泥小屋",
            "03_宽敞农庄",
            "04_双层木梁民居",
            "05_乡村面包房",
            "06_药剂师小屋",
            "07_石砌礼拜堂",
            "08_木构谷仓",
            "09_村庄瞭望塔",
            "10_乡村集市场摊",
            "11_石砌茅草水井",
            "12_木制手推车",
            "13_铁箍木桶",
            "14_加固货箱",
            "15_村庄围栏段",
            "16_木制院门",
            "17_暖光街道灯柱",
            "18_空白木路牌",
            "19_木制长椅",
            "20_低拱石桥",
            "21_古代石神龛",
            "22_风化古拱门",
            "23_带棚柴薪架",
            "24_手泵石水槽",
        };

        // Retain the root GUID. Rebuild the generated sub-assets together with their prefabs.
        static EchoBakedContainer PrepareContainer(EchoBakedContainer fresh, string path)
        {
            var container = EchoBuilder.SaveOrReplaceAsset(fresh, path);
            foreach (var part in AssetDatabase.LoadAllAssetsAtPath(path))
                if (part && AssetDatabase.IsSubAsset(part)) UnityEngine.Object.DestroyImmediate(part, true);
            return container;
        }

        public static string GetBakedPrefabPath(string baseName) => $"{BakedPrefabsDir}/{baseName}_HD2D.prefab";

        public static GameObject LoadBakedPrefab(string baseName)
        {
            if (string.IsNullOrEmpty(baseName)) return null;
            return AssetDatabase.LoadAssetAtPath<GameObject>(GetBakedPrefabPath(baseName));
        }

        public static void EnsureBakedPrefabs()
        {
            bool allPresent = true;
            foreach (var name in TargetVillagePrefabs)
            {
                if (!AssetDatabase.LoadAssetAtPath<GameObject>(GetBakedPrefabPath(name)))
                {
                    allPresent = false;
                    break;
                }
            }
            if (!allPresent)
                BakeAllVillagePrefabs();
        }

        [MenuItem("Echo/Build/6. Bake HD-2D Village Prefabs (Built-in Textures & Details)")]
        public static void BakeAllVillagePrefabs()
        {
            EnsureDir("Assets/Valley/Pcg");
            EnsureDir(BakedPrefabsDir);
            EnsureDir(BakedDataDir);

            var tilesArray = AssetDatabase.LoadAssetAtPath<Texture2DArray>(RoomEchoTilesArrayPath)
                ?? AssetDatabase.LoadAssetAtPath<Texture2DArray>(FallbackEchoTilesArrayPath);
            if (!tilesArray)
            {
                Debug.LogError($"[GridRoomPrefabBaker] Missing Texture2DArray at {RoomEchoTilesArrayPath} or {FallbackEchoTilesArrayPath}.");
                return;
            }

            string prevScenePath = SceneManager.GetActiveScene().path;
            var tempScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Warm up an Echo/Foliage donor material so EchoTownMaterials.LeafSource() always succeeds
            // and generates 3D window boxes + window leaves + window flowers + wall-foot leaves.
            Material foliageDonor = CreateFoliageDonorMaterial();
            GameObject donorGo = null;
            if (foliageDonor)
            {
                donorGo = new GameObject("tree_b_LeafDonor");
                SceneManager.MoveGameObjectToScene(donorGo, tempScene);
                var mf = donorGo.AddComponent<MeshFilter>();
                var mr = donorGo.AddComponent<MeshRenderer>();
                mf.sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                mr.sharedMaterial = foliageDonor;
                donorGo.transform.position = new Vector3(-200f, -50f, -200f);
            }

            var instantiated = new List<(string baseName, GameObject go)>();
            for (int i = 0; i < TargetVillagePrefabs.Length; i++)
            {
                string baseName = TargetVillagePrefabs[i];
                string srcPath = $"{VillagePrefabsDir}/{baseName}.prefab";
                var srcPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
                if (!srcPrefab)
                {
                    Debug.LogWarning($"[GridRoomPrefabBaker] Source prefab missing: {srcPath}");
                    continue;
                }

                var go = PrefabUtility.InstantiatePrefab(srcPrefab, tempScene) as GameObject;
                if (!go) continue;
                PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                go.name = baseName;
                go.transform.position = new Vector3(i * 30f, 0f, 0f);
                go.transform.rotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                instantiated.Add((baseName, go));
            }

            // Execute Valley's exact HD-2D material & detail upgrade pipeline in Editor!
            EchoPolyHaven.BakeRoofsAndReflectionsInEditor();
            EchoTownMaterials.BakeInEditor(tilesArray);

            // Remove temporary foliage donor before saving
            if (donorGo) UnityEngine.Object.DestroyImmediate(donorGo);
            if (foliageDonor) UnityEngine.Object.DestroyImmediate(foliageDonor);

            int bakedCount = 0;
            int totalMeshes = 0;
            int totalMats = 0;

            // Track every persisted object across all prefabs so shared Materials/Textures/Meshes
            // created by EchoTownMaterials / EchoPolyHaven are NEVER added to two asset containers!
            var alreadyPersisted = new HashSet<UnityEngine.Object>();

            // 1. Collect and persist all shared Materials & Textures once into a single shared container
            string sharedDataPath = $"{BakedDataDir}/VillageBaked_Shared.asset";
            var sharedContainer = ScriptableObject.CreateInstance<EchoBakedContainer>();
            sharedContainer.category = "VillageBaked_Shared";
            sharedContainer = PrepareContainer(sharedContainer, sharedDataPath);

            for (int i = 0; i < instantiated.Count; i++)
            {
                var (baseName, go) = instantiated[i];
                if (!go) continue;

                // Reset root to clean origin for reusable Prefab
                go.transform.position = Vector3.zero;
                go.transform.rotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;

                // Ensure crisp shadows on all renderers
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (!r) continue;
                    r.shadowCastingMode = ShadowCastingMode.On;
                    r.receiveShadows = true;
                }

                // Persist every non-persistent Mesh (per-prefab) & Material/Texture (shared) without duplicates
                var (mCount, matCount) = PersistPrefabSubAssets(baseName, go, sharedContainer, alreadyPersisted);
                totalMeshes += mCount;
                totalMats += matCount;

                string outPrefabPath = GetBakedPrefabPath(baseName);
                PrefabUtility.SaveAsPrefabAsset(go, outPrefabPath);
                bakedCount++;
            }

            EditorUtility.SetDirty(sharedContainer);
            AssetDatabase.SaveAssets();

            Debug.Log($"[GridRoomPrefabBaker] Baked {bakedCount} self-contained HD-2D village prefabs into {BakedPrefabsDir} (persisted {totalMeshes} meshes, {totalMats} materials).");

            // Defer restoring the previous scene to the next editor tick so Unity 6 never crashes in OpenScene_Injected
            // right after SaveAssets() in the same ExecuteMenuItem frame.
            if (!string.IsNullOrEmpty(prevScenePath) && File.Exists(Path.GetFullPath(prevScenePath)))
            {
                string restorePath = prevScenePath;
                EditorApplication.delayCall += () =>
                {
                    if (File.Exists(Path.GetFullPath(restorePath)))
                        EditorSceneManager.OpenScene(restorePath, OpenSceneMode.Single);
                };
            }
        }

        static Material CreateFoliageDonorMaterial()
        {
            var sh = Shader.Find("Echo/Foliage");
            if (!sh) return null;
            var mat = new Material(sh) { name = "EchoFoliageDonor" };
            var leafTex = Resources.Load<Texture2D>("EchoTrees/leaf_cluster");
            if (!leafTex)
            {
                var guids = AssetDatabase.FindAssets("leaf_cluster t:Texture2D");
                if (guids != null && guids.Length > 0)
                    leafTex = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }
            if (leafTex && mat.HasProperty("_MainTex"))
                mat.SetTexture("_MainTex", leafTex);
            if (mat.HasProperty("_Tint"))
                mat.SetColor("_Tint", new Color(0.55f, 0.72f, 0.34f, 1f));
            return mat;
        }

        static (int meshCount, int matCount) PersistPrefabSubAssets(
            string baseName,
            GameObject root,
            EchoBakedContainer sharedContainer,
            HashSet<UnityEngine.Object> alreadyPersisted)
        {
            var nonPersistentMeshes = new HashSet<Mesh>();
            var nonPersistentMats = new HashSet<Material>();
            var nonPersistentTexs = new HashSet<Texture>();

            foreach (var tr in root.GetComponentsInChildren<Transform>(true))
            {
                if (!tr) continue;
                var mf = tr.GetComponent<MeshFilter>();
                if (mf && mf.sharedMesh && !EditorUtility.IsPersistent(mf.sharedMesh) && !alreadyPersisted.Contains(mf.sharedMesh))
                    nonPersistentMeshes.Add(mf.sharedMesh);

                var mc = tr.GetComponent<MeshCollider>();
                if (mc && mc.sharedMesh && !EditorUtility.IsPersistent(mc.sharedMesh) && !alreadyPersisted.Contains(mc.sharedMesh))
                    nonPersistentMeshes.Add(mc.sharedMesh);

                var r = tr.GetComponent<Renderer>();
                if (r && r.sharedMaterials != null)
                {
                    foreach (var mat in r.sharedMaterials)
                    {
                        if (!mat) continue;
                        if (!EditorUtility.IsPersistent(mat) && !alreadyPersisted.Contains(mat))
                            nonPersistentMats.Add(mat);

                        if (mat.shader)
                        {
                            int pc = mat.shader.GetPropertyCount();
                            for (int p = 0; p < pc; p++)
                            {
                                if (mat.shader.GetPropertyType(p) != ShaderPropertyType.Texture) continue;
                                var tex = mat.GetTexture(mat.shader.GetPropertyNameId(p));
                                if (tex && !EditorUtility.IsPersistent(tex) && !alreadyPersisted.Contains(tex))
                                    nonPersistentTexs.Add(tex);
                            }
                        }
                    }
                }
            }

            foreach (var tex in nonPersistentTexs)
            {
                if (!alreadyPersisted.Add(tex)) continue;
                tex.hideFlags = HideFlags.None;
                AssetDatabase.AddObjectToAsset(tex, sharedContainer);
            }
            foreach (var mat in nonPersistentMats)
            {
                if (!alreadyPersisted.Add(mat)) continue;
                mat.hideFlags = HideFlags.None;
                AssetDatabase.AddObjectToAsset(mat, sharedContainer);
            }

            string dataPath = $"{BakedDataDir}/{baseName}_Data.asset";

            int addedMeshes = 0;
            if (nonPersistentMeshes.Count > 0)
            {
                var container = ScriptableObject.CreateInstance<EchoBakedContainer>();
                container.category = baseName;
                container = PrepareContainer(container, dataPath);

                foreach (var mesh in nonPersistentMeshes)
                {
                    if (!alreadyPersisted.Add(mesh)) continue;
                    mesh.hideFlags = HideFlags.None;
                    AssetDatabase.AddObjectToAsset(mesh, container);
                    addedMeshes++;
                }

                EditorUtility.SetDirty(container);
            }

            return (addedMeshes, nonPersistentMats.Count);
        }

        [MenuItem("Echo/Build/7. Rebind Baked Prefabs to Room_EchoTiles_Array")]
        public static void RebindBakedTilesArray()
        {
            var tilesArray = AssetDatabase.LoadAssetAtPath<Texture2DArray>(RoomEchoTilesArrayPath);
            if (!tilesArray)
            {
                Debug.LogError($"[GridRoomPrefabBaker] Room_EchoTiles_Array not found as Texture2DArray at {RoomEchoTilesArrayPath}");
                return;
            }
            string sharedDataPath = $"{BakedDataDir}/VillageBaked_Shared.asset";
            var all = AssetDatabase.LoadAllAssetsAtPath(sharedDataPath);
            int updated = 0;
            foreach (var obj in all)
            {
                if (obj is Material mat && mat.HasProperty("_EchoTiles"))
                {
                    mat.SetTexture("_EchoTiles", tilesArray);
                    EditorUtility.SetDirty(mat);
                    updated++;
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[GridRoomPrefabBaker] Rebound _EchoTiles to Room_EchoTiles_Array on {updated} shared baked material(s).");
        }

        static void EnsureDir(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureDir(parent);
            if (!string.IsNullOrEmpty(parent))
                AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
