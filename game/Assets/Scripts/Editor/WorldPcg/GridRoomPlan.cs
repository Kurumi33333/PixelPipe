using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    [Serializable]
    public class GridRoomStructureSpec
    {
        public string id;
        public string prefabKeyword;
        public int gx;
        public int gz;
        public int gridW = 3;
        public int gridD = 3;
        public float yawDeg; // Strictly 0, 90, 180, or 270; doors face south (-Z)
        public float scale = 1f;
        public string role = "mid_house"; // hero_home, fg_roof, upper_house, bridge, gate, landmark
        public bool addDoorLight;
    }

    [Serializable]
    public class GridRoomPropSpec
    {
        public string id;
        public string prefabKeyword;
        public float gx;
        public float gz;
        public float yawDeg;
        public float scale = 1f;
        public string layer = "mid_prop"; // fg_frame, mid_prop, bg_forest, horizon
        public bool addWarmLight;
        public bool addEchoLight;
    }

    [Serializable]
    public class GridOverheadLineSpec
    {
        public float ax;
        public float az;
        public float ayOffset = 3.2f;
        public float bx;
        public float bz;
        public float byOffset = 3.2f;
        public bool hasPennants = true;
    }

    [Serializable]
    public class GridRoomPortalSpec
    {
        public string id;
        public string targetRoom;
        public int gx;
        public int gz;
        public int widthCells = 2;
        public string direction = "East";
    }

    /// <summary>2m-grid Box-Garden Diorama Room blueprint strictly following the 5 HD-2D composition rules.</summary>
    [Serializable]
    public partial class GridRoomPlan
    {
        public const float CellSize = 2.0f;
        public const float TierHeight = 1.25f;
        public const string Room01PlanPath = "Assets/Valley/Pcg/Rooms/room01_home_homestead.json";

        public string roomId = "Room01_HomeHomestead";
        public string lightingPreset = "Village";
        public string displayName = "近郊家院与林边官道";
        public int width = 26;
        public int depth = 18;
        public int seed = 20261127;

        // Row 0 = south foreground (-Z), Row depth-1 = north back (+Z)
        public List<string> levelRows = new List<string>();
        public List<string> surfaceRows = new List<string>();

        public List<GridRoomStructureSpec> structures = new List<GridRoomStructureSpec>();
        public List<GridRoomPropSpec> props = new List<GridRoomPropSpec>();
        public List<GridOverheadLineSpec> overheadLines = new List<GridOverheadLineSpec>();
        public List<GridRoomPortalSpec> portals = new List<GridRoomPortalSpec>();

        public int GetLevel(int gx, int gz)
        {
            if (gz < 0 || gz >= levelRows.Count) return 0;
            string row = levelRows[gz];
            if (string.IsNullOrEmpty(row) || gx < 0 || gx >= row.Length) return 0;
            char c = row[gx];
            return (c >= '0' && c <= '9') ? (c - '0') : 0;
        }

        public char GetSurface(int gx, int gz)
        {
            if (gz < 0 || gz >= surfaceRows.Count) return 'G';
            string row = surfaceRows[gz];
            if (string.IsNullOrEmpty(row) || gx < 0 || gx >= row.Length) return 'G';
            return row[gx];
        }

        public Vector3 GridToWorld(float gx, float gz, int levelOverride = -1)
        {
            int igx = Mathf.Clamp(Mathf.FloorToInt(gx), 0, width - 1);
            int igz = Mathf.Clamp(Mathf.FloorToInt(gz), 0, depth - 1);
            int lvl = levelOverride >= 0 ? levelOverride : GetLevel(igx, igz);
            float wx = (gx - width * 0.5f + 0.5f) * CellSize;
            float wz = (gz + 0.5f) * CellSize;
            return new Vector3(wx, lvl * TierHeight, wz);
        }

        public static GridRoomPlan Load(string assetPath)
        {
            var plan = JsonUtility.FromJson<GridRoomPlan>(File.ReadAllText(assetPath));
            if (plan == null) throw new InvalidDataException("Invalid GridRoom plan: " + assetPath);
            plan.RefreshRoutes();
            return plan;
        }

        public static GridRoomPlan LoadOrCreateRoom01(string assetPath = Room01PlanPath)
        {
            if (File.Exists(assetPath))
            {
                var loaded = Load(assetPath);
                if (!loaded.IsHome) throw new InvalidDataException("Wrong room for the Home builder.");
                return loaded;
            }
            if (assetPath != Room01PlanPath) throw new FileNotFoundException(assetPath);
            var plan = CreateRoom01HomeHomesteadPlan();
            plan.Save(assetPath);
            AssetDatabase.Refresh();
            return plan;
        }

        public void Save(string assetPath = null)
        {
            assetPath ??= IsHome ? Room01PlanPath : BakedPath("plan.json");
            if (!IsHome && string.Equals(Path.GetFullPath(assetPath), Path.GetFullPath(Room01PlanPath),
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Reserved Home plan path.");
            string full = Path.GetFullPath(assetPath);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(full, JsonUtility.ToJson(this, true));
        }

        public static GridRoomPlan CreateRoom01HomeHomesteadPlan()
        {
            // 26 columns (0..25), 18 rows (0 = south foreground -> 17 = north forest glade)
            // Forest Homestead & Terraced Clearing matching the reference diorama composition
            var levelRows = new List<string>
            {
                "11100000000000000111111111", // 0: left forest bank, south dirt entry, foreground right mound
                "11100000000000000111111111", // 1
                "11100000000000000011111111", // 2
                "11100000000000000000011111", // 3
                "11100000000000000000000011", // 4
                "11100000000000000000000011", // 5
                "11110000000000000000000011", // 6
                "11110000000000000000111111", // 7: right stone steps at gx=18..19 climb 0 -> 1
                "11111000000000000111111111", // 8
                "11111100001111111111111111", // 9: center retaining shelf gx=10..25 Level 1
                "11111111111111111111112222", // 10: upper-right Level 2 oak ridge begins
                "11111111111111111112222222", // 11
                "22222211111111111122222222", // 12: NW pine ridge + upper-right oak ridge frame center glade
                "22222221111111111222222222", // 13
                "22222222111111111222222222", // 14
                "22222222111111111222222222", // 15
                "22222222111111111222222222", // 16
                "22222222111111111222222222", // 17
            };

            // Surface codes: G=Grass, D=Winding Dirt Path, C=Rustic Brick Patio, S=Stone Steps
            var surfaceRows = new List<string>
            {
                "GGGGGGGDDGGGGGGGGGGGGGGGGG", // 0
                "GGGGGGGDDGGGGGGGGGGGGGGGGG", // 1
                "GGGGGGGGDDGGGGGGGGGGGGGGGG", // 2
                "GGGGGGGGDDGGGGGGGGGGGGGGGG", // 3
                "GGGGGGCCDDDDDDDDDDDGGGGGGG", // 4
                "GGGGGCCCCDDDDDDDDDDDGGGGGG", // 5
                "GGGGGCCCGGGGGDDDDDDDDGGGGG", // 6
                "GGGGGGGGGGGGGGGGGGSSGGGGGG", // 7
                "GGGGGGGGGGGGGGGGGDDDGGGGGG", // 8
                "GGGGGGGGGGGGGGGDDDDGGGGGGG", // 9
                "GGGGGGGGGGGGGDDDDGGGGGGGGG", // 10
                "GGGGGGGGGGGGDDDGGGGGGGGGGG", // 11
                "GGGGGGGGGGGDDDGGGGGGGGGGGG", // 12
                "GGGGGGGGGGGDDGGGGGGGGGGGGG", // 13
                "GGGGGGGGGGGDDGGGGGGGGGGGGG", // 14
                "GGGGGGGGGGGDDGGGGGGGGGGGGG", // 15
                "GGGGGGGGGGGDDGGGGGGGGGGGGG", // 16
                "GGGGGGGGGGGDDGGGGGGGGGGGGG", // 17
            };

            var plan = new GridRoomPlan
            {
                roomId = "Room01_HomeHomestead",
                displayName = "林间茅屋与阶梯草坡",
                width = 26,
                depth = 18,
                seed = 20261205,
                levelRows = levelRows,
                surfaceRows = surfaceRows,
                structures = new List<GridRoomStructureSpec>
                {
                    new GridRoomStructureSpec
                    {
                        id = "hero_home",
                        prefabKeyword = "01_木梁茅草小屋",
                        gx = 5, gz = 6, gridW = 3, gridD = 2,
                        yawDeg = 180f, scale = 1.44f, role = "hero_home", addDoorLight = true
                    },
                },
                props = new List<GridRoomPropSpec>
                {
                    // Homestead yard & garden props
                    new GridRoomPropSpec { id = "well_home",     prefabKeyword = "Prop_Well",     gx = 3.5f,  gz = 4.6f, yawDeg = 20f,  scale = 0.92f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "woodpile_home", prefabKeyword = "Prop_Woodpile", gx = 4.5f,  gz = 5.0f, yawDeg = 12f,  scale = 0.95f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "barrel_left",   prefabKeyword = "Prop_Barrel",   gx = 4.1f,  gz = 4.7f, yawDeg = 0f,   scale = 0.92f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "barrel_door",   prefabKeyword = "Prop_Barrel",   gx = 7.6f,  gz = 5.2f, yawDeg = 42f,  scale = 0.90f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fence_s1",      prefabKeyword = "Prop_Fence",    gx = 8.9f,  gz = 6.2f, yawDeg = 0f,   scale = 0.85f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fence_s2",      prefabKeyword = "Prop_Fence",    gx = 9.6f,  gz = 6.2f, yawDeg = 0f,   scale = 0.85f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fence_s3",      prefabKeyword = "Prop_Fence",    gx = 10.3f, gz = 6.2f, yawDeg = 0f,   scale = 0.85f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fence_e1",      prefabKeyword = "Prop_Fence",    gx = 10.7f, gz = 6.6f, yawDeg = 90f,  scale = 0.85f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fence_n1",      prefabKeyword = "Prop_Fence",    gx = 9.9f,  gz = 7.0f, yawDeg = 180f, scale = 0.85f, layer = "mid_prop" },

                    // Mossy boulders anchoring foreground mound, stair shoulders, and terrace feet
                    new GridRoomPropSpec { id = "fg_mound_moss_a", prefabKeyword = "rock_moss_set_01", gx = 18.2f, gz = 2.6f,  yawDeg = 35f,  scale = 0.44f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fg_mound_moss_b", prefabKeyword = "rock_moss_set_02", gx = 19.2f, gz = 2.9f,  yawDeg = 140f, scale = 0.40f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "fg_mound_stone",  prefabKeyword = "stone_01",         gx = 17.5f, gz = 2.0f,  yawDeg = 80f,  scale = 0.90f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "step_left_moss",  prefabKeyword = "rock_moss_set_01", gx = 16.9f, gz = 6.8f,  yawDeg = 210f, scale = 0.36f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "step_right_rock", prefabKeyword = "rock_09",          gx = 20.6f, gz = 7.1f,  yawDeg = 55f,  scale = 0.48f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "step_right_moss", prefabKeyword = "rock_moss_set_02", gx = 21.3f, gz = 6.4f,  yawDeg = 310f, scale = 0.38f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "shelf_foot_a",    prefabKeyword = "rock_moss_set_02", gx = 11.8f, gz = 7.8f,  yawDeg = 125f, scale = 0.38f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "shelf_foot_b",    prefabKeyword = "rock_07",          gx = 14.6f, gz = 8.0f,  yawDeg = 270f, scale = 0.78f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "oak_terrace_a",   prefabKeyword = "rock_moss_set_01", gx = 16.4f, gz = 12.1f, yawDeg = 45f,  scale = 0.42f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "oak_terrace_b",   prefabKeyword = "rock_moss_set_02", gx = 22.4f, gz = 11.2f, yawDeg = 175f, scale = 0.44f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "oak_terrace_c",   prefabKeyword = "rock_09",          gx = 23.3f, gz = 10.1f, yawDeg = 95f,  scale = 0.45f, layer = "mid_prop" },
                    new GridRoomPropSpec { id = "well_stone",      prefabKeyword = "stone_01",         gx = 3.9f,  gz = 4.1f,  yawDeg = 160f, scale = 0.85f, layer = "mid_prop" },
                },
                overheadLines = new List<GridOverheadLineSpec>(),
                portals = new List<GridRoomPortalSpec>
                {
                    new GridRoomPortalSpec { id = "Portal_South_ForestPath", targetRoom = "Room00_CityOutskirts", gx = 7, gz = 0, widthCells = 2, direction = "South" },
                    new GridRoomPortalSpec { id = "Portal_North_ForestGlade", targetRoom = "Room04_ForestObservatory", gx = 11, gz = 16, widthCells = 2, direction = "North" },
                }
            };

            return plan;
        }
    }
}
