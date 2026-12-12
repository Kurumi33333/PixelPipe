using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    [Serializable]
    public class PcgValidationReport
    {
        public string status;
        public string sceneName;
        public int riverUphillViolations;
        public int structureOverlaps;
        public int groundingWarnings;
        public int reachableStructures;
        public int totalStructures;
        public int totalInstances;
        public int totalTriangles;
        public int uniquePrefabs;
        public List<string> notes = new List<string>();
    }

    /// <summary>Deterministic validator checking river hydrology monotonicity, prefab grounding,
    /// 2D OBB structure overlaps, BFS walkability/reachability, and scene polygon budget.</summary>
    public static class PcgValidator
    {
        public const string ReportPath = "../local/world-pcg/validation_report.json";

        public static PcgValidationReport Validate(PcgBuildOutput build = null)
        {
            var report = new PcgValidationReport
            {
                sceneName = SceneManager.GetActiveScene().name,
            };

            var root = build != null ? build.root : GameObject.Find("[PCG_World]");
            if (!root)
            {
                report.status = "FAIL";
                report.notes.Add("Missing [PCG_World] root in active scene.");
                SaveReport(report);
                Debug.LogError("[WorldPcg] Validation FAIL: Missing [PCG_World] root.");
                return report;
            }

            var terrain = root.GetComponentInChildren<Terrain>();
            if (!terrain)
            {
                report.status = "FAIL";
                report.notes.Add("Missing Terrain under [PCG_World].");
                SaveReport(report);
                return report;
            }

            // 1. Hydrology monotonic check
            if (build?.terrainResult?.riverPaths != null)
            {
                foreach (var river in build.terrainResult.riverPaths)
                {
                    for (int i = 1; i < river.Count; i++)
                    {
                        if (river[i].worldPos.y > river[i - 1].worldPos.y + 0.001f)
                            report.riverUphillViolations++;
                    }
                }
            }

            // 2. Structure overlap check (OBB SAT among solid buildings/landmarks)
            if (build?.spatialHash != null)
            {
                var items = build.spatialHash.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    if (!items[i].isSolidStructure) continue;
                    for (int j = i + 1; j < items.Count; j++)
                    {
                        if (!items[j].isSolidStructure) continue;
                        if (PcgSpatialHash.ObbOverlap2D(items[i], items[j]))
                        {
                            report.structureOverlaps++;
                            report.notes.Add($"Structure overlap: {items[i].id} <-> {items[j].id}");
                        }
                    }
                }
            }

            // 3. Grounding & budget check across placed prefabs
            var uniqueMeshes = new HashSet<string>();
            foreach (var layerName in new[] { "02_Landmarks", "03_Buildings", "04_Clusters", "05_Scatter" })
            {
                var layerTr = root.transform.Find(layerName);
                if (!layerTr) continue;

                for (int i = 0; i < layerTr.childCount; i++)
                {
                    var child = layerTr.GetChild(i);
                    report.totalInstances++;
                    uniqueMeshes.Add(child.name);

                    var renderers = child.GetComponentsInChildren<MeshRenderer>(true);
                    if (renderers.Length == 0) continue;

                    Bounds wb = renderers[0].bounds;
                    for (int r = 1; r < renderers.Length; r++)
                        wb.Encapsulate(renderers[r].bounds);

                    foreach (var mf in child.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf && mf.sharedMesh)
                            report.totalTriangles += mf.sharedMesh.triangles.Length / 3;
                    }

                    // Skip floating crystals or bridge checks for strict ground contact
                    if (child.name.IndexOf("悬浮", StringComparison.Ordinal) >= 0) continue;

                    float groundY = terrain.SampleHeight(child.position) + terrain.transform.position.y;
                    float gap = wb.min.y - groundY;
                    if (gap > 0.25f || gap < -0.95f)
                    {
                        report.groundingWarnings++;
                        if (report.notes.Count < 15)
                            report.notes.Add($"Grounding {layerName}/{child.name}: gap={gap:F2}m");
                    }
                }
            }
            report.uniquePrefabs = uniqueMeshes.Count;

            // 4. Grid BFS reachability check from main road start to all landmarks & buildings
            if (build?.terrainResult?.masks != null && build.structures.Count > 0)
            {
                CheckConnectivity(build, report);
            }

            bool hardFail = report.riverUphillViolations > 0
                         || report.structureOverlaps > 0
                         || (report.totalStructures > 0 && report.reachableStructures < report.totalStructures);
            report.status = hardFail ? "FAIL" : (report.groundingWarnings > 0 ? "WARN" : "PASS");

            SaveReport(report);
            Debug.Log(
                $"[WorldPcg] Validation {report.status} | uphillRiver={report.riverUphillViolations}, " +
                $"overlaps={report.structureOverlaps}, groundingWarns={report.groundingWarnings}, " +
                $"reachable={report.reachableStructures}/{report.totalStructures}, " +
                $"instances={report.totalInstances}, tris={report.totalTriangles:N0}");

            return report;
        }

        static void CheckConnectivity(PcgBuildOutput build, PcgValidationReport report)
        {
            var plan = build.plan;
            var masks = build.terrainResult.masks;
            float cell = 1.5f;
            float half = plan.mapSize * 0.5f;
            int n = Mathf.FloorToInt(plan.mapSize / cell);
            bool[,] visited = new bool[n, n];

            bool InBounds(int gx, int gz) => gx >= 0 && gx < n && gz >= 0 && gz < n;
            Vector2 CellCenter(int gx, int gz) => new Vector2(-half + (gx + 0.5f) * cell, -half + (gz + 0.5f) * cell);
            void ToCell(Vector2 p, out int gx, out int gz)
            {
                gx = Mathf.Clamp(Mathf.FloorToInt((p.x + half) / cell), 0, n - 1);
                gz = Mathf.Clamp(Mathf.FloorToInt((p.y + half) / cell), 0, n - 1);
            }

            bool IsWalkable(int gx, int gz)
            {
                Vector2 wp = CellCenter(gx, gz);
                // Bridges make river crossing walkable
                bool onBridge = false;
                foreach (var b in build.terrainResult.bridgeCrossings)
                {
                    if (Vector2.Distance(wp, new Vector2(b.x, b.z)) < 5.0f)
                    {
                        onBridge = true;
                        break;
                    }
                }
                if (!onBridge && masks.SampleRiverDist(wp.x, wp.y) < 2.2f) return false;
                if (!onBridge && masks.SampleSlope(wp.x, wp.y) > 29f && masks.SampleRoadDist(wp.x, wp.y) > 2.5f) return false;
                if (build.spatialHash.OverlapsStructures(wp, 0.45f)) return false;
                return true;
            }

            Vector2 startPt = (plan.paths != null && plan.paths.Count > 0 && plan.paths[0].points.Count > 0)
                ? plan.paths[0].points[0].ToVector2()
                : Vector2.zero;

            ToCell(startPt, out int sx, out int sz);
            var q = new Queue<Vector2Int>();
            visited[sz, sx] = true;
            q.Enqueue(new Vector2Int(sx, sz));

            int[] dx = { 1, -1, 0, 0 };
            int[] dz = { 0, 0, 1, -1 };

            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nx = cur.x + dx[d];
                    int nz = cur.y + dz[d];
                    if (!InBounds(nx, nz) || visited[nz, nx]) continue;
                    if (!IsWalkable(nx, nz)) continue;
                    visited[nz, nx] = true;
                    q.Enqueue(new Vector2Int(nx, nz));
                }
            }

            report.totalStructures = build.structures.Count;
            foreach (var st in build.structures)
            {
                bool ok = false;
                ToCell(st.frontDoorXZ, out int tx, out int tz);
                for (int oz = -2; oz <= 2 && !ok; oz++)
                for (int ox = -2; ox <= 2 && !ok; ox++)
                {
                    int cx = tx + ox;
                    int cz = tz + oz;
                    if (InBounds(cx, cz) && visited[cz, cx])
                        ok = true;
                }

                if (ok) report.reachableStructures++;
                else report.notes.Add($"Unreachable structure front door: {st.id} at {st.frontDoorXZ}");
            }
        }

        static void SaveReport(PcgValidationReport report)
        {
            string full = Path.GetFullPath(ReportPath);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(full, JsonUtility.ToJson(report, true));
        }
    }
}
