using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>One contact pass for every ground-standing static model scope. Each complete model is measured by its
    /// real mesh base; bridges, watercraft, water, hanging parts and other intentionally elevated pieces stay untouched.</summary>
    public class EchoGroundProps : MonoBehaviour
    {
        static readonly string[] ValleyGroups =
        {
            "01_雾灯村", "02_风车农田", "03_河畔草甸", "04_南部溪谷",
            "05_鸣苔林地", "06_旧观测塔", "07_北部崖壁", "08_北部雪山", "河岸", "林木"
        };

        static readonly string[] GeneratedGroups =
        {
            "GiantTrees", "GuideLamps", "TownKitDressing", "EchoGlade_Camp",
            "OT2_ScenicRocks", "ForestRuins", "TownStage", "JourneyDressing"
        };

        struct Move
        {
            public string path;
            public float drop;
        }

        public static string LastReport { get; private set; } = "No grounding pass has run.";

        public static void Install()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            ApplyNow();
        }

        public static int ApplyNow()
        {
            var processed = new HashSet<int>();
            var moves = new List<Move>();

            void GroundOne(Transform item)
            {
                if (!item || !processed.Add(item.GetInstanceID()) || ShouldSkip(item.name)) return;
                float drop = EchoGrounding.GroundIfFloating(item);
                if (drop <= 0f) return;
                moves.Add(new Move { path = HierarchyPath(item), drop = drop });
            }

            void GroundChildren(Transform group)
            {
                if (!group) return;
                foreach (Transform item in group) GroundOne(item);
            }

            var valley = GameObject.Find("Valley");
            if (valley)
                foreach (string name in ValleyGroups)
                    GroundChildren(valley.transform.Find(name));

            GroundOne(FindTransform("House_Home"));
            GroundChildren(FindTransform("EasternQuarter-pieces"));
            foreach (string name in GeneratedGroups) GroundChildren(FindTransform(name));

            var world = GameObject.Find("[World_Generated]");
            if (world)
                foreach (Transform item in world.transform)
                    if (item.name.StartsWith("EchoSite_")) GroundOne(item);

            if (moves.Count > 0) Physics.SyncTransforms();
            moves.Sort((a, b) => b.drop.CompareTo(a.drop));
            var report = new StringBuilder();
            report.Append($"[GROUNDING] lowered {moves.Count} floating models; all other measured bases were already at/below ground.");
            for (int i = 0; i < moves.Count && i < 20; i++)
                report.Append($"\n  -{moves[i].drop:F3} m  {moves[i].path}");
            if (moves.Count > 20) report.Append($"\n  ... {moves.Count - 20} more");
            LastReport = report.ToString();
            if (moves.Count > 0) Debug.Log(LastReport);
            return moves.Count;
        }

        static Transform FindTransform(string name)
        {
            var go = GameObject.Find(name);
            return go ? go.transform : null;
        }

        static bool Contains(string name, string part)
        {
            return name.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool ShouldSkip(string n)
        {
            return Contains(n, "obs_tower") || // EchoLandmark owns this complete landmark's authored terrain contact
                   Contains(n, "低拱石桥") || Contains(n, "木桥") || Contains(n, "水车") ||
                   Contains(n, "小木船") || Contains(n, "芦苇") || Contains(n, "木码头") ||
                   Contains(n, "East_court") || Contains(n, "East_path") ||
                   Contains(n, "water") || Contains(n, "river") || Contains(n, "水面") ||
                   Contains(n, "悬浮") || Contains(n, "rock_face") || Contains(n, "Terraces") ||
                   Contains(n, "chimney") || Contains(n, "awning") || Contains(n, "porch_lintel") ||
                   Contains(n, "window") || Contains(n, "House details") || Contains(n, "garland") ||
                   Contains(n, "banner") || Contains(n, "flag") || Contains(n, "glow") ||
                   Contains(n, "rune") || Contains(n, "hidden_cache") ||
                   Contains(n, "wheel_rut") || Contains(n, "gravel_patch");
        }

        static string HierarchyPath(Transform item)
        {
            var parts = new List<string>();
            for (var tr = item; tr; tr = tr.parent) parts.Add(tr.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
