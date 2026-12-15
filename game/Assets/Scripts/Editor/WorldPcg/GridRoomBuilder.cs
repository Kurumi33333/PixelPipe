using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Assembles a GridRoom Box-Garden scene (Room 01: Home Homestead & Suburban Road)
    /// obeying all 5 HD-2D composition rules: 0/90 orthogonality & south-facing doors, sandwich DoF framing,
    /// hard architectural edges, pool-of-light theatrical lighting, and vertical storytelling.</summary>
    public static partial class GridRoomBuilder
    {
        public const string Room01ScenePath = "Assets/Valley/Rooms/" + EchoBoot.FirstZone + ".unity";
        const string CanopyCookiePath = "Assets/Valley/Pcg/Rooms/Room01_CanopyCookie.png";
        const string MatOverridesDir = "Assets/Valley/Pcg/Rooms/MatOverrides";

        public static void BuildRoom01()
        {
            var plan = GridRoomPlan.LoadOrCreateRoom01();
            var dayNight = EchoDayNightEditor.LoadPreset(plan.lightingPreset);
            if (!AssetDatabase.IsValidFolder("Assets/Valley/Rooms"))
                AssetDatabase.CreateFolder("Assets/Valley", "Rooms");

            var catalog = PcgAssetCatalog.LoadOrNull() ?? PcgAssetScanner.ScanAndSave();
            GridRoomPrefabBaker.EnsureBakedPrefabs();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject($"[GridRoom_{plan.roomId}]");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.AddComponent<ValleyScope>();
            var roomManifest = root.AddComponent<EchoGridRoomManifest>();
            roomManifest.roomId = plan.roomId;
            roomManifest.ownsSceneLighting = true;
            roomManifest.lawnTint = new Vector4(0.10f, 0.17f, 0.08f, 1f);

            var geoGo = new GameObject("00_GridGeometry");
            var waterGo = new GameObject("01_Water");
            var structGo = new GameObject("02_Structures");
            var fgGo = new GameObject("03_ForegroundFrame");
            var midGo = new GameObject("04_MidPropsAndClusters");
            var bgGo = new GameObject("05_BackgroundAndHorizon");
            var overheadGo = new GameObject("06_OverheadDetails");
            var portalsGo = new GameObject("07_Portals");
            var lightingGo = new GameObject("08_LightingAndCamera");

            foreach (var c in new[] { geoGo, waterGo, structGo, fgGo, midGo, bgGo, overheadGo, portalsGo, lightingGo })
                c.transform.SetParent(root.transform, false);

            // 1. Hard-edge walkable stage mesh, continuous stairs, creek water & distant river gorge vista
            GridRoomMeshBuilder.BuildRoomGeometry(plan, geoGo.transform, waterGo.transform, overheadGo.transform);
            GridRoomTerraceBuilder.BuildRoom01Terraces(plan, geoGo.transform);
            GridRoomMeshBuilder.BuildDistantValleyVista(plan, bgGo.transform, waterGo.transform);
            Physics.SyncTransforms();

            // 2. Orthogonal structures (all doors facing due south -Z, physically grounded on live mesh colliders)
            PlaceStructures(plan, catalog, structGo.transform, lightingGo.transform, scene, geoGo.transform);

            // 3. Curated foreground frame, mid-props, HD-2D forest & distant horizon treeline
            PlaceProps(plan, catalog, fgGo.transform, midGo.transform, bgGo.transform, lightingGo.transform, scene, geoGo.transform);
            BuildDistantValleyLandmarks(plan, catalog, bgGo.transform, lightingGo.transform, scene, geoGo.transform);
            PlaceHd2dRoomTrees(plan, fgGo.transform, midGo.transform, bgGo.transform, geoGo.transform);

            // 4. Hard-edge stone low walls & 2D swaying grass/flower billboard cards (zero 3D flowers!)
            PlaceTerraceLedgeRailingsAndOrganics(plan, catalog, midGo.transform, scene, geoGo.transform);
            GridRoomFoliageBuilder.BuildSwayingFoliage(plan, midGo.transform, geoGo.transform);

            // 5. Room transition portals & real PixelPipe protagonist
            PlacePortals(plan, portalsGo.transform);
            var charsGo = new GameObject("09_Characters");
            charsGo.transform.SetParent(root.transform, false);
            var playerTr = SpawnRealProtagonist(plan, charsGo.transform, geoGo.transform);

            // 6. Pool-of-light theatrical lighting, ACES PostFX & frustum-clamped character follow camera
            Room01LightingLabEditor.EnsureRoomReflectionProbe();
            SetupCinemaLightingAndCamera(plan, lightingGo.transform, playerTr, dayNight);
            ActivateHd2dTrees(lightingGo.transform);

            // 7. Run deterministic Gate validation before saving
            GridRoomValidator.Validate(plan, root);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, Room01ScenePath);
            AssetDatabase.SaveAssets();

            Debug.Log($"[GridRoom] Built {Room01ScenePath} ({plan.width}x{plan.depth} cells, {plan.structures.Count} structures, {plan.props.Count} props)");
        }

        static void PlaceStructures(
            GridRoomPlan plan,
            PcgAssetCatalog catalog,
            Transform structParent,
            Transform lightParent,
            Scene scene,
            Transform geometryRoot)
        {
            foreach (var st in plan.structures)
            {
                var entry = catalog.FindBestMatch(st.prefabKeyword);
                if (entry == null)
                {
                    Debug.LogWarning($"[GridRoom] Structure prefab not found: {st.prefabKeyword}");
                    continue;
                }

                // Prefer permanently baked HD-2D village prefab (_ECHO_MATTILES + PolyHaven roofs + 3D flower boxes/lanterns)
                var bakedPrefab = GridRoomPrefabBaker.LoadBakedPrefab(entry.name);
                bool usingBakedHd2d = bakedPrefab != null;
                var prefab = usingBakedHd2d
                    ? bakedPrefab
                    : AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
                if (!prefab) continue;

                var inst = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                if (!inst) continue;

                float scale = st.scale;
                inst.name = $"{st.id}_{prefab.name}";
                inst.transform.SetParent(structParent, true);
                inst.transform.localScale = Vector3.one * scale;

                // Strictly orthogonal rotation (0/90/180/270)
                float yaw = Mathf.Round(st.yawDeg / 90f) * 90f + entry.frontYawOffset;
                inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

                float centerGx = st.gx + (st.gridW - 1) * 0.5f;
                float centerGz = st.gz + (st.gridD - 1) * 0.5f;
                int baseLevel = plan.GetLevel(
                    Mathf.Clamp(st.gx, 0, plan.width - 1),
                    Mathf.Clamp(st.gz, 0, plan.depth - 1));

                Vector3 pos = plan.GridToWorld(centerGx, centerGz, baseLevel);
                inst.transform.position = pos;
                GroundInstanceToTerrain(inst, plan, geometryRoot, true, st.role == "bridge", 0.03f);
                pos = inst.transform.position;

                EnsureShadowSettings(inst);
                ApplyFoliageCutoutOverrides(inst);
                if (!usingBakedHd2d)
                {
                    if (st.role == "bridge")
                        ApplyWeatheredMaterialOverrides(inst, 0.54f, new Color(0.92f, 0.88f, 0.80f), "bridge");
                    else if (st.role == "hero_home")
                        ApplyWeatheredMaterialOverrides(inst, 0.46f, new Color(0.92f, 0.85f, 0.74f), "hero_home");
                    else
                        ApplyWeatheredMaterialOverrides(inst, 0.68f, new Color(0.95f, 0.89f, 0.78f), "struct");
                }

                var col = inst.GetComponent<BoxCollider>();
                if (!col && !entry.hasCollider && st.role != "bridge")
                {
                    col = inst.AddComponent<BoxCollider>();
                    col.size = entry.size;
                    col.center = new Vector3(0f, entry.minY + entry.size.y * 0.5f, 0f);
                }

                if (st.addDoorLight)
                {
                    Bounds wb = ComputeInstanceRendererBounds(inst, pos, entry.size * scale);
                    Vector3 doorLightPos = new Vector3(pos.x + 0.95f, pos.y + 1.85f, wb.min.z - 0.42f);
                    CreatePointLight($"Light_{st.id}", doorLightPos, new Color(1.0f, 0.72f, 0.36f), 6.5f, 6.8f, lightParent);
                    if (st.id == "hero_home")
                    {
                        Vector3 winLightPos = new Vector3(pos.x - wb.extents.x * 0.52f, pos.y + 1.80f, wb.min.z - 0.35f);
                        CreatePointLight($"Light_{st.id}_window", winLightPos, new Color(1.0f, 0.74f, 0.38f), 3.8f, 4.6f, lightParent);
                        CreateChimneySmoke(new Vector3(pos.x - 0.15f, wb.max.y + 0.05f, pos.z - 0.10f), lightParent);
                    }
                }
            }
        }


        static float LoadCharacterHeight(string id, float fallback)
        {
            string path = Path.Combine(Application.dataPath, "Echo/character_heights.json");
            if (!File.Exists(path)) return fallback;
            try
            {
                string raw = File.ReadAllText(path).Trim();
                if (raw.StartsWith("[")) raw = "{\"items\":" + raw + "}";
                var list = JsonUtility.FromJson<CharHeightList>(raw);
                if (list.items != null)
                {
                    foreach (var row in list.items)
                        if (row.id == id && row.height > 0f) return row.height;
                }
            }
            catch { }
            return fallback;
        }

        static float MeasureOpaqueHeightPx(string pngPath)
        {
            var t = new Texture2D(2, 2);
            if (!t.LoadImage(File.ReadAllBytes(pngPath))) return 0f;
            var px = t.GetPixels32();
            int top = -1, bot = -1;
            for (int y = 0; y < t.height; y++)
            for (int x = 0; x < t.width; x++)
                if (px[y * t.width + x].a > 127) { if (bot < 0) bot = y; top = y; break; }
            UnityEngine.Object.DestroyImmediate(t);
            return top < 0 ? 0f : top - bot + 1;
        }

        static void PlacePortals(GridRoomPlan plan, Transform parent)
        {
            foreach (var pt in plan.portals)
            {
                var go = new GameObject(pt.id);
                go.transform.SetParent(parent, false);
                Vector3 pos = plan.GridToWorld(pt.gx + (pt.widthCells - 1) * 0.5f, pt.gz);
                go.transform.position = pos + Vector3.up * 1.0f;
                var box = go.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(pt.widthCells * GridRoomPlan.CellSize, 2.5f, GridRoomPlan.CellSize);
            }
        }


        static float SampleRoomGroundY(GridRoomPlan plan, Transform geometryRoot, float wx, float wz)
        {
            float halfX = plan.width * GridRoomPlan.CellSize * 0.5f;
            float maxZ = plan.depth * GridRoomPlan.CellSize;
            bool insideRoom = wx >= -halfX - 0.05f && wx <= halfX + 0.05f && wz >= -0.05f && wz <= maxZ + 0.05f;
            if (insideRoom)
            {
                if (GridRoomTerraceBuilder.TrySampleGeometryGroundY(geometryRoot, wx, wz, out float hitY))
                    return hitY;
                return GridRoomMeshBuilder.SampleTerrainHeight(plan, wx, wz);
            }
            return GridRoomMeshBuilder.SampleDistantValleyHeight(wx, wz);
        }

        static void GroundInstanceToTerrain(GameObject inst, GridRoomPlan plan, Transform geometryRoot, bool isStructure, bool isBridge, float embedDepth)
        {
            Physics.SyncTransforms();
            var renderers = inst.GetComponentsInChildren<Renderer>(true);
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

            Vector3 p = inst.transform.position;
            float targetY;
            if (isBridge)
            {
                float gL = SampleRoomGroundY(plan, geometryRoot, wb.min.x + 0.35f, p.z);
                float gR = SampleRoomGroundY(plan, geometryRoot, wb.max.x - 0.35f, p.z);
                float gS = SampleRoomGroundY(plan, geometryRoot, p.x, wb.min.z + 0.35f);
                float gN = SampleRoomGroundY(plan, geometryRoot, p.x, wb.max.z - 0.35f);
                targetY = Mathf.Max(Mathf.Min(gL, gR), Mathf.Min(gS, gN));
            }
            else if (isStructure)
            {
                float gCenter = SampleRoomGroundY(plan, geometryRoot, wb.center.x, wb.center.z);
                float rx = wb.extents.x * 0.72f;
                float rz = wb.extents.z * 0.72f;
                float minCornerY = float.MaxValue;
                for (int ix = -1; ix <= 1; ix += 2)
                for (int iz = -1; iz <= 1; iz += 2)
                {
                    float cy = SampleRoomGroundY(plan, geometryRoot, wb.center.x + ix * rx, wb.center.z + iz * rz);
                    if (cy < minCornerY) minCornerY = cy;
                }
                targetY = Mathf.Min(gCenter, minCornerY + 0.04f);
            }
            else
            {
                float gPivot = SampleRoomGroundY(plan, geometryRoot, p.x, p.z);
                float gCenter = SampleRoomGroundY(plan, geometryRoot, wb.center.x, wb.center.z);
                targetY = Mathf.Min(gPivot, gCenter);
            }

            float deltaY = (targetY - wb.min.y) - embedDepth;
            inst.transform.position = p + new Vector3(0f, deltaY, 0f);
        }

        static void BuildDistantValleyLandmarks(
            GridRoomPlan plan,
            PcgAssetCatalog catalog,
            Transform bgParent,
            Transform lightParent,
            Scene scene,
            Transform geometryRoot)
        {
            // Keep clean rolling forest meadow horizon without canyon bridge/manor/windmill landmarks
            var vistaRoot = new GameObject("DistantValleyLandmarks");
            vistaRoot.transform.SetParent(bgParent, false);
        }


        [MenuItem("Echo/Build/Rebuild Room 01 (HD-2D)")]
        public static void BuildValidateAndCaptureRoom01()
        {
            BuildRoom01();
            CaptureMainCamera("local/grid-room/room01_ot2_main_v42.png", 1920, 1080);
            CaptureMainCamera("local/grid-room/room01_terrace_main.png", 1920, 1080);
            var overviewCamGo = GameObject.Find("RoomOverviewCam");
            var overviewCam = overviewCamGo ? overviewCamGo.GetComponent<Camera>() : null;
            if (overviewCam)
                CaptureCamera(overviewCam, "local/grid-room/room01_terrace_overview.png", 1920, 1080);
            EchoArchitectureGuard.ValidateAll();
        }

        static void CaptureMainCamera(string repoRelativeOutPath, int width, int height)
        {
            var cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (!cam)
            {
                Debug.LogError("[GridRoom] CaptureMainCamera failed: Main Camera not found.");
                return;
            }
            CaptureCamera(cam, repoRelativeOutPath, width, height);
        }

        static void CaptureCamera(Camera cam, string repoRelativeOutPath, int width, int height)
        {
            if (!cam) return;
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", repoRelativeOutPath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                // Warm Physics, CloudCookie, GoldenBounce & URP transforms then render
                foreach (var cc in UnityEngine.Object.FindObjectsByType<EchoRoomCloudCookie>(FindObjectsSortMode.None))
                    cc.ForceRender();
                foreach (var bnc in UnityEngine.Object.FindObjectsByType<EchoBounce>(FindObjectsSortMode.None))
                    bnc.ApplyBounce();
                Physics.SyncTransforms();
                VolumeManager.instance.Update(cam.transform, ~0);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                Debug.Log($"[GridRoom] Captured {width}x{height} -> {fullPath}");
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }
    }
}
