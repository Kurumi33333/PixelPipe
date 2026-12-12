Shader "Echo/RockTriplanarLit"
{
    Properties
    {
        _CliffMap ("Side Rock Diffuse", 2D) = "white" {}
        _CliffBump ("Side Rock Normal", 2D) = "bump" {}
        _TopMap ("Top Isotropic Rock Diffuse", 2D) = "white" {}
        _TopBump ("Top Isotropic Rock Normal", 2D) = "bump" {}
        _MossMap ("Top Moss Diffuse", 2D) = "white" {}
        _MossBump ("Top Moss Normal", 2D) = "bump" {}
        _Color ("Rock Tint", Color) = (0.94, 0.91, 0.87, 1)
        _Scale ("World Triplanar Scale (m)", Float) = 3.8
        _BumpStrength ("Bump Strength", Range(0, 2.5)) = 0.75
        _MossMix ("Top Moss Amount", Range(0, 1)) = 0.15
        _AntiTiling ("Mountain Texture Warp", Range(0, 1)) = 0
        _Smoothness ("Stone Smoothness", Range(0, 1)) = 0.22
        _MossSmoothness ("Moss Smoothness", Range(0, 1)) = 0.14
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Echo/Shaders/EchoLightingCommon.hlsl"

        TEXTURE2D(_CliffMap);  SAMPLER(sampler_CliffMap);
        TEXTURE2D(_CliffBump); SAMPLER(sampler_CliffBump);
        TEXTURE2D(_TopMap);    TEXTURE2D(_TopBump);
        TEXTURE2D(_MossMap);   TEXTURE2D(_MossBump);

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            float _Scale;
            float _BumpStrength;
            float _MossMix;
            float _AntiTiling;
            float _Smoothness;
            float _MossSmoothness;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
        };

        float2 RotateRockUV(float2 uv, float angle)
        {
            float s, c;
            sincos(angle, s, c);
            return float2(c * uv.x - s * uv.y, s * uv.x + c * uv.y);
        }

        void SampleRockPrimaryUV(float3 wp, float sc, out float2 uvX, out float2 uvY, out float2 uvZ)
        {
            uvX = float2(wp.z + 315.0, wp.y + 12.0) / sc;
            uvY = (wp.xz + 315.0) / 3.8;
            uvZ = float2(wp.x + 315.0, wp.y + 12.0) / sc;
            if (_AntiTiling > 0.001)
            {
                // Two incommensurate low-frequency fields bend the bedding lines without extra texture reads.
                float2 warp = float2(
                    sin(wp.z * 0.071 + wp.y * 0.113) + 0.5 * sin(wp.x * 0.047 - wp.y * 0.061),
                    cos(wp.x * 0.063 - wp.y * 0.097) + 0.5 * sin(wp.z * 0.039 + wp.y * 0.083)
                ) * (0.5 * _AntiTiling);
                uvX += warp * 0.26;
                uvZ += float2(-warp.y, warp.x) * 0.24;
                uvY += warp * 0.08;
            }
        }

        float3 SampleRockTriplanarNormalWS(float3 wp, float3 wn, float3 bf, float sc)
        {
            float2 uvX, uvY, uvZ;
            SampleRockPrimaryUV(wp, sc, uvX, uvY, uvZ);

            float3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffBump, sampler_CliffBump, uvX), _BumpStrength);
            float3 nY = UnpackNormalScale(SAMPLE_TEXTURE2D(_TopBump,   sampler_CliffBump, uvY), _BumpStrength);
            float3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffBump, sampler_CliffBump, uvZ), _BumpStrength);

            // Whiteout normal blend preserving exact hemisphere sign on -X/-Y/-Z
            float3 wsX = float3(wn.x * nX.z, nX.y + wn.y, nX.x + wn.z);
            float3 wsY = float3(nY.x + wn.x, wn.y * nY.z, nY.y + wn.z);
            float3 wsZ = float3(nZ.x + wn.x, nZ.y + wn.y, wn.z * nZ.z);
            return normalize(wsX * bf.x + wsY * bf.y + wsZ * bf.z);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #pragma multi_compile_fog

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wpos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionWS = wpos;
                o.positionCS = TransformWorldToHClip(wpos);
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                o.fogFactor  = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 wp = i.positionWS;
                float3 wn = normalize(i.normalWS);

                // Industry-standard Ben Golus Whiteout Triplanar + Isotropic Top Map (zero 45-deg stripe crossing seams!)
                float3 bf = pow(abs(wn), 2.5);
                bf /= max(bf.x + bf.y + bf.z, 1e-4);

                float sc = max(_Scale, 0.5);
                float2 uvX, uvY, uvZ;
                SampleRockPrimaryUV(wp, sc, uvX, uvY, uvZ);

                half3 aR1 = SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvX).rgb * bf.x
                          + SAMPLE_TEXTURE2D(_TopMap,   sampler_CliffMap, uvY).rgb * bf.y
                          + SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvZ).rgb * bf.z;

                // Dual-scale stochastic anti-tiling pass eliminates any subtle tile repetition on wide boulders
                float2 uvX2 = float2(wp.z + 172.0, wp.y + 49.0) / (sc * 1.73);
                float2 uvY2 = (wp.xz + 172.0) / (3.8 * 1.73);
                float2 uvZ2 = float2(wp.x + 172.0, wp.y + 49.0) / (sc * 1.73);
                if (_AntiTiling > 0.001)
                {
                    uvX2 = RotateRockUV(uvX2, 0.47);
                    uvY2 = RotateRockUV(uvY2, -0.31);
                    uvZ2 = RotateRockUV(uvZ2, -0.39);
                }
                half3 aR2 = SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvX2).rgb * bf.x
                          + SAMPLE_TEXTURE2D(_TopMap,   sampler_CliffMap, uvY2).rgb * bf.y
                          + SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvZ2).rgb * bf.z;
                half3 aR = lerp(aR1, aR2, lerp(0.32h, 0.50h, _AntiTiling));
                if (_AntiTiling > 0.001)
                {
                    // At vista distance the photo's dark cracks survive mip filtering as repeated stripes.
                    // Keep broad mineral variation, but stop those cracks from becoming horizontal contour lines.
                    half mountainLum = dot(aR, half3(0.3h, 0.55h, 0.15h));
                    half3 quietRock = mountainLum + (aR - mountainLum) * 0.35h;
                    quietRock = 0.34h + (quietRock - 0.34h) * 0.48h;
                    float macro = sin(wp.x * 0.027 + wp.y * 0.019) * cos(wp.z * 0.031 - wp.y * 0.023)
                                + 0.5 * sin((wp.x + wp.z) * 0.043 + wp.y * 0.017);
                    quietRock *= 1.0h + (half)macro * 0.055h;
                    aR = lerp(aR, quietRock, _AntiTiling);
                }

                float3 N = SampleRockTriplanarNormalWS(wp, wn, bf, sc);

                // Crisp PBR stone cavity AO from rock fracture luminance + gentle organic top moss
                half rockLum = dot(aR, half3(0.3h, 0.55h, 0.15h));
                half cavity = saturate((0.36h - rockLum) * 2.1h) * lerp(1.0h, 0.25h, _AntiTiling);
                half3 albedo = aR * _Color.rgb * (1.0h - cavity * 0.30h);
                half mossWeight = 0.0h;
                if (_MossMix > 0.01)
                {
                    half3 aM = SAMPLE_TEXTURE2D(_MossMap, sampler_CliffMap, (wp.xz + 315.0) / 5.5).rgb;
                    float3 nM = UnpackNormalScale(SAMPLE_TEXTURE2D(_MossBump, sampler_CliffBump, (wp.xz + 315.0) / 5.5), 0.50);
                    half top = smoothstep(0.45, 0.92, wn.y + (aR.r - 0.42) * 0.25) * _MossMix;
                    mossWeight = top;
                    albedo = lerp(albedo, aM, top);
                    float3 rnmT = float3(wn.x, wn.y + 1.0, wn.z);
                    float3 rnmU = float3(-nM.x, nM.z, -nM.y);
                    float3 mossWN = normalize(rnmT * (dot(rnmT, rnmU) / max(rnmT.y, 1e-4)) - rnmU);
                    N = normalize(lerp(N, mossWN, top));
                }

                half smoothness = (half)lerp(_Smoothness * (1.0h - cavity * 0.45h), _MossSmoothness, saturate(mossWeight));
                half occlusion = (half)(1.0h - cavity * 0.35h);
                return EchoEvaluateStandardPBR(wp, N, i.positionCS, i.fogFactor, albedo, 0.0h, smoothness, occlusion);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;
            struct V { float4 pos : SV_POSITION; };
            V vertShadow(Attributes a)
            {
                V v;
                float3 w = TransformObjectToWorld(a.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(a.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 ld = normalize(_LightPosition - w);
                #else
                    float3 ld = _LightDirection;
                #endif
                float4 p = TransformWorldToHClip(ApplyShadowBias(w, n, ld));
                #if UNITY_REVERSED_Z
                    p.z = min(p.z, UNITY_NEAR_CLIP_VALUE * p.w);
                #else
                    p.z = max(p.z, UNITY_NEAR_CLIP_VALUE * p.w);
                #endif
                v.pos = p;
                return v;
            }
            half4 fragShadow(V v) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            struct V { float4 pos : SV_POSITION; };
            V vertDepth(Attributes a) { V v; v.pos = TransformWorldToHClip(TransformObjectToWorld(a.positionOS.xyz)); return v; }
            half4 fragDepth(V v) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vertDN
            #pragma fragment fragDN
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            struct V
            {
                float4 pos : SV_POSITION;
                float3 wp  : TEXCOORD0;
                float3 nrm : TEXCOORD1;
            };
            V vertDN(Attributes a)
            {
                V v;
                float3 wpos = TransformObjectToWorld(a.positionOS.xyz);
                v.wp  = wpos;
                v.pos = TransformWorldToHClip(wpos);
                v.nrm = TransformObjectToWorldNormal(a.normalOS);
                return v;
            }
            void fragDN(V v, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                float3 wn = normalize(v.nrm);
                float3 bf = pow(abs(wn), 2.5);
                bf /= max(bf.x + bf.y + bf.z, 1e-4);
                float sc = max(_Scale, 0.5);
                float3 n = SampleRockTriplanarNormalWS(v.wp, wn, bf, sc);
                #if defined(_GBUFFER_NORMALS_OCT)
                    outNormalWS = half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
                #else
                    outNormalWS = half4(NormalizeNormalPerPixel(n), 0.0);
                #endif
                #ifdef _WRITE_RENDERING_LAYERS
                    outRenderingLayers = EncodeMeshRenderingLayer();
                #endif
            }
            ENDHLSL
        }
    }
}
