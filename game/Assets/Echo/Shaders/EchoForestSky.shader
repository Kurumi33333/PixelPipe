Shader "Echo/ForestSky"
{
    Properties
    {
        [Header(Time of Day)]
        _TodBlend ("Time of Day Blend (0=Day, 1=Night)", Range(0, 1)) = 0.0

        [Header(Day Forest Palette)]
        _DayZenith ("Day Zenith Color", Color) = (0.22, 0.50, 0.72, 1)
        _DayHorizon ("Day Horizon Color", Color) = (0.64, 0.78, 0.68, 1)
        _DayGround ("Day Lower Mist Color", Color) = (0.28, 0.36, 0.30, 1)
        _DayCloudColor ("Day Cloud Color", Color) = (0.98, 0.96, 0.90, 1)

        [Header(Dusk and Night Forest Palette)]
        _NightZenith ("Night Zenith Color", Color) = (0.04, 0.07, 0.16, 1)
        _NightHorizon ("Night Horizon Color", Color) = (0.14, 0.22, 0.28, 1)
        _NightGround ("Night Lower Mist Color", Color) = (0.05, 0.08, 0.10, 1)
        _NightCloudColor ("Night Cloud Color", Color) = (0.24, 0.30, 0.44, 1)

        [Header(Sun and Stars)]
        _SunColor ("Sun Halo Color", Color) = (1.0, 0.88, 0.64, 1)
        _SunSize ("Sun Disc Size", Range(0.01, 0.2)) = 0.045
        _SunHalo ("Sun Halo Power", Range(1, 64)) = 14.0
        _StarDensity ("Star Density", Range(20, 120)) = 65.0
        _StarIntensity ("Night Star Intensity", Range(0, 2)) = 1.15

        [Header(Drifting Clouds and Fog)]
        _CloudSpeed ("Cloud Drift Speed", Range(0, 0.1)) = 0.012
        _CloudScale ("Cloud Scale", Range(0.5, 6.0)) = 2.2
        _CloudCoverage ("Cloud Coverage", Range(0.1, 0.9)) = 0.48
        _FogBlend ("Horizon Fog Blend", Range(0, 1)) = 0.75
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                float _TodBlend;
                float4 _DayZenith;
                float4 _DayHorizon;
                float4 _DayGround;
                float4 _DayCloudColor;
                float4 _NightZenith;
                float4 _NightHorizon;
                float4 _NightGround;
                float4 _NightCloudColor;
                float4 _SunColor;
                float _SunSize;
                float _SunHalo;
                float _StarDensity;
                float _StarIntensity;
                float _CloudSpeed;
                float _CloudScale;
                float _CloudCoverage;
                float _FogBlend;
            CBUFFER_END

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                for (int i = 0; i < 4; i++)
                {
                    v += a * ValueNoise(p);
                    p *= 2.03;
                    a *= 0.5;
                }
                return v;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.dirWS = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 dir = normalize(IN.dirWS);
                float up = dir.y;
                float t = saturate(_TodBlend);

                float3 zenith = lerp(_DayZenith.rgb, _NightZenith.rgb, t);
                float3 horizon = lerp(_DayHorizon.rgb, _NightHorizon.rgb, t);
                float3 ground = lerp(_DayGround.rgb, _NightGround.rgb, t);

                float skyGrad = pow(saturate(up), 0.58);
                float3 col = lerp(horizon, zenith, skyGrad);
                if (up < 0.0)
                {
                    col = lerp(horizon, ground, saturate(-up * 3.5));
                }

                // Sun / warm twilight glow (HDR energy for IBL reflection probe & skybox)
                float3 sunDir = normalize(_MainLightPosition.xyz);
                float sunDot = saturate(dot(dir, sunDir));
                float sunDisc = smoothstep(_SunSize, _SunSize * 0.55, acos(clamp(sunDot, -1.0, 1.0)));
                float sunHalo = pow(sunDot, _SunHalo) * lerp(2.0, 0.35, t);
                col += _SunColor.rgb * (sunDisc * lerp(4.2, 0.45, t) + sunHalo);

                // Stylized drifting forest clouds
                if (up > 0.02)
                {
                    float2 cloudUv = dir.xz / (up + 0.28) * _CloudScale;
                    cloudUv += float2(_Time.y * _CloudSpeed, _Time.y * _CloudSpeed * 0.45);
                    float n = Fbm(cloudUv);
                    float cloudMask = smoothstep(_CloudCoverage, _CloudCoverage + 0.22, n) * smoothstep(0.02, 0.22, up);
                    float3 cloudCol = lerp(_DayCloudColor.rgb, _NightCloudColor.rgb, t);
                    cloudCol += _SunColor.rgb * pow(sunDot, 5.0) * 0.55 * (1.0 - t * 0.6);
                    col = lerp(col, cloudCol, cloudMask * 0.78);
                }

                // Twinkling stars at dusk / night
                if (t > 0.25 && up > 0.08)
                {
                    float2 starUv = (dir.xz / (up + 0.35)) * _StarDensity;
                    float2 starId = floor(starUv);
                    float2 starF = frac(starUv) - 0.5;
                    float rnd = Hash21(starId);
                    if (rnd > 0.965)
                    {
                        float d = length(starF);
                        float twinkle = 0.65 + 0.35 * sin(_Time.y * 2.5 + rnd * 40.0);
                        float star = smoothstep(0.22, 0.02, d) * twinkle;
                        float nightVis = smoothstep(0.25, 0.85, t) * smoothstep(0.08, 0.35, up);
                        col += float3(0.85, 0.92, 1.0) * star * _StarIntensity * nightVis;
                    }
                }

                // Seamless URP horizon fog blend
                float horizonBand = exp(-abs(up) * 7.5);
                col = lerp(col, unity_FogColor.rgb, horizonBand * _FogBlend);

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
