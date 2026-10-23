Shader "Echo/PixelGround"
{
    // HD-2D ground: one organic layer map (ground_splat.png, see backend/scripts/make_splat.py) picks per ground texel which
    // AI pixel-art material shows (grass, dry grass, dirt, flagstone, sand, water). Lookups use world XZ, so every surface
    // with this material (ground, terrace tops) shares one continuous map. Borders are jittered per texel into pixel steps;
    // nothing is blended, so the ground stays pixel art while losing the tile patchwork. Lit like Echo/PixelTriplanar.
    Properties
    {
        _Splat ("Layer map (R = layer * 40, G = shade)", 2D) = "black" {}
        _SplatRect ("Map rect: x0, z0, width, depth", Vector) = (-50, -32, 100, 64)
        _L0 ("Grass", 2D) = "white" {}
        _L1 ("Dry grass", 2D) = "white" {}
        _L2 ("Dirt", 2D) = "white" {}
        _L3 ("Flagstone", 2D) = "white" {}
        _L4 ("Sand", 2D) = "white" {}
        _Water ("Water colour", Color) = (0.17, 0.33, 0.42, 1)
        _Sky ("Sky reflection colour", Color) = (0.62, 0.78, 0.95, 1)
        _TexelsPerUnit ("Texels per unit", Float) = 48
        _Jitter ("Border jitter (units)", Float) = 0.35
        _Wrap ("Light wrap", Range(0,1)) = 0.35
        _HazeColor ("Haze colour", Color) = (0.74, 0.83, 0.93, 1)
        _HazeStart ("Haze start", Float) = 45
        _HazeEnd ("Haze end", Float) = 230
        _HazeMax ("Haze max", Range(0,1)) = 0.85
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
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
            TEXTURE2D(_Splat); TEXTURE2D(_L0); TEXTURE2D(_L1); TEXTURE2D(_L2); TEXTURE2D(_L3); TEXTURE2D(_L4); SAMPLER(sampler_point_repeat); SAMPLER(sampler_point_clamp);
            CBUFFER_START(UnityPerMaterial)
                float4 _Splat_TexelSize; float4 _SplatRect; float4 _L0_TexelSize; float4 _L1_TexelSize; float4 _L2_TexelSize; float4 _L3_TexelSize; float4 _L4_TexelSize;
                half4 _Water; half4 _Sky; float _TexelsPerUnit; float _Jitter; half _Wrap; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax;
            CBUFFER_END
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 wp : TEXCOORD0; float3 n : TEXCOORD1; };
            V vert(A a) { V v; v.wp = TransformObjectToWorld(a.pos.xyz); v.n = TransformObjectToWorldNormal(a.n); v.pos = TransformWorldToHClip(v.wp); return v; }
            float2 Hash(float2 p) { p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3))); return frac(sin(p) * 43758.5453) - 0.5; }
            half3 Layer(TEXTURE2D_PARAM(t, s), float4 ts, float2 cell) { return SAMPLE_TEXTURE2D(t, s, (cell + 0.5) * ts.xy).rgb; }
            half4 frag(V v) : SV_Target
            {
                float2 g = v.wp.xz * _TexelsPerUnit, cell = floor(g);
                float3 wpS = float3((cell.x + 0.5) / _TexelsPerUnit, v.wp.y, (cell.y + 0.5) / _TexelsPerUnit);
                // jitter the layer lookup per 3x3-texel cluster: borders break into ragged pixel steps instead of smooth curves
                float2 j = Hash(floor(cell / 3)) * _Jitter + Hash(cell) * _Jitter * 0.35;
                float2 suv = (wpS.xz + j - _SplatRect.xy) / _SplatRect.zw;
                half4 sp = SAMPLE_TEXTURE2D(_Splat, sampler_point_clamp, suv);
                int id = (int)round(sp.r * 255 / 40);
                // each layer is offset by a per-layer shift so their tiles never line up
                half3 alb = id == 0 ? Layer(TEXTURE2D_ARGS(_L0, sampler_point_repeat), _L0_TexelSize, cell)
                          : id == 1 ? Layer(TEXTURE2D_ARGS(_L1, sampler_point_repeat), _L1_TexelSize, cell + float2(37, 11))
                          : id == 2 ? Layer(TEXTURE2D_ARGS(_L2, sampler_point_repeat), _L2_TexelSize, cell + float2(5, 71))
                          : id == 3 ? Layer(TEXTURE2D_ARGS(_L3, sampler_point_repeat), _L3_TexelSize, cell + float2(19, 3))
                          : id == 4 ? Layer(TEXTURE2D_ARGS(_L4, sampler_point_repeat), _L4_TexelSize, cell + float2(53, 29))
                          : _Water.rgb;
                alb *= lerp(0.84, 1.1, sp.g);                       // large soft-ish wear patches (quantized below)
                alb = floor(alb * 24 + 0.5) / 24;

                float3 n = normalize(v.n);
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(v.pos));
                Light ml = GetMainLight(TransformWorldToShadowCoord(wpS + n * 0.02), wpS, half4(1, 1, 1, 1));
                half nl = saturate((dot(n, ml.direction) + _Wrap) / (1 + _Wrap));
                half3 lit = ml.color * nl * ml.shadowAttenuation * ao.directAmbientOcclusion;
                #ifdef _ADDITIONAL_LIGHTS
                uint cnt = GetAdditionalLightsCount();
                for (uint i = 0u; i < cnt; i++)
                {
                    Light l = GetAdditionalLight(i, wpS, half4(1, 1, 1, 1));
                    lit += l.color * l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction) * 0.6 + 0.4);
                }
                #endif
                half3 rgb = alb * (SampleSH(n) * ao.indirectAmbientOcclusion + lit);
                if (id == 5)
                {
                    // water: dark body + fresnel sky reflection, slow ripple bands and twinkling sun glints, all per texel
                    float3 vdir = normalize(_WorldSpaceCameraPos - wpS);
                    half fres = pow(1 - saturate(dot(vdir, n)), 3) * 0.85 + 0.12;
                    float t = _Time.y;
                    half band = step(0.72, frac(sin(cell.y * 0.37 + cell.x * 0.06 + t * 0.6) * 0.5 + 0.5 + Hash(floor(cell / 4)).x * 0.3));
                    half sun = lerp(0.45, 1.0, ml.shadowAttenuation);
                    half glint = step(0.985, frac(sin(dot(cell + floor(t * 2.5), float2(12.9898, 78.233))) * 43758.5453)) * sun;
                    half spec = pow(saturate(dot(reflect(-ml.direction, n), vdir)), 40);
                    rgb = _Water.rgb * (SampleSH(n) + ml.color * 0.35 * sun) + _Sky.rgb * fres * 0.55
                        + band * _Sky.rgb * 0.12 + (glint + spec * 1.4) * ml.color * sun;
                }
                rgb = lerp(rgb, _HazeColor.rgb, saturate((distance(wpS, _WorldSpaceCameraPos) - _HazeStart) / (_HazeEnd - _HazeStart)) * _HazeMax);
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
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            float4 vert(A a) : SV_POSITION
            {
                float4 p = TransformWorldToHClip(ApplyShadowBias(TransformObjectToWorld(a.pos.xyz), TransformObjectToWorldNormal(a.n), _LightDirection));
                #if UNITY_REVERSED_Z
                p.z = min(p.z, UNITY_NEAR_CLIP_VALUE);
                #else
                p.z = max(p.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return p;
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(float4 pos : POSITION) : SV_POSITION { return TransformObjectToHClip(pos.xyz); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformObjectToHClip(a.pos.xyz); v.n = TransformObjectToWorldNormal(a.n); return v; }
            half4 frag(V v) : SV_Target { return half4(normalize(v.n), 0); }
            ENDHLSL
        }
    }
}
