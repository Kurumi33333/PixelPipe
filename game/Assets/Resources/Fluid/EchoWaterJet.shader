// §435: hand-made water for the village fountain. One translucent, two-sided, unlit shader for the jets, the falling veil and the basin
// surface. _Mode 0 = jet/veil (uv.x across, uv.y along the flow, streaks scroll down), 1 = basin surface (uv = disc, concentric ripples).
Shader "Echo/WaterJet"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.62, 0.82, 0.88, 1)
        _Bright ("Highlight", Color) = (1, 1, 1, 1)
        _Alpha ("Alpha", Float) = 0.55
        _Speed ("Flow speed", Float) = 1.6
        _Stretch ("Streak stretch", Float) = 5
        _Mode ("Mode", Float) = 0
        _Wobble ("Wobble", Float) = 0.015
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _Tint, _Bright; float _Alpha, _Speed, _Stretch, _Mode, _Wobble;
            CBUFFER_END

            struct A { float3 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float3 wp : TEXCOORD1; float3 nw : TEXCOORD2; };

            float h21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float vn(float2 p) { float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(h21(i), h21(i + float2(1, 0)), f.x), lerp(h21(i + float2(0, 1)), h21(i + float2(1, 1)), f.x), f.y); }

            V vert(A a)
            {
                V o;
                float3 wp = TransformObjectToWorld(a.pos);
                float3 nw = TransformObjectToWorldNormal(a.nrm);
                if (_Mode < 0.5) wp += nw * (vn(float2(a.uv.y * 6 - _Time.y * 2.4, a.uv.x * 3 + wp.x)) - 0.5) * _Wobble * 2;
                o.wp = wp; o.nw = nw; o.uv = a.uv; o.cs = TransformWorldToHClip(wp);
                return o;
            }

            half4 frag(V i) : SV_Target
            {
                float3 vd = normalize(GetCameraPositionWS() - i.wp);
                float fres = pow(1 - saturate(abs(dot(normalize(i.nw), vd))), 2.0);
                float t = _Time.y;
                float3 col; float a;
                if (_Mode < 0.5 || _Mode > 1.5)
                {
                    float across = abs(i.uv.x * 2 - 1);
                    float edge = _Mode > 1.5 ? 1 : 1 - smoothstep(0.55, 1.0, across);               // soft sides (a veil has none)
                    float ux = _Mode > 1.5 ? i.uv.x * 1.8 : i.uv.x * 7 + 1.7;
                    float s1 = vn(float2(ux, i.uv.y * _Stretch - t * _Speed));
                    float s2 = vn(float2(ux * 1.9, i.uv.y * _Stretch * 1.9 - t * _Speed * 1.35 + 9.1));
                    float streak = saturate(s1 * 0.6 + s2 * 0.5);
                    float endFade = smoothstep(0, 0.06, i.uv.y) * (1 - smoothstep(0.9, 1.0, i.uv.y));
                    // strands of water with clear gaps between them, not a white curtain; they thin towards the bottom where the sheet breaks up
                    float strands = smoothstep(0.34, 0.72, streak);
                    col = lerp(_Tint.rgb, _Bright.rgb, saturate(strands * strands * 0.62 + fres * 0.25));
                    a = _Alpha * edge * endFade * (0.24 + strands * 0.9) * (1 - 0.3 * i.uv.y);
                }
                else
                {
                    float2 p = i.uv * 2 - 1; float r = length(p);
                    float disc = 1 - smoothstep(0.86, 1.0, r);
                    // rings spreading from where the sheet lands (r = 0.70) plus the slow surface swell; the bowl shows through the water between them
                    const float Land = 0.70;
                    float ring = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        float ph = frac(t * 0.45 + k / 3.0);
                        float rr = Land + ph * 0.28;
                        ring += (1 - smoothstep(0, 0.024, abs(r - rr))) * (1 - ph);
                        ring += (1 - smoothstep(0, 0.024, abs(r - (Land - ph * 0.3)))) * (1 - ph);
                    }
                    float sw = vn(p * 9 + float2(t * 0.35, -t * 0.28)) * vn(p * 17 - float2(t * 0.22, t * 0.31));
                    float fall = exp(-pow((r - Land) * 13, 2)) * (0.35 + vn(float2(atan2(p.y, p.x) * 8, t * 3)) * 0.8);   // foam where the water lands
                    col = lerp(_Tint.rgb * 0.8, _Bright.rgb, saturate(ring * 0.28 + sw * 0.28 + fall * 0.7));
                    a = disc * _Alpha * (0.62 + ring * 0.25 + sw * 0.2 + fall * 0.45);
                }
                // falls with the daylight: it is not a lamp
                float daylight = saturate(dot(_MainLightColor.rgb, float3(0.33, 0.34, 0.33)) / 1.4);
                col *= 0.1 + 0.9 * daylight * daylight;
                if (_Mode > 1.5) a *= 0.45 + 0.55 * daylight;   // the veil thins out in the dark rather than hanging there as a pale sheet
                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
}
