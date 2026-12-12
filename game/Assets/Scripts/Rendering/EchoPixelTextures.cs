using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Pixel look from the textures, not the screen: every world albedo is shrunk to a low texel density, snapped to a small
    /// per-channel palette and sampled with point filtering and no mipmaps, so walls, roofs, stone and ground read as hand-placed
    /// pixel blocks at full render resolution (the Octopath approach). Sprites, particles and UI are left alone. Surfaces with no
    /// albedo texture at all (or only Unity's 4x4 fill) get a generated three-tone tile with the colour baked in, so the whole world
    /// shares one texel density. `-notexpix` disables everything for comparison, `-noflatpix` only the generated tiles.</summary>
    public sealed class EchoPixelTextures : MonoBehaviour
    {
        public static int MaxSize = (int)LookArg("maxs", 64f);   // longest side of a shrunk texture without a measured density
        public static int MinSize = 16;
        public static float Shrink = 0.2f;    // fraction of the source size before clamping
        public static int Levels = 12;        // palette steps per channel (gamma space)
        /// <summary>Local contrast of every pixelised texture (§415): the luminance of a texel is pushed away from its 3x3 average, so mortar
        /// lines, plank gaps and leaf edges read as the dark seams hand-drawn HD-2D tiles have. 0 = off; -look "texcon=x" overrides.</summary>
        public static float TexContrast = LookArg("texcon", 0.5f);

        public static float LookArg(string key, float fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-look");
            if (i < 0 || i + 1 >= args.Length) return fallback;
            foreach (var kv in args[i + 1].Split(','))
            {
                var parts = kv.Split('=');
                if (parts.Length == 2 && parts[0].Trim() == key && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
            }
            return fallback;
        }

        /// <summary>Unsharp mask on luminance only (hue kept), wrapping at the borders so tiling textures stay seamless.</summary>
        static void Crisp(Color32[] px, int w, int h, float k)
        {
            if (k <= 0f || w < 3 || h < 3) return;
            var lum = new float[px.Length];
            for (int i = 0; i < px.Length; i++) lum[i] = 0.299f * px[i].r + 0.587f * px[i].g + 0.114f * px[i].b;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) sum += lum[((y + dy + h) % h) * w + (x + dx + w) % w];
                int i = y * w + x; float l = lum[i], target = Mathf.Max(0f, l + k * (l - sum / 9f));
                float f = l > 1f ? target / l : 1f;
                px[i].r = (byte)Mathf.Clamp(Mathf.RoundToInt(px[i].r * f), 0, 255);
                px[i].g = (byte)Mathf.Clamp(Mathf.RoundToInt(px[i].g * f), 0, 255);
                px[i].b = (byte)Mathf.Clamp(Mathf.RoundToInt(px[i].b * f), 0, 255);
            }
        }
        /// <summary>Environment texels per metre (§415). 16 puts one texel on the same screen size as one character sprite pixel, so ground,
        /// walls and props show the coarse pixel grain of the reference dioramas instead of a smooth 1-px texture; -look "tpu=x" overrides.</summary>
        public static float TexelsPerUnit = LookArg("tpu", 24f);
        public static int FlatSize = 32;      // side of a generated tile for flat-coloured surfaces
        public static float FlatMinExtent = 1.5f;   // bounds diagonal under which a flat surface is left smooth
        public static float FlatSpread = 0.06f;     // value step between the three tones of a tile

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly string[] ColourProps = { "_BaseColor", "_Color", "_Tint" };
        static bool flatPix;                  // cleared by -noflatpix in Install
        readonly Dictionary<Texture, Texture2D> cache = new Dictionary<Texture, Texture2D>();
        readonly Dictionary<Texture, Texture2D> matteTerrainCache = new Dictionary<Texture, Texture2D>();
        readonly Dictionary<Material, Texture2D> flatCache = new Dictionary<Material, Texture2D>();
        readonly Dictionary<Texture, Vector3> meanCache = new Dictionary<Texture, Vector3>();
        readonly Dictionary<Material, Material> swapped = new Dictionary<Material, Material>();
        readonly Dictionary<Texture, float> worldPerUv = new Dictionary<Texture, float>();
        readonly List<string> pixeliseReports = new List<string>();

        public static void Install()
        {
            var args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args, "-notexpix") >= 0) return;
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() && LookArg("terpix", 0f) <= 0f) return;
            flatPix = System.Array.IndexOf(args, "-noflatpix") < 0;
            if (FindFirstObjectByType<EchoPixelTextures>()) return;
            new GameObject("EchoPixelTextures").AddComponent<EchoPixelTextures>();
        }

        System.Collections.IEnumerator Start()
        {
            yield return new WaitForSeconds(0.5f);   // let the other runtime installers swap their materials first
            Apply();
        }

        void Apply()
        {
            var densityValues = new Dictionary<Texture, List<float>>();
            var flatValues = new Dictionary<Material, List<float>>();
            var meshDensityCache = new Dictionary<Mesh, float>();
            var meshScaleCache = new Dictionary<Mesh, Vector3>();
            foreach (var renderer in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!renderer || renderer is SpriteRenderer || renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer) continue;
                var mesh = MeshOf(renderer);
                if (!mesh) continue;
                float meshDensity = MeshDensity(mesh, renderer.transform.lossyScale, meshDensityCache, meshScaleCache);
                // Flat surfaces are only tiled when they are big enough for the pattern to read, and only where there are UVs to map it.
                bool big = renderer.bounds.size.magnitude > FlatMinExtent && HasUv(mesh);
                foreach (var m in renderer.sharedMaterials)
                {
                    if (!m) continue;
                    if (m.IsKeywordEnabled("_ECHO_MATTILES") || (m.name != null && m.name.Contains("(HouseHD2D)"))) continue;
                    var name = AlbedoName(m);
                    if (name == null) continue;
                    var tex = m.GetTexture(name);
                    if (tex && !Placeholder(tex))
                    {
                        if (tex.dimension == UnityEngine.Rendering.TextureDimension.Tex2D) AddDensity(densityValues, tex, meshDensity);
                    }
                    // No albedo at all: remember how big the world is here, the tile repeats with it.
                    else if (flatPix && big) AddDensity(flatValues, m, meshDensity > 0f ? meshDensity : renderer.bounds.size.magnitude);
                }
            }
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                var data = t ? t.terrainData : null;
                if (!data) continue;
                foreach (var layer in data.terrainLayers)
                    if (layer && layer.diffuseTexture && layer.tileSize.x > 0f)
                        AddDensity(densityValues, layer.diffuseTexture, layer.tileSize.x);
            }
            worldPerUv.Clear();
            foreach (var pair in densityValues) worldPerUv[pair.Key] = Median(pair.Value);
            var flatDensity = new Dictionary<Material, float>();
            foreach (var pair in flatValues) flatDensity[pair.Key] = Median(pair.Value);

            int mats = 0, flatMats = 0, noDensity = 0;
            var skipped = new Dictionary<string, int>();
            pixeliseReports.Clear();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r || r is SpriteRenderer || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                var mesh = MeshOf(r);
                float meshDensity = mesh ? MeshDensity(mesh, r.transform.lossyScale, meshDensityCache, meshScaleCache) : 0f;
                if (meshDensity <= 0f) noDensity++;
                var src = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < src.Length; i++)
                {
                    var m = src[i];
                    if (!m) continue;
                    if (m.IsKeywordEnabled("_ECHO_MATTILES") || (m.name != null && (m.name.StartsWith("OT2_") || m.name.Contains("(HouseHD2D)")))) continue;   // §627: Blender 3D VillageTerraces use full 1024 Trilinear gpt-6-luna tiles matching ValleyTerrain!
                    // One decision per material, so a shared material looks the same on every renderer.
                    bool tiled = flatDensity.TryGetValue(m, out var materialDensity);
                    if (!swapped.TryGetValue(m, out var pm))
                    {
                        pm = Convert(m, tiled, tiled ? materialDensity : meshDensity, out bool tile);
                        swapped[m] = pm;
                        if (pm != m) { mats++; if (tile) flatMats++; }
                    }
                    if (pm != m) { src[i] = pm; changed = true; continue; }
                    var reason = Reason(m, mesh, tiled);
                    if (reason != null) Skip(skipped, m, reason);
                }
                if (changed) r.sharedMaterials = src;
            }
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                var data = t ? t.terrainData : null;
                if (!data) continue;
                var layers = data.terrainLayers;
                if (LookArg("terpix", 0f) <= 0f) continue;   // §420: the terrain layers are painted pixel-art tiles now; shrinking them again only blurs the strokes
                foreach (var l in layers) if (l && l.diffuseTexture) l.diffuseTexture = Pixelise(l.diffuseTexture, !l.maskMapTexture && l.smoothness <= 0f) ?? l.diffuseTexture;
                data.terrainLayers = layers;
            }
            ReportSkip(skipped, noDensity);
            Debug.Log($"[PixTex] materials converted={mats} flat={flatMats} textures={cache.Count}");
            int densityCount = 0;
            foreach (var tex in cache.Keys) if (worldPerUv.ContainsKey(tex)) densityCount++;
            float edgeTotal = 0f;
            int pixelisedCount = 0;
            foreach (var tex in cache.Values)
            {
                if (!tex) continue;
                edgeTotal += Mathf.Max(tex.width, tex.height);
                pixelisedCount++;
            }
            float averageEdge = pixelisedCount > 0 ? edgeTotal / pixelisedCount : 0f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[PixTex] density: 贴图总数={0}, 有密度记录={1}, 平均目标边长={2:0.0}", cache.Count, densityCount, averageEdge));
            for (int i = 0; i < pixeliseReports.Count && i < 40; i++) Debug.Log(pixeliseReports[i]);
        }

        static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            var filter = r.GetComponent<MeshFilter>();
            return filter ? filter.sharedMesh : null;
        }

        /// <summary>World units per UV unit for a mesh at a scale, cached; 0 when the mesh cannot be measured (not readable).</summary>
        static float MeshDensity(Mesh mesh, Vector3 scale, Dictionary<Mesh, float> cache, Dictionary<Mesh, Vector3> scales)
        {
            if (cache.TryGetValue(mesh, out var cached) && scales.TryGetValue(mesh, out var cachedScale) && cachedScale == scale) return cached;
            cache[mesh] = TryEstimateWorldPerUv(mesh, scale, out var value) ? value : 0f;
            scales[mesh] = scale;
            return cache[mesh];
        }

        static bool HasUv(Mesh mesh) => mesh && mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0);

        static bool Placeholder(Texture tex) => tex && tex.width <= 4 && tex.height <= 4;   // Unity's white / gray / normal fill

        /// <summary>Name of the albedo slot: _BaseMap, _MainTex, or any other *BaseMap / *MainTex texture property (KitLit keeps both).</summary>
        static string AlbedoName(Material m)
        {
            if (!m || !m.shader) return null;
            if (m.HasProperty(BaseMap)) return "_BaseMap";
            if (m.HasProperty(MainTex)) return "_MainTex";
            var shader = m.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                if (shader.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Texture) continue;
                var name = shader.GetPropertyName(i);
                if (name == null) continue;
                if (name.EndsWith("BaseMap", System.StringComparison.Ordinal) || name.EndsWith("MainTex", System.StringComparison.Ordinal)) return name;
            }
            return null;
        }

        /// <summary>Why this renderer kept its original material, or null when it was converted.</summary>
        string Reason(Material m, Mesh mesh, bool allowTile)
        {
            if (!mesh) return "no mesh";
            var name = AlbedoName(m);
            if (name == null) return "no albedo property";
            var tex = m.GetTexture(name);
            if (!tex || Placeholder(tex)) return allowTile ? null : "no albedo texture";
            if (tex.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) return "albedo not 2D";
            return Pixelise(tex) ? null : "texture already small";
        }

        static void Skip(Dictionary<string, int> counts, Material m, string reason)
        {
            var key = (string.IsNullOrEmpty(m.name) ? "(unnamed)" : m.name) + " " + reason;
            counts.TryGetValue(key, out var n);
            counts[key] = n + 1;
        }

        static void ReportSkip(Dictionary<string, int> counts, int noDensity)
        {
            var rows = new List<KeyValuePair<string, int>>(counts);
            rows.Sort((a, b) => a.Value != b.Value ? b.Value - a.Value : string.CompareOrdinal(a.Key, b.Key));
            int renderers = 0;
            foreach (var row in rows) renderers += row.Value;
            var text = new System.Text.StringBuilder();
            text.Append("[TEXPIX] skipped ").Append(renderers).Append(" material slot(s) in ").Append(rows.Count).Append(" group(s)");
            text.Append("; no uv density estimate: ").Append(noDensity).Append(" renderer(s)");
            if (rows.Count == 0) { Debug.Log(text.ToString()); return; }
            text.Append(':');
            for (int i = 0; i < rows.Count; i++)
            {
                if (i >= 24) { text.Append(" +").Append(rows.Count - 24).Append(" more"); break; }
                text.Append(' ').Append(rows[i].Key).Append('=').Append(rows[i].Value);
            }
            Debug.Log(text.ToString());
        }

        static void AddDensity<TKey>(Dictionary<TKey, List<float>> values, TKey key, float density)
        {
            if (key is null || density <= 0f || float.IsNaN(density) || float.IsInfinity(density)) return;
            if (!values.TryGetValue(key, out var list)) values[key] = list = new List<float>();
            list.Add(density);
        }

        static bool TryEstimateWorldPerUv(Mesh mesh, Vector3 scale, out float value)
        {
            value = 0f;
            if (!mesh || !mesh.isReadable) return false;
            var vertices = mesh.vertices;
            var uvs = mesh.uv;
            var triangles = mesh.triangles;
            int triangleCount = triangles.Length / 3;
            int sampleCount = Mathf.Min(300, triangleCount);
            if (sampleCount == 0 || vertices.Length == 0 || uvs.Length < vertices.Length) return false;
            var ratios = new List<float>(sampleCount);
            for (int i = 0; i < sampleCount; i++)
            {
                int triangle = (int)((long)i * triangleCount / sampleCount);
                int offset = triangle * 3;
                int ia = triangles[offset], ib = triangles[offset + 1], ic = triangles[offset + 2];
                if (ia < 0 || ib < 0 || ic < 0 || ia >= vertices.Length || ib >= vertices.Length || ic >= vertices.Length) continue;
                var a = Vector3.Scale(vertices[ia], scale);
                var b = Vector3.Scale(vertices[ib], scale);
                var c = Vector3.Scale(vertices[ic], scale);
                float worldArea = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                var ua = uvs[ia];
                var ub = uvs[ib];
                var uc = uvs[ic];
                float uvArea = Mathf.Abs((ub.x - ua.x) * (uc.y - ua.y) - (ub.y - ua.y) * (uc.x - ua.x)) * 0.5f;
                if (uvArea < 1e-8f || worldArea <= 0f) continue;
                float ratio = Mathf.Sqrt(worldArea / uvArea);
                if (ratio > 0f && !float.IsInfinity(ratio) && !float.IsNaN(ratio)) ratios.Add(ratio);
            }
            if (ratios.Count == 0) return false;
            ratios.Sort();
            int middle = ratios.Count / 2;
            value = ratios.Count % 2 == 0 ? (ratios[middle - 1] + ratios[middle]) * 0.5f : ratios[middle];
            return value > 0f && !float.IsInfinity(value) && !float.IsNaN(value);
        }

        static float Median(List<float> values)
        {
            values.Sort();
            int middle = values.Count / 2;
            return values.Count % 2 == 0 ? (values[middle - 1] + values[middle]) * 0.5f : values[middle];
        }

        /// <summary>Copy of the material: pixelised albedo when it has one, a generated tile when it has none. Assets on disk stay untouched.</summary>
        Material Convert(Material m, bool allowTile, float density, out bool tile)
        {
            tile = false;
            var name = AlbedoName(m);
            if (name == null) return m;
            var tex = m.GetTexture(name);
            if (tex && !Placeholder(tex))
            {
                if (tex.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) return m;
                var px = Pixelise(tex);
                if (!px) return m;
                var copy = new Material(m) { name = m.name + " (PixTex)" };
                copy.SetTexture(name, px);
                if (name == "_BaseMap" && copy.HasProperty(MainTex)) copy.SetTexture(MainTex, px);
                return copy;
            }
            if (!allowTile) return m;
            var generated = FlatTexture(m, tex);
            if (!generated) return m;
            var flat = new Material(m) { name = m.name + " (FlatPix)" };
            flat.SetTexture(name, generated);
            if (name == "_BaseMap" && flat.HasProperty(MainTex)) flat.SetTexture(MainTex, generated);
            // ~TexelsPerUnit texels per metre: the tile repeats worldPerUv * TexelsPerUnit / FlatSize times over one UV unit.
            if (density > 0f)
            {
                float repeat = density * TexelsPerUnit / Mathf.Max(8, FlatSize);
                flat.SetTextureScale(Shader.PropertyToID(name), new Vector2(repeat, repeat));
            }
            foreach (var property in ColourProps)
                if (flat.HasProperty(property)) flat.SetColor(property, new Color(1f, 1f, 1f, flat.GetColor(property).a));   // colour lives in the tile now
            tile = true;
            return flat;
        }

        /// <summary>Seamless 32x32 tile of three tones around the material colour, drawn as 2x2..3x3 blobs so a flat surface still reads
        /// as hand-placed pixel patches instead of a smooth gradient. Lights lean warm, darks lean cool.</summary>
        Texture2D FlatTexture(Material m, Texture placeholder)
        {
            if (flatCache.TryGetValue(m, out var done)) return done;
            var colour = BaseColour(m, placeholder);
            int n = Mathf.Max(8, FlatSize);
            Color32 mid = Gamma(colour);
            Color32 hi = Tone(mid, FlatSpread, 1f);
            Color32 lo = Tone(mid, -FlatSpread, -1f);
            var px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++) px[i] = mid;
            var rnd = new System.Random(StableHash(m.name));
            for (int k = 0, blobs = n * 6; k < blobs; k++)
            {
                var tone = rnd.Next(2) == 0 ? hi : lo;
                int size = 2 + rnd.Next(2), x0 = rnd.Next(n), y0 = rnd.Next(n);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        px[((y0 + y) % n) * n + (x0 + x) % n] = tone;   // wraps around, so the tile stays seamless
            }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = m.name + "_flatpix",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            flatCache[m] = tex;
            return tex;
        }

        /// <summary>Tint of a flat material times the average of its placeholder texture, so a white default stays white.</summary>
        Color BaseColour(Material m, Texture placeholder)
        {
            var colour = Color.white;
            foreach (var property in ColourProps)
                if (m.HasProperty(property)) { colour = m.GetColor(property); break; }
            if (!placeholder) return colour;
            if (!meanCache.TryGetValue(placeholder, out var mean))
            {
                mean = AverageSource(placeholder) / 255f;
                meanCache[placeholder] = mean;
            }
            return new Color(colour.r * mean.x, colour.g * mean.y, colour.b * mean.z, colour.a);
        }

        /// <summary>Value shifted, plus a warm / cool lean: light patches go warmer, dark patches cooler.</summary>
        static Color32 Tone(Color32 c, float value, float warm)
        {
            return new Color(
                Mathf.Clamp01(c.r / 255f * (1f + value) + warm * 0.02f),
                Mathf.Clamp01(c.g / 255f * (1f + value) + warm * 0.006f),
                Mathf.Clamp01(c.b / 255f * (1f + value) - warm * 0.018f),
                c.a / 255f);
        }

        // Material colours are linear in a linear project; the tile bytes are sRGB like every other albedo.
        static Color32 Gamma(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.gamma : c;

        static int StableHash(string s)   // material names must give the same tile every run
        {
            unchecked
            {
                int hash = 17;
                for (int i = 0; s != null && i < s.Length; i++) hash = hash * 31 + s[i];
                return hash & 0x7fffffff;
            }
        }

        Texture2D Pixelise(Texture src, bool matteTerrain = false)
        {
            var targetCache = matteTerrain ? matteTerrainCache : cache;
            if (targetCache.TryGetValue(src, out var done)) return done;
            if (src.width <= MinSize && src.height <= MinSize) { targetCache[src] = null; return null; }   // already tiny
            bool hasDensity = worldPerUv.TryGetValue(src, out var density) && density > 0f;
            int w, h;
            if (hasDensity)
            {
                float targetWidth = Mathf.Clamp(Mathf.Round(density * TexelsPerUnit), MinSize, 256f);
                float scale = Mathf.Min(targetWidth / src.width, 256f / Mathf.Max(src.width, src.height), 1f);
                w = Mathf.Clamp(Mathf.RoundToInt(src.width * scale), 1, src.width);
                h = Mathf.Clamp(Mathf.RoundToInt(src.height * scale), 1, src.height);
            }
            else
            {
                float k = Mathf.Min(Shrink, (float)MaxSize / Mathf.Max(src.width, src.height));
                w = Mathf.Max(MinSize, Mathf.RoundToInt(src.width * k));
                h = Mathf.Max(MinSize, Mathf.RoundToInt(src.height * k));
            }
            var sourceMean = AverageSource(src);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previousTarget = RenderTexture.active;
            var previousFilter = src.filterMode;
            Texture2D tex = null;
            try
            {
                src.filterMode = FilterMode.Bilinear;
                Graphics.Blit(src, rt);   // also the only way in for non-readable textures
                RenderTexture.active = rt;
                // Terrain Lit treats diffuse alpha as smoothness; opaque matte layers must stay RGB.
                tex = new Texture2D(w, h, matteTerrain ? TextureFormat.RGB24 : TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            }
            finally
            {
                src.filterMode = previousFilter;
                RenderTexture.active = previousTarget;
                RenderTexture.ReleaseTemporary(rt);
            }
            var px = tex.GetPixels32();
            var resizedMean = Average(px);
            float redCorrection = Correction(sourceMean.x, resizedMean.x);
            float greenCorrection = Correction(sourceMean.y, resizedMean.y);
            float blueCorrection = Correction(sourceMean.z, resizedMean.z);
            for (int i = 0; i < px.Length; i++)
            {
                px[i].r = (byte)Mathf.Clamp(Mathf.RoundToInt(px[i].r * redCorrection), 0, 255);
                px[i].g = (byte)Mathf.Clamp(Mathf.RoundToInt(px[i].g * greenCorrection), 0, 255);
                px[i].b = (byte)Mathf.Clamp(Mathf.RoundToInt(px[i].b * blueCorrection), 0, 255);
            }
            Crisp(px, tex.width, tex.height, TexContrast);
            float lv = Levels - 1;
            for (int i = 0; i < px.Length; i++)
            {
                px[i].r = Q(px[i].r, lv); px[i].g = Q(px[i].g, lv); px[i].b = Q(px[i].b, lv);
            }
            var finalMean = Average(px);
            var meanShift = finalMean - sourceMean;
            tex.SetPixels32(px);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = src.wrapMode;
            tex.Apply(false, true);
            tex.name = src.name + "_pix";
            targetCache[src] = tex;
            string densityText = hasDensity ? density.ToString("0.###", CultureInfo.InvariantCulture) : "none";
            pixeliseReports.Add(string.Format(CultureInfo.InvariantCulture,
                "[PixTex] {0} src={1}x{2} -> {3}x{4} worldPerUV={5} meanShift=({6:0.0;-0.0;0.0},{7:0.0;-0.0;0.0},{8:0.0;-0.0;0.0})",
                src.name, src.width, src.height, w, h, densityText, meanShift.x, meanShift.y, meanShift.z));
            return tex;
        }

        static Vector3 AverageSource(Texture src)
        {
            if (src is Texture2D source2D && source2D.isReadable) return Average(source2D.GetPixels32());
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previousTarget = RenderTexture.active;
            Texture2D readable = null;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                readable = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, false);
                readable.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0, false);
                readable.Apply(false, false);
                return Average(readable.GetPixels32());
            }
            finally
            {
                RenderTexture.active = previousTarget;
                RenderTexture.ReleaseTemporary(rt);
                if (readable) Destroy(readable);
            }
        }

        static Vector3 Average(Color32[] pixels)
        {
            if (pixels.Length == 0) return Vector3.zero;
            double r = 0, g = 0, b = 0;
            for (int i = 0; i < pixels.Length; i++) { r += pixels[i].r; g += pixels[i].g; b += pixels[i].b; }
            double count = pixels.Length;
            return new Vector3((float)(r / count), (float)(g / count), (float)(b / count));
        }

        static float Correction(float sourceMean, float resizedMean)
        {
            return resizedMean > 0f ? Mathf.Clamp(sourceMean / resizedMean, 0.9f, 1.1f) : 1f;
        }

        static byte Q(byte v, float lv) => (byte)(Mathf.Round(v / 255f * lv) / lv * 255f);

        void OnDestroy()
        {
            foreach (var kv in cache) if (kv.Value) Destroy(kv.Value);
            foreach (var kv in matteTerrainCache) if (kv.Value) Destroy(kv.Value);
            foreach (var kv in flatCache) if (kv.Value) Destroy(kv.Value);
            foreach (var kv in swapped) if (kv.Value && kv.Value != kv.Key) Destroy(kv.Value);
            cache.Clear();
            matteTerrainCache.Clear();
            flatCache.Clear();
            swapped.Clear();
            meanCache.Clear();
            worldPerUv.Clear();
            pixeliseReports.Clear();
        }
    }
}
