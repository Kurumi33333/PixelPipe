Shader "Echo/VolumetricSun"
{
    Properties
    {
        _Intensity ("Scatter Intensity", Float) = 0.55
        _MaxDistance ("Max Raymarch Distance", Float) = 48.0
        _Anisotropy ("Mie Anisotropy", Range(-0.2, 0.9)) = 0.62
        _HeightBase ("Height Base", Float) = 0.0
        _HeightFalloff ("Height Falloff", Float) = 0.14
        _Tint ("Sunbeam Tint", Color) = (1.0, 0.86, 0.62, 1.0)
        _HighlightGain ("Surface Highlight Gain", Range(0, 3)) = 0
        _AerialStart ("Aerial Perspective Start", Float) = 33.0
        _AerialDensity ("Aerial Perspective Density", Float) = 0.020
        _AerialMaxMix ("Aerial Max Mix", Range(0, 0.85)) = 0.52
        _AerialCoolColor ("Aerial Cool Mist", Color) = (0.16, 0.22, 0.30, 1.0)
        _AerialWarmColor ("Aerial Warm Sun Mist", Color) = (0.44, 0.35, 0.23, 1.0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off

        Pass
        {
            Name "VolumetricRaymarch"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragRaymarch
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            #include "EchoLightingField.hlsl"

            float _Intensity;
            float _MaxDistance;
            float _Anisotropy;
            float _HeightBase;
            float _HeightFalloff;
            half4 _Tint;

            float IgnJitter(float2 posCS)
            {
                // Stable without temporal accumulation.
                return frac(52.9829189 * frac(dot(floor(posCS), float2(0.06711056, 0.00583715))));
            }

            float RelativeHgPhase(float cosTheta, float g)
            {
                float g2 = g * g;
                float denom = max(1e-3, 1.0 + g2 - 2.0 * g * cosTheta);
                return (1.0 - g2) / pow(denom, 1.5);
            }

            half4 FragRaymarch(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                if (_Intensity <= 0.001) return half4(0, 0, 0, 0);
                float2 uv = input.texcoord;
                float rawDepth = SampleSceneDepth(uv);
                float3 worldPos = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float3 ray = worldPos - _WorldSpaceCameraPos;
                float sceneDist = length(ray);
                float3 viewDir = ray / max(sceneDist, 1e-4);

                bool isSky = false;
                #if UNITY_REVERSED_Z
                isSky = rawDepth <= 0.00001;
                #else
                isSky = rawDepth >= 0.99999;
                #endif

                float startDist = 5.0;
                float endDist = isSky ? _MaxDistance : min(sceneDist, _MaxDistance);
                if (endDist <= startDist) return half4(0, 0, 0, 0);

                const int STEPS = 32;
                float marchLen = endDist - startDist;
                float stepLen = marchLen / (float)STEPS;
                float jitter = IgnJitter(input.positionCS.xy);

                float3 sunDir = normalize(_MainLightPosition.xyz);
                // viewDir is eye to sample, sunDir is sample to light. Looking at the sun gives +1.
                // Express HG relative to isotropic scattering and soften the peak near the sun.
                float cosTheta = clamp(dot(viewDir, sunDir), -1.0, 1.0);
                float relativeHG = RelativeHgPhase(cosTheta, _Anisotropy);
                float phase = 0.045 + 0.82 * relativeHG / (1.0 + relativeHG);

                // The cookie and field share a Y=0 reference plane. Project samples along
                // incoming sunlight, never vertically down or toward the camera.
                float2 sunSlope = sunDir.xz / max(sunDir.y, .05);
                float daylight = saturate(_EchoFieldGain) * smoothstep(.05, .22, sunDir.y);
                // Low sun travels farther through the same layer. Limit grazing glare.
                float sunVisibility = smoothstep(.20, .64, sunDir.y);
                half3 sunlight = EchoSunSpectrum(_MainLightColor.rgb, EchoWarmSun());
                half3 airTint = lerp(_Tint.rgb, 1.0h.xxx, .55h * daylight);
                half3 accum = 0;
                for (int i = 0; i < STEPS; i++)
                {
                    float t = startDist + ((float)i + jitter) * stepLen;
                    float3 p = _WorldSpaceCameraPos + viewDir * t;

                    half shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                    if (shadow <= 0.001h) continue;

                    half3 cookieCol = half3(1.0h, 1.0h, 1.0h);
                    #ifdef _LIGHT_COOKIES
                    cookieCol = SampleMainLightCookie(p);
                    #endif

                    float height = max(0.0, p.y - _HeightBase);
                    float haze = exp(-height * _HeightFalloff) * (1.0 - smoothstep(1.5, 16.0, p.y));
                    float density = haze;
                    if (daylight > .001)
                    {
                        float2 foot = p.xz - sunSlope * p.y;
                        half aperture = EchoField(foot).b;
                        // The cookie already attenuates the light. A second cut-off creates
                        // a visible band. Give the opening a wide, continuous shoulder.
                        float layer = smoothstep(.35, 5.2, height) * (1.0 - smoothstep(6.5, 13.0, height));
                        float beam = layer * aperture * aperture;
                        density = lerp(haze, .32 * haze + 1.83 * sunVisibility * beam, daylight);
                    }
                    float distFade = smoothstep(4.0, 14.0, t) * saturate(1.0 - t / (_MaxDistance * 1.15));
                    accum += cookieCol * (shadow * (half)(density * distFade * stepLen));
                }

                // Cookie and visibility are already integrated above. Apply the light colour once.
                half3 scatter = accum * (half)(phase * 0.038) * sunlight * airTint;
                // Store optical depth so the composite attenuates the background
                // and adds in-scattering from the same column of air.
                half tau = (half)(daylight * phase * .038) * Luminance(accum);
                return half4(scatter, tau);
            }
            ENDHLSL
        }

        Pass
        {
            Name "VolumetricComposite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragComposite

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D_X(_VolumetricTex);
            float4 _VolumetricTex_TexelSize;
            half _HighlightGain;
            float _Intensity;
            float _AerialStart;
            float _AerialDensity;
            float _AerialMaxMix;
            half4 _AerialCoolColor;
            half4 _AerialWarmColor;

            half4 FragComposite(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 baseCol = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float rawDepth = SampleSceneDepth(uv);
                float zCenter = LinearEyeDepth(rawDepth, _ZBufferParams);

                bool isSky = false;
                #if UNITY_REVERSED_Z
                isSky = rawDepth <= 0.00001;
                #else
                isSky = rawDepth >= 0.99999;
                #endif

                float3 worldPos = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float3 ray = worldPos - _WorldSpaceCameraPos;
                float sceneDist = length(ray);
                float3 viewDir = ray / max(sceneDist, 1e-4);

                half3 col = baseCol.rgb;
                // Lift only bright surface detail before haze, scatter and URP bloom.
                if (_HighlightGain > 0.0h)
                {
                    half y = Luminance(col);
                    half peak = isSky ? 0.0h : smoothstep(0.18h, 0.78h, y);
                    // Favour small glints over broad, pale surfaces and preserve hot emissive cores.
                    half contrast = saturate(fwidth(y) / max(y, 0.18h));
                    half lift = peak * lerp(0.22h, 1.0h, contrast) * rcp(1.0h + y * y);
                    col += lerp(col, y.xxx, 0.12h * peak) * (_HighlightGain * lift);
                }
                if (!isSky && _AerialDensity > 0.0001)
                {
                    float aerialDist = max(0.0, sceneDist - _AerialStart);
                    float easeIn = smoothstep(0.0, 4.5, aerialDist);
                    float aerialT = min(_AerialMaxMix, (1.0 - exp(-aerialDist * _AerialDensity)) * easeIn);
                    float sunAlign = pow(saturate(dot(viewDir, normalize(_MainLightPosition.xyz))), 2.2);
                    half3 aerialCol = lerp(_AerialCoolColor.rgb, _AerialWarmColor.rgb, (half)sunAlign);
                    half farLuma = dot(col, half3(0.2126h, 0.7152h, 0.0722h));
                    half3 targetCol = lerp(half3(farLuma, farLuma, farLuma), aerialCol, 0.78h);
                    col = lerp(col, targetCol, (half)aerialT);
                }
                if (_Intensity > 0.001)
                {
                    half4 sum = 0;
                    half wSum = 0;
                    [unroll] for (int dy = -1; dy <= 1; dy++)
                    {
                        [unroll] for (int dx = -1; dx <= 1; dx++)
                        {
                            float2 suv = uv + float2(dx, dy) * _VolumetricTex_TexelSize.xy;
                            float zSample = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                            float wDepth = exp(-abs(zSample - zCenter) * 0.35);
                            float wSpatial = (dx == 0 && dy == 0) ? 1.0 : ((dx == 0 || dy == 0) ? 0.6 : 0.35);
                            half w = (half)(wDepth * wSpatial);
                            sum += SAMPLE_TEXTURE2D_X(_VolumetricTex, sampler_LinearClamp, suv) * w;
                            wSum += w;
                        }
                    }
                    half4 vol = sum / max(wSum, 1e-4h);
                    float tau = vol.a * _Intensity;
                    float transmission = exp(-tau);
                    float integral = tau < .001 ? 1.0 - .5 * tau : (1.0 - transmission) / tau;
                    col = col * transmission + vol.rgb * (_Intensity * integral);
                }
                return half4(col, baseCol.a);
            }
            ENDHLSL
        }
    }
}
