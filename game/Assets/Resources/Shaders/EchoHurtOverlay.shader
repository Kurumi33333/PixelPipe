Shader "Echo/HurtOverlay"
{
    // The hurt flash for sprites whose own shader has no hurt inputs (mobs and animals on Sprites/Default, anything else): a copy of
    // the sprite drawn on top of it, white or flushed into the red ramp by its own light and shade (handbook §527). Driven per
    // renderer by EchoFeedbackHub through _HitRed / _HitWhite; with both at 0 it draws nothing.
    Properties { _MainTex ("Sprite", 2D) = "white" {} _HitRed ("Hurt flush", Range(0, 1)) = 0 _HitWhite ("Hurt white frame", Range(0, 1)) = 0 _HitElem ("Element kind (0 phys, 1 water/ice, 2 fire, 3 wind)", Float) = 0 _HitElemAmt ("Element overlay intensity", Range(0, 1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;
            half _HitRed; half _HitWhite; half _HitElem; half _HitElemAmt;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half height01 : TEXCOORD1; };
            V vert(A a)
            {
                V v;
                v.pos = TransformObjectToHClip(a.pos.xyz);
                v.uv = a.uv;
                v.height01 = saturate((half)a.pos.y * 1.25h + 0.12h);
                return v;
            }
            half4 frag(V v) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv);
                clip(c.a - 0.5);
                if (_HitWhite > 0.5h) return half4(1.85h, 1.85h, 1.85h, 1.0h);

                half q = saturate(dot(c.rgb, half3(0.3h, 0.59h, 0.11h)) * 0.75h);
                half3 hurt = q < 0.5h ? lerp(half3(0.416h, 0.063h, 0.110h), half3(0.831h, 0.165h, 0.188h), q * 2.0h) : lerp(half3(0.831h, 0.165h, 0.188h), half3(1.0h, 0.604h, 0.541h), q * 2.0h - 1.0h);
                half3 finalCol = hurt * 0.95h;

                if (_HitElemAmt > 0.01h && _HitElem > 0.5h)
                {
                    float2 ts = _MainTex_TexelSize.xy * 1.8;
                    half aMin = min(
                        min(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(ts.x, 0)).a,
                            SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(ts.x, 0)).a),
                        min(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(0, ts.y)).a,
                            SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(0, ts.y)).a));
                    half rim = 1.0h - smoothstep(0.15h, 0.85h, aMin);

                    half3 elemCol = finalCol;
                    if (_HitElem > 1.5h && _HitElem < 2.5h)
                    {
                        half flicker = 0.85h + 0.15h * (half)sin(_Time.y * 42.0 + v.uv.y * 24.0 + v.uv.x * 16.0);
                        half3 fireGrad = lerp(half3(2.2h, 0.85h, 0.15h), half3(1.4h, 0.22h, 0.05h), v.height01);
                        elemCol = lerp(fireGrad, half3(2.4h, 1.35h, 0.35h), saturate(rim * 0.8h + (1.0h - v.height01) * 0.25h)) * flicker;
                    }
                    else if (_HitElem < 1.5h)
                    {
                        half3 iceCore = lerp(half3(0.08h, 0.38h, 0.85h), half3(0.55h, 1.25h, 1.85h), q);
                        half crystal = smoothstep(0.55h, 0.95h, (half)abs(sin(v.uv.x * 36.0 + v.uv.y * 28.0)));
                        elemCol = lerp(iceCore, half3(0.75h, 1.45h, 2.1h), saturate(rim * 0.85h + crystal * 0.35h));
                    }
                    else
                    {
                        half band = 0.5h + 0.5h * (half)sin(v.uv.y * 28.0 + v.uv.x * 14.0 - _Time.y * 35.0);
                        half streak = smoothstep(0.45h, 0.95h, band);
                        elemCol = lerp(half3(0.14h, 0.78h, 0.42h), half3(0.35h, 1.65h, 0.78h), saturate(streak * 0.75h + rim * 0.65h));
                    }
                    finalCol = lerp(finalCol, elemCol, _HitElemAmt);
                }

                return half4(finalCol, saturate(max(_HitRed, _HitElemAmt)));
            }
            ENDHLSL
        }
    }
}
