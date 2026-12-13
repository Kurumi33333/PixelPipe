Shader "Hidden/Echo/CloudCookie"
{
    Properties
    {
        _TimeSec ("Time (s)", Float) = 0
        _Strength ("Cloud Strength", Range(0, 1)) = 1
        _Coverage ("Cloud Coverage", Range(0, 1)) = 0.50
        _CanopyMask ("Static Canopy Mask", 2D) = "white" {}
        _CanopyWeight ("Canopy Mask Weight", Range(0, 1)) = 0
        _CanopyTint ("Canopy Shade Tint", Color) = (0.34, 0.48, 0.62, 1)
        _CloudTiling ("Cloud Tiling", Float) = 1.0
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #include "EchoLightingField.hlsl"
            float4 _FieldX, _FieldZ;
            float _TimeSec;
            float _Strength;
            float _Coverage;
            TEXTURE2D(_CanopyMask); SAMPLER(sampler_CanopyMask);
            float _CanopyWeight;
            half4 _CanopyTint;
            float _CloudTiling;

            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            V vert(A a)
            {
                V v;
                v.pos = TransformObjectToHClip(a.pos.xyz);
                v.uv = a.uv;
                return v;
            }

            float2 Hash22(float2 cell)
            {
                float h1 = sin(cell.x * 127.1 + cell.y * 311.7) * 43758.5453123;
                float h2 = sin(cell.x * 269.5 + cell.y * 183.3) * 43758.5453123;
                return float2(frac(h1), frac(h2));
            }

            float2 Grad22(float2 cell)
            {
                float h = sin(cell.x * 127.1 + cell.y * 311.7) * 43758.5453123;
                float ang = frac(h) * 6.2831853;
                return float2(cos(ang), sin(ang));
            }

            float PeriodicWorleyDist(float2 uv, float2 period)
            {
                float2 p = uv * period;
                float2 c0 = floor(p);
                float2 f = p - c0;

                float minD2 = 99.0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        float2 cell = c0 + float2(dx, dy);
                        float2 wc = cell - floor(cell / period) * period;
                        float2 o = Hash22(wc);
                        float2 diff = float2(dx, dy) + 0.22 + 0.56 * o - f;
                        minD2 = min(minD2, dot(diff, diff));
                    }
                }
                return saturate(1.0 - sqrt(minD2) * 1.05);
            }

            float PeriodicPerlin(float2 uv, float2 period)
            {
                float2 p = uv * period;
                float2 i0 = floor(p);
                float2 f = p - i0;
                float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);

                float2 i1 = i0 + 1.0;
                i0 = i0 - floor(i0 / period) * period;
                i1 = i1 - floor(i1 / period) * period;

                float n00 = dot(Grad22(i0), f);
                float n10 = dot(Grad22(float2(i1.x, i0.y)), f - float2(1.0, 0.0));
                float n01 = dot(Grad22(float2(i0.x, i1.y)), f - float2(0.0, 1.0));
                float n11 = dot(Grad22(i1), f - float2(1.0, 1.0));

                float nx0 = lerp(n00, n10, u.x);
                float nx1 = lerp(n01, n11, u.x);
                return lerp(nx0, nx1, u.y) * 0.7071 + 0.5;
            }

            half4 frag(V v) : SV_Target
            {
                // Smooth diagonal wind drift (~0.95 m/s on 72m tile) + gentle rim puff morph
                float2 cUv = v.uv * max(0.5, _CloudTiling);
                float2 uv1 = cUv + float2(_TimeSec * 0.016, _TimeSec * 0.009);
                float2 uv2 = cUv + float2(_TimeSec * 0.019, _TimeSec * 0.006);

                // Cohesive 2x2 & 3x3 cumulus islands (~20-26m across, fitting cleanly inside 33m gameplay view!)
                float base1 = PeriodicWorleyDist(uv1 + float2(0.08, 0.12), float2(2.0, 2.0));
                float base2 = PeriodicWorleyDist(uv1 + float2(0.42, 0.67), float2(3.0, 3.0));
                float macro = max(base1 * 0.95, base2 * 0.78);

                // Fluffy cauliflower cumulus lobes shaping the perimeter (1 - |Perlin*2 - 1| billows)
                float b1 = 1.0 - abs(PeriodicPerlin(uv2 + float2(0.15, 0.31), float2(6.0, 6.0)) * 2.0 - 1.0);
                float b2 = 1.0 - abs(PeriodicPerlin(uv2 + float2(0.53, 0.19), float2(12.0, 12.0)) * 2.0 - 1.0);
                float billow = b1 * 0.68 + b2 * 0.32;

                float cloudField = macro * 0.68 + billow * 0.34;
                float lo = lerp(0.72, 0.54, _Coverage);
                float hi = lo + (_CanopyWeight > 0.01 ? 0.40 : 0.36);
                float wisp = PeriodicPerlin(uv2 + float2(0.71, 0.24), float2(8.0, 8.0));
                float occ = saturate(smoothstep(lo, hi, cloudField) * lerp(0.84, 1.0, wisp));

                // Clear golden sunlight (1,1,1) vs physical cumulus transmittance (cool sky scatter)
                half3 clearSun = half3(1.0, 1.0, 1.0);
                half3 cloudCore = _CanopyWeight > 0.01 ? half3(0.09, 0.13, 0.19) : half3(0.11, 0.15, 0.21);
                half3 c = lerp(clearSun, cloudCore, occ * _Strength);
                if (_CanopyWeight > 0.001)
                {
                    float canopyOpen = SAMPLE_TEXTURE2D(_CanopyMask, sampler_CanopyMask, v.uv).r;
                    half3 canopyCol = lerp(_CanopyTint.rgb * 0.48, half3(1.0, 1.0, 1.0), canopyOpen);
                    c *= lerp(half3(1.0, 1.0, 1.0), canopyCol, _CanopyWeight);
                }
                if (_EchoFieldGain > 0)
                {
                    float3 coord = float3(v.uv - .5, 1);
                    float2 xz = float2(dot(coord, _FieldX.xyz), dot(coord, _FieldZ.xyz));
                    half4 f = EchoWindField(xz);
                    half open = saturate(f.r);
                    half3 shade = c * half3(.46h, .54h, .65h);
                    half3 clear = lerp(c, clearSun, .58h) * half3(1.95h, 1.70h, 1.30h);
                    c = lerp(c, lerp(shade, clear, open * open), _EchoFieldGain);
                }
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
}
