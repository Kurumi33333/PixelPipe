Shader "Echo/PixelHalo"
{
    // §602: a soft, saturated halo in the effect's element colour, drawn additively under the crisp body. It is the body's own alpha,
    // blurred wide (two rings of taps), so every sheet gets a glow of its own shape, not a white one. HDR gain > 1 lets the scene Bloom
    // spread it further. Colour comes from _Tint only: the halo never goes white, the body keeps the white-hot core.
    Properties { _ZT ("ZTest", Float) = 8 _Push ("Push to camera (m)", Float) = 0 _MainTex ("Sprite", 2D) = "white" {} _Tint ("Halo colour", Color) = (1,0.5,0.1,1) _Gain ("Gain", Float) = 1.5 _Rad ("Radius (texels)", Float) = 7 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [_ZT] Blend One One
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Push; TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex); float4 _MainTex_TexelSize; half4 _Tint; half _Gain, _Rad;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            V vert(A a) { V v; float3 wp = TransformObjectToWorld(a.pos.xyz); wp += normalize(_WorldSpaceCameraPos - wp) * _Push; v.pos = TransformWorldToHClip(wp); v.uv = a.uv; v.col = a.col; return v; }
            half Lum(float2 uv) { half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv); return c.a * max(c.r, max(c.g, c.b)); }
            half4 frag(V v) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy;
                half s = Lum(v.uv) * 2.0;
                [unroll] for (int i = 0; i < 8; i++)
                {
                    float a = i * 0.785398; float2 d = float2(cos(a), sin(a));
                    s += Lum(v.uv + d * t * _Rad * 0.45) * 1.2 + Lum(v.uv + d * t * _Rad) * 0.7;
                }
                s /= 17.6;
                return half4(_Tint.rgb * smoothstep(0.0, 0.6, s) * _Gain * v.col.a, 1);
            }
            ENDHLSL
        }
    }
}
