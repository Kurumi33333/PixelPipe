using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Scans Assets/Valley/Prefabs, extracts objective mesh metrics (bounds, minY, tris, materials, collider),
    /// infers semantic tags/biomes/placement defaults, and preserves manual overrides in AssetCatalog.json.</summary>
    public static class PcgAssetScanner
    {
        public const string PrefabsRoot = "Assets/Valley/Prefabs";

        public static PcgAssetCatalog ScanAndSave(string catalogPath = PcgAssetCatalog.DefaultCatalogPath)
        {
            var existing = PcgAssetCatalog.LoadOrNull(catalogPath);
            var previousByPath = new Dictionary<string, PcgAssetEntry>(StringComparer.OrdinalIgnoreCase);
            if (existing != null && existing.entries != null)
            {
                foreach (var e in existing.entries)
                {
                    if (e != null && !string.IsNullOrEmpty(e.prefabPath))
                        previousByPath[e.prefabPath] = e;
                }
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabsRoot });
            var entries = new List<PcgAssetEntry>(guids.Length);

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid).Replace('\\', '/');
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!prefab) continue;

                var entry = BuildEntry(path, prefab);
                if (previousByPath.TryGetValue(path, out var prev))
                {
                    // Always preserve author-tuned front yaw and explicit manual overrides.
                    entry.frontYawOffset = prev.frontYawOffset;
                    if (prev.manualOverride)
                    {
                        entry.manualOverride = true;
                        entry.category = prev.category;
                        entry.biomes = prev.biomes;
                        entry.tags = prev.tags;
                        entry.frontClearance = prev.frontClearance;
                        entry.maxSlope = prev.maxSlope;
                        entry.minSpacing = prev.minSpacing;
                        entry.scaleMin = prev.scaleMin;
                        entry.scaleMax = prev.scaleMax;
                    }
                    else if (prev.frontClearance > 0f && Math.Abs(prev.frontClearance - entry.frontClearance) > 0.01f)
                    {
                        entry.frontClearance = prev.frontClearance;
                    }
                }
                entries.Add(entry);
            }

            entries = entries
                .OrderBy(e => e.group, StringComparer.Ordinal)
                .ThenBy(e => e.id, StringComparer.Ordinal)
                .ToList();

            var catalog = new PcgAssetCatalog
            {
                version = "0.1",
                generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                entries = entries,
            };

            catalog.Save(catalogPath);
            AssetDatabase.Refresh();
            Debug.Log($"[WorldPcg] Scanned {entries.Count} prefabs into {catalogPath}");
            return catalog;
        }

        static PcgAssetEntry BuildEntry(string prefabPath, GameObject prefab)
        {
            string group = Path.GetFileName(Path.GetDirectoryName(prefabPath)) ?? "未分类";
            string stem = Path.GetFileNameWithoutExtension(prefabPath);

            MeasurePrefabMetrics(prefab, out Vector3 size, out float minY, out int tris, out int matCount, out bool hasCol);

            var entry = new PcgAssetEntry
            {
                id = $"{group}/{stem}",
                name = stem,
                prefabPath = prefabPath,
                group = group,
                size = size,
                minY = minY,
                triangles = tris,
                materialCount = matCount,
                hasCollider = hasCol,
            };

            InferSemantics(entry);
            return entry;
        }

        static void MeasurePrefabMetrics(
            GameObject prefab,
            out Vector3 size,
            out float minY,
            out int totalTris,
            out int materialCount,
            out bool hasCollider)
        {
            var mfs = prefab.GetComponentsInChildren<MeshFilter>(true);
            var mats = new HashSet<Material>();
            totalTris = 0;

            bool hasBounds = false;
            Vector3 bMin = Vector3.zero;
            Vector3 bMax = Vector3.zero;
            Matrix4x4 rootW2L = prefab.transform.worldToLocalMatrix;

            foreach (var mf in mfs)
            {
                if (!mf || !mf.sharedMesh) continue;
                var mesh = mf.sharedMesh;
                totalTris += mesh.triangles.Length / 3;

                var mr = mf.GetComponent<MeshRenderer>();
                if (mr && mr.sharedMaterials != null)
                {
                    foreach (var m in mr.sharedMaterials)
                    {
                        if (m) mats.Add(m);
                    }
                }

                Bounds lb = mesh.bounds;
                Matrix4x4 toRoot = rootW2L * mf.transform.localToWorldMatrix;
                for (int ix = 0; ix < 2; ix++)
                for (int iy = 0; iy < 2; iy++)
                for (int iz = 0; iz < 2; iz++)
                {
                    Vector3 corner = new Vector3(
                        ix == 0 ? lb.min.x : lb.max.x,
                        iy == 0 ? lb.min.y : lb.max.y,
                        iz == 0 ? lb.min.z : lb.max.z);
                    Vector3 p = toRoot.MultiplyPoint3x4(corner);
                    if (!hasBounds)
                    {
                        bMin = p;
                        bMax = p;
                        hasBounds = true;
                    }
                    else
                    {
                        bMin = Vector3.Min(bMin, p);
                        bMax = Vector3.Max(bMax, p);
                    }
                }
            }

            if (hasBounds)
            {
                size = bMax - bMin;
                minY = bMin.y;
            }
            else
            {
                size = Vector3.one;
                minY = 0f;
            }

            materialCount = mats.Count;
            hasCollider = prefab.GetComponentInChildren<Collider>(true) != null;
        }

        static void InferSemantics(PcgAssetEntry e)
        {
            string n = e.name ?? string.Empty;
            string g = e.group ?? string.Empty;
            var tags = new List<string>();
            var biomes = new List<string>();

            bool HasAny(params string[] keys)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    if (n.IndexOf(keys[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                return false;
            }

            if (g == "室内")
            {
                e.category = "interior";
                biomes.Add("interior");
                tags.Add("interior");
                e.maxSlope = 5f;
                e.minSpacing = 0.5f;
                e.scaleMin = 1f;
                e.scaleMax = 1f;
            }
            else if (HasAny("tree_", "阔叶树", "针叶树", "枯树"))
            {
                e.category = "tree";
                biomes.AddRange(new[] { "forest", "meadow", "village", "ruins" });
                tags.Add(HasAny("枯树") ? "dead_tree" : "tree");
                if ((g == "Nature" || g == "自然")) tags.Add("lush_tree");
                else if (g == "道具") tags.Add("toy_tree");
                if (HasAny("针叶", "tree_c")) tags.Add("pine");
                if (HasAny("阔叶", "tree_b")) tags.Add("broadleaf");
                e.maxSlope = 28f;
                e.minSpacing = Mathf.Max(2.8f, Mathf.Max(e.size.x, e.size.z) * 0.6f);
                e.scaleMin = 0.90f;
                e.scaleMax = 1.30f;
            }
            else if (HasAny("bush_", "灌木", "草丛", "花丛", "芦苇", "睡莲"))
            {
                e.category = "foliage";
                if (HasAny("芦苇", "睡莲"))
                {
                    biomes.Add("riverbank");
                    tags.Add("reed");
                    tags.Add("wet");
                }
                else
                {
                    biomes.AddRange(new[] { "forest", "meadow", "village", "ruins", "riverbank" });
                    if (HasAny("花")) tags.Add("flower");
                    if (HasAny("灌木", "bush")) tags.Add("bush");
                    if (HasAny("灌木") && g == "道具") tags.Add("lowpoly_egg");
                    if (HasAny("草")) tags.Add("grass");
                }
                e.maxSlope = 35f;
                e.minSpacing = 0.7f;
                e.scaleMin = 0.85f;
                e.scaleMax = 1.25f;
            }
            else if (HasAny("rock", "stone", "岩石", "碎石") && !HasAny("悬浮", "well", "水井", "house", "cottage"))
            {
                e.category = "rock";
                biomes.AddRange(new[] { "forest", "ruins", "meadow", "riverbank", "mountain" });
                if (HasAny("moss")) tags.Add("mossy");
                if (HasAny("碎石")) tags.Add("pebbles");
                else tags.Add("boulder");
                e.maxSlope = 42f;
                e.minSpacing = Mathf.Max(1.0f, Mathf.Max(e.size.x, e.size.z) * 0.75f);
                e.scaleMin = 0.75f;
                e.scaleMax = 1.35f;
            }
            else if (HasAny("桥", "码头", "木船", "水车", "岸", "小溪", "水面", "踏脚石"))
            {
                e.category = "waterfront";
                biomes.Add("riverbank");
                if (HasAny("桥")) tags.Add("bridge");
                if (HasAny("码头")) tags.Add("dock");
                if (HasAny("水车")) tags.Add("waterwheel");
                if (HasAny("船")) tags.Add("boat");
                if (HasAny("踏脚石")) tags.Add("stepping_stone");
                e.maxSlope = 18f;
                e.minSpacing = 1.5f;
                e.scaleMin = 0.95f;
                e.scaleMax = 1.05f;
            }
            else if (HasAny("路块", "石阶", "坡道", "过渡块", "悬崖"))
            {
                e.category = "path";
                biomes.Add("any");
                if (HasAny("石阶")) tags.Add("stairs");
                if (HasAny("坡道")) tags.Add("ramp");
                if (HasAny("石板")) tags.Add("cobble");
                if (HasAny("泥土")) tags.Add("dirt");
                e.maxSlope = 35f;
                e.minSpacing = 1.0f;
                e.scaleMin = 1f;
                e.scaleMax = 1f;
            }
            else if (g == "Buildings" || HasAny("小屋", "民居", "农庄", "面包房", "谷仓", "礼拜堂", "旅舍", "公会", "锻坊", "树桩屋", "cottage", "house"))
            {
                e.category = "building";
                biomes.AddRange(new[] { "village", "meadow" });
                tags.Add("building");
                if (HasAny("礼拜堂")) tags.Add("chapel");
                if (HasAny("面包房", "旅舍", "公会", "锻坊")) tags.Add("shop");
                e.frontClearance = 3.2f;
                e.maxSlope = 10f;
                e.minSpacing = Mathf.Max(4.0f, Mathf.Max(e.size.x, e.size.z) + 2.0f);
                e.scaleMin = 0.96f;
                e.scaleMax = 1.04f;
            }
            else if (g == "地标" || HasAny("塔", "风车", "水泉", "井台", "标石", "城门", "祭所", "石门", "神龛", "拱门", "钟架", "晶簇", "圆顶楼", "obs_tower"))
            {
                e.category = "landmark";
                if (HasAny("神龛", "拱门", "石门", "晶簇", "石钟", "祭所", "失落"))
                {
                    biomes.AddRange(new[] { "ruins", "forest" });
                    tags.Add("ruins");
                }
                else
                {
                    biomes.AddRange(new[] { "village", "meadow", "ruins" });
                    tags.Add("village_landmark");
                }
                tags.Add("landmark");
                e.frontClearance = 3.5f;
                e.maxSlope = 12f;
                e.minSpacing = Mathf.Max(4.5f, Mathf.Max(e.size.x, e.size.z) + 2.5f);
                e.scaleMin = 0.95f;
                e.scaleMax = 1.05f;
            }
            else
            {
                e.category = "prop";
                biomes.AddRange(new[] { "village", "meadow", "ruins", "forest" });
                if (HasAny("灯")) tags.Add("lantern");
                if (HasAny("路牌", "告示")) tags.Add("sign");
                if (HasAny("长椅", "桌椅")) tags.Add("seating");
                if (HasAny("桶", "箱", "麻袋", "陶罐", "柴薪", "推车", "干草")) tags.Add("clutter");
                if (HasAny("围栏", "篱笆", "矮墙", "院门")) tags.Add("fence");
                if (HasAny("摊", "水井")) tags.Add("market");
                if (HasAny("水井", "well")) tags.Add("well");
                if (HasAny("树桩")) tags.Add("woodland");
                e.maxSlope = 20f;
                e.minSpacing = Mathf.Max(0.8f, Mathf.Max(e.size.x, e.size.z) * 0.8f);
                e.scaleMin = 0.92f;
                e.scaleMax = 1.08f;
            }

            e.biomes = biomes.Distinct().ToArray();
            e.tags = tags.Distinct().ToArray();
        }
    }
}
