Shader "Echo/PixelLit"
{
    // HD-2D scenery on UV-mapped kit meshes: point-sampled pixel-art albedo, normal and roughness maps. Normal-map relief and
    // a Blinn highlight are evaluated per texel (lighting, shadows and cookie at the texel centre), so every stone, tile and
    // plank gets a crisp lit edge under a low sun: the "texture" OT2 scenery has. Includes SSAO, cookies, light shadows, haze.
    Properties
    {
        _BaseMap ("Albedo (pixel art)", 2D) = "white" {}
        _NormalMap ("Normal", 2D) = "bump" {}
        _RoughMap ("Roughness", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _NormalStrength ("Normal strength", Float) = 1.4
        _Spec ("Specular", Range(0,3)) = 0.6
        _Edge ("Lit-edge highlight", Range(0,3)) = 1.2
        _ShadowFloor ("Shadow floor (foliage self-shadow)", Range(0,1)) = 0
        _Translucency ("Back-light translucency", Range(0,1)) = 0
        _Wrap ("Light wrap", Range(0,1)) = 0.3
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _Sway ("Wind sway (units at the top)", Float) = 0
        _SwayHeight ("Sway full height", Float) = 6
        [HDR] _Emission ("Emission (window glow)", Color) = (0,0,0,0)
        _HazeColor ("Haze colour", Color) = (0.74, 0.83, 0.93, 1)
        _HazeStart ("Haze start", Float) = 45
        _HazeEnd ("Haze end", Float) = 230
        _HazeMax ("Haze max", Range(0,1)) = 0.85
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull [_Cull]
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_BaseMap); TEXTURE2D(_NormalMap); TEXTURE2D(_RoughMap); SAMPLER(sampler_point_repeat);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST; float4 _BaseMap_TexelSize; half4 _Color; half _NormalStrength; half _Spec; half _Edge; half _ShadowFloor; half _Translucency; half _Wrap; half _Cutoff; float _Cull;
            half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; float _Sway; float _SwayHeight; half4 _Emission;
        CBUFFER_END
        // wind: the object (a tree) bends with height above its origin; a slow gust per tree plus a quicker flutter per card.
        // The offset is snapped to the 1/32-unit pixel grid so foliage moves in pixel steps, like hand-animated sprites.
        float3 SwayWS(float3 posOS)
        {
            float3 wp = TransformObjectToWorld(posOS);
            if (_Sway <= 0) return wp;
            float3 root = TransformObjectToWorld(float3(0, 0, 0)); float t = _Time.y;
            float h = saturate(posOS.y / _SwayHeight); h *= h;
            float o = (sin(t * 1.1 + root.x * 0.5 + root.z * 0.3) * 0.65 + sin(t * 2.7 + wp.x * 1.7 + wp.y * 1.3) * 0.25) * _Sway * h;
            o = round(o * 32) / 32;
            return wp + float3(o, 0, o * 0.4);
        }
        float2 TexelUV(float2 uv, out float2 uvT, out float2 cell)
        {
            uvT = uv * _BaseMap_TexelSize.zw; cell = floor(uvT) + 0.5; return cell * _BaseMap_TexelSize.xy;
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct A { float4 pos : POSITION; float3 n : NORMAL; float4 t : TANGENT; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float3 wp : TEXCOORD0; float3 n : TEXCOORD1; float4 t : TEXCOORD2; float2 uv : TEXCOORD3; };
            V vert(A a)
            {
                V v; v.wp = SwayWS(a.pos.xyz); v.n = TransformObjectToWorldNormal(a.n);
                v.t = float4(TransformObjectToWorldDir(a.t.xyz), a.t.w * GetOddNegativeScale());
                v.pos = TransformWorldToHClip(v.wp); v.uv = TRANSFORM_TEX(a.uv, _BaseMap); return v;
            }
            half4 frag(V v, bool front : SV_IsFrontFace) : SV_Target
            {
                float2 uvT, cell; float2 uvS = TexelUV(v.uv, uvT, cell);
                half4 alb = SAMPLE_TEXTURE2D(_BaseMap, sampler_point_repeat, uvS) * _Color;
                clip(alb.a - _Cutoff);
                // world position of this texel's centre (solve d(world)/d(texel) from screen derivatives), clamped at seams
                float2 dux = ddx(uvT), duy = ddy(uvT); float3 dpx = ddx(v.wp), dpy = ddy(v.wp);
                float det = dux.x * duy.y - dux.y * duy.x;
                float3 off = 0;
                if (abs(det) > 1e-8)
                {
                    float2 d = cell - uvT;
                    float a = ( duy.y * d.x - duy.x * d.y) / det, b = (-dux.y * d.x + dux.x * d.y) / det;
                    off = dpx * a + dpy * b; off *= saturate(0.25 / max(length(off), 1e-5));
                }
                float3 wpS = v.wp + off;

                float3 n0 = normalize(v.n) * (front ? 1 : -1), t0 = normalize(v.t.xyz), b0 = cross(n0, t0) * v.t.w;
                half3 nt = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_point_repeat, uvS), _NormalStrength);
                float3 n = normalize(t0 * nt.x + b0 * nt.y + n0 * nt.z);
                half rough = SAMPLE_TEXTURE2D(_RoughMap, sampler_point_repeat, uvS).r;

                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(v.pos));
                Light ml = GetMainLight(TransformWorldToShadowCoord(wpS + n0 * 0.02), wpS, half4(1, 1, 1, 1));
                float3 view = normalize(_WorldSpaceCameraPos - wpS);
                half nl = saturate((dot(n, ml.direction) + _Wrap) / (1 + _Wrap));
                half gloss = exp2(10 * (1 - rough) + 1);
                half spec = pow(saturate(dot(n, normalize(ml.direction + view))), gloss) * _Spec * (1 - rough) * 4;
                // lit-edge highlight: texels whose relief normal turns toward the sun more than the surface does (the upper
                // bevel of every stone, tile and plank) get a crisp bright rim, the pixel-art highlight OT2 scenery has
                half edge = saturate((dot(n, ml.direction) - dot(n0, ml.direction)) * 4) * _Edge;
                half sh = lerp(_ShadowFloor, 1, ml.shadowAttenuation);
                half trans = saturate(dot(-n, ml.direction)) * _Translucency;   // leaves glow a little when lit from behind
                half3 lit = ml.color * ((nl + (spec + edge) * nl) * sh + trans * sh) * ao.directAmbientOcclusion;
                #ifdef _ADDITIONAL_LIGHTS
                uint cnt = GetAdditionalLightsCount();
                for (uint i = 0u; i < cnt; i++)
                {
                    Light l = GetAdditionalLight(i, wpS, half4(1, 1, 1, 1));
                    half ln = saturate(dot(n, l.direction) * 0.7 + 0.3);
                    half ls = pow(saturate(dot(n, normalize(l.direction + view))), gloss) * _Spec * (1 - rough) * 4;
                    lit += l.color * l.distanceAttenuation * l.shadowAttenuation * (ln + ls * ln);
                }
                #endif
                half3 amb = SampleSH(n) * ao.indirectAmbientOcclusion;
                half3 rgb = alb.rgb * (amb + lit);
                rgb = lerp(rgb, _HazeColor.rgb, saturate((distance(wpS, _WorldSpaceCameraPos) - _HazeStart) / (_HazeEnd - _HazeStart)) * _HazeMax);
                rgb += _Emission.rgb;
                return half4(rgb, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            struct A { float4 pos : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a)
            {
                V v; float3 wp = SwayWS(a.pos.xyz), wn = TransformObjectToWorldNormal(a.n);
                v.pos = TransformWorldToHClip(ApplyShadowBias(wp, wn, _LightDirection));
                #if UNITY_REVERSED_Z
                v.pos.z = min(v.pos.z, UNITY_NEAR_CLIP_VALUE);
                #else
                v.pos.z = max(v.pos.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                v.uv = TRANSFORM_TEX(a.uv, _BaseMap); return v;
            }
            half4 frag(V v) : SV_Target { float2 t, c; clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_point_repeat, TexelUV(v.uv, t, c)).a * _Color.a - _Cutoff); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformWorldToHClip(SwayWS(a.pos.xyz)); v.uv = TRANSFORM_TEX(a.uv, _BaseMap); return v; }
            half4 frag(V v) : SV_Target { float2 t, c; clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_point_repeat, TexelUV(v.uv, t, c)).a * _Color.a - _Cutoff); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 pos : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float2 uv : TEXCOORD1; };
            V vert(A a) { V v; v.pos = TransformWorldToHClip(SwayWS(a.pos.xyz)); v.n = TransformObjectToWorldNormal(a.n); v.uv = TRANSFORM_TEX(a.uv, _BaseMap); return v; }
            half4 frag(V v) : SV_Target { float2 t, c; clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_point_repeat, TexelUV(v.uv, t, c)).a * _Color.a - _Cutoff); return half4(normalize(v.n), 0); }
            ENDHLSL
        }
    }
}
