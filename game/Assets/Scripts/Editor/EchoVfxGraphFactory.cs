using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace EchoDemo.Editor
{
    /// <summary>
    /// Builds genuine Visual Effect Graph (.vfx) GPU assets from Unity's official burst template, exposing clean
    /// Blackboard parameters (PrimaryColor, SecondaryColor, Intensity, Scale, Speed) for visual editing & runtime tinting.
    /// </summary>
    internal static class EchoVfxGraphFactory
    {
        public const string GraphDir = "Assets/Echo/Vfx/Graphs";
        const string BurstTemplatePath = "Packages/com.unity.visualeffectgraph/Editor/Templates/03_Simple_Burst.vfx";

        static readonly Assembly VfxAsm = Assembly.Load("Unity.VisualEffectGraph.Editor");
        static readonly Type ResExtT = VfxAsm.GetType("UnityEditor.VFX.VisualEffectResourceExtensions");
        static readonly Type ResT = ResExtT.GetMethod("GetOrCreateGraph").GetParameters()[0].ParameterType;
        static readonly Type ParamT = VfxAsm.GetType("UnityEditor.VFX.VFXParameter");
        static readonly Type ModelT = VfxAsm.GetType("UnityEditor.VFX.VFXModel");
        static readonly Type ContextT = VfxAsm.GetType("UnityEditor.VFX.VFXContext");
        static readonly Type SlotT = VfxAsm.GetType("UnityEditor.VFX.VFXSlot");
        static readonly Type BlockT = VfxAsm.GetType("UnityEditor.VFX.VFXBlock");

        public static void BuildAll(
            Texture2D softSpark,
            Mesh octaCrystalMesh,
            out VisualEffectAsset hitSparks,
            out VisualEffectAsset manaPillar,
            out VisualEffectAsset shieldBreak)
        {
            EchoVfxTextureAndMeshGen.EnsureDir(GraphDir);

            hitSparks = BuildHitSparks($"{GraphDir}/VFX_EchoHitSparks.vfx", softSpark);
            manaPillar = BuildManaPillar($"{GraphDir}/VFX_EchoManaPillar.vfx", softSpark);
            shieldBreak = BuildShieldBreak($"{GraphDir}/VFX_EchoShieldBreak.vfx", softSpark, octaCrystalMesh);
        }

        public static void BuildExtended(
            Texture2D softSpark,
            out VisualEffectAsset projectileOrbit,
            out VisualEffectAsset fireBlast,
            out VisualEffectAsset healPlume)
        {
            EchoVfxTextureAndMeshGen.EnsureDir(GraphDir);
            projectileOrbit = BuildProjectileOrbit($"{GraphDir}/VFX_EchoProjectileOrbit.vfx", softSpark);
            fireBlast = BuildFireBlast($"{GraphDir}/VFX_EchoFireBlast.vfx", softSpark);
            healPlume = BuildHealPlume($"{GraphDir}/VFX_EchoHealPlume.vfx", softSpark);
        }

        static VisualEffectAsset BuildHitSparks(string assetPath, Texture2D softSpark)
        {
            var res = CloneBurstResource(assetPath, out var graph);
            ClearAllChildren(graph);

            var pPrimary = AddParam(graph, "PrimaryColor", typeof(Color), new Color(2.4f, 1.5f, 0.35f, 1f), new Vector2(-420, 420));
            var pSecondary = AddParam(graph, "SecondaryColor", typeof(Color), new Color(1.4f, 0.45f, 0.12f, 1f), new Vector2(-420, 520));
            var pIntensity = AddParam(graph, "Intensity", typeof(float), 1.6f, new Vector2(-420, 620));
            var pScale = AddParam(graph, "Scale", typeof(float), 1f, new Vector2(-420, 720));

            var spawner = AddContext(graph, "UnityEditor.VFX.VFXBasicSpawner", new Vector2(0, 0));
            var burst = AddBlock(spawner, "UnityEditor.VFX.VFXSpawnerBurst");
            SetSlot(burst, "Count", 56f);
            SetSlot(burst, "Delay", 0f);

            var init = AddContext(graph, "UnityEditor.VFX.VFXBasicInitialize", new Vector2(0, 260));
            SetCapacity(init, (uint)128);
            AddSetAttr(init, "lifetime", true, 0.28f, 0.62f);
            var posSphere = AddBlock(init, "UnityEditor.VFX.Block.PositionShape");
            SetSetting(posSphere, "shape", "Sphere");
            SetSlotBySubPath(posSphere, "radius", 0.35f);
            var velSphere = AddBlock(init, "UnityEditor.VFX.Block.VelocitySpherical");
            SetSetting(velSphere, "speedMode", "Random");
            SetSlot(velSphere, "MinSpeed", 4.5f);
            SetSlot(velSphere, "MaxSpeed", 10.5f);
            AddSetAttr(init, "size", true, 0.08f, 0.18f);
            var setColor = AddSetAttr(init, "color", false, Color.white);

            // Wire PrimaryColor * Intensity into particle initial color.
            var mulColor = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 440));
            LinkParamToOp(pPrimary, mulColor, "a");
            LinkParamToOp(pIntensity, mulColor, "b");
            LinkSlots(GetOutSlot(mulColor, 0), GetInputSlots(setColor)[0]);

            var update = AddContext(graph, "UnityEditor.VFX.VFXBasicUpdate", new Vector2(0, 760));
            var drag = AddBlock(update, "UnityEditor.VFX.Block.Drag");
            SetSlot(drag, "dragCoefficient", 2.6f);
            var grav = AddBlock(update, "UnityEditor.VFX.Block.Gravity");
            SetSlot(grav, "Force", new Vector3(0f, -6.5f, 0f));
            var turb = AddBlock(update, "UnityEditor.VFX.Block.Turbulence");
            SetSlot(turb, "Intensity", 2.2f);
            SetSlot(turb, "Drag", 1f);
            SetSlot(turb, "frequency", 1.8f);

            var output = AddContext(graph, "UnityEditor.VFX.VFXPlanarPrimitiveOutput", new Vector2(0, 1180));
            SetSetting(output, "blendMode", "Additive");
            SetSlot(output, "mainTexture", softSpark);
            var orient = AddBlock(output, "UnityEditor.VFX.Block.Orient");
            SetSetting(orient, "mode", "AlongVelocity");
            var setScaleY = AddSetAttr(output, "scaleY", false, 3.4f);
            var mulScale = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 720));
            LinkParamToOp(pScale, mulScale, "a");
            SetSlot(mulScale, "b", 3.4f);
            LinkSlots(GetOutSlot(mulScale, 0), GetInputSlots(setScaleY)[0]);
            AddColorOverLife(output, MakeFadeGradient());

            LinkContexts(spawner, init);
            LinkContexts(init, update);
            LinkContexts(update, output);

            return SaveAndCompile(res, graph, assetPath);
        }

        static VisualEffectAsset BuildProjectileOrbit(string assetPath, Texture2D softSpark)
        {
            var res = CloneBurstResource(assetPath, out var graph);
            ClearAllChildren(graph);

            var pPrimary = AddParam(graph, "PrimaryColor", typeof(Color), new Color(2.1f, 0.55f, 0.08f, 1f), new Vector2(-420, 420));
            var pSecondary = AddParam(graph, "SecondaryColor", typeof(Color), new Color(1.4f, 0.2f, 0.04f, 1f), new Vector2(-420, 520));
            var pIntensity = AddParam(graph, "Intensity", typeof(float), 1.5f, new Vector2(-420, 620));
            var pScale = AddParam(graph, "Scale", typeof(float), 1f, new Vector2(-420, 720));

            var spawner = AddContext(graph, "UnityEditor.VFX.VFXBasicSpawner", new Vector2(0, 0));
            var rate = AddBlock(spawner, "UnityEditor.VFX.VFXSpawnerConstantRate");
            SetSlot(rate, "Rate", 48f);

            var init = AddContext(graph, "UnityEditor.VFX.VFXBasicInitialize", new Vector2(0, 260));
            SetCapacity(init, (uint)96);
            AddSetAttr(init, "lifetime", true, 0.22f, 0.45f);
            var posSphere = AddBlock(init, "UnityEditor.VFX.Block.PositionShape");
            SetSetting(posSphere, "shape", "Sphere");
            SetSlotBySubPath(posSphere, "radius", 0.38f);
            var velRand = AddBlock(init, "UnityEditor.VFX.Block.VelocityRandomize");
            SetSetting(velRand, "speedMode", "Random");
            SetSlot(velRand, "MinSpeed", 0.8f);
            SetSlot(velRand, "MaxSpeed", 2.2f);
            AddSetAttr(init, "size", true, 0.06f, 0.14f);
            var setColor = AddSetAttr(init, "color", false, Color.white);

            var mulColor = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 440));
            LinkParamToOp(pPrimary, mulColor, "a");
            LinkParamToOp(pIntensity, mulColor, "b");
            LinkSlots(GetOutSlot(mulColor, 0), GetInputSlots(setColor)[0]);

            var update = AddContext(graph, "UnityEditor.VFX.VFXBasicUpdate", new Vector2(0, 760));
            var turb = AddBlock(update, "UnityEditor.VFX.Block.Turbulence");
            SetSlot(turb, "Intensity", 2.8f);
            SetSlot(turb, "Drag", 1.2f);
            SetSlot(turb, "frequency", 2.4f);

            var output = AddContext(graph, "UnityEditor.VFX.VFXPlanarPrimitiveOutput", new Vector2(0, 1180));
            SetSetting(output, "blendMode", "Additive");
            SetSlot(output, "mainTexture", softSpark);
            var orient = AddBlock(output, "UnityEditor.VFX.Block.Orient");
            SetSetting(orient, "mode", "FaceCameraPosition");
            var scaleY = AddSetAttr(output, "scaleY", false, 1.3f);
            var mulScale = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 720));
            LinkParamToOp(pScale, mulScale, "a");
            SetSlot(mulScale, "b", 1.3f);
            LinkSlots(GetOutSlot(mulScale, 0), GetInputSlots(scaleY)[0]);
            AddColorOverLife(output, MakeFadeGradient());

            LinkContexts(spawner, init);
            LinkContexts(init, update);
            LinkContexts(update, output);
            return SaveAndCompile(res, graph, assetPath);
        }

        static VisualEffectAsset BuildFireBlast(string assetPath, Texture2D softSpark)
        {
            var res = CloneBurstResource(assetPath, out var graph);
            ClearAllChildren(graph);

            var pPrimary = AddParam(graph, "PrimaryColor", typeof(Color), new Color(2.2f, 0.48f, 0.04f, 1f), new Vector2(-420, 420));
            var pSecondary = AddParam(graph, "SecondaryColor", typeof(Color), new Color(1.6f, 0.12f, 0.02f, 1f), new Vector2(-420, 520));
            var pIntensity = AddParam(graph, "Intensity", typeof(float), 1.65f, new Vector2(-420, 620));
            var pScale = AddParam(graph, "Scale", typeof(float), 1f, new Vector2(-420, 720));

            var spawner = AddContext(graph, "UnityEditor.VFX.VFXBasicSpawner", new Vector2(0, 0));
            var burst = AddBlock(spawner, "UnityEditor.VFX.VFXSpawnerBurst");
            SetSlot(burst, "Count", 72f);
            SetSlot(burst, "Delay", 0f);

            var init = AddContext(graph, "UnityEditor.VFX.VFXBasicInitialize", new Vector2(0, 260));
            SetCapacity(init, (uint)128);
            AddSetAttr(init, "lifetime", true, 0.45f, 1.05f);
            var posSphere = AddBlock(init, "UnityEditor.VFX.Block.PositionShape");
            SetSetting(posSphere, "shape", "Sphere");
            SetSlotBySubPath(posSphere, "radius", 0.55f);
            var velSphere = AddBlock(init, "UnityEditor.VFX.Block.VelocitySpherical");
            SetSetting(velSphere, "speedMode", "Random");
            SetSlot(velSphere, "MinSpeed", 2.8f);
            SetSlot(velSphere, "MaxSpeed", 7.8f);
            AddSetAttr(init, "size", true, 0.12f, 0.28f);
            var setColor = AddSetAttr(init, "color", false, Color.white);

            var mulColor = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 440));
            LinkParamToOp(pPrimary, mulColor, "a");
            LinkParamToOp(pIntensity, mulColor, "b");
            LinkSlots(GetOutSlot(mulColor, 0), GetInputSlots(setColor)[0]);

            var update = AddContext(graph, "UnityEditor.VFX.VFXBasicUpdate", new Vector2(0, 760));
            var drag = AddBlock(update, "UnityEditor.VFX.Block.Drag");
            SetSlot(drag, "dragCoefficient", 2.2f);
            var grav = AddBlock(update, "UnityEditor.VFX.Block.Gravity");
            SetSlot(grav, "Force", new Vector3(0f, 3.8f, 0f)); // hot embers rise!
            var turb = AddBlock(update, "UnityEditor.VFX.Block.Turbulence");
            SetSlot(turb, "Intensity", 2.6f);
            SetSlot(turb, "Drag", 1.1f);
            SetSlot(turb, "frequency", 1.9f);

            var output = AddContext(graph, "UnityEditor.VFX.VFXPlanarPrimitiveOutput", new Vector2(0, 1180));
            SetSetting(output, "blendMode", "Additive");
            SetSlot(output, "mainTexture", softSpark);
            var orient = AddBlock(output, "UnityEditor.VFX.Block.Orient");
            SetSetting(orient, "mode", "AlongVelocity");
            var scaleY = AddSetAttr(output, "scaleY", false, 2.5f);
            var mulScale = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 720));
            LinkParamToOp(pScale, mulScale, "a");
            SetSlot(mulScale, "b", 2.5f);
            LinkSlots(GetOutSlot(mulScale, 0), GetInputSlots(scaleY)[0]);
            AddColorOverLife(output, MakeFadeGradient());

            LinkContexts(spawner, init);
            LinkContexts(init, update);
            LinkContexts(update, output);
            return SaveAndCompile(res, graph, assetPath);
        }

        static VisualEffectAsset BuildHealPlume(string assetPath, Texture2D softSpark)
        {
            var res = CloneBurstResource(assetPath, out var graph);
            ClearAllChildren(graph);

            var pPrimary = AddParam(graph, "PrimaryColor", typeof(Color), new Color(0.28f, 2.0f, 0.72f, 1f), new Vector2(-420, 420));
            var pSecondary = AddParam(graph, "SecondaryColor", typeof(Color), new Color(1.4f, 1.85f, 0.38f, 1f), new Vector2(-420, 520));
            var pIntensity = AddParam(graph, "Intensity", typeof(float), 1.4f, new Vector2(-420, 620));
            var pScale = AddParam(graph, "Scale", typeof(float), 1f, new Vector2(-420, 720));

            var spawner = AddContext(graph, "UnityEditor.VFX.VFXBasicSpawner", new Vector2(0, 0));
            var rate = AddBlock(spawner, "UnityEditor.VFX.VFXSpawnerConstantRate");
            SetSlot(rate, "Rate", 38f);

            var init = AddContext(graph, "UnityEditor.VFX.VFXBasicInitialize", new Vector2(0, 260));
            SetCapacity(init, (uint)128);
            AddSetAttr(init, "lifetime", true, 0.85f, 1.55f);
            var posCircle = AddBlock(init, "UnityEditor.VFX.Block.PositionShape");
            SetSetting(posCircle, "shape", "Circle");
            SetSlotBySubPath(posCircle, "radius", 0.92f);
            var velDir = AddBlock(init, "UnityEditor.VFX.Block.VelocityDirection");
            SetSetting(velDir, "speedMode", "Random");
            SetSlot(velDir, "Direction", new Vector3(0f, 1f, 0f));
            SetSlot(velDir, "MinSpeed", 1.1f);
            SetSlot(velDir, "MaxSpeed", 2.4f);
            AddSetAttr(init, "size", true, 0.09f, 0.21f);
            var setColor = AddSetAttr(init, "color", false, Color.white);

            var mulColor = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 440));
            LinkParamToOp(pPrimary, mulColor, "a");
            LinkParamToOp(pIntensity, mulColor, "b");
            LinkSlots(GetOutSlot(mulColor, 0), GetInputSlots(setColor)[0]);

            var update = AddContext(graph, "UnityEditor.VFX.VFXBasicUpdate", new Vector2(0, 760));
            var turb = AddBlock(update, "UnityEditor.VFX.Block.Turbulence");
            SetSlot(turb, "Intensity", 1.2f);
            SetSlot(turb, "Drag", 0.9f);
            SetSlot(turb, "frequency", 1.1f);

            var output = AddContext(graph, "UnityEditor.VFX.VFXPlanarPrimitiveOutput", new Vector2(0, 1180));
            SetSetting(output, "blendMode", "Additive");
            SetSlot(output, "mainTexture", softSpark);
            var orient = AddBlock(output, "UnityEditor.VFX.Block.Orient");
            SetSetting(orient, "mode", "FaceCameraPosition");
            var scaleY = AddSetAttr(output, "scaleY", false, 1.45f);
            var mulScale = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 720));
            LinkParamToOp(pScale, mulScale, "a");
            SetSlot(mulScale, "b", 1.45f);
            LinkSlots(GetOutSlot(mulScale, 0), GetInputSlots(scaleY)[0]);
            AddColorOverLife(output, MakePulseFadeGradient());

            LinkContexts(spawner, init);
            LinkContexts(init, update);
            LinkContexts(update, output);
            return SaveAndCompile(res, graph, assetPath);
        }

        static VisualEffectAsset BuildManaPillar(string assetPath, Texture2D softSpark)
        {
            var res = CloneBurstResource(assetPath, out var graph);
            ClearAllChildren(graph);

            var pPrimary = AddParam(graph, "PrimaryColor", typeof(Color), new Color(0.65f, 1.9f, 2.6f, 1f), new Vector2(-420, 420));
            var pSecondary = AddParam(graph, "SecondaryColor", typeof(Color), new Color(0.25f, 0.85f, 2.0f, 1f), new Vector2(-420, 520));
            var pIntensity = AddParam(graph, "Intensity", typeof(float), 1.6f, new Vector2(-420, 620));
            var pScale = AddParam(graph, "Scale", typeof(float), 1f, new Vector2(-420, 720));

            var spawner = AddContext(graph, "UnityEditor.VFX.VFXBasicSpawner", new Vector2(0, 0));
            var rate = AddBlock(spawner, "UnityEditor.VFX.VFXSpawnerConstantRate");
            SetSlot(rate, "Rate", 52f);

            var init = AddContext(graph, "UnityEditor.VFX.VFXBasicInitialize", new Vector2(0, 260));
            SetCapacity(init, (uint)160);
            AddSetAttr(init, "lifetime", true, 0.65f, 1.35f);
            var posCircle = AddBlock(init, "UnityEditor.VFX.Block.PositionShape");
            SetSetting(posCircle, "shape", "Circle");
            SetSlotBySubPath(posCircle, "radius", 0.78f);
            var velDir = AddBlock(init, "UnityEditor.VFX.Block.VelocityDirection");
            SetSetting(velDir, "speedMode", "Random");
            SetSlot(velDir, "Direction", new Vector3(0f, 1f, 0f));
            SetSlot(velDir, "MinSpeed", 2.2f);
            SetSlot(velDir, "MaxSpeed", 4.6f);
            AddSetAttr(init, "size", true, 0.09f, 0.22f);
            var setColor = AddSetAttr(init, "color", false, Color.white);

            var mulColor = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 440));
            LinkParamToOp(pPrimary, mulColor, "a");
            LinkParamToOp(pIntensity, mulColor, "b");
            LinkSlots(GetOutSlot(mulColor, 0), GetInputSlots(setColor)[0]);

            var update = AddContext(graph, "UnityEditor.VFX.VFXBasicUpdate", new Vector2(0, 760));
            var turb = AddBlock(update, "UnityEditor.VFX.Block.Turbulence");
            SetSlot(turb, "Intensity", 1.8f);
            SetSlot(turb, "Drag", 0.7f);
            SetSlot(turb, "frequency", 1.5f);

            var output = AddContext(graph, "UnityEditor.VFX.VFXPlanarPrimitiveOutput", new Vector2(0, 1180));
            SetSetting(output, "blendMode", "Additive");
            SetSlot(output, "mainTexture", softSpark);
            var orient = AddBlock(output, "UnityEditor.VFX.Block.Orient");
            SetSetting(orient, "mode", "FaceCameraPosition");
            var scaleY = AddSetAttr(output, "scaleY", false, 1.9f);
            var mulScale = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 720));
            LinkParamToOp(pScale, mulScale, "a");
            SetSlot(mulScale, "b", 1.9f);
            LinkSlots(GetOutSlot(mulScale, 0), GetInputSlots(scaleY)[0]);
            AddColorOverLife(output, MakePulseFadeGradient());

            LinkContexts(spawner, init);
            LinkContexts(init, update);
            LinkContexts(update, output);

            return SaveAndCompile(res, graph, assetPath);
        }

        static VisualEffectAsset BuildShieldBreak(string assetPath, Texture2D softSpark, Mesh octaCrystalMesh)
        {
            var res = CloneBurstResource(assetPath, out var graph);
            ClearAllChildren(graph);

            var pPrimary = AddParam(graph, "PrimaryColor", typeof(Color), new Color(2.8f, 2.1f, 0.7f, 1f), new Vector2(-420, 420));
            var pSecondary = AddParam(graph, "SecondaryColor", typeof(Color), new Color(1.6f, 0.85f, 0.25f, 1f), new Vector2(-420, 520));
            var pIntensity = AddParam(graph, "Intensity", typeof(float), 1.8f, new Vector2(-420, 620));
            var pScale = AddParam(graph, "Scale", typeof(float), 1f, new Vector2(-420, 720));

            var spawner = AddContext(graph, "UnityEditor.VFX.VFXBasicSpawner", new Vector2(0, 0));
            var burst = AddBlock(spawner, "UnityEditor.VFX.VFXSpawnerBurst");
            SetSlot(burst, "Count", 36f);
            SetSlot(burst, "Delay", 0f);

            var init = AddContext(graph, "UnityEditor.VFX.VFXBasicInitialize", new Vector2(0, 260));
            SetCapacity(init, (uint)64);
            AddSetAttr(init, "lifetime", true, 0.45f, 0.95f);
            var posSphere = AddBlock(init, "UnityEditor.VFX.Block.PositionShape");
            SetSetting(posSphere, "shape", "Sphere");
            SetSlotBySubPath(posSphere, "radius", 0.45f);
            var velSphere = AddBlock(init, "UnityEditor.VFX.Block.VelocitySpherical");
            SetSetting(velSphere, "speedMode", "Random");
            SetSlot(velSphere, "MinSpeed", 4.0f);
            SetSlot(velSphere, "MaxSpeed", 9.0f);
            AddSetAttr(init, "angleX", true, 0f, 360f);
            AddSetAttr(init, "angleY", true, 0f, 360f);
            AddSetAttr(init, "angularVelocityX", true, -360f, 360f);
            AddSetAttr(init, "angularVelocityY", true, -360f, 360f);
            AddSetAttr(init, "size", true, 0.55f, 1.25f);
            var setColor = AddSetAttr(init, "color", false, Color.white);

            var mulColor = AddOperator(graph, "UnityEditor.VFX.Operator.Multiply", new Vector2(-180, 440));
            LinkParamToOp(pPrimary, mulColor, "a");
            LinkParamToOp(pIntensity, mulColor, "b");
            LinkSlots(GetOutSlot(mulColor, 0), GetInputSlots(setColor)[0]);

            var update = AddContext(graph, "UnityEditor.VFX.VFXBasicUpdate", new Vector2(0, 760));
            var grav = AddBlock(update, "UnityEditor.VFX.Block.Gravity");
            SetSlot(grav, "Force", new Vector3(0f, -12.5f, 0f));
            var drag = AddBlock(update, "UnityEditor.VFX.Block.Drag");
            SetSlot(drag, "dragCoefficient", 1.8f);

            // 3D Crystal Shard Mesh Output!
            var output = AddContext(graph, "UnityEditor.VFX.VFXMeshOutput", new Vector2(0, 1180));
            SetSetting(output, "blendMode", "Additive");
            SetSetting(output, "cullMode", "Off");
            SetSlot(output, "mesh", octaCrystalMesh);
            SetSlot(output, "mainTexture", Texture2D.whiteTexture);
            AddColorOverLife(output, MakeFadeGradient());

            LinkContexts(spawner, init);
            LinkContexts(init, update);
            LinkContexts(update, output);

            return SaveAndCompile(res, graph, assetPath);
        }

        static object CloneBurstResource(string assetPath, out object graph)
        {
            string fullSrc = Path.GetFullPath(BurstTemplatePath);
            string fullDst = Path.GetFullPath(assetPath);
            File.Copy(fullSrc, fullDst, true);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            var getRes = ResT.GetMethod("GetResourceAtPath", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            object res = getRes.Invoke(null, new object[] { assetPath });
            if (res == null) throw new InvalidOperationException($"Failed to load VisualEffectResource at {assetPath}");
            graph = ResExtT.GetMethod("GetOrCreateGraph", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new[] { res });
            return res;
        }

        static void ClearAllChildren(object graph)
        {
            var children = ((IEnumerable)ModelT.GetProperty("children").GetValue(graph)).Cast<UnityEngine.Object>().ToList();
            var removeM = ModelT.GetMethod("RemoveChild", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (var c in children)
            {
                removeM?.Invoke(graph, new object[] { c, false });
                if (c) UnityEngine.Object.DestroyImmediate(c, true);
            }
        }

        static object AddParam(object graph, string exposedName, Type valueType, object defaultValue, Vector2 pos)
        {
            var p = ScriptableObject.CreateInstance(ParamT);
            ParamT.GetMethod("Init", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(p, new object[] { valueType });
            ParamT.GetField("m_ExposedName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?.SetValue(p, exposedName);
            ParamT.GetField("m_Exposed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?.SetValue(p, true);
            ParamT.GetProperty("value").SetValue(p, defaultValue);
            AddChild(graph, p);
            ParamT.GetMethod("AddNode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(p, new object[] { pos });
            return p;
        }

        static object AddContext(object graph, string typeName, Vector2 pos)
        {
            var t = VfxAsm.GetType(typeName) ?? throw new InvalidOperationException($"Missing VFX type {typeName}");
            var c = ScriptableObject.CreateInstance(t);
            SetUiPos(c, pos);
            AddChild(graph, c);
            return c;
        }

        static object AddBlock(object context, string typeName)
        {
            var t = VfxAsm.GetType(typeName) ?? throw new InvalidOperationException($"Missing VFX block {typeName}");
            var b = ScriptableObject.CreateInstance(t);
            AddChild(context, b);
            return b;
        }

        static object AddSetAttr(object context, string attribute, bool randomRange, object minOrVal, object maxVal = null)
        {
            var b = AddBlock(context, "UnityEditor.VFX.Block.SetAttribute");
            SetSetting(b, "attribute", attribute);
            SetSetting(b, "Random", randomRange ? "Uniform" : "Off");
            SetSetting(b, "Source", "Slot");
            var slots = GetInputSlots(b);
            if (randomRange && slots.Count >= 2)
            {
                SetSlotValue(slots[0], minOrVal);
                SetSlotValue(slots[1], maxVal);
            }
            else if (slots.Count >= 1)
            {
                SetSlotValue(slots[0], minOrVal);
            }
            return b;
        }

        static void AddColorOverLife(object outputContext, Gradient gradient)
        {
            var col = AddBlock(outputContext, "UnityEditor.VFX.Block.ColorOverLife");
            SetSetting(col, "ColorComposition", "Multiply");
            SetSetting(col, "AlphaComposition", "Multiply");
            SetSlot(col, "gradient", gradient);
        }

        static object AddOperator(object graph, string typeName, Vector2 pos)
        {
            var t = VfxAsm.GetType(typeName) ?? throw new InvalidOperationException($"Missing VFX op {typeName}");
            var op = ScriptableObject.CreateInstance(t);
            SetUiPos(op, pos);
            AddChild(graph, op);
            return op;
        }

        static void AddChild(object parent, ScriptableObject child)
        {
            ModelT.GetMethod("AddChild", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(parent, new object[] { child, -1, false });
        }

        static void SetUiPos(ScriptableObject model, Vector2 pos)
        {
            ModelT.GetProperty("position")?.SetValue(model, pos);
        }

        static void SetCapacity(object initContext, uint capacity)
        {
            var getData = ContextT.GetMethod("GetData", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var data = getData?.Invoke(initContext, null);
            if (data == null)
            {
                ContextT.GetMethod("SetDefaultData", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.Invoke(initContext, new object[] { false });
                data = getData?.Invoke(initContext, null);
            }
            if (data != null) SetSetting(data, "capacity", capacity);
        }

        static void SetSetting(object model, string settingName, object value)
        {
            for (var t = model.GetType(); t != null; t = t.BaseType)
            {
                var field = t.GetField(settingName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (field != null && field.FieldType.IsEnum && value is string enumStr)
                {
                    value = Enum.Parse(field.FieldType, enumStr);
                    break;
                }
            }

            ModelT.GetMethod("SetSettingValue", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string), typeof(object) }, null)
                .Invoke(model, new[] { settingName, value });
        }

        static List<object> GetInputSlots(object model)
            => ((IEnumerable)model.GetType().GetProperty("inputSlots").GetValue(model)).Cast<object>().ToList();

        static object GetOutSlot(object model, int index)
            => ((IEnumerable)model.GetType().GetProperty("outputSlots").GetValue(model)).Cast<object>().ElementAt(index);

        static object FindSlot(object model, string slotName)
        {
            foreach (var s in GetInputSlots(model))
            {
                string n = SlotT.GetProperty("name").GetValue(s)?.ToString();
                if (string.Equals(n, slotName, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return null;
        }

        static object FindSlotRecursive(object slot, string namePart)
        {
            string n = SlotT.GetProperty("name").GetValue(slot)?.ToString() ?? "";
            if (n.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0) return slot;
            var children = (IEnumerable)ModelT.GetProperty("children")?.GetValue(slot);
            if (children != null)
            {
                foreach (var c in children)
                {
                    var found = FindSlotRecursive(c, namePart);
                    if (found != null) return found;
                }
            }
            return null;
        }

        static void SetSlot(object model, string slotName, object val)
        {
            var s = FindSlot(model, slotName);
            if (s != null) SetSlotValue(s, val);
        }

        static void SetSlotBySubPath(object model, string namePart, object val)
        {
            foreach (var root in GetInputSlots(model))
            {
                var found = FindSlotRecursive(root, namePart);
                if (found != null) { SetSlotValue(found, val); return; }
            }
        }

        static void SetSlotValue(object slot, object val)
        {
            SlotT.GetProperty("value").SetValue(slot, val);
        }

        static void LinkParamToOp(object param, object op, string opInputName)
        {
            var outSlot = GetOutSlot(param, 0);
            var inSlot = FindSlot(op, opInputName);
            LinkSlots(outSlot, inSlot);
        }

        static void LinkSlots(object outSlot, object inSlot)
        {
            if (outSlot == null || inSlot == null) return;
            SlotT.GetMethod("Link", new[] { SlotT, typeof(bool) }).Invoke(inSlot, new[] { outSlot, false });
        }

        static void LinkContexts(object fromCtx, object toCtx)
        {
            ContextT.GetMethod("LinkTo", new[] { ContextT, typeof(int), typeof(int) })
                .Invoke(fromCtx, new object[] { toCtx, 0, 0 });
        }

        static VisualEffectAsset SaveAndCompile(object res, object graph, string assetPath)
        {
            graph.GetType().GetMethod("BuildParameterInfo", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(graph, null);
            graph.GetType().GetMethod("RecompileIfNeeded", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(graph, new object[] { false, true });
            ResExtT.GetMethod("WriteAssetWithSubAssets", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new[] { res });
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(assetPath);
        }

        static Gradient MakeFadeGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 0.7f), new GradientColorKey(new Color(0.85f, 0.85f, 0.85f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.9f, 0.55f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static Gradient MakePulseFadeGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            return g;
        }
    }
}
