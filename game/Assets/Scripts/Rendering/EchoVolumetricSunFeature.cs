using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>
    /// Half-resolution shadow-mapped &amp; cloud-cookie-modulated 3D volumetric sunbeam renderer feature
    /// for Unity 6.3 URP RenderGraph. Zero scatter is added inside shadowed valleys.
    /// </summary>
    public sealed class EchoVolumetricSunFeature : ScriptableRendererFeature
    {
        [Serializable]
        public sealed class Settings
        {
            public Material material;
            public RenderPassEvent renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            [Range(0f, 3f)] public float intensity = 0.55f;
            [Range(10f, 120f)] public float maxDistance = 48f;
            [Range(-0.2f, 0.9f)] public float anisotropy = 0.62f;
            public float heightBase = 0f;
            [Range(0f, 1f)] public float heightFalloff = 0.14f;
            public Color tint = new Color(1.0f, 0.86f, 0.62f, 1f);
            [Header("Far Aerial Perspective")]
            public float aerialStart = 33f;
            [Range(0f, 0.1f)] public float aerialDensity = 0.020f;
            [Range(0f, 0.85f)] public float aerialMaxMix = 0.52f;
            public Color aerialCoolColor = new Color(0.16f, 0.22f, 0.30f, 1f);
            public Color aerialWarmColor = new Color(0.44f, 0.35f, 0.23f, 1f);
        }

        public Settings settings = new Settings();
        private VolumetricSunPass m_Pass;

        public override void Create()
        {
            m_Pass = new VolumetricSunPass(settings)
            {
                renderPassEvent = settings.renderPassEvent
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (settings == null || settings.material == null) return;
            if (settings.intensity <= 0.001f && settings.aerialDensity <= 0.0001f) return;
            if (renderingData.cameraData.isPreviewCamera) return;
            m_Pass.renderPassEvent = settings.renderPassEvent;
            renderer.EnqueuePass(m_Pass);
        }

        private sealed class VolumetricSunPass : ScriptableRenderPass
        {
            private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
            private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
            private static readonly int AnisoId = Shader.PropertyToID("_Anisotropy");
            private static readonly int HeightBaseId = Shader.PropertyToID("_HeightBase");
            private static readonly int HeightFalloffId = Shader.PropertyToID("_HeightFalloff");
            private static readonly int TintId = Shader.PropertyToID("_Tint");
            private static readonly int VolTexId = Shader.PropertyToID("_VolumetricTex");
            private static readonly int AerialStartId = Shader.PropertyToID("_AerialStart");
            private static readonly int AerialDensityId = Shader.PropertyToID("_AerialDensity");
            private static readonly int AerialMaxMixId = Shader.PropertyToID("_AerialMaxMix");
            private static readonly int AerialCoolId = Shader.PropertyToID("_AerialCoolColor");
            private static readonly int AerialWarmId = Shader.PropertyToID("_AerialWarmColor");

            private readonly Settings m_Settings;

            public VolumetricSunPass(Settings settings)
            {
                m_Settings = settings;
                profilingSampler = new ProfilingSampler("EchoVolumetricSun");
            }

            private sealed class RaymarchPassData
            {
                public Material material;
            }

            private sealed class CompositePassData
            {
                public Material material;
                public TextureHandle source;
                public TextureHandle volumetric;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resourceData = frameData.Get<UniversalResourceData>();
                var cameraData = frameData.Get<UniversalCameraData>();
                if (resourceData.isActiveTargetBackBuffer || !resourceData.activeColorTexture.IsValid()) return;

                Material mat = m_Settings.material;
                mat.SetFloat(IntensityId, m_Settings.intensity);
                mat.SetFloat(MaxDistId, m_Settings.maxDistance);
                mat.SetFloat(AnisoId, m_Settings.anisotropy);
                mat.SetFloat(HeightBaseId, m_Settings.heightBase);
                mat.SetFloat(HeightFalloffId, m_Settings.heightFalloff);
                mat.SetColor(TintId, m_Settings.tint);
                mat.SetFloat(AerialStartId, m_Settings.aerialStart);
                mat.SetFloat(AerialDensityId, m_Settings.aerialDensity);
                mat.SetFloat(AerialMaxMixId, m_Settings.aerialMaxMix);
                mat.SetColor(AerialCoolId, m_Settings.aerialCoolColor);
                mat.SetColor(AerialWarmId, m_Settings.aerialWarmColor);

                var baseDesc = cameraData.cameraTargetDescriptor;
                var volDesc = baseDesc;
                volDesc.width = Mathf.Max(1, baseDesc.width / 2);
                volDesc.height = Mathf.Max(1, baseDesc.height / 2);
                volDesc.depthBufferBits = 0;
                volDesc.msaaSamples = 1;
                volDesc.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                TextureHandle volTex = UniversalRenderer.CreateRenderGraphTexture(renderGraph, volDesc, "_EchoVolumetricSunHalf", false, FilterMode.Bilinear);

                using (var builder = renderGraph.AddRasterRenderPass<RaymarchPassData>("EchoVolumetricRaymarch", out var passData, profilingSampler))
                {
                    passData.material = mat;
                    builder.UseAllGlobalTextures(true);
                    if (resourceData.cameraDepthTexture.IsValid())
                        builder.UseTexture(resourceData.cameraDepthTexture, AccessFlags.Read);
                    if (resourceData.mainShadowsTexture.IsValid())
                        builder.UseTexture(resourceData.mainShadowsTexture, AccessFlags.Read);
                    builder.SetRenderAttachment(volTex, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (RaymarchPassData data, RasterGraphContext ctx) =>
                    {
                        Blitter.BlitTexture(ctx.cmd, new Vector4(1f, 1f, 0f, 0f), data.material, 0);
                    });
                }

                var destDesc = baseDesc;
                destDesc.depthBufferBits = 0;
                destDesc.msaaSamples = 1;
                TextureHandle destColor = UniversalRenderer.CreateRenderGraphTexture(renderGraph, destDesc, "_EchoVolumetricComposite", false, FilterMode.Bilinear);
                TextureHandle srcColor = resourceData.activeColorTexture;

                using (var builder = renderGraph.AddRasterRenderPass<CompositePassData>("EchoVolumetricComposite", out var passData, profilingSampler))
                {
                    passData.material = mat;
                    passData.source = srcColor;
                    passData.volumetric = volTex;
                    builder.UseAllGlobalTextures(true);
                    builder.UseTexture(srcColor, AccessFlags.Read);
                    builder.UseTexture(volTex, AccessFlags.Read);
                    if (resourceData.cameraDepthTexture.IsValid())
                        builder.UseTexture(resourceData.cameraDepthTexture, AccessFlags.Read);
                    builder.SetRenderAttachment(destColor, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (CompositePassData data, RasterGraphContext ctx) =>
                    {
                        data.material.SetTexture(VolTexId, data.volumetric);
                        Blitter.BlitTexture(ctx.cmd, data.source, new Vector4(1f, 1f, 0f, 0f), data.material, 1);
                    });
                }

                resourceData.cameraColor = destColor;
            }
        }
    }
}
