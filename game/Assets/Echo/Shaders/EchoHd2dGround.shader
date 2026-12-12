Shader "Echo/Hd2dGround"
{
    Properties
    {
        _MainTex ("Pixel art albedo", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _TexelsPerUnit ("World texel grid (pixels per unit)", Float) = 32
        _NormalMap ("Normal", 2D) = "bump" {}
        _NormalStrength ("Normal strength", Range(0,2)) = 1
        _GridStrength ("Subtle grid", Range(0,0.2)) = 0.035
        _HD2DBaseHeight ("Prop base height", Float) = 0
        _HD2DContactStrength ("Contact darkening", Range(0,0.5)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST; float4 _MainTex_TexelSize;
                half4 _Color; float _TexelsPerUnit; half _NormalStrength; half _GridStrength;
                float _HD2DBaseHeight; half _HD2DContactStrength;
            CBUFFER_END
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
            V vert(A i)
            {
                V o; o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS); o.normalWS = TransformObjectToWorldNormal(i.normalOS); return o;
            }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 weights = pow(abs(n), 4); weights /= max(weights.x + weights.y + weights.z, 1e-4);
                // Snap world projected coordinates to the fixed 1/32 m texel lattice. This keeps texture detail anchored
                // to the ground as the camera moves and prevents sub-texel shimmer while preserving 3D parallax/depth.
                float density = max(_TexelsPerUnit, 1.0);
                float2 worldUvX = i.positionWS.zy * density;
                float2 worldUvY = i.positionWS.xz * density;
                float2 worldUvZ = i.positionWS.xy * density;
                float2 cellX = floor(worldUvX) + 0.5, cellY = floor(worldUvY) + 0.5, cellZ = floor(worldUvZ) + 0.5;
                half3 cx = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (cellX / density) * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
                half3 cy = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (cellY / density) * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
                half3 cz = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (cellZ / density) * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
                float grid = max(max(frac(worldUvX.x), frac(worldUvX.y)), max(max(frac(worldUvY.x), frac(worldUvY.y)), max(frac(worldUvZ.x), frac(worldUvZ.y))));
                half gridShade = 1.0h - _GridStrength * (1.0h - step(0.08, grid));
                half3 albedo = (cx * weights.x + cy * weights.y + cz * weights.z) * _Color.rgb * gridShade;
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half nl = saturate(dot(n, mainLight.direction));
                half3 lighting = SampleSH(n) * ao.indirectAmbientOcclusion + mainLight.color * nl * mainLight.shadowAttenuation * ao.directAmbientOcclusion;
                #ifdef _ADDITIONAL_LIGHTS
                uint count = GetAdditionalLightsCount();
                for (uint j = 0; j < count; j++) { Light l = GetAdditionalLight(j, i.positionWS); lighting += l.color * l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction)); }
                #endif
                // A narrow fade from each renderer's bounds base supplies contact grounding without flattening its depth.
                half contact = 1.0h - _HD2DContactStrength * (1.0h - smoothstep(0.015, 0.22, i.positionWS.y - _HD2DBaseHeight));
                return half4(albedo * lighting * contact, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float4 ShadowVertex(float4 positionOS : POSITION, float3 normalOS : NORMAL) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(positionOS.xyz);
                return TransformWorldToHClip(ApplyShadowBias(positionWS, TransformObjectToWorldNormal(normalOS), _LightDirection));
            }
            half4 ShadowFragment() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
