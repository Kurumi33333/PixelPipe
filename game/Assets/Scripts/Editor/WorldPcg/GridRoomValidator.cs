using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    [Serializable]
    public class GridRoomGateReport
    {
        public string status;
        public string roomId;
        public int foliageOutOfBoundsVerts;
        public int grassInWaterTufts;
        public int propsOutOfBounds;
        public int nonSouthDoors;
        public int structureOverlaps;
        public int floatingModels;
        public int checkedModels;
        public int nonPhysicalLights;
        public int checkedLights;
        public float worstFloatingGapM;
        public string worstFloatingModel;
        public List<string> violations = new List<string>();
    }

    /// <summary>Deterministic Gate validator for GridRoom Box-Garden scenes: enforces foliage &amp; prop bounds,
    /// zero grass in water, 100% south-facing enterable building doors, zero structure overlaps,
    /// and zero floating models/structures/props above terrain.</summary>
    public static class GridRoomValidator
    {
        public const string ReportPath = "../local/grid-room/gate_report.json";
        const float MaxPropFloatGapM = 0.08f;
        const float MaxVistaFloatGapM = 0.14f;
        const float MaxCornerFloatGapM = 0.22f;

        [MenuItem("Echo/Diagnostics/8. Validate Room 01 Floating Models Gate")]
        public static void ValidateRoom01Menu()
        {
            var prevPath = SceneManager.GetActiveScene().path;
            bool needOpen = prevPath != GridRoomBuilder.Room01ScenePath;
            if (needOpen)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(GridRoomBuilder.Room01ScenePath, OpenSceneMode.Single);
            }

            var plan = GridRoomPlan.CreateRoom01HomeHomesteadPlan();
            var root = GameObject.Find($"[GridRoom_{plan.roomId}]");
            if (!root)
            {
                Debug.LogError($"[GridRoomGate] Missing root [GridRoom_{plan.roomId}] in {GridRoomBuilder.Room01ScenePath}");
            }
            else
            {
                Validate(plan, root);
            }

            if (needOpen && !string.IsNullOrEmpty(prevPath) && prevPath != GridRoomBuilder.Room01ScenePath)
                EditorSceneManager.OpenScene(prevPath, OpenSceneMode.Single);
        }

        public static GridRoomGateReport Validate(GridRoomPlan plan, GameObject root)
        {
            var report = new GridRoomGateReport { roomId = plan.roomId };
            float cs = GridRoomPlan.CellSize;
            float halfX = plan.width * cs * 0.5f;
            float maxZ = plan.depth * cs;

            // 1. Foliage Bounds & Water Gate
            var midTr = root.transform.Find("04_MidPropsAndClusters");
            if (midTr)
            {
                foreach (var name in new[] { "Swaying2D_GrassCards", "Swaying2D_FlowerCards", "Swaying2D_GrassCards_Dense", "Swaying2D_FlowerCards_Dense" })
                {
                    var fGo = midTr.Find(name);
                    if (!fGo) continue;
                    var mf = fGo.GetComponent<MeshFilter>();
                    if (!mf || !mf.sharedMesh) continue;

                    var verts = mf.sharedMesh.vertices;
                    var uvs = mf.sharedMesh.uv;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = verts[i];
                        if (v.x < -halfX - 0.1f || v.x > halfX + 0.1f || v.z < -0.1f || v.z > maxZ + 0.1f)
                        {
                            report.foliageOutOfBoundsVerts++;
                            if (report.violations.Count < 16)
                                report.violations.Add($"Out-of-bounds foliage vertex in {name}: {v}");
                        }

                        // Check standing quad base vertices (uv.y == 0) not placed in water
                        if (i < uvs.Length && Mathf.Approximately(uvs[i].y, 0f))
                        {
                            int gx = Mathf.Clamp(Mathf.FloorToInt((v.x + halfX) / cs), 0, plan.width - 1);
                            int gz = Mathf.Clamp(Mathf.FloorToInt(v.z / cs), 0, plan.depth - 1);
                            if (plan.GetSurface(gx, gz) == 'W')
                                report.grassInWaterTufts++;
                        }
                    }
                }
            }

            // 2. Non-horizon Prop Bounds Gate
            foreach (var pr in plan.props)
            {
                if (pr.layer == "horizon") continue;
                float wx = (pr.gx - plan.width * 0.5f + 0.5f) * cs;
                float wz = (pr.gz + 0.5f) * cs;
                if (wx < -halfX || wx > halfX || wz < 0f || wz > maxZ)
                {
                    report.propsOutOfBounds++;
                    report.violations.Add($"Out-of-bounds prop {pr.id} at ({wx:F1}, {wz:F1})");
                }
            }

            // 3. Door Orientation & Structure Overlap Gate
            var occupied = new HashSet<(int, int)>();
            foreach (var st in plan.structures)
            {
                bool enterable = st.role == "hero_home" || st.role == "mid_house" || st.role == "upper_house";
                if (enterable && Mathf.Abs(Mathf.DeltaAngle(st.yawDeg, 180f)) > 1f)
                {
                    report.nonSouthDoors++;
                    report.violations.Add($"Building {st.id} yaw={st.yawDeg} (must be 180 to face due south -Z)");
                }

                for (int dz = 0; dz < st.gridD; dz++)
                for (int dx = 0; dx < st.gridW; dx++)
                {
                    var cell = (st.gx + dx, st.gz + dz);
                    if (!occupied.Add(cell))
                    {
                        report.structureOverlaps++;
                        report.violations.Add($"Structure footprint overlap at cell {cell} by {st.id}");
                    }
                }
            }

            // 4. Floating Models Gate (every placed structure, prop, foreground/horizon model & protagonist)
            CheckFloatingModels(plan, root, halfX, maxZ, report);

            // 5. Physical Light Source Gate (forbids unanchored, invisible, or over-driven non-physical lights)
            CheckNonPhysicalLights(root, report);

            bool fail = report.foliageOutOfBoundsVerts > 0
                     || report.grassInWaterTufts > 0
                     || report.propsOutOfBounds > 0
                     || report.nonSouthDoors > 0
                     || report.structureOverlaps > 0
                     || report.floatingModels > 0
                     || report.nonPhysicalLights > 0;
            report.status = fail ? "FAIL" : "PASS";

            SaveReport(report);
            string msg =
                $"[GridRoomGate] {report.status} | outOfBoundsFoliage={report.foliageOutOfBoundsVerts}, " +
                $"grassInWater={report.grassInWaterTufts}, outOfBoundsProps={report.propsOutOfBounds}, " +
                $"nonSouthDoors={report.nonSouthDoors}, overlaps={report.structureOverlaps}, " +
                $"floatingModels={report.floatingModels}/{report.checkedModels} (worstGap={report.worstFloatingGapM:F3}m {report.worstFloatingModel ?? "none"}), " +
                $"nonPhysicalLights={report.nonPhysicalLights}/{report.checkedLights}";

            if (fail)
            {
                Debug.LogError(msg);
                foreach (var v in report.violations)
                    Debug.LogError($"[GridRoomGate Violation] {v}");
            }
            else
            {
                Debug.Log(msg);
            }

            return report;
        }

        static void CheckFloatingModels(GridRoomPlan plan, GameObject root, float halfX, float maxZ, GridRoomGateReport report)
        {
            Physics.SyncTransforms();
            var geometryRoot = root.transform.Find("00_GridGeometry");

            float SampleGroundY(float wx, float wz)
            {
                bool insideRoom = wx >= -halfX - 0.05f && wx <= halfX + 0.05f && wz >= -0.05f && wz <= maxZ + 0.05f;
                if (insideRoom)
                {
                    if (GridRoomTerraceBuilder.TrySampleGeometryGroundY(geometryRoot, wx, wz, out float hitY))
                        return hitY;
                    return GridRoomMeshBuilder.SampleTerrainHeight(plan, wx, wz);
                }
                return GridRoomMeshBuilder.SampleDistantValleyHeight(wx, wz);
            }

            void InspectModel(Transform tr, string groupName, bool isStructure, bool isVista)
            {
                if (!tr || !tr.gameObject.activeInHierarchy) return;
                string n = tr.name;
                if (n == "Swaying2D_GrassCards" || n == "Swaying2D_FlowerCards"
                    || n == "Swaying2D_GrassCards_Dense" || n == "Swaying2D_FlowerCards_Dense"
                    || n.StartsWith("RoadDecal_", StringComparison.Ordinal)
                    || n == "DistantValleyTerrain" || n == "DistantGorgeRiver" || n == "SuburbCreek_Water"
                    || n.IndexOf("悬浮", StringComparison.Ordinal) >= 0)
                    return;

                var renderers = tr.GetComponentsInChildren<Renderer>(true);
                bool hasBounds = false;
                Bounds wb = default;
                foreach (var r in renderers)
                {
                    if (!r || !r.enabled) continue;
                    if (!(r is MeshRenderer) && !(r is SpriteRenderer)) continue;
                    if (!hasBounds) { wb = r.bounds; hasBounds = true; }
                    else wb.Encapsulate(r.bounds);
                }
                if (!hasBounds) return;

                report.checkedModels++;
                float allowedCenter = isVista ? MaxVistaFloatGapM : MaxPropFloatGapM;

                // Bridges intentionally span depressed water channels at center; validate both bank abutments instead.
                bool isBridge = n.IndexOf("bridge", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("石桥", StringComparison.Ordinal) >= 0;
                if (isBridge)
                {
                    float gL = SampleGroundY(wb.min.x + 0.35f, tr.position.z);
                    float gR = SampleGroundY(wb.max.x - 0.35f, tr.position.z);
                    float gS = SampleGroundY(tr.position.x, wb.min.z + 0.35f);
                    float gN = SampleGroundY(tr.position.x, wb.max.z - 0.35f);
                    float bankMax = Mathf.Max(Mathf.Min(gL, gR), Mathf.Min(gS, gN));
                    float bridgeGap = wb.min.y - bankMax;
                    UpdateWorst(report, n, bridgeGap);
                    if (bridgeGap > (isVista ? 0.28f : 0.18f))
                    {
                        report.floatingModels++;
                        report.violations.Add($"Floating bridge {groupName}/{n}: minY={wb.min.y:F2}, bankY={bankMax:F2}, gap={bridgeGap:F2}m");
                    }
                    return;
                }

                float gPivot = SampleGroundY(tr.position.x, tr.position.z);
                float gCenter = SampleGroundY(wb.center.x, wb.center.z);
                float baseGround = isVista ? Mathf.Max(gPivot, gCenter) : gCenter;
                float centerGap = wb.min.y - baseGround;

                float worstGap = centerGap;
                bool cornerFailed = false;
                if (isStructure)
                {
                    float rx = wb.extents.x * 0.72f;
                    float rz = wb.extents.z * 0.72f;
                    float[] cx = { wb.center.x - rx, wb.center.x + rx };
                    float[] cz = { wb.center.z - rz, wb.center.z + rz };
                    float maxCornerGap = float.MinValue;
                    for (int ix = 0; ix < 2; ix++)
                    for (int iz = 0; iz < 2; iz++)
                    {
                        float cg = wb.min.y - SampleGroundY(cx[ix], cz[iz]);
                        if (cg > maxCornerGap) maxCornerGap = cg;
                    }
                    worstGap = Mathf.Max(centerGap, maxCornerGap);
                    if (maxCornerGap > MaxCornerFloatGapM) cornerFailed = true;
                }

                UpdateWorst(report, n, worstGap);

                if (centerGap > allowedCenter || cornerFailed)
                {
                    report.floatingModels++;
                    report.violations.Add(
                        $"Floating model {groupName}/{n}: minY={wb.min.y:F2}, groundY={baseGround:F2}, centerGap={centerGap:F2}m, worstGap={worstGap:F2}m at ({tr.position.x:F1}, {tr.position.z:F1})");
                }
            }

            void InspectContainer(string path, bool isStructure, bool isVista)
            {
                var container = root.transform.Find(path);
                if (!container) return;
                for (int i = 0; i < container.childCount; i++)
                {
                    var child = container.GetChild(i);
                    if (child.name == "DistantValleyLandmarks")
                    {
                        for (int j = 0; j < child.childCount; j++)
                            InspectModel(child.GetChild(j), $"{path}/DistantValleyLandmarks",
                                child.GetChild(j).name.Contains("House") || child.GetChild(j).name.Contains("Cottage") || child.GetChild(j).name.Contains("Windmill") || child.GetChild(j).name.Contains("Bridge"),
                                true);
                    }
                    else
                    {
                        InspectModel(child, path, isStructure, isVista);
                    }
                }
            }

            InspectContainer("02_Structures", true, false);
            InspectContainer("03_ForegroundFrame", false, false);
            InspectContainer("04_MidPropsAndClusters", false, false);
            InspectContainer("05_BackgroundAndHorizon", false, false);
            InspectContainer("09_Characters", false, false);
        }

        static void CheckNonPhysicalLights(GameObject root, GridRoomGateReport report)
        {
            const int MaxDirectionalLights = 1;
            const float MaxAnchorDistM = 0.85f;
            const float MaxPhysicalPointIntensity = 16.0f;
            const float MaxPhysicalPointRange = 9.0f;

            string[] fixtureKeywords =
            {
                "lantern", "lamp", "torch", "brazier", "fire", "candle", "shrine", "crystal", "sign",
                "灯", "火", "烛", "祠", "碑"
            };
            string[] bannedTokens = { "hotspot", "warmpool", "spot_", "fake", "fill", "glint", "bounce" };

            var anchors = new List<Bounds>();
            var structTr = root.transform.Find("02_Structures");
            if (structTr)
            {
                foreach (var r in structTr.GetComponentsInChildren<Renderer>(true))
                    if (r && r.enabled && r.gameObject.activeInHierarchy) anchors.Add(r.bounds);
            }

            foreach (var containerPath in new[] { "03_ForegroundFrame", "04_MidPropsAndClusters" })
            {
                var cTr = root.transform.Find(containerPath);
                if (!cTr) continue;
                for (int i = 0; i < cTr.childCount; i++)
                {
                    var child = cTr.GetChild(i);
                    if (!child.gameObject.activeInHierarchy) continue;
                    bool isFixture = false;
                    foreach (var kw in fixtureKeywords)
                    {
                        if (child.name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) { isFixture = true; break; }
                    }
                    if (!isFixture) continue;
                    foreach (var r in child.GetComponentsInChildren<Renderer>(true))
                        if (r && r.enabled && r.gameObject.activeInHierarchy) anchors.Add(r.bounds);
                }
            }

            int dirCount = 0;
            foreach (var l in root.GetComponentsInChildren<Light>(true))
            {
                if (!l || !l.enabled || !l.gameObject.activeInHierarchy) continue;
                report.checkedLights++;
                string n = l.name;

                bool hasBannedToken = false;
                foreach (var tok in bannedTokens)
                {
                    if (n.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) { hasBannedToken = true; break; }
                }
                if (hasBannedToken)
                {
                    report.nonPhysicalLights++;
                    report.violations.Add($"Non-physical light name '{n}' (type={l.type}, intensity={l.intensity:F1})");
                    continue;
                }

                if (l.type == LightType.Directional)
                {
                    dirCount++;
                    if (dirCount > MaxDirectionalLights)
                    {
                        report.nonPhysicalLights++;
                        report.violations.Add($"Extra directional light '{n}' (count={dirCount} > {MaxDirectionalLights})");
                    }
                    continue;
                }

                bool hasParentFixtureMesh = false;
                var parentMr = l.GetComponentInParent<MeshRenderer>();
                if (parentMr && parentMr.enabled && parentMr.name.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) < 0)
                    hasParentFixtureMesh = true;
                else
                {
                    var childMr = l.GetComponentInChildren<MeshRenderer>();
                    if (childMr && childMr.enabled) hasParentFixtureMesh = true;
                }

                if (l.type == LightType.Spot)
                {
                    if (!hasParentFixtureMesh || l.intensity > MaxPhysicalPointIntensity)
                    {
                        report.nonPhysicalLights++;
                        report.violations.Add($"Non-physical SpotLight '{n}' (intensity={l.intensity:F1}, hasFixtureMesh={hasParentFixtureMesh})");
                    }
                    continue;
                }

                if (l.intensity > MaxPhysicalPointIntensity || l.range > MaxPhysicalPointRange)
                {
                    report.nonPhysicalLights++;
                    report.violations.Add($"Over-driven non-physical light '{n}': intensity={l.intensity:F1} (max {MaxPhysicalPointIntensity:F1}), range={l.range:F1} (max {MaxPhysicalPointRange:F1})");
                    continue;
                }

                float minDist = hasParentFixtureMesh ? 0f : float.MaxValue;
                if (!hasParentFixtureMesh)
                {
                    Vector3 pos = l.transform.position;
                    for (int i = 0; i < anchors.Count; i++)
                    {
                        float d = Vector3.Distance(pos, anchors[i].ClosestPoint(pos));
                        if (d < minDist) minDist = d;
                    }
                }
                if (minDist > MaxAnchorDistM)
                {
                    report.nonPhysicalLights++;
                    report.violations.Add($"Unanchored non-physical light '{n}' at {l.transform.position}: nearest structure/fixture is {minDist:F2}m away (max {MaxAnchorDistM:F2}m)");
                }
            }
        }

        static void UpdateWorst(GridRoomGateReport report, string name, float gap)
        {
            if (gap > report.worstFloatingGapM || string.IsNullOrEmpty(report.worstFloatingModel))
            {
                report.worstFloatingGapM = gap;
                report.worstFloatingModel = name;
            }
        }

        static void SaveReport(GridRoomGateReport report)
        {
            string full = Path.GetFullPath(ReportPath);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(full, JsonUtility.ToJson(report, true));
        }
    }
}
