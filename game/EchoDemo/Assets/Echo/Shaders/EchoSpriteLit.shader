Shader "Echo/SpriteLit"
{
    Properties { _MainTex ("Sprite", 2D) = "white" {} _Color ("Tint", Color) = (1,1,1,1) _Cutoff ("Cutoff", Range(0,1)) = 0.5 _Sway ("Sway", Float) = 0 _Bump ("Bump", Float) = 2.2
        _HazeColor ("Haze colour", Color) = (0.74, 0.83, 0.93, 1) _HazeStart ("Haze start", Float) = 45 _HazeEnd ("Haze end", Float) = 230 _HazeMax ("Haze max", Range(0,1)) = 0.85 }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite On
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; float3 wp : TEXCOORD1; };
            V vert(A a)
            {
                V v; float3 wp = TransformObjectToWorld(a.pos.xyz);
                a.pos.x += sin(_Time.y * 1.5 + wp.x * 0.6 + wp.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y;
                v.wp = TransformObjectToWorld(a.pos.xyz); v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; v.col = a.col * _Color; return v;
            }
            half Luma(half3 c) { return dot(c, half3(0.3, 0.59, 0.11)); }
            half4 frag(V v) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv) * v.col;
                clip(c.a - _Cutoff);
                float2 t = _MainTex_TexelSize.xy * 1.5;
                half4 sx0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(t.x, 0)), sx1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(t.x, 0));
                half4 sy0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(0, t.y)), sy1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(0, t.y));
                // height = brightness (dark crevices recede) + alpha (silhouette rounds off); normals from its gradient
                half hx = (Luma(sx1.rgb) * sx1.a - Luma(sx0.rgb) * sx0.a) + (sx1.a - sx0.a) * 0.9;
                half hy = (Luma(sy1.rgb) * sy1.a - Luma(sy0.rgb) * sy0.a) + (sy1.a - sy0.a) * 0.9;
                float3 n = normalize(float3(-hx * _Bump, -hy * _Bump, -1.0 * 0.9) + float3(0, 0.30, 0));
                n = normalize(float3(n.x, n.y, n.z)); // x=right, y=up, z toward the camera is -z in world
                // 3D scenery casts sun shadows; the upright sprite samples them per pixel (no effect when the sun has no shadows)
                Light ml = GetMainLight(TransformWorldToShadowCoord(v.wp + float3(0, 0, -0.15)), v.wp, half4(1, 1, 1, 1));
                half3 lit = ml.color * saturate(dot(n, normalize(ml.direction)) * 0.6 + 0.4) * 0.8 * lerp(0.35, 1.0, ml.shadowAttenuation);
                half3 amb = SampleSH(half3(0, 1, 0));   // scene ambient (flat), same value the 3D scenery uses
                #ifdef _ADDITIONAL_LIGHTS
                uint cnt = GetAdditionalLightsCount();
                for (uint i = 0u; i < cnt; i++)
                {
                    Light l = GetAdditionalLight(i, v.wp, half4(1, 1, 1, 1)); l.distanceAttenuation *= l.shadowAttenuation;
                    lit += l.color * l.distanceAttenuation * saturate(dot(n, l.direction) * 0.7 + 0.45) * 1.6;
                }
                #endif
                half up = smoothstep(0.0, 0.6, v.uv.y);
                half3 rgb = c.rgb * min(amb + lit, half3(1.3, 1.3, 1.3)) * lerp(0.86, 1.04, up);
                rgb = lerp(rgb, _HazeColor.rgb, saturate((distance(v.wp, _WorldSpaceCameraPos) - _HazeStart) / (_HazeEnd - _HazeStart)) * _HazeMax);   // aerial perspective
                return half4(rgb, 1);
            }
            ENDHLSL
        }
        Pass
        {
            // upright sprites cast sun shadows in the 3D-scenery scene (renderer shadowCastingMode decides per sprite)
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" }
            ZWrite On ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; CBUFFER_END
            float3 _LightDirection;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a)
            {
                V v; float3 wp = TransformObjectToWorld(a.pos.xyz);
                v.pos = TransformWorldToHClip(ApplyShadowBias(wp, -_LightDirection, _LightDirection));
                #if UNITY_REVERSED_Z
                v.pos.z = min(v.pos.z, UNITY_NEAR_CLIP_VALUE);
                #else
                v.pos.z = max(v.pos.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                v.uv = a.uv; return v;
            }
            half4 frag(V v) : SV_Target { clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a - _Cutoff); return 0; }
            ENDHLSL
        }
        Pass
        {
            // depth + normals prepass (used by SSAO and, when that prepass runs, by depth of field): sprites must be in it
            Name "DepthNormals" Tags { "LightMode"="DepthNormals" }
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a - _Cutoff);
                return half4(normalize(-GetViewForwardDir()), 0);   // upright card facing the camera
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target { clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a - _Cutoff); return 0; }
            ENDHLSL
        }
    }
}
