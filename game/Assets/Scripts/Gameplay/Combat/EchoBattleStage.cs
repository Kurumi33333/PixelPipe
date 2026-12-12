using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>
    /// Dedicated, 100% obstacle-free HD-2D 3-Layer Miniature Cutaway Diorama Battle Stage (Octopath Traveler II Shots #6/#7/#9).
    /// Built lazily at EchoTerrain.BattleStageCenter (-750, 0, 0) with 4 biome variants (Meadow, Village, Farm, Ruins):
    ///   - Layer 1 (Foreground, lz &lt; -2.35 m): Asymmetric OT2 cutaway cliff cross-section (pushed forward to -4.0..-4.8 m on
    ///     the left so warm cobble/dirt extends into the bottom-left; recessed to -2.45..-3.1 m on the center-right &amp; right
    ///     into a dark earthy/scrubby hollow at y = -2.8 m with low overhang shrubs and dark outer-edge bokeh framing).
    ///     Combat floor (lz in [-2.35..+6.8], |lx| &lt; 13.5) is 100% flat y = 0.
    ///   - Layer 2 (Mid-ground, lz in [+7.2..+14.0], |lx| &lt;= 8.2): Low y = 0.65 m prop shelf showcasing clear OT2 silhouettes —
    ///     tattered battle banners on tall timber poles, watchtower / streetlamps / fluted pillars, pavilion tent / haystacks /
    ///     weathered stone arch, wooden palisade fences, stacked crates/barrels, handcart, and warm glowing fire-braziers.
    ///   - Layer 3 (Distant Horizon, lz in [+22..+98]): Open sunlit valley vista tapering down past lz &gt; 15 m to reveal 3
    ///     layered warm sandstone/ochre-slate mountain &amp; mesa ridges (lz = 38 m, 68 m, 98 m) interleaved with sunlit mist bands.
    /// </summary>
    public sealed class EchoBattleStage : MonoBehaviour
    {
        public enum Biome { Meadow, Village, Farm, Ruins }

        static EchoBattleStage inst;
        readonly Dictionary<Biome, GameObject> stages = new();
        readonly List<Object> ownedAssets = new();
        readonly Dictionary<Material, Material> darkFoliageCache = new();

        Material matSplat, matRock, matRockMoss, matRockDark;
        Material matRidge1, matRidge2, matRidge3;
        Material matWoodDark, matWoodPlank, matIron, matCanvas, matStoneRuins, matEmber, matMist;
        readonly Material[] matBanners = new Material[3];
        Sprite sprMist;

        Mesh meshCrate, meshBarrel, meshCart, meshTent, meshWatchtower, meshFence, meshStoneArch;
        Mesh meshBrazierIron, meshBrazierStone, meshBrazierEmbers, meshColumnDrum;
        Mesh meshBannerPole;
        readonly Mesh[] meshBannerCloths = new Mesh[3];
        readonly Mesh[] meshBrokenPillars = new Mesh[3];

        Biome activeBiome;
        bool isOpen;

        public static Biome ActiveBiome => inst ? inst.activeBiome : Biome.Meadow;
        public static bool IsOpen => inst && inst.isOpen;

        public static Biome DetectBiome(Vector3 worldPos)
        {
            if (worldPos.x > 42f || worldPos.z > 58f) return Biome.Ruins;
            if (worldPos.x < -36f && worldPos.z < -12f) return Biome.Farm;
            if (worldPos.x >= -52f && worldPos.x <= 36f && worldPos.z >= -38f && worldPos.z <= 56f) return Biome.Village;
            return Biome.Meadow;
        }

        public static Vector3 Enter(Vector3 encounterWorldPos)
        {
            if (!inst)
            {
                var go = new GameObject("EchoBattleStage");
                DontDestroyOnLoad(go);
                inst = go.AddComponent<EchoBattleStage>();
            }
            var b = DetectBiome(encounterWorldPos);
            inst.Activate(b);
            EchoTerrain.BattleStageY = EchoTerrain.BattleStageCenter.y;
            EchoTerrain.BattleStageOn = true;
            Physics.SyncTransforms();
            return EchoTerrain.BattleStageCenter;
        }

        public static void Exit()
        {
            EchoTerrain.BattleStageOn = false;
            if (!inst) return;
            foreach (var kv in inst.stages) if (kv.Value) kv.Value.SetActive(false);
            inst.isOpen = false;
            Resources.UnloadUnusedAssets();
        }

        void Activate(Biome b)
        {
            EnsureMaterialsAndSharedMeshes();
            foreach (var kv in stages) if (kv.Value) kv.Value.SetActive(false);
            if (!stages.TryGetValue(b, out var root) || !root)
            {
                root = BuildBiomeStage(b);
                stages[b] = root;
            }
            root.SetActive(true);
            activeBiome = b;
            isOpen = true;
        }

        void OnDestroy()
        {
            foreach (var a in ownedAssets) if (a) Destroy(a);
            ownedAssets.Clear();
            darkFoliageCache.Clear();
        }

        T Own<T>(T asset) where T : Object
        {
            if (asset) ownedAssets.Add(asset);
            return asset;
        }

        static Texture2D LoadTex(string p)
        {
            var t = Resources.Load<Texture2D>(p);
            if (t) EchoGroundTiles.Smooth(t);
            return t;
        }

        void EnsureMaterialsAndSharedMeshes()
        {
            var splatSh = Shader.Find("Echo/TerraceSplatLit");
            var rsh     = Shader.Find("Echo/RockTriplanarLit");
            var stoneSh = Shader.Find("Echo/TerraceStoneLit");
            var urpLit  = Shader.Find("Universal Render Pipeline/Lit");
            var sprDef  = Shader.Find("Sprites/Default");

            if (!matSplat)
            {
                if (splatSh)
                {
                    matSplat = Own(new Material(splatSh) { name = "BattleStage_TerraceSplat" });
                    matSplat.SetTexture("_GrassMap",    LoadTex("EchoGround/grass_d"));
                    matSplat.SetTexture("_GrassBump",   LoadTex("EchoGround/grass_n"));
                    matSplat.SetTexture("_CobbleMap",   LoadTex("EchoGround/cobble_d"));
                    matSplat.SetTexture("_CobbleBump",  LoadTex("EchoGround/cobble_n"));
                    matSplat.SetTexture("_DirtMap",     LoadTex("EchoGround/dirt_d"));
                    matSplat.SetTexture("_DirtBump",    LoadTex("EchoGround/dirt_n"));
                    matSplat.SetTexture("_SoilMap",     LoadTex("EchoGround/moss_d"));
                    matSplat.SetTexture("_SoilBump",    LoadTex("EchoGround/moss_n"));
                    matSplat.SetTexture("_TempleMap",   LoadTex("EchoGround/temple_stone_d"));
                    matSplat.SetTexture("_TempleBump",  LoadTex("EchoGround/temple_stone_n"));
                    matSplat.SetTexture("_CliffMap",    LoadTex("EchoGround/cliff_d"));
                    matSplat.SetTexture("_CliffBump",   LoadTex("EchoGround/cliff_n"));
                    matSplat.SetTexture("_BoulderMap",  LoadTex("EchoGround/boulder_d"));
                    matSplat.SetTexture("_BoulderBump", LoadTex("EchoGround/boulder_n"));
                    matSplat.SetFloat("_BumpStrength", 0.95f);
                    matSplat.SetFloat("_CliffBumpStrength", 0.68f);
                }
                else
                {
                    matSplat = Own(new Material(urpLit) { name = "BattleStage_Fallback" });
                    matSplat.SetTexture("_BaseMap", LoadTex("EchoGround/grass_d"));
                    matSplat.SetFloat("_Smoothness", 0f);
                }
            }

            if (!matRock)
            {
                var texMesa = Own(BuildHazySandstoneTex());
                if (rsh)
                {
                    matRock     = Own(MakeRockMat(rsh, "BattleStage_Rock",      0.08f, 3.4f, 0.72f, new Color(0.95f, 0.92f, 0.88f)));
                    matRockMoss = Own(MakeRockMat(rsh, "BattleStage_RockMoss",  0.34f, 3.4f, 0.72f, new Color(0.94f, 0.93f, 0.89f)));
                    matRockDark = Own(MakeRockMat(rsh, "BattleStage_RockDark",  0.10f, 3.0f, 0.65f, new Color(0.36f, 0.34f, 0.38f)));
                    // Warm sunlit sandstone -> ochre-slate -> misty horizon slate with subtle ambient lift & gentle bump (<= 0.45f)
                    matRidge1   = Own(MakeRockMat(rsh, "BattleStage_RidgeNear", 0.04f,  9.2f, 0.45f, new Color(0.88f, 0.82f, 0.73f) * 1.18f, texMesa));
                    matRidge2   = Own(MakeRockMat(rsh, "BattleStage_RidgeMid",  0.00f, 13.5f, 0.34f, new Color(0.78f, 0.77f, 0.80f) * 1.22f, texMesa));
                    matRidge3   = Own(MakeRockMat(rsh, "BattleStage_RidgeFar",  0.00f, 18.0f, 0.24f, new Color(0.70f, 0.74f, 0.82f) * 1.26f, texMesa));
                }
                else
                {
                    var fb = Own(new Material(urpLit) { name = "BattleStage_RockFallback", enableInstancing = true });
                    fb.SetTexture("_BaseMap", LoadTex("EchoGround/boulder_d"));
                    fb.SetFloat("_Smoothness", 0f);
                    matRock = matRockMoss = matRockDark = fb;
                    var fbMesa = Own(new Material(urpLit) { name = "BattleStage_RidgeFallback", enableInstancing = true });
                    fbMesa.SetTexture("_BaseMap", texMesa);
                    fbMesa.SetColor("_BaseColor", new Color(0.88f, 0.82f, 0.73f));
                    fbMesa.SetFloat("_Smoothness", 0f);
                    matRidge1 = matRidge2 = matRidge3 = fbMesa;
                }
            }

            if (!matWoodPlank)
            {
                var texWood   = Own(BuildPixelWoodAtlas());
                var texCnv    = Own(BuildPixelCanvasTex());
                var bumpStone = LoadTex("EchoGround/temple_stone_n");
                var diffStone = LoadTex("EchoGround/temple_stone_d") ?? LoadTex("EchoGround/wall_stone_d");

                matWoodPlank  = Own(MakePropLit(stoneSh, urpLit, "BattleStage_WoodPlank", texWood, null, new Color(0.96f, 0.90f, 0.82f), 0.30f, 0.05f));
                matWoodDark   = Own(MakePropLit(stoneSh, urpLit, "BattleStage_WoodDark",  texWood, null, new Color(0.56f, 0.47f, 0.39f), 0.34f, 0.03f));
                matIron       = Own(MakePropLit(stoneSh, urpLit, "BattleStage_ForgedIron",texWood, null, new Color(0.34f, 0.35f, 0.39f), 0.38f, 0.08f));
                matCanvas     = Own(MakePropLit(stoneSh, urpLit, "BattleStage_Canvas",    texCnv,  null, new Color(0.97f, 0.94f, 0.88f), 0.22f, 0.03f));
                matStoneRuins = Own(MakePropLit(stoneSh, urpLit, "BattleStage_RuinsStone",diffStone, bumpStone, new Color(0.93f, 0.91f, 0.87f), 0.28f, 0.06f));

                for (int i = 0; i < 3; i++)
                {
                    var btex = Own(BuildPixelBannerTex(i));
                    matBanners[i] = Own(MakePropLit(stoneSh, urpLit, "BattleStage_Banner_" + i, btex, null, Color.white, 0.20f, 0.02f));
                }

                var unlitSh = Shader.Find("Universal Render Pipeline/Unlit") ?? sprDef;
                matEmber = Own(new Material(unlitSh) { name = "BattleStage_GlowingEmbers", enableInstancing = true });
                var emberCol = new Color(2.35f, 0.92f, 0.24f, 1f);
                if (matEmber.HasProperty("_BaseColor")) matEmber.SetColor("_BaseColor", emberCol);
                if (matEmber.HasProperty("_Color")) matEmber.SetColor("_Color", emberCol);

                var texMist = Own(BuildMistGradientTex());
                sprMist = Own(Sprite.Create(texMist, new Rect(0, 0, texMist.width, texMist.height), new Vector2(0.5f, 0.5f), 64f));
                matMist = Own(new Material(sprDef ? sprDef : unlitSh) { name = "BattleStage_HorizonMist" });
                matMist.mainTexture = texMist;
            }

            if (!meshCrate)
            {
                meshCrate         = Own(BuildCrateMesh());
                meshBarrel        = Own(BuildBarrelMesh());
                meshCart          = Own(BuildWoodenCartMesh());
                meshTent          = Own(BuildExpeditionTentMesh());
                meshWatchtower    = Own(BuildWatchtowerMesh());
                meshFence         = Own(BuildWoodenFenceMesh());
                meshStoneArch     = Own(BuildWeatheredStoneArchMesh());
                meshBrazierIron   = Own(BuildBrazierStandMesh(false));
                meshBrazierStone  = Own(BuildBrazierStandMesh(true));
                meshBrazierEmbers = Own(BuildEmberMoundMesh());
                meshColumnDrum    = Own(BuildFallenColumnDrumMesh());
                meshBannerPole    = Own(BuildBannerPoleTimberMesh());
                for (int i = 0; i < 3; i++)
                {
                    meshBannerCloths[i]  = Own(BuildBannerClothMesh(i));
                    meshBrokenPillars[i] = Own(BuildBrokenFlutedPillarMesh(i));
                }
            }
        }

        static Material MakeRockMat(Shader sh, string name, float moss, float scale, float bump, Color tint, Texture2D overrideDiff = null)
        {
            var m = new Material(sh) { name = name, enableInstancing = true };
            var cd = overrideDiff ? overrideDiff : LoadTex("EchoGround/cliff_d");
            var cn = LoadTex("EchoGround/cliff_n");
            var bd = overrideDiff ? overrideDiff : LoadTex("EchoGround/boulder_d");
            var bn = LoadTex("EchoGround/boulder_n");
            var md = LoadTex("EchoGround/moss_d");
            var mn = LoadTex("EchoGround/moss_n");
            if (cd || bd) { m.SetTexture("_CliffMap", cd ? cd : bd); m.SetTexture("_TopMap", bd ? bd : cd); }
            if (cn || bn) { m.SetTexture("_CliffBump", cn ? cn : bn); m.SetTexture("_TopBump", bn ? bn : cn); }
            if (md) m.SetTexture("_MossMap", md);
            if (mn) m.SetTexture("_MossBump", mn);
            m.SetColor("_Color", tint);
            m.SetFloat("_Scale", scale);
            m.SetFloat("_BumpStrength", bump);
            m.SetFloat("_MossMix", moss);
            return m;
        }

        static Material MakePropLit(Shader stoneSh, Shader urpLit, string name, Texture2D mainTex, Texture2D bumpTex, Color tint, float cavity, float bevel)
        {
            if (stoneSh)
            {
                var m = new Material(stoneSh) { name = name, enableInstancing = true };
                if (mainTex) m.SetTexture("_MainTex", mainTex);
                if (bumpTex) m.SetTexture("_BumpMap", bumpTex);
                m.SetColor("_Color", tint);
                m.SetFloat("_BumpScale", bumpTex ? 1.25f : 0f);
                m.SetFloat("_DetailBump", bumpTex ? 0.25f : 0f);
                m.SetFloat("_Cavity", cavity);
                m.SetFloat("_BevelLift", bevel);
                return m;
            }
            var fb = new Material(urpLit) { name = name, enableInstancing = true };
            if (mainTex) fb.SetTexture("_BaseMap", mainTex);
            if (bumpTex) { fb.SetTexture("_BumpMap", bumpTex); fb.SetFloat("_BumpScale", 1.2f); fb.EnableKeyword("_NORMALMAP"); }
            fb.SetColor("_BaseColor", tint);
            fb.SetFloat("_Smoothness", 0f);
            fb.SetFloat("_Metallic", 0f);
            return fb;
        }

        Material GetDarkFoliageMaterial(Material src)
        {
            if (!src) return matRockDark;
            if (darkFoliageCache.TryGetValue(src, out var cached) && cached) return cached;
            var dark = Own(new Material(src) { name = src.name + "_FgBokehDark" });
            var darkCol = new Color(0.35f, 0.38f, 0.34f, 1f);
            if (dark.HasProperty("_Tint")) dark.SetColor("_Tint", darkCol);
            if (dark.HasProperty("_Color")) dark.SetColor("_Color", darkCol);
            if (dark.HasProperty("_BaseColor")) dark.SetColor("_BaseColor", darkCol);
            darkFoliageCache[src] = dark;
            return dark;
        }

        static float SS(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Asymmetric OT2 cutaway cliff lip along the front edge (strictly &lt;= -2.40 m so lz in [-2.35..+6.8] stays 100% flat):
        ///   - Left half (lx &lt; -1.2f): pushed closer to camera (-4.0f .. -4.8f) extending warm cobble/dirt toward bottom-left.
        ///   - Center-right &amp; right (lx &gt;= -1.2f): recessed inward (-2.45f .. -3.1f) forming the sunken scrubby cutaway pit.
        /// </summary>
        static float CliffLipZ(float lx)
        {
            float rightRecess = SS(-2.6f, 0.2f, lx);
            float baseLip = Mathf.Lerp(-4.38f, -2.78f, rightRecess);
            float jag = (Mathf.PerlinNoise(lx * 0.46f + 11.2f, 3.7f) - 0.5f) * 0.58f
                      + (Mathf.PerlinNoise(lx * 1.25f + 5.1f, 8.9f) - 0.5f) * 0.18f;
            float lip = baseLip + jag;
            if (lip > -2.46f)
            {
                float d = lip + 2.46f;
                lip = -2.46f + 0.06f * (d / (0.06f + d));
            }
            return lip;
        }

        /// <summary>
        /// Local height of the sculpted diorama stage at (lx, lz) relative to BattleStageCenter.
        /// - lz &lt; CliffLipZ(lx): clean planar cutaway drop into a y = -2.8 m earthy/scrubby hollow.
        /// - lz in [CliffLipZ .. +6.8], |lx| &lt; 13.5: strictly 0.000f dead-flat combat floor.
        /// - lz &gt; +6.8: low y = 0.65 m mid-ground prop shelf (lz = 7.2..12.5 m) tapering down to 0.15..0.45 m past lz &gt; 15 m
        ///   across the central vista window (|lx| &lt; 13.5f), while only lateral flanks |lx| &gt; 14f rise into 2.2..3.8 m bluffs.
        /// </summary>
        static float StageHeight(Biome b, float lx, float lz)
        {
            // 1. Layer 1 Foreground Cutaway Cliff Cross-Section & Sunken Hollow (lz < CliffLipZ)
            float lip = CliffLipZ(lx);
            if (lz < lip)
            {
                float tDrop = SS(lip, lip - 1.45f, lz);
                float strataN = Mathf.PerlinNoise(lx * 0.45f + 17.3f, lz * 0.62f + 9.4f);
                float cragFacet = (Mathf.PerlinNoise(lx * 0.92f + 3.2f, lz * 0.92f + 21.7f) - 0.5f) * 0.18f;
                float steps = 2.4f + strataN * 0.60f;
                float sPhase = tDrop * steps;
                float sIdx = Mathf.Floor(sPhase);
                float steppedT = Mathf.Clamp01((sIdx + SS(0.18f, 0.82f, sPhase - sIdx)) / steps);
                float dropCurve = Mathf.Lerp(tDrop, steppedT, 0.48f);
                float hollowFloor = (strataN - 0.5f) * 0.22f * SS(lip - 1.2f, lip - 2.4f, lz);
                return -2.82f * dropCurve + cragFacet * Mathf.Sin(tDrop * Mathf.PI) + hollowFloor;
            }

            // 2. Guaranteed 100% dead-flat combat arena plateau (lz in [lip .. +6.8], |lx| < 13.5)
            float ax = Mathf.Abs(lx);
            if (lz <= 6.8f && ax < 13.5f) return 0f;

            // 3. Low mid-ground prop shelf (0.65 m at lz = 7.2..12.5 m) tapering down to 0.15..0.45 m for lz > 15 m!
            float shelfRise = SS(6.8f, 8.2f, lz);
            float shelfTaper = SS(14.2f, 20.5f, lz);
            float wave = Mathf.PerlinNoise(lx * 0.10f + 31.4f, lz * 0.10f + 12.7f) - 0.5f;
            float tier1H = 0.65f + wave * 0.10f;
            float taperedBackH = Mathf.Clamp(0.28f + wave * 0.16f, 0.15f, 0.45f);
            // Past lz = 31 m (inside DistantRidge_1's front foot), tuck ground edge cleanly below y = 0 so no grass seam shows
            float horizonTuck = 0.85f * SS(31.0f, 38.0f, lz);
            float centerBankH = shelfRise * (Mathf.Lerp(tier1H, taperedBackH, shelfTaper) - horizonTuck);

            // 4. Far left/right lateral flanks (|lx| > 14f) rise into 2.2m..3.8m framing side bluffs
            float flankMask = SS(13.8f, 21.5f, ax) * SS(-0.8f, 10.2f, lz);
            float bluffWave = (Mathf.PerlinNoise(lx * 0.06f + 7.1f, lz * 0.06f + 43.2f) - 0.45f) * 0.80f;
            float sideBluffH = flankMask * Mathf.Clamp(2.80f + 0.75f * SS(12.0f, 26.0f, lz) + bluffWave, 2.2f, 3.8f);

            return centerBankH * (1f - flankMask * 0.55f) + sideBluffH;
        }

        static float[] BuildAxisCoords(float minOuter, float minInner, float maxInner, float maxOuter, float outerStep, float innerStep)
        {
            var list = new List<float>(160);
            for (float v = minOuter; v < minInner - 0.001f; v += outerStep) list.Add(v);
            int innerCount = Mathf.RoundToInt((maxInner - minInner) / innerStep);
            for (int i = 0; i <= innerCount; i++) list.Add(minInner + i * innerStep);
            for (float v = maxInner + outerStep; v <= maxOuter + 0.001f; v += outerStep) list.Add(v);
            return list.ToArray();
        }

        GameObject BuildBiomeStage(Biome b)
        {
            Vector3 org = EchoTerrain.BattleStageCenter;
            var root = new GameObject("Stage_" + b);
            root.transform.SetParent(transform, false);
            root.transform.position = org;

            // 1. Watertight Multi-Resolution Sculpted Splat Ground Mesh:
            //    0.5m crisp rock facets throughout central [-24..24] x [-14..24], seamlessly framed to [-56..56] x [-26..38]
            float[] xs = BuildAxisCoords(-56f, -24f, 24f, 56f, 2.0f, 0.5f);
            float[] zs = BuildAxisCoords(-26f, -14f, 24f, 38f, 1.5f, 0.5f);
            int nx = xs.Length, nz = zs.Length;

            var verts = new Vector3[nx * nz];
            var uv0 = new Vector2[nx * nz];
            var uv1 = new Vector2[nx * nz]; // (cobbleW, dirtW)
            var uv2 = new Vector2[nx * nz]; // (+soilW or -templeW, cliffW)
            var tris = new int[(nx - 1) * (nz - 1) * 6];

            for (int iz = 0; iz < nz; iz++)
            {
                float lz = zs[iz];
                for (int ix = 0; ix < nx; ix++)
                {
                    float lx = xs[ix];
                    float ly = StageHeight(b, lx, lz);
                    int idx = iz * nx + ix;
                    verts[idx] = new Vector3(lx, ly, lz);
                    uv0[idx] = new Vector2((lx + 56f) / 112f, (lz + 26f) / 64f);

                    // Organic arena surface splat weights + extended warm left-foreground apron (lx < -1.2f, lz in [-4.8..+1.0])
                    float n = Mathf.PerlinNoise(lx * 0.16f + 19.3f, lz * 0.16f + 5.7f) * 0.55f - 0.25f;
                    float cobble = 0f, dirt = 0f, soilOrTemple = 0f, cliff = 0f;
                    float pathCurve = Mathf.Sin(lx * 0.11f) * 0.45f;
                    float dZ = Mathf.Abs(lz - pathCurve);
                    float ovalR = Mathf.Sqrt((lx * lx) / (7.8f * 7.8f) + (lz * lz) / (4.4f * 4.4f)) + n * 0.22f;
                    float leftApron = (1f - SS(-7.8f, -9.8f, lx)) * (1f - SS(-1.4f, 0.6f, lx))
                                    * SS(-5.0f, -3.6f, lz) * (1f - SS(-0.2f, 1.8f, lz));

                    if (b == Biome.Village)
                    {
                        cobble = Mathf.Max(1f - SS(0.74f, 1.10f, ovalR), leftApron * 0.88f);
                        float lane = 1f - SS(1.8f, 3.2f, dZ + n * 0.5f);
                        dirt = Mathf.Clamp01(Mathf.Max(lane * 0.65f, Mathf.Max((1f - SS(0.95f, 1.38f, ovalR)) * 0.75f, leftApron * 0.92f)) * (1f - cobble));
                    }
                    else if (b == Biome.Farm)
                    {
                        dirt = Mathf.Max(1f - SS(2.1f, 3.8f, dZ + n * 0.6f), leftApron * 0.86f);
                        float fieldPatch = SS(8.5f, 12.5f, lz) * (1f - SS(22f, 28f, lz));
                        soilOrTemple = Mathf.Clamp01(fieldPatch * 0.75f + (1f - dirt) * 0.22f);
                    }
                    else if (b == Biome.Ruins)
                    {
                        float stoneCourt = Mathf.Max(1f - SS(0.78f, 1.12f, ovalR), leftApron * 0.85f);
                        soilOrTemple = -stoneCourt; // negative = temple_stone_d/n in EchoTerraceSplatLit
                        dirt = Mathf.Max((1f - SS(0.95f, 1.32f, ovalR)), leftApron * 0.85f) * (1f - stoneCourt) * 0.60f;
                    }
                    else // Meadow
                    {
                        float trail = 1f - SS(1.75f, 3.35f, dZ + n * 0.65f);
                        float pad = Mathf.Max(1f - SS(0.82f, 1.18f, ovalR), leftApron * 0.86f);
                        dirt = Mathf.Clamp01(Mathf.Max(trail * 0.85f, pad * 0.80f));
                        soilOrTemple = Mathf.Clamp01((1f - SS(2.6f, 4.6f, dZ)) * (1f - dirt) * 0.35f);
                    }

                    // Slope-based cliff rock on backdrop terrace risers
                    float hL = StageHeight(b, lx - 0.5f, lz), hR = StageHeight(b, lx + 0.5f, lz);
                    float hD = StageHeight(b, lx, lz - 0.5f), hU = StageHeight(b, lx, lz + 0.5f);
                    float slope = Mathf.Sqrt((hR - hL) * (hR - hL) + (hU - hD) * (hU - hD));
                    cliff = SS(0.24f, 0.52f, slope) * 0.88f;

                    // Cutaway cliff cross-section: clean rock face + dark earthy/scrubby hollow floor at y = -2.8m
                    float lip = CliffLipZ(lx);
                    if (lz <= lip + 0.02f)
                    {
                        float hollowPit = SS(lip - 1.15f, lip - 1.65f, lz);
                        cliff = Mathf.Lerp(1.0f, 0.34f, hollowPit);
                        soilOrTemple = Mathf.Lerp(soilOrTemple, 0.82f, hollowPit);
                        dirt = Mathf.Lerp(dirt, 0.36f, hollowPit);
                    }
                    else if (lz < lip + 0.42f)
                    {
                        float rimDist = lz - lip;
                        float rimRock = (1f - SS(0f, 0.18f, rimDist)) * 0.72f;
                        float rimDirt = (1f - SS(0f, 0.38f, rimDist)) * 0.90f;
                        cliff = Mathf.Max(cliff, rimRock);
                        dirt = Mathf.Max(dirt, rimDirt * (1f - cobble * 0.30f));
                    }

                    uv1[idx] = new Vector2(cobble, dirt);
                    uv2[idx] = new Vector2(soilOrTemple, cliff);
                }
            }

            int ti = 0;
            for (int iz = 0; iz < nz - 1; iz++)
            {
                for (int ix = 0; ix < nx - 1; ix++)
                {
                    int v00 = iz * nx + ix, v10 = v00 + 1, v01 = v00 + nx, v11 = v01 + 1;
                    tris[ti++] = v00; tris[ti++] = v01; tris[ti++] = v10;
                    tris[ti++] = v10; tris[ti++] = v01; tris[ti++] = v11;
                }
            }

            var mesh = Own(new Mesh { name = "BattleStageGround_" + b, indexFormat = IndexFormat.UInt32 });
            mesh.vertices = verts;
            mesh.uv = uv0;
            mesh.uv2 = uv1;
            mesh.uv3 = uv2;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            var groundGo = new GameObject("Ground");
            groundGo.transform.SetParent(root.transform, false);
            groundGo.layer = EchoTerrain.WalkLayer;
            groundGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var gmr = groundGo.AddComponent<MeshRenderer>();
            gmr.sharedMaterial = matSplat;
            gmr.shadowCastingMode = ShadowCastingMode.On;
            gmr.receiveShadows = true;
            groundGo.AddComponent<MeshCollider>().sharedMesh = mesh;

            // 2. Layer 1: Clean Cutaway Cliff Subtle Low Rim Stones, Sunken Hollow Scrub & Outer Edge Bokeh Framing
            PopulateForegroundCutaway(root.transform, b);

            // 3. Layer 2: Mid-Ground Signature OT2 Silhouette Props (|lx| <= 8.2) & Warm Fire-Brazier Light Pools
            PopulateBackdrop(root.transform, b);

            // 4. Layer 3: Multi-Layer Sunlit Sandstone/Slate Mountain Ridges & Horizon Mist Bands
            PopulateDistantHorizon(root.transform, b);

            return root;
        }

        // =========================================================================================================
        // LAYER 1 — Clean Asymmetric Cutaway Cliff + Sunken Scrub Hollow + Outer-Edge Bokeh Framing (|lx| > 5.4)
        // =========================================================================================================
        void PopulateForegroundCutaway(Transform root, Biome b)
        {
            var fgHost = new GameObject("ForegroundCutaway");
            fgHost.transform.SetParent(root, false);

            var rockPrefabs = LoadRockPrefabs();
            var bushTpl = FindSceneTemplate("bush_0") ?? FindSceneTemplate("bush_1") ?? FindSceneTemplate("bush_2");
            var rimMat = (b == Biome.Meadow || b == Biome.Ruins) ? matRockMoss : matRock;

            // A. Small, subtle (0.35..0.50) stratified rim stones tucked LOW (y = -0.65 .. -1.18m) inside the cliff wall —
            //    NO giant boulders in center foreground lx in [-4.8 .. +4.8]!
            var lowRimStones = new (float lx, float zOff, float sc, float topY, float yaw, float pitch)[]
            {
                (-5.1f, -0.45f, 0.46f, -0.62f, 118f, -10f),
                (-2.8f, -0.52f, 0.38f, -0.78f, 210f,  12f),
                (-0.6f, -0.55f, 0.42f, -0.86f,  64f,  -9f),
                ( 1.5f, -0.62f, 0.44f, -0.95f, 152f,  11f),
                ( 3.4f, -0.58f, 0.39f, -0.74f, 285f, -12f),
                ( 5.0f, -0.50f, 0.48f, -0.68f,  42f,   9f),
            };

            for (int i = 0; i < lowRimStones.Length && rockPrefabs.Count > 0; i++)
            {
                var rr = lowRimStones[i];
                float lz = CliffLipZ(rr.lx) + rr.zOff;
                var pf = rockPrefabs[i % rockPrefabs.Count];
                SpawnRockWithTopY(pf, fgHost.transform, root.position.y, rr.lx, lz, rr.topY,
                    Quaternion.Euler(rr.pitch, rr.yaw, (i % 2 == 0 ? 5f : -5f)),
                    new Vector3(rr.sc * 1.15f, rr.sc * 0.72f, rr.sc * 0.90f), rimMat, true);
            }

            // B. Small overhang shrubs (bush_0 scaled 0.42f..0.58f) tucked DOWN inside the sunken right/center-right hollow
            //    (y = -0.8f .. -1.4f), matching the sunken scrubby cutaway pit in the bottom-right of OT2 Shots #6/#7/#9!
            var hollowScrub = new (float lx, float zOff, float sc, float topY, float yaw)[]
            {
                (-3.4f, -0.72f, 0.42f, -1.18f,  35f),
                (-0.8f, -0.78f, 0.46f, -0.96f, 125f),
                ( 0.7f, -0.86f, 0.52f, -0.88f, 215f),
                ( 2.0f, -0.98f, 0.56f, -1.16f,  75f),
                ( 3.2f, -0.84f, 0.48f, -0.84f, 165f),
                ( 4.3f, -1.04f, 0.55f, -1.32f, 290f),
                ( 5.3f, -0.82f, 0.45f, -0.94f,  50f),
            };
            for (int i = 0; i < hollowScrub.Length; i++)
            {
                var hs = hollowScrub[i];
                float lz = CliffLipZ(hs.lx) + hs.zOff;
                if (bushTpl)
                {
                    var g = SpawnBackdropClone(bushTpl, fgHost.transform, new Vector3(hs.lx, 0f, lz), hs.yaw, hs.sc);
                    AlignCloneTopY(g, root.position.y, hs.topY, true, false);
                }
            }

            // C. Dark Defocused Foreground Framing Clusters strictly far out at left/right edges (|lx| > 5.4f),
            //    placed cleanly beyond CliffLipZ(lx) with ShadowCastingMode.Off.
            var cornerClusters = new (float lx, float lz, float scX, float scY, float topY, float yaw, bool hasShrub)[]
            {
                // Far Bottom-Left Edge (|lx| > 5.4f, pushed past the extended left cliff lip)
                (-6.15f, -5.05f, 1.15f, 0.95f, 0.52f,  42f, true),
                (-7.15f, -4.85f, 1.32f, 1.10f, 0.72f, 158f, true),
                // Far Bottom-Right Edge (|lx| > 5.4f)
                ( 5.85f, -4.15f, 1.12f, 0.92f, 0.50f, 330f, true),
                ( 6.85f, -3.90f, 1.34f, 1.12f, 0.74f, 215f, true),
            };

            for (int i = 0; i < cornerClusters.Length; i++)
            {
                var cc = cornerClusters[i];
                float safeZ = Mathf.Min(cc.lz, CliffLipZ(cc.lx) - 0.55f);
                if (rockPrefabs.Count > 0)
                {
                    var pf = rockPrefabs[(i + 1) % rockPrefabs.Count];
                    SpawnRockWithTopY(pf, fgHost.transform, root.position.y, cc.lx, safeZ, cc.topY,
                        Quaternion.Euler(-8f, cc.yaw, 5f),
                        new Vector3(cc.scX, cc.scY, cc.scX), matRockDark, false);
                }
                if (cc.hasShrub && bushTpl)
                {
                    float sx = cc.lx + (cc.lx < 0f ? 0.32f : -0.32f);
                    var sb = SpawnBackdropClone(bushTpl, fgHost.transform, new Vector3(sx, 0f, safeZ + 0.16f), cc.yaw + 48f, 0.56f);
                    AlignCloneTopY(sb, root.position.y, cc.topY - 0.06f, false, true);
                }
            }
        }

        static List<GameObject> LoadRockPrefabs()
        {
            string[] rockPaths = { "EchoStage/rock_var_a", "EchoStage/rock_var_b", "EchoStage/rock_var_c" };
            var list = new List<GameObject>(3);
            foreach (var rp in rockPaths)
            {
                var pf = Resources.Load<GameObject>(rp);
                if (pf) list.Add(pf);
            }
            return list;
        }

        static void SpawnRockWithTopY(GameObject pf, Transform parent, float stageBaseY, float lx, float lz, float targetTopY,
            Quaternion localRot, Vector3 scale, Material mat, bool castShadows)
        {
            var g = Instantiate(pf, parent);
            g.SetActive(true);
            g.transform.localPosition = new Vector3(lx, 0f, lz);
            g.transform.localRotation = localRot;
            g.transform.localScale = scale;
            foreach (var col in g.GetComponentsInChildren<Collider>(true)) Destroy(col);
            float maxRelY = float.MinValue;
            foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.enabled = true;
                mr.gameObject.layer = 8;
                if (mat) mr.sharedMaterial = mat;
                mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                mr.receiveShadows = true;
                maxRelY = Mathf.Max(maxRelY, mr.bounds.max.y - stageBaseY);
            }
            if (maxRelY > float.MinValue * 0.5f)
                g.transform.localPosition += Vector3.up * (targetTopY - maxRelY);
        }

        void AlignCloneTopY(GameObject g, float stageBaseY, float targetTopY, bool castShadows, bool darkenFoliage)
        {
            if (!g) return;
            float maxRelY = float.MinValue;
            foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                if (darkenFoliage) mr.sharedMaterial = GetDarkFoliageMaterial(mr.sharedMaterial);
                maxRelY = Mathf.Max(maxRelY, mr.bounds.max.y - stageBaseY);
            }
            if (maxRelY > float.MinValue * 0.5f)
                g.transform.localPosition += Vector3.up * (targetTopY - maxRelY);
        }

        // =========================================================================================================
        // LAYER 2 — Rich Mid-Ground Narrative Props & Warm Brazier Light Pools (lz in [+7.0 .. +18.0])
        //           Center Vista (lx in [-3.2 .. +3.2] at lz < 14m) kept 100% clear of tall opaque obstacles!
        // =========================================================================================================
        static GameObject FindSceneTemplate(string prefix)
        {
            var val = GameObject.Find("Valley");
            if (!val) return null;
            foreach (var tr in val.GetComponentsInChildren<Transform>(true))
            {
                if (tr && tr != val.transform && tr.name.StartsWith(prefix) && tr.GetComponentInChildren<MeshRenderer>(true))
                    return tr.gameObject;
            }
            return null;
        }

        static GameObject SpawnBackdropClone(GameObject tpl, Transform parent, Vector3 localPos, float yaw, float scaleMul = 1f)
        {
            if (!tpl) return null;
            var g = Instantiate(tpl, parent);
            g.SetActive(true);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            g.transform.localScale = tpl.transform.lossyScale * scaleMul;
            foreach (var col in g.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var mb in g.GetComponentsInChildren<MonoBehaviour>(true)) Destroy(mb);
            foreach (var lt in g.GetComponentsInChildren<Light>(true)) Destroy(lt);
            foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.enabled = true;
                mr.gameObject.layer = 8;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }
            return g;
        }

        static GameObject SpawnMeshProp(string name, Mesh mesh, Material mat, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale, bool castShadows = true)
        {
            var g = new GameObject(name);
            g.layer = 8;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = localRot;
            g.transform.localScale = scale;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = g.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = castShadows;
            return g;
        }

        void PopulateBackdrop(Transform root, Biome b)
        {
            var propsHost = new GameObject("Backdrop");
            propsHost.transform.SetParent(root, false);

            // 1. Modest accent boulders on outer mid-ground flanks (center vista lx in [-3.4..+3.4] kept 100% clear)
            var rockPrefabs = LoadRockPrefabs();
            var rockSpots = new (float x, float z, float sc, float yaw)[]
            {
                (-7.9f,  8.3f, 0.78f,  35f),
                (-3.6f,  9.6f, 0.62f, 140f),
                ( 7.9f,  8.4f, 0.80f, 310f),
                (-11.8f, 12.2f, 1.15f, 80f),
                ( 11.8f, 12.5f, 1.18f, 265f),
            };
            var rMat = (b == Biome.Ruins || b == Biome.Meadow) ? matRockMoss : matRock;
            for (int i = 0; i < rockSpots.Length && rockPrefabs.Count > 0; i++)
            {
                var rs = rockSpots[i];
                if (b == Biome.Village && i == 1) continue;
                var pf = rockPrefabs[i % rockPrefabs.Count];
                var instRock = Instantiate(pf, propsHost.transform);
                float gy = StageHeight(b, rs.x, rs.z);
                instRock.transform.localPosition = new Vector3(rs.x, gy - 0.12f * rs.sc, rs.z);
                instRock.transform.localRotation = Quaternion.Euler(0f, rs.yaw, 0f);
                instRock.transform.localScale = Vector3.one * rs.sc;
                foreach (var col in instRock.GetComponentsInChildren<Collider>(true)) Destroy(col);
                foreach (var mr in instRock.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.gameObject.layer = 8;
                    if (rMat) mr.sharedMaterial = rMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            // 2. Signature OT2 Mid-Ground Silhouette Props strictly inside lx in [-8.2 .. +8.2]
            //    (with center fighter gap lx in [-2.4 .. +2.2] kept completely low & open to the mountain skyline!)
            if (b == Biome.Village)
            {
                var lamp = FindSceneTemplate("01_雾灯柱") ?? FindSceneTemplate("17_暖光街道灯柱");

                // Wooden palisade / village fence line framing right road (lx = +2.8..+5.0, lz = 10.5) & left flank
                SpawnWoodenFence(propsHost.transform, b, -7.2f,  9.5f,   8f, 0.82f);
                SpawnWoodenFence(propsHost.transform, b,  2.8f, 10.5f,  -4f, 0.80f);
                SpawnWoodenFence(propsHost.transform, b,  5.0f, 10.5f,  -8f, 0.80f);

                // Left mid-ground silhouettes: tall tattered banner (-4.9, 8.2), watchtower (-6.8, 12.5), streetlamp, crates (-6.0, 8.4), brazier
                BuildBannerPole(propsHost.transform, b, -4.9f, 8.2f, 16f, 0, 1.00f);
                SpawnWatchtower(propsHost.transform, b, -6.8f, 12.5f, 152f, 0.80f);
                SpawnSupplyCluster(propsHost.transform, b, -6.0f, 8.4f, 22f);
                BuildFireBrazier(propsHost.transform, b, -4.1f, 8.3f, false, false);
                if (lamp)
                {
                    Vector3 lPosL = new Vector3(-5.5f, StageHeight(b, -5.5f, 10.4f), 10.4f);
                    SpawnBackdropClone(lamp, propsHost.transform, lPosL, 165f, 0.70f);
                }

                // Right mid-ground silhouettes: pavilion tent (+6.4, 11.2), handcart (+7.3, 9.0), second banner (+3.8, 13.2), crates, brazier
                SpawnExpeditionTent(propsHost.transform, b, 6.4f, 11.2f, -148f, 0.98f);
                SpawnWoodenCart(propsHost.transform, b, 7.3f, 9.0f, -142f);
                SpawnSupplyCluster(propsHost.transform, b, 5.7f, 8.6f, -30f);
                BuildBannerPole(propsHost.transform, b, 3.8f, 13.2f, -18f, 1, 1.04f);
                BuildFireBrazier(propsHost.transform, b, 4.3f, 8.6f, false, true);
                if (lamp)
                {
                    Vector3 lPosR = new Vector3(7.6f, StageHeight(b, 7.6f, 11.8f), 11.8f);
                    SpawnBackdropClone(lamp, propsHost.transform, lPosR, 195f, 0.70f);
                }
            }
            else if (b == Biome.Farm)
            {
                var hay  = FindSceneTemplate("15_干草垛");
                var mill = FindSceneTemplate("02_雾灯谷风车") ?? FindSceneTemplate("09_村庄瞭望塔");

                // Wooden harvest fences on right (lx = +2.8..+5.0, lz = 10.5) & left flank
                SpawnWoodenFence(propsHost.transform, b, -7.1f,  9.4f,   6f, 0.82f);
                SpawnWoodenFence(propsHost.transform, b,  2.8f, 10.5f,  -4f, 0.80f);
                SpawnWoodenFence(propsHost.transform, b,  5.0f, 10.5f,  -8f, 0.80f);

                // Left mid-ground: tattered banner (-4.9, 8.2), timber watchtower (-6.8, 12.5), stacked crates (-6.0, 8.4), brazier
                BuildBannerPole(propsHost.transform, b, -4.9f, 8.2f, 14f, 1, 1.00f);
                SpawnWatchtower(propsHost.transform, b, -6.8f, 12.5f, 148f, 0.80f);
                if (mill)
                    SpawnBackdropClone(mill, propsHost.transform, new Vector3(-7.8f, StageHeight(b, -7.8f, 15.8f), 15.8f), 155f, 0.72f);
                SpawnSupplyCluster(propsHost.transform, b, -6.0f, 8.4f, 16f);
                BuildFireBrazier(propsHost.transform, b, -4.1f, 8.3f, false, false);

                // Right mid-ground: haystacks & harvest cart (+6.4, 11.2 / +7.2, 9.2), second banner (+3.8, 13.2), crates, brazier
                if (hay)
                {
                    SpawnBackdropClone(hay, propsHost.transform, new Vector3( 6.4f, StageHeight(b,  6.4f, 11.2f), 11.2f), -32f, 0.96f);
                    SpawnBackdropClone(hay, propsHost.transform, new Vector3( 7.6f, StageHeight(b,  7.6f, 12.1f), 12.1f),  24f, 0.88f);
                    SpawnBackdropClone(hay, propsHost.transform, new Vector3(-7.4f, StageHeight(b, -7.4f, 10.4f), 10.4f),  28f, 0.86f);
                }
                else
                {
                    SpawnExpeditionTent(propsHost.transform, b, 6.4f, 11.2f, -150f, 0.96f);
                }
                SpawnWoodenCart(propsHost.transform, b, 6.0f, 8.8f, -138f);
                SpawnSupplyCluster(propsHost.transform, b, 7.3f, 9.4f, -26f);
                BuildBannerPole(propsHost.transform, b, 3.8f, 13.2f, -20f, 0, 1.04f);
                BuildFireBrazier(propsHost.transform, b, 4.3f, 8.6f, false, true);
            }
            else if (b == Biome.Ruins)
            {
                // Left mid-ground: tattered crimson banner (-4.9, 8.2), fluted ruin pillars (-6.8, 12.5 & -5.5, 9.5), crates (-6.0, 8.4), brazier
                BuildBannerPole(propsHost.transform, b, -4.9f, 8.2f, 18f, 0, 1.02f);
                BuildBrokenPillar(propsHost.transform, b, -6.8f, 12.5f, 135f, 2, 1.12f, false);
                BuildBrokenPillar(propsHost.transform, b, -5.5f,  9.6f,  24f, 1, 0.96f, true);
                SpawnSupplyCluster(propsHost.transform, b, -6.0f, 8.4f, 28f);
                BuildFireBrazier(propsHost.transform, b, -4.1f, 8.3f, true, false);

                // Right mid-ground: weathered stone arch (+6.4, 11.2), second banner (+3.8, 13.2), low ruin blocks (+2.9..+4.9, 10.5), brazier
                SpawnStoneArch(propsHost.transform, b, 6.4f, 11.2f, -162f, 0.92f);
                BuildBrokenPillar(propsHost.transform, b, 3.0f, 10.5f, -42f, 0, 0.82f, true);
                BuildBrokenPillar(propsHost.transform, b, 7.7f, 12.4f, 210f, 1, 1.02f, false);
                SpawnSupplyCluster(propsHost.transform, b, 5.7f, 8.6f, -32f);
                BuildBannerPole(propsHost.transform, b, 3.8f, 13.2f, -16f, 2, 1.05f);
                BuildFireBrazier(propsHost.transform, b, 4.3f, 8.6f, true, true);
            }
            else // Meadow
            {
                // Wooden trail palisade/fence on right (lx = +2.8..+5.0, lz = 10.5)
                SpawnWoodenFence(propsHost.transform, b, 2.8f, 10.5f, -5f, 0.80f);
                SpawnWoodenFence(propsHost.transform, b, 5.0f, 10.5f, -9f, 0.80f);

                // Left mid-ground: tattered banner (-4.9, 8.2), outpost watchtower (-6.8, 12.5), crates (-6.0, 8.4), cart, brazier
                BuildBannerPole(propsHost.transform, b, -4.9f, 8.2f, 15f, 0, 1.02f);
                SpawnWatchtower(propsHost.transform, b, -6.8f, 12.5f, 150f, 0.78f);
                SpawnSupplyCluster(propsHost.transform, b, -6.0f, 8.4f, 19f);
                SpawnWoodenCart(propsHost.transform, b, -7.3f, 9.6f, 142f);
                BuildFireBrazier(propsHost.transform, b, -4.1f, 8.3f, false, true);

                // Right mid-ground: expedition pavilion tent (+6.4, 11.2), second banner (+3.8, 13.2), crates, brazier
                SpawnExpeditionTent(propsHost.transform, b, 6.4f, 11.2f, -150f, 1.02f);
                SpawnSupplyCluster(propsHost.transform, b, 5.7f, 8.7f, -24f);
                BuildBannerPole(propsHost.transform, b, 3.8f, 13.2f, -20f, 1, 1.05f);
                BuildFireBrazier(propsHost.transform, b, 4.3f, 8.6f, false, false);
            }

            // 3. Low shrubs along the back shelf (strictly outside center fighter gap lx in [-3.0..+3.0])
            var bushA = FindSceneTemplate("bush_0") ?? FindSceneTemplate("bush_1");
            var bushSpots = new (float x, float z, float sc)[]
            {
                (-8.0f, 8.1f, 0.75f), (-5.2f, 8.5f, 0.68f), (5.3f, 8.4f, 0.68f), (8.1f, 8.1f, 0.76f),
                (-3.4f, 11.0f, 0.65f), (3.4f, 11.4f, 0.65f)
            };
            for (int i = 0; i < bushSpots.Length; i++)
            {
                var bs = bushSpots[i];
                SpawnBackdropClone(bushA, propsHost.transform, new Vector3(bs.x, StageHeight(b, bs.x, bs.z), bs.z), i * 67f, bs.sc);
            }

            // 4. Sparse, smaller outer-flank trees ONLY at |lx| > 7.8f so they NEVER block watchtower, tent, banners, or mountain skyline!
            var treeBroad = FindSceneTemplate("tree_b0") ?? FindSceneTemplate("tree_b2");
            var treePine  = FindSceneTemplate("tree_c0") ?? FindSceneTemplate("tree_c1") ?? treeBroad;
            var treeSpots = new (float x, float z, float sc, bool pine)[]
            {
                ( -8.3f, 14.8f, 0.70f, true),
                (-11.2f, 12.2f, 0.78f, false),
                (-14.6f, 16.5f, 0.85f, true),
                (  8.4f, 15.0f, 0.70f, true),
                ( 11.4f, 12.4f, 0.78f, false),
                ( 14.8f, 16.8f, 0.85f, true),
            };
            for (int i = 0; i < treeSpots.Length; i++)
            {
                var ts = treeSpots[i];
                var tpl = (b == Biome.Ruins ? treePine : (ts.pine ? treePine : treeBroad)) ?? treeBroad;
                SpawnBackdropClone(tpl, propsHost.transform, new Vector3(ts.x, StageHeight(b, ts.x, ts.z) - 0.15f, ts.z), i * 53f + 20f, ts.sc);
            }
        }

        // ---- Narrative Prop Spawners ----

        void SpawnWoodenFence(Transform parent, Biome b, float lx, float lz, float yaw, float scale)
        {
            var tplFence = FindSceneTemplate("15_村庄围栏段");
            Vector3 pos = new Vector3(lx, StageHeight(b, lx, lz) - 0.03f, lz);
            if (tplFence)
            {
                SpawnBackdropClone(tplFence, parent, pos, yaw, scale);
                return;
            }
            SpawnMeshProp("WoodenPalisadeFence", meshFence, matWoodDark, parent, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
        }

        void SpawnStoneArch(Transform parent, Biome b, float lx, float lz, float yaw, float scale)
        {
            var tplArch = FindSceneTemplate("22_风化古拱门");
            Vector3 pos = new Vector3(lx, StageHeight(b, lx, lz) - 0.05f, lz);
            if (tplArch)
            {
                SpawnBackdropClone(tplArch, parent, pos, yaw, scale);
                return;
            }
            SpawnMeshProp("WeatheredStoneArch", meshStoneArch, matStoneRuins, parent, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
        }

        void BuildBannerPole(Transform parent, Biome b, float lx, float lz, float yaw, int paletteIdx, float scale)
        {
            var host = new GameObject("BannerPole_" + paletteIdx);
            host.transform.SetParent(parent, false);
            host.transform.localPosition = new Vector3(lx, StageHeight(b, lx, lz) - 0.06f, lz);
            host.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            host.transform.localScale = Vector3.one * scale;

            int p = Mathf.Clamp(paletteIdx, 0, 2);
            SpawnMeshProp("PoleTimber", meshBannerPole, matWoodDark, host.transform, Vector3.zero, Quaternion.identity, Vector3.one);
            SpawnMeshProp("PennantCloth", meshBannerCloths[p], matBanners[p], host.transform, Vector3.zero, Quaternion.identity, Vector3.one);
        }

        void SpawnSupplyCluster(Transform parent, Biome b, float lx, float lz, float yaw)
        {
            var host = new GameObject("SupplyCluster");
            host.transform.SetParent(parent, false);
            host.transform.localPosition = new Vector3(lx, StageHeight(b, lx, lz) - 0.03f, lz);
            host.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

            var tplCrate  = FindSceneTemplate("14_加固货箱") ?? FindSceneTemplate("Crate");
            var tplBarrel = FindSceneTemplate("13_铁箍木桶") ?? FindSceneTemplate("16_木桶堆");

            // Base large timber crate + angled smaller stacked crate + 2 iron-hooped barrels
            if (tplCrate)
                SpawnBackdropClone(tplCrate, host.transform, new Vector3(-0.32f, 0f, 0.12f), 8f, 0.85f);
            else
                SpawnMeshProp("Crate_A", meshCrate, matWoodPlank, host.transform, new Vector3(-0.32f, 0f, 0.12f), Quaternion.Euler(0f, 8f, 0f), Vector3.one * 0.96f);

            SpawnMeshProp("Crate_B", meshCrate, matWoodPlank, host.transform, new Vector3(0.42f, 0f, 0.25f), Quaternion.Euler(0f, -24f, 0f), new Vector3(0.84f, 0.78f, 0.84f));
            SpawnMeshProp("Crate_Top", meshCrate, matWoodPlank, host.transform, new Vector3(-0.26f, 0.71f, 0.14f), Quaternion.Euler(0f, 34f, 0f), Vector3.one * 0.66f);

            if (tplBarrel)
                SpawnBackdropClone(tplBarrel, host.transform, new Vector3(0.18f, 0f, -0.44f), 40f, 0.85f);
            else
                SpawnMeshProp("Barrel_A", meshBarrel, matWoodPlank, host.transform, new Vector3(0.18f, 0f, -0.44f), Quaternion.Euler(0f, 40f, 0f), Vector3.one * 0.92f);
        }

        void SpawnWoodenCart(Transform parent, Biome b, float lx, float lz, float yaw)
        {
            var tplCart = FindSceneTemplate("12_木制手推车");
            Vector3 pos = new Vector3(lx, StageHeight(b, lx, lz) - 0.03f, lz);
            if (tplCart)
            {
                SpawnBackdropClone(tplCart, parent, pos, yaw, 0.92f);
                return;
            }
            var host = SpawnMeshProp("WoodenCart", meshCart, matWoodPlank, parent, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            SpawnMeshProp("CartCrate", meshCrate, matWoodDark, host.transform, new Vector3(0f, 0.56f, -0.10f), Quaternion.Euler(-10f, 18f, 0f), Vector3.one * 0.62f);
        }

        void SpawnExpeditionTent(Transform parent, Biome b, float lx, float lz, float yaw, float scale)
        {
            var host = new GameObject("ExpeditionTent");
            host.transform.SetParent(parent, false);
            host.transform.localPosition = new Vector3(lx, StageHeight(b, lx, lz) - 0.05f, lz);
            host.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            host.transform.localScale = Vector3.one * scale;

            SpawnMeshProp("TentCanvas", meshTent, matCanvas, host.transform, Vector3.zero, Quaternion.identity, Vector3.one);
            // Ridge & A-frame poles in dark weathered timber
            SpawnMeshProp("RidgeBeam", meshCrate, matWoodDark, host.transform, new Vector3(0f, 2.28f, 0f), Quaternion.identity, new Vector3(0.12f, 0.12f, 4.10f));
        }

        void SpawnWatchtower(Transform parent, Biome b, float lx, float lz, float yaw, float scale)
        {
            Vector3 pos = new Vector3(lx, StageHeight(b, lx, lz) - 0.12f, lz);
            SpawnMeshProp("TimberWatchtower", meshWatchtower, matWoodDark, parent, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
        }

        void BuildBrokenPillar(Transform parent, Biome b, float lx, float lz, float yaw, int variant, float scale, bool withFallenDrum)
        {
            Vector3 pos = new Vector3(lx, StageHeight(b, lx, lz) - 0.05f, lz);
            var pMesh = meshBrokenPillars[Mathf.Clamp(variant, 0, 2)];
            var host = SpawnMeshProp("BrokenPillar_" + variant, pMesh, matStoneRuins, parent, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
            if (withFallenDrum)
            {
                float dx = lx > 0f ? -0.95f : 0.95f;
                SpawnMeshProp("FallenColumnDrum", meshColumnDrum, matStoneRuins, host.transform,
                    new Vector3(dx, 0.24f, -0.45f), Quaternion.Euler(82f, 38f, 14f), Vector3.one * 0.92f);
            }
        }

        void BuildFireBrazier(Transform parent, Biome b, float lx, float lz, bool stonePedestal, bool flipFlame)
        {
            var host = new GameObject(stonePedestal ? "SanctuaryBrazier" : "IronFireBrazier");
            host.transform.SetParent(parent, false);
            host.transform.localPosition = new Vector3(lx, StageHeight(b, lx, lz) - 0.04f, lz);

            float bowlY = stonePedestal ? 1.06f : 0.92f;
            SpawnMeshProp("BrazierStand", stonePedestal ? meshBrazierStone : meshBrazierIron,
                stonePedestal ? matStoneRuins : matIron, host.transform, Vector3.zero, Quaternion.identity, Vector3.one);
            SpawnMeshProp("GlowingCoals", meshBrazierEmbers, matEmber, host.transform,
                new Vector3(0f, bowlY, 0f), Quaternion.identity, Vector3.one, false);

            SpawnWarmLanternLight(host.transform, new Vector3(0f, bowlY + 0.52f, 0f), flipFlame, 1.48f);
        }

        void SpawnWarmLanternLight(Transform parent, Vector3 localPos, bool flipFlame, float flameHeight = 0.85f)
        {
            var lightGo = new GameObject("WarmBrazierLight");
            lightGo.transform.SetParent(parent, false);
            lightGo.transform.localPosition = localPos;
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.72f, 0.36f);
            lt.intensity = 3.5f;
            lt.range = 8.5f;
            lt.shadows = LightShadows.None;

            string fxName = EchoPixelFx.Preload("torch") ? "torch"
                          : (EchoPixelFx.Preload("torch-flame") ? "torch-flame"
                          : (EchoPixelFx.Preload("fire-charge") ? "fire-charge" : null));
            if (fxName != null)
            {
                var flameGo = new GameObject("TorchFlameFx");
                flameGo.transform.SetParent(parent, false);
                flameGo.transform.localPosition = localPos + new Vector3(0f, -0.44f, 0f);
                flameGo.AddComponent<SpriteRenderer>();
                var pfx = EchoPixelFx.Attach(flameGo, fxName, flameHeight, true, flipFlame, 0f, false, 18);
                if (pfx != null) pfx.Occlude(0.45f);
                else Destroy(flameGo);
            }
        }

        // =========================================================================================================
        // LAYER 3 — Multi-Layer Sunlit Sandstone/Slate Mountain Ridges & Horizon Mist (lz = 38m, 68m, 98m)
        // =========================================================================================================
        void PopulateDistantHorizon(Transform root, Biome b)
        {
            var horizonHost = new GameObject("DistantHorizon");
            horizonHost.transform.SetParent(root, false);

            float seed = (int)b * 19.7f + 4.3f;
            bool mesaHeavy = (b != Biome.Farm);

            // Calibrated for camera (y ≈ 3.3m, z = -16m, pitch = 8.8°, vFOV = 22°):
            // Valley floor steps below hilltop arena (-4.1m, -9.4m, -13.6m) so the 4.5..8.5m, 8.0..14.5m, and 12.0..20.0m
            // sculpted ridges layer across the upper third of the frame (75%..96% height) while leaving open golden sky at top!
            var ridge1Mesh = Own(BuildMountainRidgeMesh("DistantRidge_1_" + b, 148f, 16f, 4.5f, 8.5f, seed, mesaHeavy, true));
            SpawnMeshProp("DistantRidge_1", ridge1Mesh, matRidge1, horizonHost.transform,
                new Vector3(0f, -4.1f, 38f), Quaternion.identity, Vector3.one, false);

            var ridge2Mesh = Own(BuildMountainRidgeMesh("DistantRidge_2_" + b, 230f, 24f, 8.0f, 14.5f, seed + 41.2f, true, false));
            SpawnMeshProp("DistantRidge_2", ridge2Mesh, matRidge2, horizonHost.transform,
                new Vector3(0f, -9.4f, 68f), Quaternion.identity, Vector3.one, false);

            var ridge3Mesh = Own(BuildMountainRidgeMesh("DistantRidge_3_" + b, 285f, 28f, 12.0f, 20.0f, seed + 83.9f, mesaHeavy, true));
            SpawnMeshProp("DistantRidge_3", ridge3Mesh, matRidge3, horizonHost.transform,
                new Vector3(12f, -13.6f, 98f), Quaternion.identity, Vector3.one, false);

            // Soft Translucent Sunlit Valley Mist Bands at lz = 22m, 52m, and 82m separating all three mountain planes!
            Color mistTintNear = b == Biome.Ruins
                ? new Color(0.94f, 0.88f, 0.76f, 0.28f)
                : new Color(0.95f, 0.89f, 0.75f, 0.27f);
            Color mistTintMid = new Color(0.94f, 0.89f, 0.79f, 0.26f);
            Color mistTintFar = new Color(0.91f, 0.89f, 0.84f, 0.23f);

            SpawnMistBand(horizonHost.transform, "HorizonMist_Near", new Vector3(0f, 0.75f, 22f), new Vector2(88f,  5.6f), mistTintNear, -11);
            SpawnMistBand(horizonHost.transform, "HorizonMist_Mid",  new Vector3(0f, 1.55f, 52f), new Vector2(156f, 8.0f), mistTintMid,  -13);
            SpawnMistBand(horizonHost.transform, "HorizonMist_Far",  new Vector3(0f, 2.55f, 82f), new Vector2(225f, 10.5f), mistTintFar, -15);
        }

        void SpawnMistBand(Transform parent, string name, Vector3 localPos, Vector2 worldSize, Color tint, int sortOrder)
        {
            if (!sprMist || !matMist) return;
            var g = new GameObject(name);
            g.layer = 8;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.Euler(9f, 0f, 0f);
            float sx = worldSize.x / sprMist.bounds.size.x;
            float sy = worldSize.y / sprMist.bounds.size.y;
            g.transform.localScale = new Vector3(sx, sy, 1f);

            var sr = g.AddComponent<SpriteRenderer>();
            sr.sprite = sprMist;
            sr.sharedMaterial = matMist;
            sr.color = tint;
            sr.sortingOrder = sortOrder;
            sr.shadowCastingMode = ShadowCastingMode.Off;
            sr.receiveShadows = false;
        }

        static Mesh BuildMountainRidgeMesh(string name, float width, float depth, float minH, float maxH, float seed, bool mesaStyle, bool dipCenter)
        {
            const int NX = 161, NZ = 9;
            var verts = new Vector3[NX * NZ];
            var uvs   = new Vector2[NX * NZ];
            var tris  = new int[(NX - 1) * (NZ - 1) * 6];

            for (int ix = 0; ix < NX; ix++)
            {
                float u = ix / (float)(NX - 1);
                float x = (u - 0.5f) * width;

                // Multi-octave craggy ridge + flat-topped OT2 sandstone mesa plateaus sized so 3-4 distinct massifs read in-frame
                float n1 = Mathf.PerlinNoise(x * 0.044f + seed, 3.1f);
                float n2 = Mathf.PerlinNoise(x * 0.112f + seed * 1.7f, 11.4f);
                float n3 = Mathf.PerlinNoise(x * 0.240f + seed * 2.3f, 27.8f);
                float raw = Mathf.Clamp01(n1 * 0.60f + n2 * 0.26f + n3 * 0.16f - 0.02f);

                if (mesaStyle)
                {
                    float steps = 3.4f;
                    float sp = raw * steps;
                    float si = Mathf.Floor(sp);
                    float mesa = (si + SS(0.20f, 0.66f, sp - si)) / steps;
                    float cleft = Mathf.Pow(Mathf.Abs(Mathf.Sin(x * 0.125f + seed)), 8f) * 0.26f;
                    raw = Mathf.Clamp01(Mathf.Lerp(raw, mesa, 0.70f) - cleft);
                }

                // Asymmetric framing: near ridge dips near center so DistantRidge_2's grand mesa plateau towers cleanly behind it!
                float centerShape = dipCenter
                    ? (1f - 0.24f * Mathf.Exp(-(x + 1.5f) * (x + 1.5f) / (15f * 15f)))
                    : (1f + 0.12f * Mathf.Exp(-(x - 5.5f) * (x - 5.5f) / (20f * 20f)));
                float edgeFade = SS(0f, 0.09f, u) * (1f - SS(0.91f, 1f, u));
                float crestH = Mathf.Lerp(minH, maxH, raw) * centerShape * edgeFade;

                for (int iz = 0; iz < NZ; iz++)
                {
                    float vz = iz / (float)(NZ - 1); // 0 = front foot, 0.5 = crest, 1 = back foot
                    float tz = vz * 2f - 1f;
                    float z = tz * depth * 0.5f + (Mathf.PerlinNoise(x * 0.09f + seed, vz * 3.1f) - 0.5f) * (depth * 0.20f);

                    float profile = 1f - Mathf.Abs(tz);
                    profile = Mathf.Pow(Mathf.Clamp01(profile), tz < 0f ? 0.66f : 0.84f);
                    // Sculpted 3D rock spurs & stratified ledges on the sunlit front mountain face
                    float spur = (Mathf.PerlinNoise(x * 0.13f + seed * 0.6f, vz * 4.2f + 5.5f) - 0.46f) * 1.65f * Mathf.Sin(profile * Mathf.PI);
                    float y = Mathf.Lerp(-3.2f, crestH, profile) + spur * edgeFade;

                    int idx = iz * NX + ix;
                    verts[idx] = new Vector3(x, y, z);
                    uvs[idx] = new Vector2(u * 14f, vz * 2f);
                }
            }

            int ti = 0;
            for (int iz = 0; iz < NZ - 1; iz++)
            {
                for (int ix = 0; ix < NX - 1; ix++)
                {
                    int v00 = iz * NX + ix, v10 = v00 + 1, v01 = v00 + NX, v11 = v01 + 1;
                    tris[ti++] = v00; tris[ti++] = v01; tris[ti++] = v10;
                    tris[ti++] = v10; tris[ti++] = v01; tris[ti++] = v11;
                }
            }

            var m = new Mesh { name = name };
            m.vertices = verts;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            m.UploadMeshData(true);
            return m;
        }

        // =========================================================================================================
        // PROCEDURAL PIXEL-ART TEXTURES (FilterMode.Point) & SELF-CONTAINED HD-2D MESH BUILDERS
        // =========================================================================================================
        static Texture2D BuildPixelWoodAtlas()
        {
            const int W = 64, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = "BattleStage_WoodAtlas",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    Color c;
                    float grain = Mathf.PerlinNoise(x * 0.18f + 3.1f, y * 0.65f + 7.4f);
                    if (y >= 32)
                    {
                        // Top half (v in 0.5..1.0): Crisp horizontal oak planks with dark grooves & iron nail heads
                        int py = (y - 32) % 8;
                        int board = (y - 32) / 8;
                        int seamX = (board * 23 + 11) % 32;
                        bool groove = (py == 0) || (x % 32 == seamX);
                        bool nail = (py == 2 || py == 5) && (Mathf.Abs((x % 32) - seamX) == 2);
                        float bVar = ((board * 37) % 11 - 5) * 0.015f;
                        c = new Color(0.58f + grain * 0.14f + bVar, 0.42f + grain * 0.11f + bVar * 0.8f, 0.26f + grain * 0.07f);
                        if (py == 7) c *= 1.08f; // subtle top plank bevel highlight
                        if (groove) c *= 0.44f;
                        else if (nail) c = new Color(0.24f, 0.24f, 0.27f);
                    }
                    else if (x < 32)
                    {
                        // Bottom-left (u in 0..0.5, v in 0..0.5): Vertical dark structural timber beam grain
                        float vGrain = Mathf.PerlinNoise(x * 0.72f + 1.9f, y * 0.16f + 14.2f);
                        c = new Color(0.46f + vGrain * 0.12f, 0.34f + vGrain * 0.09f, 0.22f + vGrain * 0.06f);
                        if (x == 0 || x == 31) c *= 0.58f;
                    }
                    else
                    {
                        // Bottom-right (u in 0.5..1.0, v in 0..0.5): Forged iron band with bright hammered rivets
                        float metal = Mathf.PerlinNoise(x * 0.45f, y * 0.45f) * 0.10f;
                        c = new Color(0.30f + metal, 0.31f + metal, 0.35f + metal);
                        if (y == 2 || y == 29) c *= 0.55f;
                        if ((y == 15 || y == 16) && ((x % 8 == 3) || (x % 8 == 4)))
                            c = new Color(0.58f, 0.59f, 0.63f);
                    }
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildPixelBannerTex(int palette)
        {
            const int W = 32, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = "BattleStage_BannerTex_" + palette,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            Color mainCol, trimCol, darkCol;
            if (palette == 0) // Weathered Crimson & Tarnished Gold
            {
                mainCol = new Color(0.62f, 0.16f, 0.15f);
                trimCol = new Color(0.84f, 0.67f, 0.28f);
                darkCol = new Color(0.28f, 0.08f, 0.09f);
            }
            else if (palette == 1) // Warm Harvest Ochre & Rust
            {
                mainCol = new Color(0.72f, 0.49f, 0.18f);
                trimCol = new Color(0.88f, 0.78f, 0.46f);
                darkCol = new Color(0.36f, 0.17f, 0.10f);
            }
            else // Deep Twilight Indigo & Parchment Silver
            {
                mainCol = new Color(0.20f, 0.27f, 0.48f);
                trimCol = new Color(0.80f, 0.77f, 0.66f);
                darkCol = new Color(0.10f, 0.13f, 0.25f);
            }

            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    bool weave = ((x + y) & 1) == 0;
                    Color c = mainCol * (weave ? 1.04f : 0.94f);

                    // Side border trim & top header bar
                    if (x <= 2 || x >= W - 3 || y >= H - 4) c = darkCol;
                    if (x == 3 || x == W - 4 || y == H - 6 || y == H - 7 || y == 12 || y == 13) c = trimCol;

                    // Crisp pixel-art diamond heraldic emblem in upper-center field
                    int dx = Mathf.Abs(x - W / 2), dy = Mathf.Abs(y - 40);
                    if (dx + dy == 8 || dx + dy == 9 || (dx + dy <= 3)) c = trimCol;
                    else if (dx + dy < 8) c = Color.Lerp(mainCol, darkCol, 0.45f);

                    // Battle-worn grime & sun-faded weathering toward tattered bottom hem
                    float grime = Mathf.PerlinNoise(x * 0.25f + palette * 7f, y * 0.22f + 2.3f);
                    float bottomWear = 1f - 0.42f * (1f - SS(0.0f, 0.32f, v));
                    c *= bottomWear * (0.88f + grime * 0.22f);
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildPixelCanvasTex()
        {
            const int W = 64, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = "BattleStage_TentCanvasTex",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    bool weave = ((x + y) & 1) == 0;
                    float n = Mathf.PerlinNoise(x * 0.15f + 4.2f, y * 0.15f + 8.7f);
                    Color c = new Color(0.78f, 0.71f, 0.56f) * (weave ? 1.03f : 0.96f) * (0.90f + n * 0.18f);
                    if (x % 16 == 0) c *= 0.72f; // stitched canvas panel seam
                    if (y >= 4 && y <= 7) c = new Color(0.64f, 0.26f, 0.18f) * (weave ? 1.04f : 0.95f); // ochre/rust eave stripe
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildMistGradientTex()
        {
            const int W = 128, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = "BattleStage_MistGradient",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1);
                float ay = SS(0.02f, 0.40f, v) * (1f - SS(0.44f, 0.98f, v));
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)(W - 1);
                    float ax = SS(0.0f, 0.18f, u) * (1f - SS(0.82f, 1.0f, u));
                    float wisp = 0.68f + 0.32f * Mathf.PerlinNoise(u * 5.2f + 1.7f, v * 2.6f + 6.3f);
                    float a = Mathf.Clamp01(ax * ay * wisp);
                    px[y * W + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        // ---- Compact Procedural Mesh Helper ----
        sealed class ProcMesh
        {
            readonly List<Vector3> verts = new(256);
            readonly List<Vector2> uvs = new(256);
            readonly List<int> tris = new(512);

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Rect uvRect, bool twoSided = false)
            {
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                uvs.Add(new Vector2(uvRect.xMin, uvRect.yMin));
                uvs.Add(new Vector2(uvRect.xMin, uvRect.yMax));
                uvs.Add(new Vector2(uvRect.xMax, uvRect.yMax));
                uvs.Add(new Vector2(uvRect.xMax, uvRect.yMin));
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
                tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);

                if (twoSided)
                {
                    int j0 = verts.Count;
                    verts.Add(a); verts.Add(d); verts.Add(c); verts.Add(b);
                    uvs.Add(new Vector2(uvRect.xMin, uvRect.yMin));
                    uvs.Add(new Vector2(uvRect.xMax, uvRect.yMin));
                    uvs.Add(new Vector2(uvRect.xMax, uvRect.yMax));
                    uvs.Add(new Vector2(uvRect.xMin, uvRect.yMax));
                    tris.Add(j0); tris.Add(j0 + 1); tris.Add(j0 + 2);
                    tris.Add(j0); tris.Add(j0 + 2); tris.Add(j0 + 3);
                }
            }

            public void Box(Vector3 center, Vector3 size, Quaternion rot, Rect uvRect)
            {
                Vector3 hx = rot * new Vector3(size.x * 0.5f, 0f, 0f);
                Vector3 hy = rot * new Vector3(0f, size.y * 0.5f, 0f);
                Vector3 hz = rot * new Vector3(0f, 0f, size.z * 0.5f);

                Vector3 p000 = center - hx - hy - hz, p100 = center + hx - hy - hz;
                Vector3 p010 = center - hx + hy - hz, p110 = center + hx + hy - hz;
                Vector3 p001 = center - hx - hy + hz, p101 = center + hx - hy + hz;
                Vector3 p011 = center - hx + hy + hz, p111 = center + hx + hy + hz;

                Quad(p000, p010, p110, p100, uvRect); // -Z front
                Quad(p101, p111, p011, p001, uvRect); // +Z back
                Quad(p001, p011, p010, p000, uvRect); // -X left
                Quad(p100, p110, p111, p101, uvRect); // +X right
                Quad(p010, p011, p111, p110, uvRect); // +Y top
                Quad(p001, p000, p100, p101, uvRect); // -Y bottom
            }

            public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector2 uva, Vector2 uvb, Vector2 uvc)
            {
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                uvs.Add(uva); uvs.Add(uvb); uvs.Add(uvc);
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
            }

            public void TubeRing(Vector3 c0, Vector3 c1, float r0, float r1, int sides, Rect uvRect, bool capTop = false)
            {
                Vector3 axis = (c1 - c0).normalized;
                Vector3 refUp = Mathf.Abs(axis.y) < 0.92f ? Vector3.up : Vector3.forward;
                Vector3 right = Vector3.Cross(axis, refUp).normalized;
                Vector3 fwd = Vector3.Cross(right, axis).normalized;

                for (int i = 0; i < sides; i++)
                {
                    float a0 = (i / (float)sides) * Mathf.PI * 2f;
                    float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f;
                    Vector3 d0 = right * Mathf.Cos(a0) + fwd * Mathf.Sin(a0);
                    Vector3 d1 = right * Mathf.Cos(a1) + fwd * Mathf.Sin(a1);
                    float u0 = Mathf.Lerp(uvRect.xMin, uvRect.xMax, i / (float)sides);
                    float u1 = Mathf.Lerp(uvRect.xMin, uvRect.xMax, (i + 1) / (float)sides);
                    Quad(c0 + d0 * r0, c1 + d0 * r1, c1 + d1 * r1, c0 + d1 * r0,
                         new Rect(u0, uvRect.yMin, u1 - u0, uvRect.height));
                }
                if (capTop && r1 > 0.002f)
                {
                    int ic = verts.Count;
                    verts.Add(c1);
                    uvs.Add(uvRect.center);
                    for (int i = 0; i <= sides; i++)
                    {
                        float a = (i / (float)sides) * Mathf.PI * 2f;
                        Vector3 d = right * Mathf.Cos(a) + fwd * Mathf.Sin(a);
                        verts.Add(c1 + d * r1);
                        uvs.Add(uvRect.center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (uvRect.width * 0.4f));
                    }
                    for (int i = 0; i < sides; i++)
                    {
                        tris.Add(ic);
                        tris.Add(ic + 1 + i + 1);
                        tris.Add(ic + 1 + i);
                    }
                }
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(verts);
                m.SetUVs(0, uvs);
                m.SetTriangles(tris, 0);
                m.RecalculateNormals();
                m.RecalculateTangents();
                m.RecalculateBounds();
                m.UploadMeshData(true);
                return m;
            }
        }

        static readonly Rect UvPlank = new Rect(0.02f, 0.52f, 0.96f, 0.46f);
        static readonly Rect UvBeam  = new Rect(0.03f, 0.03f, 0.44f, 0.44f);
        static readonly Rect UvIron  = new Rect(0.53f, 0.03f, 0.44f, 0.44f);
        static readonly Rect UvFull  = new Rect(0f, 0f, 1f, 1f);

        static Mesh BuildBannerPoleTimberMesh()
        {
            var pm = new ProcMesh();
            // 3.85m slightly leaning dark timber pole + iron spear finial + horizontal crossbar & lashing block
            Vector3 foot = new Vector3(0f, -0.15f, 0f);
            Vector3 mid  = new Vector3(0.05f, 1.95f, -0.02f);
            Vector3 top  = new Vector3(0.11f, 3.82f, -0.04f);
            pm.TubeRing(foot, mid, 0.058f, 0.048f, 8, UvBeam);
            pm.TubeRing(mid,  top, 0.048f, 0.036f, 8, UvBeam, true);
            // Spear finial
            pm.TubeRing(top, top + new Vector3(0.01f, 0.28f, 0f), 0.062f, 0.006f, 4, UvIron, true);
            // Horizontal crossbar at y = 3.52m + rope lashing collar + end caps
            Vector3 cbCenter = new Vector3(0.10f, 3.52f, -0.09f);
            pm.Box(cbCenter, new Vector3(1.12f, 0.065f, 0.065f), Quaternion.Euler(0f, 0f, -1.5f), UvBeam);
            pm.Box(cbCenter + new Vector3(0f, 0f, 0.04f), new Vector3(0.15f, 0.14f, 0.14f), Quaternion.identity, UvIron);
            pm.Box(cbCenter + new Vector3(-0.56f, 0f, 0f), new Vector3(0.05f, 0.10f, 0.10f), Quaternion.identity, UvIron);
            pm.Box(cbCenter + new Vector3( 0.56f, 0f, 0f), new Vector3(0.05f, 0.10f, 0.10f), Quaternion.identity, UvIron);
            return pm.Build("BattleStage_BannerPole");
        }

        static Mesh BuildBannerClothMesh(int variant)
        {
            var pm = new ProcMesh();
            const int NX = 9, NY = 13;
            var grid = new Vector3[NX, NY];
            float phase = variant * 1.4f;

            for (int ix = 0; ix < NX; ix++)
            {
                float u = ix / (float)(NX - 1); // 0 .. 1 across 0.90m cloth width
                float xBase = 0.10f + (u - 0.5f) * 0.90f;

                // Asymmetric tattered swallowtail & battle-torn V-notches along bottom hem!
                float swallow = Mathf.Max(0f, 1f - Mathf.Abs(u - 0.36f) * 4.2f) * 0.44f
                              + Mathf.Max(0f, 1f - Mathf.Abs(u - 0.78f) * 5.8f) * 0.28f;
                float fray = (Mathf.PerlinNoise(u * 6.5f + phase, 2.3f) - 0.5f) * 0.14f;
                float totalLen = 2.38f - swallow + fray;

                for (int iy = 0; iy < NY; iy++)
                {
                    float v = iy / (float)(NY - 1); // 0 = top crossbar, 1 = tattered hem
                    float y = 3.50f - v * totalLen;
                    float swayX = 0.11f * v * v + 0.03f * Mathf.Sin(v * 4.2f + u * 2.1f + phase);
                    float billowZ = -0.09f - 0.14f * Mathf.Sin(v * Mathf.PI * 1.25f)
                                  + 0.05f * Mathf.Sin(u * Mathf.PI * 2.0f + v * 2.6f + phase);
                    grid[ix, iy] = new Vector3(xBase + swayX, y, billowZ);
                }
            }

            for (int iy = 0; iy < NY - 1; iy++)
            {
                float v0 = 1f - iy / (float)(NY - 1);
                float v1 = 1f - (iy + 1) / (float)(NY - 1);
                for (int ix = 0; ix < NX - 1; ix++)
                {
                    float u0 = ix / (float)(NX - 1);
                    float u1 = (ix + 1) / (float)(NX - 1);
                    var r = new Rect(u0, v1, u1 - u0, v0 - v1);
                    pm.Quad(grid[ix, iy + 1], grid[ix, iy], grid[ix + 1, iy], grid[ix + 1, iy + 1], r, true);
                }
            }
            return pm.Build("BattleStage_BannerCloth_" + variant);
        }

        static Mesh BuildCrateMesh()
        {
            var pm = new ProcMesh();
            const float W = 0.76f, H = 0.72f, D = 0.76f, B = 0.065f;
            // Recessed plank core
            pm.Box(new Vector3(0f, H * 0.5f, 0f), new Vector3(W - 0.05f, H - 0.04f, D - 0.05f), Quaternion.identity, UvPlank);
            // 4 vertical corner posts
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    pm.Box(new Vector3(sx * (W * 0.5f - B * 0.4f), H * 0.5f, sz * (D * 0.5f - B * 0.4f)),
                        new Vector3(B, H, B), Quaternion.identity, UvBeam);
            // Top & bottom perimeter frame rails + diagonal cross-battens
            foreach (float y in new[] { B * 0.5f, H - B * 0.5f })
            {
                pm.Box(new Vector3(0f, y, -D * 0.5f + B * 0.35f), new Vector3(W, B, B * 0.8f), Quaternion.identity, UvBeam);
                pm.Box(new Vector3(0f, y,  D * 0.5f - B * 0.35f), new Vector3(W, B, B * 0.8f), Quaternion.identity, UvBeam);
                pm.Box(new Vector3(-W * 0.5f + B * 0.35f, y, 0f), new Vector3(B * 0.8f, B, D), Quaternion.identity, UvBeam);
                pm.Box(new Vector3( W * 0.5f - B * 0.35f, y, 0f), new Vector3(B * 0.8f, B, D), Quaternion.identity, UvBeam);
            }
            pm.Box(new Vector3(0f, H * 0.5f, -D * 0.5f + 0.02f), new Vector3(W * 1.12f, B * 0.85f, 0.04f), Quaternion.Euler(0f, 0f, 42f), UvBeam);
            pm.Box(new Vector3(0f, H * 0.5f,  D * 0.5f - 0.02f), new Vector3(W * 1.12f, B * 0.85f, 0.04f), Quaternion.Euler(0f, 0f, -42f), UvBeam);
            return pm.Build("BattleStage_TimberCrate");
        }

        static Mesh BuildBarrelMesh()
        {
            var pm = new ProcMesh();
            const int S = 10;
            // Bulged oak stave body
            pm.TubeRing(new Vector3(0f, 0.00f, 0f), new Vector3(0f, 0.24f, 0f), 0.28f, 0.34f, S, UvBeam);
            pm.TubeRing(new Vector3(0f, 0.24f, 0f), new Vector3(0f, 0.62f, 0f), 0.34f, 0.34f, S, UvBeam);
            pm.TubeRing(new Vector3(0f, 0.62f, 0f), new Vector3(0f, 0.86f, 0f), 0.34f, 0.28f, S, UvPlank, true);
            // Raised forged iron hoops
            pm.TubeRing(new Vector3(0f, 0.16f, 0f), new Vector3(0f, 0.23f, 0f), 0.332f, 0.348f, S, UvIron);
            pm.TubeRing(new Vector3(0f, 0.63f, 0f), new Vector3(0f, 0.70f, 0f), 0.348f, 0.332f, S, UvIron);
            return pm.Build("BattleStage_IronBarrel");
        }

        static Mesh BuildWoodenCartMesh()
        {
            var pm = new ProcMesh();
            Quaternion tilt = Quaternion.Euler(11f, 0f, 0f);
            Vector3 pivot = new Vector3(0f, 0.44f, 0f);
            // Slatted cargo bed & side rails
            pm.Box(pivot, new Vector3(1.04f, 0.08f, 1.48f), tilt, UvPlank);
            pm.Box(pivot + tilt * new Vector3(-0.48f, 0.20f, 0f), new Vector3(0.06f, 0.34f, 1.46f), tilt, UvPlank);
            pm.Box(pivot + tilt * new Vector3( 0.48f, 0.20f, 0f), new Vector3(0.06f, 0.34f, 1.46f), tilt, UvPlank);
            pm.Box(pivot + tilt * new Vector3(0f, 0.20f, -0.70f), new Vector3(1.02f, 0.34f, 0.06f), tilt, UvPlank);
            // Pull shafts resting forward (+Z)
            pm.Box(pivot + tilt * new Vector3(-0.40f, -0.02f, 1.25f), new Vector3(0.065f, 0.065f, 1.25f), tilt, UvBeam);
            pm.Box(pivot + tilt * new Vector3( 0.40f, -0.02f, 1.25f), new Vector3(0.065f, 0.065f, 1.25f), tilt, UvBeam);
            pm.Box(pivot + tilt * new Vector3(0f, -0.02f, 1.84f), new Vector3(0.88f, 0.06f, 0.06f), tilt, UvBeam);
            // Axle + two 12-sided spoked wooden wheels with iron rims
            pm.Box(new Vector3(0f, 0.42f, -0.05f), new Vector3(1.28f, 0.07f, 0.07f), Quaternion.identity, UvIron);
            foreach (float sx in new[] { -0.60f, 0.60f })
            {
                Vector3 wc = new Vector3(sx, 0.43f, -0.05f);
                for (int i = 0; i < 12; i++)
                {
                    float a0 = i * Mathf.PI / 6f, a1 = (i + 1) * Mathf.PI / 6f, am = (a0 + a1) * 0.5f;
                    Vector3 segMid = wc + new Vector3(0f, Mathf.Sin(am), Mathf.Cos(am)) * 0.40f;
                    pm.Box(segMid, new Vector3(0.07f, 0.07f, 0.22f), Quaternion.Euler(-am * Mathf.Rad2Deg, 0f, 0f), UvIron);
                }
                for (int s = 0; s < 4; s++)
                    pm.Box(wc, new Vector3(0.045f, 0.78f, 0.045f), Quaternion.Euler(s * 45f, 0f, 0f), UvBeam);
                pm.Box(wc, new Vector3(0.14f, 0.14f, 0.14f), Quaternion.identity, UvIron);
            }
            return pm.Build("BattleStage_WoodenCart");
        }

        static Mesh BuildExpeditionTentMesh()
        {
            var pm = new ProcMesh();
            const float halfW = 1.45f, halfD = 1.75f, eaveY = 0.62f, ridgeY = 2.28f;
            const int NU = 6, NV = 7;

            // Catenary-sagged left & right canvas roof slopes
            foreach (float side in new[] { -1f, 1f })
            {
                var g = new Vector3[NU, NV];
                for (int iz = 0; iz < NV; iz++)
                {
                    float vz = iz / (float)(NV - 1);
                    float z = Mathf.Lerp(-halfD, halfD, vz);
                    for (int ix = 0; ix < NU; ix++)
                    {
                        float u = ix / (float)(NU - 1); // 0 = ridge, 1 = eave
                        float x = side * u * halfW;
                        float sag = Mathf.Sin(u * Mathf.PI) * 0.14f + Mathf.Sin(vz * Mathf.PI) * 0.04f;
                        float y = Mathf.Lerp(ridgeY, eaveY, u) - sag;
                        g[ix, iz] = new Vector3(x, y, z);
                    }
                }
                for (int iz = 0; iz < NV - 1; iz++)
                {
                    for (int ix = 0; ix < NU - 1; ix++)
                    {
                        var r = new Rect(iz / (float)(NV - 1) * 2f, 1f - (ix + 1) / (float)(NU - 1), 2f / (NV - 1), 1f / (NU - 1));
                        if (side > 0f) pm.Quad(g[ix + 1, iz], g[ix, iz], g[ix, iz + 1], g[ix + 1, iz + 1], r, true);
                        else pm.Quad(g[ix, iz], g[ix + 1, iz], g[ix + 1, iz + 1], g[ix, iz + 1], r, true);
                    }
                }
                // Low side wall skirt
                pm.Quad(new Vector3(side * halfW, 0f, -halfD), new Vector3(side * halfW, eaveY, -halfD),
                        new Vector3(side * halfW, eaveY,  halfD), new Vector3(side * halfW, 0f,  halfD), new Rect(0f, 0f, 2f, 0.35f), true);
            }
            // Closed rear gable + parted front entrance flaps
            Vector3 rTop = new Vector3(0f, ridgeY, -halfD);
            pm.Quad(new Vector3(-halfW, 0f, -halfD), new Vector3(-halfW, eaveY, -halfD), rTop, new Vector3(0f, 0f, -halfD), UvFull, true);
            pm.Quad(new Vector3(0f, 0f, -halfD), rTop, new Vector3(halfW, eaveY, -halfD), new Vector3(halfW, 0f, -halfD), UvFull, true);

            Vector3 fTop = new Vector3(0f, ridgeY, halfD);
            pm.Quad(new Vector3(-halfW, 0f, halfD), new Vector3(-halfW, eaveY, halfD), fTop, new Vector3(-0.48f, 0f, halfD + 0.16f), UvFull, true);
            pm.Quad(new Vector3(0.48f, 0f, halfD + 0.16f), fTop, new Vector3(halfW, eaveY, halfD), new Vector3(halfW, 0f, halfD), UvFull, true);

            // Front & rear A-frame timber poles crossing at ridge into horn finials
            foreach (float z in new[] { -halfD - 0.06f, halfD + 0.06f })
            {
                pm.TubeRing(new Vector3(-1.15f, -0.05f, z), new Vector3( 0.16f, ridgeY + 0.32f, z), 0.048f, 0.036f, 6, UvBeam);
                pm.TubeRing(new Vector3( 1.15f, -0.05f, z), new Vector3(-0.16f, ridgeY + 0.32f, z), 0.048f, 0.036f, 6, UvBeam);
            }
            return pm.Build("BattleStage_ExpeditionTent");
        }

        static Mesh BuildWatchtowerMesh()
        {
            var pm = new ProcMesh();
            // 4 battered corner legs (base 2.1m tapering to 1.65m at deck y = 3.55m)
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    pm.TubeRing(new Vector3(sx * 1.05f, -0.2f, sz * 1.05f), new Vector3(sx * 0.82f, 3.55f, sz * 0.82f), 0.085f, 0.07f, 6, UvBeam);

            // Two tiers of X-bracing struts
            foreach (float yMid in new[] { 1.1f, 2.55f })
            {
                float w = Mathf.Lerp(1.0f, 0.84f, yMid / 3.55f);
                foreach (float sz in new[] { -w, w })
                {
                    pm.Box(new Vector3(0f, yMid, sz), new Vector3(w * 2.35f, 0.07f, 0.07f), Quaternion.Euler(0f, 0f, 36f), UvBeam);
                    pm.Box(new Vector3(0f, yMid, sz), new Vector3(w * 2.35f, 0.07f, 0.07f), Quaternion.Euler(0f, 0f, -36f), UvBeam);
                }
            }

            // Lookout platform deck + guard rails + 4 upper roof posts + pitched pyramid roof
            pm.Box(new Vector3(0f, 3.60f, 0f), new Vector3(2.05f, 0.14f, 2.05f), Quaternion.identity, UvPlank);
            foreach (float s in new[] { -0.92f, 0.92f })
            {
                pm.Box(new Vector3(0f, 4.22f, s), new Vector3(1.92f, 0.07f, 0.07f), Quaternion.identity, UvBeam);
                pm.Box(new Vector3(s, 4.22f, 0f), new Vector3(0.07f, 0.07f, 1.92f), Quaternion.identity, UvBeam);
            }
            foreach (float sx in new[] { -0.82f, 0.82f })
                foreach (float sz in new[] { -0.82f, 0.82f })
                    pm.TubeRing(new Vector3(sx, 3.65f, sz), new Vector3(sx, 4.95f, sz), 0.06f, 0.055f, 6, UvBeam);

            pm.TubeRing(new Vector3(0f, 4.90f, 0f), new Vector3(0f, 5.75f, 0f), 1.55f, 0.04f, 4, UvPlank, true);
            return pm.Build("BattleStage_TimberWatchtower");
        }

        static Mesh BuildBrokenFlutedPillarMesh(int variant)
        {
            var pm = new ProcMesh();
            // Two-step molded temple plinth
            pm.Box(new Vector3(0f, 0.06f, 0f), new Vector3(1.06f, 0.28f, 1.06f), Quaternion.identity, UvFull);
            pm.Box(new Vector3(0f, 0.28f, 0f), new Vector3(0.86f, 0.18f, 0.86f), Quaternion.identity, UvFull);
            pm.TubeRing(new Vector3(0f, 0.36f, 0f), new Vector3(0f, 0.48f, 0f), 0.42f, 0.37f, 12, UvFull);

            // Fluted 24-vertex column shaft sheared by an oblique jagged fracture plane at the top
            float baseH = variant == 0 ? 1.65f : (variant == 1 ? 2.38f : 3.05f);
            const int N = 24;
            var bot = new Vector3[N];
            var top = new Vector3[N];
            for (int i = 0; i < N; i++)
            {
                float a = (i / (float)N) * Mathf.PI * 2f;
                float flute = ((i & 1) == 0) ? 1.0f : 0.91f;
                float r0 = 0.36f * flute, r1 = 0.33f * flute;
                bot[i] = new Vector3(Mathf.Cos(a) * r0, 0.46f, Mathf.Sin(a) * r0);
                float jag = 0.26f * Mathf.Cos(a + variant * 1.8f) + (Mathf.PerlinNoise(i * 0.55f + variant * 5f, 3.3f) - 0.5f) * 0.24f;
                top[i] = new Vector3(Mathf.Cos(a) * r1, baseH + jag, Mathf.Sin(a) * r1);
            }
            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) % N;
                pm.Quad(bot[i], top[i], top[j], bot[j], new Rect(i / (float)N * 2f, 0f, 2f / N, 1.5f));
            }
            // Fractured core cap
            Vector3 cTop = Vector3.zero;
            for (int i = 0; i < N; i++) cTop += top[i];
            cTop = cTop / N + new Vector3(0f, -0.05f, 0f);
            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) % N;
                pm.Tri(cTop, top[j], top[i], new Vector2(0.5f, 0.5f), new Vector2(0.75f, 0.5f), new Vector2(0.5f, 0.75f));
            }
            return pm.Build("BattleStage_BrokenPillar_" + variant);
        }

        static Mesh BuildFallenColumnDrumMesh()
        {
            var pm = new ProcMesh();
            pm.TubeRing(new Vector3(0f, -0.42f, 0f), new Vector3(0f, 0.42f, 0f), 0.33f, 0.32f, 12, UvFull, true);
            pm.TubeRing(new Vector3(0f, 0.42f, 0f), new Vector3(0f, -0.42f, 0f), 0.32f, 0.33f, 12, UvFull, true);
            return pm.Build("BattleStage_FallenDrum");
        }

        static Mesh BuildBrazierStandMesh(bool stonePedestal)
        {
            var pm = new ProcMesh();
            if (stonePedestal)
            {
                pm.Box(new Vector3(0f, 0.12f, 0f), new Vector3(0.84f, 0.28f, 0.84f), Quaternion.identity, UvFull);
                pm.TubeRing(new Vector3(0f, 0.24f, 0f), new Vector3(0f, 0.78f, 0f), 0.30f, 0.25f, 8, UvFull);
                pm.TubeRing(new Vector3(0f, 0.78f, 0f), new Vector3(0f, 1.12f, 0f), 0.26f, 0.54f, 8, UvFull, true);
            }
            else
            {
                // Forged tripod iron legs + lower support ring + wide flared fire-bowl
                for (int i = 0; i < 3; i++)
                {
                    float a = i * Mathf.PI * 2f / 3f + 0.4f;
                    Vector3 foot = new Vector3(Mathf.Cos(a) * 0.44f, -0.04f, Mathf.Sin(a) * 0.44f);
                    Vector3 neck = new Vector3(Mathf.Cos(a) * 0.20f,  0.68f, Mathf.Sin(a) * 0.20f);
                    pm.TubeRing(foot, neck, 0.038f, 0.032f, 5, UvIron);
                }
                pm.TubeRing(new Vector3(0f, 0.32f, 0f), new Vector3(0f, 0.38f, 0f), 0.33f, 0.33f, 8, UvIron);
                pm.TubeRing(new Vector3(0f, 0.64f, 0f), new Vector3(0f, 0.98f, 0f), 0.22f, 0.52f, 8, UvIron, true);
            }
            return pm.Build(stonePedestal ? "BattleStage_StoneBrazier" : "BattleStage_IronBrazier");
        }

        static Mesh BuildEmberMoundMesh()
        {
            var pm = new ProcMesh();
            pm.TubeRing(new Vector3(0f, -0.02f, 0f), new Vector3(0f, 0.14f, 0f), 0.40f, 0.14f, 8, UvFull, true);
            return pm.Build("BattleStage_EmberMound");
        }

        static Texture2D BuildHazySandstoneTex()
        {
            const int W = 128, H = 128;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true)
            {
                name = "BattleStage_HazySandstoneTex",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H;
                // Soft horizontal sedimentary strata bands (periodic in v so triplanar Y-tiling is 100% seamless)
                float strata = 0.5f + 0.5f * Mathf.Sin(v * Mathf.PI * 10f + Mathf.Sin(v * Mathf.PI * 4f) * 0.7f);
                float fineBand = 0.5f + 0.5f * Mathf.Sin(v * Mathf.PI * 26f);
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W;
                    // Tileable periodic noise via circular harmonic blend
                    float nx = Mathf.Cos(u * Mathf.PI * 2f), ny = Mathf.Sin(u * Mathf.PI * 2f);
                    float vz = Mathf.Cos(v * Mathf.PI * 2f), vw = Mathf.Sin(v * Mathf.PI * 2f);
                    float grain = Mathf.PerlinNoise(nx * 1.4f + 4.2f, vz * 1.4f + 7.1f) * 0.6f
                                + Mathf.PerlinNoise(ny * 2.8f + 9.5f, vw * 2.8f + 2.3f) * 0.4f;
                    float val = Mathf.Clamp(0.80f + strata * 0.10f + fineBand * 0.04f + (grain - 0.5f) * 0.10f, 0.76f, 0.97f);
                    Color warm = new Color(val * 1.02f, val * 0.99f, val * 0.94f, 1f);
                    px[y * W + x] = warm;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        static Mesh BuildWoodenFenceMesh()
        {
            var pm = new ProcMesh();
            // 3 weathered vertical timber posts + 2 horizontal split-rail beams + iron binding collars
            float[] postX = { -1.04f, 0f, 1.04f };
            for (int i = 0; i < postX.Length; i++)
            {
                float px = postX[i];
                float h = (i == 1) ? 1.02f : 1.08f;
                float lean = (i == 0) ? -2.2f : (i == 2 ? 1.8f : 0.6f);
                pm.Box(new Vector3(px, h * 0.5f - 0.05f, 0f), new Vector3(0.13f, h, 0.13f), Quaternion.Euler(0f, 0f, lean), UvBeam);
                pm.Box(new Vector3(px, h - 0.08f, 0f), new Vector3(0.15f, 0.06f, 0.15f), Quaternion.identity, UvIron);
            }
            pm.Box(new Vector3(0f, 0.78f, -0.04f), new Vector3(2.26f, 0.11f, 0.06f), Quaternion.Euler(0f, 0f, -0.8f), UvPlank);
            pm.Box(new Vector3(0f, 0.40f, -0.04f), new Vector3(2.26f, 0.11f, 0.06f), Quaternion.Euler(0f, 0f,  0.6f), UvPlank);
            pm.Box(new Vector3(-0.52f, 0.58f, 0.03f), new Vector3(1.08f, 0.08f, 0.05f), Quaternion.Euler(0f, 0f, 20f), UvBeam);
            return pm.Build("BattleStage_WoodenFence");
        }

        static Mesh BuildWeatheredStoneArchMesh()
        {
            var pm = new ProcMesh();
            // Twin stepped stone piers + segmented weathered semicircular arch voussoirs
            foreach (float sx in new[] { -1f, 1f })
            {
                float px = sx * 1.18f;
                pm.Box(new Vector3(px, 0.16f, 0f), new Vector3(0.84f, 0.34f, 0.84f), Quaternion.identity, UvFull);
                pm.Box(new Vector3(px, 1.18f, 0f), new Vector3(0.64f, 1.74f, 0.64f), Quaternion.identity, UvFull);
                pm.Box(new Vector3(px, 2.12f, 0f), new Vector3(0.76f, 0.20f, 0.76f), Quaternion.identity, UvFull);
            }
            const int SEG = 9;
            for (int i = 0; i < SEG; i++)
            {
                // Leave a weathered notch near upper-right haunch while preserving classic arch silhouette
                float a0 = Mathf.PI * (i / (float)SEG);
                float a1 = Mathf.PI * ((i + 1) / (float)SEG);
                float am = (a0 + a1) * 0.5f;
                float rMid = 1.18f;
                Vector3 c = new Vector3(-Mathf.Cos(am) * rMid, 2.16f + Mathf.Sin(am) * rMid, 0f);
                float rotZ = (am - Mathf.PI * 0.5f) * Mathf.Rad2Deg;
                float hBlock = (i == 4) ? 0.54f : 0.44f; // keystone slightly taller
                pm.Box(c, new Vector3(0.46f, hBlock, 0.58f), Quaternion.Euler(0f, 0f, rotZ), UvFull);
            }
            return pm.Build("BattleStage_WeatheredStoneArch");
        }
    }
}
