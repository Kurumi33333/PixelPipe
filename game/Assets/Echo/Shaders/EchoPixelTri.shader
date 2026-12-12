Shader "Echo/PixelTriplanar"
{
    // HD-2D scenery: a pixel-art material texture projected onto each face's own plane at a fixed texel density
    // (32 texels per world unit, the characters' density), point-sampled. Lighting and shadows are evaluated at the
    // texel centre, so shading steps stay on the pixel grid. _UseVertexColor tints flat parts from the kit's colours.
    Properties
    {
        _MainTex ("Material (tileable pixel art)", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _TexelsPerUnit ("Texels per unit", Float) = 32
        _UseVertexColor ("Use vertex colour", Float) = 0
        _Wrap ("Light wrap", Range(0,1)) = 0.25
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
        TEXTURE2D(_MainTex); SAMPLER(sampler_point_repeat);
        CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; float _TexelsPerUnit; half _UseVertexColor; half _Wrap;
            half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; CBUFFER_END
        // aerial perspective: far scenery fades toward the horizon colour (explicit, so it never depends on fog variants)
        half3 Haze(half3 c, float3 wp)
        {
            float d = distance(wp, _WorldSpaceCameraPos);
            return lerp(c, _HazeColor.rgb, saturate((d - _HazeStart) / (_HazeEnd - _HazeStart)) * _HazeMax);
        }

        // face plane basis: horizontal tangent along the face, second axis down the face (walls: up, roofs: down-slope)
        void Basis(float3 n, out float3 t, out float3 b)
        {
            if (abs(n.y) > 0.92) { t = float3(1, 0, 0); b = float3(0, 0, 1); }
            else { t = normalize(float3(-n.z, 0, n.x)); b = normalize(cross(n, t)); }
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
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct A { float4 pos : POSITION; float3 n : NORMAL; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float3 wp : TEXCOORD0; float3 n : TEXCOORD1; half4 col : COLOR; half fog : TEXCOORD2; };
            V vert(A a)
            {
                V v; v.wp = TransformObjectToWorld(a.pos.xyz); v.n = TransformObjectToWorldNormal(a.n);
                v.pos = TransformWorldToHClip(v.wp); v.col = a.col; v.fog = ComputeFogFactor(v.pos.z); return v;
            }
            half4 frag(V v) : SV_Target
            {
                float3 n = normalize(v.n), t, b; Basis(n, t, b);
                float2 uv = float2(dot(v.wp, t), dot(v.wp, b)) * _TexelsPerUnit;
                float2 cell = floor(uv) + 0.5;                                   // texel centre
                float3 wpSnap = v.wp + t * ((cell.x - uv.x) / _TexelsPerUnit) + b * ((cell.y - uv.y) / _TexelsPerUnit);
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_point_repeat, cell * _MainTex_TexelSize.xy);
                half3 albedo = tex.rgb * _Color.rgb * lerp(half3(1, 1, 1), v.col.rgb, _UseVertexColor);

                float4 sc = TransformWorldToShadowCoord(wpSnap + n * 0.02);
                Light ml = GetMainLight(sc, wpSnap, half4(1, 1, 1, 1));   // with cookie (dappled canopy light)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(v.pos));
                half nl = saturate((dot(n, ml.direction) + _Wrap) / (1 + _Wrap));
                half3 lit = ml.color * nl * ml.shadowAttenuation * ao.directAmbientOcclusion;
                #ifdef _ADDITIONAL_LIGHTS
                uint cnt = GetAdditionalLightsCount();
                for (uint i = 0u; i < cnt; i++)
                {
                    Light l = GetAdditionalLight(i, wpSnap, half4(1, 1, 1, 1));
                    lit += l.color * l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction) * 0.6 + 0.4);
                }
                #endif
                half3 amb = SampleSH(n) * ao.indirectAmbientOcclusion;
                half3 rgb = albedo * (amb + lit);
                rgb = Haze(rgb, v.wp);
                return half4(rgb, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            float4 vert(A a) : SV_POSITION
            {
                float3 wp = TransformObjectToWorld(a.pos.xyz), wn = TransformObjectToWorldNormal(a.n);
                float4 p = TransformWorldToHClip(ApplyShadowBias(wp, wn, _LightDirection));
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
