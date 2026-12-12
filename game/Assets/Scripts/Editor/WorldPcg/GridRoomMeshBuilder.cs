using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Synthesizes a continuous vertex-blended HD-2D Box-Garden terrain mesh (Echo/TerraceSplatLit)
    /// with organic road/grass/moss splatting, smooth triplanar rocky terrace slopes, embedded timber/stone
    /// stair beams, closed diorama edge skirts, Echo/River water ribbon, and overhead cords.</summary>
    public static class GridRoomMeshBuilder
    {
        const string RoomsPcgDir = "Assets/Valley/Pcg/Rooms";
        const string GridMeshPath = "Assets/Valley/Pcg/Rooms/Room01_GridMesh.asset";
        const string WaterMeshPath = "Assets/Valley/Pcg/Rooms/Room01_WaterMesh.asset";
        const string OverheadMeshPath = "Assets/Valley/Pcg/Rooms/Room01_OverheadMesh.asset";
        const string TerrainMatPath = "Assets/Valley/Pcg/Rooms/Room01_TerraceSplatMat.mat";
        const string StairMatPath = "Assets/Valley/Pcg/Rooms/Room01_StairBeamsMat.mat";
        const string WaterMatPath = "Assets/Valley/Pcg/Rooms/Room01_WaterMat.mat";
        const string FlagMatPath = "Assets/Valley/Pcg/Rooms/Room01_OverheadMat.mat";

        const int Subdiv = 4; // 0.5m organic vertex grid for 2.0m cells

        const string VistaMeshPath = "Assets/Valley/Pcg/Rooms/Room01_DistantVistaMesh.asset";
        const string VistaRiverMeshPath = "Assets/Valley/Pcg/Rooms/Room01_DistantRiverMesh.asset";

        public static void BuildRoomGeometry(GridRoomPlan plan, Transform geometryParent, Transform waterParent, Transform overheadParent)
        {
            EnsureDir();

            float cs = GridRoomPlan.CellSize;
            float th = GridRoomPlan.TierHeight;
            float halfX = plan.width * cs * 0.5f;
            float maxZ = plan.depth * cs;

            int vxCount = plan.width * Subdiv + 1;
            int vzCount = plan.depth * Subdiv + 1;
            float step = cs / Subdiv;

            var verts = new List<Vector3>(vxCount * vzCount + 512);
            var uv0s = new List<Vector2>(vxCount * vzCount + 512);
            var uv1s = new List<Vector2>(vxCount * vzCount + 512); // (cobbleW/road, dirtW)
            var uv2s = new List<Vector2>(vxCount * vzCount + 512); // (+soilW or -templeW, cliffW)
            var uv3s = new List<Vector2>(vxCount * vzCount + 512); // (roadFwd.x, roadFwd.y)
            var terrainTris = new List<int>(plan.width * plan.depth * Subdiv * Subdiv * 6 + 512);
            var stairTris = new List<int>(512);

            bool useRoadSpline = plan.roomId == "Room01_HomeHomestead";
            List<RoadSample> roadPoly = useRoadSpline ? BuildRoom01RoadPolyline() : null;

            bool[,] buildingMask = BuildBuildingMask(plan);
            float[,] gridHeights = new float[vxCount, vzCount];
            Vector3[,] gridWorld = new Vector3[vxCount, vzCount];

            // 1. Sample continuous terrain vertices + smooth vertex splat weights
            for (int vz = 0; vz < vzCount; vz++)
            for (int vx = 0; vx < vxCount; vx++)
            {
                float gx = vx / (float)Subdiv;
                float gz = vz / (float)Subdiv;
                float baseX = -halfX + vx * step;
                float baseZ = vz * step;

                bool onBorder = vx == 0 || vx == vxCount - 1 || vz == 0 || vz == vzCount - 1;
                bool lockXZ = onBorder || IsNearRoadOrStructure(plan, buildingMask, gx, gz);

                float jx = 0f, jz = 0f;
                if (!lockXZ)
                {
                    int h1 = (vx * 73856093) ^ (vz * 19349663) ^ (plan.seed * 83492791);
                    int h2 = (vx * 297121507) ^ (vz * 486187739) ^ (plan.seed * 15485863);
                    jx = (((h1 & 0xFF) / 255f) - 0.5f) * 0.28f; // ±0.14m organic XZ micro-jitter
                    jz = (((h2 & 0xFF) / 255f) - 0.5f) * 0.28f;
                }

                float wx = Mathf.Clamp(baseX + jx, -halfX, halfX);
                float wz = Mathf.Clamp(baseZ + jz, 0f, maxZ);
                float wy = ComputeVertexHeight(plan, buildingMask, vx, vz, gx, gz, th);

                gridHeights[vx, vz] = wy;
                gridWorld[vx, vz] = new Vector3(wx, wy, wz);

                ComputeVertexSplatWeights(plan, vx, vz, gx, gz, out Vector2 u1, out Vector2 u2);

                verts.Add(gridWorld[vx, vz]);
                if (useRoadSpline)
                {
                    SampleRoadPolyline(roadPoly, new Vector2(wx, wz), out float sDist, out float arcLen, out Vector2 fwd, out float halfW);
                    float effHalfW = ComputeEffectiveRoadHalfWidth(halfW, arcLen);
                    float distJitter = Mathf.Sin(wx * 0.48f + wz * 0.37f) * 0.38f + Mathf.Cos(wx * 0.92f - wz * 0.71f) * 0.24f;
                    float splineDirt = 1f - SmoothStep01(effHalfW * 0.20f, effHalfW * 1.92f, Mathf.Abs(sDist + distJitter));
                    float stairMask = Mathf.Clamp01(Mathf.Max(0f, -u2.x) * 1.25f);
                    u1.y = splineDirt * (1f - u1.x * 0.72f) * (1f - stairMask * 0.85f);
                    uv0s.Add(new Vector2(sDist, arcLen));
                    uv3s.Add(fwd);
                }
                else
                {
                    uv0s.Add(new Vector2(wx * 0.25f, wz * 0.25f));
                    uv3s.Add(Vector2.zero);
                }
                uv1s.Add(u1);
                uv2s.Add(u2);
            }

            // Triangulate continuous terrain surface (submesh 0)
            for (int vz = 0; vz < vzCount - 1; vz++)
            for (int vx = 0; vx < vxCount - 1; vx++)
            {
                int i00 = vz * vxCount + vx;
                int i10 = i00 + 1;
                int i01 = i00 + vxCount;
                int i11 = i01 + 1;

                // Alternate diagonal split to avoid grid anisotropy
                if (((vx + vz) & 1) == 0)
                {
                    terrainTris.Add(i00); terrainTris.Add(i01); terrainTris.Add(i11);
                    terrainTris.Add(i00); terrainTris.Add(i11); terrainTris.Add(i10);
                }
                else
                {
                    terrainTris.Add(i00); terrainTris.Add(i01); terrainTris.Add(i10);
                    terrainTris.Add(i10); terrainTris.Add(i01); terrainTris.Add(i11);
                }
            }

            // 2. Closed diorama outer perimeter edge skirts
            const float skirtBottomY = -2.2f;
            EmitBorderSkirtEdge(verts, uv0s, uv1s, uv2s, terrainTris, gridWorld, vxCount, vzCount, 0, true, false, skirtBottomY);         // South z=0
            EmitBorderSkirtEdge(verts, uv0s, uv1s, uv2s, terrainTris, gridWorld, vxCount, vzCount, vzCount - 1, true, true, skirtBottomY); // North z=maxZ
            EmitBorderSkirtEdge(verts, uv0s, uv1s, uv2s, terrainTris, gridWorld, vxCount, vzCount, 0, false, true, skirtBottomY);         // West x=-halfX
            EmitBorderSkirtEdge(verts, uv0s, uv1s, uv2s, terrainTris, gridWorld, vxCount, vzCount, vxCount - 1, false, false, skirtBottomY); // East x=+halfX

            var normalsList = new List<Vector3>(verts.Count);
            for (int i = 0; i < verts.Count; i++) normalsList.Add(Vector3.up);

            // Compute smooth terrain normals first, then append crisp flat-shaded embedded stair beams on submesh 1
            var tempTerrainMesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            tempTerrainMesh.SetVertices(verts);
            tempTerrainMesh.SetTriangles(terrainTris, 0);
            tempTerrainMesh.RecalculateNormals();
            var computedNormals = tempTerrainMesh.normals;
            for (int i = 0; i < computedNormals.Length; i++)
                normalsList[i] = computedNormals[i];
            Object.DestroyImmediate(tempTerrainMesh);

            // 3. Continuous seamless full-width stair flights along contiguous 'S' runs (zero center seam!)
            for (int gz = 0; gz < plan.depth; gz++)
            {
                int gx = 0;
                while (gx < plan.width)
                {
                    if (plan.GetSurface(gx, gz) != 'S')
                    {
                        gx++;
                        continue;
                    }
                    int gxStart = gx;
                    while (gx + 1 < plan.width && plan.GetSurface(gx + 1, gz) == 'S')
                        gx++;
                    int gxEnd = gx;

                    float x0 = -halfX + gxStart * cs;
                    float x1 = -halfX + (gxEnd + 1) * cs;
                    float z0 = gz * cs;
                    float z1 = z0 + cs;
                    float yLow = plan.GetLevel(gxStart, gz) * th;
                    float yHigh = (gz + 1 < plan.depth ? plan.GetLevel(gxStart, gz + 1) : plan.GetLevel(gxStart, gz) + 1) * th;
                    EmitContinuousStairFlight(verts, normalsList, uv0s, uv1s, uv2s, stairTris, gxStart, gz, x0, x1, z0, z1, yLow, yHigh);
                    gx++;
                }
            }

            // (Stone parapet teeth omitted for organic forest homestead clearing)

            while (uv3s.Count < verts.Count)
                uv3s.Add(Vector2.zero);

            var mesh = new Mesh { name = $"{plan.roomId}_GridMesh", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(normalsList);
            mesh.SetUVs(0, uv0s);
            mesh.SetUVs(1, uv1s);
            mesh.SetUVs(2, uv2s);
            mesh.SetUVs(3, uv3s);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(terrainTris, 0);
            mesh.SetTriangles(stairTris, 1);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh = SaveOrReplaceAsset(mesh, GridMeshPath);

            var mats = new[] { BuildTerrainSplatMaterial(), BuildStairBeamsMaterial() };
            var meshGo = new GameObject("GridStageMesh");
            meshGo.transform.SetParent(geometryParent, false);
            meshGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = meshGo.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            var mc = meshGo.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;

            BuildWaterMesh(plan, waterParent);
            BuildOverheadLines(plan, overheadParent);
        }

        /// <summary>Matches the continuous subdivided terrain height at any world (wx, wz) for flush prop placement.</summary>
        public static float SampleTerrainHeight(GridRoomPlan plan, float wx, float wz)
        {
            float cs = GridRoomPlan.CellSize;
            float th = GridRoomPlan.TierHeight;
            float halfX = plan.width * cs * 0.5f;
            float gx = Mathf.Clamp((wx + halfX) / cs, 0f, plan.width - 0.001f);
            float gz = Mathf.Clamp(wz / cs, 0f, plan.depth - 0.001f);
            bool[,] mask = BuildBuildingMask(plan);
            return ComputeVertexHeight(plan, mask, Mathf.RoundToInt(gx * Subdiv), Mathf.RoundToInt(gz * Subdiv), gx, gz, th);
        }

        static bool[,] BuildBuildingMask(GridRoomPlan plan)
        {
            bool[,] mask = new bool[plan.width, plan.depth];
            foreach (var st in plan.structures)
            {
                if (st.role == "bridge") continue;
                for (int dz = 0; dz < st.gridD; dz++)
                for (int dx = 0; dx < st.gridW; dx++)
                {
                    int bx = st.gx + dx;
                    int bz = st.gz + dz;
                    if (bx >= 0 && bx < plan.width && bz >= 0 && bz < plan.depth)
                        mask[bx, bz] = true;
                }
            }
            return mask;
        }

        static bool IsNearRoadOrStructure(GridRoomPlan plan, bool[,] buildingMask, float gx, float gz)
        {
            int ix = Mathf.Clamp(Mathf.FloorToInt(gx), 0, plan.width - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(gz), 0, plan.depth - 1);
            for (int dz = -1; dz <= 0; dz++)
            for (int dx = -1; dx <= 0; dx++)
            {
                int cx = Mathf.Clamp(ix + dx, 0, plan.width - 1);
                int cz = Mathf.Clamp(iz + dz, 0, plan.depth - 1);
                if (buildingMask[cx, cz]) return true;
                char s = plan.GetSurface(cx, cz);
                if (s == 'C' || s == 'B' || s == 'S') return true;
            }
            return false;
        }

        static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-5f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public static bool TryGetTerraceRecessedHeight(GridRoomPlan plan, int gx, int gz, float th, out float recessedY)
        {
            recessedY = 0f;
            if (plan == null || plan.roomId != "Room01_HomeHomestead") return false;

            int lvl = plan.GetLevel(gx, gz);

            // Foreground right mound (gz=0..3, gx=17..25) is sculpted by Terrace_FG_RightMound
            if (gx >= 17 && gx <= 25 && gz >= 0 && gz <= 3 && lvl == 1)
            {
                recessedY = 0f;
                return true;
            }

            // Left forest bank (gx=0..4, gz=0..11) is sculpted by Terrace_LeftForest_Bank
            if (gx >= 0 && gx <= 4 && gz >= 0 && gz <= 11 && lvl == 1)
            {
                recessedY = 0f;
                return true;
            }

            // Center retaining shelf grass cells (gx=5..17, gz=8..10, 'G' only) are sculpted by Terrace_MidCenter_Shelf
            if (gx >= 5 && gx <= 17 && gz >= 8 && gz <= 10 && lvl == 1 && plan.GetSurface(gx, gz) == 'G')
            {
                recessedY = 0f;
                return true;
            }

            // Far-right step shoulder (gx=20..25, gz=7..9) is sculpted by Terrace_FarRight_Cliff
            if (gx >= 20 && gx <= 25 && gz >= 7 && gz <= 9 && lvl == 1)
            {
                recessedY = 0f;
                return true;
            }

            // Level 2 NW pine ridge & upper-right oak ridge are sculpted by EchoTerraceCliff formations
            if (lvl == 2)
            {
                recessedY = 1f * th;
                return true;
            }

            return false;
        }

        static float CellTargetHeight(GridRoomPlan plan, int gx, int gz, float th)
        {
            gx = Mathf.Clamp(gx, 0, plan.width - 1);
            gz = Mathf.Clamp(gz, 0, plan.depth - 1);
            if (TryGetTerraceRecessedHeight(plan, gx, gz, th, out float recessedY))
                return recessedY;

            float y = plan.GetLevel(gx, gz) * th;
            char surf = plan.GetSurface(gx, gz);
            if (surf == 'W') y -= 1.05f;
            return y;
        }

        static float ComputeVertexHeight(GridRoomPlan plan, bool[,] buildingMask, int vx, int vz, float gx, float gz, float th)
        {
            int c0x = Mathf.Clamp(Mathf.FloorToInt(gx - 0.001f), 0, plan.width - 1);
            int c1x = Mathf.Clamp(Mathf.FloorToInt(gx + 0.001f), 0, plan.width - 1);
            int c0z = Mathf.Clamp(Mathf.FloorToInt(gz - 0.001f), 0, plan.depth - 1);
            int c1z = Mathf.Clamp(Mathf.FloorToInt(gz + 0.001f), 0, plan.depth - 1);

            // Keep non-recessed building footprint vertices flat at base level so buildings never float or sink
            for (int dz = c0z; dz <= c1z; dz++)
            for (int dx = c0x; dx <= c1x; dx++)
            {
                if (buildingMask[dx, dz] && !TryGetTerraceRecessedHeight(plan, dx, dz, th, out _))
                    return plan.GetLevel(dx, dz) * th;
            }

            // Smooth recessed earthen ramp along 'S' cells so bare soil never pokes through solid overlapping stone steps
            int ix = Mathf.Clamp(Mathf.FloorToInt(gx), 0, plan.width - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(gz), 0, plan.depth - 1);
            if (plan.GetSurface(ix, iz) == 'S' || (c0z != c1z && plan.GetSurface(ix, c0z) == 'S'))
            {
                int sz = plan.GetSurface(ix, iz) == 'S' ? iz : c0z;
                float t = Mathf.Clamp01(gz - sz);
                float yLow = plan.GetLevel(ix, sz) * th;
                float yHigh = (sz + 1 < plan.depth ? plan.GetLevel(ix, sz + 1) : plan.GetLevel(ix, sz) + 1) * th;
                float recess = (t > 0.08f && t < 0.92f) ? 0.10f * Mathf.Sin(t * Mathf.PI) : 0f;
                return Mathf.Lerp(yLow, yHigh, t) - recess;
            }

            // Subtle smooth curve perturbation breaks axis-aligned 2m grid terraces while preserving level plazas & bridges
            float wxWarp = gx, wzWarp = gz;
            if (!IsNearRoadOrStructure(plan, buildingMask, gx, gz))
            {
                wxWarp += Mathf.Sin(gz * 0.72f + 0.5f) * 0.34f;
                wzWarp += Mathf.Cos(gx * 0.54f - 0.3f) * 0.30f;
            }

            int fx = Mathf.Clamp(Mathf.FloorToInt(wxWarp), 0, plan.width - 1);
            int fz = Mathf.Clamp(Mathf.FloorToInt(wzWarp), 0, plan.depth - 1);
            float tx = Mathf.Clamp01(wxWarp - fx);
            float tz = Mathf.Clamp01(wzWarp - fz);
            int nx = Mathf.Clamp(fx + 1, 0, plan.width - 1);
            int nz = Mathf.Clamp(fz + 1, 0, plan.depth - 1);

            float h00 = CellTargetHeight(plan, fx, fz, th);
            float h10 = CellTargetHeight(plan, nx, fz, th);
            float h01 = CellTargetHeight(plan, fx, nz, th);
            float h11 = CellTargetHeight(plan, nx, nz, th);
            float y = Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);

            // Subtle organic turf micro-undulation (±0.04m) on flat grass interiors only
            bool allGrass = plan.GetSurface(ix, iz) == 'G';
            if (allGrass && gx > 0.6f && gx < plan.width - 0.6f && gz > 0.6f && gz < plan.depth - 0.6f)
            {
                int h = (vx * 374761393) ^ (vz * 668265263) ^ (plan.seed * 1274126177);
                y += (((h & 0xFF) / 255f) - 0.5f) * 0.08f;
            }
            return y;
        }

        static void ComputeVertexSplatWeights(GridRoomPlan plan, int vx, int vz, float gx, float gz, out Vector2 uv1, out Vector2 uv2)
        {
            // Organic sinuous coordinate warp breaks straight 2m grid silhouettes on curved plazas & paths
            float ogx = gx + Mathf.Sin(gz * 0.85f + 0.4f) * 0.52f + Mathf.Cos(gx * 0.45f) * 0.22f;
            float ogz = gz + Mathf.Cos(gx * 0.62f - 0.5f) * 0.58f + Mathf.Sin(gz * 0.50f) * 0.20f;
            int cx = Mathf.Clamp(Mathf.RoundToInt(ogx - 0.5f), 0, plan.width - 1);
            int cz = Mathf.Clamp(Mathf.RoundToInt(ogz - 0.5f), 0, plan.depth - 1);

            float roadSum = 0f, dirtSum = 0f, mossSum = 0f, templeSum = 0f, cliffSum = 0f, totalW = 0f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = Mathf.Clamp(cx + dx, 0, plan.width - 1);
                int nz = Mathf.Clamp(cz + dz, 0, plan.depth - 1);
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                float k = dist < 0.1f ? 2.4f : (dist < 1.1f ? 1.0f : 0.40f);
                char s = plan.GetSurface(nx, nz);

                if (s == 'C' || s == 'B') roadSum += k;
                else if (s == 'D') dirtSum += k;
                else if (s == 'S')
                {
                    roadSum += k * 0.55f;
                    templeSum += k * 0.45f;
                }
                else if (s == 'W')
                {
                    mossSum += k * 0.45f;
                    cliffSum += k * 0.55f;
                }

                // Moss along terrace contours
                if (s == 'G' && dist < 1.1f)
                {
                    int l0 = plan.GetLevel(cx, cz);
                    int l1 = plan.GetLevel(nx, nz);
                    if (l0 != l1) mossSum += k * 0.45f;
                }

                totalW += k;
            }

            int hn = (vx * 1103515245) ^ (vz * 12345) ^ plan.seed;
            float noise = (((hn >> 8) & 0xFF) / 255f - 0.5f) * 0.22f;

            float wRoad = Mathf.Clamp01(roadSum / totalW + (roadSum > 0.01f ? noise * 0.55f : 0f));
            float wDirt = Mathf.Clamp01(dirtSum / totalW + (dirtSum > 0.01f ? noise * 0.45f : 0f));
            float wMoss = Mathf.Clamp01(mossSum / totalW);
            float wTemple = Mathf.Clamp01(templeSum / totalW);
            float wCliff = Mathf.Clamp01(cliffSum / totalW);

            uv1 = new Vector2(wRoad, wDirt);
            uv2 = new Vector2(wTemple > wMoss ? -wTemple : wMoss, wCliff);
        }

        static void EmitBorderSkirtEdge(
            List<Vector3> verts, List<Vector2> uv0s, List<Vector2> uv1s, List<Vector2> uv2s, List<int> tris,
            Vector3[,] gridWorld, int vxCount, int vzCount, int fixedIdx, bool alongX, bool flipWinding, float bottomY)
        {
            int count = alongX ? vxCount : vzCount;
            int startIdx = verts.Count;

            for (int k = 0; k < count; k++)
            {
                Vector3 top = alongX ? gridWorld[k, fixedIdx] : gridWorld[fixedIdx, k];
                Vector3 bot = new Vector3(top.x, bottomY, top.z);

                verts.Add(top);
                uv0s.Add(new Vector2(top.x * 0.25f, top.y * 0.25f));
                uv1s.Add(Vector2.zero);
                uv2s.Add(new Vector2(0f, 1f)); // Full cliff rock on perimeter edge skirt

                verts.Add(bot);
                uv0s.Add(new Vector2(bot.x * 0.25f, bot.y * 0.25f));
                uv1s.Add(Vector2.zero);
                uv2s.Add(new Vector2(0f, 1f));
            }

            for (int k = 0; k < count - 1; k++)
            {
                int t0 = startIdx + k * 2;
                int b0 = t0 + 1;
                int t1 = t0 + 2;
                int b1 = t0 + 3;
                if (flipWinding)
                {
                    tris.Add(t0); tris.Add(t1); tris.Add(b1);
                    tris.Add(t0); tris.Add(b1); tris.Add(b0);
                }
                else
                {
                    tris.Add(t0); tris.Add(b1); tris.Add(t1);
                    tris.Add(t0); tris.Add(b0); tris.Add(b1);
                }
            }
        }

        /// <summary>Emits 4 solid, overlapping, staggered & beveled Octopath-style flagstone steps with organic flare and bow.</summary>
        static void EmitContinuousStairFlight(
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uv0s, List<Vector2> uv1s, List<Vector2> uv2s, List<int> tris,
            int gxStart, int gz, float x0, float x1, float z0, float z1, float yLow, float yHigh)
        {
            const int steps = 4;
            float zRunStart = z0 - 0.35f;
            float zRunEnd = z1 + 0.35f;
            float stepRise = (yHigh - yLow) / steps;
            float stepRun = (zRunEnd - zRunStart) / steps;

            float[][] rowSplits =
            {
                new[] { 0f, 0.23f, 0.51f, 0.77f, 1f },
                new[] { 0f, 0.19f, 0.44f, 0.72f, 1f },
                new[] { 0f, 0.27f, 0.56f, 0.81f, 1f },
                new[] { 0f, 0.21f, 0.48f, 0.75f, 1f },
            };

            for (int i = 0; i < steps; i++)
            {
                float flare = (1f - i / (float)(steps - 1)) * 0.24f;
                float xRow0 = x0 - flare;
                float xRow1 = x1 + flare;
                float rowSpan = xRow1 - xRow0;

                float yTopBase = yLow + (i + 1) * stepRise;
                float yBot = yLow + i * stepRise - 0.14f;
                float zFrontBase = zRunStart + i * stepRun;
                float zBack = (i == steps - 1) ? zRunEnd + 0.12f : zRunStart + (i + 1) * stepRun + 0.16f;

                float[] splits = rowSplits[i % rowSplits.Length];
                for (int s = 0; s < splits.Length - 1; s++)
                {
                    int h = (gxStart * 131 + gz * 47 + i * 73 + s * 29) & 0xFF;
                    float jy = ((h & 7) - 3.5f) * 0.0034f;       // ±0.012m height variation
                    float jz = (((h >> 3) & 7) - 3.5f) * 0.010f; // ±0.035m overhang variation

                    float midNorm = (splits[s] + splits[s + 1]) * 0.5f;
                    float cxNorm = Mathf.Abs(midNorm - 0.5f) * 2f;
                    float bow = 0.10f * (1f - cxNorm * cxNorm);

                    float sx0 = xRow0 + splits[s] * rowSpan + (s == 0 ? 0f : 0.0125f);
                    float sx1 = xRow0 + splits[s + 1] * rowSpan - (s == splits.Length - 2 ? 0f : 0.0125f);
                    float szFront = zFrontBase - bow + jz;
                    float syTop = yTopBase + jy;

                    AddBeveledStoneSlab(verts, norms, uv0s, uv1s, uv2s, tris, sx0, sx1, yBot, syTop, szFront, zBack, s);
                }
            }
        }

        static void EmitStoneParapetSegments(
            GridRoomPlan plan,
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uv0s, List<Vector2> uv1s, List<Vector2> uv2s, List<int> tris)
        {
            // Curving broken low stone parapet walls along overlook rim (broken masonry teeth like OT2!)
            (float wx, float wz, float w, float h, float d)[] blocks =
            {
                (-3.4f, 17.6f, 1.35f, 0.56f, 0.42f),
                (-1.9f, 17.8f, 1.15f, 0.42f, 0.40f),
                (-0.6f, 17.7f, 0.85f, 0.62f, 0.44f),
                ( 2.8f, 17.3f, 1.05f, 0.48f, 0.40f),
                ( 6.6f, 17.1f, 1.30f, 0.58f, 0.42f),
                ( 8.0f, 16.7f, 1.10f, 0.44f, 0.40f),
                ( 9.2f, 15.9f, 0.90f, 0.60f, 0.42f),
                // Low broken stone curbs bordering the curving south foreground road edge
                (-9.2f,  7.1f, 1.65f, 0.32f, 0.36f),
                (-7.4f,  6.9f, 1.25f, 0.28f, 0.34f),
                ( 3.2f,  7.0f, 1.45f, 0.30f, 0.34f),
                ( 4.9f,  7.4f, 1.15f, 0.26f, 0.32f),
            };
            for (int i = 0; i < blocks.Length; i++)
            {
                var b = blocks[i];
                float baseY = SampleTerrainHeight(plan, b.wx, b.wz);
                AddBeveledStoneSlab(verts, norms, uv0s, uv1s, uv2s, tris,
                    b.wx - b.w * 0.5f, b.wx + b.w * 0.5f,
                    baseY - 0.18f, baseY + b.h,
                    b.wz - b.d * 0.5f, b.wz + b.d * 0.5f,
                    i);
            }
        }

        static void AddBeveledStoneSlab(
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uv0s, List<Vector2> uv1s, List<Vector2> uv2s, List<int> tris,
            float x0, float x1, float yBot, float yTop, float zFront, float zBack, int slabIdx)
        {
            const float bevel = 0.045f;
            const float sideBevel = 0.03f;
            float u0 = (slabIdx * 0.27f) % 1f;
            float u1 = u0 + Mathf.Max(0.25f, (x1 - x0) * 0.35f);
            float dUv = Mathf.Max(0.25f, (zBack - zFront) * 0.35f);
            float yBevel = yTop - bevel;
            float zBevel = zFront + bevel;

            // Front vertical riser (v: 0.00 -> 0.40)
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x0, yBot, zFront), new Vector3(x1, yBot, zFront),
                new Vector3(x1, yBevel, zFront), new Vector3(x0, yBevel, zFront),
                new Vector2(u0, 0.00f), new Vector2(u1, 0.00f), new Vector2(u1, 0.40f), new Vector2(u0, 0.40f),
                Vector3.back);

            // Front-top 45° beveled nosing lip (v: 0.40 -> 0.52)
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x0, yBevel, zFront), new Vector3(x1, yBevel, zFront),
                new Vector3(x1 - sideBevel, yTop, zBevel), new Vector3(x0 + sideBevel, yTop, zBevel),
                new Vector2(u0, 0.40f), new Vector2(u1, 0.40f), new Vector2(u1, 0.52f), new Vector2(u0, 0.52f),
                new Vector3(0f, 1f, -1f).normalized);

            // Wide flat sunlit top tread (v: 0.52 -> 0.98)
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x0 + sideBevel, yTop, zBevel), new Vector3(x1 - sideBevel, yTop, zBevel),
                new Vector3(x1 - sideBevel, yTop, zBack), new Vector3(x0 + sideBevel, yTop, zBack),
                new Vector2(u0, 0.52f), new Vector2(u1, 0.52f), new Vector2(u1, 0.98f), new Vector2(u0, 0.98f),
                Vector3.up);

            // Left vertical side & top-left chamfer (v: 0.05 -> 0.45)
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x0, yBot, zBack), new Vector3(x0, yBot, zFront),
                new Vector3(x0, yBevel, zFront), new Vector3(x0, yBevel, zBack),
                new Vector2(0f, 0.05f), new Vector2(dUv, 0.05f), new Vector2(dUv, 0.42f), new Vector2(0f, 0.42f),
                Vector3.left);
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x0, yBevel, zBack), new Vector3(x0, yBevel, zFront),
                new Vector3(x0 + sideBevel, yTop, zBevel), new Vector3(x0 + sideBevel, yTop, zBack),
                new Vector2(0f, 0.40f), new Vector2(dUv, 0.40f), new Vector2(dUv, 0.50f), new Vector2(0f, 0.50f),
                new Vector3(-1f, 1f, 0f).normalized);

            // Right vertical side & top-right chamfer (v: 0.05 -> 0.45)
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x1, yBot, zFront), new Vector3(x1, yBot, zBack),
                new Vector3(x1, yBevel, zBack), new Vector3(x1, yBevel, zFront),
                new Vector2(0f, 0.05f), new Vector2(dUv, 0.05f), new Vector2(dUv, 0.42f), new Vector2(0f, 0.42f),
                Vector3.right);
            AddQuadUV(verts, norms, uv0s, uv1s, uv2s, tris,
                new Vector3(x1, yBevel, zFront), new Vector3(x1, yBevel, zBack),
                new Vector3(x1 - sideBevel, yTop, zBack), new Vector3(x1 - sideBevel, yTop, zBevel),
                new Vector2(0f, 0.40f), new Vector2(dUv, 0.40f), new Vector2(dUv, 0.50f), new Vector2(0f, 0.50f),
                new Vector3(1f, 1f, 0f).normalized);
        }

        static void AddQuadUV(
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uv0s, List<Vector2> uv1s, List<Vector2> uv2s, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
            Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, Vector3 n)
        {
            int idx = verts.Count;
            verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
            norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
            uv0s.Add(uv0); uv0s.Add(uv1); uv0s.Add(uv2); uv0s.Add(uv3);
            for (int i = 0; i < 4; i++) { uv1s.Add(Vector2.zero); uv2s.Add(Vector2.zero); }
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
            tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
        }

        static void AddFlatQuad(
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uv0s, List<Vector2> uv1s, List<Vector2> uv2s, List<int> tris,
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n, float uvScale)
        {
            int idx = verts.Count;
            verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
            norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
            float w = Vector3.Distance(p0, p1) * uvScale;
            float h = Vector3.Distance(p0, p3) * uvScale;
            uv0s.Add(new Vector2(0f, 0f));
            uv0s.Add(new Vector2(w, 0f));
            uv0s.Add(new Vector2(w, h));
            uv0s.Add(new Vector2(0f, h));
            for (int i = 0; i < 4; i++) { uv1s.Add(Vector2.zero); uv2s.Add(Vector2.zero); }
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
            tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
        }

        static Material BuildTerrainSplatMaterial()
        {
            var splatSh = Shader.Find("Echo/TerraceSplatLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(TerrainMatPath);
            if (!mat || mat.shader != splatSh)
            {
                if (mat) AssetDatabase.DeleteAsset(TerrainMatPath);
                mat = new Material(splatSh) { name = "Room01_TerraceSplatMat" };
                AssetDatabase.CreateAsset(mat, TerrainMatPath);
            }

            if (splatSh != null && splatSh.name == "Echo/TerraceSplatLit")
            {
                mat.SetTexture("_GrassMap", Resources.Load<Texture2D>("EchoGround/grass_d"));
                mat.SetTexture("_GrassBump", Resources.Load<Texture2D>("EchoGround/grass_n"));
                mat.SetTexture("_CobbleMap", Resources.Load<Texture2D>("EchoGround/rustic_moss_brick_d"));
                mat.SetTexture("_CobbleBump", Resources.Load<Texture2D>("EchoGround/rustic_moss_brick_n"));
                mat.SetTexture("_DirtMap", Resources.Load<Texture2D>("EchoGround/soil_earthy_mottled_d"));
                mat.SetTexture("_DirtBump", Resources.Load<Texture2D>("EchoGround/soil_earthy_mottled_n"));
                mat.SetTexture("_SoilMap", Resources.Load<Texture2D>("EchoGround/moss_d"));
                mat.SetTexture("_SoilBump", Resources.Load<Texture2D>("EchoGround/moss_n"));
                mat.SetTexture("_TempleMap", Resources.Load<Texture2D>("EchoGround/rustic_moss_brick_d"));
                mat.SetTexture("_TempleBump", Resources.Load<Texture2D>("EchoGround/rustic_moss_brick_n"));
                mat.SetTexture("_CliffMap", Resources.Load<Texture2D>("EchoGround/cliff_d"));
                mat.SetTexture("_CliffBump", Resources.Load<Texture2D>("EchoGround/cliff_n"));
                mat.SetTexture("_BoulderMap", Resources.Load<Texture2D>("EchoGround/boulder_d"));
                mat.SetTexture("_BoulderBump", Resources.Load<Texture2D>("EchoGround/boulder_n"));
                mat.SetTexture("_GravelMap", Resources.Load<Texture2D>("EchoGround/soil_earthy_mottled_d"));
                mat.SetTexture("_GravelBump", Resources.Load<Texture2D>("EchoGround/soil_earthy_mottled_n"));
                mat.SetFloat("_BumpStrength", 1.0f);
                mat.SetFloat("_CliffBumpStrength", 1.15f);
                mat.SetFloat("_CobbleScale", 2.1f);
                mat.SetFloat("_GrassScale", 3.2f);
                mat.SetFloat("_DirtScale", 3.2f);
                mat.SetFloat("_CobbleMacro", 0.0f);
                mat.SetFloat("_CliffScale", 2.8f);
                mat.SetFloat("_CliffSlopeMin", 0.22f);
                mat.SetFloat("_CliffSlopeMax", 0.50f);
                mat.SetFloat("_SlopeSoilBlend", 0.85f);
                mat.SetFloat("_StandardRoadTex", 1.0f);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material BuildStairBeamsMaterial()
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(StairMatPath);
            if (!mat || mat.shader != sh)
            {
                if (mat) AssetDatabase.DeleteAsset(StairMatPath);
                mat = new Material(sh) { name = "Room01_StairBeamsMat" };
                AssetDatabase.CreateAsset(mat, StairMatPath);
            }

            var diff = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GridRoomHeroBuildingBuilder.HeroTexDir}/hero_stair_stone_d.png")
                    ?? Resources.Load<Texture2D>("EchoGround/steps_flagstone_d");
            var norm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GridRoomHeroBuildingBuilder.HeroTexDir}/hero_stair_stone_n.png")
                    ?? Resources.Load<Texture2D>("EchoGround/steps_flagstone_n");
            if (diff) mat.SetTexture("_BaseMap", diff);
            if (norm)
            {
                mat.SetTexture("_BumpMap", norm);
                mat.SetFloat("_BumpScale", 0.65f);
                mat.EnableKeyword("_NORMALMAP");
            }
            mat.SetColor("_BaseColor", new Color(0.84f, 0.80f, 0.74f));
            mat.SetFloat("_Smoothness", 0.18f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static void BuildWaterMesh(GridRoomPlan plan, Transform parent)
        {
            float cs = GridRoomPlan.CellSize;
            float th = GridRoomPlan.TierHeight;
            float halfX = plan.width * cs * 0.5f;

            // Collect per-row creek centerline X & level from 'W'/'B' cells
            var rowZ = new List<int>();
            var rowX = new List<float>();
            var rowY = new List<float>();

            for (int gz = 0; gz < plan.depth; gz++)
            {
                float sumX = 0f, sumY = 0f;
                int count = 0;
                for (int gx = 0; gx < plan.width; gx++)
                {
                    char s = plan.GetSurface(gx, gz);
                    if (s != 'W' && s != 'B') continue;
                    sumX += -halfX + (gx + 0.5f) * cs;
                    sumY += plan.GetLevel(gx, gz) * th - 0.24f;
                    count++;
                }
                if (count > 0)
                {
                    rowZ.Add(gz);
                    rowX.Add(sumX / count);
                    rowY.Add(sumY / count);
                }
            }

            if (rowZ.Count < 2) return;

            // 2 passes of 3-tap smoothing so creek ribbon flows organically without 90-deg grid notches
            for (int pass = 0; pass < 2; pass++)
            {
                var smoothed = new float[rowX.Count];
                for (int i = 0; i < rowX.Count; i++)
                {
                    float prev = rowX[Mathf.Max(0, i - 1)];
                    float curr = rowX[i];
                    float next = rowX[Mathf.Min(rowX.Count - 1, i + 1)];
                    smoothed[i] = (prev + 2f * curr + next) * 0.25f;
                }
                for (int i = 0; i < rowX.Count; i++) rowX[i] = smoothed[i];
            }

            // Resample smoothly every 0.5m along Z from creek south exit up to bridge & rock cascade (stop before gorge plunge at gz=11)
            float zStart = rowZ[0] * cs;
            float zEnd = Mathf.Min((rowZ[rowZ.Count - 1] + 1) * cs, 10.5f * cs);
            int samples = Mathf.Max(2, Mathf.RoundToInt((zEnd - zStart) / 0.5f) + 1);
            const float halfWidth = 2.35f;

            var verts = new List<Vector3>(samples * 2);
            var uvs = new List<Vector2>(samples * 2);
            var tris = new List<int>((samples - 1) * 6);
            float along = 0f;
            Vector2 prevCenter = Vector2.zero;

            for (int s = 0; s < samples; s++)
            {
                float z = Mathf.Lerp(zStart, zEnd, s / (float)(samples - 1));
                float gzFloat = z / cs - 0.5f;
                int i0 = Mathf.Clamp(Mathf.FloorToInt(gzFloat - rowZ[0]), 0, rowX.Count - 1);
                int i1 = Mathf.Clamp(i0 + 1, 0, rowX.Count - 1);
                float t = Mathf.Clamp01(gzFloat - (rowZ[0] + i0));
                float cx = Mathf.Lerp(rowX[i0], rowX[i1], t);
                float cy = Mathf.Lerp(rowY[i0], rowY[i1], t);

                Vector2 curCenter = new Vector2(cx, z);
                if (s > 0) along += Vector2.Distance(prevCenter, curCenter);
                prevCenter = curCenter;

                float lx = Mathf.Clamp(cx - halfWidth, -halfX, halfX);
                float rx = Mathf.Clamp(cx + halfWidth, -halfX, halfX);

                verts.Add(new Vector3(lx, cy, z));
                verts.Add(new Vector3(rx, cy, z));
                uvs.Add(new Vector2(0f, along * 0.25f));
                uvs.Add(new Vector2(1f, along * 0.25f));

                if (s > 0)
                {
                    int b = s * 2;
                    tris.Add(b - 2); tris.Add(b); tris.Add(b - 1);
                    tris.Add(b - 1); tris.Add(b); tris.Add(b + 1);
                }
            }

            var mesh = new Mesh { name = $"{plan.roomId}_WaterMesh" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh = SaveOrReplaceAsset(mesh, WaterMeshPath);

            var echoRiver = Shader.Find("Echo/River");
            var shader = echoRiver != null ? echoRiver : (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            var mat = AssetDatabase.LoadAssetAtPath<Material>(WaterMatPath);
            if (!mat || mat.shader != shader)
            {
                if (mat) AssetDatabase.DeleteAsset(WaterMatPath);
                mat = new Material(shader) { name = "Room01_WaterMat" };
                AssetDatabase.CreateAsset(mat, WaterMatPath);
            }

            if (echoRiver != null && mat.shader == echoRiver)
            {
                mat.SetFloat("_WaterMode", 0f);
                mat.SetColor("_Shallow", new Color(0.72f, 0.80f, 0.68f, 1f));
                mat.SetColor("_Deep", new Color(0.02f, 0.065f, 0.055f, 1f));
                mat.SetColor("_Absorb", new Color(1.6f, 0.75f, 0.8f, 1f));
                mat.SetColor("_Sky", new Color(0.22f, 0.30f, 0.36f, 1f));
                mat.SetColor("_SkyLow", new Color(0.28f, 0.34f, 0.32f, 1f));
                mat.SetColor("_BankShade", new Color(0.07f, 0.11f, 0.06f, 1f));
                mat.SetFloat("_FoamWidth", 0.16f);
                mat.SetFloat("_Refract", 1f);
                mat.SetFloat("_Ripple", 0.10f);
                mat.SetFloat("_Murk", 0.25f);
                mat.SetFloat("_Flow", 1f);
                mat.SetFloat("_GlintBoost", 1.25f);
            }
            EditorUtility.SetDirty(mat);

            var go = new GameObject("SuburbCreek_Water");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
            var wb = go.AddComponent<EchoDemo.Water.EchoWaterBody>();
            wb.shapeMode = EchoDemo.Water.EchoWaterBody.WaterShapeMode.CustomMesh;
            wb.materialOverride = mat;
            wb.receiveShadows = true;
        }

        /// <summary>Builds the deep river gorge, sunlit far valley bench, winding country road, and layered
        /// mountain backdrop outside the walkable Room 01 edge so camera overlook vistas have true 3D depth & parallax.</summary>
        public static void BuildDistantValleyVista(GridRoomPlan plan, Transform vistaParent, Transform waterParent)
        {
            const float xMin = -78f, xMax = 78f;
            const float zMin = 24f, zMax = 144f;
            const float step = 2.0f;
            int nx = Mathf.RoundToInt((xMax - xMin) / step) + 1;
            int nz = Mathf.RoundToInt((zMax - zMin) / step) + 1;

            var verts = new List<Vector3>(nx * nz);
            var uv0s = new List<Vector2>(nx * nz);
            var uv1s = new List<Vector2>(nx * nz);
            var uv2s = new List<Vector2>(nx * nz);
            var uv3s = new List<Vector2>(nx * nz);
            var tris = new List<int>((nx - 1) * (nz - 1) * 6);

            bool useRoadSpline = plan.roomId == "Room01_HomeHomestead";
            float vistaArcBase = 0f;
            if (useRoadSpline)
            {
                var roomPoly = BuildRoom01RoadPolyline();
                SampleRoadPolyline(roomPoly, new Vector2(-2.0f, 36.0f), out _, out vistaArcBase, out _, out _);
            }

            for (int iz = 0; iz < nz; iz++)
            for (int ix = 0; ix < nx; ix++)
            {
                float wx = xMin + ix * step;
                float wz = zMin + iz * step;
                SampleDistantValleyTerrain(wx, wz, out float wy, out Vector2 u1, out Vector2 u2);
                verts.Add(new Vector3(wx, wy, wz));
                if (useRoadSpline)
                {
                    float roadX = -2.0f + Mathf.Sin((wz - 36f) * 0.11f) * 2.8f - (wz - 36f) * 0.06f;
                    float dRoadX = Mathf.Cos((wz - 36f) * 0.11f) * (2.8f * 0.11f) - 0.06f;
                    Vector2 fwd = new Vector2(dRoadX, 1f).normalized;
                    Vector2 right = new Vector2(fwd.y, -fwd.x);
                    float signedDist = Vector2.Dot(new Vector2(wx - roadX, 0f), right);
                    float arcLen = vistaArcBase + (wz - 36f) * 1.04f;
                    uv0s.Add(new Vector2(signedDist, arcLen));
                    uv3s.Add(fwd);
                }
                else
                {
                    uv0s.Add(new Vector2(wx * 0.25f, wz * 0.25f));
                    uv3s.Add(Vector2.zero);
                }
                uv1s.Add(u1);
                uv2s.Add(u2);
            }

            for (int iz = 0; iz < nz - 1; iz++)
            for (int ix = 0; ix < nx - 1; ix++)
            {
                int i00 = iz * nx + ix;
                int i10 = i00 + 1;
                int i01 = i00 + nx;
                int i11 = i01 + 1;
                if (((ix + iz) & 1) == 0)
                {
                    tris.Add(i00); tris.Add(i01); tris.Add(i11);
                    tris.Add(i00); tris.Add(i11); tris.Add(i10);
                }
                else
                {
                    tris.Add(i00); tris.Add(i01); tris.Add(i10);
                    tris.Add(i10); tris.Add(i01); tris.Add(i11);
                }
            }

            var vistaMesh = new Mesh { name = $"{plan.roomId}_DistantVistaMesh", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            vistaMesh.SetVertices(verts);
            vistaMesh.SetUVs(0, uv0s);
            vistaMesh.SetUVs(1, uv1s);
            vistaMesh.SetUVs(2, uv2s);
            vistaMesh.SetUVs(3, uv3s);
            vistaMesh.SetTriangles(tris, 0);
            vistaMesh.RecalculateNormals();
            vistaMesh.RecalculateBounds();
            vistaMesh.RecalculateTangents();
            vistaMesh = SaveOrReplaceAsset(vistaMesh, VistaMeshPath);

            var vistaMat = AssetDatabase.LoadAssetAtPath<Material>(TerrainMatPath) ?? BuildTerrainSplatMaterial();
            var vistaGo = new GameObject("DistantValleyTerrain");
            vistaGo.transform.SetParent(vistaParent, false);
            vistaGo.AddComponent<MeshFilter>().sharedMesh = vistaMesh;
            var mr = vistaGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = vistaMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        public static float SampleDistantValleyHeight(float wx, float wz)
        {
            SampleDistantValleyTerrain(wx, wz, out float y, out _, out _);
            return y;
        }

        static void SampleDistantValleyTerrain(float wx, float wz, out float wy, out Vector2 uv1, out Vector2 uv2)
        {
            // Gentle rolling sunlit forest meadow & layered wooded foothills (no canyon/river)
            float meadowWave = Mathf.Sin(wx * 0.075f + 0.4f) * 0.55f + Mathf.Cos(wz * 0.085f) * 0.40f;
            float sideRise = SmoothStep01(9.0f, 24.0f, Mathf.Abs(wx)) * 1.35f;
            float baseH = 1.15f + meadowWave + sideRise;

            // Layered misty foothills climbing gently along Z=72..144m to seal the upper horizon
            float ridgeT = SmoothStep01(72f, 140f, wz);
            float ridgeWave = Mathf.Sin(wx * 0.055f - 0.6f) * 2.8f + Mathf.Cos(wx * 0.10f + wz * 0.03f) * 1.6f;
            float gladeDip = 1f - 0.30f * Mathf.Exp(-Mathf.Pow((wx + 2f) / 16f, 2f));
            baseH += ridgeT * ridgeT * (16.5f + ridgeWave) * gladeDip;

            // Keep strictly submerged underneath Room01 walkable footprint so there is zero Z-fighting overlap
            if (Mathf.Abs(wx) <= 27.2f && wz <= 36.6f)
            {
                float seamBlend = SmoothStep01(34.6f, 36.6f, wz);
                baseH = Mathf.Lerp(-2.6f, baseH, seamBlend);
            }

            wy = baseH;

            // Soft winding continuation of center dirt trail into distant meadow glade
            float roadX = -2.0f + Mathf.Sin((wz - 36f) * 0.11f) * 2.8f - (wz - 36f) * 0.06f;
            float distRoad = Mathf.Abs(wx - roadX);
            float trailFade = SmoothStep01(34.5f, 37.5f, wz) * (1f - SmoothStep01(68f, 88f, wz));
            float roadW = (1f - SmoothStep01(1.3f, 3.0f, distRoad)) * trailFade;

            float rockW = Mathf.Clamp01(SmoothStep01(95f, 132f, wz) * 0.25f);
            float mossW = Mathf.Clamp01(sideRise * 0.35f + SmoothStep01(64f, 100f, wz) * 0.30f);
            uv1 = new Vector2(0f, roadW * 0.90f);
            uv2 = new Vector2(mossW, rockW);
        }

        static void BuildOverheadLines(GridRoomPlan plan, Transform parent)
        {
            // Intentionally omitted for clean OT2 visual clarity (no glaring white triangular pennants).
            return;
        }

        static void BuildOverheadLines_Legacy(GridRoomPlan plan, Transform parent)
        {
            if (plan.overheadLines == null || plan.overheadLines.Count == 0) return;

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color32>();
            var tris = new List<int>();

            Color32[] flagPalette =
            {
                new Color32(168, 72, 54, 255),
                new Color32(182, 148, 74, 255),
                new Color32(62, 108, 138, 255),
                new Color32(175, 166, 148, 255),
            };

            foreach (var line in plan.overheadLines)
            {
                Vector3 a = plan.GridToWorld(line.ax, line.az) + Vector3.up * line.ayOffset;
                Vector3 b = plan.GridToWorld(line.bx, line.bz) + Vector3.up * line.byOffset;
                const int segs = 12;
                float sag = 0.42f;

                Vector3 prev = a;
                for (int s = 1; s <= segs; s++)
                {
                    float t = s / (float)segs;
                    Vector3 cur = Vector3.Lerp(a, b, t) - Vector3.up * (4f * sag * t * (1f - t));
                    EmitCordSegment(verts, norms, cols, tris, prev, cur, 0.025f, new Color32(52, 40, 30, 255));

                    if (line.hasPennants && s < segs)
                    {
                        Vector3 mid = (prev + cur) * 0.5f;
                        Vector3 dir = (cur - prev).normalized;
                        Vector3 p0 = mid - dir * 0.14f;
                        Vector3 p1 = mid + dir * 0.14f;
                        Vector3 pTip = mid - Vector3.up * 0.34f + Vector3.back * 0.05f;
                        int fi = verts.Count;
                        Color32 fc = flagPalette[s % flagPalette.Length];
                        verts.Add(p0); verts.Add(p1); verts.Add(pTip);
                        norms.Add(Vector3.back); norms.Add(Vector3.back); norms.Add(Vector3.back);
                        cols.Add(fc); cols.Add(fc); cols.Add(fc);
                        tris.Add(fi); tris.Add(fi + 1); tris.Add(fi + 2);
                        tris.Add(fi); tris.Add(fi + 2); tris.Add(fi + 1);
                    }
                    prev = cur;
                }
            }

            var mesh = new Mesh { name = $"{plan.roomId}_OverheadMesh" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh = SaveOrReplaceAsset(mesh, OverheadMeshPath);

            var sh = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(FlagMatPath);
            if (!mat)
            {
                mat = new Material(sh) { name = "Room01_OverheadMat" };
                AssetDatabase.CreateAsset(mat, FlagMatPath);
            }
            EditorUtility.SetDirty(mat);

            var go = new GameObject("Overhead_ClotheslinesAndPennants");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        static void EmitCordSegment(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> t, Vector3 a, Vector3 b, float r, Color32 col)
        {
            int i = v.Count;
            Vector3 up = Vector3.up * r;
            v.Add(a - up); v.Add(b - up); v.Add(b + up); v.Add(a + up);
            n.Add(Vector3.back); n.Add(Vector3.back); n.Add(Vector3.back); n.Add(Vector3.back);
            c.Add(col); c.Add(col); c.Add(col); c.Add(col);
            t.Add(i); t.Add(i + 2); t.Add(i + 1);
            t.Add(i); t.Add(i + 3); t.Add(i + 2);
        }

        static Mesh SaveOrReplaceAsset(Mesh mesh, string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(mesh, assetPath);
            return mesh;
        }

        struct RoadSample
        {
            public Vector2 pos;
            public Vector2 fwd;
            public float arcLen;
            public float halfWidth;
        }

        static List<RoadSample> cachedRoom01RoadPoly;

        public static bool TrySampleRoom01RoadSpline(Vector2 wpXZ, out float signedDist, out float arcLen, out float effHalfW)
        {
            if (cachedRoom01RoadPoly == null || cachedRoom01RoadPoly.Count < 2)
                cachedRoom01RoadPoly = BuildRoom01RoadPolyline();
            SampleRoadPolyline(cachedRoom01RoadPoly, wpXZ, out signedDist, out arcLen, out _, out float halfW);
            effHalfW = ComputeEffectiveRoadHalfWidth(halfW, arcLen);
            return true;
        }

        static float ComputeEffectiveRoadHalfWidth(float baseHalfW, float arcLen)
        {
            float patioFlare = 0.42f * Mathf.Exp(-Mathf.Pow((arcLen - 11.8f) / 3.0f, 2f));
            float stepFlare = 0.32f * Mathf.Exp(-Mathf.Pow((arcLen - 31.0f) / 2.6f, 2f));
            float edgeWobble = Mathf.Sin(arcLen * 0.65f + 0.4f) * 0.24f + Mathf.Cos(arcLen * 1.45f - 0.9f) * 0.14f;
            return Mathf.Max(0.72f, baseHalfW + patioFlare + stepFlare + edgeWobble);
        }

        static List<RoadSample> BuildRoom01RoadPolyline()
        {
            // Smooth Catmull-Rom centerline following south dirt entry -> homestead yard -> right stone steps -> north glade
            Vector3[] ctrl =
            {
                new Vector3(-10.2f, -2.0f, 1.25f),
                new Vector3(-10.0f,  1.5f, 1.25f),
                new Vector3( -9.0f,  5.5f, 1.32f),
                new Vector3( -7.8f,  8.8f, 1.48f),
                new Vector3( -3.5f,  9.8f, 1.48f),
                new Vector3(  2.5f,  9.9f, 1.45f),
                new Vector3(  8.5f, 10.7f, 1.42f),
                new Vector3( 11.8f, 12.6f, 1.38f),
                new Vector3( 12.0f, 15.2f, 1.35f),
                new Vector3(  9.4f, 17.6f, 1.26f),
                new Vector3(  4.8f, 19.6f, 1.22f),
                new Vector3(  0.6f, 22.6f, 1.20f),
                new Vector3( -1.4f, 26.8f, 1.18f),
                new Vector3( -2.0f, 32.0f, 1.18f),
                new Vector3( -2.0f, 38.0f, 1.18f),
            };

            const int subSteps = 12;
            var pts = new List<Vector2>(ctrl.Length * subSteps);
            var hws = new List<float>(ctrl.Length * subSteps);

            for (int seg = 0; seg < ctrl.Length - 1; seg++)
            {
                Vector3 p0 = ctrl[Mathf.Max(0, seg - 1)];
                Vector3 p1 = ctrl[seg];
                Vector3 p2 = ctrl[seg + 1];
                Vector3 p3 = ctrl[Mathf.Min(ctrl.Length - 1, seg + 2)];

                int startS = seg == 0 ? 0 : 1;
                for (int s = startS; s <= subSteps; s++)
                {
                    float t = s / (float)subSteps;
                    float t2 = t * t;
                    float t3 = t2 * t;
                    Vector3 q = 0.5f * (
                        (2f * p1) +
                        (-p0 + p2) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3
                    );
                    pts.Add(new Vector2(q.x, q.y));
                    hws.Add(q.z);
                }
            }

            var poly = new List<RoadSample>(pts.Count);
            float acc = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0) acc += Vector2.Distance(pts[i - 1], pts[i]);
                Vector2 dir = i == 0
                    ? (pts[1] - pts[0])
                    : (i == pts.Count - 1 ? (pts[i] - pts[i - 1]) : (pts[i + 1] - pts[i - 1]));
                if (dir.sqrMagnitude < 1e-6f) dir = Vector2.up;
                dir.Normalize();
                poly.Add(new RoadSample { pos = pts[i], fwd = dir, arcLen = acc, halfWidth = hws[i] });
            }
            return poly;
        }

        static void SampleRoadPolyline(List<RoadSample> poly, Vector2 wpXZ, out float signedDist, out float arcLen, out Vector2 fwd, out float halfWidth)
        {
            float bestDistSq = float.MaxValue;
            signedDist = 0f;
            arcLen = 0f;
            fwd = Vector2.up;
            halfWidth = 1.3f;

            for (int i = 0; i < poly.Count - 1; i++)
            {
                RoadSample a = poly[i];
                RoadSample b = poly[i + 1];
                Vector2 ab = b.pos - a.pos;
                float abLenSq = Vector2.Dot(ab, ab);
                if (abLenSq < 1e-6f) continue;

                float t = Mathf.Clamp01(Vector2.Dot(wpXZ - a.pos, ab) / abLenSq);
                Vector2 proj = a.pos + ab * t;
                Vector2 delta = wpXZ - proj;
                float dSq = Vector2.Dot(delta, delta);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    Vector2 tan = Vector2.Lerp(a.fwd, b.fwd, t);
                    if (tan.sqrMagnitude < 1e-6f) tan = ab;
                    tan.Normalize();
                    Vector2 right = new Vector2(tan.y, -tan.x);
                    signedDist = Vector2.Dot(delta, right);
                    arcLen = Mathf.Lerp(a.arcLen, b.arcLen, t);
                    fwd = tan;
                    halfWidth = Mathf.Lerp(a.halfWidth, b.halfWidth, t);
                }
            }
        }

        static void EnsureDir()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Valley/Pcg"))
                AssetDatabase.CreateFolder("Assets/Valley", "Pcg");
            if (!AssetDatabase.IsValidFolder(RoomsPcgDir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg", "Rooms");
        }
    }
}
