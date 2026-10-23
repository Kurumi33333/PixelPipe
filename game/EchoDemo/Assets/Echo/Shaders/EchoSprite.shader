Shader "Echo/SpriteCutout"
{
    Properties { _MainTex ("Sprite", 2D) = "white" {} _Color ("Tint", Color) = (1,1,1,1) _Cutoff ("Cutoff", Range(0,1)) = 0.5 _Sway ("Sway", Float) = 0 }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            V vert(A a) { V v; float3 wp = TransformObjectToWorld(a.pos.xyz); a.pos.x += sin(_Time.y * 1.5 + wp.x * 0.6 + wp.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y; v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; v.col = a.col * _Color; return v; }
            half4 frag(V v) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv) * v.col;
                clip(c.a - _Cutoff);
                // fake HD-2D lighting: contact shade at the feet, warm sun from upper-left, rim on the lit silhouette edge
                half up = smoothstep(0.0, 0.6, v.uv.y);
                half3 rgb = c.rgb * lerp(0.80, 1.08, up) * half3(1.04, 1.0, 0.94);
                float2 o = _MainTex_TexelSize.xy * float2(-2.0, 2.0);
                half edge = saturate(c.a - SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + o).a) * up;
                rgb += edge * half3(0.38, 0.30, 0.16);
                return half4(rgb, 1);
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
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; half4 _Color; half _Cutoff; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target { clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a - _Cutoff); return 0; }
            ENDHLSL
        }
    }
}
