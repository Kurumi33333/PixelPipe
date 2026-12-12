using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Octopath Traveler II Dynamic Lantern Light Pool, HDR Core Tint, Batched Radial Halos &amp; Ground Light Pools:
    /// 1) Dynamically drives shared <c>GarlandLanternGlow</c> &amp; <c>HouseLanternGlow</c> unlit cores between Day amber and Dusk HDR jewel gold.
    /// 2) Renders soft additive warm radial halos on all town/terrace lanterns in a single batched draw call + terrain-draped warm ground
    ///    light pools beneath major posts, doorways, mistlamps, campfires, and Grand Chapel Stairs (visible 50–120m away at zero light cost).
    /// 3) Prioritizes a fixed pool of 8 real <see cref="LightRenderMode.ForcePixel"/> URP PointLights around the camera frustum focus
    ///    with &gt;= 4.5m spacing so warm physical firelight sculpts 3D cobblestones, stone retaining walls, stair risers, and sprites.</summary>
    public sealed class EchoLanternLights : MonoBehaviour
    {
        public static EchoLanternLights Instance { get; private set; }

        const int RealLightCount = 8;
        const float MinLightSpacing = 4.5f;
        const float MinLightSpacingSqr = MinLightSpacing * MinLightSpacing;
        const float MaxLightFocusDist = 85f;
        const float ScoreInterval = 0.15f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        static readonly Color DayCoreHdr = new Color(1.75f, 0.62f, 0.20f, 1f);
        static readonly Color DuskCoreHdr = new Color(2.85f, 1.15f, 0.34f, 1f);
        static readonly Color PointLightTint = new Color(1.0f, 0.66f, 0.28f, 1f);

        struct LanternAnchor
        {
            public Vector3 haloPos;
            public Vector3 lightPos;
            public Vector2 poolXZ;
            public float haloRadius;
            public float poolRadius;
            public float priorityBonus;
            public float seed;
            public bool hasHalo;
            public bool hasGroundPool;
            public bool canHaveLight;
            public float score;
        }

        sealed class LightSlot
        {
            public Light light;
            public Transform tr;
            public int activeAnchor = -1;
            public int pendingAnchor = -1;
            public float fade;
            public float seed;
        }

        readonly List<LanternAnchor> anchors = new List<LanternAnchor>(192);
        readonly List<int> haloAnchorIndices = new List<int>(192);
        readonly List<int> candidateOrder = new List<int>(128);
        readonly List<int> chosenLightAnchors = new List<int>(RealLightCount);
        readonly List<Material> glowCoreMaterials = new List<Material>(4);
        readonly LightSlot[] slots = new LightSlot[RealLightCount];

        Material additiveMat;
        Texture2D smoothGlowTex;
        bool usingEchoMoteShader;

        MeshFilter haloFilter;
        MeshRenderer haloRenderer;
        Mesh haloMesh;
        Vector3[] haloVerts = Array.Empty<Vector3>();
        Vector2[] haloUvs = Array.Empty<Vector2>();
        Color32[] haloCols = Array.Empty<Color32>();
        int[] haloTris = Array.Empty<int>();

        MeshFilter poolFilter;
        MeshRenderer poolRenderer;
        Mesh poolMesh;
        Color32[] poolCols = Array.Empty<Color32>();
        float lastPoolAlpha = -1f;

        Transform cachedPlayer;
        float nextScoreTime;
        float nextPlayerCheck;

        public static void Boot()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, "-nolanterns", StringComparison.OrdinalIgnoreCase))
                    return;
            }
            if (Instance) return;
            var go = new GameObject("EchoLanternLights");
            DontDestroyOnLoad(go);
            go.AddComponent<EchoLanternLights>();
        }

        void Awake()
        {
            if (Instance && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // Reserve URP's 8 per-object pixel light slots for our camera-prioritized ForcePixel lantern pools
            // while allowing EchoLanterns to keep its emissive window clones active.
            EchoLightLookSettings.MaxLampWindowLights = 0;

            EnsureAdditiveMaterial();
            CreateBatchRenderers();
            CreatePointLightPool();

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void Start()
        {
            if (SceneManager.GetActiveScene().name != "FxLab" && SceneManager.GetActiveScene().name != "Boot")
                StartCoroutine(ScanRoutine());
        }

        void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                Instance = null;
            }
            if (haloMesh) Destroy(haloMesh);
            if (poolMesh) Destroy(poolMesh);
            if (additiveMat) Destroy(additiveMat);
            if (smoothGlowTex) Destroy(smoothGlowTex);
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive && scene.name != "Valley") return;
            StopAllCoroutines();
            ClearSceneState();
            if (scene.name != "FxLab" && scene.name != "Boot")
                StartCoroutine(ScanRoutine());
        }

        IEnumerator ScanRoutine()
        {
            bool baked = EchoValleySceneManifest.IsAnyLoadedValleyBaked();
            // When Valley is pre-baked, lanterns exist on frame 0; otherwise wait 2.1s for runtime builders.
            yield return new WaitForSecondsRealtime(baked ? 0.1f : 2.1f);
            CollectAnchorsAndBuildBatches();
            EvaluatePointLights(instant: true);

            if (!baked)
            {
                // Re-scan once more at 8.5s total after EchoTownMaterials' secondary pass upgrades StageCluster cottages.
                yield return new WaitForSecondsRealtime(6.4f);
                CollectAnchorsAndBuildBatches();
                EvaluatePointLights(instant: false);
            }
        }

        void ClearSceneState()
        {
            anchors.Clear();
            haloAnchorIndices.Clear();
            candidateOrder.Clear();
            chosenLightAnchors.Clear();
            glowCoreMaterials.Clear();
            cachedPlayer = null;
            lastPoolAlpha = -1f;

            if (haloMesh) haloMesh.Clear();
            if (poolMesh) poolMesh.Clear();
            if (haloRenderer) haloRenderer.enabled = false;
            if (poolRenderer) poolRenderer.enabled = false;

            for (int i = 0; i < RealLightCount; i++)
            {
                slots[i].activeAnchor = -1;
                slots[i].pendingAnchor = -1;
                slots[i].fade = 0f;
                if (slots[i].light)
                {
                    slots[i].light.intensity = 0f;
                    slots[i].light.enabled = false;
                }
            }
        }

        static Texture2D BuildSmoothRadialGlowTexture()
        {
            const int Size = 128;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true)
            {
                name = "EchoLanternSmoothRadialGlow",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0
            };
            var px = new Color32[Size * Size];
            float half = Size * 0.5f;
            for (int y = 0; y < Size; y++)
            {
                float dy = (y + 0.5f - half) / half;
                for (int x = 0; x < Size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float u = Mathf.Clamp01(1f - r);
                    // Jewel-like concentrated center + silky exponential falloff, strictly 0 at quad edge (zero square borders!)
                    float core = Mathf.Pow(u, 4.2f) * 0.80f;
                    float aura = Mathf.Pow(u, 2.0f) * 0.20f;
                    float rimFade = Mathf.SmoothStep(1.0f, 0.84f, r);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt((core + aura) * rimFade * 255f), 0, 255);
                    px[y * Size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        void EnsureAdditiveMaterial()
        {
            if (additiveMat) return;

            if (!smoothGlowTex) smoothGlowTex = BuildSmoothRadialGlowTexture();
            Texture discTex = smoothGlowTex;
            Shader moteSh = Shader.Find("Echo/Mote");
            if (moteSh)
            {
                usingEchoMoteShader = true;
                additiveMat = new Material(moteSh) { name = "EchoLanternHaloAdditive" };
                additiveMat.SetTexture("_MainTex", discTex);
                additiveMat.renderQueue = (int)RenderQueue.Transparent + 2;
                return;
            }

            usingEchoMoteShader = false;
            Shader partSh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (partSh)
            {
                additiveMat = new Material(partSh) { name = "EchoLanternHaloAdditive" };
                if (additiveMat.HasProperty("_BaseMap")) additiveMat.SetTexture("_BaseMap", discTex);
                if (additiveMat.HasProperty("_MainTex")) additiveMat.SetTexture("_MainTex", discTex);
                if (additiveMat.HasProperty(BaseColorId)) additiveMat.SetColor(BaseColorId, Color.white);
                if (additiveMat.HasProperty("_Surface")) additiveMat.SetFloat("_Surface", 1f);
                if (additiveMat.HasProperty("_Blend")) additiveMat.SetFloat("_Blend", 2f);
                if (additiveMat.HasProperty("_SrcBlend")) additiveMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (additiveMat.HasProperty("_DstBlend")) additiveMat.SetFloat("_DstBlend", (float)BlendMode.One);
                if (additiveMat.HasProperty("_SrcBlendAlpha")) additiveMat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (additiveMat.HasProperty("_DstBlendAlpha")) additiveMat.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
                if (additiveMat.HasProperty("_ZWrite")) additiveMat.SetFloat("_ZWrite", 0f);
                if (additiveMat.HasProperty("_Cull")) additiveMat.SetFloat("_Cull", (float)CullMode.Off);
                additiveMat.SetOverrideTag("RenderType", "Transparent");
                additiveMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                additiveMat.renderQueue = (int)RenderQueue.Transparent + 2;
                return;
            }

            Shader sprSh = Shader.Find("Sprites/Default");
            additiveMat = new Material(sprSh) { name = "EchoLanternHaloFallback", mainTexture = discTex };
        }

        void CreateBatchRenderers()
        {
            var haloGo = new GameObject("LanternHalosBatch");
            haloGo.transform.SetParent(transform, false);
            haloMesh = new Mesh { name = "EchoLanternHalosMesh", indexFormat = IndexFormat.UInt32 };
            haloMesh.MarkDynamic();
            haloFilter = haloGo.AddComponent<MeshFilter>();
            haloFilter.sharedMesh = haloMesh;
            haloRenderer = haloGo.AddComponent<MeshRenderer>();
            haloRenderer.sharedMaterial = additiveMat;
            haloRenderer.shadowCastingMode = ShadowCastingMode.Off;
            haloRenderer.receiveShadows = false;
            haloRenderer.lightProbeUsage = LightProbeUsage.Off;
            haloRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            haloRenderer.allowOcclusionWhenDynamic = false;
            haloRenderer.enabled = false;

            var poolGo = new GameObject("LanternGroundPoolsBatch");
            poolGo.transform.SetParent(transform, false);
            poolMesh = new Mesh { name = "EchoLanternGroundPoolsMesh", indexFormat = IndexFormat.UInt32 };
            poolMesh.MarkDynamic();
            poolFilter = poolGo.AddComponent<MeshFilter>();
            poolFilter.sharedMesh = poolMesh;
            poolRenderer = poolGo.AddComponent<MeshRenderer>();
            poolRenderer.sharedMaterial = additiveMat;
            poolRenderer.shadowCastingMode = ShadowCastingMode.Off;
            poolRenderer.receiveShadows = false;
            poolRenderer.lightProbeUsage = LightProbeUsage.Off;
            poolRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            poolRenderer.allowOcclusionWhenDynamic = false;
            poolRenderer.enabled = false;
        }

        void CreatePointLightPool()
        {
            for (int i = 0; i < RealLightCount; i++)
            {
                var lgo = new GameObject("EchoLanternPointLight_" + i);
                lgo.transform.SetParent(transform, false);
                var lt = lgo.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.shadows = LightShadows.None;
                lt.renderMode = LightRenderMode.ForcePixel;
                lt.color = PointLightTint;
                lt.range = 7.5f;
                lt.intensity = 0f;
                lt.enabled = false;

                slots[i] = new LightSlot
                {
                    light = lt,
                    tr = lgo.transform,
                    activeAnchor = -1,
                    pendingAnchor = -1,
                    fade = 0f,
                    seed = i * 1.731f + 0.37f
                };
            }
        }

        // ------------------------------------------------------------------ Anchor Extraction & Batch Mesh Build
        void CollectAnchorsAndBuildBatches()
        {
            anchors.Clear();
            haloAnchorIndices.Clear();
            glowCoreMaterials.Clear();
            lastPoolAlpha = -1f;

            // Cache shared unlit glow materials created by EchoTownStage & EchoHouseDetails.
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m) continue;
                if (m.name == "GarlandLanternGlow" || m.name == "HouseLanternGlow")
                {
                    if (!glowCoreMaterials.Contains(m))
                        glowCoreMaterials.Add(m);
                }
            }

            // 1 & 3. Extract GarlandLanternCores (24-vert cubes) & match TownStage LanternPostCol posts + market pergolas + garlands.
            var garlandCubes = new List<Vector3>(96);
            var allFilters = FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < allFilters.Length; i++)
            {
                var mf = allFilters[i];
                if (!mf || !mf.sharedMesh) continue;
                if (mf.name == "TownLanternGarlands" || mf.sharedMesh.name == "GarlandLanternCores")
                    ExtractBoxCenters(mf.sharedMesh, mf.transform, 0.22f, garlandCubes);
            }

            bool[] garlandClaimed = new bool[garlandCubes.Count];
            var allTransforms = FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            // 1a. TownStage timber lantern posts (LanternPostCol -> crossarm lantern ~ postPos + up * 1.45f, snapped to exact core cube if present).
            for (int i = 0; i < allTransforms.Length; i++)
            {
                var tr = allTransforms[i];
                if (!tr || tr.name != "LanternPostCol") continue;
                Vector3 approx = tr.position + Vector3.up * 1.45f;
                if (approx.x < -500f) continue;

                int bestCube = -1;
                float bestD2 = 1.35f * 1.35f;
                for (int c = 0; c < garlandCubes.Count; c++)
                {
                    if (garlandClaimed[c]) continue;
                    float dx = garlandCubes[c].x - tr.position.x;
                    float dz = garlandCubes[c].z - tr.position.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestD2 && Mathf.Abs(garlandCubes[c].y - approx.y) < 1.6f)
                    {
                        bestD2 = d2;
                        bestCube = c;
                    }
                }

                Vector3 corePos = bestCube >= 0 ? garlandCubes[bestCube] : approx;
                if (bestCube >= 0) garlandClaimed[bestCube] = true;

                TryAddAnchor(new LanternAnchor
                {
                    haloPos = corePos,
                    lightPos = corePos + Vector3.down * 0.14f,
                    poolXZ = new Vector2(corePos.x, corePos.z),
                    haloRadius = 0.62f,
                    poolRadius = 2.90f,
                    priorityBonus = 5.6f,
                    hasHalo = true,
                    hasGroundPool = true,
                    canHaveLight = true
                }, 0.45f);
            }

            // 1b & 3. Remaining GarlandLanternCores: market pergolas + S1 Grand Stairs & Central Plaza garlands!
            int garlandSeq = 0;
            for (int c = 0; c < garlandCubes.Count; c++)
            {
                if (garlandClaimed[c]) continue;
                Vector3 pos = garlandCubes[c];
                if (pos.x < -500f) continue;

                float gy = SafeHeight(pos.x, pos.z, pos.y - 3.2f);
                float relH = pos.y - gy;

                bool isPergola = relH < 2.95f;
                bool overGrandStairs = pos.x >= -11.2f && pos.x <= 0.4f && pos.z >= 12.2f && pos.z <= 28.5f;
                bool overCentralPlaza = (pos.x * pos.x + pos.z * pos.z) <= 16.5f * 16.5f;

                bool pickLight;
                bool pickPool;
                float bonus;
                if (isPergola)
                {
                    pickLight = true;
                    pickPool = true;
                    bonus = 5.3f;
                }
                else if (overGrandStairs)
                {
                    pickLight = (garlandSeq % 2) == 0;
                    pickPool = (garlandSeq % 2) == 0;
                    bonus = 5.2f;
                }
                else if (overCentralPlaza)
                {
                    pickLight = (garlandSeq % 2) == 0;
                    pickPool = (garlandSeq % 3) == 0;
                    bonus = 4.2f;
                }
                else
                {
                    pickLight = (garlandSeq % 3) == 0;
                    pickPool = (garlandSeq % 3) == 0;
                    bonus = 3.2f;
                }
                garlandSeq++;

                TryAddAnchor(new LanternAnchor
                {
                    haloPos = pos,
                    lightPos = pos + Vector3.down * 0.12f,
                    poolXZ = new Vector2(pos.x, pos.z),
                    haloRadius = isPergola ? 0.58f : 0.48f,
                    poolRadius = overGrandStairs ? 2.80f : 2.50f,
                    priorityBonus = bonus,
                    hasHalo = true,
                    hasGroundPool = pickPool,
                    canHaveLight = pickLight
                }, 0.32f);
            }

            // 2. House lanterns (MeshFilter named "House lanterns" -> cluster centers of crossed 24-vert octagonal boxes).
            var houseCores = new List<Vector3>(16);
            for (int i = 0; i < allFilters.Length; i++)
            {
                var mf = allFilters[i];
                if (!mf || !mf.sharedMesh || mf.name != "House lanterns") continue;
                if (mf.transform.position.x < -500f) continue;

                // Resolve parent house center so PointLight & GroundPool step slightly outward from the facade wall.
                Vector3 houseCenter = mf.transform.position;
                Transform houseRoot = mf.transform.parent ? mf.transform.parent.parent : null;
                if (houseRoot && houseRoot.TryGetComponent<Renderer>(out var hr))
                    houseCenter = hr.bounds.center;
                else if (mf.transform.parent && mf.transform.parent.TryGetComponent<Renderer>(out var pr))
                    houseCenter = pr.bounds.center;

                houseCores.Clear();
                ExtractBoxCenters(mf.sharedMesh, mf.transform, 0.38f, houseCores);
                for (int k = 0; k < houseCores.Count; k++)
                {
                    Vector3 corePos = houseCores[k];
                    float gy = SafeHeight(corePos.x, corePos.z, corePos.y - 2.2f);
                    float relH = corePos.y - gy;
                    bool isDoorway = relH < 3.45f;

                    Vector3 outDir = new Vector3(corePos.x - houseCenter.x, 0f, corePos.z - houseCenter.z);
                    if (outDir.sqrMagnitude > 0.001f) outDir.Normalize();
                    else outDir = Vector3.back;

                    TryAddAnchor(new LanternAnchor
                    {
                        haloPos = corePos,
                        lightPos = corePos + outDir * (isDoorway ? 1.08f : 0.78f) + Vector3.down * 0.12f,
                        poolXZ = new Vector2(corePos.x + outDir.x * 0.85f, corePos.z + outDir.z * 0.85f),
                        haloRadius = isDoorway ? 0.54f : 0.45f,
                        poolRadius = 2.55f,
                        priorityBonus = isDoorway ? 5.4f : 2.3f,
                        hasHalo = true,
                        hasGroundPool = isDoorway,
                        canHaveLight = true
                    }, 0.40f);
                }
            }

            // 4a. Scene Lamp / LampGlow / 01_雾灯柱 Mistlamps / 17_暖光街道灯柱 / 20_路灯.
            for (int i = 0; i < allTransforms.Length; i++)
            {
                var tr = allTransforms[i];
                if (!tr || tr.IsChildOf(transform)) continue;
                if (tr.position.x < -500f) continue;

                string n = tr.name;
                Vector3 lampPos;
                if (string.Equals(n, "LampGlow", StringComparison.OrdinalIgnoreCase))
                {
                    lampPos = tr.position;
                }
                else if (n.StartsWith("01_雾灯柱", StringComparison.Ordinal) ||
                         n.StartsWith("17_暖光街道灯柱", StringComparison.Ordinal) ||
                         n.StartsWith("20_路灯", StringComparison.Ordinal) ||
                         string.Equals(n, "Lamp", StringComparison.OrdinalIgnoreCase))
                {
                    if (HasChildNamed(tr, "LampGlow")) continue;
                    lampPos = tr.position + Vector3.up * 3.5f;
                }
                else
                {
                    continue;
                }

                TryAddAnchor(new LanternAnchor
                {
                    haloPos = lampPos,
                    lightPos = lampPos + Vector3.down * 0.15f,
                    poolXZ = new Vector2(lampPos.x, lampPos.z),
                    haloRadius = 0.65f,
                    poolRadius = 3.00f,
                    priorityBonus = 5.3f,
                    hasHalo = true,
                    hasGroundPool = true,
                    canHaveLight = true
                }, 0.85f);
            }

            // 4b. Campfires (篝火 / EchoFire).
            var fires = EchoFire.All;
            for (int i = 0; i < fires.Count; i++)
            {
                if (!fires[i] || fires[i].transform.position.x < -500f) continue;
                Vector3 fp = fires[i].transform.position + Vector3.up * 0.80f;
                TryAddAnchor(new LanternAnchor
                {
                    haloPos = fp,
                    lightPos = fp + Vector3.up * 0.35f,
                    poolXZ = new Vector2(fp.x, fp.z),
                    haloRadius = 0.68f,
                    poolRadius = 3.15f,
                    priorityBonus = 4.9f,
                    hasHalo = true,
                    hasGroundPool = true,
                    canHaveLight = true
                }, 0.90f);
            }

            // 4c. House_Home front porch doorway!
            var homeGo = GameObject.Find("House_Home");
            if (homeGo && homeGo.activeInHierarchy)
            {
                var houseComp = homeGo.GetComponent<EchoHouse>();
                Vector3 doorLocal = houseComp ? houseComp.doorCenter : new Vector3(0f, 1.5f, -6f);
                Vector3 doorWorld = homeGo.transform.TransformPoint(doorLocal);

                Vector3 homeCenter = homeGo.transform.position;
                var extTr = homeGo.transform.Find("Exterior/Model");
                if (extTr && extTr.TryGetComponent<Renderer>(out var extR))
                    homeCenter = extR.bounds.center;

                Vector3 porchOut = new Vector3(doorWorld.x - homeCenter.x, 0f, doorWorld.z - homeCenter.z);
                if (porchOut.sqrMagnitude > 0.001f) porchOut.Normalize();
                else porchOut = Vector3.back;

                Vector3 porchHalo = doorWorld + Vector3.up * 0.95f + porchOut * 0.45f;
                TryAddAnchor(new LanternAnchor
                {
                    haloPos = porchHalo,
                    lightPos = doorWorld + Vector3.up * 0.85f + porchOut * 1.15f,
                    poolXZ = new Vector2(doorWorld.x + porchOut.x * 1.05f, doorWorld.z + porchOut.z * 1.05f),
                    haloRadius = 0.58f,
                    poolRadius = 2.85f,
                    priorityBonus = 5.8f,
                    hasHalo = true,
                    hasGroundPool = true,
                    canHaveLight = true
                }, 0.80f);
            }

            RebuildHaloBatchMesh();
            RebuildGroundPoolBatchMesh();
        }

        static bool HasChildNamed(Transform root, string targetName)
        {
            var children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != root && string.Equals(children[i].name, targetName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static void ExtractBoxCenters(Mesh mesh, Transform tr, float mergeDist, List<Vector3> outCenters)
        {
            if (!mesh || !mesh.isReadable) return;
            Vector3[] verts = mesh.vertices;
            if (verts == null || verts.Length < 24) return;

            float mergeSqr = mergeDist * mergeDist;
            int startCount = outCenters.Count;
            Matrix4x4 l2w = tr.localToWorldMatrix;

            for (int b = 0; b + 23 < verts.Length; b += 24)
            {
                Vector3 min = verts[b];
                Vector3 max = verts[b];
                for (int k = 1; k < 24; k++)
                {
                    Vector3 v = verts[b + k];
                    if (v.x < min.x) min.x = v.x;
                    if (v.y < min.y) min.y = v.y;
                    if (v.z < min.z) min.z = v.z;
                    if (v.x > max.x) max.x = v.x;
                    if (v.y > max.y) max.y = v.y;
                    if (v.z > max.z) max.z = v.z;
                }

                Vector3 worldC = l2w.MultiplyPoint3x4((min + max) * 0.5f);
                bool duplicate = false;
                for (int j = startCount; j < outCenters.Count; j++)
                {
                    if ((outCenters[j] - worldC).sqrMagnitude <= mergeSqr)
                    {
                        outCenters[j] = (outCenters[j] + worldC) * 0.5f;
                        duplicate = true;
                        break;
                    }
                }
                if (!duplicate) outCenters.Add(worldC);
            }
        }

        void TryAddAnchor(LanternAnchor candidate, float dedupDist)
        {
            float d2Max = dedupDist * dedupDist;
            for (int i = 0; i < anchors.Count; i++)
            {
                if ((anchors[i].haloPos - candidate.haloPos).sqrMagnitude <= d2Max)
                {
                    // Upgrade existing anchor if the new match carries higher priority or ground pool support.
                    var cur = anchors[i];
                    if (candidate.priorityBonus > cur.priorityBonus) cur.priorityBonus = candidate.priorityBonus;
                    cur.hasGroundPool |= candidate.hasGroundPool;
                    cur.canHaveLight |= candidate.canHaveLight;
                    anchors[i] = cur;
                    return;
                }
            }

            candidate.seed = Mathf.Repeat(Mathf.Abs(candidate.haloPos.x * 12.9898f + candidate.haloPos.z * 78.233f + candidate.haloPos.y * 37.719f), 62.8318f);
            anchors.Add(candidate);
        }

        static float SafeHeight(float x, float z, float fallback)
        {
            if (Physics.Raycast(new Vector3(x, 38f, z), Vector3.down, out var hit, 64f, 1 << 8, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            if (!EchoTerrain.Active) return fallback;
            return EchoTerrain.Height(x, z);
        }

        void RebuildHaloBatchMesh()
        {
            haloAnchorIndices.Clear();
            for (int i = 0; i < anchors.Count; i++)
                if (anchors[i].hasHalo) haloAnchorIndices.Add(i);

            int n = haloAnchorIndices.Count;
            if (n == 0)
            {
                haloMesh.Clear();
                haloRenderer.enabled = false;
                return;
            }

            int vCount = n * 4;
            int tCount = n * 6;
            if (haloVerts.Length != vCount)
            {
                haloVerts = new Vector3[vCount];
                haloUvs = new Vector2[vCount];
                haloCols = new Color32[vCount];
                haloTris = new int[tCount];
            }

            Vector3 minB = new Vector3(1e9f, 1e9f, 1e9f);
            Vector3 maxB = new Vector3(-1e9f, -1e9f, -1e9f);

            for (int i = 0; i < n; i++)
            {
                Vector3 p = anchors[haloAnchorIndices[i]].haloPos;
                minB = Vector3.Min(minB, p);
                maxB = Vector3.Max(maxB, p);

                int vi = i * 4;
                haloVerts[vi] = p;
                haloVerts[vi + 1] = p;
                haloVerts[vi + 2] = p;
                haloVerts[vi + 3] = p;

                haloUvs[vi] = new Vector2(0f, 0f);
                haloUvs[vi + 1] = new Vector2(0f, 1f);
                haloUvs[vi + 2] = new Vector2(1f, 1f);
                haloUvs[vi + 3] = new Vector2(1f, 0f);

                int ti = i * 6;
                haloTris[ti] = vi;
                haloTris[ti + 1] = vi + 1;
                haloTris[ti + 2] = vi + 2;
                haloTris[ti + 3] = vi;
                haloTris[ti + 4] = vi + 2;
                haloTris[ti + 5] = vi + 3;
            }

            haloMesh.Clear();
            haloMesh.vertices = haloVerts;
            haloMesh.uv = haloUvs;
            haloMesh.colors32 = haloCols;
            haloMesh.triangles = haloTris;
            var bounds = new Bounds((minB + maxB) * 0.5f, (maxB - minB) + Vector3.one * 8f);
            haloMesh.bounds = bounds;
            haloRenderer.enabled = true;
        }

        void RebuildGroundPoolBatchMesh()
        {
            // Deduplicate ground pools within 2.4m XZ so twin doorway lanterns share one clean warm ground pool.
            var pools = new List<(Vector2 xz, float radius)>(64);
            for (int i = 0; i < anchors.Count; i++)
            {
                if (!anchors[i].hasGroundPool) continue;
                Vector2 xz = anchors[i].poolXZ;
                bool merged = false;
                for (int p = 0; p < pools.Count; p++)
                {
                    if ((pools[p].xz - xz).sqrMagnitude < 2.4f * 2.4f)
                    {
                        pools[p] = ((pools[p].xz + xz) * 0.5f, Mathf.Max(pools[p].radius, anchors[i].poolRadius));
                        merged = true;
                        break;
                    }
                }
                if (!merged) pools.Add((xz, anchors[i].poolRadius));
            }

            if (pools.Count == 0)
            {
                poolMesh.Clear();
                poolRenderer.enabled = false;
                return;
            }

            // 4x4 terrain-draped grid per pool (25 verts, 32 tris) so pools conform cleanly to 3D stone stairs & sloped paths.
            const int Grid = 4;
            const int Side = Grid + 1;
            const int VertsPerPool = Side * Side;
            const int TrisPerPool = Grid * Grid * 6;

            int totalVerts = pools.Count * VertsPerPool;
            int totalTris = pools.Count * TrisPerPool;
            var pVerts = new Vector3[totalVerts];
            var pUvs = new Vector2[totalVerts];
            poolCols = new Color32[totalVerts];
            var pTris = new int[totalTris];

            for (int p = 0; p < pools.Count; p++)
            {
                Vector2 center = pools[p].xz;
                float r = pools[p].radius;
                int vBase = p * VertsPerPool;
                int tBase = p * TrisPerPool;

                for (int gz = 0; gz < Side; gz++)
                {
                    float vz01 = gz / (float)Grid;
                    float oz = (vz01 * 2f - 1f) * r;
                    for (int gx = 0; gx < Side; gx++)
                    {
                        float vx01 = gx / (float)Grid;
                        float ox = (vx01 * 2f - 1f) * r;
                        float wx = center.x + ox;
                        float wz = center.y + oz;
                        float wy = SafeHeight(wx, wz, 0f) + 0.032f;

                        int vi = vBase + gz * Side + gx;
                        pVerts[vi] = new Vector3(wx, wy, wz);
                        pUvs[vi] = new Vector2(vx01, vz01);
                    }
                }

                int tw = tBase;
                for (int gz = 0; gz < Grid; gz++)
                {
                    for (int gx = 0; gx < Grid; gx++)
                    {
                        int i00 = vBase + gz * Side + gx;
                        int i10 = i00 + 1;
                        int i01 = i00 + Side;
                        int i11 = i01 + 1;

                        pTris[tw++] = i00;
                        pTris[tw++] = i01;
                        pTris[tw++] = i11;
                        pTris[tw++] = i00;
                        pTris[tw++] = i11;
                        pTris[tw++] = i10;
                    }
                }
            }

            poolMesh.Clear();
            poolMesh.vertices = pVerts;
            poolMesh.uv = pUvs;
            poolMesh.colors32 = poolCols;
            poolMesh.triangles = pTris;
            poolMesh.RecalculateBounds();
        }

        // ------------------------------------------------------------------ Camera-Prioritized 8-PointLight Scoring
        void EvaluatePointLights(bool instant)
        {
            if (anchors.Count == 0) return;
            var cam = Camera.main;
            if (!cam) return;

            if (!cachedPlayer && Time.unscaledTime >= nextPlayerCheck)
            {
                nextPlayerCheck = Time.unscaledTime + 1.0f;
                var pl = FindFirstObjectByType<EchoPlayer>();
                if (pl) cachedPlayer = pl.transform;
            }

            Vector3 camFwdFlat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (camFwdFlat.sqrMagnitude > 0.001f) camFwdFlat.Normalize();
            else camFwdFlat = Vector3.forward;

            Vector3 focus = cachedPlayer
                ? cachedPlayer.position + camFwdFlat * 8f
                : cam.transform.position + cam.transform.forward * 20f;

            candidateOrder.Clear();
            for (int i = 0; i < anchors.Count; i++)
            {
                var a = anchors[i];
                if (!a.canHaveLight) continue;

                float dist = Vector3.Distance(a.lightPos, focus);
                if (dist > MaxLightFocusDist) continue;

                Vector3 vp = cam.WorldToViewportPoint(a.lightPos);
                bool inView = vp.z > 0.5f && vp.x >= -0.15f && vp.x <= 1.15f && vp.y >= -0.15f && vp.y <= 1.15f;
                float offscreenPenalty = inView ? 0f : 32f;

                bool currentlyActive = false;
                for (int s = 0; s < RealLightCount; s++)
                {
                    if (slots[s].activeAnchor == i || slots[s].pendingAnchor == i)
                    {
                        currentlyActive = true;
                        break;
                    }
                }
                float hysteresisBonus = currentlyActive ? 1.8f : 0f;

                a.score = dist - a.priorityBonus + offscreenPenalty - hysteresisBonus;
                anchors[i] = a;
                candidateOrder.Add(i);
            }

            candidateOrder.Sort((ia, ib) => anchors[ia].score.CompareTo(anchors[ib].score));

            chosenLightAnchors.Clear();
            for (int c = 0; c < candidateOrder.Count && chosenLightAnchors.Count < RealLightCount; c++)
            {
                int idx = candidateOrder[c];
                Vector3 pos = anchors[idx].lightPos;

                bool tooClose = false;
                for (int j = 0; j < chosenLightAnchors.Count; j++)
                {
                    if ((anchors[chosenLightAnchors[j]].lightPos - pos).sqrMagnitude < MinLightSpacingSqr)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (!tooClose)
                    chosenLightAnchors.Add(idx);
            }

            // Sticky slot assignment: preserve existing slots first, then place newcomers into freed slots.
            bool[] slotKept = new bool[RealLightCount];
            bool[] chosenAssigned = new bool[chosenLightAnchors.Count];

            for (int j = 0; j < chosenLightAnchors.Count; j++)
            {
                int wantIdx = chosenLightAnchors[j];
                for (int s = 0; s < RealLightCount; s++)
                {
                    if (!slotKept[s] && slots[s].activeAnchor == wantIdx)
                    {
                        slots[s].pendingAnchor = wantIdx;
                        slotKept[s] = true;
                        chosenAssigned[j] = true;
                        break;
                    }
                }
            }

            for (int j = 0; j < chosenLightAnchors.Count; j++)
            {
                if (chosenAssigned[j]) continue;
                int wantIdx = chosenLightAnchors[j];

                // Prefer a completely idle slot (activeAnchor < 0) before evicting a fading slot.
                int bestSlot = -1;
                for (int s = 0; s < RealLightCount; s++)
                {
                    if (!slotKept[s] && slots[s].activeAnchor < 0) { bestSlot = s; break; }
                }
                if (bestSlot < 0)
                {
                    for (int s = 0; s < RealLightCount; s++)
                    {
                        if (!slotKept[s]) { bestSlot = s; break; }
                    }
                }
                if (bestSlot >= 0)
                {
                    slotKept[bestSlot] = true;
                    chosenAssigned[j] = true;
                    slots[bestSlot].pendingAnchor = wantIdx;
                    if (instant || slots[bestSlot].fade <= 0.01f)
                    {
                        slots[bestSlot].activeAnchor = wantIdx;
                        slots[bestSlot].tr.position = anchors[wantIdx].lightPos;
                        slots[bestSlot].seed = anchors[wantIdx].seed;
                        if (instant) slots[bestSlot].fade = 1f;
                    }
                }
            }

            for (int s = 0; s < RealLightCount; s++)
            {
                if (!slotKept[s])
                {
                    slots[s].pendingAnchor = -1;
                    if (instant)
                    {
                        slots[s].activeAnchor = -1;
                        slots[s].fade = 0f;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ Per-Frame Visual Updates
        void LateUpdate()
        {
            if (SceneManager.GetActiveScene().name == "FxLab" || anchors.Count == 0)
                return;

            bool hidden = EchoBattle.Active || EchoCamera.RoomActive;
            if (hidden)
            {
                if (haloRenderer && haloRenderer.enabled) haloRenderer.enabled = false;
                if (poolRenderer && poolRenderer.enabled) poolRenderer.enabled = false;
                for (int s = 0; s < RealLightCount; s++)
                    if (slots[s].light && slots[s].light.enabled) slots[s].light.enabled = false;
                return;
            }

            float rawBlend = EchoTimeOfDay.CurrentBlend;
            float t = Mathf.SmoothStep(0f, 1f, rawBlend);
            float time = Time.time;

            // 1. Update shared GarlandLanternGlow & HouseLanternGlow HDR unlit materials.
            Color coreHdr = Color.Lerp(DayCoreHdr, DuskCoreHdr, t);
            for (int i = glowCoreMaterials.Count - 1; i >= 0; i--)
            {
                var gm = glowCoreMaterials[i];
                if (!gm) { glowCoreMaterials.RemoveAt(i); continue; }
                if (gm.HasProperty(BaseColorId)) gm.SetColor(BaseColorId, coreHdr);
                if (gm.HasProperty(ColorId)) gm.SetColor(ColorId, coreHdr);
            }

            // 2. Re-score camera-prioritized 8 PointLights every 0.15s.
            if (Time.unscaledTime >= nextScoreTime)
            {
                nextScoreTime = Time.unscaledTime + ScoreInterval;
                EvaluatePointLights(instant: false);
            }

            // 3. Update the 8 ForcePixel PointLights (OFF in Daytime to keep matte ground free of specular noise -> Dusk: 13.5 intensity, 12.5m range + candle flicker).
            float dt = Time.deltaTime;
            float nightWeight = Mathf.SmoothStep(0.08f, 1.0f, rawBlend);
            float targetIntensity = Mathf.Lerp(0.0f, 13.5f, nightWeight);
            float targetRange = Mathf.Lerp(7.5f, 12.5f, nightWeight);
            float flickerAmp = Mathf.Lerp(0.0f, 0.06f, nightWeight);

            for (int s = 0; s < RealLightCount; s++)
            {
                var sl = slots[s];
                if (sl.pendingAnchor != sl.activeAnchor)
                {
                    sl.fade = Mathf.MoveTowards(sl.fade, 0f, dt * 4.8f);
                    if (sl.fade <= 0.001f)
                    {
                        sl.activeAnchor = sl.pendingAnchor;
                        if (sl.activeAnchor >= 0 && sl.activeAnchor < anchors.Count)
                        {
                            sl.tr.position = anchors[sl.activeAnchor].lightPos;
                            sl.seed = anchors[sl.activeAnchor].seed;
                        }
                    }
                }
                else if (sl.activeAnchor >= 0)
                {
                    sl.fade = Mathf.MoveTowards(sl.fade, 1f, dt * 3.4f);
                }
                else
                {
                    sl.fade = Mathf.MoveTowards(sl.fade, 0f, dt * 4.0f);
                }

                if (sl.fade > 0.004f && sl.activeAnchor >= 0)
                {
                    float flick = 1f + flickerAmp * Mathf.Sin(time * 6.1f + sl.seed) * (0.72f + 0.28f * Mathf.Cos(time * 10.9f + sl.seed * 1.7f));
                    sl.light.range = targetRange;
                    sl.light.intensity = targetIntensity * flick * sl.fade;
                    if (!sl.light.enabled) sl.light.enabled = true;
                }
                else if (sl.light.enabled)
                {
                    sl.light.intensity = 0f;
                    sl.light.enabled = false;
                }
            }

            // 4. Update single-draw-call batched camera-facing silky radial halos (alpha 0.06 in Day -> 0.24 in Dusk).
            var cam = Camera.main;
            if (cam && haloAnchorIndices.Count > 0)
            {
                if (!haloRenderer.enabled) haloRenderer.enabled = true;
                Vector3 camPos = cam.transform.position;
                Vector3 camRight = cam.transform.right;
                Vector3 camUp = cam.transform.up;

                float baseHaloAlpha = Mathf.Lerp(0.0f, 0.24f, nightWeight);
                float sizeScale = Mathf.Lerp(0.68f, 0.90f, nightWeight);
                float pulseAmp = Mathf.Lerp(0.02f, 0.07f, nightWeight);

                // Echo/Mote multiplies v.col.rgb by 1.6 in shader -> (0.85, 0.49, 0.15) * 1.6 = (1.36, 0.78, 0.24) warm HDR halo!
                byte rByte = usingEchoMoteShader ? (byte)217 : (byte)255;
                byte gByte = usingEchoMoteShader ? (byte)125 : (byte)148;
                byte bByte = usingEchoMoteShader ? (byte)38  : (byte)46;

                int count = haloAnchorIndices.Count;
                for (int i = 0; i < count; i++)
                {
                    var a = anchors[haloAnchorIndices[i]];
                    float pulse = 1f + pulseAmp * Mathf.Sin(time * 3.1f + a.seed);
                    float rad = a.haloRadius * sizeScale * (0.97f + 0.03f * pulse);

                    Vector3 toCam = camPos - a.haloPos;
                    float distSq = toCam.sqrMagnitude;
                    float dist = Mathf.Sqrt(Mathf.Max(0.01f, distSq));
                    Vector3 center = distSq > 0.01f ? a.haloPos + toCam * (0.10f / dist) : a.haloPos;

                    // Gently attenuate distant (>24m) string halos so lined-up stair lanterns twinkle delicately without over-stacking.
                    float distAtten = Mathf.Lerp(1.0f, 0.52f, Mathf.InverseLerp(24f, 68f, dist));

                    Vector3 rx = camRight * rad;
                    Vector3 ry = camUp * rad;
                    int vi = i * 4;
                    haloVerts[vi]     = center - rx - ry;
                    haloVerts[vi + 1] = center - rx + ry;
                    haloVerts[vi + 2] = center + rx + ry;
                    haloVerts[vi + 3] = center + rx - ry;

                    byte alphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(baseHaloAlpha * distAtten * pulse * 255f), 0, 255);
                    var col = new Color32(rByte, gByte, bByte, alphaByte);
                    haloCols[vi]     = col;
                    haloCols[vi + 1] = col;
                    haloCols[vi + 2] = col;
                    haloCols[vi + 3] = col;
                }

                haloMesh.vertices = haloVerts;
                haloMesh.colors32 = haloCols;
            }

            // 5. Update single-draw-call terrain-draped warm ground light-pool discs (alpha 0.0 in Day -> 0.14 in Dusk).
            float poolAlpha = Mathf.Lerp(0.0f, 0.14f, t);
            if (poolCols.Length > 0)
            {
                if (poolAlpha <= 0.002f)
                {
                    if (poolRenderer.enabled) poolRenderer.enabled = false;
                    lastPoolAlpha = 0f;
                }
                else
                {
                    if (!poolRenderer.enabled) poolRenderer.enabled = true;
                    if (Mathf.Abs(poolAlpha - lastPoolAlpha) > 0.003f)
                    {
                        lastPoolAlpha = poolAlpha;
                        // Echo/Mote multiplies v.col.rgb by 1.6 -> (159, 92, 29)/255 * 1.6 = exact Color(1.00, 0.58, 0.18)!
                        byte pr = usingEchoMoteShader ? (byte)159 : (byte)255;
                        byte pg = usingEchoMoteShader ? (byte)92  : (byte)148;
                        byte pb = usingEchoMoteShader ? (byte)29  : (byte)46;
                        byte pa = (byte)Mathf.Clamp(Mathf.RoundToInt(poolAlpha * 255f), 0, 255);
                        var pCol = new Color32(pr, pg, pb, pa);
                        for (int i = 0; i < poolCols.Length; i++)
                            poolCols[i] = pCol;
                        poolMesh.colors32 = poolCols;
                    }
                }
            }
        }
    }
}
