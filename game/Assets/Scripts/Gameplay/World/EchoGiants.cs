using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Scale references: a handful of ancient trees, ~3.5x the size of the ordinary ones, on the village outskirts. Next to them the
    /// houses and people read at their true size instead of as a model. `-nogiants` disables it.</summary>
    public static class EchoGiants
    {
        /// <summary>A giant inside the camera path covers half the frame with its unlit crown (§409): everything below stands
        /// `Clear` metres away from every shot spot / the player spawn, and never within `PathZ` metres on the camera (-z) side of one.</summary>
        const float Clear = 26f, PathZ = 30f;
        /// <summary>EchoShots spots, in the order the shots walk them, plus the player spawn (scene: 1.5, -7).</summary>
        static readonly Vector2[] Spots =
        {
            new Vector2(1, -7), new Vector2(-16, 0), new Vector2(-2, 14),
            new Vector2(-38, -36), new Vector2(-44, -18), new Vector2(12, -5),
            new Vector2(44, -14), new Vector2(10, -40), new Vector2(-6, 40),
            new Vector2(-10, 77), new Vector2(-30, 50), new Vector2(-2, -38), new Vector2(-2, -26),
            new Vector2(1.5f, -7),
        };
        /// <summary>Final positions: all on the far side (north / east) of the spots that can see them, clear of every camera.
        /// Only (31,30) survived the check; (-34,26) (-50,-8) (48,-24) (6,54) (-24,-52) stood next to a spot or right in its path.</summary>
        static readonly Vector2[] Placed =
        {
            new Vector2(-52, 22), new Vector2(31, 30), new Vector2(62, 8),
            new Vector2(24, 52), new Vector2(56, 40), new Vector2(-56, 62),
        };

        /// <summary>Distance from the nearest spot; camSide = it also sits in that spot's camera path.</summary>
        static float Clearance(Vector2 p, out bool camSide)
        {
            camSide = false; float best = 999f;
            foreach (var s in Spots)
            {
                float d = Vector2.Distance(p, s); if (d < best) best = d;
                if (d < PathZ && p.y < s.y) camSide = true;
            }
            return best;
        }

        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || GameObject.Find("GiantTrees")) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nogiants") >= 0) return;
            new GameObject("Giants").AddComponent<Runner>();
        }

        public static void BuildNow(Transform parentRoot = null)
        {
            var t = Object.FindFirstObjectByType<Terrain>(); if (!t) return;
            Transform src = null; float best = 0;
            foreach (var tr in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (tr.name.IndexOf("tree_", System.StringComparison.OrdinalIgnoreCase) < 0 && !tr.name.Contains("树")) continue;
                var r = tr.GetComponentInChildren<Renderer>(); if (!r || tr.parent == null) continue;
                float h = r.bounds.size.y; if (h > best && h < 14f) { best = h; src = tr; }
            }
            if (!src) { Debug.Log("[GIANTS] no tree"); return; }
            var root = new GameObject("GiantTrees").transform;
            if (parentRoot) root.SetParent(parentRoot, false);
            int n = 0; var log = new System.Text.StringBuilder();
            foreach (var p in Placed)
            {
                float clear = Clearance(p, out bool camSide);
                if (camSide || clear < Clear) { Debug.LogWarning($"[GIANTS] skip ({p.x},{p.y}) clear={clear:F1} camSide={camSide}"); continue; }
                var c = Object.Instantiate(src.gameObject, root); c.name = "GiantTree";
                c.transform.localScale = src.lossyScale * 3.5f; c.transform.rotation = Quaternion.Euler(0, n * 71f, 0);
                c.transform.position = new Vector3(p.x, t.SampleHeight(new Vector3(p.x, 0, p.y)) + t.transform.position.y - 0.3f, p.y); n++;
                log.Append($" ({p.x},{p.y})c{clear:F0}");
            }
            Debug.Log($"[GIANTS] {n} from {src.name} h={best:F1}:{log}");
        }

        class Runner : MonoBehaviour
        {
            IEnumerator Start()
            {
                yield return new WaitForSeconds(1.8f);   // after relief
                BuildNow();
                Destroy(gameObject);
            }
        }
    }
}
