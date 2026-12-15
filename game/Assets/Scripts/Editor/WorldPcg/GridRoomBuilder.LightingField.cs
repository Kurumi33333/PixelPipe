using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class GridRoomBuilder
    {
        // Stored on the map, independent of camera position, time of day and cloud animation.
        const int SamplesPerCell = 12;

        [MenuItem("Echo/Lighting/GridRoom/Rebake Room 01 Lighting Field")]
        public static void BakeRoom01LightingField() => BakeRoom01LightingField(GridRoomPlan.LoadOrCreateRoom01());

        internal static void BakeRoom01LightingField(GridRoomPlan plan)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != Room01ScenePath)
                throw new System.InvalidOperationException("Open Room01 in Edit Mode before baking.");
            var cycle = EchoDayNightController.Instance;
            if (!cycle || !cycle.cloudCookie || cycle.gameObject.scene != scene)
                throw new System.InvalidOperationException("Missing room light controller.");
            BindLightingField(plan, cycle.cloudCookie);
            cycle.cloudCookie.ForceRender();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        }

        [MenuItem("Echo/Lighting/GridRoom/Rebake Landscape From Selected Plan")]
        public static void BakeSelectedLandscape()
        {
            var path = AssetDatabase.GetAssetPath(Selection.activeObject);
            if (!path.EndsWith(".json", System.StringComparison.OrdinalIgnoreCase))
                throw new System.ArgumentException("Select the current room's GridRoom JSON plan.");
            var plan = GridRoomPlan.Load(path);
            if (plan.IsHome && path != GridRoomPlan.Room01PlanPath)
                throw new System.ArgumentException("Use the canonical Home plan for Room01.");
            BakeLandscape(plan);
        }

        // Rebuild the landscape only. Do not replace authored trees, characters or lighting rigs.
        public static void BakeLandscape(GridRoomPlan plan)
        {
            plan.RefreshRoutes();
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var root = GameObject.Find("[GridRoom_" + plan.roomId + "]");
            if (Application.isPlaying || !root || root.scene != scene ||
                !root.TryGetComponent<EchoGridRoomManifest>(out var manifest) || manifest.roomId != plan.roomId)
                throw new System.InvalidOperationException("Open the matching GridRoom in Edit Mode.");
            if (plan.IsHome)
            {
                GridRoomMeshBuilder.BakeRoom01Paths(plan);
                return;
            }
            var geometry = root.transform.Find("00_GridGeometry");
            var mid = root.transform.Find("04_MidPropsAndClusters");
            var cookie = root.GetComponentInChildren<EchoRoomCloudCookie>();
            var cycle = EchoDayNightController.Instance;
            if (!geometry || !mid || !cookie || !cycle || cycle.cloudCookie != cookie)
                throw new System.InvalidOperationException("Missing room geometry, vegetation parent or light controller.");
            var preset = EchoDayNightEditor.LoadPreset(plan.lightingPreset, false);
            GridRoomMeshBuilder.BuildStage(plan, geometry);
            Physics.SyncTransforms();
            GridRoomFoliageBuilder.BuildSwayingFoliage(plan, mid, geometry);
            BindLightingField(plan, cookie);
            cycle.profile = preset;
            cycle.SetTimeOfDay(cycle.timeOfDay, true);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        }

        static void BindLightingField(GridRoomPlan plan, EchoRoomCloudCookie cookie)
        {
            var root = cookie.transform.root;
            var trees = plan.IsHome ? FrameTrees(root) :
                System.Array.FindAll(root.GetComponentsInChildren<Transform>(), t =>
                    t.name.StartsWith("RoomTree_", System.StringComparison.Ordinal) &&
                    !t.name.StartsWith("RoomTree_shrub_", System.StringComparison.Ordinal));
            var field = BakeLightingField(plan, trees);
            string path = plan.FieldPath("LightingField.asset");
            cookie.lightingField = EchoBuilder.SaveOrReplaceAsset(field, path);
            cookie.fieldWorldSize = new Vector2(plan.width, plan.depth) * GridRoomPlan.CellSize;
            var geometry = cookie.transform.root.Find("00_GridGeometry");
            BakeGroundContacts(plan, geometry);
            var mist = BakeGroundMist(plan, geometry, cookie.lightingField);
            cookie.groundMist = EchoBuilder.SaveOrReplaceAsset(mist,
                plan.FieldPath("GroundMist.asset"));
            AssetDatabase.SaveAssetIfDirty(cookie.groundMist);
            EditorUtility.SetDirty(cookie);
            AssetDatabase.SaveAssetIfDirty(cookie.lightingField);
            // Dense undergrowth depends on the final canopy and ground heights.
            Room01VegetationDensifier.BuildDenseCards(plan, cookie.transform.root.Find("04_MidPropsAndClusters"), cookie);
        }

        // R = ground elevation in metres, G = local mist weight. Cache the same
        // support colliders used for placement, excluding buildings and props.
        static Texture2D BakeGroundMist(GridRoomPlan plan, Transform geometry, Texture2D field)
        {
            Physics.SyncTransforms();
            var colliders = geometry.GetComponentsInChildren<Collider>(false);
            const int samples = 4;
            int w = plan.width * samples, h = plan.depth * samples;
            var tex = new Texture2D(w, h, TextureFormat.RGHalf, false, true)
            {
                name = plan.roomId + "_GroundMist", wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color[w*h];
            float seed = (plan.seed & 1023) * .13f;
            for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float u = (i + .5f) / w, v = (j + .5f) / h;
                var pos = plan.GridToWorld(u * plan.width - .5f, v * plan.depth - .5f, 0);
                if (!GridRoomTerraceBuilder.TrySampleGeometryGroundY(colliders, pos.x, pos.z, out float y))
                    continue;
                var light = field.GetPixelBilinear(u, v);
                float drift = Mathf.PerlinNoise(pos.x * .115f + seed, pos.z * .16f);
                float pocket = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.26f, .69f, drift));
                float low = 1f - Mathf.InverseLerp(0, 3f * GridRoomPlan.TierHeight, y);
                float clearance = 1f - Mathf.Clamp01(light.a + light.g * .93f);
                float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(u, 1-u), Mathf.Min(v, 1-v)) * 12f);
                pixels[j*w+i] = new Color(y, pocket * clearance * edge * (.35f + .65f * low), 0, 1);
            }
            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        static Texture2D BakeLightingField(GridRoomPlan plan, Transform[] foreground)
        {
            int w = plan.width * SamplesPerCell, h = plan.depth * SamplesPerCell;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
            {
                name = plan.roomId + "_LightingField",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[w * h];
            var gaps = System.Array.ConvertAll(plan.Layout.openings ?? System.Array.Empty<Vector4>(),
                g => (center: plan.Roads.Point(g.x), rx: g.y, rz: g.z, strength: g.w));
            var anchors = System.Array.ConvertAll(foreground, t => new Vector2(
                t.position.x / GridRoomPlan.CellSize + plan.width * .5f - .5f,
                t.position.z / GridRoomPlan.CellSize - .5f));
            float seed = (plan.seed & 1023) * 0.13f;
            for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float x = (i + .5f) / SamplesPerCell - .5f;
                float z = (j + .5f) / SamplesPerCell - .5f;
                float road = 0f, fringe = 0f, focus = 0f, tree = 0f;
                // Smooth the cell footprints across both axes so paths can bend and change width.
                int ix = Mathf.RoundToInt(x), iz = Mathf.RoundToInt(z);
                for (int b = iz - 3; b <= iz + 3; b++)
                for (int a = ix - 3; a <= ix + 3; a++)
                {
                    var surface = plan.GetSurface(a, b);
                    if (surface is not ('D' or 'C' or 'B' or 'S')) continue;
                    float falloff = Mathf.Exp(-.57f * ((x-a)*(x-a) + (z-b)*(z-b)));
                    road += falloff * .27f;
                    fringe += Mathf.Exp(-.22f * ((x-a)*(x-a) + (z-b)*(z-b))) * .13f;
                    if (surface == 'S' || surface == 'B') focus += falloff * .33f;
                }
                foreach (var s in plan.structures)
                {
                    if (!s.addDoorLight && s.role != "hero_home" && s.role != "gate") continue;
                    focus += Pool(x-s.gx-(s.gridW-1)*.5f, z-s.gz+.65f, 2.25f, 1.5f);
                }
                foreach (var prop in plan.props)
                {
                    if (prop.addWarmLight || prop.addEchoLight)
                        focus += Pool(x-prop.gx, z-prop.gz, 1.6f, 1.3f);
                    if (prop.layer == "bg_forest" || prop.layer == "fg_frame")
                        tree += Pool(x-prop.gx, z-prop.gz, 1.8f, 1.7f);
                }
                foreach (var anchor in anchors)
                    tree += Pool(x - anchor.x, z - anchor.y, 1.8f, 1.7f);
                var world = plan.GridToWorld(x, z, 0);
                if (!plan.IsHome && plan.Roads.TrySample(new Vector2(world.x, world.z), out float distance, out _, out float width))
                {
                    float edge = Mathf.Max(0, Mathf.Abs(distance) - width);
                    road = Mathf.Max(road, Mathf.Exp(-.5f * edge * edge));
                    fringe = Mathf.Max(fringe, Mathf.Exp(-.15f * edge * edge));
                }
                road = Mathf.Clamp01(road);
                focus = Mathf.Clamp01(focus);
                float noise = Mathf.PerlinNoise(seed + x*.29f, z*.31f);
                float sweep = Mathf.Sin(x*1.08f + z*.83f + seed + noise*2.6f);
                float breakUp = Mathf.SmoothStep(.015f, 1f, .45f + .64f*sweep + (noise-.5f)*.9f);
                float pool = Mathf.Clamp01(road*.46f + fringe*.81f);
                float opening = Mathf.Clamp01((pool + focus*.6f) * breakUp + focus*.14f);
                float dx = (noise - .5f) * 1.6f;
                float dz = (Mathf.PerlinNoise(z*.42f, seed + x*.48f) - .5f) * 1.4f;
                float sun = 0f, influence = 0f;
                foreach (var gap in gaps)
                {
                    float u = world.x - gap.center.x;
                    float v = world.z - gap.center.y;
                    float patch = Pool(u + dx, v + dz + u*.32f, gap.rx, gap.rz);
                    sun = Mathf.Max(sun, patch * gap.strength);
                    influence = Mathf.Max(influence, Pool(u, v, 4.6f, 3.8f));
                }
                // Retain shade between destinations, with a broad transition into the forest.
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.09f, .49f, influence));
                // Keep broad atmospheric shafts over the path even between sunlit patches.
                float scatter = Mathf.Lerp(opening, Mathf.Clamp01(sun), blend * .32f);
                opening = Mathf.Lerp(opening, Mathf.Clamp01(sun + road*.055f), blend);
                focus = Mathf.Max(focus, Mathf.Min(.85f, sun*.78f));
                float shade = 1f - .66f * Mathf.Clamp01(tree);
                // R = sun access, G = diffuse sky fill, B = scattering potential, A = focal footprint.
                float access = Mathf.Clamp01((.16f + .17f*noise + opening)*shade);
                if (access > .12f)
                {
                    access = DappleSunAccess(world.x, world.z, seed, access, focus);
                }
                pixels[j*w+i] = new Color(access,
                    (opening*.94f + road*.055f)*shade, scatter*shade, focus);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        // Static canopy in metres. Only direct sun varies at leaf scale; keep
        // skylight and scattering broad. Cloud motion stays in EchoCloudCookie.
        static float DappleSunAccess(float x, float z, float seed, float access, float focus)
        {
            float warpX = Mathf.PerlinNoise(x*.24f + seed, z*.24f) - .5f;
            float warpZ = Mathf.PerlinNoise(z*.24f + 17f, x*.24f + seed) - .5f;
            float u = x + warpX * 1.25f;
            float v = z + warpZ * 1.25f;
            float crown = Mathf.PerlinNoise(u*.74f + seed, v*.74f);
            float leaf = Mathf.PerlinNoise((u*.8f - v*.6f)*1.66f, (u*.6f + v*.8f)*1.66f + seed);
            float gap = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.36f, .59f, crown*.54f + leaf*.46f));
            float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, .48f, access));
            float patch = Mathf.Clamp01(access + (gap - .53f) * 1.02f);
            return Mathf.Lerp(access, patch, weight * (1f - .65f * focus));
        }

        static float Pool(float x, float z, float rx, float rz)
        {
            return Mathf.Exp(-(x*x/(rx*rx) + z*z/(rz*rz)));
        }
    }
}