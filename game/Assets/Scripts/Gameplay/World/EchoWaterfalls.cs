using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Direction 3 (Part A): Procedural HD-2D Tiered Cliff Waterfalls & Carved Stone Spillways.
    /// Waits 1.6s (after EchoTerraceScene's 1.75x valley expansion and EchoRiverFlow's world-metre rebuild), dynamically scans
    /// Valley/River's true shoreline edges, and constructs 3 scenic waterfalls with grounded Layer 8 stonework & wet cliff backing,
    /// 2-layer 2.8 m/s scrolling pixel-art water curtains with HDR sun glints, churning pixel-foam plunge collars, and rising mist.</summary>
    public class EchoWaterfalls : MonoBehaviour
    {
        const float WaterY = EchoTerrain.WaterY; // -0.55f
        const float ScrollSpeed = 2.8f;          // downward water streak velocity in m/s

        struct RiverSection
        {
            public Vector3 center;
            public Vector3 westRibbon;
            public Vector3 eastRibbon;
            public Vector3 downstream;
        }

        struct BankAnchor
        {
            public bool valid;
            public Vector3 shorePos;     // exact wet shoreline point (Ground == WaterY)
            public Vector3 forward;      // horizontal unit direction pouring into the river
            public Vector3 right;        // horizontal unit axis across the waterfall face
            public float plungeReach;    // horizontal distance from shorePos into deep channel
        }

        struct WaterfallSpec
        {
            public string name;
            public float zMin, zMax, zPrefer;
            public bool eastBank;
            public bool twoTier;
            public bool culvertArch;
            public float crestHeightAboveWater;
            public float midHeightAboveWater;
            public float topWidth;
            public float bottomWidth;
        }

        [SerializeField] bool isBaked;
        readonly List<ParticleSystem> sunSyncedParticles = new List<ParticleSystem>();
        readonly List<float> baseParticleAlphas = new List<float>();
        readonly List<Object> runtimeAssets = new List<Object>();
        float nextSunSync;

        public static void Boot()
        {
            if (SceneManager.GetActiveScene().name == "FxLab") return;
            var args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args, "-nowaterfalls") >= 0 || System.Array.IndexOf(args, "-nolook2") >= 0) return;
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || FindFirstObjectByType<EchoWaterfalls>()) return;
            new GameObject("EchoWaterfalls").AddComponent<EchoWaterfalls>();
        }

#if UNITY_EDITOR
        public static EchoWaterfalls BakeInEditor(Transform worldGenRoot)
        {
            var sections = ScanRiverSections();
            if (sections.Count < 8)
            {
                Debug.LogWarning("[Waterfalls] Valley/River mesh not found or too short; skipping bake.");
                return null;
            }
            Shader riverSh = Shader.Find("Echo/River");
            if (!riverSh) return null;

            var go = new GameObject("EchoWaterfalls");
            if (worldGenRoot) go.transform.SetParent(worldGenRoot, false);
            var wf = go.AddComponent<EchoWaterfalls>();
            wf.isBaked = true;
            wf.BuildAllWaterfalls(sections, riverSh);
            wf.runtimeAssets.Clear(); // persisted into ValleyBaked*.asset by EchoValleyBaker
            return wf;
        }
#endif

        IEnumerator Start()
        {
            if (isBaked)
            {
                BindBakedParticles();
                yield break;
            }

            // Wait 1.6s so EchoTerraceScene (0s), EchoRiverFlow (1.0s), and EchoTownMaterials (1.45s) have settled
            yield return new WaitForSeconds(1.6f);
            if (SceneManager.GetActiveScene().name == "FxLab" || !EchoTerrain.Active)
            {
                Destroy(gameObject);
                yield break;
            }

            var sections = ScanRiverSections();
            if (sections.Count < 8)
            {
                Debug.LogWarning("[Waterfalls] Valley/River mesh not found or too short; skipping.");
                Destroy(gameObject);
                yield break;
            }

            Shader riverSh = Shader.Find("Echo/River");
            if (!riverSh)
            {
                Destroy(gameObject);
                yield break;
            }

            BuildAllWaterfalls(sections, riverSh);
        }

        void BindBakedParticles()
        {
            sunSyncedParticles.Clear();
            baseParticleAlphas.Clear();
            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
            {
                if (!ps) continue;
                float alpha = ps.name == "RisingPixelMist" ? 0.28f : 0.86f;
                sunSyncedParticles.Add(ps);
                baseParticleAlphas.Add(alpha);
            }
        }

        void Update()
        {
            if (Time.time < nextSunSync || sunSyncedParticles.Count == 0) return;
            nextSunSync = Time.time + 0.35f;

            Light sun = RenderSettings.sun;
            float sunFactor = sun ? Mathf.Clamp01(sun.intensity / 2.2f) : 1f;
            Color sunCol = sun ? sun.color : Color.white;
            Color litTint = Color.Lerp(
                new Color(0.56f, 0.70f, 0.84f, 1f),
                new Color(Mathf.Lerp(0.88f, sunCol.r, 0.30f), Mathf.Lerp(0.96f, sunCol.g, 0.25f), Mathf.Lerp(1.0f, sunCol.b, 0.20f), 1f),
                sunFactor);
            float lum = Mathf.Lerp(0.30f, 1.0f, sunFactor);

            for (int i = 0; i < sunSyncedParticles.Count; i++)
            {
                var ps = sunSyncedParticles[i];
                if (!ps) continue;
                var main = ps.main;
                main.startColor = new Color(litTint.r * lum, litTint.g * lum, litTint.b * lum,
                    baseParticleAlphas[i] * Mathf.Lerp(0.55f, 1.0f, sunFactor));
            }
        }

        void OnDestroy()
        {
            if (isBaked) return;
            for (int i = 0; i < runtimeAssets.Count; i++)
            {
                if (runtimeAssets[i]) EchoWorldState.SafeDestroy(runtimeAssets[i]);
            }
            runtimeAssets.Clear();
        }

        T Track<T>(T asset) where T : Object
        {
            if (asset) runtimeAssets.Add(asset);
            return asset;
        }

        // ------------------------------------------------------------------
        // Dynamic 1.75x River Mesh & True Shoreline Scanner
        // ------------------------------------------------------------------
        static List<RiverSection> ScanRiverSections()
        {
            var result = new List<RiverSection>();
            GameObject riverGo = GameObject.Find("Valley/River");
            MeshFilter mf = riverGo ? riverGo.GetComponent<MeshFilter>() : null;
            if (!mf || !mf.sharedMesh)
            {
                foreach (var cand in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
                {
                    if (cand && cand.name == "River" && cand.sharedMesh && cand.sharedMesh.vertexCount >= 16)
                    {
                        mf = cand;
                        break;
                    }
                }
            }
            if (!mf || !mf.sharedMesh || !mf.sharedMesh.isReadable) return result;

            Mesh mesh = mf.sharedMesh;
            Vector3[] verts = mesh.vertices;
            Transform tr = mf.transform;

            // EchoRiverFlow subdivides into 15 columns (Columns + 1); raw strip has 2 columns
            int cols = (mesh.name.Contains("(flow)") && verts.Length % 15 == 0) ? 15 : 2;
            int rows = verts.Length / cols;
            if (rows < 4) return result;

            var centers = new Vector3[rows];
            var westPts = new Vector3[rows];
            var eastPts = new Vector3[rows];

            for (int k = 0; k < rows; k++)
            {
                Vector3 wA = tr.TransformPoint(verts[k * cols]);
                Vector3 wB = tr.TransformPoint(verts[k * cols + (cols - 1)]);
                centers[k] = (wA + wB) * 0.5f;
                if (wA.x <= wB.x) { westPts[k] = wA; eastPts[k] = wB; }
                else              { westPts[k] = wB; eastPts[k] = wA; }
            }

            for (int k = 0; k < rows; k++)
            {
                Vector3 pPrev = centers[Mathf.Max(0, k - 2)];
                Vector3 pNext = centers[Mathf.Min(rows - 1, k + 2)];
                Vector3 flow = pNext - pPrev;
                flow.y = 0f;
                flow = flow.sqrMagnitude > 1e-6f ? flow.normalized : Vector3.back;

                result.Add(new RiverSection
                {
                    center = centers[k],
                    westRibbon = westPts[k],
                    eastRibbon = eastPts[k],
                    downstream = flow
                });
            }
            return result;
        }

        static List<Bounds> GatherObstacleBounds()
        {
            var list = new List<Bounds>();
            string[] waterKeys = { "低拱石桥", "木桥", "水车", "木码头", "小木船" };
            string[] landKeys = { "East_pavilion", "East_temple", "03_旅舍" };
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r || !r.gameObject.activeInHierarchy) continue;
                string nm = r.name;
                string pnm = r.transform.parent ? r.transform.parent.name : "";
                bool matched = false;
                for (int i = 0; i < waterKeys.Length; i++)
                {
                    if (nm.Contains(waterKeys[i]) || pnm.Contains(waterKeys[i]))
                    {
                        Bounds b = r.bounds;
                        b.Expand(new Vector3(2.6f, 6f, 2.6f));
                        list.Add(b);
                        matched = true;
                        break;
                    }
                }
                if (matched) continue;
                for (int i = 0; i < landKeys.Length; i++)
                {
                    if (nm.Contains(landKeys[i]) || pnm.Contains(landKeys[i]))
                    {
                        Bounds b = r.bounds;
                        b.Expand(new Vector3(0.45f, 4f, 0.45f));
                        list.Add(b);
                        break;
                    }
                }
            }
            return list;
        }

        static BankAnchor FindExactBankAnchor(List<RiverSection> sections, WaterfallSpec spec, List<Bounds> obstacles)
        {
            BankAnchor best = default;
            float bestScore = float.MaxValue;

            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                float z = sec.center.z;
                if (z < spec.zMin || z > spec.zMax) continue;

                // Walk from deep channel center outward to the ribbon edge to locate exact Ground == WaterY shoreline
                Vector3 outer = spec.eastBank ? sec.eastRibbon : sec.westRibbon;
                Vector3 inner = sec.center;
                Vector3 shore = Vector3.Lerp(inner, outer, 0.55f);
                bool foundWet = false;

                const int Steps = 48;
                for (int s = 0; s <= Steps; s++)
                {
                    float frac = s / (float)Steps;
                    Vector3 sample = Vector3.Lerp(inner, outer, frac);
                    float g = EchoTerrain.Ground(sample.x, sample.z);
                    if (g <= WaterY - 0.02f)
                    {
                        shore = sample;
                        foundWet = true;
                    }
                    else if (foundWet)
                    {
                        // Interpolate exact WaterY crossing
                        Vector3 prev = Vector3.Lerp(inner, outer, (s - 1) / (float)Steps);
                        float gPrev = EchoTerrain.Ground(prev.x, prev.z);
                        float tCross = Mathf.Clamp01((WaterY - gPrev) / Mathf.Max(1e-4f, g - gPrev));
                        shore = Vector3.Lerp(prev, sample, tCross);
                        break;
                    }
                }
                if (!foundWet) continue;
                shore.y = WaterY;

                if (EchoTerraceScene.IsStairChute(shore.x, shore.z)) continue;

                bool hitObs = false;
                for (int o = 0; o < obstacles.Count; o++)
                {
                    if (obstacles[o].Contains(new Vector3(shore.x, obstacles[o].center.y, shore.z)))
                    {
                        hitObs = true;
                        break;
                    }
                }
                if (hitObs) continue;

                // Inward vector from bank into the river, angled subtly downstream so water enters with natural momentum
                Vector3 toCenter = inner - shore;
                toCenter.y = 0f;
                if (toCenter.sqrMagnitude < 0.25f) continue;
                float channelHalfW = toCenter.magnitude;
                Vector3 inward = (toCenter.normalized + sec.downstream * 0.20f).normalized;

                float reach = Mathf.Clamp(channelHalfW * 0.34f, 1.05f, 1.65f);
                Vector3 plungeTest = shore + inward * reach;
                if (EchoTerrain.Ground(plungeTest.x, plungeTest.z) > WaterY - 0.20f) continue;

                float score = Mathf.Abs(z - spec.zPrefer);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = new BankAnchor
                    {
                        valid = true,
                        shorePos = shore,
                        forward = inward,
                        right = Vector3.Cross(Vector3.up, inward).normalized,
                        plungeReach = reach
                    };
                }
            }
            return best;
        }

        // ------------------------------------------------------------------
        // Procedural Waterfall Builder
        // ------------------------------------------------------------------
        void BuildAllWaterfalls(List<RiverSection> sections, Shader riverSh)
        {
            var specs = new[]
            {
                // 1. East Sanctuary Cliff Waterfall (beside Eastern Sanctuary pavilion & bamboo grove, visible in Sanctuary vista)
                new WaterfallSpec
                {
                    name = "Waterfall_EastSanctuary",
                    zMin = -106.0f, zMax = -96.0f, zPrefer = -101.2f,
                    eastBank = true,
                    twoTier = true,
                    culvertArch = false,
                    crestHeightAboveWater = 3.75f,
                    midHeightAboveWater = 1.80f,
                    topWidth = 2.10f,
                    bottomWidth = 2.45f
                },
                // 2. Village Inn / Millrace Stone Spillway Cascade (West bank near Inn & upstream of village stone bridge)
                new WaterfallSpec
                {
                    name = "Waterfall_VillageMillrace",
                    zMin = -3.5f, zMax = 16.5f, zPrefer = 10.8f,
                    eastBank = false,
                    twoTier = false,
                    culvertArch = true,
                    crestHeightAboveWater = 2.25f,
                    midHeightAboveWater = 0f,
                    topWidth = 1.65f,
                    bottomWidth = 1.92f
                },
                // 3. Northern Gorge Headwater Cascade (upstream where river emerges from northern valley cliffs)
                new WaterfallSpec
                {
                    name = "Waterfall_NorthernGorge",
                    zMin = 53.0f, zMax = 66.5f, zPrefer = 59.2f,
                    eastBank = false,
                    twoTier = true,
                    culvertArch = false,
                    crestHeightAboveWater = 4.55f,
                    midHeightAboveWater = 2.20f,
                    topWidth = 2.35f,
                    bottomWidth = 2.75f
                }
            };

            var obstacles = GatherObstacleBounds();
            Texture2D auxTex = Track(MakePixelWaterfallTex());
            Texture2D mistTex = Track(MakePixelMistTex());
            Texture2D dropTex = Track(MakePixelDropletTex());

            Material matCarvedStone = Track(MakeStoneMaterial("WF_CarvedStone", "EchoGround/steps_flagstone_d", "EchoGround/steps_flagstone_n",
                1.35f, new Color(0.94f, 0.92f, 0.88f, 1f), 0.25f, 0.06f));
            Material matWallStone = Track(MakeStoneMaterial("WF_WallStone", "EchoGround/wall_stone_d", "EchoGround/wall_stone_n",
                1.30f, new Color(0.90f, 0.88f, 0.85f, 1f), 0.26f, 0.04f));
            Material matWetCliff = Track(MakeStoneMaterial("WF_WetCliff", "EchoGround/cliff_d", "EchoGround/cliff_n",
                1.45f, new Color(0.28f, 0.34f, 0.37f, 1f), 0.38f, 0.02f));
            Material matMossRock = Track(MakeMossBoulderMaterial());

            string[] rockPaths = { "EchoStage/rock_var_a", "EchoStage/rock_var_b", "EchoStage/rock_var_c" };
            var rockPrefabs = new List<GameObject>();
            for (int i = 0; i < rockPaths.Length; i++)
            {
                var pf = Resources.Load<GameObject>(rockPaths[i]);
                if (pf) rockPrefabs.Add(pf);
            }

            // Shared waterfall water & plunge materials
            Material matCurtainInner = Track(MakeWaterMaterial("WF_CurtainInner", riverSh, 1, 3020, auxTex,
                new Color(0.12f, 0.62f, 0.73f, 1f), new Color(0.94f, 0.99f, 1.0f, 1f), 0.86f, ScrollSpeed, 0.85f));
            Material matCurtainOuter = Track(MakeWaterMaterial("WF_CurtainOuter", riverSh, 1, 3025, auxTex,
                new Color(0.36f, 0.82f, 0.91f, 1f), new Color(0.97f, 0.99f, 1.0f, 1f), 0.78f, ScrollSpeed, 1.25f));
            Material matPlungeCollar = Track(MakeWaterMaterial("WF_PlungeCollar", riverSh, 2, 3010, auxTex,
                new Color(0.16f, 0.65f, 0.75f, 1f), new Color(0.97f, 0.99f, 1.0f, 1f), 0.94f, ScrollSpeed, 1.15f));

            int builtCount = 0;
            for (int i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                BankAnchor anchor = FindExactBankAnchor(sections, spec, obstacles);
                if (!anchor.valid)
                {
                    Debug.LogWarning($"[Waterfalls] Could not resolve riverbank anchor for {spec.name}");
                    continue;
                }

                ClearOverlappingTrees(anchor.shorePos - anchor.forward * 1.6f, spec.bottomWidth * 1.15f + 2.2f);
                SpawnSingleWaterfall(spec, anchor, i, matCarvedStone, matWallStone, matWetCliff, matMossRock,
                    rockPrefabs, matCurtainInner, matCurtainOuter, matPlungeCollar, mistTex, dropTex);
                builtCount++;
            }

            Physics.SyncTransforms();
            Debug.Log($"[Waterfalls] Built {builtCount} HD-2D cascading riverbank waterfalls.");
        }

        void SpawnSingleWaterfall(WaterfallSpec spec, BankAnchor anchor, int seedIdx,
            Material matCarved, Material matWall, Material matWetCliff, Material matMossRock, List<GameObject> rockPrefabs,
            Material matInner, Material matOuter, Material matCollar, Texture2D mistTex, Texture2D dropTex)
        {
            var wfRoot = new GameObject(spec.name);
            wfRoot.layer = 8;
            wfRoot.transform.SetParent(transform, false);
            wfRoot.transform.SetPositionAndRotation(anchor.shorePos, Quaternion.LookRotation(anchor.forward, Vector3.up));

            float yTop = spec.crestHeightAboveWater; // local Y relative to shorePos (which sits at WaterY = -0.55f)
            float yMid = spec.midHeightAboveWater;

            // 1. Carved Stone Spillway Chute Lip + Wet Darkened Cliff Backing (Layer 8)
            Mesh stoneMesh = Track(BuildSpillwayAndCliffMesh(spec));
            var stoneGo = new GameObject("SpillwayAndWetCliff");
            stoneGo.layer = 8;
            stoneGo.transform.SetParent(wfRoot.transform, false);
            stoneGo.AddComponent<MeshFilter>().sharedMesh = stoneMesh;
            var stoneMr = stoneGo.AddComponent<MeshRenderer>();
            stoneMr.sharedMaterials = new[] { matWall, matCarved, matWetCliff };
            stoneMr.shadowCastingMode = ShadowCastingMode.On;
            stoneMr.receiveShadows = true;
            stoneGo.AddComponent<MeshCollider>().sharedMesh = stoneMesh;

            // Flanking mossy cliff boulders + half-submerged splash rock at river foot (detected by EchoWaterLife!)
            SpawnFlankingRocks(wfRoot.transform, spec, anchor, seedIdx, rockPrefabs, matMossRock);

            // 2. 2-Layer Scrolling Pixel-Art Water Curtain Meshes (2.8 m/s downward scroll + HDR sun glints)
            if (spec.twoTier)
            {
                // Upper cascade: top spillway lip (z = -0.82) -> mid splash shelf (z = +0.02, y = yMid)
                float zLipTop = -0.82f;
                float zMidHit = 0.04f;
                SpawnCurtainPair(wfRoot.transform, "UpperCurtain",
                    zLipTop, yTop + 0.03f, zMidHit, yMid - 0.04f,
                    spec.topWidth, Mathf.Lerp(spec.topWidth, spec.bottomWidth, 0.45f), matInner, matOuter);

                // Churning foam collar on the mid-cliff step
                Mesh midCollar = Track(BuildPlungeCollarMesh(spec.name + "_MidCollar",
                    Mathf.Lerp(spec.topWidth, spec.bottomWidth, 0.5f) * 0.58f, 0.52f));
                MakeWaterPart(wfRoot.transform, "MidSplashCollar", midCollar, matCollar,
                    new Vector3(0f, yMid + 0.03f, zMidHit + 0.06f));

                // Lower main cascade: mid shelf lip (z = +0.16, y = yMid) -> river plunge (z = anchor.plungeReach, y = -0.08)
                SpawnCurtainPair(wfRoot.transform, "LowerCurtain",
                    0.16f, yMid + 0.02f, anchor.plungeReach, -0.08f,
                    Mathf.Lerp(spec.topWidth, spec.bottomWidth, 0.45f), spec.bottomWidth, matInner, matOuter);
            }
            else
            {
                // Single bold parabolic cascade out of the carved millrace culvert chute into the river
                float zLip = -0.35f;
                SpawnCurtainPair(wfRoot.transform, "MainCurtain",
                    zLip, yTop + 0.03f, anchor.plungeReach, -0.08f,
                    spec.topWidth, spec.bottomWidth, matInner, matOuter);
            }

            // 3. Churning White Pixel-Foam Plunge Collar flat on WaterY + 0.03f + Gentle Rising Mist & Sunlit Splash Droplets
            float collarRx = spec.bottomWidth * 0.72f + 0.45f;
            float collarRz = Mathf.Clamp(spec.bottomWidth * 0.58f + 0.40f, 1.15f, 1.95f);
            Mesh plungeMesh = Track(BuildPlungeCollarMesh(spec.name + "_PlungeCollar", collarRx, collarRz));
            MakeWaterPart(wfRoot.transform, "PlungeFoamCollar", plungeMesh, matCollar,
                new Vector3(0f, 0.03f, anchor.plungeReach + 0.12f));

            Vector3 plungeWorld = wfRoot.transform.TransformPoint(new Vector3(0f, 0.06f, anchor.plungeReach));
            SpawnMistPuffs(wfRoot.transform, plungeWorld, anchor.forward, spec.bottomWidth, mistTex);
            SpawnSplashDroplets(wfRoot.transform, plungeWorld, spec.bottomWidth, dropTex);

            Debug.Log($"[Waterfalls] {spec.name} anchored at shore ({anchor.shorePos.x:F1}, {anchor.shorePos.y:F2}, {anchor.shorePos.z:F1}) -> plunge reach {anchor.plungeReach:F2}m");
        }

        void SpawnCurtainPair(Transform parent, string baseName,
            float z0, float y0, float z1, float y1, float w0, float w1, Material matInner, Material matOuter)
        {
            Mesh innerM = Track(BuildCurtainMesh(baseName + "_Inner", z0, y0, z1, y1, w0, w1, 0f, -0.02f));
            Mesh outerM = Track(BuildCurtainMesh(baseName + "_Outer", z0, y0, z1, y1, w0 * 1.02f, w1 * 1.04f, 1f, 0.038f));
            MakeWaterPart(parent, baseName + "_Inner", innerM, matInner, Vector3.zero);
            MakeWaterPart(parent, baseName + "_Outer", outerM, matOuter, Vector3.zero);
        }

        static void MakeWaterPart(Transform parent, string name, Mesh m, Material mat, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.layer = 8;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        void SpawnFlankingRocks(Transform wfRoot, WaterfallSpec spec, BankAnchor anchor, int seedIdx,
            List<GameObject> prefabs, Material matMossRock)
        {
            if (prefabs.Count == 0 || !matMossRock) return;
            var rnd = new System.Random(8841 + seedIdx * 313);
            float halfW = spec.bottomWidth * 0.5f;

            // Left & right cliff shoulder rocks (upper & lower shoulders) seating the stonework naturally into the riverbank
            (Vector3 localPos, float scale)[] placements =
            {
                (new Vector3(-(halfW + 0.95f), spec.crestHeightAboveWater * 0.36f, -1.05f), spec.twoTier ? 1.45f : 1.05f),
                (new Vector3(+(halfW + 0.95f), spec.crestHeightAboveWater * 0.36f, -1.05f), spec.twoTier ? 1.42f : 1.02f),
                (new Vector3(-(halfW + 0.72f), 0.18f, -0.15f), spec.twoTier ? 1.15f : 0.88f),
                (new Vector3(+(halfW + 0.72f), 0.18f, -0.15f), spec.twoTier ? 1.12f : 0.86f),
                // Rear bank tie-in crown rock behind the spring crest
                (new Vector3(0f, spec.crestHeightAboveWater * 0.55f, -2.55f), spec.twoTier ? 1.55f : 1.12f),
                // Half-submerged river splash boulder right beside the plunge collar (registered by EchoWaterLife at 12s!)
                (new Vector3(halfW * 0.52f, -0.12f, anchor.plungeReach * 0.72f), 0.72f)
            };

            for (int i = 0; i < placements.Length; i++)
            {
                if (spec.culvertArch && i == 4) continue; // Keep culvert arch rear terrace clean
                var pf = prefabs[(seedIdx + i) % prefabs.Count];
                var inst = Instantiate(pf, wfRoot);
                inst.name = "WF_CliffRock_" + i;
                inst.transform.localPosition = placements[i].localPos;
                inst.transform.localRotation = Quaternion.Euler(
                    ((float)rnd.NextDouble() - 0.5f) * 14f,
                    (float)rnd.NextDouble() * 360f,
                    ((float)rnd.NextDouble() - 0.5f) * 14f);
                inst.transform.localScale = new Vector3(
                    placements[i].scale * Mathf.Lerp(0.92f, 1.15f, (float)rnd.NextDouble()),
                    placements[i].scale * Mathf.Lerp(0.95f, 1.28f, (float)rnd.NextDouble()),
                    placements[i].scale * Mathf.Lerp(0.92f, 1.15f, (float)rnd.NextDouble()));

                foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.gameObject.layer = 8;
                    mr.sharedMaterial = matMossRock;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh && i < 5 && !mr.GetComponent<MeshCollider>())
                        mr.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                }
            }
        }

        static void ClearOverlappingTrees(Vector3 worldCenter, float radius)
        {
            float r2 = radius * radius;
            foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (!tr || !tr.gameObject.activeSelf) continue;
                if (!tr.name.StartsWith("tree_") && !tr.name.StartsWith("bush_")) continue;
                float dx = tr.position.x - worldCenter.x, dz = tr.position.z - worldCenter.z;
                if (dx * dx + dz * dz < r2)
                    tr.gameObject.SetActive(false);
            }
        }

        // ------------------------------------------------------------------
        // Mesh Builders: Grounded Stone Spillway, Parabolic Curtain & Plunge Collar
        // ------------------------------------------------------------------
        static Mesh BuildSpillwayAndCliffMesh(WaterfallSpec spec)
        {
            // Submesh 0 = WallStone (retaining buttresses & rear ramp), Submesh 1 = CarvedStone (spillway trough, cheeks & culvert lintel),
            // Submesh 2 = WetCliff (dark glistening wet stone backing directly under/behind the falling water)
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var tan = new List<Vector4>();
            var tris = new[] { new List<int>(), new List<int>(), new List<int>() };

            const float UvTile = 2.2f;

            void AddQuad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
            {
                Vector3 cross = Vector3.Cross(b - a, d - a);
                if (cross.sqrMagnitude < 1e-8f) cross = Vector3.Cross(c - b, d - b);
                Vector3 nn = cross.normalized;
                bool flip = Vector3.Dot(nn, outward) < 0f;
                if (flip) nn = -nn;

                Vector3 uAxis = Mathf.Abs(nn.y) > 0.85f ? Vector3.right : Vector3.Cross(Vector3.up, nn).normalized;
                if (uAxis.sqrMagnitude < 0.1f) uAxis = Vector3.right;
                Vector3 vAxis = Vector3.Cross(nn, uAxis).normalized;

                int baseIdx = v.Count;
                Vector3[] pts = { a, b, c, d };
                for (int i = 0; i < 4; i++)
                {
                    v.Add(pts[i]);
                    n.Add(nn);
                    uv.Add(new Vector2(Vector3.Dot(pts[i], uAxis) / UvTile, Vector3.Dot(pts[i], vAxis) / UvTile));
                    tan.Add(new Vector4(uAxis.x, uAxis.y, uAxis.z, 1f));
                }

                var tList = tris[sub];
                if (flip)
                {
                    tList.Add(baseIdx); tList.Add(baseIdx + 2); tList.Add(baseIdx + 1);
                    tList.Add(baseIdx); tList.Add(baseIdx + 3); tList.Add(baseIdx + 2);
                }
                else
                {
                    tList.Add(baseIdx); tList.Add(baseIdx + 1); tList.Add(baseIdx + 2);
                    tList.Add(baseIdx); tList.Add(baseIdx + 2); tList.Add(baseIdx + 3);
                }
            }

            void AddBox(int sub, float x0, float x1, float y0, float y1, float z0, float z1)
            {
                AddQuad(sub, new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.forward);
                AddQuad(sub, new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.back);
                AddQuad(sub, new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.left);
                AddQuad(sub, new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.right);
                AddQuad(sub, new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), Vector3.up);
            }

            float yFoot = -1.15f; // Rooted 1.15m below WaterY into riverbed & bank (zero floating!)
            float yTop = spec.crestHeightAboveWater;
            float hwTop = spec.topWidth * 0.5f;
            float hwBot = spec.bottomWidth * 0.5f;
            float cheekW = 0.46f;

            if (spec.twoTier)
            {
                float yMid = spec.midHeightAboveWater;
                float zCrestFront = -0.80f;
                float zCrestBack = -2.95f;
                float zMidFront = 0.18f;
                float outerW = hwBot + cheekW + 0.55f;

                // Main grounded cliff buttress core + tapered rear slope down into natural bank
                AddBox(0, -outerW, outerW, yFoot, yTop + 0.18f, zCrestBack, zCrestFront - 0.16f);
                // Tapered rear bank ramp so back of outcrop seats flush into the meadow/gorge slope
                float zRearFoot = zCrestBack - 1.85f;
                AddQuad(0, new Vector3(-outerW, yFoot, zRearFoot), new Vector3(-outerW, yTop + 0.18f, zCrestBack),
                           new Vector3(outerW, yTop + 0.18f, zCrestBack), new Vector3(outerW, yFoot, zRearFoot), new Vector3(0f, 0.65f, -0.76f));
                AddQuad(0, new Vector3(-outerW, yFoot, zRearFoot), new Vector3(-outerW, yFoot, zCrestBack),
                           new Vector3(-outerW, yTop + 0.18f, zCrestBack), new Vector3(-outerW, yFoot + 0.4f, zRearFoot), Vector3.left);
                AddQuad(0, new Vector3(outerW, yFoot, zCrestBack), new Vector3(outerW, yFoot, zRearFoot),
                           new Vector3(outerW, yFoot + 0.4f, zRearFoot), new Vector3(outerW, yTop + 0.18f, zCrestBack), Vector3.right);

                // Wet darkened upper cliff face + lower stepped wet cliff apron behind both waterfalls
                AddBox(2, -(hwTop + 0.25f), hwTop + 0.25f, yMid - 0.1f, yTop - 0.02f, zCrestFront - 0.22f, zCrestFront + 0.02f);
                AddBox(2, -(hwBot + 0.28f), hwBot + 0.28f, yFoot, yMid + 0.02f, zCrestFront - 0.22f, zMidFront);
                // Side retaining shoulders around lower tier
                AddBox(0, -outerW, -(hwBot + 0.18f), yFoot, yMid + 0.26f, zCrestFront - 0.20f, zMidFront - 0.06f);
                AddBox(0, hwBot + 0.18f, outerW, yFoot, yMid + 0.26f, zCrestFront - 0.20f, zMidFront - 0.06f);

                // Carved stone upper spillway trough floor & projecting rounded lip
                AddBox(1, -(hwTop + 0.08f), hwTop + 0.08f, yTop - 0.22f, yTop, zCrestBack + 0.55f, zCrestFront + 0.16f);
                // Left & right carved stone cheek blocks framing the upper crest chute
                AddBox(1, -(hwTop + cheekW + 0.08f), -hwTop, yTop - 0.25f, yTop + 0.44f, zCrestBack + 0.45f, zCrestFront + 0.10f);
                AddBox(1, hwTop, hwTop + cheekW + 0.08f, yTop - 0.25f, yTop + 0.44f, zCrestBack + 0.45f, zCrestFront + 0.10f);
                // Corbeled spring headstone cap behind the upper water channel
                AddBox(1, -(hwTop + cheekW), hwTop + cheekW, yTop + 0.36f, yTop + 0.72f, zCrestBack + 0.35f, zCrestBack + 1.15f);
                // Dark recessed spring chamber backplate
                AddBox(2, -hwTop, hwTop, yTop, yTop + 0.38f, zCrestBack + 0.45f, zCrestBack + 0.78f);

                // Carved mid-tier splash ledge coping stones
                AddBox(1, -(hwBot + 0.12f), hwBot + 0.12f, yMid - 0.18f, yMid, zCrestFront - 0.05f, zMidFront + 0.08f);
            }
            else
            {
                // Millrace Stone Culvert & Stepped Masonry Spillway Chute
                float zFront = -0.32f;
                float zBack = -2.55f;
                float outerW = hwBot + cheekW + 0.48f;

                // Solid masonry retaining wall rooted below riverbed + sloped rear embankment
                AddBox(0, -outerW, outerW, yFoot, yTop + 0.48f, zBack, zFront - 0.18f);
                float zRearFoot = zBack - 1.55f;
                AddQuad(0, new Vector3(-outerW, yFoot, zRearFoot), new Vector3(-outerW, yTop + 0.48f, zBack),
                           new Vector3(outerW, yTop + 0.48f, zBack), new Vector3(outerW, yFoot, zRearFoot), new Vector3(0f, 0.65f, -0.76f));

                // Wet darkened masonry apron directly behind the falling cascade
                AddBox(2, -(hwBot + 0.24f), hwBot + 0.24f, yFoot, yTop - 0.02f, zFront - 0.22f, zFront + 0.04f);

                // Projecting carved flagstone spillway trough & side cheek walls
                AddBox(1, -(hwTop + 0.08f), hwTop + 0.08f, yTop - 0.22f, yTop, zBack + 0.55f, zFront + 0.22f);
                AddBox(1, -(hwTop + cheekW), -hwTop, yTop - 0.24f, yTop + 0.52f, zBack + 0.40f, zFront + 0.16f);
                AddBox(1, hwTop, hwTop + cheekW, yTop - 0.24f, yTop + 0.52f, zBack + 0.40f, zFront + 0.16f);

                // Carved culvert arch lintel & parapet coping above the millrace mouth
                AddBox(1, -(outerW + 0.08f), outerW + 0.08f, yTop + 0.48f, yTop + 0.78f, zBack - 0.06f, zFront - 0.04f);
                AddBox(2, -hwTop, hwTop, yTop, yTop + 0.48f, zBack + 0.48f, zBack + 0.92f);
            }

            var mesh = new Mesh { name = spec.name + "_StoneMesh", indexFormat = IndexFormat.UInt32 };
            mesh.subMeshCount = 3;
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetUVs(0, uv);
            mesh.SetTangents(tan);
            for (int s = 0; s < 3; s++) mesh.SetTriangles(tris[s], s);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildCurtainMesh(string name, float z0, float y0, float z1, float y1,
            float w0, float w1, float layerKind, float normalOffset)
        {
            const int Cols = 14;
            const int Rows = 16;
            var v = new List<Vector3>((Cols + 1) * (Rows + 1));
            var n = new List<Vector3>((Cols + 1) * (Rows + 1));
            var uv = new List<Vector2>((Cols + 1) * (Rows + 1));
            var uv2 = new List<Vector2>((Cols + 1) * (Rows + 1));
            var tan = new List<Vector4>((Cols + 1) * (Rows + 1));
            var tri = new List<int>(Cols * Rows * 6);

            // Spine trajectory & cumulative arc length along the parabolic fall
            var spine = new Vector3[Rows + 1];
            var spineNrm = new Vector3[Rows + 1];
            var arcLen = new float[Rows + 1];

            for (int r = 0; r <= Rows; r++)
            {
                float t = r / (float)Rows;
                // Smooth horizontal launch over the carved chute lip, accelerating downward under gravity
                float z = Mathf.Lerp(z0, z1, Mathf.Pow(t, 0.86f));
                float y = Mathf.Lerp(y0, y1, 0.16f * t + 0.84f * t * t);
                spine[r] = new Vector3(0f, y, z);
                arcLen[r] = r == 0 ? 0f : arcLen[r - 1] + Vector3.Distance(spine[r - 1], spine[r]);
            }

            for (int r = 0; r <= Rows; r++)
            {
                Vector3 prev = spine[Mathf.Max(0, r - 1)];
                Vector3 next = spine[Mathf.Min(Rows, r + 1)];
                Vector3 dFlow = (next - prev).normalized;
                // In Unity left-handed coords, Cross(dFlow, Vector3.right) points UP (+Y) and OUTWARD (+Z)
                Vector3 nrm = Vector3.Cross(dFlow, Vector3.right).normalized;
                if (nrm.z < 0f) nrm = -nrm;
                spineNrm[r] = nrm;
            }

            float meanW = (w0 + w1) * 0.5f;
            for (int r = 0; r <= Rows; r++)
            {
                float t = r / (float)Rows;
                float w = Mathf.Lerp(w0, w1, t);
                for (int c = 0; c <= Cols; c++)
                {
                    float u = c / (float)Cols;
                    float x = (u - 0.5f) * w;
                    // Gentle convex bow across the curtain so raking sunlight catches 3D curvature
                    float archZ = Mathf.Sin(u * Mathf.PI) * 0.11f * (0.4f + 0.6f * t);
                    Vector3 sideTilt = new Vector3((u - 0.5f) * 0.35f, 0f, 0f);
                    Vector3 nrm = (spineNrm[r] + sideTilt).normalized;

                    Vector3 p = spine[r] + new Vector3(x, 0f, archZ) + nrm * normalOffset;
                    v.Add(p);
                    n.Add(nrm);
                    uv.Add(new Vector2(u * meanW, arcLen[r]));
                    uv2.Add(new Vector2(layerKind, t));
                    tan.Add(new Vector4(u, 0f, 1f, 1f));
                }
            }

            int stride = Cols + 1;
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    int a = r * stride + c;
                    int b = a + stride;
                    tri.Add(a); tri.Add(a + 1); tri.Add(b);
                    tri.Add(a + 1); tri.Add(b + 1); tri.Add(b);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, uv2);
            mesh.SetTangents(tan);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildPlungeCollarMesh(string name, float radiusX, float radiusZ)
        {
            const int Seg = 44;
            var v = new List<Vector3>(Seg + 2) { Vector3.zero };
            var n = new List<Vector3>(Seg + 2) { Vector3.up };
            var uv = new List<Vector2>(Seg + 2) { new Vector2(0.5f, 0.5f) };
            var uv2 = new List<Vector2>(Seg + 2) { Vector2.zero }; // 0 = waterfall plunge boil & concentric rings
            var tan = new List<Vector4>(Seg + 2) { new Vector4(0.5f, 0f, 1f, 1f) };
            var tri = new List<int>(Seg * 3);

            for (int i = 0; i <= Seg; i++)
            {
                float a = i / (float)Seg * Mathf.PI * 2f;
                float cx = Mathf.Cos(a), sz = Mathf.Sin(a);
                // Slightly flatter toward the cliff rear (sz < 0) so foam collar hugs the wet rock without sticking out behind it
                float rz = sz < 0f ? radiusZ * 0.62f : radiusZ;
                v.Add(new Vector3(cx * radiusX, 0f, sz * rz));
                n.Add(Vector3.up);
                uv.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + sz * 0.5f));
                uv2.Add(new Vector2(0f, 1f));
                tan.Add(new Vector4(0.5f, 0f, 1f, 1f));
                if (i < Seg)
                {
                    tri.Add(0);
                    tri.Add(i + 2);
                    tri.Add(i + 1);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, uv2);
            mesh.SetTangents(tan);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ------------------------------------------------------------------
        // Mist & HDR Splash Droplet Particle Systems
        // ------------------------------------------------------------------
        void SpawnMistPuffs(Transform parent, Vector3 worldPos, Vector3 forward, float width, Texture2D mistTex)
        {
            Shader pixSh = Resources.Load<Shader>("Shaders/EchoPixelSprite");
            if (!pixSh) pixSh = Shader.Find("Sprites/Default");
            if (!pixSh) return;

            var go = new GameObject("RisingPixelMist");
            go.layer = 8;
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(worldPos, Quaternion.identity);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            const float baseAlpha = 0.28f;
            var m = ps.main;
            m.loop = true;
            m.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.22f, 0.48f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.65f, 1.35f);
            m.startColor = new Color(0.90f, 0.96f, 1.0f, baseAlpha);
            m.gravityModifier = -0.045f; // Gently rises from the plunge pool
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.maxParticles = 36;
            m.playOnAwake = true;

            var em = ps.emission;
            em.rateOverTime = 11f;

            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(width * 0.85f, 0.18f, 0.75f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(forward.x * 0.15f, forward.x * 0.42f);
            vel.y = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            vel.z = new ParticleSystem.MinMaxCurve(forward.z * 0.15f, forward.z * 0.42f);

            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f), new Keyframe(0.5f, 1.0f), new Keyframe(1f, 1.45f)));

            var cl = ps.colorOverLifetime;
            cl.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.86f, 0.95f, 1.0f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.65f, 0.65f), new GradientAlphaKey(0f, 1f) });
            cl.color = grad;

            var mat = Track(new Material(pixSh) { name = "WF_PixelMist", renderQueue = 3034 });
            mat.SetTexture("_MainTex", mistTex);
            if (mat.HasProperty("_ZT")) mat.SetFloat("_ZT", (float)CompareFunction.LessEqual);
            if (mat.HasProperty("_Emit")) mat.SetFloat("_Emit", 1.0f); // Mist stays soft below Bloom threshold
            if (mat.HasProperty("_Lit")) mat.SetFloat("_Lit", 0f);

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            pr.renderMode = ParticleSystemRenderMode.Billboard;

            ps.Play();
            sunSyncedParticles.Add(ps);
            baseParticleAlphas.Add(baseAlpha);
        }

        void SpawnSplashDroplets(Transform parent, Vector3 worldPos, float width, Texture2D dropTex)
        {
            Shader pixSh = Resources.Load<Shader>("Shaders/EchoPixelSprite");
            if (!pixSh) pixSh = Shader.Find("Sprites/Default");
            if (!pixSh) return;

            var go = new GameObject("SplashHdrDroplets");
            go.layer = 8;
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(worldPos, Quaternion.identity);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            const float baseAlpha = 0.86f;
            var m = ps.main;
            m.loop = true;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.38f, 0.68f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.85f, 1.85f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.095f);
            m.startColor = new Color(0.92f, 0.98f, 1.0f, baseAlpha);
            m.gravityModifier = 0.62f;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.maxParticles = 64;
            m.playOnAwake = true;

            var em = ps.emission;
            em.rateOverTime = 46f;

            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = width * 0.48f;
            sh.radiusThickness = 0.35f;
            sh.rotation = new Vector3(-90f, 0f, 0f);

            var cl = ps.colorOverLifetime;
            cl.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.80f, 0.96f, 1.0f), 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            cl.color = grad;

            var mat = Track(new Material(pixSh) { name = "WF_HdrDroplet", renderQueue = 3036 });
            mat.SetTexture("_MainTex", dropTex);
            if (mat.HasProperty("_ZT")) mat.SetFloat("_ZT", (float)CompareFunction.LessEqual);
            if (mat.HasProperty("_Emit")) mat.SetFloat("_Emit", 2.20f); // Sunlit HDR splash glints!
            if (mat.HasProperty("_Knee")) mat.SetFloat("_Knee", 0.50f);
            if (mat.HasProperty("_Sat")) mat.SetFloat("_Sat", 0.65f);
            if (mat.HasProperty("_Tint")) mat.SetColor("_Tint", new Color(0.72f, 0.95f, 1.0f, 0.40f));
            if (mat.HasProperty("_Lit")) mat.SetFloat("_Lit", 0f);

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            pr.renderMode = ParticleSystemRenderMode.Billboard;

            ps.Play();
            sunSyncedParticles.Add(ps);
            baseParticleAlphas.Add(baseAlpha);
        }

        // ------------------------------------------------------------------
        // Materials & Procedural Point-Filtered Pixel Textures
        // ------------------------------------------------------------------
        static Material MakeWaterMaterial(string name, Shader riverSh, int mode, int queue, Texture2D auxTex,
            Color tint, Color crest, float alpha, float scrollSpeed, float glintBoost)
        {
            var mat = new Material(riverSh) { name = name, renderQueue = queue };
            mat.SetFloat("_WaterMode", mode);
            mat.SetTexture("_AuxTex", auxTex);
            mat.SetColor("_TintColor", tint);
            mat.SetColor("_CrestColor", crest);
            mat.SetFloat("_CurtainAlpha", alpha);
            mat.SetFloat("_ScrollSpeed", scrollSpeed);
            mat.SetFloat("_GlintBoost", glintBoost);
            return mat;
        }

        static Material MakeStoneMaterial(string name, string dPath, string nPath, float bumpScale, Color tint, float cavity, float bevel)
        {
            var td = Resources.Load<Texture2D>(dPath);
            var tn = Resources.Load<Texture2D>(nPath);
            if (td) EchoGroundTiles.Smooth(td);
            if (tn) EchoGroundTiles.Smooth(tn);

            Shader stoneSh = Shader.Find("Echo/TerraceStoneLit");
            if (stoneSh)
            {
                var mat = new Material(stoneSh) { name = name };
                if (td) mat.SetTexture("_MainTex", td);
                if (tn) mat.SetTexture("_BumpMap", tn);
                mat.SetColor("_Color", tint);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.SetFloat("_DetailBump", 0.30f);
                mat.SetFloat("_Cavity", cavity);
                mat.SetFloat("_BevelLift", bevel);
                return mat;
            }

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            var fb = new Material(urpLit) { name = name };
            if (td) fb.SetTexture("_BaseMap", td);
            if (tn) { fb.SetTexture("_BumpMap", tn); fb.SetFloat("_BumpScale", bumpScale); fb.EnableKeyword("_NORMALMAP"); }
            fb.SetColor("_BaseColor", tint);
            fb.SetFloat("_Smoothness", 0.08f);
            return fb;
        }

        static Material MakeMossBoulderMaterial()
        {
            Shader rockSh = Shader.Find("Echo/RockTriplanarLit");
            if (!rockSh) return MakeStoneMaterial("WF_RockFallback", "EchoGround/boulder_d", "EchoGround/boulder_n", 1.1f, Color.white, 0.25f, 0.03f);

            var mat = new Material(rockSh) { name = "WF_MossBoulder", enableInstancing = true };
            var bd = Resources.Load<Texture2D>("EchoGround/boulder_d");
            var bn = Resources.Load<Texture2D>("EchoGround/boulder_n");
            var md = Resources.Load<Texture2D>("EchoGround/moss_d");
            var mn = Resources.Load<Texture2D>("EchoGround/moss_n");
            if (bd) { EchoGroundTiles.Smooth(bd); mat.SetTexture("_CliffMap", bd); mat.SetTexture("_TopMap", bd); }
            if (bn) { EchoGroundTiles.Smooth(bn); mat.SetTexture("_CliffBump", bn); mat.SetTexture("_TopBump", bn); }
            if (md) { EchoGroundTiles.Smooth(md); mat.SetTexture("_MossMap", md); }
            if (mn) { EchoGroundTiles.Smooth(mn); mat.SetTexture("_MossBump", mn); }
            mat.SetColor("_Color", new Color(0.88f, 0.89f, 0.86f, 1f));
            mat.SetFloat("_Scale", 3.2f);
            mat.SetFloat("_BumpStrength", 1.10f);
            mat.SetFloat("_MossMix", 0.42f);
            return mat;
        }

        static Texture2D MakePixelWaterfallTex()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "EchoWaterfallPixelSheet",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    // R: crisp vertical pixel-stepped cascade ribbons (tileable across 64x64)
                    int ribbonId = x / 2;
                    float h0 = Hash(ribbonId, 11);
                    float h1 = Hash((ribbonId + 1) % (S / 2), 11);
                    float freq = 2f + Mathf.Floor(h0 * 3f);
                    float wave = 0.5f + 0.5f * Mathf.Sin(y / (float)S * Mathf.PI * 2f * freq + h0 * 6.283f);
                    float r = Mathf.Clamp01(Mathf.Lerp(h0, h1, (x & 1) * 0.35f) * (0.58f + 0.42f * wave));

                    // G: staggered pixel foam streaks & aerated droplets
                    int gx = (x + 1) / 2 % (S / 2), gy = (y / 4) % (S / 4);
                    float foamSeed = Hash(gx * 23 + gy * 41, 73);
                    float g = foamSeed > 0.46f ? Mathf.Clamp01((foamSeed - 0.40f) * 1.65f) : 0.08f;

                    // B: blocky pixel turbulence for ragged side-edge strands & plunge rings
                    int cx = (x / 4) % (S / 4), cy = (y / 4) % (S / 4);
                    float b = Hash(cx * 17 + cy * 31, 131);

                    // A: sparse HDR sun-glint bead mask
                    float a = Hash(x * 19 + y * 37, 199);

                    px[y * S + x] = new Color32(
                        (byte)Mathf.RoundToInt(r * 255f),
                        (byte)Mathf.RoundToInt(g * 255f),
                        (byte)Mathf.RoundToInt(b * 255f),
                        (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        static Texture2D MakePixelMistTex()
        {
            const int S = 16;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "EchoWaterfallPixelMist",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float nx = (x + 0.5f) / S * 2f - 1f;
                    float ny = (y + 0.5f) / S * 2f - 1f;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float puff = Mathf.Clamp01(1f - d) * (0.75f + 0.25f * Hash(x / 2, y / 2));
                    float stepped = Mathf.Floor(puff * 4f) / 4f;
                    px[y * S + x] = new Color(0.92f, 0.98f, 1.0f, stepped);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        static Texture2D MakePixelDropletTex()
        {
            const int S = 8;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "EchoWaterfallPixelDroplet",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float manhattan = Mathf.Abs(x - 3.5f) + Mathf.Abs(y - 3.5f);
                    if (manhattan > 3.6f) { px[y * S + x] = new Color32(0, 0, 0, 0); continue; }
                    Color c = manhattan <= 1.2f ? new Color(1.0f, 1.0f, 1.0f, 1.0f)
                            : manhattan <= 2.4f ? new Color(0.76f, 0.95f, 1.0f, 0.92f)
                                                : new Color(0.45f, 0.82f, 0.94f, 0.55f);
                    px[y * S + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        static float Hash(int a, int b)
        {
            unchecked
            {
                int n = a * 374761393 + b * 668265263;
                n = (n ^ (n >> 13)) * 1274126177;
                return ((n ^ (n >> 16)) & 0x7fffffff) / (float)0x7fffffff;
            }
        }
    }
}
