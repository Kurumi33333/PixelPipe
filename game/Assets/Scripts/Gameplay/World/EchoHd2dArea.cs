using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Runtime HD-2D material treatment for the fixed meadow test area.</summary>
    public sealed class EchoHd2dArea : MonoBehaviour
    {
        public static bool Enabled = true;
        static readonly Vector2 Centre = new Vector2(60f, -20f);
        const float Radius = 18f;
        const float TexelsPerUnit = 32f;
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int TexelsId = Shader.PropertyToID("_TexelsPerUnit");
        static readonly int Smoothness = Shader.PropertyToID("_Smoothness");
        static readonly int Metallic = Shader.PropertyToID("_Metallic");
        static readonly int SpecularHighlights = Shader.PropertyToID("_SpecularHighlights");
        static readonly int EnvironmentReflections = Shader.PropertyToID("_EnvironmentReflections");
        static readonly int Spec = Shader.PropertyToID("_Spec");
        static readonly int Edge = Shader.PropertyToID("_Edge");
        static readonly int BaseHeight = Shader.PropertyToID("_HD2DBaseHeight");
        static readonly int ContactStrength = Shader.PropertyToID("_HD2DContactStrength");
        readonly Dictionary<Renderer, Material[]> originals = new Dictionary<Renderer, Material[]>();
        readonly Dictionary<Terrain, TerrainLayer[]> terrainOriginals = new Dictionary<Terrain, TerrainLayer[]>();
        readonly List<Material> ownedMaterials = new List<Material>();
        readonly List<Texture> ownedTextures = new List<Texture>();
        readonly List<TerrainLayer> ownedLayers = new List<TerrainLayer>();

        public static void Install()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (FindFirstObjectByType<EchoHd2dArea>()) return;
            new GameObject("EchoHd2dArea").AddComponent<EchoHd2dArea>();
        }

        bool applied;
        void Start()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            SyncEnabled();
        }
        void Update()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            SyncEnabled();
        }

        /// <summary>Runtime switch: EchoHd2dArea.Enabled = false/true.</summary>
        void SyncEnabled()
        {
            if (Enabled == applied) return;
            if (Enabled) Upgrade();
            else Restore();
            applied = Enabled;
        }

        void OnDestroy() { Restore(); }

        void Restore()
        {
            foreach (var pair in originals) if (pair.Key) pair.Key.sharedMaterials = pair.Value;
            foreach (var pair in terrainOriginals) if (pair.Key && pair.Key.terrainData) pair.Key.terrainData.terrainLayers = pair.Value;
            foreach (var pair in filters) if (pair.Key) pair.Key.filterMode = pair.Value;
            filters.Clear();
            foreach (var layer in ownedLayers) if (layer) Destroy(layer);
            foreach (var material in ownedMaterials) if (material) Destroy(material);
            originals.Clear(); terrainOriginals.Clear(); ownedTextures.Clear(); ownedLayers.Clear(); ownedMaterials.Clear();
        }

        void Upgrade()
        {
            // Log the unfiltered scene inventory first, so a zero-upgrade result can be diagnosed directly.
            var renderers = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var terrains = FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            foreach (var renderer in renderers)
            {
                if (!renderer) continue;
                var materials = renderer.sharedMaterials;
                string shaderNames = materials == null || materials.Length == 0 ? "<none>" : string.Join(", ", GetShaderNames(materials));
                Debug.Log($"[HD2D] scene Renderer name='{renderer.name}' type={renderer.GetType().Name} layer={LayerMask.LayerToName(renderer.gameObject.layer)}({renderer.gameObject.layer}) boundsCenter={renderer.bounds.center} shader={shaderNames}", renderer);
            }
            foreach (var terrain in terrains)
            {
                if (!terrain) continue;
                var data = terrain.terrainData;
                var bounds = data ? new Bounds(terrain.transform.position + data.size * 0.5f, data.size) : new Bounds(terrain.transform.position, Vector3.zero);
                Debug.Log($"[HD2D] scene Terrain name='{terrain.name}' type={terrain.GetType().Name} layer={LayerMask.LayerToName(terrain.gameObject.layer)}({terrain.gameObject.layer}) boundsCenter={bounds.center} shader=<TerrainLayer>", terrain);
            }

            int terrainCount = UpgradeTerrains(terrains);
            int count = 0;
            var groundShader = Shader.Find("Echo/Hd2dGround");
            var pixelLit = Shader.Find("Echo/PixelLit");
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            foreach (var renderer in renderers)
            {
                if (!renderer || !Inside(renderer.bounds)) continue;
                if (renderer.name.StartsWith("VillageTerraces") || renderer.name.StartsWith("EasternTerraces")) continue;
                // Sprites, particles and lines already have their own pixel shaders; swapping them is what turned the area flat and black.
                if (renderer is SpriteRenderer || renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer) continue;
                var source = renderer.sharedMaterials;
                var upgraded = new Material[source.Length];
                bool changed = false;
                string objectName = renderer.gameObject.name.ToLowerInvariant();
                bool ground = objectName.Contains("ground") || objectName.Contains("terrain");
                bool grass = objectName.Contains("grass") || objectName.Contains("wheat") || objectName.Contains("flower");
                foreach (int i in System.Linq.Enumerable.Range(0, source.Length))
                {
                    var original = source[i];
                    if (!original) continue;
                    if (grass) { upgraded[i] = original; continue; }
                    // Only ground gets the HD-2D ground shader; everything else keeps its own shader and just gets point-filtered texture copies.
                    if (!ground)
                    {
                        var keep = new Material(original) { name = original.name + " (HD-2D Runtime)" };
                        ConfigurePoint(keep, MainTex); ConfigurePoint(keep, BaseMap);
                        upgraded[i] = keep; ownedMaterials.Add(keep); changed = true;
                        continue;
                    }
                    Shader shader = groundShader ? groundShader : (pixelLit ? pixelLit : urpLit);
                    if (!shader) { upgraded[i] = original; continue; }
                    var variant = new Material(shader) { name = original.name + " (HD-2D Runtime)" };
                    CopyTexture(original, variant, MainTex, BaseMap);
                    CopyTexture(original, variant, MainTex, MainTex);
                    CopyTexture(original, variant, BaseMap, MainTex);
                    CopyTexture(original, variant, BaseMap, BaseMap);
                    CopyColor(original, variant, ColorId, BaseColor);
                    CopyColor(original, variant, ColorId, ColorId);
                    CopyColor(original, variant, BaseColor, ColorId);
                    CopyColor(original, variant, BaseColor, BaseColor);
                    // One world texel density for ground, props, and grass cards.
                    if (variant.HasProperty(TexelsId)) variant.SetFloat(TexelsId, TexelsPerUnit);
                    SetIfPresent(variant, Smoothness, 0f);
                    SetIfPresent(variant, Metallic, 0f);
                    SetIfPresent(variant, SpecularHighlights, 0f);
                    SetIfPresent(variant, EnvironmentReflections, 0f);
                    SetIfPresent(variant, Spec, 0f);
                    SetIfPresent(variant, Edge, grass ? 0.35f : 0.8f);
                    if (variant.HasProperty(BaseHeight)) variant.SetFloat(BaseHeight, renderer.bounds.min.y);
                    if (variant.HasProperty(ContactStrength)) variant.SetFloat(ContactStrength, ground ? 0f : 0.28f);
                    ConfigurePoint(variant, MainTex);
                    ConfigurePoint(variant, BaseMap);
                    upgraded[i] = variant;
                    ownedMaterials.Add(variant);
                    changed = true;
                }
                if (!changed) continue;
                originals[renderer] = source;
                renderer.sharedMaterials = upgraded;
                count++;
            }
            applied = true;
            Debug.Log($"[HD2D] upgraded {count} renderers, {terrainCount} terrains; {TexelsPerUnit} pixels/unit");
        }

        static IEnumerable<string> GetShaderNames(Material[] materials)
        {
            foreach (var material in materials) yield return material && material.shader ? material.shader.name : "<null>";
        }

        int UpgradeTerrains(Terrain[] terrains)
        {
            int count = 0;
            foreach (var terrain in terrains)
            {
                if (!terrain || !terrain.terrainData) continue;
                if (FindFirstObjectByType<EchoTerraceScene>() || EchoValleySceneManifest.IsAnyLoadedValleyBaked()) continue; // preserve 1024 Trilinear EchoGround tiles matching Blender Terraces!
                var data = terrain.terrainData;
                var bounds = new Bounds(terrain.transform.position + data.size * 0.5f, data.size);
                if (!Inside(bounds)) continue;
                var source = data.terrainLayers;
                if (source == null || source.Length == 0) continue;
                var variants = new TerrainLayer[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    var original = source[i];
                    if (!original) continue;
                    var layer = Instantiate(original);
                    layer.name = original.name + " (HD-2D Runtime)";
                    layer.smoothness = 0f;
                    layer.metallic = 0f;
                    layer.normalScale = Mathf.Max(layer.normalScale, 1f);
                    PointCopy(original.diffuseTexture);
                    PointCopy(original.normalMapTexture);
                    variants[i] = layer;
                    ownedLayers.Add(layer);
                }
                terrainOriginals[terrain] = source;
                data.terrainLayers = variants;
                count++;
            }
            return count;
        }

        static bool Inside(Bounds bounds)
        {
            Vector3 closest = bounds.ClosestPoint(new Vector3(Centre.x, bounds.center.y, Centre.y));
            float dx = closest.x - Centre.x, dz = closest.z - Centre.y;
            return dx * dx + dz * dz <= Radius * Radius;
        }
        static void CopyTexture(Material from, Material to, int fromId, int toId)
        {
            if (!from.HasProperty(fromId) || !to.HasProperty(toId)) return;
            var texture = from.GetTexture(fromId);
            if (texture) to.SetTexture(toId, texture);
            to.SetTextureScale(toId, from.GetTextureScale(fromId));
            to.SetTextureOffset(toId, from.GetTextureOffset(fromId));
        }
        static void CopyColor(Material from, Material to, int fromId, int toId)
        {
            if (from.HasProperty(fromId) && to.HasProperty(toId)) to.SetColor(toId, from.GetColor(fromId));
        }
        static void SetIfPresent(Material material, int id, float value)
        {
            if (material.HasProperty(id)) material.SetFloat(id, value);
        }
        void ConfigurePoint(Material material, int id)
        {
            if (!material.HasProperty(id)) return;
            var texture = material.GetTexture(id);
            if (!texture) return;
            material.SetTexture(id, PointCopy(texture));
        }
        // Instantiate() on built (non-readable) textures yields black copies in a player build, so filter the originals in place and restore them.
        readonly Dictionary<Texture, FilterMode> filters = new Dictionary<Texture, FilterMode>();
        Texture PointCopy(Texture texture)
        {
            if (!texture) return null;
            if (!filters.ContainsKey(texture)) filters[texture] = texture.filterMode;
            texture.filterMode = FilterMode.Point;
            return texture;
        }
    }
}
