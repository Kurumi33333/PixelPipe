using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor
{
    /// <summary>Authored medium-scale places for the village -> bridge -> river -> observatory vertical slice.
    /// Existing props are consolidated into readable purposes; small additions reuse the Valley kit and remain baked.</summary>
    public static class EchoJourneyDressing
    {
        const string RootName = "JourneyDressing";
        const float KitScale = 1.3f;
        static Transform root;
        static readonly List<GameObject> placed = new List<GameObject>();

        [MenuItem("Echo/Legacy/World/Optimize Village to Observatory Slice")]
        public static void OptimizeOpenScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            EchoTerrain.RefreshActiveTerrain();
            var oldGiant = GameObject.Find("LandmarkTower");
            if (oldGiant) Object.DestroyImmediate(oldGiant);
            var world = GameObject.Find("[World_Generated]");
            BakeInEditor(world ? world.transform : null);
            EchoLandmark.PlaceObservatoryNow();
            EchoGroundProps.ApplyNow();
            Physics.SyncTransforms();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        public static void BakeInEditor(Transform worldGenRoot)
        {
            EchoTerrain.RefreshActiveTerrain();
            placed.Clear();
            var old = (worldGenRoot ? worldGenRoot : null)?.Find(RootName);
            if (old) Object.DestroyImmediate(old.gameObject);
            root = new GameObject(RootName).transform;
            if (worldGenRoot) root.SetParent(worldGenRoot, false);
            else SceneManager.MoveGameObjectToScene(root.gameObject, SceneManager.GetActiveScene());

            VillageRooms();
            RiverDestinations();
            ObservatoryApproach();
            foreach (var go in placed) if (go) EchoGrounding.GroundIfFloating(go.transform);
            Debug.Log($"[JOURNEY] Baked {placed.Count} authored props: market/rest rooms, bridge/dock/mill destinations, observatory approach and research camp.");
        }

        static void VillageRooms()
        {
            var village = GameObject.Find("Valley")?.transform.Find("01_雾灯村");
            // Two stalls become one south market rather than unrelated dots on a large cobble field.
            MoveChildren(village, "10_乡村集市场摊", new[]
            {
                new Placement(-8.2f, -9.8f, -8f),
                new Placement(8.6f, -9.8f, 8f),
            });
            MoveChildren(village, "19_木制长椅", new[]
            {
                new Placement(-10.5f, 5.4f, 90f),
                new Placement(10.5f, 5.4f, -90f),
            });
            MoveChildren(village, "18_空白木路牌", new[] { new Placement(13f, -4.5f, -70f) });
            MoveChildren(village, "19_告示牌_a", new[] { new Placement(12.8f, 1.0f, -90f) });

            // Market backs and side storage define a room while the centre and all four road exits stay open.
            Place("道具/23a_石矮墙段", -9.5f, -13.0f, 0f, "Market_Wall_W", true);
            Place("道具/23b_石矮墙段", 9.8f, -13.0f, 0f, "Market_Wall_E", true);
            Place("道具/17_木板条箱叠", -12.0f, -10.0f, 12f, "Market_Crates", true);
            Place("村庄/13_铁箍木桶", -11.8f, -12.0f, 0f, "Market_Barrel", true);
            Place("道具/13_麻袋堆", 11.8f, -11.8f, -20f, "Market_Sacks", true);
            Place("道具/14_陶罐_a", 11.8f, -8.2f, 0f, "Market_Pots", false);
            Place("村庄/12_木制手推车", -14.0f, -13.0f, 65f, "Market_Cart", true);

            // East notice/rest corner: seating faces a shared table, with the board beside the bridge road.
            Place("道具/18_圆木桌椅", 12.7f, 6.8f, 10f, "Rest_Table", true);
            Place("村庄/19_木制长椅", 10.3f, 9.0f, 180f, "Rest_Bench", true);
            Place("道具/14_陶罐_b", 14.5f, 4.0f, 0f, "Rest_Pot", false);
            Place("村庄/18_空白木路牌", -6.5f, 12.0f, 160f, "NorthRoad_Sign", true);
        }

        static void RiverDestinations()
        {
            // Bridge landings are thresholds, not just the end of a painted strip.
            Place("村庄/17_暖光街道灯柱", 26.0f, -0.8f, 150f, "Bridge_WestLamp", true);
            Place("村庄/17_暖光街道灯柱", 42.0f, -1.0f, 210f, "Bridge_EastLamp", true);
            Place("地标/04_古道入口标石", 47.0f, -1.0f, 225f, "Bridge_Waystone", true, 0.85f);

            // Existing dock and boat gain a bank-side fishing/rest cluster, reachable as a short south spur.
            Place("村庄/19_木制长椅", 25.5f, -32.0f, 90f, "Dock_Bench", true);
            Place("道具/18_圆木桌椅", 24.5f, -34.5f, 90f, "Dock_Table", true);
            Place("道具/17_木板条箱叠", 25.0f, -39.0f, 15f, "Dock_Crates", true);
            Place("村庄/13_铁箍木桶", 24.0f, -40.5f, 0f, "Dock_Barrel", true);
            Place("村庄/18_空白木路牌", 25.0f, -29.5f, 160f, "Dock_Sign", true);

            // A compact mill yard explains the waterwheel as a workplace rather than a decorative object.
            Place("村庄/12_木制手推车", 50.0f, 18.0f, 100f, "Mill_Cart", true);
            Place("道具/13_麻袋堆", 50.0f, 22.0f, 20f, "Mill_Sacks", true);
            Place("村庄/13_铁箍木桶", 53.0f, 24.0f, 0f, "Mill_Barrel", true);
            Place("道具/22_木篱笆段_a", 55.0f, 18.0f, 90f, "Mill_Fence", true);
        }

        static void ObservatoryApproach()
        {
            // A side ruin hints at the destination without putting a sight-blocking arch across the walking camera.
            Place("村庄/22_风化古拱门", -1.0f, 123.0f, 28f, "Observatory_ApproachArch", false, 0.85f);
            Place("地标/04_古道入口标石", -13.0f, 108.0f, 180f, "Observatory_TrailMarker", true, 0.9f);
            Place("室内/22_工作台", -3.5f, 137.0f, -70f, "Observatory_FieldDesk", true);
            Place("道具/19_告示牌_b", -2.0f, 140.0f, -70f, "Observatory_Notes", true);
            Place("道具/17_木板条箱叠", -5.5f, 134.5f, 15f, "Observatory_Crates", true);
            Place("村庄/19_木制长椅", -9.0f, 131.0f, 25f, "Observatory_Bench", true);
            Place("道具/23c_石矮墙段", -8.0f, 142.0f, 15f, "Observatory_RuinWall", true);
        }

        readonly struct Placement
        {
            public readonly float x, z, yaw;
            public Placement(float x, float z, float yaw) { this.x = x; this.z = z; this.yaw = yaw; }
        }

        static void MoveChildren(Transform parent, string prefix, Placement[] targets)
        {
            if (!parent) return;
            int index = 0;
            foreach (Transform child in parent)
            {
                if (!child.name.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase) || index >= targets.Length) continue;
                var p = targets[index++];
                child.SetPositionAndRotation(Ground(p.x, p.z), Quaternion.Euler(0f, p.yaw, 0f));
                placed.Add(child.gameObject);
            }
        }

        static Vector3 Ground(float x, float z) => new Vector3(x, EchoTerrain.Height(x, z) - 0.04f, z);

        static GameObject Place(string id, float x, float z, float yaw, string name, bool solid, float scale = KitScale)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Valley/Prefabs/{id}.prefab");
            if (!prefab) { Debug.LogWarning($"[JOURNEY] Missing prefab {id}"); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
            go.name = "EchoJourney_" + name;
            go.transform.SetPositionAndRotation(Ground(x, z), Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;
            go.layer = 8;
            if (solid) AddSolidCollider(go);
            placed.Add(go);
            return go;
        }

        static void AddSolidCollider(GameObject go)
        {
            if (go.GetComponent<Collider>()) return;
            var mf = go.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) return;
            var b = mf.sharedMesh.bounds;
            var box = go.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = new Vector3(b.size.x * 0.86f, b.size.y, b.size.z * 0.86f);
        }
    }
}
