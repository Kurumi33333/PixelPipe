using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    public sealed class EchoPolyHaven : MonoBehaviour
    {
        const string RoofTexturePath = "PolyHaven/grey_roof_tiles_diff";
        const string ClayRoofTexturePath = "PolyHaven/clay_roof_tiles_02_diff";
        const string ReflectionPath = "PolyHaven/kloofendal_48d_partly_cloudy_puresky";
        const string DirtTexturePath = "PolyHaven/aerial_mud_1_diff";
        const string GrassTexturePath = "PolyHaven/aerial_grass_rock_diff";
        const string CobbleTexturePath = "PolyHaven/brick_pavement_02_diff";
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly (string LayerKey, string DiffusePath)[] GroundLayers =
        {
            // §420: grass and dirt are generated painted tiles now (Valley/Textures); the aerial photos read yellow and photographic
//            ("dirt", DirtTexturePath),
//            ("grass", GrassTexturePath),
//            ("cobble", CobbleTexturePath),
        };

        static EchoPolyHaven instance;
        readonly Dictionary<Material, Material> roofVariants = new Dictionary<Material, Material>();
        readonly Dictionary<Material, Material[]> exteriorRoofVariants = new Dictionary<Material, Material[]>();
        readonly Dictionary<RoofMeshSplitKey, RoofMeshSplit> roofMeshSplits = new Dictionary<RoofMeshSplitKey, RoofMeshSplit>();
        readonly Dictionary<Texture2D, Texture2D> warmDirtTextureVariants = new Dictionary<Texture2D, Texture2D>();
        readonly HashSet<Mesh> warnedUnreadableMeshes = new HashSet<Mesh>();
        readonly HashSet<int> processedRoofRenderers = new HashSet<int>();
        readonly List<Material> ownedMaterials = new List<Material>();
        readonly List<Mesh> ownedMeshes = new List<Mesh>();
        readonly List<Texture2D> ownedTextures = new List<Texture2D>();
        readonly HashSet<TerrainData> replacedTerrains = new HashSet<TerrainData>();
        readonly List<TerrainLayer> ownedTerrainLayers = new List<TerrainLayer>();
        bool initialApplyComplete;

        sealed class RoofMeshSplit
        {
            public Mesh mesh;
            public int roofSubmeshIndex;
            public int triangleCount;
            public int[] triangleCountsBySubmesh;
        }

        readonly struct RoofMeshSplitKey : IEquatable<RoofMeshSplitKey>
        {
            readonly Mesh sourceMesh;
            readonly Matrix4x4 localToWorld;
            readonly string targetMask;

            public RoofMeshSplitKey(Mesh sourceMesh, Matrix4x4 localToWorld, bool[] targetSubmeshes)
            {
                this.sourceMesh = sourceMesh;
                this.localToWorld = localToWorld;
                var mask = new char[targetSubmeshes.Length];
                for (var i = 0; i < targetSubmeshes.Length; i++) mask[i] = targetSubmeshes[i] ? '1' : '0';
                targetMask = new string(mask);
            }

            public bool Equals(RoofMeshSplitKey other)
            {
                return sourceMesh == other.sourceMesh && localToWorld.Equals(other.localToWorld) && targetMask == other.targetMask;
            }

            public override bool Equals(object obj)
            {
                return obj is RoofMeshSplitKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = sourceMesh ? sourceMesh.GetInstanceID() : 0;
                    hash = (hash * 397) ^ localToWorld.GetHashCode();
                    hash = (hash * 397) ^ (targetMask == null ? 0 : StringComparer.Ordinal.GetHashCode(targetMask));
                    return hash;
                }
            }
        }

        bool isEditorBake;

        public static void Install()
        {
            foreach (var argument in Environment.GetCommandLineArgs())
                if (string.Equals(argument, "-nopolyhaven", StringComparison.OrdinalIgnoreCase)) return;

            if (instance) return;
            var existing = FindFirstObjectByType<EchoPolyHaven>();
            if (existing)
            {
                instance = existing;
                return;
            }

            instance = new GameObject(nameof(EchoPolyHaven)).AddComponent<EchoPolyHaven>();
        }

#if UNITY_EDITOR
        public static void BakeRoofsAndReflectionsInEditor()
        {
            var hostGo = new GameObject("EchoPolyHaven_BakeTemp");
            var host = hostGo.AddComponent<EchoPolyHaven>();
            host.isEditorBake = true;
            host.Apply(forceBake: true);
            host.ownedMaterials.Clear();
            host.ownedMeshes.Clear();
            host.ownedTextures.Clear();
            host.ownedTerrainLayers.Clear();
            DestroyImmediate(hostGo);
        }
#endif

        void Awake()
        {
            if (!Application.isPlaying) return;
            if (instance && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(0.2f);
            Apply();
            initialApplyComplete = true;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (initialApplyComplete) Apply();
        }

        void Apply(bool forceBake = false)
        {
            var reflection = Resources.Load<Cubemap>(ReflectionPath);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = reflection;
            RenderSettings.reflectionIntensity = 0.35f;
            if (!reflection) Debug.LogWarning("[PolyHaven] Reflection cubemap not found: " + ReflectionPath);

            if (!forceBake && EchoValleySceneManifest.IsAnyLoadedValleyBaked())
                return;

            var roofTexture = Resources.Load<Texture2D>(RoofTexturePath);
            if (roofTexture) ApplyRoofTexture(roofTexture);
            else Debug.LogWarning("[PolyHaven] Roof texture not found: " + RoofTexturePath);

            var clayRoofTexture = Resources.Load<Texture2D>(ClayRoofTexturePath);
            if (!clayRoofTexture) Debug.LogWarning("[PolyHaven] Roof texture not found: " + ClayRoofTexturePath);
            if (roofTexture || clayRoofTexture)
                ApplyExteriorRoofSplit(roofTexture ? roofTexture : clayRoofTexture, clayRoofTexture ? clayRoofTexture : roofTexture, skipHouseHome: forceBake);

            if (!forceBake)
                ApplyTerrainLayers();
        }

        void ApplyTerrainLayers()
        {
            foreach (var terrain in Terrain.activeTerrains)
            {
                if (!terrain) continue;
                var data = terrain.terrainData;
                if (!data || replacedTerrains.Contains(data)) continue;

                var originals = data.terrainLayers;
                var layers = (TerrainLayer[])originals.Clone();
                var replaced = 0;
                for (var i = 0; i < layers.Length; i++)
                {
                    var source = originals[i];
                    if (!source || !TryFindGroundPath(source.name, out var diffusePath)) continue;

                    var diffuse = Resources.Load<Texture2D>(diffusePath);
                    if (!diffuse)
                    {
                        Debug.LogWarning("[PolyHaven] Ground texture not found: " + diffusePath + " (layer " + source.name + ")");
                        continue;
                    }

                    // 克隆层保留 tileSize/贴图平铺，工程资产不被修改
                    var clone = Instantiate(source);
                    clone.name = source.name + " (PolyHaven)";
                    clone.diffuseTexture = string.Equals(diffusePath, DirtTexturePath, StringComparison.OrdinalIgnoreCase)
                        ? WarmDirtTexture(diffuse)
                        : diffuse;
                    var normal = Resources.Load<Texture2D>(NormalPathOf(diffusePath));
                    if (normal) clone.normalMapTexture = normal;

                    ownedTerrainLayers.Add(clone);
                    layers[i] = clone;
                    replaced++;
                    Debug.Log("[PolyHaven] terrain layer " + source.name + " -> " + diffusePath);
                }

                if (replaced == 0) continue;
                data.terrainLayers = layers;
                replacedTerrains.Add(data);
            }
        }

        Texture2D WarmDirtTexture(Texture2D source)
        {
            if (warmDirtTextureVariants.TryGetValue(source, out var cached) && cached) return cached;

            var mipChain = source.mipmapCount > 1;
            var corrected = new Texture2D(source.width, source.height, TextureFormat.RGBA32, mipChain, false)
            {
                name = source.name + " (Warm corrected)",
                wrapMode = source.wrapMode,
                wrapModeU = source.wrapModeU,
                wrapModeV = source.wrapModeV,
                wrapModeW = source.wrapModeW,
                filterMode = source.filterMode,
                anisoLevel = source.anisoLevel
            };

            try
            {
                Color32[] pixels;
                if (source.isReadable)
                {
                    pixels = source.GetPixels32();
                }
                else
                {
                    var previous = RenderTexture.active;
                    var readback = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                    try
                    {
                        Graphics.Blit(source, readback);
                        RenderTexture.active = readback;
                        corrected.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                        corrected.Apply(false, false);
                        pixels = corrected.GetPixels32();
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        RenderTexture.ReleaseTemporary(readback);
                    }
                }

                for (var i = 0; i < pixels.Length; i++)
                {
                    var pixel = pixels[i];
                    pixel.r = (byte)Mathf.Clamp(Mathf.RoundToInt(pixel.r * 1.28f * 1.4f), 0, 255);
                    pixel.g = (byte)Mathf.Clamp(Mathf.RoundToInt(pixel.g * 1.08f * 1.4f), 0, 255);
                    pixel.b = (byte)Mathf.Clamp(Mathf.RoundToInt(pixel.b * 0.78f * 1.4f), 0, 255);
                    pixels[i] = pixel;
                }

                corrected.SetPixels32(pixels);
                corrected.Apply(true, false);
                warmDirtTextureVariants[source] = corrected;
                ownedTextures.Add(corrected);
                return corrected;
            }
            catch
            {
                Destroy(corrected);
                throw;
            }
        }

        static bool TryFindGroundPath(string layerName, out string diffusePath)
        {
            foreach (var entry in GroundLayers)
            {
                if (layerName.IndexOf(entry.LayerKey, StringComparison.OrdinalIgnoreCase) < 0) continue;
                diffusePath = entry.DiffusePath;
                return true;
            }

            diffusePath = null;
            return false;
        }

        static string NormalPathOf(string diffusePath)
        {
            const string diffuseSuffix = "_diff";
            return diffusePath.EndsWith(diffuseSuffix, StringComparison.OrdinalIgnoreCase)
                ? diffusePath.Substring(0, diffusePath.Length - diffuseSuffix.Length) + "_nor_gl"
                : diffusePath + "_nor_gl";
        }

        void ApplyRoofTexture(Texture2D texture)
        {
            var replacedRoofs = 0;
            var materialNames = new HashSet<string>();
            var allRenderers = FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var renderer in allRenderers)
            {
                if (!renderer) continue;
                var materials = renderer.sharedMaterials;
                foreach (var listed in materials)
                    if (listed) materialNames.Add(listed.name);
                Material[] updated = null;
                for (var i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (!source || source.name.IndexOf("roof", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (AlreadyUsesTexture(source, texture)) continue;

                    if (!roofVariants.TryGetValue(source, out var variant) || !variant)
                    {
                        variant = new Material(source) { name = source.name + " (PolyHaven)" };
                        ReplaceTexturePreservingTransform(variant, BaseMap, texture);
                        ReplaceTexturePreservingTransform(variant, MainTex, texture);
                        if (variant.HasProperty(BaseMap) || variant.HasProperty(MainTex))
                        {
                            roofVariants[source] = variant;
                            ownedMaterials.Add(variant);
                        }
                        else
                        {
                            EchoWorldState.SafeDestroy(variant);
                            continue;
                        }
                    }

                    if (updated == null) updated = (Material[])materials.Clone();
                    updated[i] = variant;
                    replacedRoofs++;
                }

                if (updated != null) renderer.sharedMaterials = updated;
            }

            var sortedNames = new List<string>(materialNames);
            sortedNames.Sort(StringComparer.Ordinal);
            Debug.Log("[PolyHaven] materials: " + string.Join(";", sortedNames));
            Debug.Log("[PolyHaven] roof materials replaced: " + replacedRoofs);
        }

        void ApplyExteriorRoofSplit(Texture2D greyRoofTexture, Texture2D clayRoofTexture, bool skipHouseHome = false)
        {
            var homeGo = skipHouseHome ? GameObject.Find("House_Home") : null;
            var homeTr = homeGo ? homeGo.transform : null;
            var rendererCount = 0;
            var triangleCount = 0;
            var trianglesByMaterial = new Dictionary<string, int>(StringComparer.Ordinal);
            var skippedUnreadableMeshes = new HashSet<Mesh>();
            var renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var renderer in renderers)
            {
                if (!renderer || processedRoofRenderers.Contains(renderer.GetInstanceID())) continue;
                if (homeTr && renderer.transform.IsChildOf(homeTr)) continue;
                if (renderer.GetComponent<SpriteRenderer>() || renderer.GetComponent<ParticleSystem>() || renderer.GetComponent<ParticleSystemRenderer>()) continue;

                var boundsSize = renderer.bounds.size;
                if (boundsSize.y < 2.2f || Mathf.Max(boundsSize.x, boundsSize.z) > 40f) continue;

                var materials = renderer.sharedMaterials;
                var exteriorMaterial = default(Material);
                var targetSubmeshes = new bool[materials.Length];
                for (var i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (!material || !IsRoofSplitMaterialName(material.name)) continue;
                    targetSubmeshes[i] = true;
                    if (!exteriorMaterial) exteriorMaterial = material;
                }
                if (!exteriorMaterial) continue;

                var meshFilter = renderer.GetComponent<MeshFilter>();
                var sourceMesh = meshFilter ? meshFilter.sharedMesh : null;
                if (!sourceMesh) continue;
                if (!sourceMesh.isReadable)
                {
                    skippedUnreadableMeshes.Add(sourceMesh);
                    if (warnedUnreadableMeshes.Add(sourceMesh))
                        Debug.LogWarning("[PolyHaven] Roof split skipped; mesh is not readable: " + sourceMesh.name);
                    processedRoofRenderers.Add(renderer.GetInstanceID());
                    continue;
                }

                var tr = renderer.transform;
                bool upright = (tr.rotation * Vector3.up).y > 0.995f;
                Matrix4x4 splitFrame = upright
                    ? Matrix4x4.Scale(tr.lossyScale)
                    : Matrix4x4.TRS(Vector3.zero, tr.rotation, tr.lossyScale);

                var splitKey = new RoofMeshSplitKey(sourceMesh, splitFrame, targetSubmeshes);
                if (!roofMeshSplits.TryGetValue(splitKey, out var split))
                {
                    split = BuildRoofMeshSplit(sourceMesh, splitFrame, targetSubmeshes);
                    roofMeshSplits.Add(splitKey, split);
                    if (split != null && split.mesh) ownedMeshes.Add(split.mesh);
                }
                if (split == null || !split.mesh)
                {
                    processedRoofRenderers.Add(renderer.GetInstanceID());
                    continue;
                }

                var isClayVariant = (renderer.GetInstanceID() & 1) != 0;
                var selectedTexture = isClayVariant ? clayRoofTexture : greyRoofTexture;
                if (!exteriorRoofVariants.TryGetValue(exteriorMaterial, out var variants))
                {
                    variants = new Material[2];
                    exteriorRoofVariants.Add(exteriorMaterial, variants);
                }

                var variantIndex = isClayVariant ? 1 : 0;
                var roofMaterial = variants[variantIndex];
                if (!roofMaterial)
                {
                    roofMaterial = new Material(exteriorMaterial)
                    {
                        name = exteriorMaterial.name + (variantIndex == 0 ? " (PolyHaven Grey Roof)" : " (PolyHaven Clay Roof)")
                    };
                    if (!roofMaterial.HasProperty(BaseMap) && !roofMaterial.HasProperty(MainTex))
                    {
                        Debug.LogWarning("[PolyHaven] Roof material has no base texture property: " + exteriorMaterial.name);
                        EchoWorldState.SafeDestroy(roofMaterial);
                        processedRoofRenderers.Add(renderer.GetInstanceID());
                        continue;
                    }
                    ReplaceTexturePreservingTransform(roofMaterial, BaseMap, selectedTexture);
                    ReplaceTexturePreservingTransform(roofMaterial, MainTex, selectedTexture);
                    if (roofMaterial.HasProperty("_BaseColor")) roofMaterial.SetColor("_BaseColor", variantIndex == 0 ? new Color(1.7f, 1.6f, 1.5f) : new Color(1.2f, 1.1f, 1.0f));
                    variants[variantIndex] = roofMaterial;
                    ownedMaterials.Add(roofMaterial);
                }

                var newMaterialCount = Mathf.Max(materials.Length, split.roofSubmeshIndex + 1);
                var updatedMaterials = new Material[newMaterialCount];
                Array.Copy(materials, updatedMaterials, materials.Length);
                updatedMaterials[split.roofSubmeshIndex] = roofMaterial;
                meshFilter.sharedMesh = split.mesh;
                renderer.sharedMaterials = updatedMaterials;
                processedRoofRenderers.Add(renderer.GetInstanceID());
                rendererCount++;
                triangleCount += split.triangleCount;
                for (var i = 0; i < materials.Length && i < split.triangleCountsBySubmesh.Length; i++)
                {
                    var materialTriangleCount = split.triangleCountsBySubmesh[i];
                    if (materialTriangleCount <= 0 || !materials[i]) continue;
                    var materialName = materials[i].name;
                    trianglesByMaterial.TryGetValue(materialName, out var previousCount);
                    trianglesByMaterial[materialName] = previousCount + materialTriangleCount;
                }
            }

            Debug.Log("[PolyHaven] roof split: renderers=" + rendererCount + " triangles=" + triangleCount + " unreadableMeshes=" + skippedUnreadableMeshes.Count);
            var materialCounts = new List<KeyValuePair<string, int>>(trianglesByMaterial);
            materialCounts.Sort((left, right) =>
            {
                var countOrder = right.Value.CompareTo(left.Value);
                return countOrder != 0 ? countOrder : StringComparer.Ordinal.Compare(left.Key, right.Key);
            });
            for (var i = 0; i < materialCounts.Count && i < 15; i++)
                Debug.Log("[PolyHaven] roof split material: " + materialCounts[i].Key + " triangles=" + materialCounts[i].Value);
        }

        static bool IsRoofSplitMaterialName(string materialName)
        {
            if (string.IsNullOrEmpty(materialName)) return false;
            if (ContainsIgnoreCase(materialName, "Interior_") || ContainsIgnoreCase(materialName, "Sprites") ||
                ContainsIgnoreCase(materialName, "River") || ContainsIgnoreCase(materialName, "Rocks") ||
                ContainsIgnoreCase(materialName, "Mushrooms") || ContainsIgnoreCase(materialName, "rock") ||
                ContainsIgnoreCase(materialName, "stone") || ContainsIgnoreCase(materialName, "bark") ||
                ContainsIgnoreCase(materialName, "leaf") || ContainsIgnoreCase(materialName, "fir") ||
                ContainsIgnoreCase(materialName, "pine")) return false;

            return ContainsIgnoreCase(materialName, "Exterior_") || ContainsIgnoreCase(materialName, "cottage_atlas") ||
                   ContainsIgnoreCase(materialName, "异界回响") || ContainsIgnoreCase(materialName, "暖镇");
        }

        static bool ContainsIgnoreCase(string value, string part)
        {
            return value.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        RoofMeshSplit BuildRoofMeshSplit(Mesh source, Matrix4x4 splitFrame, bool[] targetSubmeshes)
        {
            var vertices = source.vertices;
            if (vertices.Length == 0) return null;

            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            for (int v = 0; v < vertices.Length; v++)
            {
                float py = splitFrame.MultiplyPoint3x4(vertices[v]).y;
                if (py < minY) minY = py;
                if (py > maxY) maxY = py;
            }
            var minimumRoofY = minY + (maxY - minY) * 0.40f;
            var roofSourceVertices = new List<int>();
            var roofUvs = new List<Vector2>();
            var roofIndices = new List<int>();
            var triangleCountsBySubmesh = new int[source.subMeshCount];
            var keptBySubmesh = new List<int>[source.subMeshCount];
            var localToWorld = splitFrame;

            for (var submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                if (submesh >= targetSubmeshes.Length || !targetSubmeshes[submesh] || source.GetTopology(submesh) != MeshTopology.Triangles) continue;

                var indices = source.GetTriangles(submesh);
                var kept = new List<int>(indices.Length);
                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var a = indices[i];
                    var b = indices[i + 1];
                    var c = indices[i + 2];
                    var worldA = localToWorld.MultiplyPoint3x4(vertices[a]);
                    var worldB = localToWorld.MultiplyPoint3x4(vertices[b]);
                    var worldC = localToWorld.MultiplyPoint3x4(vertices[c]);
                    var normal = Vector3.Cross(worldB - worldA, worldC - worldA).normalized;
                    var centerY = (worldA.y + worldB.y + worldC.y) / 3f;
                    if (normal.y >= 0.25f && normal.y <= 0.95f && centerY > minimumRoofY)
                    {
                        triangleCountsBySubmesh[submesh]++;
                        AddRoofVertex(a, worldA, normal, vertices.Length, roofSourceVertices, roofUvs, roofIndices);
                        AddRoofVertex(b, worldB, normal, vertices.Length, roofSourceVertices, roofUvs, roofIndices);
                        AddRoofVertex(c, worldC, normal, vertices.Length, roofSourceVertices, roofUvs, roofIndices);
                    }
                    else
                    {
                        kept.Add(a);
                        kept.Add(b);
                        kept.Add(c);
                    }
                }

                if (kept.Count != indices.Length) keptBySubmesh[submesh] = kept;
            }

            if (roofIndices.Count == 0) return null;

            var clone = Instantiate(source);
            clone.name = source.name + " (PolyHaven Roof Split)";
            try
            {
                AppendRoofVertices(source, clone, roofSourceVertices, roofUvs);
                for (var submesh = 0; submesh < keptBySubmesh.Length; submesh++)
                    if (keptBySubmesh[submesh] != null)
                        clone.SetTriangles(keptBySubmesh[submesh], submesh, false);

                var roofSubmeshIndex = source.subMeshCount;
                clone.subMeshCount = source.subMeshCount + 1;
                clone.SetTriangles(roofIndices, roofSubmeshIndex, false);
                clone.bounds = source.bounds;
                return new RoofMeshSplit
                {
                    mesh = clone,
                    roofSubmeshIndex = roofSubmeshIndex,
                    triangleCount = roofIndices.Count / 3,
                    triangleCountsBySubmesh = triangleCountsBySubmesh
                };
            }
            catch
            {
                EchoWorldState.SafeDestroy(clone);
                throw;
            }
        }

        static void AddRoofVertex(int sourceIndex, Vector3 worldPosition, Vector3 normal, int originalVertexCount,
            List<int> sourceVertices, List<Vector2> uvs, List<int> indices)
        {
            var tangent = Vector3.ProjectOnPlane(Vector3.right, normal);
            if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.ProjectOnPlane(Vector3.forward, normal);
            tangent.Normalize();
            var bitangent = Vector3.Cross(normal, tangent).normalized;
            sourceVertices.Add(sourceIndex);
            uvs.Add(new Vector2(Vector3.Dot(worldPosition, tangent), Vector3.Dot(worldPosition, bitangent)) / 1.2f);
            indices.Add(originalVertexCount + sourceVertices.Count - 1);
        }

        static void AppendRoofVertices(Mesh source, Mesh target, List<int> sourceVertices, List<Vector2> roofUvs)
        {
            var originalVertexCount = source.vertexCount;
            if (originalVertexCount + sourceVertices.Count > 65535 && target.indexFormat != IndexFormat.UInt32)
                target.indexFormat = IndexFormat.UInt32;

            var positions = new List<Vector3>(source.vertices);
            foreach (var sourceIndex in sourceVertices) positions.Add(positions[sourceIndex]);
            target.SetVertices(positions);

            var normals = source.normals;
            if (normals.Length == originalVertexCount)
            {
                var expanded = new List<Vector3>(normals);
                foreach (var sourceIndex in sourceVertices) expanded.Add(normals[sourceIndex]);
                target.SetNormals(expanded);
            }

            var tangents = source.tangents;
            if (tangents.Length == originalVertexCount)
            {
                var expanded = new List<Vector4>(tangents);
                foreach (var sourceIndex in sourceVertices) expanded.Add(tangents[sourceIndex]);
                target.SetTangents(expanded);
            }

            var colors = source.colors;
            if (colors.Length == originalVertexCount)
            {
                var expanded = new List<Color>(colors);
                foreach (var sourceIndex in sourceVertices) expanded.Add(colors[sourceIndex]);
                target.SetColors(expanded);
            }

            for (var channel = 0; channel < 8; channel++)
            {
                var uvs = new List<Vector4>();
                source.GetUVs(channel, uvs);
                if (channel == 0)
                {
                    if (uvs.Count != originalVertexCount)
                    {
                        uvs.Clear();
                        for (var i = 0; i < originalVertexCount; i++) uvs.Add(Vector4.zero);
                    }
                    for (var i = 0; i < sourceVertices.Count; i++)
                        uvs.Add(new Vector4(roofUvs[i].x, roofUvs[i].y, 0f, 0f));
                    target.SetUVs(channel, uvs);
                }
                else if (uvs.Count == originalVertexCount)
                {
                    foreach (var sourceIndex in sourceVertices) uvs.Add(uvs[sourceIndex]);
                    target.SetUVs(channel, uvs);
                }
            }
        }

        static bool AlreadyUsesTexture(Material material, Texture2D texture)
        {
            var hasTextureProperty = false;
            if (material.HasProperty(BaseMap))
            {
                hasTextureProperty = true;
                if (material.GetTexture(BaseMap) != texture) return false;
            }
            if (material.HasProperty(MainTex))
            {
                hasTextureProperty = true;
                if (material.GetTexture(MainTex) != texture) return false;
            }
            return hasTextureProperty;
        }

        static void ReplaceTexturePreservingTransform(Material material, int property, Texture2D texture)
        {
            if (!material.HasProperty(property)) return;
            var scale = material.GetTextureScale(property);
            var offset = material.GetTextureOffset(property);
            material.SetTexture(property, texture);
            material.SetTextureScale(property, scale);
            material.SetTextureOffset(property, offset);
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (instance != this) return;
            instance = null;
            foreach (var material in ownedMaterials)
                if (material) Destroy(material);
            foreach (var mesh in ownedMeshes)
                if (mesh) Destroy(mesh);
            foreach (var texture in ownedTextures)
                if (texture) Destroy(texture);
            foreach (var layer in ownedTerrainLayers)
                if (layer) Destroy(layer);
            ownedMaterials.Clear();
            ownedMeshes.Clear();
            ownedTextures.Clear();
            roofVariants.Clear();
            exteriorRoofVariants.Clear();
            roofMeshSplits.Clear();
            warmDirtTextureVariants.Clear();
            warnedUnreadableMeshes.Clear();
            processedRoofRenderers.Clear();
            ownedTerrainLayers.Clear();
            replacedTerrains.Clear();
        }
    }
}
