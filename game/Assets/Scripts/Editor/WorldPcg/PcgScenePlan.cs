using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>2D XZ coordinate in meters relative to scene center (0, 0).</summary>
    [Serializable]
    public struct Vec2XZ
    {
        public float x;
        public float z;

        public Vec2XZ(float x, float z)
        {
            this.x = x;
            this.z = z;
        }

        public Vector2 ToVector2() => new Vector2(x, z);
    }

    /// <summary>Discrete HD-2D terrain terrace plateau with quintic smoothstep border.</summary>
    [Serializable]
    public class PcgTerraceSpec
    {
        public string id;
        public string biome = "meadow";
        public float centerX;
        public float centerZ;
        public float radiusX = 20f;
        public float radiusZ = 20f;
        public float rotationDeg;
        public float elevation = 8f;
        public float blendWidth = 6f;
    }

    /// <summary>Hydrology polyline enforced to strictly monotonic non-increasing elevation.</summary>
    [Serializable]
    public class PcgRiverSpec
    {
        public string id = "main_river";
        public float width = 6.5f;
        public float depth = 1.6f;
        public float startElevation = 5.4f;
        public float minDropPerMeter = 0.012f;
        public List<Vec2XZ> points = new List<Vec2XZ>();
    }

    /// <summary>Walkable road or trail stamped smoothly onto terrain; steep segments trigger stone stairs.</summary>
    [Serializable]
    public class PcgPathSpec
    {
        public string id = "main_road";
        public float width = 4.0f;
        public bool isMain = true;
        public float maxWalkSlopeDeg = 14f;
        public List<Vec2XZ> points = new List<Vec2XZ>();
    }

    /// <summary>Hero landmark or building placement directive resolved against terrain pads and nearest road.</summary>
    [Serializable]
    public class PcgPlacementSpec
    {
        public string id;
        public string prefabKeyword;
        public string category = "building";
        public float x;
        public float z;
        public float padRadius = 6f;
        public bool faceNearestRoad = true;
        public bool useYawOverride;
        public float yawOverride;
        public float scale = 1f;
        public string clusterProfile = "village_house";
    }

    /// <summary>Mask-driven scatter layer configuration for trees, rocks, and foliage.</summary>
    [Serializable]
    public class PcgScatterZoneSpec
    {
        public string id;
        public string biome = "any";
        public string category = "tree";
        public string requiredTag;
        public float density = 0.65f;
        public float minSpacing = 4.5f;
        public float maxSlope = 28f;
        public float minRoadDist = 3.0f;
        public float minRiverDist = 3.5f;
        public string clusterProfile;
    }

    /// <summary>Structured ScenePlan blueprint produced by AI Planner or authored JSON and consumed by Hierarchical PCG.</summary>
    [Serializable]
    public class PcgScenePlan
    {
        public const string SamplePlanPath = "Assets/Valley/Pcg/Plans/sample_mist_ruins_village.json";

        public string planName = "SampleMistRuinsVillage";
        public int seed = 202611;
        public float mapSize = 160f;
        public float maxHeight = 28f;
        public float baseHeight = 5.0f;

        public List<PcgTerraceSpec> terraces = new List<PcgTerraceSpec>();
        public List<PcgRiverSpec> rivers = new List<PcgRiverSpec>();
        public List<PcgPathSpec> paths = new List<PcgPathSpec>();
        public List<PcgPlacementSpec> landmarks = new List<PcgPlacementSpec>();
        public List<PcgPlacementSpec> buildings = new List<PcgPlacementSpec>();
        public List<PcgScatterZoneSpec> scatterZones = new List<PcgScatterZoneSpec>();

        public static PcgScenePlan LoadOrCreateSample(string assetPath = SamplePlanPath)
        {
            string full = Path.GetFullPath(assetPath);
            if (File.Exists(full))
            {
                string raw = File.ReadAllText(full);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var loaded = JsonUtility.FromJson<PcgScenePlan>(raw);
                    if (loaded != null && loaded.terraces != null && loaded.terraces.Count > 0)
                        return loaded;
                }
            }

            var plan = CreateSampleMistRuinsVillagePlan();
            plan.Save(assetPath);
            AssetDatabase.Refresh();
            return plan;
        }

        public void Save(string assetPath = SamplePlanPath)
        {
            string full = Path.GetFullPath(assetPath);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(full, JsonUtility.ToJson(this, true));
        }

        /// <summary>Builds a 160x160m 3-tier HD-2D terraced valley plan with monotonic river, village plateau,
        /// upper ruins terrace, main/secret paths, landmarks, houses, and scatter zones.</summary>
        public static PcgScenePlan CreateSampleMistRuinsVillagePlan()
        {
            return new PcgScenePlan
            {
                planName = "SampleMistRuinsVillage",
                seed = 202611,
                mapSize = 160f,
                maxHeight = 28f,
                baseHeight = 5.2f,
                terraces = new List<PcgTerraceSpec>
                {
                    new PcgTerraceSpec
                    {
                        id = "east_meadow",
                        biome = "meadow",
                        centerX = 44f,
                        centerZ = -6f,
                        radiusX = 24f,
                        radiusZ = 44f,
                        rotationDeg = 0f,
                        elevation = 5.0f,
                        blendWidth = 7f,
                    },
                    new PcgTerraceSpec
                    {
                        id = "south_entry",
                        biome = "meadow",
                        centerX = -4f,
                        centerZ = -52f,
                        radiusX = 18f,
                        radiusZ = 15f,
                        rotationDeg = 0f,
                        elevation = 6.2f,
                        blendWidth = 6f,
                    },
                    new PcgTerraceSpec
                    {
                        id = "village_plateau",
                        biome = "village",
                        centerX = -10f,
                        centerZ = -8f,
                        radiusX = 28f,
                        radiusZ = 28f,
                        rotationDeg = 5f,
                        elevation = 8.4f,
                        blendWidth = 6.5f,
                    },
                    new PcgTerraceSpec
                    {
                        id = "ruins_upper_terrace",
                        biome = "ruins",
                        centerX = -24f,
                        centerZ = 42f,
                        radiusX = 23f,
                        radiusZ = 18f,
                        rotationDeg = -6f,
                        elevation = 13.2f,
                        blendWidth = 6.5f,
                    },
                    new PcgTerraceSpec
                    {
                        id = "watchtower_ridge",
                        biome = "ruins",
                        centerX = 12f,
                        centerZ = 44f,
                        radiusX = 11f,
                        radiusZ = 11f,
                        rotationDeg = 0f,
                        elevation = 14.0f,
                        blendWidth = 5.5f,
                    },
                },
                rivers = new List<PcgRiverSpec>
                {
                    new PcgRiverSpec
                    {
                        id = "mist_creek",
                        width = 6.5f,
                        depth = 1.6f,
                        startElevation = 5.8f,
                        minDropPerMeter = 0.012f,
                        points = new List<Vec2XZ>
                        {
                            new Vec2XZ(28f, 70f),
                            new Vec2XZ(32f, 44f),
                            new Vec2XZ(26f, 18f),
                            new Vec2XZ(24f, -6f),
                            new Vec2XZ(29f, -34f),
                            new Vec2XZ(34f, -68f),
                        }
                    }
                },
                paths = new List<PcgPathSpec>
                {
                    new PcgPathSpec
                    {
                        id = "main_road",
                        width = 4.2f,
                        isMain = true,
                        maxWalkSlopeDeg = 13f,
                        points = new List<Vec2XZ>
                        {
                            new Vec2XZ(-2f, -62f),
                            new Vec2XZ(-5f, -40f),
                            new Vec2XZ(-9f, -12f),
                            new Vec2XZ(-13f, 16f),
                            new Vec2XZ(-23f, 38f),
                        }
                    },
                    new PcgPathSpec
                    {
                        id = "east_bridge_road",
                        width = 3.6f,
                        isMain = true,
                        maxWalkSlopeDeg = 14f,
                        points = new List<Vec2XZ>
                        {
                            new Vec2XZ(-9f, -12f),
                            new Vec2XZ(8f, -9f),
                            new Vec2XZ(24f, -6f),
                            new Vec2XZ(44f, -6f),
                        }
                    },
                    new PcgPathSpec
                    {
                        id = "hidden_forest_trail",
                        width = 2.6f,
                        isMain = false,
                        maxWalkSlopeDeg = 15f,
                        points = new List<Vec2XZ>
                        {
                            new Vec2XZ(-9f, -12f),
                            new Vec2XZ(-34f, 0f),
                            new Vec2XZ(-42f, 22f),
                            new Vec2XZ(-23f, 38f),
                        }
                    },
                },
                landmarks = new List<PcgPlacementSpec>
                {
                    new PcgPlacementSpec
                    {
                        id = "lm_entry_marker",
                        prefabKeyword = "古道入口标石",
                        category = "landmark",
                        x = 3f,
                        z = -56f,
                        padRadius = 3.5f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "roadside",
                    },
                    new PcgPlacementSpec
                    {
                        id = "lm_plaza_fountain",
                        prefabKeyword = "公共魔法水泉",
                        category = "landmark",
                        x = -9f,
                        z = -12f,
                        padRadius = 6.5f,
                        faceNearestRoad = false,
                        useYawOverride = true,
                        yawOverride = 180f,
                        scale = 1f,
                        clusterProfile = "market_plaza",
                    },
                    new PcgPlacementSpec
                    {
                        id = "lm_ruins_arch",
                        prefabKeyword = "风化古拱门",
                        category = "landmark",
                        x = -23f,
                        z = 31f,
                        padRadius = 4.5f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "ruins_landmark",
                    },
                    new PcgPlacementSpec
                    {
                        id = "lm_ruins_shrine",
                        prefabKeyword = "古代石神龛",
                        category = "landmark",
                        x = -24f,
                        z = 47f,
                        padRadius = 5.5f,
                        faceNearestRoad = true,
                        scale = 1.05f,
                        clusterProfile = "ruins_landmark",
                    },
                    new PcgPlacementSpec
                    {
                        id = "lm_watchtower",
                        prefabKeyword = "村庄瞭望塔",
                        category = "landmark",
                        x = 12f,
                        z = 44f,
                        padRadius = 6.0f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "ruins_landmark",
                    },
                },
                buildings = new List<PcgPlacementSpec>
                {
                    new PcgPlacementSpec
                    {
                        id = "bld_thatch_cottage",
                        prefabKeyword = "木梁茅草小屋",
                        category = "building",
                        x = -24f,
                        z = -24f,
                        padRadius = 6.5f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "village_house",
                    },
                    new PcgPlacementSpec
                    {
                        id = "bld_bakery",
                        prefabKeyword = "乡村面包房",
                        category = "building",
                        x = -25f,
                        z = -4f,
                        padRadius = 6.5f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "village_house",
                    },
                    new PcgPlacementSpec
                    {
                        id = "bld_apothecary",
                        prefabKeyword = "药剂师小屋",
                        category = "building",
                        x = 4f,
                        z = -23f,
                        padRadius = 6.5f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "village_house",
                    },
                    new PcgPlacementSpec
                    {
                        id = "bld_inn",
                        prefabKeyword = "旅舍",
                        category = "building",
                        x = 7f,
                        z = 6f,
                        padRadius = 7.5f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "village_house",
                    },
                    new PcgPlacementSpec
                    {
                        id = "bld_chapel",
                        prefabKeyword = "石砌礼拜堂",
                        category = "building",
                        x = -36f,
                        z = 44f,
                        padRadius = 7.0f,
                        faceNearestRoad = true,
                        scale = 1f,
                        clusterProfile = "ruins_landmark",
                    },
                },
                scatterZones = new List<PcgScatterZoneSpec>
                {
                    new PcgScatterZoneSpec
                    {
                        id = "forest_trees",
                        biome = "any",
                        category = "tree",
                        requiredTag = "lush_tree",
                        density = 0.94f,
                        minSpacing = 4.2f,
                        maxSlope = 28f,
                        minRoadDist = 3.4f,
                        minRiverDist = 3.8f,
                        clusterProfile = "tree_grove",
                    },
                    new PcgScatterZoneSpec
                    {
                        id = "forest_rocks",
                        biome = "any",
                        category = "rock",
                        density = 0.62f,
                        minSpacing = 4.5f,
                        maxSlope = 36f,
                        minRoadDist = 3.2f,
                        minRiverDist = 2.2f,
                        clusterProfile = string.Empty,
                    },
                    new PcgScatterZoneSpec
                    {
                        id = "meadow_foliage",
                        biome = "any",
                        category = "foliage",
                        density = 0.88f,
                        minSpacing = 1.7f,
                        maxSlope = 32f,
                        minRoadDist = 2.4f,
                        minRiverDist = 2.2f,
                        clusterProfile = string.Empty,
                    },
                }
            };
        }
    }
}
