using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>
    /// Builds the complete 3D HD-2D combat VFX suite under Assets/Echo/Vfx/ and Assets/Resources/Vfx/:
    /// procedural seamless noise/shape textures, custom URP HLSL materials (3-stop erosion, slash crescent,
    /// subtle refraction), multi-layered ParticleSystem + Mesh prefabs, and all 16 elemental/combat presets.
    /// </summary>
    public static class EchoVfxStudioBuilder
    {
        public const string MatDir = "Assets/Echo/Vfx/Materials";
        public const string PrefabDir = "Assets/Resources/Vfx/3D";
        public const string PresetDir = "Assets/Resources/Vfx/Presets";

        struct ErosionMatSpec
        {
            public string path;
            public Shader shader;
            public Texture2D noiseTex;
            public Texture2D shapeTex;
            public Color core;
            public Color mid;
            public Color rim;
            public Vector4 scroll;
            public Vector4 noiseScale;
            public Vector4 rampStops;
            public float maskMode;
        }

        [MenuItem("Echo/Assets/VFX/Build 3D HD-2D VFX Foundation")]
        public static void BuildAll()
        {
            EchoVfxTextureAndMeshGen.EnsureDir(MatDir);
            EchoVfxTextureAndMeshGen.EnsureDir(PrefabDir);
            EchoVfxTextureAndMeshGen.EnsureDir(PresetDir);

            EchoVfxTextureAndMeshGen.EnsureAll(
                out _,
                out var runeCircle,
                out _,
                out _,
                out var slashArcMesh,
                out var lightPillarMesh,
                out var octaCrystalMesh,
                out var shockRingMesh);

            EchoVfxTextureAndMeshGen.EnsureExtendedMeshes(
                out _,
                out _,
                out var vortexConeMesh,
                out var windBladeArcMesh,
                out var healRingMesh);

            EchoVfxTextureAndMeshGen.EnsureOverhaulTextures(
                out var vfxNoise,
                out var impactStar,
                out var rippleRing);

            EchoVfxTextureAndMeshGen.EnsureElementChargeTextures(
                out var waterDrop,
                out var windLeaf);

            var erosionShader = Shader.Find("Echo/Vfx/Erosion");
            var erosionAddShader = Shader.Find("Echo/Vfx/ErosionAdd");
            var slashShader = Shader.Find("Echo/Vfx/SlashArc");
            var distortShader = Shader.Find("Echo/Vfx/ShockDistort");

            if (!erosionShader || !erosionAddShader || !slashShader || !distortShader)
            {
                Debug.LogError($"[EchoVfxStudioBuilder] Missing custom HLSL shader(s): Erosion={erosionShader}, ErosionAdd={erosionAddShader}, SlashArc={slashShader}, ShockDistort={distortShader}");
                return;
            }

            // Shared subtle refraction ring (uses _RefractStrength so EchoVfxRig never corrupts it)
            var matDistort = UpsertDistortMat($"{MatDir}/M_Vfx_ShockDistort.mat", distortShader, vfxNoise, new Color(0.85f, 0.94f, 1.0f, 0.24f), 0.36f);

            // Fire palette: blinding yellow-white core -> vivid orange -> rich dark crimson rim (no charcoal outline)
            var matFireBody = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_FireBody.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.85f, 1.48f, 0.45f, 1f),
                mid = new Color(1.12f, 0.30f, 0.02f, 1f),
                rim = new Color(0.48f, 0.05f, 0.01f, 1f),
                scroll = new Vector4(0.16f, -1.65f, 0.55f, -0.90f),
                noiseScale = new Vector4(2.20f, 2.20f, 0.28f, 0.16f),
                rampStops = new Vector4(0.20f, 0.64f, 1.28f, 0.20f),
                maskMode = 0f
            });
            var matFireCoreAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_FireCoreAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(2.15f, 1.85f, 0.85f, 1f),
                mid = new Color(1.35f, 0.58f, 0.05f, 1f),
                rim = new Color(0.55f, 0.08f, 0.01f, 1f),
                scroll = new Vector4(-0.22f, -1.75f, 0.60f, -0.95f),
                noiseScale = new Vector4(2.00f, 2.00f, 0.26f, 0.15f),
                rampStops = new Vector4(0.24f, 0.60f, 1.32f, 0.20f),
                maskMode = 0f
            });
            var matFireTrail = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_FireTrail.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.85f, 1.42f, 0.42f, 1f),
                mid = new Color(1.15f, 0.26f, 0.02f, 1f),
                rim = new Color(0.14f, 0.02f, 0.01f, 1f),
                scroll = new Vector4(-2.8f, 0.0f, -1.4f, 0.35f),
                noiseScale = new Vector4(2.2f, 1.2f, 0.18f, 0.11f),
                rampStops = new Vector4(0.34f, 0.68f, 1.35f, 0.22f),
                maskMode = 1f
            });
            var matFireRingAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_FireRingAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = rippleRing,
                core = new Color(2.1f, 1.75f, 0.72f, 1f),
                mid = new Color(1.25f, 0.44f, 0.04f, 1f),
                rim = new Color(0.42f, 0.06f, 0.01f, 1f),
                scroll = new Vector4(0.35f, -0.35f, 0.25f, 0.25f),
                noiseScale = new Vector4(1.8f, 1.8f, 0.10f, 0.08f),
                rampStops = new Vector4(0.30f, 0.65f, 1.35f, 0.22f),
                maskMode = 3f
            });

            // Water palette: crisp white seafoam crest -> vibrant turquoise-azure -> rich sapphire rim
            var matWaterSplash = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WaterSplash.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.48f, 1.58f, 1.68f, 1f),
                mid = new Color(0.05f, 0.58f, 0.94f, 1f),
                rim = new Color(0.03f, 0.24f, 0.64f, 1f),
                scroll = new Vector4(0.14f, 1.35f, -0.48f, 0.65f),
                noiseScale = new Vector4(2.10f, 2.10f, 0.28f, 0.14f),
                rampStops = new Vector4(0.22f, 0.68f, 1.30f, 0.20f),
                maskMode = 0f
            });
            var matWaterDroplet = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WaterDroplet.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.55f, 1.68f, 1.78f, 1f),
                mid = new Color(0.08f, 0.68f, 1.02f, 1f),
                rim = new Color(0.02f, 0.14f, 0.42f, 1f),
                scroll = new Vector4(0.0f, -0.4f, 0.2f, 0.2f),
                noiseScale = new Vector4(1.1f, 1.1f, 0.08f, 0.07f),
                rampStops = new Vector4(0.32f, 0.66f, 1.55f, 0.25f),
                maskMode = 0f
            });
            var matWaterTrail = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WaterTrail.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.45f, 1.56f, 1.65f, 1f),
                mid = new Color(0.06f, 0.56f, 0.94f, 1f),
                rim = new Color(0.02f, 0.12f, 0.38f, 1f),
                scroll = new Vector4(-2.4f, 0.0f, -1.1f, 0.3f),
                noiseScale = new Vector4(2.0f, 1.2f, 0.16f, 0.10f),
                rampStops = new Vector4(0.36f, 0.72f, 1.40f, 0.24f),
                maskMode = 1f
            });
            var matWaterRipple = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WaterRipple.mat", shader = erosionShader, noiseTex = vfxNoise, shapeTex = rippleRing,
                core = new Color(1.50f, 1.62f, 1.72f, 1f),
                mid = new Color(0.06f, 0.64f, 0.96f, 1f),
                rim = new Color(0.01f, 0.12f, 0.36f, 1f),
                scroll = new Vector4(0.25f, 0.25f, -0.2f, 0.2f),
                noiseScale = new Vector4(1.6f, 1.6f, 0.08f, 0.06f),
                rampStops = new Vector4(0.36f, 0.68f, 1.45f, 0.25f),
                maskMode = 3f
            });

            // Wind palette: crisp mint-white edge -> vivid emerald -> deep forest teal contrast rim
            var matWindBlade = UpsertSlashMat(
                $"{MatDir}/M_Vfx_WindBlade.mat", slashShader, vfxNoise,
                core: new Color(1.55f, 1.85f, 1.58f, 1f),
                mid: new Color(0.10f, 0.86f, 0.44f, 1f),
                rim: new Color(0.02f, 0.20f, 0.12f, 1f),
                scroll: new Vector4(-3.2f, 0.0f, -1.4f, 0.35f),
                noiseScale: new Vector4(2.8f, 1.4f, 0.10f, 0.08f),
                arcParams: new Vector4(0.18f, 1.38f, 1.0f, 1.35f)); // StaticMode = 1 for spinning wind scythes
            var matWindRibbon = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WindRibbon.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.45f, 1.75f, 1.48f, 1f),
                mid = new Color(0.08f, 0.78f, 0.40f, 1f),
                rim = new Color(0.03f, 0.36f, 0.20f, 1f),
                scroll = new Vector4(-2.8f, 0.0f, -1.35f, 0.45f),
                noiseScale = new Vector4(2.40f, 1.60f, 0.24f, 0.14f),
                rampStops = new Vector4(0.20f, 0.68f, 1.22f, 0.20f),
                maskMode = 0f
            });
            var matWindTrail = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WindTrail.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.48f, 1.78f, 1.52f, 1f),
                mid = new Color(0.10f, 0.82f, 0.42f, 1f),
                rim = new Color(0.02f, 0.18f, 0.12f, 1f),
                scroll = new Vector4(-2.8f, 0.0f, -1.3f, 0.3f),
                noiseScale = new Vector4(2.4f, 1.2f, 0.14f, 0.09f),
                rampStops = new Vector4(0.32f, 0.70f, 1.38f, 0.24f),
                maskMode = 1f
            });
            var matWindRingAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WindRingAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = rippleRing,
                core = new Color(1.55f, 1.90f, 1.55f, 1f),
                mid = new Color(0.14f, 0.88f, 0.46f, 1f),
                rim = new Color(0.04f, 0.30f, 0.16f, 1f),
                scroll = new Vector4(0.45f, -0.45f, 0.2f, -0.2f),
                noiseScale = new Vector4(1.8f, 1.8f, 0.09f, 0.07f),
                rampStops = new Vector4(0.30f, 0.66f, 1.25f, 0.22f),
                maskMode = 3f
            });

            // Slash & Impact Stars & Shield Break
            var matSlashGold = UpsertSlashMat(
                $"{MatDir}/M_Vfx_SlashGold.mat", slashShader, vfxNoise,
                core: new Color(2.10f, 1.95f, 1.30f, 1f),
                mid: new Color(1.22f, 0.66f, 0.04f, 1f),
                rim: new Color(0.28f, 0.06f, 0.01f, 1f),
                scroll: new Vector4(-2.8f, 0.0f, -1.2f, 0.35f),
                noiseScale: new Vector4(2.6f, 1.5f, 0.12f, 0.08f),
                arcParams: new Vector4(0.18f, 1.42f, 0.0f, 1.45f));
            var matSlashFire = UpsertSlashMat(
                $"{MatDir}/M_Vfx_SlashFire.mat", slashShader, vfxNoise,
                core: new Color(2.15f, 1.75f, 0.85f, 1f),
                mid: new Color(1.25f, 0.32f, 0.02f, 1f),
                rim: new Color(0.22f, 0.02f, 0.01f, 1f),
                scroll: new Vector4(-3.0f, 0.0f, -1.3f, 0.4f),
                noiseScale: new Vector4(2.6f, 1.5f, 0.14f, 0.09f),
                arcParams: new Vector4(0.18f, 1.42f, 0.0f, 1.45f));
            var matImpactStarGold = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_ImpactStarGold.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = impactStar,
                core = new Color(2.25f, 2.05f, 1.35f, 1f),
                mid = new Color(1.30f, 0.72f, 0.06f, 1f),
                rim = new Color(0.55f, 0.16f, 0.01f, 1f),
                scroll = new Vector4(0.2f, 0.2f, -0.2f, 0.2f),
                noiseScale = new Vector4(1.4f, 1.4f, 0.05f, 0.05f),
                rampStops = new Vector4(0.28f, 0.58f, 1.45f, 0.22f),
                maskMode = 3f
            });
            var matImpactStarFire = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_ImpactStarFire.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = impactStar,
                core = new Color(2.25f, 1.95f, 1.05f, 1f),
                mid = new Color(1.35f, 0.42f, 0.03f, 1f),
                rim = new Color(0.55f, 0.06f, 0.01f, 1f),
                scroll = new Vector4(0.25f, -0.25f, -0.2f, 0.2f),
                noiseScale = new Vector4(1.4f, 1.4f, 0.05f, 0.05f),
                rampStops = new Vector4(0.28f, 0.58f, 1.45f, 0.22f),
                maskMode = 3f
            });
            var matGoldSparkAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_GoldSparkAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(2.20f, 2.00f, 1.25f, 1f),
                mid = new Color(1.35f, 0.75f, 0.08f, 1f),
                rim = new Color(0.65f, 0.20f, 0.01f, 1f),
                scroll = new Vector4(0.0f, -0.6f, 0.2f, 0.2f),
                noiseScale = new Vector4(1.2f, 1.2f, 0.08f, 0.10f),
                rampStops = new Vector4(0.26f, 0.55f, 1.45f, 0.22f),
                maskMode = 0f
            });
            var matCrystalShard = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_CrystalShard.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(2.05f, 1.85f, 0.95f, 1f),
                mid = new Color(0.14f, 0.68f, 1.18f, 1f),
                rim = new Color(0.04f, 0.14f, 0.42f, 1f),
                scroll = new Vector4(0.15f, -0.25f, -0.1f, 0.1f),
                noiseScale = new Vector4(1.6f, 1.6f, 0.06f, 0.06f),
                rampStops = new Vector4(0.30f, 0.72f, 1.65f, 0.25f),
                maskMode = 2f
            });
            var matBreakRingAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_BreakRingAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = rippleRing,
                core = new Color(2.25f, 2.02f, 1.18f, 1f),
                mid = new Color(1.25f, 0.68f, 0.06f, 1f),
                rim = new Color(0.18f, 0.45f, 0.95f, 1f),
                scroll = new Vector4(0.3f, 0.3f, -0.25f, 0.25f),
                noiseScale = new Vector4(1.8f, 1.8f, 0.06f, 0.06f),
                rampStops = new Vector4(0.28f, 0.62f, 1.45f, 0.22f),
                maskMode = 3f
            });

            // Shared Pillar / Rune / Heal / Dark Miasma Materials (ethereal gossamer additive light columns with _MaskMode = 4)
            var matMagicPillar = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_MagicPillar.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(1.35f, 1.55f, 1.75f, 1f),
                mid = new Color(0.12f, 0.62f, 1.08f, 1f),
                rim = new Color(0.0f, 0.0f, 0.0f, 1f),
                scroll = new Vector4(0.15f, -1.55f, -0.35f, -0.55f),
                noiseScale = new Vector4(2.4f, 1.4f, 0.18f, 0.24f),
                rampStops = new Vector4(0.42f, 0.78f, 0.28f, 0.22f),
                maskMode = 4f
            });
            var matRuneFloorAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_RuneFloorAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = runeCircle,
                core = new Color(1.55f, 1.75f, 1.95f, 1f),
                mid = new Color(0.15f, 0.68f, 1.18f, 1f),
                rim = new Color(0.0f, 0.0f, 0.0f, 1f),
                scroll = new Vector4(0.08f, 0.08f, -0.1f, 0.1f),
                noiseScale = new Vector4(1.2f, 1.2f, 0.03f, 0.06f),
                rampStops = new Vector4(0.32f, 0.68f, 0.92f, 0.22f),
                maskMode = 3f
            });
            var matBoostPillar = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_BoostPillar.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(1.75f, 1.55f, 0.75f, 1f),
                mid = new Color(1.05f, 0.62f, 0.05f, 1f),
                rim = new Color(0.0f, 0.0f, 0.0f, 1f),
                scroll = new Vector4(0.18f, -1.8f, -0.4f, -0.7f),
                noiseScale = new Vector4(2.2f, 1.5f, 0.16f, 0.24f),
                rampStops = new Vector4(0.42f, 0.76f, 0.30f, 0.22f),
                maskMode = 4f
            });
            var matBoostRune = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_BoostRune.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = runeCircle,
                core = new Color(1.95f, 1.75f, 0.92f, 1f),
                mid = new Color(1.18f, 0.70f, 0.05f, 1f),
                rim = new Color(0.0f, 0.0f, 0.0f, 1f),
                scroll = new Vector4(0.10f, 0.10f, -0.1f, 0.1f),
                noiseScale = new Vector4(1.2f, 1.2f, 0.03f, 0.06f),
                rampStops = new Vector4(0.30f, 0.65f, 0.95f, 0.22f),
                maskMode = 3f
            });
            var matHealPillar = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_HealPillar.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(1.45f, 1.75f, 1.15f, 1f),
                mid = new Color(0.14f, 0.85f, 0.32f, 1f),
                rim = new Color(0.0f, 0.0f, 0.0f, 1f),
                scroll = new Vector4(-0.15f, -1.25f, 0.3f, -0.5f),
                noiseScale = new Vector4(2.0f, 1.4f, 0.14f, 0.24f),
                rampStops = new Vector4(0.40f, 0.76f, 0.30f, 0.22f),
                maskMode = 4f
            });
            var matHealRune = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_HealRune.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = runeCircle,
                core = new Color(1.65f, 1.90f, 1.25f, 1f),
                mid = new Color(0.20f, 0.88f, 0.38f, 1f),
                rim = new Color(0.0f, 0.0f, 0.0f, 1f),
                scroll = new Vector4(0.06f, 0.06f, -0.08f, 0.08f),
                noiseScale = new Vector4(1.2f, 1.2f, 0.03f, 0.06f),
                rampStops = new Vector4(0.30f, 0.65f, 0.95f, 0.22f),
                maskMode = 3f
            });
            var matDarkMiasma = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_DarkMiasma.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.45f, 0.45f, 1.85f, 1f),
                mid = new Color(0.55f, 0.08f, 0.88f, 1f),
                rim = new Color(0.08f, 0.01f, 0.16f, 1f),
                scroll = new Vector4(0.25f, -0.95f, -0.45f, 0.55f),
                noiseScale = new Vector4(1.5f, 1.5f, 0.22f, 0.10f),
                rampStops = new Vector4(0.35f, 0.72f, 1.42f, 0.24f),
                maskMode = 0f
            });
            var matDarkSwirl = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_DarkSwirl.mat", shader = erosionShader, noiseTex = vfxNoise,
                core = new Color(1.45f, 0.45f, 1.85f, 1f),
                mid = new Color(0.55f, 0.08f, 0.88f, 1f),
                rim = new Color(0.08f, 0.01f, 0.16f, 1f),
                scroll = new Vector4(0.35f, -1.4f, -0.4f, 0.5f),
                noiseScale = new Vector4(2.2f, 1.5f, 0.18f, 0.11f),
                rampStops = new Vector4(0.35f, 0.72f, 1.32f, 0.24f),
                maskMode = 4f
            });

            // Element-Specific Charge Wind-Up Materials (distinct silhouettes, textures & ramps)
            var matChargeRingAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_ChargeRingAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = rippleRing,
                core = new Color(1.75f, 1.95f, 2.15f, 1f),
                mid = new Color(0.20f, 0.78f, 1.25f, 1f),
                rim = new Color(0.06f, 0.28f, 0.80f, 1f),
                scroll = new Vector4(0.32f, -0.32f, 0.20f, -0.20f),
                noiseScale = new Vector4(1.6f, 1.6f, 0.05f, 0.06f),
                rampStops = new Vector4(0.28f, 0.62f, 1.25f, 0.22f),
                maskMode = 3f
            });
            var matChargeMoteAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_ChargeMoteAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise, shapeTex = impactStar,
                core = new Color(2.05f, 2.15f, 1.65f, 1f),
                mid = new Color(0.35f, 1.05f, 0.55f, 1f),
                rim = new Color(0.08f, 0.45f, 0.22f, 1f),
                scroll = new Vector4(0.25f, 0.25f, -0.2f, 0.2f),
                noiseScale = new Vector4(1.4f, 1.4f, 0.04f, 0.05f),
                rampStops = new Vector4(0.26f, 0.56f, 1.38f, 0.22f),
                maskMode = 3f
            });
            var matChargeStreakAdd = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_ChargeStreakAdd.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(1.95f, 2.05f, 2.15f, 1f),
                mid = new Color(0.25f, 0.82f, 1.28f, 1f),
                rim = new Color(0.06f, 0.30f, 0.82f, 1f),
                scroll = new Vector4(-1.8f, 0.0f, -0.8f, 0.25f),
                noiseScale = new Vector4(1.6f, 1.6f, 0.14f, 0.10f),
                rampStops = new Vector4(0.26f, 0.58f, 1.32f, 0.22f),
                maskMode = 0f
            });
            var matFireCinder = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_FireCinder.mat", shader = erosionAddShader, noiseTex = vfxNoise,
                core = new Color(1.95f, 1.45f, 0.55f, 1f),
                mid = new Color(1.20f, 0.38f, 0.03f, 1f),
                rim = new Color(0.45f, 0.08f, 0.01f, 1f),
                scroll = new Vector4(0.2f, -1.8f, 0.4f, -0.7f),
                noiseScale = new Vector4(1.8f, 1.8f, 0.12f, 0.10f),
                rampStops = new Vector4(0.25f, 0.62f, 1.35f, 0.24f),
                maskMode = 0f
            });
            var matWaterBead = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WaterBead.mat", shader = erosionShader, noiseTex = vfxNoise, shapeTex = waterDrop,
                core = new Color(1.85f, 1.98f, 2.05f, 1f),
                mid = new Color(0.16f, 0.82f, 1.12f, 1f),
                rim = new Color(0.04f, 0.38f, 0.84f, 1f),
                scroll = new Vector4(0.04f, 0.04f, -0.04f, 0.04f),
                noiseScale = new Vector4(1.0f, 1.0f, 0.01f, 0.04f),
                rampStops = new Vector4(0.18f, 0.66f, 0.90f, 0.14f),
                maskMode = 3f
            });
            var matWindLeaf = UpsertErosionMat(new ErosionMatSpec
            {
                path = $"{MatDir}/M_Vfx_WindLeaf.mat", shader = erosionShader, noiseTex = vfxNoise, shapeTex = windLeaf,
                core = new Color(1.35f, 1.70f, 1.25f, 1f),
                mid = new Color(0.12f, 0.82f, 0.36f, 1f),
                rim = new Color(0.02f, 0.26f, 0.10f, 1f),
                scroll = new Vector4(0.05f, 0.05f, -0.05f, 0.05f),
                noiseScale = new Vector4(1.0f, 1.0f, 0.02f, 0.04f),
                rampStops = new Vector4(0.32f, 0.74f, 1.40f, 0.22f),
                maskMode = 3f
            });

            // Build 17 Bespoke Multi-Layer Prefabs (zero reskins, zero broken VFX Graphs)
            var prefabSlashGold = BuildSlashPrefab($"{PrefabDir}/Vfx_Hd2dSlashArc.prefab", "Vfx_Hd2dSlashArc", slashArcMesh, shockRingMesh, matSlashGold, matImpactStarGold, matGoldSparkAdd, matDistort, rippleRing, vfxNoise);
            var prefabSlashFire = BuildSlashPrefab($"{PrefabDir}/Vfx_Hd2dSlashFire.prefab", "Vfx_Hd2dSlashFire", slashArcMesh, shockRingMesh, matSlashFire, matImpactStarFire, matFireCoreAdd, matDistort, rippleRing, vfxNoise);
            var prefabCast = BuildCastPillarPrefab($"{PrefabDir}/Vfx_Hd2dCastPillar.prefab", lightPillarMesh, shockRingMesh, matMagicPillar, matRuneFloorAdd, matGoldSparkAdd, matChargeStreakAdd, matChargeRingAdd);
            var prefabBoost = BuildBoostAuraPrefab($"{PrefabDir}/Vfx_Hd2dBoostAura.prefab", lightPillarMesh, shockRingMesh, matBoostPillar, matBoostRune, matGoldSparkAdd, matDistort);
            var prefabBreak = BuildShieldBreakPrefab($"{PrefabDir}/Vfx_Hd2dShieldBreak.prefab", octaCrystalMesh, shockRingMesh, matCrystalShard, matImpactStarGold, matBreakRingAdd, matGoldSparkAdd, matDistort);

            var matSoftGlowFire = UpsertSoftGlowMat($"{MatDir}/M_Vfx_SoftGlowFire.mat", EnsureSoftGlowTexture(), new Color(3.20f, 1.45f, 0.35f, 1f));
            var matSoftGlowWater = UpsertSoftGlowMat($"{MatDir}/M_Vfx_SoftGlowWater.mat", EnsureSoftGlowTexture(), new Color(0.55f, 2.20f, 3.60f, 1f));
            var matSoftGlowWind = UpsertSoftGlowMat($"{MatDir}/M_Vfx_SoftGlowWind.mat", EnsureSoftGlowTexture(), new Color(0.60f, 3.00f, 1.45f, 1f));

            var prefabChargeFire = BuildChargeFirePrefab($"{PrefabDir}/Vfx_Hd2dChargeFire.prefab", matSoftGlowFire);
            var prefabChargeWater = BuildChargeWaterPrefab($"{PrefabDir}/Vfx_Hd2dChargeWater.prefab", matWaterBead, matWaterRipple, matSoftGlowWater);
            var prefabChargeWind = BuildChargeWindPrefab($"{PrefabDir}/Vfx_Hd2dChargeWind.prefab", windBladeArcMesh, matWindBlade, matWindLeaf, matSoftGlowWind);
            var prefabChargeHeal = BuildChargeHealPrefab($"{PrefabDir}/Vfx_Hd2dChargeHeal.prefab", matHealRune, matChargeMoteAdd, matHealPillar);

            var prefabProjFire = BuildProjFirePrefab($"{PrefabDir}/Vfx_Hd2dProjFire.prefab", matFireBody, matFireCoreAdd, matFireTrail);
            var prefabProjWater = BuildProjWaterPrefab($"{PrefabDir}/Vfx_Hd2dProjWater.prefab", matWaterSplash, matWaterDroplet, matWaterTrail);
            var prefabProjWind = BuildProjWindPrefab($"{PrefabDir}/Vfx_Hd2dProjWind.prefab", windBladeArcMesh, matWindBlade, matWindTrail, matWindRingAdd);
            var prefabFireExp = BuildFireExplosionPrefab($"{PrefabDir}/Vfx_Hd2dFireExplosion.prefab", shockRingMesh, matFireBody, matFireCoreAdd, matFireRingAdd, matImpactStarFire, matDistort);
            var prefabWaterSplash = BuildWaterSplashPrefab($"{PrefabDir}/Vfx_Hd2dIceSurge.prefab", shockRingMesh, matWaterSplash, matWaterDroplet, matWaterRipple, matDistort);
            var prefabWindTornado = BuildWindTornadoPrefab($"{PrefabDir}/Vfx_Hd2dWindTornado.prefab", windBladeArcMesh, shockRingMesh, matWindBlade, matWindRibbon, matWindRingAdd, matDistort);
            var prefabHealGrace = BuildHealGracePrefab($"{PrefabDir}/Vfx_Hd2dHealGrace.prefab", healRingMesh, matHealPillar, matHealRune, matGoldSparkAdd);
            var prefabDarkMiasma = BuildDarkMiasmaPrefab($"{PrefabDir}/Vfx_Hd2dDarkMiasma.prefab", vortexConeMesh, matDarkMiasma, matDarkSwirl, matRuneFloorAdd);

            // Wire all 16 Presets cleanly (pixelAccentFx = null everywhere: 100% pure 3D HD-2D)
            UpsertPreset($"{PresetDir}/Preset_Slash_Gold.asset", prefabSlashGold,
                overrideColors: false,
                new Color(1.22f, 0.66f, 0.04f, 1f), new Color(0.28f, 0.06f, 0.01f, 1f),
                1.0f, 1.04f, 1.0f, 4.5f, 6.0f, 0.34f, 0.055f, 0.28f, "hit");

            UpsertPreset($"{PresetDir}/Preset_Slash_Fire.asset", prefabSlashFire,
                overrideColors: false,
                new Color(1.25f, 0.32f, 0.02f, 1f), new Color(0.22f, 0.02f, 0.01f, 1f),
                1.0f, 1.08f, 1.05f, 5.0f, 6.5f, 0.38f, 0.07f, 0.34f, "fire");

            UpsertPreset($"{PresetDir}/Preset_Cast_Ice.asset", prefabCast,
                overrideColors: true,
                new Color(0.08f, 0.72f, 1.25f, 1f), new Color(0.02f, 0.18f, 0.72f, 1f),
                1.0f, 1.0f, 1.0f, 2.8f, 6.0f, 1.45f, 0f, 0.12f, "cast");

            UpsertPreset($"{PresetDir}/Preset_Cast_Lightning.asset", prefabCast,
                overrideColors: true,
                new Color(0.32f, 0.78f, 1.32f, 1f), new Color(0.14f, 0.08f, 0.85f, 1f),
                1.05f, 1.05f, 1.25f, 3.2f, 6.5f, 1.2f, 0.02f, 0.18f, "cast");

            UpsertPreset($"{PresetDir}/Preset_Boost_Aura.asset", prefabBoost,
                overrideColors: false,
                new Color(1.25f, 0.78f, 0.08f, 1f), new Color(0.45f, 0.16f, 0.02f, 1f),
                1.0f, 1.0f, 1.2f, 5.5f, 7.0f, 1.1f, 0.03f, 0.24f, "chime");

            UpsertPreset($"{PresetDir}/Preset_Break_Shield.asset", prefabBreak,
                overrideColors: false,
                new Color(1.25f, 0.78f, 0.08f, 1f), new Color(0.06f, 0.42f, 0.95f, 1f),
                1.0f, 1.15f, 1.0f, 6.5f, 8.0f, 0.6f, 0.11f, 0.56f, "break");

            UpsertPreset($"{PresetDir}/Preset_Proj_Fire.asset", prefabProjFire,
                overrideColors: false,
                new Color(1.12f, 0.30f, 0.02f, 1f), new Color(0.48f, 0.05f, 0.01f, 1f),
                1.0f, 1.02f, 1.0f, 4.5f, 5.0f, 1.5f, 0f, 0f, null);

            UpsertPreset($"{PresetDir}/Preset_Proj_Water.asset", prefabProjWater,
                overrideColors: false,
                new Color(0.05f, 0.58f, 0.94f, 1f), new Color(0.03f, 0.24f, 0.64f, 1f),
                1.0f, 1.0f, 1.0f, 4.0f, 5.0f, 1.5f, 0f, 0f, null);

            UpsertPreset($"{PresetDir}/Preset_Proj_Wind.asset", prefabProjWind,
                overrideColors: false,
                new Color(0.10f, 0.86f, 0.44f, 1f), new Color(0.03f, 0.36f, 0.20f, 1f),
                1.0f, 1.0f, 1.0f, 3.5f, 5.0f, 1.5f, 0f, 0f, null);

            UpsertPreset($"{PresetDir}/Preset_Impact_Fire.asset", prefabFireExp,
                overrideColors: false,
                new Color(1.12f, 0.30f, 0.02f, 1f), new Color(0.48f, 0.05f, 0.01f, 1f),
                1.0f, 1.15f, 1.0f, 5.5f, 7.0f, 0.58f, 0.08f, 0.42f, "fire");

            UpsertPreset($"{PresetDir}/Preset_Impact_Water.asset", prefabWaterSplash,
                overrideColors: false,
                new Color(0.05f, 0.60f, 0.95f, 1f), new Color(0.03f, 0.24f, 0.64f, 1f),
                1.0f, 1.08f, 1.0f, 4.5f, 6.5f, 0.65f, 0.065f, 0.34f, "splash");

            UpsertPreset($"{PresetDir}/Preset_Impact_Wind.asset", prefabWindTornado,
                overrideColors: false,
                new Color(0.10f, 0.86f, 0.44f, 1f), new Color(0.03f, 0.36f, 0.20f, 1f),
                1.0f, 1.08f, 1.0f, 4.0f, 6.0f, 0.7f, 0.06f, 0.30f, "whoosh");

            UpsertPreset($"{PresetDir}/Preset_Heal_Grace.asset", prefabHealGrace,
                overrideColors: false,
                new Color(0.16f, 0.95f, 0.38f, 1f), new Color(0.02f, 0.26f, 0.10f, 1f),
                1.0f, 1.0f, 1.0f, 6f, 6.5f, 1.15f, 0f, 0f, "revive");

            UpsertPreset($"{PresetDir}/Preset_Foe_Poison.asset", prefabDarkMiasma,
                overrideColors: true,
                new Color(0.24f, 0.92f, 0.08f, 1f), new Color(0.18f, 0.02f, 0.36f, 1f),
                1.0f, 0.98f, 1.05f, 5f, 6f, 0.85f, 0.04f, 0.18f, "hiss");

            UpsertPreset($"{PresetDir}/Preset_Foe_Curse.asset", prefabDarkMiasma,
                overrideColors: true,
                new Color(0.85f, 0.14f, 1.18f, 1f), new Color(0.14f, 0.01f, 0.32f, 1f),
                1.0f, 0.98f, 1.1f, 6f, 6f, 0.85f, 0.05f, 0.22f, "hurt");

            UpsertPreset($"{PresetDir}/Preset_Foe_Claw.asset", prefabSlashFire,
                overrideColors: true,
                new Color(1.22f, 0.08f, 0.14f, 1f), new Color(0.26f, 0.01f, 0.03f, 1f),
                1.0f, 0.94f, 1.12f, 7f, 6f, 0.35f, 0.05f, 0.24f, "hurt");

            // Bespoke Element-Authentic Charge Wind-Up Presets (overrideColors = false so zero reskins)
            UpsertPreset($"{PresetDir}/Preset_Charge_Fire.asset", prefabChargeFire,
                overrideColors: false,
                new Color(1.12f, 0.30f, 0.02f, 1f), new Color(0.48f, 0.05f, 0.01f, 1f),
                1.0f, 1.0f, 1.0f, 0f, 5f, 0.5f, 0f, 0f, null);

            UpsertPreset($"{PresetDir}/Preset_Charge_Water.asset", prefabChargeWater,
                overrideColors: false,
                new Color(0.06f, 0.64f, 0.98f, 1f), new Color(0.02f, 0.18f, 0.56f, 1f),
                1.0f, 1.0f, 1.0f, 0f, 5f, 0.5f, 0f, 0f, null);

            UpsertPreset($"{PresetDir}/Preset_Charge_Wind.asset", prefabChargeWind,
                overrideColors: false,
                new Color(0.10f, 0.86f, 0.44f, 1f), new Color(0.02f, 0.26f, 0.10f, 1f),
                1.0f, 1.0f, 1.0f, 0f, 5f, 0.5f, 0f, 0f, null);

            UpsertPreset($"{PresetDir}/Preset_Charge_Heal.asset", prefabChargeHeal,
                overrideColors: false,
                new Color(0.22f, 0.96f, 0.44f, 1f), new Color(0.06f, 0.38f, 0.14f, 1f),
                1.0f, 1.0f, 1.0f, 0f, 5f, 0.5f, 0f, 0f, null);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[EchoVfxStudioBuilder] Rebuilt custom HLSL HD-2D VFX suite: 5 element textures, 27 materials, 17 prefabs, 20 presets.");
        }

        // ========================================================================================
        // Material Builders
        // ========================================================================================

        static Material UpsertMaterialAsset(string path, Shader shader)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            return mat;
        }

        static Material UpsertErosionMat(ErosionMatSpec s)
        {
            var mat = UpsertMaterialAsset(s.path, s.shader);
            if (s.noiseTex) mat.SetTexture("_NoiseTex", s.noiseTex);
            if (s.shapeTex) mat.SetTexture("_ShapeTex", s.shapeTex);
            mat.SetColor("_CoreColor", s.core);
            mat.SetColor("_MidColor", s.mid);
            mat.SetColor("_RimColor", s.rim);
            mat.SetVector("_Scroll", s.scroll);
            mat.SetVector("_NoiseScale", s.noiseScale);
            mat.SetVector("_RampStops", s.rampStops);
            mat.SetFloat("_MaskMode", s.maskMode);
            mat.SetFloat("_Progress", 0f);
            mat.SetFloat("_Speed", 1f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material UpsertSlashMat(string path, Shader shader, Texture2D noiseTex, Color core, Color mid, Color rim, Vector4 scroll, Vector4 noiseScale, Vector4 arcParams)
        {
            var mat = UpsertMaterialAsset(path, shader);
            if (noiseTex) mat.SetTexture("_NoiseTex", noiseTex);
            mat.SetColor("_CoreColor", core);
            mat.SetColor("_MidColor", mid);
            mat.SetColor("_RimColor", rim);
            mat.SetVector("_Scroll", scroll);
            mat.SetVector("_NoiseScale", noiseScale);
            mat.SetVector("_ArcParams", arcParams);
            mat.SetFloat("_Progress", 0.42f);
            mat.SetFloat("_Speed", 1f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material UpsertDistortMat(string path, Shader shader, Texture2D noiseTex, Color rimColor, float refractStrength)
        {
            var mat = UpsertMaterialAsset(path, shader);
            if (noiseTex) mat.SetTexture("_NoiseTex", noiseTex);
            mat.SetColor("_RimColor", rimColor);
            mat.SetFloat("_RefractStrength", refractStrength);
            mat.SetFloat("_Progress", 0.25f);
            mat.SetFloat("_Speed", 1f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Texture2D EnsureSoftGlowTexture()
        {
            const string texDir = "Assets/Echo/Vfx/Textures";
            const string texPath = texDir + "/T_Vfx_SoftGlow.png";
            EchoVfxTextureAndMeshGen.EnsureDir(texDir);
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (existing) AssetDatabase.DeleteAsset(texPath);

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r2 = dx * dx + dy * dy;
                    float edge = Mathf.Clamp01(1f - Mathf.Sqrt(r2));
                    float core = Mathf.Exp(-r2 * 7.5f);
                    float halo = 0.55f * Mathf.Exp(-r2 * 2.8f);
                    float a = Mathf.Clamp01((core + halo) * Mathf.SmoothStep(0f, 0.25f, edge));
                    byte v = (byte)Mathf.RoundToInt(a * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, v);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (imp)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = true;
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.filterMode = FilterMode.Bilinear;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }

        static Material UpsertSoftGlowMat(string path, Texture2D softGlowTex, Color tint)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = UpsertMaterialAsset(path, sh);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", softGlowTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", softGlowTex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 2;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ========================================================================================
        // Prefab Builders (Zero VFX Graphs, Pure Custom-Shader ParticleSystems + Meshes)
        // ========================================================================================

        static GameObject BuildProjFirePrefab(string prefabPath, Material fireBody, Material fireCoreAdd, Material fireTrail)
        {
            var root = new GameObject("Vfx_Hd2dProjFire");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.primaryColor = new Color(1.12f, 0.30f, 0.02f, 1f);
            rig.secondaryColor = new Color(0.48f, 0.05f, 0.01f, 1f);
            rig.lightIntensity = 8f; rig.lightRange = 5.5f; rig.lightDuration = 2.0f;

            AddTrail(root, fireTrail, 0.22f, 0.42f, 0.0f);

            // Unified Local-space sculpted fireball head (never separates into beads-on-a-string)
            var psBody = CreateParticles(
                root.transform, "FireProj_OuterFlame", fireBody, ParticleSystemRenderMode.Billboard,
                loop: true, count: 48, radius: 0.08f, speedMin: 0.6f, speedMax: 1.3f,
                lifeMin: 0.22f, lifeMax: 0.34f, sizeMin: 0.42f, sizeMax: 0.68f, gravity: -0.45f,
                rotSpeedDeg: 260f, sortingFudge: 0f, simSpace: ParticleSystemSimulationSpace.Local);
            SetSizeCurve(psBody, new Keyframe(0f, 0.76f), new Keyframe(0.28f, 1.08f), new Keyframe(1f, 0.26f));
            SetAlphaFade(psBody, 0.98f, 0.55f);

            // Tight incandescent core flicker in Local space
            var psCore = CreateParticles(
                root.transform, "FireProj_HotCore", fireCoreAdd, ParticleSystemRenderMode.Billboard,
                loop: true, count: 32, radius: 0.05f, speedMin: 0.3f, speedMax: 0.8f,
                lifeMin: 0.14f, lifeMax: 0.22f, sizeMin: 0.24f, sizeMax: 0.38f, gravity: -0.20f,
                rotSpeedDeg: 280f, sortingFudge: -2.5f, simSpace: ParticleSystemSimulationSpace.Local);
            SetSizeCurve(psCore, new Keyframe(0f, 0.70f), new Keyframe(0.35f, 1.02f), new Keyframe(1f, 0.20f));
            SetAlphaFade(psCore, 0.96f, 0.42f);

            // World-space stretched ember wake trailing behind the flight path
            var psEmbers = CreateParticles(
                root.transform, "FireProj_Embers", fireCoreAdd, ParticleSystemRenderMode.Stretch,
                loop: true, count: 42, radius: 0.16f, speedMin: 2.8f, speedMax: 5.4f,
                lifeMin: 0.24f, lifeMax: 0.42f, sizeMin: 0.05f, sizeMax: 0.10f, gravity: 0.85f,
                rotSpeedDeg: 0f, sortingFudge: -1f, stretchLength: 3.0f, stretchVel: 0.07f);
            SetAlphaFade(psEmbers, 1f, 0.35f);

            CreatePointLightChild(root.transform, "Proj_PointLight", Vector3.zero, rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildFireExplosionPrefab(
            string prefabPath, Mesh shockRingMesh, Material fireBody, Material fireCoreAdd, Material fireRingAdd, Material impactStarFire, Material distortMat)
        {
            var root = new GameObject("Vfx_Hd2dFireExplosion");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.25f; rig.meshSweepDuration = 0.46f;
            rig.primaryColor = new Color(1.12f, 0.30f, 0.02f, 1f);
            rig.secondaryColor = new Color(0.48f, 0.05f, 0.01f, 1f);
            rig.lightIntensity = 12f; rig.lightRange = 7.5f; rig.lightDuration = 0.55f;

            // Layer 1: Blinding initial JRPG impact star burst
            var psStar = CreateParticles(
                root.transform, "FireExp_ImpactStar", impactStarFire, ParticleSystemRenderMode.Billboard,
                loop: false, count: 1, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.14f, lifeMax: 0.14f, sizeMin: 2.15f, sizeMax: 2.15f, gravity: 0f,
                rotSpeedDeg: 45f, sortingFudge: -3.2f);
            SetSizeCurve(psStar, new Keyframe(0f, 0.55f), new Keyframe(0.28f, 1.12f), new Keyframe(1f, 0.15f));
            SetAlphaFade(psStar, 1f, 0.22f);

            // Layer 2: Ground horizontal blast ring
            var psRing = CreateParticles(
                root.transform, "FireExp_BlastRing", fireRingAdd, ParticleSystemRenderMode.HorizontalBillboard,
                loop: false, count: 1, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.36f, lifeMax: 0.36f, sizeMin: 2.95f, sizeMax: 2.95f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -1.5f);
            psRing.transform.localPosition = new Vector3(0f, 0.10f, 0f);
            SetSizeCurve(psRing, new Keyframe(0f, 0.22f), new Keyframe(0.45f, 0.88f), new Keyframe(1f, 1.16f));
            SetAlphaFade(psRing, 1f, 0.32f);

            // Layer 3: Multi-tongued domain-warped flame blast clouds with drag
            var psPlume = CreateParticles(
                root.transform, "FireExp_MainPlume", fireBody, ParticleSystemRenderMode.Billboard,
                loop: false, count: 32, radius: 0.26f, speedMin: 3.6f, speedMax: 7.2f,
                lifeMin: 0.36f, lifeMax: 0.60f, sizeMin: 0.58f, sizeMax: 0.98f, gravity: -0.90f,
                rotSpeedDeg: 185f, sortingFudge: 0f);
            SetDrag(psPlume, 2.4f);
            SetSizeCurve(psPlume, new Keyframe(0f, 0.72f), new Keyframe(0.32f, 1.12f), new Keyframe(1f, 0.32f));
            SetAlphaFade(psPlume, 0.98f, 0.48f);

            // Layer 4: Incandescent core blast pocket
            var psCore = CreateParticles(
                root.transform, "FireExp_HotCore", fireCoreAdd, ParticleSystemRenderMode.Billboard,
                loop: false, count: 16, radius: 0.16f, speedMin: 1.8f, speedMax: 4.2f,
                lifeMin: 0.20f, lifeMax: 0.32f, sizeMin: 0.44f, sizeMax: 0.72f, gravity: -0.35f,
                rotSpeedDeg: 210f, sortingFudge: -2.2f);
            SetDrag(psCore, 2.0f);
            SetSizeCurve(psCore, new Keyframe(0f, 0.72f), new Keyframe(0.30f, 1.05f), new Keyframe(1f, 0.20f));
            SetAlphaFade(psCore, 0.96f, 0.38f);

            // Layer 5: Bouncing velocity sparks
            var psSparks = CreateParticles(
                root.transform, "FireExp_Sparks", fireCoreAdd, ParticleSystemRenderMode.Stretch,
                loop: false, count: 44, radius: 0.22f, speedMin: 6.5f, speedMax: 12.8f,
                lifeMin: 0.36f, lifeMax: 0.66f, sizeMin: 0.06f, sizeMax: 0.12f, gravity: 1.75f,
                rotSpeedDeg: 0f, sortingFudge: -1.8f, stretchLength: 3.4f, stretchVel: 0.08f, bounce: 0.45f);
            SetAlphaFade(psSparks, 1f, 0.55f);

            // Layer 6: Clean subtle refraction ring
            var ringGo = CreateMeshChild(root.transform, "FireExp_DistortRing", shockRingMesh, distortMat, new Vector3(0f, 0.18f, 0f), new Vector3(82f, 0f, 0f), Vector3.one);
            rig.expandingRing = ringGo.transform;
            rig.ringStartScale = 0.45f;
            rig.ringEndScale = 2.95f;

            CreatePointLightChild(root.transform, "Fire_PointLight", new Vector3(0f, 0.7f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildProjWaterPrefab(string prefabPath, Material waterSplash, Material waterDroplet, Material waterTrail)
        {
            var root = new GameObject("Vfx_Hd2dProjWater");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.primaryColor = new Color(0.05f, 0.58f, 0.94f, 1f);
            rig.secondaryColor = new Color(0.03f, 0.24f, 0.64f, 1f);
            rig.lightIntensity = 7f; rig.lightRange = 5.0f; rig.lightDuration = 2.0f;

            AddTrail(root, waterTrail, 0.24f, 0.40f, 0.0f);

            var psOrb = CreateParticles(
                root.transform, "WaterProj_SplashOrb", waterSplash, ParticleSystemRenderMode.Billboard,
                loop: true, count: 40, radius: 0.08f, speedMin: 0.5f, speedMax: 1.1f,
                lifeMin: 0.22f, lifeMax: 0.34f, sizeMin: 0.36f, sizeMax: 0.58f, gravity: 0.25f,
                rotSpeedDeg: 260f, sortingFudge: 0f, simSpace: ParticleSystemSimulationSpace.Local);
            SetSizeCurve(psOrb, new Keyframe(0f, 0.78f), new Keyframe(0.32f, 1.08f), new Keyframe(1f, 0.25f));
            SetAlphaFade(psOrb, 0.96f, 0.55f);

            var psDrops = CreateParticles(
                root.transform, "WaterProj_Droplets", waterDroplet, ParticleSystemRenderMode.Stretch,
                loop: true, count: 32, radius: 0.14f, speedMin: 2.2f, speedMax: 4.0f,
                lifeMin: 0.24f, lifeMax: 0.40f, sizeMin: 0.07f, sizeMax: 0.12f, gravity: 1.55f,
                rotSpeedDeg: 0f, sortingFudge: -1.0f, stretchLength: 2.2f, stretchVel: 0.06f);
            SetAlphaFade(psDrops, 0.95f, 0.50f);

            CreatePointLightChild(root.transform, "Proj_PointLight", Vector3.zero, rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildWaterSplashPrefab(
            string prefabPath, Mesh shockRingMesh, Material waterSplash, Material waterDroplet, Material waterRipple, Material distortMat)
        {
            var root = new GameObject("Vfx_Hd2dIceSurge");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.25f; rig.meshSweepDuration = 0.55f;
            rig.primaryColor = new Color(0.05f, 0.60f, 0.95f, 1f);
            rig.secondaryColor = new Color(0.03f, 0.24f, 0.64f, 1f);
            rig.lightIntensity = 9f; rig.lightRange = 7.0f; rig.lightDuration = 0.62f;

            // Layer 1: Ascending liquid splash fountain jets (stretched water streaks)
            var psCrown = CreateParticles(
                root.transform, "WaterSplash_Crown", waterSplash, ParticleSystemRenderMode.Stretch,
                loop: false, count: 28, radius: 0.24f, speedMin: 5.4f, speedMax: 8.8f,
                lifeMin: 0.36f, lifeMax: 0.54f, sizeMin: 0.24f, sizeMax: 0.46f, gravity: 2.20f,
                rotSpeedDeg: 0f, sortingFudge: -0.5f, stretchLength: 3.2f, stretchVel: 0.08f);
            ConfigureConeShape(psCrown, angleDeg: 38f, radius: 0.24f, rotEuler: new Vector3(-90f, 0f, 0f));
            SetSizeCurve(psCrown, new Keyframe(0f, 0.78f), new Keyframe(0.38f, 1.05f), new Keyframe(1f, 0.30f));
            SetAlphaFade(psCrown, 0.96f, 0.48f);

            // Layer 2: Crisp wispy base seafoam spray (smaller than before, zero big balloons)
            var psFoam = CreateParticles(
                root.transform, "WaterSplash_FoamBillow", waterSplash, ParticleSystemRenderMode.Billboard,
                loop: false, count: 20, radius: 0.28f, speedMin: 2.4f, speedMax: 4.8f,
                lifeMin: 0.34f, lifeMax: 0.52f, sizeMin: 0.36f, sizeMax: 0.64f, gravity: 0.85f,
                rotSpeedDeg: 190f, sortingFudge: 0f);
            SetDrag(psFoam, 2.2f);
            SetSizeCurve(psFoam, new Keyframe(0f, 0.68f), new Keyframe(0.35f, 1.06f), new Keyframe(1f, 0.36f));
            SetAlphaFade(psFoam, 0.96f, 0.45f);

            // Layer 3: Arcing glossy droplets with floor bounce
            var psDrops = CreateParticles(
                root.transform, "WaterSplash_Droplets", waterDroplet, ParticleSystemRenderMode.Stretch,
                loop: false, count: 56, radius: 0.22f, speedMin: 5.8f, speedMax: 11.2f,
                lifeMin: 0.44f, lifeMax: 0.74f, sizeMin: 0.06f, sizeMax: 0.12f, gravity: 2.45f,
                rotSpeedDeg: 0f, sortingFudge: -1.6f, stretchLength: 2.5f, stretchVel: 0.06f, bounce: 0.35f);
            ConfigureHemisphereShape(psDrops, 0.22f);
            SetAlphaFade(psDrops, 0.98f, 0.55f);

            // Layer 4: Concentric ground water ripple rings (2 staggered waves)
            var psRipple = CreateParticles(
                root.transform, "WaterSplash_RippleGround", waterRipple, ParticleSystemRenderMode.HorizontalBillboard,
                loop: false, count: 2, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.52f, lifeMax: 0.52f, sizeMin: 3.15f, sizeMax: 3.15f, gravity: 0f,
                rotSpeedDeg: 25f, sortingFudge: 1.0f);
            psRipple.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            var emR = psRipple.emission;
            emR.SetBursts(new[] { new ParticleSystem.Burst(0f, 1), new ParticleSystem.Burst(0.08f, 1) });
            SetSizeCurve(psRipple, new Keyframe(0f, 0.22f), new Keyframe(0.45f, 0.85f), new Keyframe(1f, 1.18f));
            SetAlphaFade(psRipple, 0.96f, 0.35f);

            // Layer 5: Subtle refraction shock ring
            var ringGo = CreateMeshChild(root.transform, "WaterSplash_DistortRing", shockRingMesh, distortMat, new Vector3(0f, 0.14f, 0f), new Vector3(88f, 0f, 0f), Vector3.one);
            rig.expandingRing = ringGo.transform;
            rig.ringStartScale = 0.45f;
            rig.ringEndScale = 2.85f;

            CreatePointLightChild(root.transform, "Water_PointLight", new Vector3(0f, 0.8f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildProjWindPrefab(string prefabPath, Mesh bladeArcMesh, Material windBladeMat, Material windTrailMat, Material windRingAdd)
        {
            var root = new GameObject("Vfx_Hd2dProjWind");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.primaryColor = new Color(0.10f, 0.86f, 0.44f, 1f);
            rig.secondaryColor = new Color(0.02f, 0.20f, 0.12f, 1f);
            rig.lightIntensity = 11f; rig.lightRange = 5.5f; rig.lightDuration = 2.0f;

            var spinGo = new GameObject("WindSpin_Blades");
            spinGo.transform.SetParent(root.transform, false);
            rig.spinTarget = spinGo.transform;
            rig.spinEulerPerSec = new Vector3(0f, 820f, 120f);
            CreateMeshChild(spinGo.transform, "WindScythe_A", bladeArcMesh, windBladeMat, Vector3.zero, new Vector3(14f, 0f, 18f), Vector3.one * 0.92f);
            CreateMeshChild(spinGo.transform, "WindScythe_B", bladeArcMesh, windBladeMat, Vector3.zero, new Vector3(-14f, 180f, -18f), Vector3.one * 0.86f);

            AddTrail(root, windTrailMat, 0.24f, 0.48f, 0.0f);

            var psStreaks = CreateParticles(
                root.transform, "WindProj_Streaks", windRingAdd, ParticleSystemRenderMode.Stretch,
                loop: true, count: 28, radius: 0.20f, speedMin: 3.2f, speedMax: 5.8f,
                lifeMin: 0.20f, lifeMax: 0.34f, sizeMin: 0.07f, sizeMax: 0.14f, gravity: -0.1f,
                rotSpeedDeg: 0f, sortingFudge: -1f, stretchLength: 3.5f, stretchVel: 0.07f);
            SetAlphaFade(psStreaks, 0.96f, 0.40f);

            CreatePointLightChild(root.transform, "Proj_PointLight", Vector3.zero, rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildWindTornadoPrefab(
            string prefabPath, Mesh windBladeArcMesh, Mesh shockRingMesh, Material windBladeMat, Material windRibbonMat, Material windRingAdd, Material distortMat)
        {
            var root = new GameObject("Vfx_Hd2dWindTornado");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.35f; rig.meshSweepDuration = 0.72f;
            rig.primaryColor = new Color(0.10f, 0.86f, 0.44f, 1f);
            rig.secondaryColor = new Color(0.03f, 0.36f, 0.20f, 1f);
            rig.lightIntensity = 8f; rig.lightRange = 6.5f; rig.lightDuration = 0.70f;

            // Spinning staggered razor crescent wind rings
            var spinRoot = new GameObject("Spinning_WindBlades");
            spinRoot.transform.SetParent(root.transform, false);
            rig.spinTarget = spinRoot.transform;
            rig.spinEulerPerSec = new Vector3(0f, 740f, 0f);
            CreateMeshChild(spinRoot.transform, "WindRing_Low", windBladeArcMesh, windBladeMat, new Vector3(0f, 0.38f, 0f), new Vector3(12f, 0f, 10f), Vector3.one * 0.92f);
            CreateMeshChild(spinRoot.transform, "WindRing_Mid", windBladeArcMesh, windBladeMat, new Vector3(0f, 0.95f, 0f), new Vector3(-14f, 120f, -12f), Vector3.one * 1.24f);
            CreateMeshChild(spinRoot.transform, "WindRing_High", windBladeArcMesh, windBladeMat, new Vector3(0f, 1.62f, 0f), new Vector3(16f, 240f, 12f), Vector3.one * 1.52f);

            // Sleek stretched spiral cyclone air-shear ribbons (zero round puff balls)
            var psSpiral = CreateParticles(
                root.transform, "WindExp_SpiralStreaks", windRibbonMat, ParticleSystemRenderMode.Stretch,
                loop: false, count: 44, radius: 0.38f, speedMin: 3.8f, speedMax: 6.8f,
                lifeMin: 0.36f, lifeMax: 0.56f, sizeMin: 0.08f, sizeMax: 0.16f, gravity: -0.45f,
                rotSpeedDeg: 0f, sortingFudge: -1.0f, stretchLength: 4.2f, stretchVel: 0.08f);
            ConfigureConeShape(psSpiral, angleDeg: 22f, radius: 0.38f, rotEuler: new Vector3(-90f, 0f, 0f));
            var vel = psSpiral.velocityOverLifetime;
            vel.enabled = true;
            vel.orbitalY = new ParticleSystem.MinMaxCurve(12.5f);
            vel.radial = new ParticleSystem.MinMaxCurve(-0.85f);
            SetAlphaFade(psSpiral, 0.98f, 0.50f);

            // Ground pressure wave
            var psRing = CreateParticles(
                root.transform, "WindExp_PressureRing", windRingAdd, ParticleSystemRenderMode.HorizontalBillboard,
                loop: false, count: 1, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.38f, lifeMax: 0.38f, sizeMin: 3.1f, sizeMax: 3.1f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -1.5f);
            psRing.transform.localPosition = new Vector3(0f, 0.09f, 0f);
            SetSizeCurve(psRing, new Keyframe(0f, 0.24f), new Keyframe(0.45f, 0.88f), new Keyframe(1f, 1.15f));
            SetAlphaFade(psRing, 0.95f, 0.32f);

            var windWave = CreateMeshChild(root.transform, "WindShear_DistortRing", shockRingMesh, distortMat, new Vector3(0f, 0.14f, 0f), new Vector3(88f, 0f, 0f), Vector3.one);
            rig.expandingRing = windWave.transform;
            rig.ringStartScale = 0.45f;
            rig.ringEndScale = 2.80f;

            CreatePointLightChild(root.transform, "Wind_PointLight", new Vector3(0f, 0.8f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildSlashPrefab(
            string prefabPath, string goName, Mesh arcMesh, Mesh shockRingMesh,
            Material slashMat, Material impactStarMat, Material sparkMat, Material distortMat, Texture2D _, Texture2D __)
        {
            var root = new GameObject(goName);
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 0.85f; rig.meshSweepDuration = 0.24f;
            rig.primaryColor = new Color(1.22f, 0.66f, 0.04f, 1f);
            rig.secondaryColor = new Color(0.28f, 0.06f, 0.01f, 1f);
            rig.lightIntensity = 9f; rig.lightRange = 6.0f; rig.lightDuration = 0.34f;

            CreateMeshChild(root.transform, "SlashArc_Main", arcMesh, slashMat, Vector3.zero, new Vector3(12f, 0f, -24f), Vector3.one * 1.06f);
            CreateMeshChild(root.transform, "SlashArc_Accent", arcMesh, slashMat, Vector3.zero, new Vector3(-16f, 32f, 22f), new Vector3(0.80f, 1.08f, 0.80f));

            var psStar = CreateParticles(
                root.transform, "Slash_ImpactStar", impactStarMat, ParticleSystemRenderMode.Billboard,
                loop: false, count: 1, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.14f, lifeMax: 0.14f, sizeMin: 2.15f, sizeMax: 2.15f, gravity: 0f,
                rotSpeedDeg: 35f, sortingFudge: -3.2f);
            SetSizeCurve(psStar, new Keyframe(0f, 0.50f), new Keyframe(0.28f, 1.15f), new Keyframe(1f, 0.12f));
            SetAlphaFade(psStar, 1f, 0.22f);

            var psSparks = CreateParticles(
                root.transform, "Slash_Sparks", sparkMat, ParticleSystemRenderMode.Stretch,
                loop: false, count: 32, radius: 0.18f, speedMin: 6.8f, speedMax: 13.5f,
                lifeMin: 0.24f, lifeMax: 0.44f, sizeMin: 0.06f, sizeMax: 0.11f, gravity: 1.35f,
                rotSpeedDeg: 0f, sortingFudge: -2.0f, stretchLength: 3.8f, stretchVel: 0.09f, bounce: 0.38f);
            SetAlphaFade(psSparks, 1f, 0.45f);

            var ringGo = CreateMeshChild(root.transform, "SlashDistort_Ring", shockRingMesh, distortMat, new Vector3(0f, 0.22f, 0f), new Vector3(74f, 0f, 0f), Vector3.one);
            rig.expandingRing = ringGo.transform;
            rig.ringStartScale = 0.35f;
            rig.ringEndScale = 2.05f;

            CreatePointLightChild(root.transform, "Slash_PointLight", new Vector3(0f, 0.4f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildShieldBreakPrefab(
            string prefabPath, Mesh octaCrystalMesh, Mesh shockRingMesh,
            Material crystalMat, Material impactStarGold, Material breakRingAdd, Material goldSparkAdd, Material distortMat)
        {
            var root = new GameObject("Vfx_Hd2dShieldBreak");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.25f; rig.meshSweepDuration = 0.38f;
            rig.primaryColor = new Color(1.25f, 0.78f, 0.08f, 1f);
            rig.secondaryColor = new Color(0.06f, 0.42f, 0.95f, 1f);
            rig.lightIntensity = 13f; rig.lightRange = 8.0f; rig.lightDuration = 0.55f;

            // Layer 1: 32 bold tumbling 3D octahedral sapphire/gold crystal shards with floor bounce!
            var psShards = CreateParticles(
                root.transform, "Break_CrystalShards", crystalMat, ParticleSystemRenderMode.Mesh,
                loop: false, count: 32, radius: 0.28f, speedMin: 5.5f, speedMax: 11.4f,
                lifeMin: 0.56f, lifeMax: 0.84f, sizeMin: 0.62f, sizeMax: 1.12f, gravity: 2.10f,
                rotSpeedDeg: 420f, sortingFudge: -3.8f, bounce: 0.46f);
            ConfigureHemisphereShape(psShards, 0.28f);
            var shardMain = psShards.main;
            shardMain.startRotation3D = true;
            shardMain.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            shardMain.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            shardMain.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var shardRot = psShards.rotationOverLifetime;
            shardRot.enabled = true;
            shardRot.separateAxes = true;
            shardRot.x = new ParticleSystem.MinMaxCurve(-360f * Mathf.Deg2Rad, 360f * Mathf.Deg2Rad);
            shardRot.y = new ParticleSystem.MinMaxCurve(-420f * Mathf.Deg2Rad, 420f * Mathf.Deg2Rad);
            shardRot.z = new ParticleSystem.MinMaxCurve(-360f * Mathf.Deg2Rad, 360f * Mathf.Deg2Rad);
            var prShard = psShards.GetComponent<ParticleSystemRenderer>();
            prShard.mesh = octaCrystalMesh;
            SetSizeCurve(psShards, new Keyframe(0f, 1.0f), new Keyframe(0.75f, 0.92f), new Keyframe(1f, 0.15f));
            SetAlphaFade(psShards, 1f, 0.65f);

            // Layer 2: Crisp golden impact flash star (trimmed so 3D shards dominate clearly)
            var psStar = CreateParticles(
                root.transform, "Break_ImpactStar", impactStarGold, ParticleSystemRenderMode.Billboard,
                loop: false, count: 1, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.16f, lifeMax: 0.16f, sizeMin: 2.45f, sizeMax: 2.45f, gravity: 0f,
                rotSpeedDeg: 25f, sortingFudge: -2.2f);
            SetSizeCurve(psStar, new Keyframe(0f, 0.55f), new Keyframe(0.26f, 1.15f), new Keyframe(1f, 0.14f));
            SetAlphaFade(psStar, 1f, 0.25f);

            // Layer 3: Expanding golden shatter ring
            var psRing = CreateParticles(
                root.transform, "Break_ShockRing", breakRingAdd, ParticleSystemRenderMode.HorizontalBillboard,
                loop: false, count: 2, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.42f, lifeMax: 0.42f, sizeMin: 3.65f, sizeMax: 3.65f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -1.8f);
            psRing.transform.localPosition = new Vector3(0f, 0.10f, 0f);
            var emB = psRing.emission;
            emB.SetBursts(new[] { new ParticleSystem.Burst(0f, 1), new ParticleSystem.Burst(0.05f, 1) });
            SetSizeCurve(psRing, new Keyframe(0f, 0.20f), new Keyframe(0.45f, 0.88f), new Keyframe(1f, 1.16f));
            SetAlphaFade(psRing, 1f, 0.30f);

            // Layer 4: High-velocity stretched golden sparks
            var psSparks = CreateParticles(
                root.transform, "Break_Sparks", goldSparkAdd, ParticleSystemRenderMode.Stretch,
                loop: false, count: 38, radius: 0.22f, speedMin: 7.5f, speedMax: 14.8f,
                lifeMin: 0.32f, lifeMax: 0.58f, sizeMin: 0.06f, sizeMax: 0.12f, gravity: 1.45f,
                rotSpeedDeg: 0f, sortingFudge: -2.4f, stretchLength: 3.8f, stretchVel: 0.08f, bounce: 0.4f);
            SetAlphaFade(psSparks, 1f, 0.45f);

            var ringGo = CreateMeshChild(root.transform, "Break_DistortRing", shockRingMesh, distortMat, new Vector3(0f, 0.22f, 0f), new Vector3(72f, 0f, 0f), Vector3.one);
            rig.expandingRing = ringGo.transform;
            rig.ringStartScale = 0.50f;
            rig.ringEndScale = 3.35f;

            CreatePointLightChild(root.transform, "Break_PointLight", new Vector3(0f, 0.7f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildCastPillarPrefab(
            string prefabPath, Mesh pillarMesh, Mesh _, Material pillarMat, Material runeMat, Material sparkMat,
            Material streakMat, Material ringMat)
        {
            var root = new GameObject("Vfx_Hd2dCastPillar");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.55f; rig.meshSweepDuration = 1.45f;
            rig.primaryColor = new Color(0.12f, 0.72f, 1.25f, 1f);
            rig.secondaryColor = new Color(0.02f, 0.18f, 0.72f, 1f);
            rig.lightIntensity = 12f; rig.lightRange = 8.0f; rig.lightDuration = 1.40f;

            var quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            CreateMeshChild(root.transform, "RuneCircle_Floor", quadMesh, runeMat, new Vector3(0f, 0.05f, 0f), new Vector3(90f, 0f, 0f), new Vector3(2.9f, 2.9f, 1f));
            CreateMeshChild(root.transform, "MagicPillar_Outer", pillarMesh, pillarMat, Vector3.zero, Vector3.zero, Vector3.one);
            CreateMeshChild(root.transform, "MagicPillar_InnerCore", pillarMesh, pillarMat, Vector3.zero, new Vector3(0f, 45f, 0f), new Vector3(0.54f, 1.12f, 0.54f));

            var psMotes = CreateParticles(
                root.transform, "Cast_AscendingMotes", sparkMat, ParticleSystemRenderMode.Stretch,
                loop: false, count: 28, radius: 0.85f, speedMin: 2.2f, speedMax: 4.4f,
                lifeMin: 0.75f, lifeMax: 1.25f, sizeMin: 0.07f, sizeMax: 0.14f, gravity: -0.35f,
                rotSpeedDeg: 0f, sortingFudge: -1.5f, stretchLength: 2.8f, stretchVel: 0.06f);
            ConfigureConeShape(psMotes, angleDeg: 10f, radius: 0.85f, rotEuler: new Vector3(-90f, 0f, 0f));
            SetAlphaFade(psMotes, 0.96f, 0.55f);

            // Inward converging ether filaments pulled from outer aura into caster core
            var psConverge = CreateParticles(
                root.transform, "Cast_ConvergeStreaks", streakMat, ParticleSystemRenderMode.Stretch,
                loop: false, count: 44, radius: 2.20f, speedMin: 0.04f, speedMax: 0.10f,
                lifeMin: 0.34f, lifeMax: 0.44f, sizeMin: 0.05f, sizeMax: 0.11f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -2.0f, stretchLength: 3.6f, stretchVel: 0.08f,
                simSpace: ParticleSystemSimulationSpace.Local);
            psConverge.transform.localPosition = new Vector3(0f, 0.95f, 0f);
            ConfigureInwardConverge(psConverge, radiusThickness: 0.14f, radialPull: -5.4f, orbitalY: 4.8f, orbitalZ: 1.8f, noiseStrength: 0.25f);
            SetSizeCurve(psConverge, new Keyframe(0f, 0.12f), new Keyframe(0.22f, 1.0f), new Keyframe(0.84f, 0.52f), new Keyframe(1f, 0.02f));
            SetAlphaPulseFade(psConverge, 0.96f);

            // Contracting horizontal implosion rings around caster core
            var psImplode = CreateParticles(
                root.transform, "Cast_ImplodeRing", ringMat, ParticleSystemRenderMode.HorizontalBillboard,
                loop: false, count: 2, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.34f, lifeMax: 0.34f, sizeMin: 2.65f, sizeMax: 2.65f, gravity: 0f,
                rotSpeedDeg: 35f, sortingFudge: -2.4f, simSpace: ParticleSystemSimulationSpace.Local);
            psImplode.transform.localPosition = new Vector3(0f, 0.92f, 0f);
            var emImplode = psImplode.emission;
            emImplode.SetBursts(new[] { new ParticleSystem.Burst(0f, 1), new ParticleSystem.Burst(0.14f, 1) });
            SetSizeCurve(psImplode, new Keyframe(0f, 1.0f), new Keyframe(0.55f, 0.44f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psImplode, 0.92f);

            CreatePointLightChild(root.transform, "Cast_PointLight", new Vector3(0f, 0.9f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildChargeFirePrefab(string prefabPath, Material softGlowFireMat)
        {
            var root = new GameObject("Vfx_Hd2dChargeFire");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.enablePointLight = false;
            rig.primaryColor = new Color(1.12f, 0.30f, 0.02f, 1f);
            rig.secondaryColor = new Color(0.48f, 0.05f, 0.01f, 1f);

            // Layer 1: Soft luminous amber-orange palm core halo (smooth radial falloff, zero rough noise sponge)
            var psCoreHalo = CreateParticles(
                root.transform, "FireCharge_CoreHalo", softGlowFireMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 8, radius: 0.03f, speedMin: 0.05f, speedMax: 0.14f,
                lifeMin: 0.28f, lifeMax: 0.38f, sizeMin: 0.42f, sizeMax: 0.58f, gravity: 0f,
                rotSpeedDeg: 40f, sortingFudge: 0f, simSpace: ParticleSystemSimulationSpace.Local);
            var coreHaloMain = psCoreHalo.main;
            coreHaloMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.65f, 0.25f, 0.42f), new Color(1f, 0.35f, 0.08f, 0.32f));
            psCoreHalo.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 3) });
            SetSizeCurve(psCoreHalo, new Keyframe(0f, 0.78f), new Keyframe(0.45f, 1.06f), new Keyframe(1f, 0.65f));
            SetAlphaPulseFade(psCoreHalo, 0.48f);

            // Layer 2: Delicate flickering inner flame wisps rising softly from the palm core
            var psWisps = CreateParticles(
                root.transform, "FireCharge_InnerWisps", softGlowFireMat, ParticleSystemRenderMode.Stretch,
                loop: true, count: 18, radius: 0.08f, speedMin: 0.30f, speedMax: 0.70f,
                lifeMin: 0.20f, lifeMax: 0.30f, sizeMin: 0.05f, sizeMax: 0.11f, gravity: -0.90f,
                rotSpeedDeg: 0f, sortingFudge: -1.0f, stretchLength: 1.5f, stretchVel: 0.06f,
                simSpace: ParticleSystemSimulationSpace.Local);
            var wispsMain = psWisps.main;
            wispsMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.65f, 0.85f), new Color(1f, 0.48f, 0.12f, 0.75f));
            psWisps.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 6) });
            SetSizeCurve(psWisps, new Keyframe(0f, 0.4f), new Keyframe(0.3f, 1.0f), new Keyframe(1f, 0.1f));
            SetAlphaPulseFade(psWisps, 0.85f);

            // Layer 3: Fine-grained 360-degree luminous embers / mana dust spiraling gently inward
            var psMotes = CreateParticles(
                root.transform, "FireCharge_FineEmbers", softGlowFireMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 110, radius: 1.85f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.28f, lifeMax: 0.40f, sizeMin: 0.022f, sizeMax: 0.065f, gravity: 0f,
                rotSpeedDeg: 90f, sortingFudge: -1.6f, simSpace: ParticleSystemSimulationSpace.Local);
            var motesMain = psMotes.main;
            motesMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.96f, 0.72f, 0.95f), new Color(1f, 0.45f, 0.10f, 0.85f));
            psMotes.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 38), new ParticleSystem.Burst(0.10f, 24) });
            ConfigureInwardConverge(psMotes, radiusThickness: 0.35f, radialPull: -5.4f, orbitalY: 1.8f, orbitalZ: 0.6f, noiseStrength: 0.28f);
            SetSizeCurve(psMotes, new Keyframe(0f, 0.20f), new Keyframe(0.25f, 1.0f), new Keyframe(0.85f, 0.65f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psMotes, 0.95f);

            // Layer 4: Hair-thin silky light filaments converging from all 360-degree directions
            var psFilaments = CreateParticles(
                root.transform, "FireCharge_FineFilaments", softGlowFireMat, ParticleSystemRenderMode.Stretch,
                loop: true, count: 36, radius: 1.95f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.24f, lifeMax: 0.32f, sizeMin: 0.016f, sizeMax: 0.030f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -1.2f, stretchLength: 2.0f, stretchVel: 0.10f,
                simSpace: ParticleSystemSimulationSpace.Local);
            var filMain = psFilaments.main;
            filMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.88f, 0.55f, 0.80f), new Color(1f, 0.42f, 0.10f, 0.70f));
            psFilaments.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
            ConfigureInwardConverge(psFilaments, radiusThickness: 0.25f, radialPull: -6.8f, orbitalY: 1.2f, orbitalZ: 0.4f, noiseStrength: 0.16f);
            SetSizeCurve(psFilaments, new Keyframe(0f, 0.20f), new Keyframe(0.22f, 1.0f), new Keyframe(0.85f, 0.60f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psFilaments, 0.82f);

            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildChargeWaterPrefab(
            string prefabPath, Material waterBeadMat, Material waterRippleMat, Material softGlowWaterMat)
        {
            var root = new GameObject("Vfx_Hd2dChargeWater");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.enablePointLight = false;
            rig.primaryColor = new Color(0.06f, 0.64f, 0.98f, 1f);
            rig.secondaryColor = new Color(0.02f, 0.18f, 0.56f, 1f);

            // Layer 1: Smooth translucent liquid water globule + soft cyan inner glow
            var psGlobule = CreateParticles(
                root.transform, "WaterCharge_LiquidGlobule", waterBeadMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 8, radius: 0.02f, speedMin: 0.02f, speedMax: 0.06f,
                lifeMin: 0.36f, lifeMax: 0.48f, sizeMin: 0.48f, sizeMax: 0.62f, gravity: 0f,
                rotSpeedDeg: 22f, sortingFudge: -1.8f, simSpace: ParticleSystemSimulationSpace.Local);
            psGlobule.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 3) });
            SetSizeCurve(psGlobule, new Keyframe(0f, 0.82f), new Keyframe(0.45f, 1.05f), new Keyframe(1f, 0.72f));
            SetAlphaFade(psGlobule, 0.90f, 0.52f);

            var psCoreHalo = CreateParticles(
                root.transform, "WaterCharge_CoreHalo", softGlowWaterMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 6, radius: 0.02f, speedMin: 0.02f, speedMax: 0.08f,
                lifeMin: 0.30f, lifeMax: 0.40f, sizeMin: 0.44f, sizeMax: 0.56f, gravity: 0f,
                rotSpeedDeg: 30f, sortingFudge: -1.4f, simSpace: ParticleSystemSimulationSpace.Local);
            var wHaloMain = psCoreHalo.main;
            wHaloMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.68f, 0.95f, 1f, 0.36f), new Color(0.18f, 0.72f, 1f, 0.28f));
            psCoreHalo.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 2) });
            SetAlphaPulseFade(psCoreHalo, 0.38f);

            // Layer 2: Fine-grained 360-degree glistening water mist & micro-droplets spiraling inward
            var psMotes = CreateParticles(
                root.transform, "WaterCharge_FineDroplets", softGlowWaterMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 110, radius: 1.85f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.28f, lifeMax: 0.40f, sizeMin: 0.024f, sizeMax: 0.070f, gravity: 0f,
                rotSpeedDeg: 60f, sortingFudge: -1.2f, simSpace: ParticleSystemSimulationSpace.Local);
            var wMotesMain = psMotes.main;
            wMotesMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.85f, 0.98f, 1f, 0.95f), new Color(0.18f, 0.74f, 1f, 0.85f));
            psMotes.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 38), new ParticleSystem.Burst(0.10f, 24) });
            ConfigureInwardConverge(psMotes, radiusThickness: 0.35f, radialPull: -5.4f, orbitalY: 1.8f, orbitalZ: 0.6f, noiseStrength: 0.22f);
            SetSizeCurve(psMotes, new Keyframe(0f, 0.20f), new Keyframe(0.25f, 1.0f), new Keyframe(0.85f, 0.65f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psMotes, 0.94f);

            // Layer 3: Hair-thin silky liquid filaments converging inward from all directions
            var psFilaments = CreateParticles(
                root.transform, "WaterCharge_FineFilaments", softGlowWaterMat, ParticleSystemRenderMode.Stretch,
                loop: true, count: 36, radius: 1.95f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.24f, lifeMax: 0.32f, sizeMin: 0.016f, sizeMax: 0.032f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -0.8f, stretchLength: 1.9f, stretchVel: 0.10f,
                simSpace: ParticleSystemSimulationSpace.Local);
            var wFilMain = psFilaments.main;
            wFilMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.82f, 0.97f, 1f, 0.82f), new Color(0.15f, 0.70f, 1f, 0.72f));
            psFilaments.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
            ConfigureInwardConverge(psFilaments, radiusThickness: 0.25f, radialPull: -6.8f, orbitalY: 1.2f, orbitalZ: 0.4f, noiseStrength: 0.14f);
            SetSizeCurve(psFilaments, new Keyframe(0f, 0.20f), new Keyframe(0.22f, 1.0f), new Keyframe(0.85f, 0.60f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psFilaments, 0.82f);

            // Layer 4: Subtle contracting ground surface-tension ripple
            var psRipples = CreateParticles(
                root.transform, "WaterCharge_SurfaceRipples", waterRippleMat, ParticleSystemRenderMode.HorizontalBillboard,
                loop: true, count: 2, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.48f, lifeMax: 0.48f, sizeMin: 1.35f, sizeMax: 1.35f, gravity: 0f,
                rotSpeedDeg: 24f, sortingFudge: 0.8f, simSpace: ParticleSystemSimulationSpace.Local);
            psRipples.transform.localPosition = new Vector3(0f, -0.35f, 0f);
            SetSizeCurve(psRipples, new Keyframe(0f, 1.0f), new Keyframe(0.55f, 0.48f), new Keyframe(1f, 0.10f));
            SetAlphaPulseFade(psRipples, 0.75f);

            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildChargeWindPrefab(
            string prefabPath, Mesh bladeArcMesh, Material windBladeMat, Material windLeafMat, Material softGlowWindMat)
        {
            var root = new GameObject("Vfx_Hd2dChargeWind");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.enablePointLight = false;
            rig.primaryColor = new Color(0.10f, 0.86f, 0.44f, 1f);
            rig.secondaryColor = new Color(0.02f, 0.26f, 0.10f, 1f);

            // Layer 1: Crisp hollow swirling cyclone eye driven by 3 tight spinning razor wind blades
            var rotor = new GameObject("WindCharge_Rotor");
            rotor.transform.SetParent(root.transform, false);
            rig.spinTarget = rotor.transform;
            rig.spinEulerPerSec = new Vector3(55f, 720f, 95f);
            CreateMeshChild(rotor.transform, "WindBlade_Inner", bladeArcMesh, windBladeMat, Vector3.zero, new Vector3(24f, 0f, 18f), Vector3.one * 0.44f);
            CreateMeshChild(rotor.transform, "WindBlade_Mid", bladeArcMesh, windBladeMat, Vector3.zero, new Vector3(-32f, 120f, -24f), Vector3.one * 0.62f);
            CreateMeshChild(rotor.transform, "WindBlade_Outer", bladeArcMesh, windBladeMat, Vector3.zero, new Vector3(18f, 240f, 32f), Vector3.one * 0.76f);

            // Layer 2: Fine-grained 360-degree shimmering mint-emerald wind motes spiraling inward
            var psMotes = CreateParticles(
                root.transform, "WindCharge_FineMotes", softGlowWindMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 110, radius: 1.90f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.28f, lifeMax: 0.40f, sizeMin: 0.022f, sizeMax: 0.065f, gravity: 0f,
                rotSpeedDeg: 90f, sortingFudge: -1.4f, simSpace: ParticleSystemSimulationSpace.Local);
            var gMotesMain = psMotes.main;
            gMotesMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.84f, 1f, 0.88f, 0.95f), new Color(0.18f, 0.88f, 0.48f, 0.85f));
            psMotes.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 38), new ParticleSystem.Burst(0.10f, 24) });
            ConfigureInwardConverge(psMotes, radiusThickness: 0.35f, radialPull: -5.6f, orbitalY: 2.6f, orbitalZ: 0.9f, noiseStrength: 0.26f);
            SetSizeCurve(psMotes, new Keyframe(0f, 0.20f), new Keyframe(0.25f, 1.0f), new Keyframe(0.85f, 0.65f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psMotes, 0.94f);

            // Layer 3: Hair-thin silky wind-stream filaments spiraling inward from all directions
            var psFilaments = CreateParticles(
                root.transform, "WindCharge_FineFilaments", softGlowWindMat, ParticleSystemRenderMode.Stretch,
                loop: true, count: 36, radius: 2.00f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.24f, lifeMax: 0.32f, sizeMin: 0.015f, sizeMax: 0.028f, gravity: 0f,
                rotSpeedDeg: 0f, sortingFudge: -1.2f, stretchLength: 2.1f, stretchVel: 0.10f,
                simSpace: ParticleSystemSimulationSpace.Local);
            var gFilMain = psFilaments.main;
            gFilMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.80f, 1f, 0.86f, 0.82f), new Color(0.16f, 0.86f, 0.46f, 0.72f));
            psFilaments.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
            ConfigureInwardConverge(psFilaments, radiusThickness: 0.25f, radialPull: -7.0f, orbitalY: 2.4f, orbitalZ: 0.8f, noiseStrength: 0.16f);
            SetSizeCurve(psFilaments, new Keyframe(0f, 0.20f), new Keyframe(0.22f, 1.0f), new Keyframe(0.85f, 0.60f), new Keyframe(1f, 0.05f));
            SetAlphaPulseFade(psFilaments, 0.82f);

            // Layer 4: Delicate emerald wind-blown leaves rushing inward
            var psLeaves = CreateParticles(
                root.transform, "WindCharge_FlutterLeaves", windLeafMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 18, radius: 1.85f, speedMin: 0f, speedMax: 0f,
                lifeMin: 0.26f, lifeMax: 0.38f, sizeMin: 0.08f, sizeMax: 0.14f, gravity: 0f,
                rotSpeedDeg: 420f, sortingFudge: -0.8f, simSpace: ParticleSystemSimulationSpace.Local);
            psLeaves.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 8) });
            ConfigureInwardConverge(psLeaves, radiusThickness: 0.30f, radialPull: -5.8f, orbitalY: 2.2f, orbitalZ: 0.8f, noiseStrength: 0.22f);
            SetSizeCurve(psLeaves, new Keyframe(0f, 0.24f), new Keyframe(0.22f, 1.0f), new Keyframe(0.84f, 0.68f), new Keyframe(1f, 0.08f));
            SetAlphaPulseFade(psLeaves, 0.94f);

            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildChargeHealPrefab(
            string prefabPath, Material healRuneMat, Material moteMat, Material healPillarMat)
        {
            var root = new GameObject("Vfx_Hd2dChargeHeal");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 2.0f; rig.meshSweepDuration = 2.0f; rig.persistentLoop = true;
            rig.enablePointLight = false;
            rig.primaryColor = new Color(0.22f, 0.96f, 0.44f, 1f);
            rig.secondaryColor = new Color(0.06f, 0.38f, 0.14f, 1f);

            // Serene slow-rotating blessing rune + gentle ascending healing light motes
            var psSigil = CreateParticles(
                root.transform, "HealCharge_BlessingSigil", healRuneMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 1, radius: 0.01f, speedMin: 0f, speedMax: 0f,
                lifeMin: 1.02f, lifeMax: 1.02f, sizeMin: 1.38f, sizeMax: 1.38f, gravity: 0f,
                rotSpeedDeg: 32f, sortingFudge: 1.4f, simSpace: ParticleSystemSimulationSpace.Local);
            var sigEm = psSigil.emission;
            sigEm.rateOverTime = 0f;
            sigEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            SetAlphaPulseFade(psSigil, 0.86f);

            var psMotes = CreateParticles(
                root.transform, "HealCharge_WarmMotes", moteMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 32, radius: 0.95f, speedMin: 0.2f, speedMax: 0.5f,
                lifeMin: 0.55f, lifeMax: 0.85f, sizeMin: 0.12f, sizeMax: 0.24f, gravity: -0.55f,
                rotSpeedDeg: 90f, sortingFudge: -1.4f, simSpace: ParticleSystemSimulationSpace.Local);
            ConfigureInwardConverge(psMotes, radiusThickness: 0.45f, radialPull: -1.1f, orbitalY: 1.8f, orbitalZ: 0.5f, noiseStrength: 0.35f);
            SetAlphaPulseFade(psMotes, 0.95f);

            var psHeart = CreateParticles(
                root.transform, "HealCharge_SoftHeart", healPillarMat, ParticleSystemRenderMode.Billboard,
                loop: true, count: 16, radius: 0.06f, speedMin: 0.1f, speedMax: 0.3f,
                lifeMin: 0.32f, lifeMax: 0.48f, sizeMin: 0.36f, sizeMax: 0.52f, gravity: -0.2f,
                rotSpeedDeg: 60f, sortingFudge: -2.0f, simSpace: ParticleSystemSimulationSpace.Local);
            SetAlphaFade(psHeart, 0.92f, 0.50f);

            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildBoostAuraPrefab(
            string prefabPath, Mesh pillarMesh, Mesh shockRingMesh, Material pillarMat, Material runeMat, Material sparkMat, Material distortMat)
        {
            var root = new GameObject("Vfx_Hd2dBoostAura");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.25f; rig.meshSweepDuration = 0.95f;
            rig.primaryColor = new Color(1.25f, 0.78f, 0.08f, 1f);
            rig.secondaryColor = new Color(0.45f, 0.16f, 0.02f, 1f);
            rig.lightIntensity = 16f; rig.lightRange = 8.5f; rig.lightDuration = 1.10f;

            var quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            CreateMeshChild(root.transform, "BoostRune_Floor", quadMesh, runeMat, new Vector3(0f, 0.05f, 0f), new Vector3(90f, 0f, 0f), new Vector3(3.1f, 3.1f, 1f));
            CreateMeshChild(root.transform, "BoostPillar_Outer", pillarMesh, pillarMat, Vector3.zero, Vector3.zero, new Vector3(1.1f, 1.25f, 1.1f));

            var psMotes = CreateParticles(
                root.transform, "Boost_RisingSparks", sparkMat, ParticleSystemRenderMode.Stretch,
                loop: false, count: 30, radius: 0.75f, speedMin: 3.4f, speedMax: 6.4f,
                lifeMin: 0.55f, lifeMax: 0.95f, sizeMin: 0.08f, sizeMax: 0.15f, gravity: -0.45f,
                rotSpeedDeg: 0f, sortingFudge: -1.8f, stretchLength: 3.0f, stretchVel: 0.07f);
            ConfigureConeShape(psMotes, angleDeg: 14f, radius: 0.75f, rotEuler: new Vector3(-90f, 0f, 0f));
            SetAlphaFade(psMotes, 1f, 0.50f);

            var ringGo = CreateMeshChild(root.transform, "BoostDistort_Ring", shockRingMesh, distortMat, new Vector3(0f, 0.14f, 0f), new Vector3(88f, 0f, 0f), Vector3.one);
            rig.expandingRing = ringGo.transform;
            rig.ringStartScale = 0.40f;
            rig.ringEndScale = 2.45f;

            CreatePointLightChild(root.transform, "Boost_PointLight", new Vector3(0f, 0.9f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildHealGracePrefab(
            string prefabPath, Mesh healRingMesh, Material healPillarMat, Material healRuneMat, Material sparkMat)
        {
            var root = new GameObject("Vfx_Hd2dHealGrace");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.40f; rig.meshSweepDuration = 1.15f;
            rig.primaryColor = new Color(0.16f, 0.95f, 0.38f, 1f);
            rig.secondaryColor = new Color(0.02f, 0.26f, 0.10f, 1f);
            rig.lightIntensity = 14f; rig.lightRange = 7.5f; rig.lightDuration = 1.10f;

            var quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            CreateMeshChild(root.transform, "BlessingRune_Floor", quadMesh, healRuneMat, new Vector3(0f, 0.05f, 0f), new Vector3(90f, 0f, 0f), new Vector3(2.6f, 2.6f, 1f));
            CreateMeshChild(root.transform, "HealChalice_Aura", healRingMesh, healPillarMat, Vector3.zero, Vector3.zero, Vector3.one);

            var psPlume = CreateParticles(
                root.transform, "Heal_RisingMotes", sparkMat, ParticleSystemRenderMode.Billboard,
                loop: false, count: 26, radius: 0.72f, speedMin: 1.6f, speedMax: 3.2f,
                lifeMin: 0.70f, lifeMax: 1.15f, sizeMin: 0.12f, sizeMax: 0.22f, gravity: -0.25f,
                rotSpeedDeg: 90f, sortingFudge: -1.2f);
            ConfigureConeShape(psPlume, angleDeg: 10f, radius: 0.72f, rotEuler: new Vector3(-90f, 0f, 0f));
            SetSizeCurve(psPlume, new Keyframe(0f, 0.45f), new Keyframe(0.35f, 1.0f), new Keyframe(1f, 0.15f));
            SetAlphaFade(psPlume, 0.96f, 0.55f);

            CreatePointLightChild(root.transform, "Heal_PointLight", new Vector3(0f, 0.85f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        static GameObject BuildDarkMiasmaPrefab(
            string prefabPath, Mesh vortexConeMesh, Material miasmaMat, Material swirlMat, Material runeMat)
        {
            var root = new GameObject("Vfx_Hd2dDarkMiasma");
            var rig = root.AddComponent<EchoVfxRig>();
            rig.duration = 1.15f; rig.meshSweepDuration = 0.82f;
            rig.primaryColor = new Color(0.85f, 0.14f, 1.18f, 1f);
            rig.secondaryColor = new Color(0.14f, 0.01f, 0.32f, 1f);
            rig.lightIntensity = 13f; rig.lightRange = 7.0f; rig.lightDuration = 0.85f;

            var quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            CreateMeshChild(root.transform, "CursedRune_Floor", quadMesh, runeMat, new Vector3(0f, 0.05f, 0f), new Vector3(90f, 0f, 0f), new Vector3(2.2f, 2.2f, 1f));

            var spinRoot = new GameObject("Miasma_Swirl");
            spinRoot.transform.SetParent(root.transform, false);
            rig.spinTarget = spinRoot.transform;
            rig.spinEulerPerSec = new Vector3(0f, -340f, 0f);
            CreateMeshChild(spinRoot.transform, "Miasma_Funnel", vortexConeMesh, swirlMat, Vector3.zero, Vector3.zero, new Vector3(0.75f, 0.72f, 0.75f));

            var psClouds = CreateParticles(
                root.transform, "Dark_MiasmaClouds", miasmaMat, ParticleSystemRenderMode.Billboard,
                loop: false, count: 22, radius: 0.35f, speedMin: 1.8f, speedMax: 3.8f,
                lifeMin: 0.45f, lifeMax: 0.72f, sizeMin: 0.56f, sizeMax: 0.94f, gravity: -0.45f,
                rotSpeedDeg: 180f, sortingFudge: 0f);
            SetSizeCurve(psClouds, new Keyframe(0f, 0.70f), new Keyframe(0.35f, 1.10f), new Keyframe(1f, 0.32f));
            SetAlphaFade(psClouds, 0.96f, 0.50f);

            CreatePointLightChild(root.transform, "Dark_PointLight", new Vector3(0f, 0.7f, 0f), rig.lightRange);
            return SaveAndDestroy(root, prefabPath);
        }

        // ========================================================================================
        // Reusable Layer Helpers
        // ========================================================================================

        static GameObject CreateMeshChild(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localEuler, Vector3 localScale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        static ParticleSystem CreateParticles(
            Transform parent, string name, Material mat, ParticleSystemRenderMode renderMode,
            bool loop, int count, float radius, float speedMin, float speedMax,
            float lifeMin, float lifeMax, float sizeMin, float sizeMax, float gravity,
            float rotSpeedDeg, float sortingFudge, float stretchLength = 2.4f, float stretchVel = 0.06f, float bounce = 0f,
            ParticleSystemSimulationSpace simSpace = ParticleSystemSimulationSpace.World)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var m = ps.main;
            m.loop = loop;
            m.duration = loop ? 1.0f : Mathf.Max(0.25f, lifeMax);
            m.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            m.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            m.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = Color.white;
            m.gravityModifier = gravity;
            m.simulationSpace = simSpace;
            m.maxParticles = 240;

            var em = ps.emission;
            if (loop) { em.rateOverTime = count; }
            else { em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) }); }

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = Mathf.Max(0.01f, radius);

            if (rotSpeedDeg > 0.1f)
            {
                var rot = ps.rotationOverLifetime;
                rot.enabled = true;
                rot.z = new ParticleSystem.MinMaxCurve(-rotSpeedDeg * Mathf.Deg2Rad, rotSpeedDeg * Mathf.Deg2Rad);
            }

            if (bounce > 0.05f)
            {
                var coll = ps.collision;
                coll.enabled = true;
                coll.type = ParticleSystemCollisionType.World;
                coll.mode = ParticleSystemCollisionMode.Collision3D;
                coll.bounce = bounce;
                coll.dampen = 0.32f;
            }

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.renderMode = renderMode;
            pr.sortingFudge = sortingFudge;
            if (renderMode == ParticleSystemRenderMode.Stretch)
            {
                pr.lengthScale = stretchLength;
                pr.velocityScale = stretchVel;
            }
            return ps;
        }

        static void ConfigureConeShape(ParticleSystem ps, float angleDeg, float radius, Vector3 rotEuler)
        {
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = angleDeg;
            sh.radius = radius;
            sh.rotation = rotEuler;
        }

        static void ConfigureHemisphereShape(ParticleSystem ps, float radius)
        {
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Hemisphere;
            sh.radius = radius;
        }

        static void ConfigureInwardConverge(
            ParticleSystem ps, float radiusThickness, float radialPull, float orbitalY, float orbitalZ, float noiseStrength)
        {
            var sh = ps.shape;
            sh.radiusThickness = radiusThickness;
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.radial = new ParticleSystem.MinMaxCurve(radialPull);
            vel.orbitalY = new ParticleSystem.MinMaxCurve(orbitalY);
            vel.orbitalZ = new ParticleSystem.MinMaxCurve(orbitalZ);
            if (noiseStrength > 0.01f)
            {
                var nz = ps.noise;
                nz.enabled = true;
                nz.strength = noiseStrength;
                nz.frequency = 1.2f;
            }
        }

        static void SetDrag(ParticleSystem ps, float drag)
        {
            var lv = ps.limitVelocityOverLifetime;
            lv.enabled = true;
            lv.drag = drag;
            lv.multiplyDragByParticleVelocity = false;
        }

        static void SetSizeCurve(ParticleSystem ps, params Keyframe[] keys)
        {
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(keys));
        }

        static void SetAlphaFade(ParticleSystem ps, float startAlpha, float midTime)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(startAlpha, 0f), new GradientAlphaKey(startAlpha * 0.92f, midTime), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }

        static void SetAlphaPulseFade(ParticleSystem ps, float peakAlpha)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(peakAlpha, 0.14f),
                    new GradientAlphaKey(peakAlpha, 0.84f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = g;
        }

        static void AddTrail(GameObject root, Material trailMat, float time, float startWidth, float endWidth)
        {
            var trail = root.AddComponent<TrailRenderer>();
            trail.time = time;
            trail.minVertexDistance = 0.06f;
            trail.startWidth = startWidth;
            trail.endWidth = endWidth;
            trail.sharedMaterial = trailMat;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.98f, 0f), new GradientAlphaKey(0.65f, 0.55f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = grad;
        }

        static void CreatePointLightChild(Transform parent, string name, Vector3 localPos, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.Auto;
            light.range = range;
            light.intensity = 0f;
        }

        static GameObject SaveAndDestroy(GameObject root, string prefabPath)
        {
            var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        static void UpsertPreset(
            string path,
            GameObject prefab,
            bool overrideColors,
            Color primary,
            Color secondary,
            float hdr,
            float scale,
            float speed,
            float lightIntensity,
            float lightRange,
            float lightDuration,
            float hitStop,
            float impulse,
            string audioId)
        {
            var preset = AssetDatabase.LoadAssetAtPath<EchoVfxPreset>(path);
            if (!preset)
            {
                preset = ScriptableObject.CreateInstance<EchoVfxPreset>();
                AssetDatabase.CreateAsset(preset, path);
            }
            preset.prefab = prefab;
            preset.overrideColors = overrideColors;
            preset.primaryColor = primary;
            preset.secondaryColor = secondary;
            preset.hdrIntensity = hdr;
            preset.scale = scale;
            preset.speed = speed;
            preset.lightIntensity = lightIntensity;
            preset.lightRange = lightRange;
            preset.lightDuration = lightDuration;
            preset.hitStopSeconds = hitStop;
            preset.cameraImpulse = impulse;
            preset.audioId = audioId;
            preset.pixelAccentFx = null;
            EditorUtility.SetDirty(preset);
        }
    }
}
