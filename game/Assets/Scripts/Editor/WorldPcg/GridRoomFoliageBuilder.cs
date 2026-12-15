using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Generates merged 2D camera-facing swaying grass and flower card meshes using the project's
    /// Echo/Grass shader and Resources/GrassCards textures + OpenGL normal maps (replacing all 3D flower/grass models).</summary>
    public static partial class GridRoomFoliageBuilder
    {
        const string RoomsPcgDir = "Assets/Valley/Pcg/Rooms";
        internal const string GrassMatPath = "Assets/Valley/Pcg/Rooms/Room01_GrassCardsMat.mat";
        internal const string FlowerMatPath = "Assets/Valley/Pcg/Rooms/Room01_FlowerCardsMat.mat";
        const string GrassMeshPath = "Assets/Valley/Pcg/Rooms/Room01_GrassCardsMesh.asset";
        const string FlowerMeshPath = "Assets/Valley/Pcg/Rooms/Room01_FlowerCardsMesh.asset";

        internal sealed class Bucket
        {
            public readonly List<Vector3> verts = new List<Vector3>();
            public readonly List<Vector3> norms = new List<Vector3>();
            public readonly List<Vector2> uvs = new List<Vector2>();
            public readonly List<Color32> colors = new List<Color32>();
            public readonly List<int> tris = new List<int>();
        }

        public static void BuildSwayingFoliage(GridRoomPlan plan, Transform parent, Transform geometryRoot = null, bool cardsOnly = false)
        {
            var shader = Shader.Find("Echo/Grass");
            if (!shader)
            {
                Debug.LogWarning("[GridRoomFoliage] Echo/Grass shader not found.");
                return;
            }

            var grassTex = Resources.Load<Texture2D>("GrassCards/grass");
            var grassNorm = Resources.Load<Texture2D>("GrassCards/grass_n");
            var flowerTex = Resources.Load<Texture2D>("GrassCards/flower");
            var flowerNorm = Resources.Load<Texture2D>("GrassCards/flower_n");
            if (!grassTex || !flowerTex)
            {
                Debug.LogWarning("[GridRoomFoliage] Missing Resources/GrassCards/grass or flower.");
                return;
            }

            if (!cardsOnly) Shader.SetGlobalVector("_EchoLawn", new Vector4(0.10f, 0.17f, 0.08f, 1f));

            var grassMat = cardsOnly ? AssetDatabase.LoadAssetAtPath<Material>(plan.Output(GrassMatPath)) : CreateOrUpdateCardMat(plan.Output(GrassMatPath), "Room01_GrassCardsMat", shader, grassTex, grassNorm, 1.0f,
                new Color(0.04f, 0.07f, 0.03f, 1f), new Color(0.14f, 0.22f, 0.10f, 1f));
            var flowerMat = cardsOnly ? AssetDatabase.LoadAssetAtPath<Material>(plan.Output(FlowerMatPath)) : CreateOrUpdateCardMat(plan.Output(FlowerMatPath), "Room01_FlowerCardsMat", shader, flowerTex, flowerNorm, 0.25f,
                new Color(0.22f, 0.28f, 0.14f, 1f), new Color(0.76f, 0.72f, 0.58f, 1f));

            int grassVariants = Mathf.Max(1, grassTex.width / Mathf.Max(1, grassTex.height));
            int flowerVariants = Mathf.Max(1, flowerTex.width / Mathf.Max(1, flowerTex.height));

            var grassBucket = new Bucket();
            var flowerBucket = new Bucket();
            var rng = new System.Random(plan.seed + 77);

            float cs = GridRoomPlan.CellSize;
            float th = GridRoomPlan.TierHeight;
            float halfX = plan.width * cs * 0.5f;
            float minX = -halfX + 0.65f;
            float maxX = halfX - 0.65f;
            float minZ = 0.65f;
            float maxZ = plan.depth * cs - 0.65f;

            bool[,] blocked = new bool[plan.width, plan.depth];
            foreach (var st in plan.structures)
            {
                for (int dz = 0; dz < st.gridD; dz++)
                for (int dx = 0; dx < st.gridW; dx++)
                {
                    int bx = st.gx + dx;
                    int bz = st.gz + dz;
                    if (bx >= 0 && bx < plan.width && bz >= 0 && bz < plan.depth)
                        blocked[bx, bz] = true;
                }
            }

            bool hasRoad = plan.Roads.Enabled;

            // Scatter swaying 2D grass & flowers strictly inside room bounds (never overflowing the map!)
            for (int gz = 0; gz < plan.depth; gz++)
            for (int gx = 0; gx < plan.width; gx++)
            {
                if (blocked[gx, gz]) continue;
                char cellSurf = plan.GetSurface(gx, gz);
                if (cellSurf != 'G' && !(hasRoad && cellSurf == 'D')) continue;
                int lvl = plan.GetLevel(gx, gz);
                float baseY = lvl * th - 0.02f;
                float x0 = -halfX + gx * cs;
                float z0 = gz * cs;

                bool nearWater = IsAdjacentToSurface(plan, gx, gz, 'W') || IsAdjacentToSurface(plan, gx, gz, 'B');
                bool nearRoad = IsAdjacentToSurface(plan, gx, gz, 'C') || IsAdjacentToSurface(plan, gx, gz, 'D');
                bool nearStair = IsAdjacentToSurface(plan, gx, gz, 'S');
                bool nearLedge = IsNearLevelChange(plan, gx, gz);
                bool inClearingMeadow = !plan.IsHome || gx >= 9 && gx <= 19 && gz >= 1 && gz <= 8;
                bool inFgRightMound = plan.IsHome && gx >= 17 && gx <= 24 && gz >= 1 && gz <= 3;
                bool inUpperTerraceLawn = plan.IsHome && ((gx >= 11 && gx <= 23 && gz >= 9 && gz <= 14) || (gx >= 2 && gx <= 9 && gz >= 10 && gz <= 14));

                // Grass tufts across clearing, terrace shoulders, and stair flanks (never inside dirt path or outside room bounds)
                int grassCount = (inClearingMeadow || inFgRightMound) ? 3
                               : ((nearLedge || nearStair) ? 5 : (inUpperTerraceLawn ? 3 : 0));
                for (int i = 0; i < grassCount; i++)
                {
                    float wx = Mathf.Clamp(x0 + (float)rng.NextDouble() * cs, minX, maxX);
                    float wz = Mathf.Clamp(z0 + (float)rng.NextDouble() * cs, minZ, maxZ);
                    bool onRoad = hasRoad
                        ? (plan.Roads.TrySample(new Vector2(wx, wz), out float sDist, out _, out float effHalfW) && Mathf.Abs(sDist) < effHalfW * 0.95f)
                        : TouchesSurface(plan, wx, wz, halfX, cs, 'D', 0.30f);
                    if (TouchesWater(plan, wx, wz, halfX, cs, 0.45f)
                        || onRoad
                        || TouchesSurface(plan, wx, wz, halfX, cs, 'C', 0.25f)
                        || TouchesSurface(plan, wx, wz, halfX, cs, 'S', 0.25f)) continue;

                    float ty = SampleGroundY(plan, geometryRoot, wx, wz) - 0.03f;
                    float w = Mathf.Lerp(0.24f, 0.38f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(0.18f, 0.30f, (float)rng.NextDouble());
                    EmitCardAndShadow(plan, grassBucket, wx, ty, wz, w, h, grassVariants, rng);
                }

                // Tucked low grass tufts straddling grass-to-dirt-path borders (non-Room01 grid fallback)
                if (!hasRoad && nearRoad && gz >= 1 && !nearWater)
                {
                    int borderTufts = rng.NextDouble() < 0.72 ? 2 : 1;
                    for (int i = 0; i < borderTufts; i++)
                    {
                        float wx = Mathf.Clamp(x0 + (float)rng.NextDouble() * cs, minX, maxX);
                        float wz = Mathf.Clamp(z0 + (float)rng.NextDouble() * cs, minZ, maxZ);
                        if (TouchesWater(plan, wx, wz, halfX, cs, 0.40f)) continue;
                        if (!TouchesSurface(plan, wx, wz, halfX, cs, 'D', 0.55f) || TouchesSurface(plan, wx, wz, halfX, cs, 'D', 0.08f)) continue;

                        float ty = SampleGroundY(plan, geometryRoot, wx, wz) - 0.025f;
                        float w = Mathf.Lerp(0.24f, 0.36f, (float)rng.NextDouble());
                        float h = Mathf.Lerp(0.18f, 0.28f, (float)rng.NextDouble());
                        EmitCardAndShadow(plan, grassBucket, wx, ty, wz, w, h, grassVariants, rng);
                    }
                }

                // Sparse subtle wildflower accents (main focal flower clusters are curated explicitly below)
                int flowerCount = (inClearingMeadow && rng.NextDouble() < 0.10) ? 1
                                : ((inUpperTerraceLawn && rng.NextDouble() < 0.08) ? 1 : 0);
                for (int i = 0; i < flowerCount; i++)
                {
                    float wx = Mathf.Clamp(x0 + (float)rng.NextDouble() * cs, minX, maxX);
                    float wz = Mathf.Clamp(z0 + (float)rng.NextDouble() * cs, minZ, maxZ);
                    bool onRoad = hasRoad
                        ? (plan.Roads.TrySample(new Vector2(wx, wz), out float sDist, out _, out float effHalfW) && Mathf.Abs(sDist) < effHalfW * 1.06f)
                        : TouchesSurface(plan, wx, wz, halfX, cs, 'D', 0.35f);
                    if (TouchesWater(plan, wx, wz, halfX, cs, 0.42f)
                        || onRoad
                        || TouchesSurface(plan, wx, wz, halfX, cs, 'C', 0.25f)
                        || TouchesSurface(plan, wx, wz, halfX, cs, 'S', 0.25f)) continue;

                    float ty = SampleGroundY(plan, geometryRoot, wx, wz) - 0.03f;
                    float w = Mathf.Lerp(0.22f, 0.32f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(0.18f, 0.28f, (float)rng.NextDouble());
                    EmitCardAndShadow(plan, flowerBucket, wx, ty, wz, w, h, flowerVariants, rng);
                }

                // Soft grass & flower tufts hugging outer shoulders of adjacent stair flights
                if (cellSurf == 'G' && nearStair)
                {
                    bool stairEast = gx + 1 < plan.width && plan.GetSurface(gx + 1, gz) == 'S';
                    bool stairWest = gx - 1 >= 0 && plan.GetSurface(gx - 1, gz) == 'S';
                    if (stairEast || stairWest)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            float edgeX = stairEast ? x0 + cs - 0.18f - (float)rng.NextDouble() * 0.35f : x0 + 0.18f + (float)rng.NextDouble() * 0.35f;
                            float wx = Mathf.Clamp(edgeX, minX, maxX);
                            float wz = Mathf.Clamp(z0 + (float)rng.NextDouble() * cs, minZ, maxZ);
                            if (TouchesWater(plan, wx, wz, halfX, cs, 0.42f) || TouchesSurface(plan, wx, wz, halfX, cs, 'D', 0.14f)) continue;
                            float ty = SampleGroundY(plan, geometryRoot, wx, wz) - 0.03f;
                            float w = Mathf.Lerp(0.32f, 0.46f, (float)rng.NextDouble());
                            float h = Mathf.Lerp(0.26f, 0.40f, (float)rng.NextDouble());
                            EmitCardAndShadow(plan, k == 0 ? flowerBucket : grassBucket, wx, ty, wz, w, h, k == 0 ? flowerVariants : grassVariants, rng);
                        }
                    }
                }
            }

            // Curated OT2-style hero wildflower clusters + border-straddling low grass tufts
            if (plan.IsHome)
            {
                EmitCuratedFlowerCluster(plan, geometryRoot, blocked, flowerBucket, flowerVariants, -4.2f, 13.8f, 1.25f, 10, minX, maxX, minZ, maxZ, halfX, cs, rng);
                EmitCuratedFlowerCluster(plan, geometryRoot, blocked, flowerBucket, flowerVariants,  6.6f, 14.3f, 1.15f,  7, minX, maxX, minZ, maxZ, halfX, cs, rng);
                EmitCuratedFlowerCluster(plan, geometryRoot, blocked, flowerBucket, flowerVariants, -5.6f,  7.2f, 1.00f,  5, minX, maxX, minZ, maxZ, halfX, cs, rng);
                EmitBorderStraddleGrass(plan, geometryRoot, blocked, grassBucket, grassVariants, minX, maxX, minZ, maxZ, halfX, cs, rng);
            }

            CreateFoliageObject("Swaying2D_GrassCards", grassBucket, grassMat, plan.Output(GrassMeshPath), parent);
            CreateFoliageObject("Swaying2D_FlowerCards", flowerBucket, flowerMat, plan.Output(FlowerMeshPath), parent);
            if (!cardsOnly && plan.IsHome) BuildGroundDecals(plan, parent, geometryRoot);
        }

        static float SampleGroundY(GridRoomPlan plan, Transform geometryRoot, float wx, float wz)
        {
            if (GridRoomTerraceBuilder.TrySampleGeometryGroundY(geometryRoot, wx, wz, out float hitY))
                return hitY;
            return GridRoomMeshBuilder.SampleTerrainHeight(plan, wx, wz);
        }

        static void EmitBorderStraddleGrass(
            GridRoomPlan plan, Transform geometryRoot, bool[,] blocked, Bucket grassBucket, int grassVariants,
            float minX, float maxX, float minZ, float maxZ, float halfX, float cs, System.Random rng)
        {
            // Gradual tapering grass tufts spanning outer meadow -> mixed shoulder -> sparse dusty border (matching OT2 foliage bridge)
            for (int gz = 1; gz < plan.depth - 1; gz++)
            for (int gx = 1; gx < plan.width - 1; gx++)
            {
                if (blocked[gx, gz]) continue;
                char s = plan.GetSurface(gx, gz);
                if (s == 'W' || s == 'S') continue;

                float x0 = -halfX + gx * cs;
                float z0 = gz * cs;
                for (int probe = 0; probe < 24; probe++)
                {
                    float wx = Mathf.Clamp(x0 + (float)rng.NextDouble() * cs, minX, maxX);
                    float wz = Mathf.Clamp(z0 + (float)rng.NextDouble() * cs, minZ, maxZ);
                    if (TouchesWater(plan, wx, wz, halfX, cs, 0.45f)
                        || TouchesSurface(plan, wx, wz, halfX, cs, 'S', 0.30f))
                        continue;

                    int igx = Mathf.Clamp(Mathf.FloorToInt((wx + halfX) / cs), 0, plan.width - 1);
                    int igz = Mathf.Clamp(Mathf.FloorToInt(wz / cs), 0, plan.depth - 1);
                    if (blocked[igx, igz]) continue;

                    char curSurf = plan.GetSurface(igx, igz);
                    bool straddlesPatio = (curSurf == 'G' || curSurf == 'D')
                        && TouchesSurface(plan, wx, wz, halfX, cs, 'C', 0.55f)
                        && !TouchesSurface(plan, wx, wz, halfX, cs, 'C', 0.04f);

                    float roadT = -1f;
                    if (plan.Roads.TrySample(new Vector2(wx, wz), out float sDist, out _, out float effHalfW))
                    {
                        float ratio = Mathf.Abs(sDist) / Mathf.Max(0.4f, effHalfW);
                        if (ratio >= 0.60f && ratio <= 1.45f && curSurf != 'C')
                            roadT = Mathf.Clamp01((ratio - 0.60f) / 0.85f); // 0 = inner dusty shoulder, 1 = outer meadow edge
                    }

                    if (roadT < 0f && !straddlesPatio) continue;

                    float keepProb = straddlesPatio ? 0.58f : Mathf.Lerp(0.22f, 0.66f, roadT);
                    if (rng.NextDouble() > keepProb) continue;

                    float heightScale = straddlesPatio ? 0.72f : Mathf.Lerp(0.48f, 1.05f, roadT);
                    int clumpCount = (roadT > 0.45f || straddlesPatio) && rng.NextDouble() < 0.62 ? 2 : 1;
                    for (int k = 0; k < clumpCount; k++)
                    {
                        float jx = Mathf.Clamp(wx + (float)(rng.NextDouble() - 0.5) * 0.24f, minX, maxX);
                        float jz = Mathf.Clamp(wz + (float)(rng.NextDouble() - 0.5) * 0.24f, minZ, maxZ);
                        float jy = SampleGroundY(plan, geometryRoot, jx, jz) - 0.025f;
                        float w = Mathf.Lerp(0.20f, 0.34f, (float)rng.NextDouble()) * (0.80f + 0.24f * heightScale);
                        float h = Mathf.Lerp(0.16f, 0.26f, (float)rng.NextDouble()) * heightScale;
                        EmitCardAndShadow(plan, grassBucket, jx, jy, jz, w, h, grassVariants, rng);
                    }
                }
            }
        }

        static void EmitCuratedFlowerCluster(
            GridRoomPlan plan, Transform geometryRoot, bool[,] blocked, Bucket flowerBucket, int flowerVariants,
            float centerX, float centerZ, float radius, int count,
            float minX, float maxX, float minZ, float maxZ, float halfX, float cs, System.Random rng)
        {
            int placed = 0;
            for (int attempt = 0; attempt < count * 5 && placed < count; attempt++)
            {
                float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Mathf.Sqrt((float)rng.NextDouble()) * radius;
                float wx = Mathf.Clamp(centerX + Mathf.Cos(ang) * r, minX, maxX);
                float wz = Mathf.Clamp(centerZ + Mathf.Sin(ang) * r, minZ, maxZ);
                int igx = Mathf.Clamp(Mathf.FloorToInt((wx + halfX) / cs), 0, plan.width - 1);
                int igz = Mathf.Clamp(Mathf.FloorToInt(wz / cs), 0, plan.depth - 1);
                if (blocked[igx, igz]) continue;

                bool onRoad = plan.Roads.TrySample(new Vector2(wx, wz), out float sDist, out _, out float effHalfW)
                           && Mathf.Abs(sDist) < effHalfW * 1.05f;
                if (onRoad
                    || TouchesWater(plan, wx, wz, halfX, cs, 0.45f)
                    || TouchesSurface(plan, wx, wz, halfX, cs, 'C', 0.25f)
                    || TouchesSurface(plan, wx, wz, halfX, cs, 'S', 0.25f))
                    continue;

                float ty = SampleGroundY(plan, geometryRoot, wx, wz) - 0.03f;
                float w = Mathf.Lerp(0.26f, 0.38f, (float)rng.NextDouble());
                float h = Mathf.Lerp(0.22f, 0.32f, (float)rng.NextDouble());
                EmitCardAndShadow(plan, flowerBucket, wx, ty, wz, w, h, flowerVariants, rng);
                placed++;
            }
        }

        static void EmitCardAndShadow(GridRoomPlan plan, Bucket b, float x, float y, float z, float w, float h, int variants, System.Random rng)
        {
            if (!plan.IsHome && plan.Layout.IsClearing(x, z)) return;
            if (plan.Roads.Enabled)
            {
                if (!CanGrow(plan, x, z, 0.84f)) return;
                float cover = MeadowCover(plan.seed, x, z);
                if (rng.NextDouble() > Mathf.Lerp(0.26f, 1f, cover)) return;
                h *= Mathf.Lerp(0.72f, 1.14f, cover);
            }
            int varIdx = rng.Next(variants);
            float u0 = varIdx / (float)variants;
            float du = 1f / variants;
            bool flip = rng.Next(2) == 0;
            float ua = flip ? u0 + du : u0;
            float ub = flip ? u0 : u0 + du;

            float s = (float)rng.NextDouble();
            byte br = (byte)(190 + s * 65);
            byte gr = (byte)(205 + (float)rng.NextDouble() * 50);
            byte bl = (byte)(165 + s * 55);
            byte ph = (byte)rng.Next(256);
            var col = new Color32(br, gr, bl, ph);

            // Slight yaw variation around camera-facing plane (-Z)
            float ang = ((float)rng.NextDouble() - 0.5f) * 0.30f;
            float dx = Mathf.Cos(ang) * w * 0.5f;
            float dz = Mathf.Sin(ang) * w * 0.5f;
            var nrm = new Vector3(Mathf.Sin(ang), 0f, -Mathf.Cos(ang));

            int o = b.verts.Count;
            b.verts.Add(new Vector3(x - dx, y, z - dz));
            b.verts.Add(new Vector3(x + dx, y, z + dz));
            b.verts.Add(new Vector3(x - dx, y + h, z - dz));
            b.verts.Add(new Vector3(x + dx, y + h, z + dz));
            for (int i = 0; i < 4; i++) { b.norms.Add(nrm); b.colors.Add(col); }
            b.uvs.Add(new Vector2(ua, 0f));
            b.uvs.Add(new Vector2(ub, 0f));
            b.uvs.Add(new Vector2(ua, 1f));
            b.uvs.Add(new Vector2(ub, 1f));
            AddQuadTris(b.tris, o);

            // Sun-synced tuft ground shadow (uv.y < 0 triggers Echo/Grass shadow projection)
            int so = b.verts.Count;
            float gy = y + 0.05f;
            float hw = w * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                b.verts.Add(new Vector3(x, gy, z));
                b.norms.Add(new Vector3((i & 1) == 0 ? -hw : hw, h, 0f));
                b.colors.Add(col);
            }
            b.uvs.Add(new Vector2(ua, -0.02f));
            b.uvs.Add(new Vector2(ub, -0.02f));
            b.uvs.Add(new Vector2(ua, -1f));
            b.uvs.Add(new Vector2(ub, -1f));
            AddQuadTris(b.tris, so);
        }

        static void AddQuadTris(List<int> tris, int o)
        {
            tris.Add(o); tris.Add(o + 2); tris.Add(o + 1);
            tris.Add(o + 1); tris.Add(o + 2); tris.Add(o + 3);
        }

        static Material CreateOrUpdateCardMat(
            string matPath,
            string matName,
            Shader shader,
            Texture2D cardTex,
            Texture2D cardNorm,
            float lawnTint,
            Color root,
            Color tip)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat || mat.shader != shader)
            {
                mat = new Material(shader) { name = matName };
                mat = EchoBuilder.SaveOrReplaceAsset(mat, matPath);
            }

            mat.SetTexture("_MainTex", cardTex);
            mat.SetTexture("_CardTex", cardTex);
            if (cardNorm) mat.SetTexture("_CardNormal", cardNorm);
            mat.SetFloat("_NewLook", 1f);
            mat.SetFloat("_LawnTint", lawnTint);
            mat.SetFloat("_NormalStrength", cardNorm ? 0.55f : 0f);
            mat.SetFloat("_Wind", 0.13f);
            mat.SetFloat("_Cutoff", 0.45f);
            mat.SetFloat("_PixelLevels", 12f);
            mat.SetColor("_Root", root);
            mat.SetColor("_Tip", tip);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        internal static Mesh SaveCardMesh(string name, Bucket b, string meshPath, bool expandBounds)
        {
            // Update the bound mesh directly so the editor refreshes its GPU buffers too.
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            bool create = !mesh;
            if (create) mesh = new Mesh { name = name };
            else mesh.Clear(false);
            mesh.indexFormat = b.verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(b.verts);
            mesh.SetNormals(b.norms);
            mesh.SetUVs(0, b.uvs);
            mesh.SetColors(b.colors);
            mesh.SetTriangles(b.tris, 0);
            if (expandBounds && b.verts.Count > 0)
            {
                var bounds = mesh.bounds;
                bounds.Expand(new Vector3(1.2f, 0.5f, 1.2f));
                mesh.bounds = bounds;
            }
            if (create) AssetDatabase.CreateAsset(mesh, meshPath);
            else EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);
            return mesh;
        }

        static void CreateFoliageObject(string name, Bucket b, Material mat, string meshPath, Transform parent)
        {
            var current = parent.Find(name);
            if (b.verts.Count == 0 && !current) return;
            var mesh = SaveCardMesh(name, b, meshPath, true);
            var go = current ? current.gameObject : new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            if (!current) go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        static bool TouchesWater(GridRoomPlan plan, float wx, float wz, float halfX, float cs, float margin)
        {
            return TouchesSurface(plan, wx, wz, halfX, cs, 'W', margin);
        }

        static bool TouchesSurface(GridRoomPlan plan, float wx, float wz, float halfX, float cs, char target, float margin)
        {
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                float px = wx + dx * margin;
                float pz = wz + dz * margin;
                int gx = Mathf.Clamp(Mathf.FloorToInt((px + halfX) / cs), 0, plan.width - 1);
                int gz = Mathf.Clamp(Mathf.FloorToInt(pz / cs), 0, plan.depth - 1);
                if (plan.GetSurface(gx, gz) == target) return true;
            }
            return false;
        }

        static bool IsAdjacentToSurface(GridRoomPlan plan, int gx, int gz, char code)
        {
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                int nx = gx + dx;
                int nz = gz + dz;
                if (nx >= 0 && nx < plan.width && nz >= 0 && nz < plan.depth && plan.GetSurface(nx, nz) == code)
                    return true;
            }
            return false;
        }

        static bool IsNearLevelChange(GridRoomPlan plan, int gx, int gz)
        {
            int l = plan.GetLevel(gx, gz);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
            int nx = gx + dx;
                int nz = gz + dz;
                if (nx >= 0 && nx < plan.width && nz >= 0 && nz < plan.depth && plan.GetLevel(nx, nz) != l)
                    return true;
            }
            return false;
        }

        static void BuildGroundDecals(GridRoomPlan plan, Transform parent, Transform geometryRoot)
        {
            var decalShader = Shader.Find("Echo/GroundDecalLit");
            if (!decalShader) return;

            var crackATex = Resources.Load<Texture2D>("EchoDecals/decal_crack_a");
            var crackBTex = Resources.Load<Texture2D>("EchoDecals/decal_crack_b");

            var crackABucket = new Bucket();
            var crackBBucket = new Bucket();

            var rng = new System.Random(plan.seed + 313);
            float cs = GridRoomPlan.CellSize;
            float halfX = plan.width * cs * 0.5f;

            for (int gz = 4; gz < plan.depth - 3; gz++)
            for (int gx = 1; gx < plan.width - 1; gx++)
            {
                if (plan.GetSurface(gx, gz) != 'C') continue;
                float cx = -halfX + (gx + 0.5f) * cs;
                float cz = (gz + 0.5f) * cs;

                // Subtle hairline fractures only (zero dark moss/pit sticker blobs!)
                if (crackATex && rng.NextDouble() < 0.16)
                {
                    float ox = (float)(rng.NextDouble() - 0.5) * 1.1f;
                    float oz = (float)(rng.NextDouble() - 0.5) * 1.1f;
                    float sx = Mathf.Lerp(1.15f, 1.85f, (float)rng.NextDouble());
                    float sz = sx * Mathf.Lerp(0.60f, 0.85f, (float)rng.NextDouble());
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    EmitTerrainConformingDecal(plan, geometryRoot, crackABucket, cx + ox, cz + oz, sx, sz, ang, halfX);
                }

                if (crackBTex && rng.NextDouble() < 0.16)
                {
                    float ox = (float)(rng.NextDouble() - 0.5) * 1.1f;
                    float oz = (float)(rng.NextDouble() - 0.5) * 1.1f;
                    float sz = Mathf.Lerp(0.85f, 1.35f, (float)rng.NextDouble());
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    EmitTerrainConformingDecal(plan, geometryRoot, crackBBucket, cx + ox, cz + oz, sz, sz, ang, halfX);
                }
            }

            CreateDecalObject("RoadDecal_CrackA", crackABucket, decalShader, crackATex, new Color(1.55f, 1.48f, 1.38f, 0.22f), parent);
            CreateDecalObject("RoadDecal_CrackB", crackBBucket, decalShader, crackBTex, new Color(0.36f, 0.32f, 0.27f, 0.20f), parent);
        }

        static void EmitTerrainConformingDecal(GridRoomPlan plan, Transform geometryRoot, Bucket b, float cx, float cz, float sizeX, float sizeZ, float angleRad, float halfX)
        {
            float maxX = halfX - 0.35f;
            float maxZ = plan.depth * GridRoomPlan.CellSize - 0.35f;
            if (cx < -maxX || cx > maxX || cz < 0.35f || cz > maxZ) return;

            const int Subdiv = 2; // 3x3 vertices conform smoothly across gentle road-edge slopes
            int baseV = b.verts.Count;
            float ca = Mathf.Cos(angleRad);
            float sa = Mathf.Sin(angleRad);
            float hx = sizeX * 0.5f;
            float hz = sizeZ * 0.5f;

            for (int iz = 0; iz <= Subdiv; iz++)
            for (int ix = 0; ix <= Subdiv; ix++)
            {
                float u = ix / (float)Subdiv;
                float v = iz / (float)Subdiv;
                float lx = (u - 0.5f) * 2f * hx;
                float lz = (v - 0.5f) * 2f * hz;
                float wx = cx + lx * ca - lz * sa;
                float wz = cz + lx * sa + lz * ca;
                float wy = SampleGroundY(plan, geometryRoot, wx, wz) + 0.012f;

                b.verts.Add(new Vector3(wx, wy, wz));
                b.norms.Add(Vector3.up);
                b.uvs.Add(new Vector2(u, v));
                b.colors.Add(new Color32(255, 255, 255, 255));
            }

            int row = Subdiv + 1;
            for (int iz = 0; iz < Subdiv; iz++)
            for (int ix = 0; ix < Subdiv; ix++)
            {
                int i0 = baseV + iz * row + ix;
                int i1 = i0 + 1;
                int i2 = i0 + row;
                int i3 = i2 + 1;
                b.tris.Add(i0); b.tris.Add(i2); b.tris.Add(i1);
                b.tris.Add(i1); b.tris.Add(i2); b.tris.Add(i3);
            }
        }

        static void CreateDecalObject(string name, Bucket b, Shader shader, Texture2D tex, Color tint, Transform parent)
        {
            if (b.verts.Count == 0 || !tex) return;
            string matPath = $"{RoomsPcgDir}/Room01_{name}Mat.mat";
            string meshPath = $"{RoomsPcgDir}/Room01_{name}Mesh.asset";

            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat)
            {
                mat = new Material(shader) { name = $"Room01_{name}Mat" };
                mat = EchoBuilder.SaveOrReplaceAsset(mat, matPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            mat.SetTexture("_MainTex", tex);
            mat.SetColor("_TintColor", tint);
            EditorUtility.SetDirty(mat);

            CreateFoliageObject(name, b, mat, meshPath, parent);
        }
    }
}
