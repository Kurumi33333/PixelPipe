Shader "Echo/PixelShade"
{
    // A soft dark pad under a glowing pixelfx, cast from the body sprite's own alpha: the official gallery shows its effects on a dark backdrop, which is what makes the light
    // jump out. On bright ground the same pad (darkness only where the glow is, blurred) restores that contrast (handbook §540).
    Properties { _ZT ("ZTest", Float) = 8 _Push ("Push to camera (m)", Float) = 0 _MainTex ("Glow sheet", 2D) = "black" {} _Blur ("Blur texels", Range(0, 16)) = 3 _Shade ("Darkness", Range(0, 1)) = 0.55 }
    SubShader
    {
        Tags { "Queue"="Transparent-1" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [_ZT] Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Push; TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex); float4 _MainTex_TexelSize;
            half _Blur; half _Shade;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; float3 wp = TransformObjectToWorld(a.pos.xyz); wp += normalize(_WorldSpaceCameraPos - wp) * _Push; v.pos = TransformWorldToHClip(wp); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target
            {
                half sum = 0, wsum = 0;
                [unroll] for (int x = -2; x <= 2; x++)
                [unroll] for (int y = -2; y <= 2; y++)
                {
                    half w = (3 - abs(x)) * (3 - abs(y));
                    sum += SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(x, y) * _MainTex_TexelSize.xy * _Blur).a * w; wsum += w;
                }
                half a = saturate(sum / wsum * 1.6) * _Shade;
                return half4(0.02, 0.04, 0.09, a);
            }
            ENDHLSL
        }
    }
}
