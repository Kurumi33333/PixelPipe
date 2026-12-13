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

        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 _EchoOptics;
        ENDHLSL

        Pass
        {
            Name "VolumetricRaymarch"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragRaymarch
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _LIGHT_COOKIES


            #include "EchoLightingField.hlsl"

            float _Intensity;
            float _MaxDistance;
            float _Anisotropy;
            TEXTURE2D(_EchoGroundMist);
            float _AerialDensity;
            float _AerialStart;
            float _AerialMaxMix;
            half4 _AerialCoolColor;
            half4 _AerialWarmColor;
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

            // Smooth metre-scale air pockets. Hash four corners of a layer at once.
            float AirLayer(float cell, float2 blend)
            {
                float4 h = frac((cell + float4(0, 1, 57, 58)) * .1031);
                h *= h + 33.33;
                h = frac(h * (h + h));
                float2 row = lerp(h.xz, h.yw, blend.x);
                return lerp(row.x, row.y, blend.y);
            }

            float SunlitAir(float3 grid)
            {
                float3 f = frac(grid);
                f = f * f * (3.0 - 2.0 * f);
                float cell = dot(floor(grid), float3(1, 57, 241));
                return lerp(AirLayer(cell, f.xy), AirLayer(cell + 241, f.xy), f.z);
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
                // Project into sun space once per ray. A long axis along the
                // incident light keeps neighbouring slices of each shaft coherent.
                float3 across = float3(sunDir.z, 0, -sunDir.x);
                across = dot(across, across) > .0001 ? normalize(across) : float3(1,0,0);
                float3x3 basis = float3x3(across * 1.12, cross(sunDir, across) * .54, sunDir * .16);
                float3 gridEye = mul(basis, _WorldSpaceCameraPos);
                float3 gridRay = mul(basis, viewDir);
                // The ground layer follows terrain, independent of the sun projection.
                // Integrate up to scene depth, including areas in direct shadow.
                float mistPath = 0;
                float mistStart = max(.1, _AerialStart);
                float mistGain = daylight * _AerialDensity;
                half3 accum = 0;
                for (int i = 0; i < STEPS; i++)
                {
                    float t = startDist + ((float)i + jitter) * stepLen;
                    float3 p = _WorldSpaceCameraPos + viewDir * t;

                    if (mistGain > 0 && t > mistStart * .74)
                    {
                        float2 uvGround = p.xz * _EchoFieldMap.xy + _EchoFieldMap.zw;
                        float2 ground = SAMPLE_TEXTURE2D_LOD(_EchoGroundMist, sampler_LinearClamp, uvGround, 0).rg;
                        float above = p.y - ground.x;
                        float layerWeight = smoothstep(-.18, .12, above) * (1.0 - smoothstep(.2, 2.55, above));
                        // Modulate density only. Never displace the terrain height.
                        float drift = EchoGust(p.xz + EchoWindDir() * 1.5, 3.4);
                        mistPath += ground.y * (1.0 + .19 * drift) * layerWeight * stepLen * smoothstep(.74, 1.08, t / mistStart);
                    }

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
                        half4 field = EchoWindField(foot);
                        // R follows the same leaf gaps as the surface. B gives the
                        // broad envelope, so shadows keep a feathered shoulder.
                        float layer = smoothstep(.35, 5.2, height) * (1.0 - smoothstep(6.5, 13.0, height));
                        float opening = field.b * lerp(field.b, field.r * field.r, .75);
                        float variation = SunlitAir(gridEye + gridRay * t);
                        float air = .56 + 4.15 * smoothstep(.34, .94, variation);
                        float beam = layer * opening * air;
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
                float mistTau = min(mistPath * mistGain * 12.0, _AerialMaxMix * 2.35 * daylight);
                half3 mistColor = lerp(_AerialCoolColor.rgb, _AerialWarmColor.rgb, .24h + .38h * (half)phase);
                mistColor = lerp(mistColor, sqrt(max(0.0h, mistColor)), .46h);
                return half4(scatter + mistColor * mistTau, tau + mistTau);
            }
            ENDHLSL
        }

        Pass
        {
            Name "VolumetricComposite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragComposite


            TEXTURE2D_X(_VolumetricTex);
            float4 _VolumetricTex_TexelSize;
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
        Pass
        {
            Name "OpticalPrefilter"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Prefilter
            half4 Prefilter(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 color = max(0.0h, SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord).rgb);
                // Include warm saturated sources while leaving low-luminance foliage alone.
                half y = lerp(Luminance(color), max(color.r, max(color.g, color.b)), .32h);
                half threshold = .35h * _EchoOptics.x;
                half knee = max(.03h, threshold * .75h);
                half soft = clamp(y - threshold + knee, 0.0h, 2.0h * knee);
                half energy = max(y - threshold, soft * soft / (4.0h * knee));
                // Bound the halo of emissive texels without clipping their source.
                return half4(color * (energy / max(y, .0001h)) / (1.0h + .24h * energy), 0);
            }
            ENDHLSL
        }
        Pass
        {
            Name "OpticalDownsample"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Downsample
            half4 Downsample(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float2 d = _BlitTexture_TexelSize.xy;
                half3 sum = 0;
                [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                {
                    half w = (x == 0 ? 2 : 1) * (y == 0 ? 2 : 1);
                    sum += w * SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(x,y)*d).rgb;
                }
                return half4(sum * .0625h, 0);
            }
            ENDHLSL
        }
        Pass
        {
            Name "OpticalComposite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment OpticalComposite
            TEXTURE2D_X(_EchoNearGlow);
            TEXTURE2D_X(_EchoMidGlow);
            TEXTURE2D_X(_EchoWideGlow);
            half4 _EchoOpticalTint;
            half _EchoFieldGain;
            half4 OpticalComposite(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                half3 nearGlow = SAMPLE_TEXTURE2D_X(_EchoNearGlow, sampler_LinearClamp, uv).rgb;
                half3 midGlow = SAMPLE_TEXTURE2D_X(_EchoMidGlow, sampler_LinearClamp, uv).rgb;
                half3 wideGlow = SAMPLE_TEXTURE2D_X(_EchoWideGlow, sampler_LinearClamp, uv).rgb;
                half3 halo = lerp(nearGlow, lerp(midGlow, wideGlow, .52h), _EchoOptics.z);
                // Limit wide spill into deep shadow. Preserve scene edge detail.
                half y = Luminance(max(0.0h, src.rgb));
                // Redistribute less light into the dark texels of a broad bright patch.
                half surround = Luminance(nearGlow);
                half local = .28h + .72h * saturate(y / (.10h + 1.55h * surround));
                // Sustained energy at both scales identifies a broad sunlit face.
                // A lone spark can be bright at quarter resolution but fades at 1/16.
                half broad = min(Luminance(midGlow), Luminance(wideGlow));
                // Protect saturated emissive cores (fire, lanterns) irrespective of size.
                half neutral = min(src.r, min(src.g, src.b)) / max(.001h, max(src.r, max(src.g, src.b)));
                half patch = saturate(_EchoFieldGain) * smoothstep(.05h, .36h, broad)
                    * smoothstep(.025h, .23h, neutral);
                half weight = patch * y / (.24h + y);
                half3 rgb = src.rgb + halo * _EchoOpticalTint.rgb * (_EchoOptics.y * local * 2.1h)
                    * (1.0h - .44h * patch);
                // Scale neighbourhood exposure before the shoulder so individual
                // straw and timber texels retain contrast. Keep a shared RGB ratio.
                rgb /= 1.0h + weight * min(1.1h, 3.1h * broad);
                float peak = max(rgb.r, max(rgb.g, rgb.b));
                float excess = max(0.0, peak - .84);
                float shoulder = excess / (1.0 + .68 * excess);
                rgb *= 1.0 - (excess - shoulder) / max(.84, peak);
                return half4(rgb, src.a);
            }
            ENDHLSL
        }
    }
}
