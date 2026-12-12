// UI-on-a-quad: shows a UI Toolkit render texture in the 3D view BEFORE post-processing, and lifts its bright parts above 1.0 (HDR)
// so URP's Bloom picks them up. UI Toolkit colours cannot exceed 1, so the lift happens here.
Shader "Echo/UiGlow"
{
    Properties { _MainTex("UI", 2D) = "white" {} _Boost("Glow boost", Float) = 3.0 _Knee("Glow knee", Range(0,1)) = 0.55 }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+100" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One OneMinusSrcAlpha   // the render texture is premultiplied-ish: rgb already carries alpha
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _Boost, _Knee;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(v.uv.x, v.uv.y));
                half3 rgb = c.rgb / max(c.a, 1e-4);                 // straight colour
                half l = max(rgb.r, max(rgb.g, rgb.b));
                half g = smoothstep(_Knee, 1.0, l);                   // only the brightest strokes glow
                rgb *= 1.0 + g * (_Boost - 1.0);
                return half4(rgb * c.a, c.a);
            }
            ENDHLSL
        }
    }
}
