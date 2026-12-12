using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Headless audit of the built Valley: walkability grid (EchoTerrain.CanStep), road splat vs what the player can actually walk,
    /// reachability of every interactable / bridge / landmark from the plaza. Writes diagnostics into repository local/probe/.
    /// Run: Unity -batchmode -nographics -quit -projectPath game -executeMethod EchoDemo.Editor.EchoProbe.Run -logFile local/probe.log</summary>
    public static class EchoProbe
    {
        const int Half = 110, N = Half * 2 + 1;   // 1 m cells, -110..110 (the playable area)


        /// <summary>Walks straight lines through each bridge in 0.05 m steps (the real per-frame stride) and says why a step fails.</summary>
        public static void Bridges()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath); Physics.SyncTransforms();
            var sb = new StringBuilder();
            foreach (var (bp, yaw) in new[] { (new Vector2(19.4f, -3), 0f), (new Vector2(17.6f, -47), 20f), (new Vector2(30.6f, 40), 17f) })
                foreach (var axis in new[] { new Vector2(Mathf.Cos(yaw * Mathf.Deg2Rad), -Mathf.Sin(yaw * Mathf.Deg2Rad)) })
                {
                    sb.AppendLine($"bridge ({bp.x},{bp.y}) axis {"long"}");
                    for (float lane = -0.8f; lane <= 0.8f; lane += 0.8f)
                    {
                        var perp = new Vector2(-axis.y, axis.x); int fails = 0; string first = "";
                        Vector3 prev = default; bool has = false; float maxStep = 0;
                        for (float t = -14; t <= 14; t += 0.05f)
                        {
                            var q = bp + axis * t + perp * lane; var cur = new Vector3(q.x, EchoTerrain.Height(q.x, q.y), q.y);
                            if (has)
                            {
                                maxStep = Mathf.Max(maxStep, Mathf.Abs(cur.y - prev.y));
                                if (!EchoTerrain.CanStep(prev, cur)) { fails++; if (first == "") first = $"t={t:0.00} y {prev.y:0.00}->{cur.y:0.00} water={cur.y < EchoTerrain.WaterY + 0.1f} hit={Why(cur)}"; }
                            }
                            prev = cur; has = true;
                        }
                        sb.AppendLine($"  lane {lane:0.0}: blocked steps {fails}, max dy per 5cm {maxStep:0.00} {first}");
                    }
                }
            File.WriteAllText(EchoShots.OutputPath("probe", "bridges.txt"), sb.ToString()); Debug.Log("[Probe] bridges " + sb);
        }
        static string Why(Vector3 b)
        {
            var cs = Physics.OverlapSphere(new Vector3(b.x, b.y + 1.2f, b.z), 0.6f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
            return cs.Length == 0 ? "-" : cs[0].transform.root.name + "/" + cs[0].name;
        }


        public static void Deck()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath); Physics.SyncTransforms();
            var sb = new StringBuilder();
            foreach (var mc in Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
            {
                var b = mc.bounds; sb.AppendLine($"{mc.name} center ({b.center.x:0.0},{b.center.y:0.0},{b.center.z:0.0}) size ({b.size.x:0.0},{b.size.y:0.0},{b.size.z:0.0}) yaw {mc.transform.eulerAngles.y:0}");
                if (!mc.name.Contains("桥")) continue;
                for (float dz = b.extents.z; dz >= -b.extents.z; dz -= b.extents.z / 4)
                {
                    var row = new StringBuilder($"  z{b.center.z + dz,6:0.0}: ");
                    for (float dx = -b.extents.x; dx <= b.extents.x; dx += b.extents.x / 8)
                    {
                        var hits = Physics.RaycastAll(new Vector3(b.center.x + dx, b.max.y + 3, b.center.z + dz), Vector3.down, 20, 1 << EchoTerrain.WalkLayer);
                        System.Array.Sort(hits, (a, c) => c.point.y.CompareTo(a.point.y));
                        row.Append(hits.Length == 0 ? "  .  " : string.Join("/", System.Array.ConvertAll(hits, h => h.point.y.ToString("0.0"))).PadLeft(5) + " ");
                    }
                    sb.AppendLine(row.ToString());
                }
            }
            File.WriteAllText(EchoShots.OutputPath("probe", "deck.txt"), sb.ToString());
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            Physics.SyncTransforms();
            var T = Terrain.activeTerrain; var td = T.terrainData; var sb = new StringBuilder();
            int dirt = -1, cobble = -1;
            for (int i = 0; i < td.terrainLayers.Length; i++) { var n = td.terrainLayers[i].name.ToLower(); if (n.Contains("dirt")) dirt = i; if (n.Contains("cobble")) cobble = i; }
            sb.AppendLine($"terrain {td.size} alpha {td.alphamapWidth}x{td.alphamapHeight} layers {td.terrainLayers.Length} dirt={dirt} cobble={cobble}");
            for (int i = 0; i < td.terrainLayers.Length; i++) sb.AppendLine($"  layer {i}: {td.terrainLayers[i].name}");
            var am = td.GetAlphamaps(0, 0, td.alphamapWidth, td.alphamapHeight);
            sb.AppendLine($"TerrainCollider on terrain: {T.GetComponent<TerrainCollider>() != null}");

            // classify
            var cls = new byte[N, N];   // 0 walkable, 1 water, 2 blocked by collider, 3 steep, 4 out of terrain
            var road = new bool[N, N];
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
            {
                float x = i - Half, z = j - Half, h = EchoTerrain.Height(x, z);
                var c = new Vector3(x, h, z);
                if (h < EchoTerrain.WaterY + 0.1f) cls[i, j] = 1;
                else if (Physics.CheckSphere(new Vector3(x, h + 1.2f, z), 0.6f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) cls[i, j] = 2;
                float u = (x + td.size.x / 2) / td.size.x, v = (z + td.size.z / 2) / td.size.z;
                int ax = Mathf.Clamp((int)(u * td.alphamapWidth), 0, td.alphamapWidth - 1), az = Mathf.Clamp((int)(v * td.alphamapHeight), 0, td.alphamapHeight - 1);
                float w = (dirt >= 0 ? am[az, ax, dirt] : 0) + (cobble >= 0 ? am[az, ax, cobble] : 0);
                road[i, j] = w > 0.5f;
            }
            // flood fill with the real step rule from the plaza edge
            var reach = new bool[N, N]; var q = new Queue<Vector2Int>(); var s = new Vector2Int(Half, Half + 12);
            reach[s.x, s.y] = true; q.Enqueue(s);
            var dirs = new[] { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                foreach (var d in dirs)
                {
                    var n = p + d; if (n.x < 0 || n.y < 0 || n.x >= N || n.y >= N || reach[n.x, n.y]) continue;
                    var a = new Vector3(p.x - Half, EchoTerrain.Height(p.x - Half, p.y - Half), p.y - Half); var b = new Vector3(n.x - Half, 0, n.y - Half);
                    if (EchoTerrain.CanStep(a, b)) { reach[n.x, n.y] = true; q.Enqueue(n); }
                }
            }
            int roadCells = 0, roadReach = 0, roadWater = 0, roadBlocked = 0, roadSteep = 0;
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) if (road[i, j])
            {
                roadCells++; if (reach[i, j]) roadReach++; else if (cls[i, j] == 1) roadWater++; else if (cls[i, j] == 2) roadBlocked++; else roadSteep++;
            }
            var by = new Dictionary<string, int>(); var where = new Dictionary<string, Vector2>();
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) if (road[i, j] && cls[i, j] == 2)
            {
                float x = i - Half, z = j - Half, h = EchoTerrain.Height(x, z);
                foreach (var c in Physics.OverlapSphere(new Vector3(x, h + 1.2f, z), 0.6f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore))
                { var nm = c.transform.parent && c.transform.parent.name != "Valley" ? c.transform.parent.name + "/" + c.name : c.name; by[nm] = by.GetValueOrDefault(nm) + 1; where[nm] = new Vector2(x, z); }
            }
            sb.AppendLine("colliders sitting on road cells:"); foreach (var kv in by) sb.AppendLine($"  {kv.Key} x{kv.Value} e.g. ({where[kv.Key].x:0},{where[kv.Key].y:0})");
            sb.AppendLine("unreachable non-blocked road cells:");
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) if (road[i, j] && !reach[i, j] && cls[i, j] == 0) sb.Append($"({i - Half},{j - Half}) ");
            sb.AppendLine();
            sb.AppendLine($"road cells {roadCells}: reachable {roadReach}, in water {roadWater}, blocked by collider {roadBlocked}, other unreachable {roadSteep}");

            // landmarks / interactables
            sb.AppendLine("interactables (reachable within 3 m of a reached cell):");
            foreach (var it in Object.FindObjectsByType<EchoInteractable>(FindObjectsSortMode.None))
            {
                var p = it.transform.position; bool ok = false;
                for (int dz = -3; dz <= 3 && !ok; dz++) for (int dx = -3; dx <= 3 && !ok; dx++)
                { int i = Mathf.RoundToInt(p.x) + Half + dx, j = Mathf.RoundToInt(p.z) + Half + dz; if (i >= 0 && j >= 0 && i < N && j < N && reach[i, j]) ok = true; }
                sb.AppendLine($"  {(ok ? "ok " : "BAD")} {it.id} ({p.x:0},{p.z:0})");
            }
            // colliders sanity
            int rend = 0, noCol = 0; var bad = new List<string>();
            foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var b = mr.bounds; if (b.size.y < 2.5f || b.size.x < 1.5f || b.size.z < 1.5f) continue;   // only building-sized things
                rend++;
                if (!mr.GetComponentInParent<Collider>() && !mr.GetComponentInChildren<Collider>()) { noCol++; if (bad.Count < 40) bad.Add($"{mr.transform.root.name}/{mr.name} @({b.center.x:0},{b.center.z:0}) size {b.size.x:0.0}x{b.size.y:0.0}x{b.size.z:0.0}"); }
            }
            sb.AppendLine($"big renderers (>=2.5 m tall): {rend}, without any collider: {noCol}");
            foreach (var b in bad) sb.AppendLine("  nocol " + b);

            var tex = new Texture2D(N, N);
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
            {
                Color c = cls[i, j] == 1 ? new Color(.2f, .4f, .9f) : cls[i, j] == 2 ? new Color(.85f, .2f, .2f) : reach[i, j] ? new Color(.25f, .5f, .25f) : new Color(.1f, .1f, .1f);
                if (road[i, j]) c = cls[i, j] == 0 && reach[i, j] ? new Color(.9f, .8f, .45f) : new Color(1f, 0f, 1f);   // magenta = road the player cannot walk
                tex.SetPixel(i, j, c);
            }
            tex.Apply(); File.WriteAllBytes(EchoShots.OutputPath("probe", "probe.png"), tex.EncodeToPNG()); File.WriteAllText(EchoShots.OutputPath("probe", "probe.txt"), sb.ToString());
            Debug.Log("[Probe] done\n" + sb);
        }
    }
}
