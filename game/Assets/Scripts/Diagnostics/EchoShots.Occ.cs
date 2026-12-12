using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>O3 occlusion framing (task-ui-occlusion.md, module O): parks the player right behind the three nearest
    /// trees — trunk between camera and player, ~2 m behind it — once with the canopy cutout + the character silhouette on
    /// (`occ_on_00..02.png`) and once with both off (`occ_off_00..02.png`), so the two sets compare side by side.
    /// `Echo.exe -shots &lt;dir&gt; -occtest`; quits when done, also on a missing player / camera / tree.</summary>
    public partial class EchoShots
    {
        IEnumerator OcclusionTest(string dir, EchoPlayer player, EchoCamera cam)
        {
            if (!player) { Debug.LogError("[OCC] no enabled EchoPlayer in the scene: cannot frame the occlusion shots"); Application.Quit(); yield break; }
            if (!cam) { Debug.LogError("[OCC] no EchoCamera on the main camera: cannot frame the occlusion shots"); Application.Quit(); yield break; }
            var trees = NearestTrees(player.transform.position, 3);
            if (trees.Count < 3) { Debug.LogError($"[OCC] need 3 distinct tree objects for the framing shots, found {trees.Count}"); Application.Quit(); yield break; }

            cam.follow = 100f;   // snap the camera to the player instead of gliding there
            bool cutDebug = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-cutdebug") >= 0;
            EchoCanopyCutout.SetCutDebugEnabled(cutDebug);
            var sprite = player.GetComponentInChildren<SpriteRenderer>();
            Debug.Log($"[OCC] player shader={(sprite && sprite.sharedMaterial && sprite.sharedMaterial.shader ? sprite.sharedMaterial.shader.name : "missing")}; cutdebug={cutDebug}");
            var spots = new List<Vector3>();
            foreach (var tree in trees)
            {
                var spot = Behind(tree.position, player.transform.position, cam);
                spots.Add(spot);
                Debug.Log($"[OCC] tree '{tree.name}' ({tree.position.x:F1}, {tree.position.y:F1}, {tree.position.z:F1}) -> player at ({spot.x:F1}, {spot.y:F1}, {spot.z:F1})");
            }
            for (int k = 0; k < spots.Count; k++)
            {
                if (cutDebug)
                {
                    EchoCanopyCutout.SetCutoutEnabled(true);
                    EchoCanopyCutout.SetSilhouetteEnabled(true);
                    yield return Shot(player, cam, dir, $"occ_debug_{k:00}", spots[k], 1.45f);
                    LogOcclusionState($"debug_{k:00}", player);
                    continue;
                }

                EchoCanopyCutout.SetCutoutEnabled(true); EchoCanopyCutout.SetSilhouetteEnabled(true);
                yield return Shot(player, cam, dir, $"occ_on_{k:00}", spots[k], 1.45f);
                LogOcclusionState($"on_{k:00}", player);
                EchoCanopyCutout.SetCutoutEnabled(false); EchoCanopyCutout.SetSilhouetteEnabled(false);
                yield return Shot(player, cam, dir, $"occ_off_{k:00}", spots[k], 1.45f);
                LogOcclusionState($"off_{k:00}", player);
            }
            EchoCanopyCutout.SetCutDebugEnabled(false);
            EchoCanopyCutout.SetCutoutEnabled(true); EchoCanopyCutout.SetSilhouetteEnabled(true);
            Debug.Log($"[OCC] done: {spots.Count} positions, {(cutDebug ? spots.Count : spots.Count * 2)} shots in {dir}");
            Application.Quit();
        }

        void LogOcclusionState(string label, EchoPlayer player)
        {
            Vector4 cutPos = Shader.GetGlobalVector("_EchoCutPos");
            float globalStrength = Shader.GetGlobalFloat("_EchoCutStrength");
            float radius = Shader.GetGlobalFloat("_EchoCutRadius");
            float soft = Shader.GetGlobalFloat("_EchoCutSoft");
            float bias = Shader.GetGlobalFloat("_EchoCutDepthBias");
            var sprite = player ? player.GetComponentInChildren<SpriteRenderer>() : null;
            string shader = sprite && sprite.sharedMaterial && sprite.sharedMaterial.shader ? sprite.sharedMaterial.shader.name : "missing";
            Debug.Log($"[OCC] {label}: strength={globalStrength:F3}/{EchoCanopyCutout.CurrentStrength:F3} cutPos=({cutPos.x:F2},{cutPos.y:F2},{cutPos.z:F2}) radius={radius:F3} soft={soft:F3} depthBias={bias:F2} rayHits={EchoCanopyCutout.LastRayHitCount} rayBlocked={EchoCanopyCutout.LastRayBlocked} silhouette={Shader.GetGlobalFloat("_EchoSilhouetteEnabled"):F0} shader={shader}");
        }

        /// <summary>~2 m behind the trunk, on the far side from the camera, so the tree sits between the two.</summary>
        static Vector3 Behind(Vector3 tree, Vector3 player, EchoCamera cam)
        {
            // the camera sits at player + offset, so the horizontal -offset points "camera -> player"
            var dir = new Vector3(-cam.offset.x, 0f, -cam.offset.z);
            if (dir.sqrMagnitude < 0.0001f)
            {
                var eye = cam.transform.position;
                dir = new Vector3(player.x - eye.x, 0f, player.z - eye.z);
                if (dir.sqrMagnitude < 0.0001f) dir = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z);
                if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
            }
            dir.y = 0f; dir.Normalize();
            var spot = tree + dir * 2f;
            spot.y = EchoTerrain.Height(spot.x, spot.z);
            return spot;
        }

        /// <summary>The nearest `max` distinct trees, by distance from `from`. Deduped by trunk transform, since the crown
        /// and the trunk of one tree are separate objects.</summary>
        static List<Transform> NearestTrees(Vector3 from, int max)
        {
            var roots = new List<Transform>();
            foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (!TreeNamed(t)) continue;
                var root = TreeRoot(t);
                if (!roots.Contains(root)) roots.Add(root);
            }
            roots.Sort((a, b) => (a.position - from).sqrMagnitude.CompareTo((b.position - from).sqrMagnitude));
            if (roots.Count > max) roots.RemoveRange(max, roots.Count - max);
            return roots;
        }

        /// <summary>Self or an ancestor is named like a tree (contains "tree", case-insensitive) and nothing on the way up
        /// is named like a bush — a bush tucked under a tree must not count as one.</summary>
        static bool TreeNamed(Transform t)
        {
            bool tree = false;
            for (var c = t; c; c = c.parent)
            {
                if (Has(c.name, "bush")) return false;
                if (Has(c.name, "tree")) tree = true;
            }
            return tree;
        }

        /// <summary>The nearest self-or-ancestor that carries the tree's own name: the trunk root for a crown child.</summary>
        static Transform TreeRoot(Transform t)
        {
            for (var c = t; c; c = c.parent) if (Has(c.name, "tree") && !Has(c.name, "bush")) return c;
            return t;
        }

        static bool Has(string value, string token) => value.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
