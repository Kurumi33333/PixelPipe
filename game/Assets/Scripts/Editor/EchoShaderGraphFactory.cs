using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>
    /// Builds genuine URP Shader Graph assets (.shadergraph) from Unity's official Cross-Pipeline Unlit template
    /// so every 3D combat VFX material can be opened and visually customized in the Shader Graph node editor.
    /// </summary>
    internal static class EchoShaderGraphFactory
    {
        public const string ShaderDir = "Assets/Echo/Vfx/Shaders";
        const string UnlitTemplatePath = "Packages/com.unity.shadergraph/GraphTemplates/Cross Pipeline/Unlit Simple.shadergraph";

        static readonly Assembly SgAsm = Assembly.Load("Unity.ShaderGraph.Editor");
        static readonly Assembly UrpEdAsm = Assembly.Load("Unity.RenderPipelines.Universal.Editor");

        static readonly Type GraphDataT = SgAsm.GetType("UnityEditor.ShaderGraph.GraphData");
        static readonly Type FileUtilT = SgAsm.GetType("UnityEditor.ShaderGraph.FileUtilities");
        static readonly Type PropertyNodeT = SgAsm.GetType("UnityEditor.ShaderGraph.PropertyNode");
        static readonly Type ColorPropT = SgAsm.GetType("UnityEditor.ShaderGraph.Internal.ColorShaderProperty");
        static readonly Type FloatPropT = SgAsm.GetType("UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty");
        static readonly Type TexPropT = SgAsm.GetType("UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty");
        static readonly Type UniversalTargetT = UrpEdAsm.GetType("UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget");

        public static void BuildAll(
            Texture2D softSpark,
            Texture2D runeCircle,
            Texture2D slashNoise,
            Texture2D shockRipple,
            out Shader slashShader,
            out Shader pillarShader,
            out Shader runeShader,
            out Shader distortionShader)
        {
            EchoVfxTextureAndMeshGen.EnsureDir(ShaderDir);

            slashShader = BuildSlashShader($"{ShaderDir}/SG_EchoEnergySlash.shadergraph", slashNoise);
            pillarShader = BuildPillarShader($"{ShaderDir}/SG_EchoMagicPillar.shadergraph", slashNoise);
            runeShader = BuildRuneShader($"{ShaderDir}/SG_EchoRuneDecal.shadergraph", runeCircle);
            distortionShader = BuildDistortionShader($"{ShaderDir}/SG_EchoDistortionWave.shadergraph", shockRipple);
        }

        public static Shader BuildVolumetricOrbShaderAsset(Texture2D slashNoise)
        {
            EchoVfxTextureAndMeshGen.EnsureDir(ShaderDir);
            return BuildVolumetricOrbShader($"{ShaderDir}/SG_EchoVolumetricOrb.shadergraph", slashNoise);
        }

        static Shader BuildSlashShader(string assetPath, Texture2D slashNoise)
        {
            var g = LoadTemplate(additive: false, doubleSided: true);
            var cPrimary = AddColorProp(g, "Primary Color", "_BaseColor", new Color(2.4f, 1.5f, 0.35f, 1f));
            var cSecondary = AddColorProp(g, "Secondary Color", "_SecondaryColor", new Color(1.4f, 0.45f, 0.12f, 1f));
            var texMain = AddTexProp(g, "Noise Texture", "_MainTex", slashNoise);
            var pIntensity = AddFloatProp(g, "Intensity", "_Intensity", 1.8f);
            var pSpeed = AddFloatProp(g, "Scroll Speed", "_Speed", 2.8f);
            var pProgress = AddFloatProp(g, "Sweep Progress", "_Progress", 0.35f, 0f, 1f);

            var nUv = AddNode(g, "UnityEditor.ShaderGraph.UVNode", new Vector2(-1150, 0));
            var nSplitUv = AddNode(g, "UnityEditor.ShaderGraph.SplitNode", new Vector2(-950, 180));
            Connect(g, nUv, "Out", nSplitUv, "In");

            // Scroll U along the curved arc length.
            var nTime = AddNode(g, "UnityEditor.ShaderGraph.TimeNode", new Vector2(-1150, -240));
            var nSpd = AddPropNode(g, pSpeed, new Vector2(-1150, -340));
            var nTimeSpd = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-940, -280));
            Connect(g, nTime, "Time", nTimeSpd, "A");
            Connect(g, nSpd, "Out", nTimeSpd, "B");

            var nVecTime = AddNode(g, "UnityEditor.ShaderGraph.CombineNode", new Vector2(-760, -260));
            Connect(g, nTimeSpd, "Out", nVecTime, "R");

            var nTile = AddNode(g, "UnityEditor.ShaderGraph.TilingAndOffsetNode", new Vector2(-580, -140));
            Connect(g, nUv, "Out", nTile, "UV");
            SetSlotVector2(nTile, "Tiling", new Vector2(1.4f, 1f));
            Connect(g, nVecTime, "RGBA", nTile, "Offset");

            var nTexNode = AddPropNode(g, texMain, new Vector2(-580, -320));
            var nSample = AddNode(g, "UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-340, -180));
            Connect(g, nTexNode, "Out", nSample, "Texture");
            Connect(g, nTile, "Out", nSample, "UV");

            // Radial blade edge mask across V: sharpen leading outer edge and soft inner trail.
            var nOneMinusV = AddNode(g, "UnityEditor.ShaderGraph.OneMinusNode", new Vector2(-720, 120));
            Connect(g, nSplitUv, "G", nOneMinusV, "In");
            var nEdgeFade = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-520, 100));
            SetSlotFloat(nEdgeFade, "Edge1", 0.0f);
            SetSlotFloat(nEdgeFade, "Edge2", 0.42f);
            Connect(g, nSplitUv, "G", nEdgeFade, "In");
            var nOuterFade = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-520, 260));
            SetSlotFloat(nOuterFade, "Edge1", 0.0f);
            SetSlotFloat(nOuterFade, "Edge2", 0.14f);
            Connect(g, nOneMinusV, "Out", nOuterFade, "In");
            var nRadialMask = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-300, 160));
            Connect(g, nEdgeFade, "Out", nRadialMask, "A");
            Connect(g, nOuterFade, "Out", nRadialMask, "B");

            // Traveling sweep window along U controlled by _Progress (0..1).
            var nProg = AddPropNode(g, pProgress, new Vector2(-950, 440));
            // Keep arc active across sweep head: leadMask = 1 - Smoothstep(0, 0.14, U - (Progress*1.35))
            var nProgScale = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-770, 540));
            Connect(g, nProg, "Out", nProgScale, "A");
            SetSlotFloat(nProgScale, "B", 1.35f);
            var nUminusP = AddNode(g, "UnityEditor.ShaderGraph.SubtractNode", new Vector2(-580, 520));
            Connect(g, nSplitUv, "R", nUminusP, "A");
            Connect(g, nProgScale, "Out", nUminusP, "B");
            var nHeadClip = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-410, 520));
            SetSlotFloat(nHeadClip, "Edge1", 0.0f);
            SetSlotFloat(nHeadClip, "Edge2", 0.12f);
            Connect(g, nUminusP, "Out", nHeadClip, "In");
            var nHeadMask = AddNode(g, "UnityEditor.ShaderGraph.OneMinusNode", new Vector2(-240, 520));
            Connect(g, nHeadClip, "Out", nHeadMask, "In");

            // Tail dissolve as Progress approaches 1.
            var nTailThresh = AddNode(g, "UnityEditor.ShaderGraph.SubtractNode", new Vector2(-580, 680));
            Connect(g, nProgScale, "Out", nTailThresh, "A");
            SetSlotFloat(nTailThresh, "B", 0.35f);
            var nTailDelta = AddNode(g, "UnityEditor.ShaderGraph.SubtractNode", new Vector2(-410, 680));
            Connect(g, nSplitUv, "R", nTailDelta, "A");
            Connect(g, nTailThresh, "Out", nTailDelta, "B");
            var nTailMask = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-240, 680));
            SetSlotFloat(nTailMask, "Edge1", 0.0f);
            SetSlotFloat(nTailMask, "Edge2", 0.48f);
            Connect(g, nTailDelta, "Out", nTailMask, "In");

            var nSweepMask = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-70, 580));
            Connect(g, nHeadMask, "Out", nSweepMask, "A");
            Connect(g, nTailMask, "Out", nSweepMask, "B");

            var nVtxCol = AddNode(g, "UnityEditor.ShaderGraph.VertexColorNode", new Vector2(-340, 320));
            var nVtxSplit = AddNode(g, "UnityEditor.ShaderGraph.SplitNode", new Vector2(-170, 320));
            Connect(g, nVtxCol, "Out", nVtxSplit, "In");

            var nGeoAlpha = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(80, 320));
            Connect(g, nRadialMask, "Out", nGeoAlpha, "A");
            Connect(g, nVtxSplit, "A", nGeoAlpha, "B");

            var nSweepGeo = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(220, 420));
            Connect(g, nGeoAlpha, "Out", nSweepGeo, "A");
            Connect(g, nSweepMask, "Out", nSweepGeo, "B");

            var nAlphaRaw = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(390, 260));
            Connect(g, nSweepGeo, "Out", nAlphaRaw, "A");
            Connect(g, nSample, "R", nAlphaRaw, "B");

            var nAlphaBoost = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(490, 260));
            Connect(g, nAlphaRaw, "Out", nAlphaBoost, "A");
            SetSlotFloat(nAlphaBoost, "B", 2.8f);

            var nSaturateAlpha = AddNode(g, "UnityEditor.ShaderGraph.SaturateNode", new Vector2(610, 260));
            Connect(g, nAlphaBoost, "Out", nSaturateAlpha, "In");

            var nColA = AddPropNode(g, cSecondary, new Vector2(-80, -340));
            var nColB = AddPropNode(g, cPrimary, new Vector2(-80, -220));
            var nColLerp = AddNode(g, "UnityEditor.ShaderGraph.LerpNode", new Vector2(180, -220));
            Connect(g, nColA, "Out", nColLerp, "A");
            Connect(g, nColB, "Out", nColLerp, "B");
            Connect(g, nSample, "R", nColLerp, "T");

            var nInt = AddPropNode(g, pIntensity, new Vector2(180, -60));
            var nHdrCol = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(390, -140));
            Connect(g, nColLerp, "Out", nHdrCol, "A");
            Connect(g, nInt, "Out", nHdrCol, "B");

            var bBase = FindFragmentBlock(g, "BaseColor");
            var bAlpha = FindFragmentBlock(g, "Alpha");
            Connect(g, nHdrCol, "Out", bBase, "BaseColor");
            Connect(g, nSaturateAlpha, "Out", bAlpha, "Alpha");

            return SaveGraph(g, assetPath);
        }

        static Shader BuildPillarShader(string assetPath, Texture2D slashNoise)
        {
            var g = LoadTemplate(additive: false, doubleSided: true);
            var cPrimary = AddColorProp(g, "Primary Color", "_BaseColor", new Color(0.65f, 1.9f, 2.6f, 1f));
            var cSecondary = AddColorProp(g, "Secondary Color", "_SecondaryColor", new Color(0.25f, 0.85f, 2.0f, 1f));
            var texMain = AddTexProp(g, "Beam Noise", "_MainTex", slashNoise);
            var pIntensity = AddFloatProp(g, "Intensity", "_Intensity", 1.5f);
            var pSpeed = AddFloatProp(g, "Rise Speed", "_Speed", 1.15f);
            var pFresnel = AddFloatProp(g, "Edge Softness", "_FresnelPower", 1.4f);

            var nUv = AddNode(g, "UnityEditor.ShaderGraph.UVNode", new Vector2(-1050, 0));
            var nTime = AddNode(g, "UnityEditor.ShaderGraph.TimeNode", new Vector2(-1050, -220));
            var nSpd = AddPropNode(g, pSpeed, new Vector2(-1050, -320));
            var nTimeSpd = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-840, -260));
            Connect(g, nTime, "Time", nTimeSpd, "A");
            Connect(g, nSpd, "Out", nTimeSpd, "B");

            var nNegTime = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-680, -260));
            Connect(g, nTimeSpd, "Out", nNegTime, "A");
            SetSlotFloat(nNegTime, "B", -1f);

            var nVec = AddNode(g, "UnityEditor.ShaderGraph.CombineNode", new Vector2(-520, -260));
            Connect(g, nNegTime, "Out", nVec, "G");

            var nTile = AddNode(g, "UnityEditor.ShaderGraph.TilingAndOffsetNode", new Vector2(-340, -80));
            Connect(g, nUv, "Out", nTile, "UV");
            SetSlotVector2(nTile, "Tiling", new Vector2(2f, 0.7f));
            Connect(g, nVec, "RGBA", nTile, "Offset");

            var nTexNode = AddPropNode(g, texMain, new Vector2(-340, -280));
            var nSample = AddNode(g, "UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-100, -140));
            Connect(g, nTexNode, "Out", nSample, "Texture");
            Connect(g, nTile, "Out", nSample, "UV");

            // Cylinder silhouette softness: fade glancing edges via (1 - Fresnel).
            var nPow = AddPropNode(g, pFresnel, new Vector2(-420, 260));
            var nFresnel = AddNode(g, "UnityEditor.ShaderGraph.FresnelNode", new Vector2(-240, 220));
            Connect(g, nPow, "Out", nFresnel, "Power");
            var nOneMinusFr = AddNode(g, "UnityEditor.ShaderGraph.OneMinusNode", new Vector2(-60, 220));
            Connect(g, nFresnel, "Out", nOneMinusFr, "In");

            var nVtxCol = AddNode(g, "UnityEditor.ShaderGraph.VertexColorNode", new Vector2(-240, 380));
            var nVtxSplit = AddNode(g, "UnityEditor.ShaderGraph.SplitNode", new Vector2(-60, 380));
            Connect(g, nVtxCol, "Out", nVtxSplit, "In");

            var nSilhouetteAlpha = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(140, 280));
            Connect(g, nOneMinusFr, "Out", nSilhouetteAlpha, "A");
            Connect(g, nVtxSplit, "A", nSilhouetteAlpha, "B");

            var nRibbonMask = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(180, 140));
            SetSlotFloat(nRibbonMask, "Edge1", 0.24f);
            SetSlotFloat(nRibbonMask, "Edge2", 0.64f);
            Connect(g, nSample, "G", nRibbonMask, "In");

            var nTexBlend = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(360, 180));
            Connect(g, nSilhouetteAlpha, "Out", nTexBlend, "A");
            Connect(g, nRibbonMask, "Out", nTexBlend, "B");

            var nAlphaBoost = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(490, 180));
            Connect(g, nTexBlend, "Out", nAlphaBoost, "A");
            SetSlotFloat(nAlphaBoost, "B", 1.55f);

            var nSatAlpha = AddNode(g, "UnityEditor.ShaderGraph.SaturateNode", new Vector2(620, 180));
            Connect(g, nAlphaBoost, "Out", nSatAlpha, "In");

            // Deep saturated ribbon body -> bright HDR core streaks.
            var nColA = AddPropNode(g, cSecondary, new Vector2(-180, -340));
            var nColADeep = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-20, -340));
            Connect(g, nColA, "Out", nColADeep, "A");
            SetSlotFloat(nColADeep, "B", 0.6f);

            var nColB = AddPropNode(g, cPrimary, new Vector2(-180, -220));
            var nVeinT = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-20, -140));
            SetSlotFloat(nVeinT, "Edge1", 0.38f);
            SetSlotFloat(nVeinT, "Edge2", 0.82f);
            Connect(g, nSample, "R", nVeinT, "In");

            var nLerp = AddNode(g, "UnityEditor.ShaderGraph.LerpNode", new Vector2(180, -240));
            Connect(g, nColADeep, "Out", nLerp, "A");
            Connect(g, nColB, "Out", nLerp, "B");
            Connect(g, nVeinT, "Out", nLerp, "T");

            var nInt = AddPropNode(g, pIntensity, new Vector2(180, -80));
            var nHdr = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(380, -160));
            Connect(g, nLerp, "Out", nHdr, "A");
            Connect(g, nInt, "Out", nHdr, "B");

            Connect(g, nHdr, "Out", FindFragmentBlock(g, "BaseColor"), "BaseColor");
            Connect(g, nSatAlpha, "Out", FindFragmentBlock(g, "Alpha"), "Alpha");
            return SaveGraph(g, assetPath);
        }

        static Shader BuildRuneShader(string assetPath, Texture2D runeCircle)
        {
            var g = LoadTemplate(additive: false, doubleSided: false);
            var cPrimary = AddColorProp(g, "Rune Color", "_BaseColor", new Color(0.65f, 2.0f, 2.8f, 1f));
            var texMain = AddTexProp(g, "Rune Circle", "_MainTex", runeCircle);
            var pIntensity = AddFloatProp(g, "Intensity", "_Intensity", 1.9f);
            var pSpeed = AddFloatProp(g, "Spin Speed", "_Speed", 0.55f);

            var nUv = AddNode(g, "UnityEditor.ShaderGraph.UVNode", new Vector2(-900, 0));
            var nTime = AddNode(g, "UnityEditor.ShaderGraph.TimeNode", new Vector2(-900, 180));
            var nSpd = AddPropNode(g, pSpeed, new Vector2(-900, 280));
            var nAng = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-700, 220));
            Connect(g, nTime, "Time", nAng, "A");
            Connect(g, nSpd, "Out", nAng, "B");

            var nRotate = AddNode(g, "UnityEditor.ShaderGraph.RotateNode", new Vector2(-480, 60));
            Connect(g, nUv, "Out", nRotate, "UV");
            SetSlotVector2(nRotate, "Center", new Vector2(0.5f, 0.5f));
            Connect(g, nAng, "Out", nRotate, "Rotation");

            var nTexNode = AddPropNode(g, texMain, new Vector2(-480, -160));
            var nSample = AddNode(g, "UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-220, -40));
            Connect(g, nTexNode, "Out", nSample, "Texture");
            Connect(g, nRotate, "Out", nSample, "UV");

            var nCol = AddPropNode(g, cPrimary, new Vector2(-220, -240));
            var nInt = AddPropNode(g, pIntensity, new Vector2(-220, -150));
            var nHdr = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(60, -180));
            Connect(g, nCol, "Out", nHdr, "A");
            Connect(g, nInt, "Out", nHdr, "B");

            Connect(g, nHdr, "Out", FindFragmentBlock(g, "BaseColor"), "BaseColor");
            Connect(g, nSample, "A", FindFragmentBlock(g, "Alpha"), "Alpha");
            return SaveGraph(g, assetPath);
        }

        static Shader BuildDistortionShader(string assetPath, Texture2D shockRipple)
        {
            var g = LoadTemplate(additive: false, doubleSided: true);
            var cPrimary = AddColorProp(g, "Rim Glow Color", "_BaseColor", new Color(2.8f, 2.2f, 0.9f, 1f));
            var texNorm = AddTexProp(g, "Ripple Map", "_MainTex", shockRipple);
            var pDistort = AddFloatProp(g, "Refraction Strength", "_Intensity", 0.105f);
            var pSpeed = AddFloatProp(g, "Ripple Flow Speed", "_Speed", 1.6f);
            var pProgress = AddFloatProp(g, "Wave Progress", "_Progress", 0.35f, 0f, 1f);

            var nUv = AddNode(g, "UnityEditor.ShaderGraph.UVNode", new Vector2(-1280, -60));
            var nTime = AddNode(g, "UnityEditor.ShaderGraph.TimeNode", new Vector2(-1280, -240));
            var nSpd = AddPropNode(g, pSpeed, new Vector2(-1280, -340));
            var nTimeSpd = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-1080, -280));
            Connect(g, nTime, "Time", nTimeSpd, "A");
            Connect(g, nSpd, "Out", nTimeSpd, "B");
            var nVecTime = AddNode(g, "UnityEditor.ShaderGraph.CombineNode", new Vector2(-920, -260));
            Connect(g, nTimeSpd, "Out", nVecTime, "R");
            Connect(g, nTimeSpd, "Out", nVecTime, "G");
            var nTile = AddNode(g, "UnityEditor.ShaderGraph.TilingAndOffsetNode", new Vector2(-780, -140));
            Connect(g, nUv, "Out", nTile, "UV");
            SetSlotVector2(nTile, "Tiling", new Vector2(1f, 1f));
            Connect(g, nVecTime, "RGBA", nTile, "Offset");

            var nTexNode = AddPropNode(g, texNorm, new Vector2(-780, -320));
            var nSample = AddNode(g, "UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-560, -120));
            Connect(g, nTexNode, "Out", nSample, "Texture");
            Connect(g, nTile, "Out", nSample, "UV");

            // Center XY normal around 0 and scale by Refraction * (1 - Progress).
            var nSubHalf = AddNode(g, "UnityEditor.ShaderGraph.SubtractNode", new Vector2(-460, -120));
            Connect(g, nSample, "RGBA", nSubHalf, "A");
            SetSlotFloat(nSubHalf, "B", 0.5f);

            var nProg = AddPropNode(g, pProgress, new Vector2(-950, 260));
            var nFade = AddNode(g, "UnityEditor.ShaderGraph.OneMinusNode", new Vector2(-740, 260));
            Connect(g, nProg, "Out", nFade, "In");

            var nDist = AddPropNode(g, pDistort, new Vector2(-740, 140));
            var nDistFade = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-500, 180));
            Connect(g, nDist, "Out", nDistFade, "A");
            Connect(g, nFade, "Out", nDistFade, "B");

            var nOffset = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-280, -40));
            Connect(g, nSubHalf, "Out", nOffset, "A");
            Connect(g, nDistFade, "Out", nOffset, "B");

            var nScrPos = AddNode(g, "UnityEditor.ShaderGraph.ScreenPositionNode", new Vector2(-280, -240));
            var nScrDistorted = AddNode(g, "UnityEditor.ShaderGraph.AddNode", new Vector2(-80, -160));
            Connect(g, nScrPos, "Out", nScrDistorted, "A");
            Connect(g, nOffset, "Out", nScrDistorted, "B");

            var nSceneColor = AddNode(g, "UnityEditor.ShaderGraph.SceneColorNode", new Vector2(120, -160));
            Connect(g, nScrDistorted, "Out", nSceneColor, "UV");

            // Add golden/elemental shock rim flash.
            var nRimCol = AddPropNode(g, cPrimary, new Vector2(-80, 120));
            var nVtx = AddNode(g, "UnityEditor.ShaderGraph.VertexColorNode", new Vector2(-460, 360));
            var nVtxSplit = AddNode(g, "UnityEditor.ShaderGraph.SplitNode", new Vector2(-280, 360));
            Connect(g, nVtx, "Out", nVtxSplit, "In");

            var nRingAlpha = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-60, 320));
            Connect(g, nVtxSplit, "A", nRingAlpha, "A");
            Connect(g, nFade, "Out", nRingAlpha, "B");

            var nRimGlow = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(140, 160));
            Connect(g, nRimCol, "Out", nRimGlow, "A");
            Connect(g, nRingAlpha, "Out", nRimGlow, "B");

            var nFinalColor = AddNode(g, "UnityEditor.ShaderGraph.AddNode", new Vector2(360, -40));
            Connect(g, nSceneColor, "Out", nFinalColor, "A");
            Connect(g, nRimGlow, "Out", nFinalColor, "B");

            Connect(g, nFinalColor, "Out", FindFragmentBlock(g, "BaseColor"), "BaseColor");
            Connect(g, nRingAlpha, "Out", FindFragmentBlock(g, "Alpha"), "Alpha");
            return SaveGraph(g, assetPath);
        }

        static Shader BuildVolumetricOrbShader(string assetPath, Texture2D slashNoise)
        {
            var g = LoadTemplate(additive: false, doubleSided: false);
            var cPrimary = AddColorProp(g, "Core Color", "_BaseColor", new Color(0.98f, 0.36f, 0.04f, 1f));
            var cSecondary = AddColorProp(g, "Rim Color", "_SecondaryColor", new Color(0.75f, 0.08f, 0.01f, 1f));
            var texMain = AddTexProp(g, "Plasma Noise", "_MainTex", slashNoise);
            var pIntensity = AddFloatProp(g, "Intensity", "_Intensity", 1.0f);
            var pSpeed = AddFloatProp(g, "Flow Speed", "_Speed", 2.2f);
            var pProgress = AddFloatProp(g, "Fade Progress", "_Progress", 0.35f, 0f, 1f);

            var nUv = AddNode(g, "UnityEditor.ShaderGraph.UVNode", new Vector2(-1020, 0));
            var nTime = AddNode(g, "UnityEditor.ShaderGraph.TimeNode", new Vector2(-1020, -220));
            var nSpd = AddPropNode(g, pSpeed, new Vector2(-1020, -320));
            var nTimeSpd = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-820, -260));
            Connect(g, nTime, "Time", nTimeSpd, "A");
            Connect(g, nSpd, "Out", nTimeSpd, "B");

            var nVec = AddNode(g, "UnityEditor.ShaderGraph.CombineNode", new Vector2(-640, -240));
            Connect(g, nTimeSpd, "Out", nVec, "R");
            Connect(g, nTimeSpd, "Out", nVec, "G");

            var nTile = AddNode(g, "UnityEditor.ShaderGraph.TilingAndOffsetNode", new Vector2(-440, -100));
            Connect(g, nUv, "Out", nTile, "UV");
            SetSlotVector2(nTile, "Tiling", new Vector2(1.5f, 1.5f));
            Connect(g, nVec, "RGBA", nTile, "Offset");

            var nTexNode = AddPropNode(g, texMain, new Vector2(-440, -280));
            var nSample = AddNode(g, "UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-200, -140));
            Connect(g, nTexNode, "Out", nSample, "Texture");
            Connect(g, nTile, "Out", nSample, "UV");

            var nFresnel = AddNode(g, "UnityEditor.ShaderGraph.FresnelNode", new Vector2(-240, 140));
            SetSlotFloat(nFresnel, "Power", 2.2f);

            // Stylized high-contrast shading: deep saturated body (Secondary * 0.55) + glowing plasma veins & Fresnel rim (Primary).
            var nVeinStep = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-40, 20));
            SetSlotFloat(nVeinStep, "Edge1", 0.35f);
            SetSlotFloat(nVeinStep, "Edge2", 0.78f);
            Connect(g, nSample, "R", nVeinStep, "In");

            var nRimPlusVein = AddNode(g, "UnityEditor.ShaderGraph.AddNode", new Vector2(120, 60));
            Connect(g, nVeinStep, "Out", nRimPlusVein, "A");
            Connect(g, nFresnel, "Out", nRimPlusVein, "B");
            var nSatMix = AddNode(g, "UnityEditor.ShaderGraph.SaturateNode", new Vector2(260, 60));
            Connect(g, nRimPlusVein, "Out", nSatMix, "In");

            var nColA = AddPropNode(g, cSecondary, new Vector2(-240, -340));
            var nColADeep = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-60, -340));
            Connect(g, nColA, "Out", nColADeep, "A");
            SetSlotFloat(nColADeep, "B", 0.58f);

            var nColB = AddPropNode(g, cPrimary, new Vector2(-240, -220));
            var nLerp = AddNode(g, "UnityEditor.ShaderGraph.LerpNode", new Vector2(140, -220));
            Connect(g, nColADeep, "Out", nLerp, "A");
            Connect(g, nColB, "Out", nLerp, "B");
            Connect(g, nSatMix, "Out", nLerp, "T");

            var nInt = AddPropNode(g, pIntensity, new Vector2(140, -60));
            var nHdr = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(340, -140));
            Connect(g, nLerp, "Out", nHdr, "A");
            Connect(g, nInt, "Out", nHdr, "B");

            var nProg = AddPropNode(g, pProgress, new Vector2(-420, 340));
            // Keep solid opaque body for the first 58% of lifetime, then dissolve smoothly at the end.
            var nProgFade = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-200, 340));
            SetSlotFloat(nProgFade, "Edge1", 1.0f);
            SetSlotFloat(nProgFade, "Edge2", 0.58f);
            Connect(g, nProg, "Out", nProgFade, "In");

            var nVtx = AddNode(g, "UnityEditor.ShaderGraph.VertexColorNode", new Vector2(-420, 460));
            var nVtxSplit = AddNode(g, "UnityEditor.ShaderGraph.SplitNode", new Vector2(-200, 460));
            Connect(g, nVtx, "Out", nVtxSplit, "In");

            // Dense solid body silhouette so bright ground cannot bleed through and bleach the colors.
            var nSharpBody = AddNode(g, "UnityEditor.ShaderGraph.SmoothstepNode", new Vector2(-20, 260));
            SetSlotFloat(nSharpBody, "Edge1", 0.04f);
            SetSlotFloat(nSharpBody, "Edge2", 0.24f);
            Connect(g, nSample, "G", nSharpBody, "In");

            var nBodyAlpha = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(140, 280));
            Connect(g, nSharpBody, "Out", nBodyAlpha, "A");
            Connect(g, nVtxSplit, "A", nBodyAlpha, "B");

            var nFadeAlpha = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(290, 280));
            Connect(g, nBodyAlpha, "Out", nFadeAlpha, "A");
            Connect(g, nProgFade, "Out", nFadeAlpha, "B");

            var nAlphaBoost = AddNode(g, "UnityEditor.ShaderGraph.MultiplyNode", new Vector2(430, 280));
            Connect(g, nFadeAlpha, "Out", nAlphaBoost, "A");
            SetSlotFloat(nAlphaBoost, "B", 2.2f);

            var nSatAlpha = AddNode(g, "UnityEditor.ShaderGraph.SaturateNode", new Vector2(570, 280));
            Connect(g, nAlphaBoost, "Out", nSatAlpha, "In");

            Connect(g, nHdr, "Out", FindFragmentBlock(g, "BaseColor"), "BaseColor");
            Connect(g, nSatAlpha, "Out", FindFragmentBlock(g, "Alpha"), "Alpha");
            return SaveGraph(g, assetPath);
        }

        static object LoadTemplate(bool additive, bool doubleSided)
        {
            var tryRead = FileUtilT.GetMethod("TryReadGraphDataFromDisk", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            object[] args = { UnlitTemplatePath, null };
            bool ok = (bool)tryRead.Invoke(null, args);
            if (!ok || args[1] == null)
                throw new InvalidOperationException($"Failed to read ShaderGraph template at {UnlitTemplatePath}");
            object graph = args[1];

            var activeTargets = (IEnumerable)GraphDataT.GetProperty("activeTargets").GetValue(graph);
            foreach (var target in activeTargets)
            {
                if (!UniversalTargetT.IsInstanceOfType(target)) continue;
                SetEnumProp(target, "surfaceType", "Transparent");
                SetEnumProp(target, "alphaMode", additive ? "Additive" : "Alpha");
                SetEnumProp(target, "renderFace", doubleSided ? "Both" : "Front");
                SetEnumProp(target, "zWriteControl", "ForceDisabled");
            }
            return graph;
        }

        static object GetProp(object obj, string propName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (var t = obj.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(propName, flags);
                if (p != null) return p.GetValue(obj);
            }
            return null;
        }

        static void SetProp(object obj, string propName, object val)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (var t = obj.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(propName, flags);
                if (p != null && p.CanWrite)
                {
                    p.SetValue(obj, val);
                    return;
                }
            }
        }

        static void SetEnumProp(object target, string propName, string enumName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (var t = target.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(propName, flags);
                if (p != null && p.PropertyType.IsEnum)
                {
                    p.SetValue(target, Enum.Parse(p.PropertyType, enumName));
                    return;
                }
            }
        }

        static object AddColorProp(object graph, string displayName, string refName, Color hdrDefault)
        {
            var p = Activator.CreateInstance(ColorPropT, true);
            SetProp(p, "displayName", displayName);
            SetProp(p, "overrideReferenceName", refName);
            SetEnumProp(p, "colorMode", "HDR");
            SetProp(p, "value", hdrDefault);
            InvokeAddInput(graph, p);
            return p;
        }

        static object AddFloatProp(object graph, string displayName, string refName, float val, float min = 0f, float max = 0f)
        {
            var p = Activator.CreateInstance(FloatPropT, true);
            SetProp(p, "displayName", displayName);
            SetProp(p, "overrideReferenceName", refName);
            SetProp(p, "value", val);
            if (max > min)
            {
                SetEnumProp(p, "floatType", "Slider");
                SetProp(p, "rangeValues", new Vector2(min, max));
            }
            InvokeAddInput(graph, p);
            return p;
        }

        static object AddTexProp(object graph, string displayName, string refName, Texture2D tex)
        {
            var p = Activator.CreateInstance(TexPropT, true);
            SetProp(p, "displayName", displayName);
            SetProp(p, "overrideReferenceName", refName);
            var serTex = Activator.CreateInstance(SgAsm.GetType("UnityEditor.ShaderGraph.Internal.SerializableTexture"), true);
            SetProp(serTex, "texture", tex);
            SetProp(p, "value", serTex);
            InvokeAddInput(graph, p);
            return p;
        }

        static void InvokeAddInput(object graph, object shaderInput)
        {
            var added = (IEnumerable)GetProp(graph, "properties");
            foreach (var existing in added)
                if (ReferenceEquals(existing, shaderInput)) return;
            var m = GraphDataT.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .First(x => x.Name == "AddGraphInput" && x.GetParameters().Length == 2);
            m.Invoke(graph, new[] { shaderInput, -1 });
        }

        static object AddNode(object graph, string typeName, Vector2 pos)
        {
            var t = SgAsm.GetType(typeName) ?? throw new InvalidOperationException($"Missing ShaderGraph node type {typeName}");
            var node = Activator.CreateInstance(t, true);
            var ds = GetProp(node, "drawState");
            SetProp(ds, "position", new Rect(pos.x, pos.y, 180f, 120f));
            SetProp(node, "drawState", ds);
            GraphDataT.GetMethod("AddNode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(graph, new[] { node, false });
            return node;
        }

        static object AddPropNode(object graph, object shaderInput, Vector2 pos)
        {
            var node = AddNode(graph, "UnityEditor.ShaderGraph.PropertyNode", pos);
            SetProp(node, "property", shaderInput);
            return node;
        }

        static object FindFragmentBlock(object graph, string namePart)
        {
            var fragCtx = GetProp(graph, "fragmentContext");
            var blocks = (IEnumerable)GetProp(fragCtx, "blocks");
            foreach (var bRef in blocks)
            {
                var block = GetProp(bRef, "value");
                var desc = GetProp(block, "descriptor");
                var name = (desc != null ? GetProp(desc, "name")?.ToString() : null) ?? GetProp(block, "name")?.ToString();
                if (!string.IsNullOrEmpty(name) && name.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0)
                    return block;
            }
            throw new InvalidOperationException($"Fragment block '{namePart}' not found.");
        }

        static object FindSlot(object node, string slotName)
        {
            var getSlots = node.GetType().GetMethod("GetSlots", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .MakeGenericMethod(SgAsm.GetType("UnityEditor.ShaderGraph.MaterialSlot"));
            var listObj = Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(SgAsm.GetType("UnityEditor.ShaderGraph.MaterialSlot")));
            getSlots.Invoke(node, new[] { listObj });

            foreach (var slot in (IEnumerable)listObj)
            {
                string outName = GetProp(slot, "shaderOutputName")?.ToString();
                string dispName = GetProp(slot, "displayName")?.ToString();
                if (string.Equals(outName, slotName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(dispName, slotName, StringComparison.OrdinalIgnoreCase))
                    return slot;
            }
            throw new InvalidOperationException($"Slot '{slotName}' not found on {node.GetType().Name}");
        }

        static void SetSlotFloat(object node, string slotName, float v)
        {
            var s = FindSlot(node, slotName);
            var vt = GetProp(s, "value")?.GetType();
            if (vt == typeof(Matrix4x4))
            {
                var q = new Vector4(v, v, v, v);
                SetProp(s, "value", new Matrix4x4(q, q, q, q));
            }
            else if (vt == typeof(Vector4)) SetProp(s, "value", new Vector4(v, v, v, v));
            else if (vt == typeof(Vector3)) SetProp(s, "value", new Vector3(v, v, v));
            else if (vt == typeof(Vector2)) SetProp(s, "value", new Vector2(v, v));
            else SetProp(s, "value", v);
        }

        static void SetSlotVector2(object node, string slotName, Vector2 v)
        {
            var s = FindSlot(node, slotName);
            var vt = GetProp(s, "value")?.GetType();
            if (vt == typeof(Vector4)) SetProp(s, "value", new Vector4(v.x, v.y, 0f, 0f));
            else if (vt == typeof(Vector3)) SetProp(s, "value", new Vector3(v.x, v.y, 0f));
            else SetProp(s, "value", v);
        }

        static void Connect(object graph, object fromNode, string fromSlotName, object toNode, string toSlotName)
        {
            var fromSlot = FindSlot(fromNode, fromSlotName);
            var toSlot = FindSlot(toNode, toSlotName);
            var fromRef = GetProp(fromSlot, "slotReference");
            var toRef = GetProp(toSlot, "slotReference");
            GraphDataT.GetMethod("Connect", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(graph, new[] { fromRef, toRef });
        }

        static Shader SaveGraph(object graph, string assetPath)
        {
            GraphDataT.GetMethod("ValidateGraph", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(graph, null);
            string full = Path.GetFullPath(assetPath);
            FileUtilT.GetMethod("WriteShaderGraphToDisk", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new[] { full, graph });
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
        }
    }
}
