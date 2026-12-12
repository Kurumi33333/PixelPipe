Shader "Echo/TerraceStoneLit"
{
    Properties
    {
        _MainTex ("Stone Albedo", 2D) = "white" {}
        _BumpMap ("Stone Normal", 2D) = "bump" {}
        _Color ("Tint", Color) = (0.94, 0.92, 0.89, 1)
        _BumpScale ("Bump Scale", Range(0, 2.5)) = 1.35
        _DetailBump ("Micro Grain Bump", Range(0, 1)) = 0.28
        _Cavity ("Mortar & Bevel Cavity", Range(0, 1)) = 0.25
        _BevelLift ("Step Nosing Edge Highlight", Range(0, 0.5)) = 0.08
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            half4 _Color;
            float _BumpScale;
            float _DetailBump;
            float _Cavity;
            float _BevelLift;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float4 tangentOS  : TANGENT;
            float2 uv0        : TEXCOORD0;
        };

        // Analytical cotangent frame fallback when mesh has zero/degenerate tangents
        float3x3 CotangentFrame(float3 N, float3 p, float2 uv)
        {
            float3 dp1  = ddx(p);
            float3 dp2  = ddy(p);
            float2 duv1 = ddx(uv);
            float2 duv2 = ddy(uv);
            float3 dp2perp = cross(dp2, N);
            float3 dp1perp = cross(N, dp1);
            float3 T = dp2perp * duv1.x + dp1perp * duv2.x;
            float3 B = dp2perp * duv1.y + dp1perp * duv2.y;
            float invmax = rsqrt(max(dot(T, T), dot(B, B)) + 1e-8);
            return float3x3(T * invmax, B * invmax, N);
        }

        float3 SampleStoneNormalWS(float3 wp, float3 wn, float4 tangentWS, float2 uv)
        {
            float3 nMain = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv), _BumpScale);
            float3 nMicro = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv * 2.73 + float2(0.37, 0.71)), _BumpScale * _DetailBump);
            float3 nTS = normalize(float3(nMain.xy + nMicro.xy * 0.55, max(0.2, nMain.z)));

            float3x3 TBN;
            float tLen2 = dot(tangentWS.xyz, tangentWS.xyz);
            if (tLen2 > 0.05)
            {
                float3 T = normalize(tangentWS.xyz - wn * dot(tangentWS.xyz, wn));
                float signW = (tangentWS.w >= 0.0) ? 1.0 : -1.0;
                float3 B = normalize(cross(wn, T)) * signW;
                TBN = float3x3(T, B, wn);
            }
            else
            {
                TBN = CotangentFrame(wn, wp, uv);
            }
            return normalize(mul(nTS, TBN));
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
            #pragma multi_compile_fog

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wpos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionWS = wpos;
                o.positionCS = TransformWorldToHClip(wpos);
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                float3 tws   = TransformObjectToWorldDir(v.tangentOS.xyz);
                o.tangentWS  = float4(tws, v.tangentOS.w * GetOddNegativeScale());
                o.uv         = TRANSFORM_TEX(v.uv0, _MainTex);
                o.fogFactor  = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 wp = i.positionWS;
                float3 wn = normalize(i.normalWS);
                float2 uv = i.uv;

                // Native full-resolution 1024x1024 Mip 0 stone albedo + subtle mineral detail grain (zero forced Mip2 blur)
                half3 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb;
                half3 microCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv * 2.73 + float2(0.37, 0.71)).rgb;
                half microLum = dot(microCol, half3(0.3, 0.55, 0.15));
                half stoneLum = dot(texCol, half3(0.3, 0.55, 0.15));

                float3 N = SampleStoneNormalWS(wp, wn, i.tangentWS, uv);

                // Balanced mortar crevice AO + per-block warm sandstone vs cool slate variation
                half crevice = saturate((0.42h - stoneLum) * 2.2h);
                half cavityDark = saturate(crevice * (half)(_Cavity * 1.45));
                float2 buv = floor(uv * 3.0);
                float3 bwp = floor(wp * 1.15 + 0.25);
                half bh1 = (half)frac(sin(dot(buv, float2(127.1, 311.7)) + dot(bwp, float3(17.3, 59.1, 113.7))) * 43758.5453);
                half bh2 = (half)frac(sin(dot(buv, float2(269.5, 183.3)) + dot(bwp, float3(97.1, 31.7, 71.3))) * 24634.6345);
                half3 blockTint = lerp(half3(0.95h, 0.98h, 1.03h), half3(1.05h, 1.01h, 0.94h), bh1) * lerp(0.95h, 1.04h, bh2);
                blockTint = lerp(half3(1.0h, 1.0h, 1.0h), blockTint, 1.0h - crevice * 0.85h);

                half bevelMask = smoothstep(0.48, 0.76, wn.y) * (1.0 - smoothstep(0.86, 0.98, wn.y));
                half topChamfer = saturate((half)((N.y - wn.y) * 1.6) + bevelMask);
                half3 albedo = texCol * _Color.rgb * blockTint;
                albedo *= (0.95h + microLum * 0.10h);
                albedo *= (1.0h - cavityDark);
                albedo += (half)(topChamfer * _BevelLift) * half3(0.18, 0.16, 0.13);

                float4 shadowCoord = TransformWorldToShadowCoord(wp);
                Light mainLight = GetMainLight(shadowCoord, wp, half4(1, 1, 1, 1));
                float3 L = mainLight.direction;
                half ndotl = saturate(dot(N, L));

                half mortarOcc = 1.0h - cavityDark * 0.28h;
                half3 ambient = SampleSH(N) * mortarOcc;
                half aoDirect = mortarOcc;
                #ifdef _SCREEN_SPACE_OCCLUSION
                    float2 scrUV = GetNormalizedScreenSpaceUV(i.positionCS);
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(scrUV);
                    ambient *= ao.indirectAmbientOcclusion;
                    aoDirect *= ao.directAmbientOcclusion;
                #endif
                ndotl *= aoDirect;

                half3 direct = mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation * ndotl);
                #ifdef _ADDITIONAL_LIGHTS
                    uint count = GetAdditionalLightsCount();
                    for (uint li = 0u; li < count; ++li)
                    {
                        Light l = GetAdditionalLight(li, wp);
                        direct += l.color * (l.distanceAttenuation * l.shadowAttenuation * saturate(dot(N, l.direction)));
                    }
                #endif

                // Gentle matte step-nosing bevel lift (zero harsh Blinn-Phong specular glare)
                half sunFacing = smoothstep(0.0h, 0.25h, (half)dot(N, L));
                half bevel = saturate((dot(N, L) - dot(wn, L)) * 2.4h + bevelMask * 0.25h);
                half mossHint = saturate((texCol.g - max(texCol.r, texCol.b)) * 3.0h);
                half stoneBevelMask = lerp(0.85h, 0.20h, mossHint) * (1.0h - crevice * 0.80h);
                half3 stoneRim = mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation * aoDirect * sunFacing) * stoneBevelMask * (bevel * 0.12h);

                half3 col = albedo * 0.88h * (ambient + direct) + stoneRim;
                col = MixFog(col, i.fogFactor);
                return half4(col, 1.0);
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
                float4 pos       : SV_POSITION;
                float3 wp        : TEXCOORD0;
                float3 nrm       : TEXCOORD1;
                float4 tangentWS : TEXCOORD2;
                float2 uv        : TEXCOORD3;
            };
            V vertDN(Attributes a)
            {
                V v;
                float3 wpos = TransformObjectToWorld(a.positionOS.xyz);
                v.wp        = wpos;
                v.pos       = TransformWorldToHClip(wpos);
                v.nrm       = TransformObjectToWorldNormal(a.normalOS);
                float3 tws  = TransformObjectToWorldDir(a.tangentOS.xyz);
                v.tangentWS = float4(tws, a.tangentOS.w * GetOddNegativeScale());
                v.uv        = TRANSFORM_TEX(a.uv0, _MainTex);
                return v;
            }
            void fragDN(V v, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                float3 wn = normalize(v.nrm);
                float3 n = SampleStoneNormalWS(v.wp, wn, v.tangentWS, v.uv);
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
