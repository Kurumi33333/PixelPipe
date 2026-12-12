Shader "Echo/PixelGlow"
{
    // The glow layer of a pixelfx sheet, added on top of the scene so it shines on bright ground too (handbook §538).
    // _Blur > 0 spreads it with a 9-tap kernel: the soft halo around the sharp light, a stand-in for bloom that touches only the effect.
    Properties { _ZT ("ZTest", Float) = 8 _Push ("Push to camera (m)", Float) = 0 _MainTex ("Glow sheet", 2D) = "black" {} _Blur ("Blur texels", Range(0, 12)) = 0 _Gain ("Gain", Range(0, 4)) = 1 }
    SubShader
    {
        Tags { "Queue"="Transparent+1" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [_ZT] Blend One One
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Push; TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex); float4 _MainTex_TexelSize;
            half _Blur; half _Gain;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            V vert(A a) { V v; float3 wp = TransformObjectToWorld(a.pos.xyz); wp += normalize(_WorldSpaceCameraPos - wp) * _Push; v.pos = TransformWorldToHClip(wp); v.uv = a.uv; v.col = a.col; return v; }
            half4 frag(V v) : SV_Target
            {
                half3 sum = 0; half wsum = 0;
                [unroll] for (int x = -1; x <= 1; x++)
                [unroll] for (int y = -1; y <= 1; y++)
                {
                    half w = (x == 0 ? 2.0 : 1.0) * (y == 0 ? 2.0 : 1.0);
                    sum += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(x, y) * _MainTex_TexelSize.xy * _Blur).rgb * w; wsum += w;
                }
                half3 c = (_Blur > 0.01 ? sum / wsum : SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).rgb) * _Gain * v.col.a;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
