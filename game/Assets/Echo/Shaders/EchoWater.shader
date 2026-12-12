Shader "Echo/WaterGlint"
{
    Properties { _MainTex ("Glint", 2D) = "black" {} _Tint ("Tint", Color) = (0.8,0.95,1,1) }
    SubShader
    {
        Tags { "Queue"="Transparent+2" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off Blend SrcAlpha One
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; half4 _Tint; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformObjectToHClip(a.pos.xyz); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target
            {
                float2 uv = v.uv * float2(7, 5);
                half a = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv + float2(_Time.y * 0.015, _Time.y * 0.008)).r;
                half b = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv * 1.37 - float2(_Time.y * 0.011, -_Time.y * 0.013) + 0.31).r;
                half tw = 0.55 + 0.45 * sin(_Time.y * 3.0 + (v.uv.x * 40 + v.uv.y * 23));
                half g = saturate(a * 1.2 + b * 1.0) * tw;
                float2 d = (v.uv - 0.5) * 2; half m = 1 - smoothstep(0.78, 0.98, dot(d, d));   // stay inside the ellipse of water
                return half4(_Tint.rgb * 1.4, g * m * 0.9);
            }
            ENDHLSL
        }
    }
}
