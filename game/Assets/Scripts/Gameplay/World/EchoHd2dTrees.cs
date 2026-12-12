using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>
    /// SpriteCook-split swaying HD-2D trees &amp; shrubs with hybrid 3-scale OpenGL normal maps (§662–§665).
    /// Replaces suitable 3D forest trees and shrubs across Valley using 7 species × 2 chiralities × 4 wind-phase
    /// shared PoseBuckets (56 shared RGBA32 color + Linear _NormalMap banks, 0 GC at runtime), opt-in _CanopyCutout,
    /// directional sun shadows, and a 128-slot nearby particle pool triggered only when outer foliage clusters move.
    /// Intentionally preserves 35m GiantTrees, EasternQuarter bamboo groves, deadwood/stumps, and BattleStage props.
    /// </summary>
    [ExecuteAlways]
    public sealed class EchoHd2dTrees : MonoBehaviour
    {
        [SerializeField] public bool spawnCuratedValleyShowcase = true;
        [SerializeField] public bool previewInEditMode = false;

        public static bool Enabled = true;
        public static int ActiveTreeCount { get; private set; }
        public static int ReplacedBroadleafCount { get; private set; }
        public static int ReplacedConiferCount { get; private set; }
        public static int ReplacedShrubCount { get; private set; }
        public static int ActiveBucketCount { get; private set; }
        public int PoseUpdateCount { get; private set; }
        public int ActiveParticleCount { get; private set; }
        public int TotalParticlesSpawned { get; private set; }

        const float PixelsPerUnit = 32f;
        const float PoseHz = 10f;
        const float TLoop = 7.70f;
        const float WavePeriod = 1.54f;
        const float WaveLength = 112f;
        const int PhaseBuckets = 4;
        const int MaxParticles = 128;
        const float NearbyRadius = 45f;

        static readonly string[] SpeciesOrder = { "oak", "pine", "maple", "birch", "willow", "cedar", "shrub" };

        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int NormalMapId = Shader.PropertyToID("_NormalMap");
        static readonly int NormalStrengthId = Shader.PropertyToID("_NormalStrength");
        static readonly int BumpId = Shader.PropertyToID("_Bump");
        static readonly int SwayId = Shader.PropertyToID("_Sway");
        static readonly int CutoffId = Shader.PropertyToID("_Cutoff");
        static readonly int CanopyCutoutId = Shader.PropertyToID("_CanopyCutout");

        static readonly (string id, float x, float z)[] CuratedMeadowShowcase =
        {
            ("oak", 54.5f, -18.5f),
            ("pine", 60.5f, -15.5f),
            ("maple", 66.5f, -18.8f),
        };

        struct GustSpec
        {
            public float t0;
            public float speed;
            public float length;
            public float strength;
        }

        static readonly GustSpec[] WorldGusts =
        {
            new GustSpec { t0 = 1.20f, speed = 185.0f, length = 52.0f, strength = 1.25f },
            new GustSpec { t0 = 2.50f, speed = 185.0f, length = 34.0f, strength = 0.72f },
        };

        struct PixelSpan
        {
            public ushort x;
            public ushort y;
            public Color32 col;
            public Color32 nrm;
        }

        sealed class ClumpLayer
        {
            public float cx;
            public float cy;
            public float w;
            public float h01;
            public PixelSpan[] pixels;
        }

        sealed class LeafParticlePack
        {
            public string id;
            public Texture2D colorTex;
            public Texture2D normalTex;
            public Sprite[] sprites;
            public Material mat;
        }

        sealed class TreeAsset
        {
            public string id;
            public int speciesIndex;
            public int chiral;
            public int cw;
            public int ch;
            public int y0;
            public int y1;
            public int yFootGuard;
            public int footCx;
            public float push;
            public float springPeriod;
            public float damping;
            public float trunkBend;
            public PixelSpan[] inside;
            public PixelSpan[] trunk;
            public ClumpLayer[] clumps;
            public LeafParticlePack leafPack;
        }

        sealed class PoseBucket
        {
            public int flatIndex;
            public TreeAsset asset;
            public Texture2D colorTex;
            public Texture2D normalTex;
            public Sprite sprite;
            public Material mat;
            public Color32[] scratchColorBuf;
            public Color32[] scratchNormalBuf;
            public int[] rowDxs;
            public int[] clumpDx;
            public int[] clumpDy;
            public int[] prevClumpDx;
            public int[] prevClumpDy;
            public int[] movedClumps;
            public int lastMovedCount;
            public float bucketOx;
            public float bucketOy;
            public float footWx;
            public float footWy;
            public float lean;
            public float vel;
            public ulong lastPoseHash;
            public bool initialized;
        }

        sealed class TreePlacement
        {
            public GameObject sourceObj;
            public GameObject artGo;
            public Transform artTr;
            public SpriteRenderer sr;
            public PoseBucket bucket;
            public Vector3 rootPos;
            public float groundY;
            public float scale;
            public float emitAccum;
            public bool isShrub;
        }

        sealed class LeafParticle
        {
            public Transform tr;
            public SpriteRenderer sr;
            public LeafParticlePack pack;
            public Vector3 pos;
            public float groundY;
            public float age;
            public float maxLife;
            public float landedTime;
            public float phase;
            public float freq;
            public float baseVx;
            public float gustVx;
            public float fallSpeed;
            public float ampX;
            public float ampY;
            public int seed;
            public bool active;
            public bool landed;
        }

        readonly Dictionary<string, byte[]> rawBundles = new Dictionary<string, byte[]>();
        readonly Dictionary<string, LeafParticlePack> leafPacks = new Dictionary<string, LeafParticlePack>();
        readonly TreeAsset[,] chiralAssets = new TreeAsset[7, 2];
        readonly Dictionary<int, Color32[]> scratchColorPool = new Dictionary<int, Color32[]>();
        readonly Dictionary<int, Color32[]> scratchNormalPool = new Dictionary<int, Color32[]>();
        PoseBucket[] buckets;
        List<TreePlacement>[] nearbyByBucket;

        readonly List<TreePlacement> placements = new List<TreePlacement>();
        readonly HashSet<int> processedSources = new HashSet<int>();
        readonly List<MeshRenderer> hiddenRenderers = new List<MeshRenderer>();

        GameObject runtimeRootGo;
        Transform artRoot;
        Transform particleRoot;
        LeafParticle[] particlePool;
        readonly List<UnityEngine.Object> rootGroundingOwned = new List<UnityEngine.Object>();
        Shader spriteLitShader;
        int particleSeq;
        int lastPoseTick = int.MinValue;
        float nextNearbyScan;
        float nextVisibilitySync;
        float lastCamPitch = -999f;
        bool lastEnabledState = true;

        public static void Boot()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nohd2dtrees") >= 0) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TrySpawnInActiveScene();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TrySpawnInActiveScene();

        static void TrySpawnInActiveScene()
        {
            if (SceneManager.GetActiveScene().name == "FxLab" || SceneManager.GetActiveScene().name == "Boot") return;
            if (FindFirstObjectByType<EchoHd2dTrees>()) return;
            new GameObject("EchoHd2dTrees").AddComponent<EchoHd2dTrees>();
        }

#if UNITY_EDITOR
        /// <summary>Pre-hides 3D tree/bush MeshRenderers in the baked scene once at bake time so Edit Mode &amp; Play Mode
        /// display rest/animated HD-2D pixel trees immediately with zero scene dirtying and zero 3D-to-2D pop-in.</summary>
        public static int BakeHideSourceRenderersInEditor()
        {
            var all = FindObjectsByType<Transform>(FindObjectsSortMode.None);
            int hiddenCount = 0;
            for (int i = 0; i < all.Length; i++)
            {
                var tr = all[i];
                if (!tr || !tr.gameObject.activeInHierarchy) continue;
                if (!ClassifySourceName(tr.name, out _, out _, out _)) continue;
                if (IsExcludedHierarchy(tr)) continue;
                Vector3 wp = tr.position;
                bool dupShowcase = false;
                for (int c = 0; c < CuratedMeadowShowcase.Length; c++)
                {
                    float dx = wp.x - CuratedMeadowShowcase[c].x;
                    float dz = wp.z - CuratedMeadowShowcase[c].z;
                    if (dx * dx + dz * dz < 2.4f * 2.4f) { dupShowcase = true; break; }
                }
                if (dupShowcase) continue;

                var mrs = tr.GetComponentsInChildren<MeshRenderer>(true);
                if (!TryGetTreeWorldBounds(mrs, out _)) continue;
                for (int r = 0; r < mrs.Length; r++)
                {
                    if (mrs[r] && mrs[r].enabled)
                    {
                        mrs[r].enabled = false;
                        hiddenCount++;
                    }
                }
            }
            return hiddenCount;
        }
#endif

        void OnEnable()
        {
            if (!Application.isPlaying && (previewInEditMode || EchoValleySceneManifest.IsBakedInScene(gameObject.scene)))
            {
                RebuildImmediate(isPreview: true);
            }
        }

        void Start()
        {
            if (!Application.isPlaying) return;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nohd2dtrees") >= 0) return;

            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || previewInEditMode)
            {
                RebuildImmediate(isPreview: false);
                if (EchoValleySceneManifest.IsAnyLoadedValleyBaked())
                    StartCoroutine(BakedFollowUpPasses());
                return;
            }

            InitCoreContainers(isPreview: false);
            if (buckets == null) return;
            StartCoroutine(DelayedReplacementPasses());
        }

        void OnDisable()
        {
            CleanupRuntimeObjects();
        }

        public void RebuildImmediate(bool isPreview)
        {
            CleanupRuntimeObjects();
            EchoTerrain.RefreshActiveTerrain();
            InitCoreContainers(isPreview);
            if (buckets == null || ActiveBucketCount == 0) return;
            if (spawnCuratedValleyShowcase)
                SpawnCuratedMeadowShowcase();
            ReplaceSceneFoliage();
            SyncBillboardPitchImmediate();
        }

        public void SyncBillboardNow()
        {
            lastCamPitch = -999f;
            SyncBillboardPitchImmediate();
        }

        void InitCoreContainers(bool isPreview)
        {
            ActiveTreeCount = 0;
            ReplacedBroadleafCount = 0;
            ReplacedConiferCount = 0;
            ReplacedShrubCount = 0;
            ActiveBucketCount = 0;
            lastCamPitch = -999f;

            spriteLitShader = Shader.Find("Echo/SpriteLit");
            if (!spriteLitShader)
            {
                if (Application.isPlaying)
                    Debug.LogWarning("[EchoHd2dTrees] Echo/SpriteLit shader not found; skipping HD-2D trees.");
                return;
            }

            runtimeRootGo = isPreview
                ? EchoWorldState.CreateTransientGameObject("[EchoHd2dTrees_Preview]")
                : new GameObject("[EchoHd2dTrees_Runtime]");
            if (Application.isPlaying && gameObject.scene.IsValid() && gameObject.scene.isLoaded)
                SceneManager.MoveGameObjectToScene(runtimeRootGo, gameObject.scene);

            var artGo = isPreview
                ? EchoWorldState.CreateTransientGameObject("ReplacedTrees")
                : new GameObject("ReplacedTrees");
            artRoot = artGo.transform;
            artRoot.SetParent(runtimeRootGo.transform, false);

            if (!isPreview)
                EnsureParticlePool();
            InitAllAssetsAndBuckets(isPreview);
        }

        IEnumerator BakedFollowUpPasses()
        {
            yield return new WaitForSeconds(1.8f);
            ReplaceSceneFoliage();
        }

        IEnumerator DelayedReplacementPasses()
        {
            // Wait for EchoTerrain relief (~0.5s) before placing the 3 curated meadow trees
            yield return new WaitForSeconds(0.65f);
            if (spawnCuratedValleyShowcase)
                SpawnCuratedMeadowShowcase();

            // Wait past EchoWoodland thinning + CampTree (~0.8s), EchoTownMaterials HouseHome_Tree_*,
            // EchoForestEdge, and EchoGiants (1.8s) so GiantTrees & CampTree clone enabled 3D meshes first,
            // thinned woodland trees are skipped, and SnapGroundY samples post-relief terrain.
            yield return new WaitForSeconds(1.45f); // ~2.1s mark
            ReplaceSceneFoliage();

            yield return new WaitForSeconds(2.1f);  // ~4.2s mark
            ReplaceSceneFoliage();

            yield return new WaitForSeconds(2.5f);  // ~6.7s mark
            ReplaceSceneFoliage();
        }

        void InitAllAssetsAndBuckets(bool dontSave = false)
        {
            buckets = new PoseBucket[SpeciesOrder.Length * 2 * PhaseBuckets];
            nearbyByBucket = new List<TreePlacement>[buckets.Length];
            int bi = 0;

            for (int si = 0; si < SpeciesOrder.Length; si++)
            {
                string id = SpeciesOrder[si];
                byte[] raw = LoadRawBundle(id);
                if (raw == null) continue;

                for (int ch = 0; ch < 2; ch++)
                {
                    TreeAsset a = ParseAsset(id, si, ch, raw, spriteLitShader, dontSave);
                    if (a == null) continue;
                    chiralAssets[si, ch] = a;

                    int dimKey = (a.cw << 16) | a.ch;
                    if (!scratchColorPool.TryGetValue(dimKey, out var cBuf))
                    {
                        cBuf = new Color32[a.cw * a.ch];
                        scratchColorPool[dimKey] = cBuf;
                    }
                    if (!scratchNormalPool.TryGetValue(dimKey, out var nBuf))
                    {
                        nBuf = new Color32[a.cw * a.ch];
                        scratchNormalPool[dimKey] = nBuf;
                    }

                    bool isShrub = id == "shrub";
                    float path = 185.0f * TLoop;
                    for (int pb = 0; pb < PhaseBuckets; pb++)
                    {
                        var colorTex = new Texture2D(a.cw, a.ch, TextureFormat.RGBA32, false, false)
                        {
                            filterMode = FilterMode.Point,
                            wrapMode = TextureWrapMode.Clamp,
                            name = $"{id}_{ch}_{pb}_c",
                        };
                        var normalTex = new Texture2D(a.cw, a.ch, TextureFormat.RGBA32, false, true)
                        {
                            filterMode = FilterMode.Point,
                            wrapMode = TextureWrapMode.Clamp,
                            name = $"{id}_{ch}_{pb}_n",
                        };
                        var pivot = new Vector2((a.footCx + 0.5f) / a.cw, (a.ch - 1 - a.y1 + 0.5f) / a.ch);
                        var sprite = Sprite.Create(colorTex, new Rect(0, 0, a.cw, a.ch), pivot, PixelsPerUnit, 0, SpriteMeshType.FullRect);

                        var mat = new Material(spriteLitShader) { name = $"EchoTree_{id}_{ch}_{pb}", enableInstancing = false };
                        if (dontSave)
                        {
                            colorTex.hideFlags = HideFlags.DontSave;
                            normalTex.hideFlags = HideFlags.DontSave;
                            sprite.hideFlags = HideFlags.DontSave;
                            mat.hideFlags = HideFlags.DontSave;
                        }
                        mat.SetTexture(MainTexId, colorTex);
                        mat.SetTexture(NormalMapId, normalTex);
                        mat.SetFloat(NormalStrengthId, 1.15f);
                        mat.SetFloat(BumpId, 1.2f);
                        mat.SetFloat(SwayId, 0f);
                        mat.SetFloat(CutoffId, 0.5f);
                        mat.SetFloat(CanopyCutoutId, isShrub ? 0f : 1f);

                        float bucketOx = pb * (path * (1f / PhaseBuckets)) + ch * 177f;
                        var bk = new PoseBucket
                        {
                            flatIndex = bi,
                            asset = a,
                            colorTex = colorTex,
                            normalTex = normalTex,
                            sprite = sprite,
                            mat = mat,
                            scratchColorBuf = cBuf,
                            scratchNormalBuf = nBuf,
                            rowDxs = new int[a.ch],
                            clumpDx = new int[a.clumps.Length],
                            clumpDy = new int[a.clumps.Length],
                            prevClumpDx = new int[a.clumps.Length],
                            prevClumpDy = new int[a.clumps.Length],
                            movedClumps = new int[a.clumps.Length],
                            bucketOx = bucketOx,
                            bucketOy = ch * 29f,
                            footWx = bucketOx + a.footCx,
                            footWy = ch * 29f + a.y1,
                        };
                        UpdatePoseBucket(bk, 0f, forceUpload: true);
                        buckets[bi] = bk;
                        nearbyByBucket[bi] = new List<TreePlacement>(8);
                        bi++;
                    }
                }
            }

            ActiveBucketCount = bi;
        }

        void SpawnCuratedMeadowShowcase()
        {
            for (int i = 0; i < CuratedMeadowShowcase.Length; i++)
            {
                var (id, x, z) = CuratedMeadowShowcase[i];
                if (EchoTerraceScene.IsStairChute(x, z)) continue;
                int si = Array.IndexOf(SpeciesOrder, id);
                if (si < 0) continue;
                var bk = GetBucket(si, 0, x, z);
                if (bk == null) continue;
                float groundY = SnapGroundY(x, z, x * 0.0f);
                CreatePlacement(null, bk, new Vector3(x, groundY - 0.03f, z), groundY, 1.0f, false);
            }
        }

        static bool TryParseRoomTreeSpecies(string objName, out string species)
        {
            species = null;
            if (string.IsNullOrEmpty(objName) || !objName.StartsWith("RoomTree_", StringComparison.Ordinal))
                return false;
            int start = "RoomTree_".Length;
            int sep = objName.IndexOf('_', start);
            string cand = sep > start ? objName.Substring(start, sep - start) : objName.Substring(start);
            for (int i = 0; i < SpeciesOrder.Length; i++)
            {
                if (string.Equals(SpeciesOrder[i], cand, StringComparison.OrdinalIgnoreCase))
                {
                    species = SpeciesOrder[i];
                    return true;
                }
            }
            return false;
        }

        static bool ClassifySourceName(string n, out bool isBroad, out bool isConifer, out bool isShrub)
        {
            isBroad = n.StartsWith("tree_b", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("forest_edge_tree_", StringComparison.Ordinal)
                || n == "CampTree"
                || n.StartsWith("HouseHome_Tree_", StringComparison.Ordinal);
            isConifer = n.StartsWith("tree_c", StringComparison.OrdinalIgnoreCase);
            isShrub = n.StartsWith("bush_", StringComparison.OrdinalIgnoreCase);
            return isBroad || isConifer || isShrub;
        }

        static bool TryGetTreeWorldBounds(MeshRenderer[] mrs, out Bounds combined)
        {
            combined = default;
            bool hasBound = false;
            for (int r = 0; r < mrs.Length; r++)
            {
                var mr = mrs[r];
                if (!mr) continue;
                Bounds wb;
                if (mr.enabled)
                {
                    wb = mr.bounds;
                }
                else
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (!mf || !mf.sharedMesh) continue;
                    Bounds lb = mf.sharedMesh.bounds;
                    Matrix4x4 m = mr.transform.localToWorldMatrix;
                    Vector3 c = lb.center, e = lb.extents;
                    wb = new Bounds(m.MultiplyPoint3x4(c + new Vector3(-e.x, -e.y, -e.z)), Vector3.zero);
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3( e.x, -e.y, -e.z)));
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3(-e.x,  e.y, -e.z)));
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3( e.x,  e.y, -e.z)));
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3(-e.x, -e.y,  e.z)));
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3( e.x, -e.y,  e.z)));
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3(-e.x,  e.y,  e.z)));
                    wb.Encapsulate(m.MultiplyPoint3x4(c + new Vector3( e.x,  e.y,  e.z)));
                }
                if (!hasBound) { combined = wb; hasBound = true; }
                else combined.Encapsulate(wb);
            }
            return hasBound;
        }

        public void ReplaceSceneFoliage()
        {
            if (buckets == null || ActiveBucketCount == 0) return;

            var all = FindObjectsByType<Transform>(FindObjectsSortMode.None);
            int addedBroad = 0, addedConifer = 0, addedShrub = 0;

            for (int i = 0; i < all.Length; i++)
            {
                var tr = all[i];
                if (!tr || !tr.gameObject.activeInHierarchy) continue;
                int iid = tr.GetInstanceID();
                if (processedSources.Contains(iid)) continue;

                string n = tr.name;
                if (n.StartsWith("RoomTree_", StringComparison.Ordinal))
                {
                    if (IsExcludedHierarchy(tr))
                    {
                        processedSources.Add(iid);
                        continue;
                    }
                    processedSources.Add(iid);
                    if (TryParseRoomTreeSpecies(n, out string roomSp))
                    {
                        int rsi = Array.IndexOf(SpeciesOrder, roomSp);
                        if (rsi >= 0)
                        {
                            Vector3 rwp = tr.position;
                            int rchiral = tr.localScale.x < 0f ? 1 : (Mathf.Abs(Mathf.RoundToInt(rwp.x * 3.7f + rwp.z * 5.3f)) & 1);
                            var rbk = GetBucket(rsi, rchiral, rwp.x, rwp.z);
                            if (rbk != null)
                            {
                                float rGroundY = rwp.y;
                                float rScale = Mathf.Clamp(Mathf.Abs(tr.localScale.y), 0.45f, 2.4f);
                                bool rShrub = roomSp == "shrub";
                                CreatePlacement(tr.gameObject, rbk, new Vector3(rwp.x, rGroundY - 0.03f, rwp.z), rGroundY, rScale, rShrub);
                                if (rShrub) addedShrub++;
                                else if (roomSp == "pine" || roomSp == "cedar") addedConifer++;
                                else addedBroad++;
                            }
                        }
                    }
                    continue;
                }

                if (!ClassifySourceName(n, out bool isBroad, out bool isConifer, out bool isShrub)) continue;

                if (IsExcludedHierarchy(tr))
                {
                    processedSources.Add(iid);
                    continue;
                }

                // Collect renderers & bounds (works both for live enabled 3D meshes and pre-baked hidden 3D meshes!)
                var mrs = tr.GetComponentsInChildren<MeshRenderer>(true);
                if (!TryGetTreeWorldBounds(mrs, out Bounds combined))
                {
                    processedSources.Add(iid);
                    continue;
                }

                // Avoid duplicating one of the 3 curated Meadow showcase trees if within 2.4m
                Vector3 wp = tr.position;
                bool dupShowcase = false;
                for (int c = 0; c < CuratedMeadowShowcase.Length; c++)
                {
                    float dx = wp.x - CuratedMeadowShowcase[c].x;
                    float dz = wp.z - CuratedMeadowShowcase[c].z;
                    if (dx * dx + dz * dz < 2.4f * 2.4f) { dupShowcase = true; break; }
                }
                if (dupShowcase)
                {
                    processedSources.Add(iid);
                    continue;
                }

                processedSources.Add(iid);

                float groundY = SnapGroundY(wp.x, wp.z, wp.y);
                string sp = PickSpecies(n, wp.x, wp.z, groundY, isBroad, isConifer, isShrub);
                int si = Array.IndexOf(SpeciesOrder, sp);
                if (si < 0) continue;

                int chiral = (Mathf.Abs(Mathf.RoundToInt(wp.x * 3.7f + wp.z * 5.3f)) & 1);
                var bk = GetBucket(si, chiral, wp.x, wp.z);
                if (bk == null) continue;

                float origH = Mathf.Max(combined.size.y, isShrub ? 1.5f : 3.5f);
                float scale = isShrub
                    ? Mathf.Clamp(origH / 1.70f, 0.50f, 0.95f)
                    : (isConifer
                        ? Mathf.Clamp(origH / 7.5f, 0.88f, 1.24f)
                        : Mathf.Clamp(origH / 6.3f, 0.88f, 1.22f));

                for (int r = 0; r < mrs.Length; r++)
                {
                    var mr = mrs[r];
                    if (!mr) continue;
                    if (Application.isPlaying)
                    {
                        if (mr.enabled) mr.enabled = false;
                        hiddenRenderers.Add(mr);
                    }
                }

                CreatePlacement(tr.gameObject, bk, new Vector3(wp.x, groundY - 0.03f, wp.z), groundY, scale, isShrub);

                if (isShrub) addedShrub++;
                else if (isConifer) addedConifer++;
                else addedBroad++;
            }

            if (addedBroad + addedConifer + addedShrub > 0)
            {
                ReplacedBroadleafCount += addedBroad;
                ReplacedConiferCount += addedConifer;
                ReplacedShrubCount += addedShrub;
                ActiveTreeCount = placements.Count;
                lastCamPitch = -999f;
                nextNearbyScan = 0f;
                BuildRootGroundingBatches(!Application.isPlaying);
                if (Application.isPlaying)
                    Debug.Log($"[EchoHd2dTrees] Valley replace +{addedBroad} broad, +{addedConifer} conifer, +{addedShrub} shrub " +
                              $"(totals: broad={ReplacedBroadleafCount}, conif={ReplacedConiferCount}, shrub={ReplacedShrubCount}, all={ActiveTreeCount}).");
            }
        }

        void BuildRootGroundingBatches(bool dontSave)
        {
            if (!artRoot || placements.Count == 0) return;

            // 1. Batched soft radial contact shadow discs under tree/shrub roots
            var shadTex = new Texture2D(32, 32, TextureFormat.RGBA32, false, false)
            {
                name = "EchoTreeRootShadowTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[32 * 32];
            for (int y = 0; y < 32; y++)
            {
                float dy = (y + 0.5f) / 16f - 1f;
                for (int x = 0; x < 32; x++)
                {
                    float dx = (x + 0.5f) / 16f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 1f - Mathf.SmoothStep(0.10f, 1.00f, r);
                    px[y * 32 + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            }
            shadTex.SetPixels32(px);
            shadTex.Apply(false, true);

            var shadShader = Shader.Find("Sprites/Default");
            if (shadShader)
            {
                var shadMat = new Material(shadShader) { name = "EchoTreeRootShadowMat" };
                shadMat.mainTexture = shadTex;
                if (dontSave) { shadTex.hideFlags = HideFlags.DontSave; shadMat.hideFlags = HideFlags.DontSave; }
                rootGroundingOwned.Add(shadTex);
                rootGroundingOwned.Add(shadMat);

                int count = placements.Count;
                var sv = new List<Vector3>(count * 4);
                var suv = new List<Vector2>(count * 4);
                var scol = new List<Color32>(count * 4);
                var si = new List<int>(count * 6);
                for (int k = 0; k < count; k++)
                {
                    var pl = placements[k];
                    float r = (pl.isShrub ? 0.52f : 1.05f) * pl.scale;
                    float y = pl.groundY + 0.025f;
                    float cx = pl.rootPos.x, cz = pl.rootPos.z;
                    int o = sv.Count;
                    sv.Add(new Vector3(cx - r, y, cz - r));
                    sv.Add(new Vector3(cx + r, y, cz - r));
                    sv.Add(new Vector3(cx - r, y, cz + r));
                    sv.Add(new Vector3(cx + r, y, cz + r));
                    suv.Add(new Vector2(0f, 0f)); suv.Add(new Vector2(1f, 0f));
                    suv.Add(new Vector2(0f, 1f)); suv.Add(new Vector2(1f, 1f));
                    byte alpha = (byte)(pl.isShrub ? 85 : 118);
                    var c = new Color32(16, 22, 12, alpha);
                    scol.Add(c); scol.Add(c); scol.Add(c); scol.Add(c);
                    si.Add(o); si.Add(o + 2); si.Add(o + 1);
                    si.Add(o + 1); si.Add(o + 2); si.Add(o + 3);
                }
                var shadMesh = new Mesh { name = "EchoTreeRootShadowsMesh", indexFormat = sv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                shadMesh.SetVertices(sv); shadMesh.SetUVs(0, suv); shadMesh.SetColors(scol); shadMesh.SetTriangles(si, 0);
                shadMesh.RecalculateBounds();
                shadMesh.UploadMeshData(true);
                if (dontSave) shadMesh.hideFlags = HideFlags.DontSave;
                rootGroundingOwned.Add(shadMesh);

                var shadGo = dontSave ? EchoWorldState.CreateTransientGameObject("[EchoTreeRootShadows]") : new GameObject("[EchoTreeRootShadows]");
                shadGo.transform.SetParent(artRoot, false);
                shadGo.layer = 8;
                shadGo.AddComponent<MeshFilter>().sharedMesh = shadMesh;
                var mr = shadGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = shadMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            // 2. Batched root-collar grass/fern tufts wrapping around trunk bases
            var grassTex = Resources.Load<Texture2D>("GrassCards/grass");
            var grassNormal = Resources.Load<Texture2D>("GrassCards/grass_n");
            var grassShader = Shader.Find("Echo/Grass");
            if (grassTex && grassShader)
            {
                var tuftMat = new Material(grassShader) { name = "EchoTreeRootTuftsMat" };
                tuftMat.SetTexture("_CardTex", grassTex);
                if (grassNormal) tuftMat.SetTexture("_CardNormal", grassNormal);
                tuftMat.SetFloat("_NormalStrength", grassNormal ? 0.55f : 0f);
                tuftMat.SetColor("_Root", new Color(0.20f, 0.29f, 0.14f));
                tuftMat.SetColor("_Tip", new Color(0.54f, 0.64f, 0.32f));
                tuftMat.SetFloat("_PixelLevels", 10f);
                tuftMat.SetFloat("_Wind", 0.08f);
                tuftMat.SetFloat("_NewLook", 1f);
                tuftMat.SetFloat("_LawnTint", 1f);
                if (dontSave) tuftMat.hideFlags = HideFlags.DontSave;
                rootGroundingOwned.Add(tuftMat);

                int variants = Mathf.Max(1, grassTex.width / 16);
                float du = 1f / variants;
                var cam = Camera.main;
                float faceYaw = 0f;
                if (cam) { var f = cam.transform.forward; f.y = 0; if (f.sqrMagnitude > 1e-4f) { f.Normalize(); faceYaw = Mathf.Atan2(-f.x, f.z); } }

                var tv = new List<Vector3>(placements.Count * 16);
                var tnr = new List<Vector3>(placements.Count * 16);
                var tuv = new List<Vector2>(placements.Count * 16);
                var tcol = new List<Color32>(placements.Count * 16);
                var ti = new List<int>(placements.Count * 24);
                var rng = new System.Random(4207);

                for (int k = 0; k < placements.Count; k++)
                {
                    var pl = placements[k];
                    int tufts = pl.isShrub ? 2 : 5;
                    for (int t = 0; t < tufts; t++)
                    {
                        float ang = (t + (float)rng.NextDouble() * 0.65f) * (6.283185f / tufts);
                        // Bias tufts toward front/sides (-Z/+/-X) where camera sees the trunk-to-ground seam
                        float rad = (pl.isShrub ? 0.22f : 0.28f + 0.36f * (float)rng.NextDouble()) * pl.scale;
                        float tx = pl.rootPos.x + Mathf.Cos(ang) * rad;
                        float tz = pl.rootPos.z + Mathf.Sin(ang) * rad - (pl.isShrub ? 0.04f : 0.08f);
                        float ty = (EchoTerrain.Active ? EchoTerrain.Height(tx, tz) : pl.groundY) - 0.03f;
                        float w = (pl.isShrub ? 0.42f : 0.50f + 0.28f * (float)rng.NextDouble()) * Mathf.Lerp(0.85f, 1.15f, pl.scale - 0.5f);
                        float h = w * (0.85f + 0.25f * (float)rng.NextDouble());

                        float a = faceYaw + ((float)rng.NextDouble() - 0.5f) * 0.35f;
                        float dx = Mathf.Cos(a) * w * 0.5f, dz = Mathf.Sin(a) * w * 0.5f;
                        var nrm = new Vector3(Mathf.Sin(a), 0f, -Mathf.Cos(a));

                        float u0 = (rng.Next(variants)) * du;
                        bool flip = rng.Next(2) == 0;
                        float ua = flip ? u0 + du : u0, ub = flip ? u0 : u0 + du;

                        float s = (float)rng.NextDouble();
                        var col = new Color32((byte)(175 + s * 60), (byte)(195 + s * 50), (byte)(145 + s * 55), (byte)rng.Next(256));

                        int o = tv.Count;
                        tv.Add(new Vector3(tx - dx, ty, tz - dz));
                        tv.Add(new Vector3(tx + dx, ty, tz + dz));
                        tv.Add(new Vector3(tx - dx, ty + h, tz - dz));
                        tv.Add(new Vector3(tx + dx, ty + h, tz + dz));
                        for (int c = 0; c < 4; c++) { tnr.Add(nrm); tcol.Add(col); }
                        tuv.Add(new Vector2(ua, 0f)); tuv.Add(new Vector2(ub, 0f));
                        tuv.Add(new Vector2(ua, 1f)); tuv.Add(new Vector2(ub, 1f));
                        ti.Add(o); ti.Add(o + 2); ti.Add(o + 1);
                        ti.Add(o + 1); ti.Add(o + 2); ti.Add(o + 3);
                    }
                }

                var tuftMesh = new Mesh { name = "EchoTreeRootTuftsMesh", indexFormat = tv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                tuftMesh.SetVertices(tv); tuftMesh.SetNormals(tnr); tuftMesh.SetUVs(0, tuv); tuftMesh.SetColors(tcol); tuftMesh.SetTriangles(ti, 0);
                tuftMesh.RecalculateBounds();
                tuftMesh.UploadMeshData(true);
                if (dontSave) tuftMesh.hideFlags = HideFlags.DontSave;
                rootGroundingOwned.Add(tuftMesh);

                var tuftGo = dontSave ? EchoWorldState.CreateTransientGameObject("[EchoTreeRootTufts]") : new GameObject("[EchoTreeRootTufts]");
                tuftGo.transform.SetParent(artRoot, false);
                tuftGo.layer = 8;
                tuftGo.AddComponent<MeshFilter>().sharedMesh = tuftMesh;
                var tr = tuftGo.AddComponent<MeshRenderer>();
                tr.sharedMaterial = tuftMat;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = true;
            }
        }

        static bool IsExcludedHierarchy(Transform tr)
        {
            bool seenSelf = false;
            for (var c = tr; c != null; c = c.parent)
            {
                string n = c.name;
                if (n.IndexOf("GiantTree", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("East_bamboo", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("EasternQuarter", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("BattleStage", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("OT2_HorizonVista", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("LandmarkTower", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("EchoHd2dTrees", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("03_枯树", StringComparison.Ordinal) >= 0
                    || n.IndexOf("07_树桩", StringComparison.Ordinal) >= 0)
                    return true;

                if (seenSelf && (n.StartsWith("tree_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("bush_", StringComparison.OrdinalIgnoreCase)))
                    return true;
                seenSelf = true;
            }
            return false;
        }

        static string PickSpecies(string objName, float x, float z, float groundY, bool isBroad, bool isConifer, bool isShrub)
        {
            if (isShrub) return "shrub";
            float u = Hash01(x, z);
            if (isConifer) return u < 0.55f ? "pine" : "cedar";

            if (objName.StartsWith("HouseHome_Tree_", StringComparison.Ordinal))
            {
                if (objName.EndsWith("0")) return "oak";
                if (objName.EndsWith("1")) return "maple";
                return "birch";
            }

            // Low riverside & waterfall banks -> willow + birch + oak
            if (groundY < 1.25f && x > -55f && x < 75f && z > -85f && z < 45f)
            {
                if (u < 0.45f) return "willow";
                if (u < 0.75f) return "birch";
                return "oak";
            }

            // Farmland / meadow skirts
            if ((x < -45f && z < -20f) || (x > 45f && z < 10f))
            {
                if (u < 0.35f) return "oak";
                if (u < 0.65f) return "birch";
                if (u < 0.90f) return "maple";
                return "willow";
            }

            // General woodland / hills
            if (u < 0.38f) return "oak";
            if (u < 0.64f) return "birch";
            if (u < 0.88f) return "maple";
            return "willow";
        }

        PoseBucket GetBucket(int speciesIndex, int chiral, float x, float z)
        {
            if (buckets == null) return null;
            float path = 185.0f * TLoop;
            float along = x * PixelsPerUnit + 0.25f * (z * 8f);
            int pb = Mathf.FloorToInt(PosMod(along / path, 1.0f) * PhaseBuckets) % PhaseBuckets;
            int idx = (speciesIndex * 2 + chiral) * PhaseBuckets + pb;
            return (uint)idx < (uint)buckets.Length ? buckets[idx] : null;
        }

        void CreatePlacement(GameObject sourceObj, PoseBucket bk, Vector3 pos, float groundY, float scale, bool isShrub)
        {
            string objName = sourceObj ? $"p_{bk.asset.id}" : $"EchoTree_{bk.asset.id}";
            var go = !Application.isPlaying
                ? EchoWorldState.CreateTransientGameObject(objName)
                : new GameObject(objName);
            var tr = go.transform;
            tr.SetParent(artRoot, false);
            tr.position = pos;
            tr.localScale = Vector3.one * scale;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = bk.sprite;
            sr.sharedMaterial = bk.mat;
            sr.shadowCastingMode = ShadowCastingMode.On;
            sr.receiveShadows = true;

            float tone = 0.94f + 0.10f * Hash01(pos.z + 17f, pos.x - 11f);
            bool isFgBokeh = sourceObj && sourceObj.name.IndexOf("_FgBokeh", StringComparison.OrdinalIgnoreCase) >= 0;
            sr.color = isFgBokeh
                ? new Color(0.55f, 0.58f, 0.56f, 1f)
                : new Color(tone, Mathf.Min(1.03f, tone * 1.01f), tone * 0.97f, 1f);

            if (!sourceObj)
            {
                var col = go.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 1.1f / scale, 0f);
                col.radius = 0.28f / scale;
                col.height = 2.2f / scale;
            }

            if (sourceObj) sourceObj.transform.hasChanged = false;

            placements.Add(new TreePlacement
            {
                sourceObj = sourceObj,
                artGo = go,
                artTr = tr,
                sr = sr,
                bucket = bk,
                rootPos = pos,
                groundY = groundY,
                scale = scale,
                isShrub = isShrub,
            });
            ActiveTreeCount = placements.Count;
        }

        void SyncBillboardPitchImmediate()
        {
            var cam = Camera.main;
            if (!cam) return;
            float camPitch = cam.transform.eulerAngles.x;
            if (Mathf.Abs(camPitch - lastCamPitch) > 0.03f)
            {
                lastCamPitch = camPitch;
                Quaternion rot = Quaternion.Euler(camPitch, 0f, 0f);
                for (int i = 0; i < placements.Count; i++)
                    if (placements[i].artTr)
                        placements[i].artTr.rotation = rot;
            }
        }

        void SyncMovedSourcesInEditMode()
        {
            for (int i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                if (!p.sourceObj || !p.artTr) continue;
                var srcTr = p.sourceObj.transform;
                if (!srcTr.hasChanged) continue;
                srcTr.hasChanged = false;
                Vector3 wp = srcTr.position;
                float groundY = EchoTerrain.Active ? EchoTerrain.Height(wp.x, wp.z) : wp.y;
                p.groundY = groundY;
                // X/Z stay under scene control, but Y always follows the same walkable surface as creation.
                // The old Max(groundY, wp.y) made a moved tree impossible to lower back onto the ground.
                p.rootPos = new Vector3(wp.x, groundY - 0.03f, wp.z);
                p.artTr.position = p.rootPos;
                p.artTr.gameObject.SetActive(p.sourceObj.activeInHierarchy);
            }
        }

        void Update()
        {
            if (buckets == null || ActiveBucketCount == 0) return;

            if (!Application.isPlaying)
            {
                SyncMovedSourcesInEditMode();
                SyncBillboardPitchImmediate();
                return;
            }

            if (Enabled != lastEnabledState)
            {
                lastEnabledState = Enabled;
                artRoot.gameObject.SetActive(Enabled);
                for (int i = 0; i < hiddenRenderers.Count; i++)
                {
                    var mr = hiddenRenderers[i];
                    if (mr) mr.enabled = !Enabled;
                }
                if (!Enabled) DeactivateAllParticles();
            }
            if (!Enabled) return;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float tNow = Time.time;

            // 1. Align sprite billboard pitch only when camera pitch actually changes (0 ms normally)
            var cam = Camera.main;
            if (cam)
            {
                float camPitch = cam.transform.eulerAngles.x;
                if (Mathf.Abs(camPitch - lastCamPitch) > 0.03f)
                {
                    lastCamPitch = camPitch;
                    Quaternion rot = Quaternion.Euler(camPitch, 0f, 0f);
                    for (int i = 0; i < placements.Count; i++)
                        if (placements[i].artTr)
                            placements[i].artTr.rotation = rot;
                }

                if (tNow >= nextNearbyScan)
                {
                    nextNearbyScan = tNow + 0.5f;
                    RefreshNearbyLists(cam.transform.position);
                }
            }

            if (tNow >= nextVisibilitySync)
            {
                nextVisibilitySync = tNow + 1.0f;
                int active = 0;
                for (int i = 0; i < placements.Count; i++)
                {
                    var pl = placements[i];
                    if (pl.sourceObj && pl.artGo)
                    {
                        bool want = pl.sourceObj.activeInHierarchy;
                        if (pl.artGo.activeSelf != want)
                            pl.artGo.SetActive(want);
                    }
                    if (pl.artGo && pl.artGo.activeSelf) active++;
                }
                ActiveTreeCount = active;
            }

            // 2. Integrate spring per shared PoseBucket (max 56 floats)
            for (int bi = 0; bi < ActiveBucketCount; bi++)
            {
                var bk = buckets[bi];
                if (bk == null) continue;
                var a = bk.asset;
                float w0 = (2f * Mathf.PI) / a.springPeriod;
                float target = a.push * WindGust(bk.footWx, bk.footWy, tNow);
                bk.vel += (w0 * w0 * (target - bk.lean) - 2f * a.damping * w0 * bk.vel) * dt;
                bk.lean += bk.vel * dt;
            }

            // 3. Step pooled pixel leaf/needle particles
            UpdateParticles(dt, tNow, cam ? cam.transform.eulerAngles.x : 15.8f);

            // 4. Composite changed PoseBuckets at 10 Hz & spawn particles from nearby moving trees
            int poseTick = Mathf.FloorToInt(tNow * PoseHz);
            if (poseTick == lastPoseTick) return;
            lastPoseTick = poseTick;

            for (int bi = 0; bi < ActiveBucketCount; bi++)
            {
                var bk = buckets[bi];
                if (bk == null) continue;
                bool updated = UpdatePoseBucket(bk, tNow);
                if (updated && bk.lastMovedCount > 0)
                    EmitNearbyParticlesForBucket(bk, tNow);
            }
        }

        void RefreshNearbyLists(Vector3 camPos)
        {
            for (int i = 0; i < ActiveBucketCount; i++) nearbyByBucket[i].Clear();
            float r2 = NearbyRadius * NearbyRadius;
            for (int i = 0; i < placements.Count; i++)
            {
                var pl = placements[i];
                if (!pl.artGo || !pl.artGo.activeSelf) continue;
                if ((pl.rootPos - camPos).sqrMagnitude <= r2)
                    nearbyByBucket[pl.bucket.flatIndex].Add(pl);
            }
        }

        void EmitNearbyParticlesForBucket(PoseBucket bk, float tNow)
        {
            var list = nearbyByBucket[bk.flatIndex];
            if (list.Count == 0) return;

            var a = bk.asset;
            float speciesRate = a.id == "maple" ? 0.42f
                : a.id == "birch" ? 0.36f
                : a.id == "oak" ? 0.30f
                : a.id == "willow" ? 0.32f
                : a.id == "shrub" ? 0.12f
                : 0.22f;

            float gCanopy = WindGust(bk.footWx, bk.footWy - 60f, tNow);
            float bCanopy = WindBreeze(bk.footWx, bk.footWy - 60f, tNow);
            float stepAdd = (0.35f + 1.25f * gCanopy + 0.25f * bCanopy) * speciesRate * Mathf.Min(bk.lastMovedCount, 6) * 0.22f;

            int capPerBucketTick = 3;
            for (int i = 0; i < list.Count && capPerBucketTick > 0; i++)
            {
                var pl = list[i];
                pl.emitAccum = Mathf.Min(2.0f, pl.emitAccum + stepAdd);
                if (pl.emitAccum >= 1f)
                {
                    pl.emitAccum -= 1f;
                    int ci = bk.movedClumps[particleSeq % bk.lastMovedCount];
                    SpawnLeafParticle(pl, ci);
                    capPerBucketTick--;
                }
            }
        }

        bool UpdatePoseBucket(PoseBucket bk, float tNow, bool forceUpload = false)
        {
            var a = bk.asset;
            ulong hash = 14695981039346656037UL;
            const ulong FnvPrime = 1099511628211UL;

            int insideDx = 0;
            if (a.trunkBend > 0f)
            {
                int footStart = a.y0 + (int)((a.y1 - a.y0) * 0.875f);
                float span = Mathf.Max(1f, a.y1 - a.y0);
                for (int y = 0; y < a.ch; y++)
                {
                    int rdx = 0;
                    if (y < footStart)
                    {
                        float up = Mathf.Clamp01((a.y1 - y) / span);
                        rdx = Mathf.RoundToInt(bk.lean * a.trunkBend * (0.15f + 0.70f * Mathf.Pow(up, 1.6f)) * 0.75f);
                    }
                    bk.rowDxs[y] = rdx;
                    hash = (hash ^ unchecked((ulong)(uint)rdx)) * FnvPrime;
                }
            }
            else
            {
                insideDx = Mathf.RoundToInt(0.35f * bk.lean);
                hash = (hash ^ unchecked((ulong)(uint)insideDx)) * FnvPrime;
            }

            int movedCount = 0;
            for (int k = 0; k < a.clumps.Length; k++)
            {
                var cl = a.clumps[k];
                float wx = bk.bucketOx + cl.cx;
                float wy = bk.bucketOy + cl.cy;
                float g = WindGust(wx, wy, tNow);
                float b = WindBreeze(wx, wy, tNow);
                float phase = WindWavePhase(wx, wy, tNow);

                float ride = bk.lean * (a.trunkBend == 0f ? cl.w : (0.30f * cl.w + 0.70f * Mathf.Pow(cl.h01, 1.6f)));
                float fdx = ride + cl.w * (0.9f * b + 1.5f * g) * (0.5f - 0.5f * Mathf.Cos(phase));
                float fdy = -cl.w * (0.75f * b + 0.6f * g) * Mathf.Max(Mathf.Sin(phase), 0f);

                int dx = Mathf.RoundToInt(fdx);
                int dy = Mathf.RoundToInt(fdy);
                bk.clumpDx[k] = dx;
                bk.clumpDy[k] = dy;
                if (cl.w >= 0.55f && (dx != bk.prevClumpDx[k] || dy != bk.prevClumpDy[k]))
                    bk.movedClumps[movedCount++] = k;
                bk.prevClumpDx[k] = dx;
                bk.prevClumpDy[k] = dy;
                hash = (hash ^ unchecked((ulong)(uint)dx)) * FnvPrime;
                hash = (hash ^ unchecked((ulong)(uint)dy)) * FnvPrime;
            }

            bk.lastMovedCount = movedCount;
            bool wasInit = bk.initialized;
            if (!forceUpload && wasInit && hash == bk.lastPoseHash)
                return false;

            bk.lastPoseHash = hash;
            bk.initialized = true;
            PoseUpdateCount++;

            var cBuf = bk.scratchColorBuf;
            var nBuf = bk.scratchNormalBuf;
            Array.Clear(cBuf, 0, cBuf.Length);
            var emptyNrm = new Color32(128, 128, 255, 0);
            for (int i = 0; i < nBuf.Length; i++) nBuf[i] = emptyNrm;

            int cw = a.cw;
            int ch = a.ch;

            if (a.trunkBend > 0f)
                StampRowSheared(a.inside, bk.rowDxs, cBuf, nBuf, cw, ch);
            else
                StampOffset(a.inside, insideDx, 0, cBuf, nBuf, cw, ch);

            StampOffset(a.trunk, 0, 0, cBuf, nBuf, cw, ch);

            for (int k = 0; k < a.clumps.Length; k++)
                StampOffset(a.clumps[k].pixels, bk.clumpDx[k], bk.clumpDy[k], cBuf, nBuf, cw, ch);

            bk.colorTex.SetPixels32(cBuf);
            bk.colorTex.Apply(false, false);
            bk.normalTex.SetPixels32(nBuf);
            bk.normalTex.Apply(false, false);
            return wasInit && !forceUpload;
        }

        void OnDestroy() => CleanupRuntimeObjects();

        public void CleanupRuntimeObjects()
        {
            ActiveTreeCount = 0;
            ReplacedBroadleafCount = 0;
            ReplacedConiferCount = 0;
            ReplacedShrubCount = 0;
            ActiveBucketCount = 0;
            ActiveParticleCount = 0;

            if (Application.isPlaying && !EchoValleySceneManifest.IsAnyLoadedValleyBaked())
            {
                for (int i = 0; i < hiddenRenderers.Count; i++)
                    if (hiddenRenderers[i]) hiddenRenderers[i].enabled = true;
            }
            hiddenRenderers.Clear();

            if (runtimeRootGo)
            {
                EchoWorldState.SafeDestroy(runtimeRootGo);
                runtimeRootGo = null;
            }
            artRoot = null;
            particleRoot = null;
            particlePool = null;

            if (buckets != null)
            {
                for (int i = 0; i < buckets.Length; i++)
                {
                    var bk = buckets[i];
                    if (bk == null) continue;
                    if (bk.mat) EchoWorldState.SafeDestroy(bk.mat);
                    if (bk.sprite) EchoWorldState.SafeDestroy(bk.sprite);
                    if (bk.colorTex) EchoWorldState.SafeDestroy(bk.colorTex);
                    if (bk.normalTex) EchoWorldState.SafeDestroy(bk.normalTex);
                }
                buckets = null;
            }

            foreach (var kv in leafPacks)
            {
                var p = kv.Value;
                if (p.mat) EchoWorldState.SafeDestroy(p.mat);
                if (p.sprites != null)
                    for (int i = 0; i < p.sprites.Length; i++)
                        if (p.sprites[i]) EchoWorldState.SafeDestroy(p.sprites[i]);
                if (p.colorTex) EchoWorldState.SafeDestroy(p.colorTex);
                if (p.normalTex) EchoWorldState.SafeDestroy(p.normalTex);
            }
            for (int i = 0; i < rootGroundingOwned.Count; i++)
                if (rootGroundingOwned[i]) EchoWorldState.SafeDestroy(rootGroundingOwned[i]);
            rootGroundingOwned.Clear();

            // Sweep orphaned [EchoHd2dTrees_Preview] / [EchoHd2dTrees_Runtime] objects left behind across Domain Reloads
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (!go) continue;
                string gn = go.name;
                if (gn != "[EchoHd2dTrees_Preview]" && gn != "[EchoHd2dTrees_Runtime]") continue;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (!mf || !mf.sharedMesh) continue;
                    string mn = mf.sharedMesh.name;
                    if (mn == "EchoTreeRootShadowsMesh" || mn == "EchoTreeRootTuftsMesh")
                        EchoWorldState.SafeDestroy(mf.sharedMesh);
                }
                EchoWorldState.SafeDestroy(go);
            }

            leafPacks.Clear();
            rawBundles.Clear();
            placements.Clear();
            processedSources.Clear();
        }

        byte[] LoadRawBundle(string id)
        {
            if (rawBundles.TryGetValue(id, out var b)) return b;
            var ta = Resources.Load<TextAsset>("EchoTrees/" + id);
            if (!ta)
            {
                Debug.LogWarning($"[EchoHd2dTrees] Missing Resources/EchoTrees/{id}.bytes");
                return null;
            }
            rawBundles[id] = ta.bytes;
            return ta.bytes;
        }

        TreeAsset ParseAsset(string id, int speciesIndex, int chiral, byte[] raw, Shader shader, bool dontSave = false)
        {
            int pos = 0;
            if (raw.Length < 38 || raw[0] != (byte)'E' || raw[1] != (byte)'C' || raw[2] != (byte)'H' || raw[3] != (byte)'T')
                return null;
            pos = 4;
            if (ReadU16(raw, ref pos) != 1) return null;

            int cw = ReadU16(raw, ref pos);
            int ch = ReadU16(raw, ref pos);
            int y0 = ReadU16(raw, ref pos);
            int y1 = ReadU16(raw, ref pos);
            int yFootGuard = ReadU16(raw, ref pos);
            int footCx = ReadU16(raw, ref pos);
            if (chiral == 1) footCx = cw - 1 - footCx;

            var asset = new TreeAsset
            {
                id = id,
                speciesIndex = speciesIndex,
                chiral = chiral,
                cw = cw,
                ch = ch,
                y0 = y0,
                y1 = y1,
                yFootGuard = yFootGuard,
                footCx = footCx,
                push = ReadF32(raw, ref pos),
                springPeriod = ReadF32(raw, ref pos),
                damping = ReadF32(raw, ref pos),
                trunkBend = ReadF32(raw, ref pos),
            };
            ReadF32(raw, ref pos);

            asset.inside = ReadLayerSpans(raw, ref pos, cw, chiral);
            asset.trunk = ReadLayerSpans(raw, ref pos, cw, chiral);

            int nClumps = ReadU16(raw, ref pos);
            asset.clumps = new ClumpLayer[nClumps];
            for (int k = 0; k < nClumps; k++)
            {
                float cx = ReadF32(raw, ref pos);
                float cy = ReadF32(raw, ref pos);
                float w = ReadF32(raw, ref pos);
                float h01 = ReadF32(raw, ref pos);
                if (chiral == 1) cx = cw - 1 - cx;
                asset.clumps[k] = new ClumpLayer
                {
                    cx = cx,
                    cy = cy,
                    w = w,
                    h01 = h01,
                    pixels = ReadLayerSpans(raw, ref pos, cw, chiral),
                };
            }

            if (!leafPacks.TryGetValue(id, out var pack))
            {
                pack = BuildLeafParticlePack(asset, shader, dontSave);
                leafPacks[id] = pack;
            }
            asset.leafPack = pack;
            return asset;
        }

        static LeafParticlePack BuildLeafParticlePack(TreeAsset a, Shader shader, bool dontSave = false)
        {
            var uniqueCols = new List<(float lum, Color32 col)>();
            var seen = new HashSet<uint>();
            for (int k = 0; k < a.clumps.Length; k++)
            {
                var px = a.clumps[k].pixels;
                for (int i = 0; i < px.Length; i++)
                {
                    if (px[i].y >= a.yFootGuard) continue;
                    Color32 c = px[i].col;
                    uint key = ((uint)c.r << 16) | ((uint)c.g << 8) | c.b;
                    if (seen.Add(key))
                        uniqueCols.Add((0.30f * c.r + 0.59f * c.g + 0.11f * c.b, c));
                }
            }

            Color32 colHi, colMid, colDark;
            if (uniqueCols.Count > 0)
            {
                uniqueCols.Sort((x, y) => x.lum.CompareTo(y.lum));
                int last = uniqueCols.Count - 1;
                colHi = uniqueCols[Mathf.Clamp(Mathf.RoundToInt(0.85f * last), 0, last)].col;
                colMid = uniqueCols[Mathf.Clamp(Mathf.RoundToInt(0.58f * last), 0, last)].col;
                colDark = uniqueCols[Mathf.Clamp(Mathf.RoundToInt(0.22f * last), 0, last)].col;
            }
            else
            {
                colHi = new Color32(180, 190, 90, 255);
                colMid = new Color32(120, 140, 60, 255);
                colDark = new Color32(55, 70, 35, 255);
            }

            const int W = 16, H = 4;
            var cBuf = new Color32[W * H];
            var nBuf = new Color32[W * H];
            var clearCol = new Color32(0, 0, 0, 0);
            var clearNrm = new Color32(128, 128, 255, 0);
            for (int i = 0; i < cBuf.Length; i++) { cBuf[i] = clearCol; nBuf[i] = clearNrm; }

            Vector3[] poseNorms =
            {
                new Vector3(0.15f, 0.60f, 0.78f).normalized,
                new Vector3(0.52f, 0.25f, 0.82f).normalized,
                new Vector3(-0.30f, 0.48f, 0.82f).normalized,
                new Vector3(-0.48f, -0.15f, 0.86f).normalized,
            };

            void Plot(int cell, int lx, int ly, Color32 col, Color32 nrm)
            {
                int idx = ly * W + (cell * 4 + lx);
                cBuf[idx] = col;
                nBuf[idx] = nrm;
            }

            bool isConifer = a.id == "pine" || a.id == "cedar";
            for (int cell = 0; cell < 4; cell++)
            {
                Vector3 nv = poseNorms[cell];
                var nrm = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt((nv.x * 0.5f + 0.5f) * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt((nv.y * 0.5f + 0.5f) * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt((nv.z * 0.5f + 0.5f) * 255f), 0, 255),
                    255
                );
                if (isConifer)
                {
                    if (cell == 0) { Plot(cell, 1, 2, colHi, nrm); Plot(cell, 2, 2, colMid, nrm); }
                    else if (cell == 1) { Plot(cell, 1, 2, colMid, nrm); Plot(cell, 2, 1, colDark, nrm); }
                    else if (cell == 2) { Plot(cell, 1, 2, colHi, nrm); }
                    else { Plot(cell, 1, 1, colHi, nrm); Plot(cell, 2, 2, colMid, nrm); }
                }
                else
                {
                    if (cell == 0) { Plot(cell, 1, 2, colHi, nrm); Plot(cell, 2, 2, colMid, nrm); Plot(cell, 1, 1, colDark, nrm); }
                    else if (cell == 1) { Plot(cell, 1, 2, colHi, nrm); Plot(cell, 2, 1, colMid, nrm); }
                    else if (cell == 2) { Plot(cell, 1, 2, colHi, nrm); Plot(cell, 2, 2, colHi, nrm); }
                    else { Plot(cell, 2, 2, colMid, nrm); Plot(cell, 1, 1, colDark, nrm); }
                }
            }

            var cTex = new Texture2D(W, H, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = a.id + "_leaf_c" };
            cTex.SetPixels32(cBuf);
            cTex.Apply(false, false);

            var nTex = new Texture2D(W, H, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = a.id + "_leaf_n" };
            nTex.SetPixels32(nBuf);
            nTex.Apply(false, false);

            var sprites = new Sprite[4];
            for (int c = 0; c < 4; c++)
                sprites[c] = Sprite.Create(cTex, new Rect(c * 4, 0, 4, 4), new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);

            var mat = new Material(shader) { name = "EchoTreeLeaf_" + a.id, enableInstancing = false };
            if (dontSave)
            {
                cTex.hideFlags = HideFlags.DontSave;
                nTex.hideFlags = HideFlags.DontSave;
                for (int c = 0; c < 4; c++) if (sprites[c]) sprites[c].hideFlags = HideFlags.DontSave;
                mat.hideFlags = HideFlags.DontSave;
            }
            mat.SetTexture(MainTexId, cTex);
            mat.SetTexture(NormalMapId, nTex);
            mat.SetFloat(NormalStrengthId, 1.15f);
            mat.SetFloat(BumpId, 1.0f);
            mat.SetFloat(SwayId, 0f);
            mat.SetFloat(CutoffId, 0.5f);
            mat.SetFloat(CanopyCutoutId, 0f);

            return new LeafParticlePack { id = a.id, colorTex = cTex, normalTex = nTex, sprites = sprites, mat = mat };
        }

        void EnsureParticlePool()
        {
            if (particlePool != null) return;
            particleRoot = new GameObject("CanopyParticles").transform;
            particleRoot.SetParent(runtimeRootGo ? runtimeRootGo.transform : transform, false);
            particlePool = new LeafParticle[MaxParticles];
            for (int i = 0; i < MaxParticles; i++)
            {
                var go = new GameObject("leaf_p");
                go.transform.SetParent(particleRoot, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.shadowCastingMode = ShadowCastingMode.Off;
                sr.receiveShadows = true;
                sr.sortingOrder = 22;
                go.SetActive(false);
                particlePool[i] = new LeafParticle { tr = go.transform, sr = sr };
            }
        }

        void DeactivateAllParticles()
        {
            ActiveParticleCount = 0;
            if (particlePool == null) return;
            for (int i = 0; i < particlePool.Length; i++)
            {
                var p = particlePool[i];
                if (p != null && p.active)
                {
                    p.active = false;
                    p.tr.gameObject.SetActive(false);
                }
            }
        }

        void SpawnLeafParticle(TreePlacement pl, int clumpIdx)
        {
            if (particlePool == null) return;
            LeafParticle slot = null;
            for (int n = 0; n < MaxParticles; n++)
            {
                int idx = (particleSeq + n) % MaxParticles;
                if (!particlePool[idx].active)
                {
                    slot = particlePool[idx];
                    particleSeq = (idx + 1) % MaxParticles;
                    break;
                }
            }
            if (slot == null) return;

            var bk = pl.bucket;
            var a = bk.asset;
            var cl = a.clumps[clumpIdx];
            float px = cl.cx + bk.clumpDx[clumpIdx] + UnityEngine.Random.Range(-4f, 6f);
            float py = cl.cy + bk.clumpDy[clumpIdx] + UnityEngine.Random.Range(-4f, 5f);
            var localPos = new Vector3((px - a.footCx) / PixelsPerUnit, (a.y1 - py) / PixelsPerUnit, UnityEngine.Random.Range(-0.24f, -0.06f)) * pl.scale;
            Vector3 worldPos = pl.artTr.rotation * localPos + pl.rootPos;

            int seed = ++TotalParticlesSpawned;
            bool isConifer = a.id == "pine" || a.id == "cedar";

            slot.pack = a.leafPack;
            slot.pos = worldPos;
            slot.groundY = pl.groundY + 0.03f;
            slot.age = 0f;
            slot.maxLife = UnityEngine.Random.Range(2.4f, 3.4f);
            slot.landedTime = 0f;
            slot.phase = UnityEngine.Random.Range(0f, 6.283f);
            slot.freq = UnityEngine.Random.Range(4.2f, 6.5f);
            slot.baseVx = UnityEngine.Random.Range(0.45f, 0.75f);
            slot.gustVx = UnityEngine.Random.Range(0.85f, 1.35f);
            slot.fallSpeed = isConifer ? UnityEngine.Random.Range(0.65f, 0.92f) : UnityEngine.Random.Range(0.48f, 0.72f);
            slot.ampX = UnityEngine.Random.Range(0.18f, 0.32f);
            slot.ampY = UnityEngine.Random.Range(0.08f, 0.18f);
            slot.seed = seed;
            slot.active = true;
            slot.landed = false;

            slot.sr.sharedMaterial = slot.pack.mat;
            slot.sr.sprite = slot.pack.sprites[seed & 3];
            slot.tr.position = worldPos;
            slot.tr.gameObject.SetActive(true);
        }

        void UpdateParticles(float dt, float tNow, float camPitch)
        {
            if (particlePool == null)
            {
                ActiveParticleCount = 0;
                return;
            }
            Quaternion billRot = Quaternion.Euler(camPitch, 0f, 0f);
            int activeCount = 0;

            for (int i = 0; i < particlePool.Length; i++)
            {
                var p = particlePool[i];
                if (!p.active) continue;

                p.age += dt;
                if (p.age >= p.maxLife)
                {
                    p.active = false;
                    p.tr.gameObject.SetActive(false);
                    continue;
                }

                if (p.landed)
                {
                    p.landedTime += dt;
                    if (p.landedTime >= 0.45f)
                    {
                        p.active = false;
                        p.tr.gameObject.SetActive(false);
                        continue;
                    }
                    p.tr.rotation = billRot;
                    activeCount++;
                    continue;
                }

                float wx = (p.pos.x - 50f) * PixelsPerUnit;
                float wy = (p.pos.z + 20f) * 8f;
                float g = WindGust(wx, wy, tNow);
                float b = WindBreeze(wx, wy, tNow);

                float vx = p.baseVx + p.gustVx * (0.45f * b + 1.35f * g) + p.ampX * Mathf.Cos(p.age * p.freq + p.phase);
                float vy = -p.fallSpeed + 0.22f * g + p.ampY * Mathf.Sin(p.age * p.freq * 1.3f + p.phase);
                float vz = 0.10f * Mathf.Sin(p.age * 2.0f + p.phase);

                p.pos.x += vx * dt;
                p.pos.y += vy * dt;
                p.pos.z += vz * dt;

                if (p.pos.y <= p.groundY)
                {
                    p.pos.y = p.groundY;
                    p.landed = true;
                    p.landedTime = 0f;
                    p.sr.sprite = p.pack.sprites[0];
                }
                else
                {
                    int pose = (Mathf.FloorToInt(p.age * 7f) + p.seed) & 3;
                    p.sr.sprite = p.pack.sprites[pose];
                }

                p.tr.position = p.pos;
                p.tr.rotation = billRot;
                activeCount++;
            }

            ActiveParticleCount = activeCount;
        }

        static void StampRowSheared(PixelSpan[] spans, int[] rowDxs, Color32[] cBuf, Color32[] nBuf, int cw, int ch)
        {
            for (int i = 0; i < spans.Length; i++)
            {
                var p = spans[i];
                int py = p.y;
                int px = p.x + rowDxs[py];
                if ((uint)px < (uint)cw)
                {
                    int idx = (ch - 1 - py) * cw + px;
                    cBuf[idx] = p.col;
                    nBuf[idx] = p.nrm;
                }
            }
        }

        static void StampOffset(PixelSpan[] spans, int dx, int dy, Color32[] cBuf, Color32[] nBuf, int cw, int ch)
        {
            for (int i = 0; i < spans.Length; i++)
            {
                var p = spans[i];
                int px = p.x + dx;
                int py = p.y + dy;
                if ((uint)px < (uint)cw && (uint)py < (uint)ch)
                {
                    int idx = (ch - 1 - py) * cw + px;
                    cBuf[idx] = p.col;
                    nBuf[idx] = p.nrm;
                }
            }
        }

        static float SnapGroundY(float x, float z, float fallbackY)
        {
            if (EchoTerrain.Active)
                return EchoTerrain.Height(x, z);
            var ter = Terrain.activeTerrain;
            return ter ? ter.SampleHeight(new Vector3(x, 0f, z)) + ter.transform.position.y : fallbackY;
        }

        static float Hash01(float a, float b)
        {
            float s = Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f;
            return s - Mathf.Floor(s);
        }

        static float PosMod(float a, float m)
        {
            float r = a % m;
            return r < 0f ? r + m : r;
        }

        static float Along(float x, float y) => x + 0.25f * y;

        static float WindFieldSample(float x, float y, float timeS, float spread)
        {
            float al = Along(x, y);
            float total = 0f;
            for (int i = 0; i < WorldGusts.Length; i++)
            {
                var g = WorldGusts[i];
                float path = g.speed * TLoop;
                float d = PosMod(al - g.speed * (timeS - g.t0) + 0.5f * path, path) - 0.5f * path;
                float u = d / (g.length * spread);
                total += g.strength * Mathf.Exp(-u * u);
            }
            return total;
        }

        static float WindGust(float x, float y, float timeS) => WindFieldSample(x, y, timeS, 1.0f);
        static float WindBreeze(float x, float y, float timeS) => Mathf.Min(1.0f, 1.6f * WindFieldSample(x, y, timeS, 2.2f));
        static float WindWavePhase(float x, float y, float timeS) => 2f * Mathf.PI * (timeS / WavePeriod - Along(x, y) / WaveLength);

        static ushort ReadU16(byte[] b, ref int p)
        {
            ushort v = (ushort)(b[p] | (b[p + 1] << 8));
            p += 2;
            return v;
        }

        static uint ReadU32(byte[] b, ref int p)
        {
            uint v = (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24));
            p += 4;
            return v;
        }

        static float ReadF32(byte[] b, ref int p)
        {
            float v = BitConverter.ToSingle(b, p);
            p += 4;
            return v;
        }

        static PixelSpan[] ReadLayerSpans(byte[] b, ref int p, int cw, int chiral)
        {
            int count = (int)ReadU32(b, ref p);
            var spans = new PixelSpan[count];
            bool flip = chiral == 1;
            for (int i = 0; i < count; i++)
            {
                ushort x = (ushort)(b[p] | (b[p + 1] << 8));
                ushort y = (ushort)(b[p + 2] | (b[p + 3] << 8));
                byte r = b[p + 4];
                byte g = b[p + 5];
                byte bl = b[p + 6];
                byte nx = b[p + 7];
                byte ny = b[p + 8];
                byte nz = b[p + 9];
                p += 10;
                if (flip)
                {
                    x = (ushort)(cw - 1 - x);
                    nx = (byte)(255 - nx);
                }
                spans[i] = new PixelSpan
                {
                    x = x,
                    y = y,
                    col = new Color32(r, g, bl, 255),
                    nrm = new Color32(nx, ny, nz, 255),
                };
            }
            return spans;
        }
    }
}
