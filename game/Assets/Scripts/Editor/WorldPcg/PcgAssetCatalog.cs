using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Metadata entry describing one 3D prefab in Assets/Valley/Prefabs for semantic PCG placement.</summary>
    [Serializable]
    public class PcgAssetEntry
    {
        public string id;
        public string name;
        public string prefabPath;
        public string group;
        public string category;
        public string[] biomes = Array.Empty<string>();
        public string[] tags = Array.Empty<string>();
        public Vector3 size;
        public float minY;
        public int triangles;
        public int materialCount;
        public bool hasCollider;
        public float frontYawOffset;
        public float frontClearance;
        public float maxSlope = 25f;
        public float minSpacing = 1.5f;
        public float scaleMin = 0.9f;
        public float scaleMax = 1.1f;
        public bool manualOverride;

        public bool HasTag(string tag)
        {
            if (string.IsNullOrEmpty(tag) || tags == null) return false;
            for (int i = 0; i < tags.Length; i++)
            {
                if (string.Equals(tags[i], tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool SupportsBiome(string biome)
        {
            if (string.IsNullOrEmpty(biome) || biomes == null || biomes.Length == 0) return true;
            for (int i = 0; i < biomes.Length; i++)
            {
                if (string.Equals(biomes[i], "any", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(biomes[i], biome, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }

    /// <summary>Serializable catalog of all scanned Valley prefabs with query helpers.</summary>
    [Serializable]
    public class PcgAssetCatalog
    {
        public const string DefaultCatalogPath = "Assets/Valley/Pcg/AssetCatalog.json";

        public string version = "0.1";
        public string generatedAt;
        public List<PcgAssetEntry> entries = new List<PcgAssetEntry>();

        public PcgAssetEntry FindById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].id, id, StringComparison.OrdinalIgnoreCase))
                    return entries[i];
            }
            return null;
        }

        /// <summary>Finds the closest matching prefab entry by keyword (exact name match first, then substring).</summary>
        public PcgAssetEntry FindBestMatch(string keyword, string preferredCategory = null)
        {
            if (string.IsNullOrEmpty(keyword)) return null;

            PcgAssetEntry substringMatch = null;
            PcgAssetEntry fallbackMatch = null;

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null) continue;
                bool catOk = string.IsNullOrEmpty(preferredCategory) ||
                             string.Equals(e.category, preferredCategory, StringComparison.OrdinalIgnoreCase);

                if (string.Equals(e.name, keyword, StringComparison.OrdinalIgnoreCase))
                {
                    if (catOk) return e;
                    fallbackMatch ??= e;
                }
                else if ((e.name != null && e.name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) ||
                         (e.id != null && e.id.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    if (catOk) substringMatch ??= e;
                    else fallbackMatch ??= e;
                }
            }

            return substringMatch ?? fallbackMatch;
        }

        public List<PcgAssetEntry> Filter(string category, string biome = null, string requiredTag = null)
        {
            var result = new List<PcgAssetEntry>();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null) continue;
                if (!string.IsNullOrEmpty(category) &&
                    !string.Equals(e.category, category, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!e.SupportsBiome(biome))
                    continue;
                if (!string.IsNullOrEmpty(requiredTag) && !e.HasTag(requiredTag))
                    continue;
                result.Add(e);
            }
            return result;
        }

        public static PcgAssetEntry PickDeterministic(List<PcgAssetEntry> candidates, System.Random rng)
        {
            if (candidates == null || candidates.Count == 0) return null;
            return candidates[rng.Next(candidates.Count)];
        }

        public static PcgAssetCatalog LoadOrNull(string assetPath = DefaultCatalogPath)
        {
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath)) return null;
            string json = File.ReadAllText(fullPath);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonUtility.FromJson<PcgAssetCatalog>(json);
        }

        public void Save(string assetPath = DefaultCatalogPath)
        {
            string fullPath = Path.GetFullPath(assetPath);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(fullPath, JsonUtility.ToJson(this, true));
        }
    }
}
