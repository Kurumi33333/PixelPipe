#ifndef ECHO_LIGHTING_COMMON_INCLUDED
#define ECHO_LIGHTING_COMMON_INCLUDED

// Shared HD-2D URP lighting helpers (expects Core.hlsl + Lighting.hlsl included by caller).

#include "EchoLightingField.hlsl"
float _EchoPcssSoftness;

static const float2 ECHO_POISSON_16[16] =
{
    float2(-0.94201624, -0.39906216), float2( 0.94558609, -0.76890725),
    float2(-0.09418410, -0.92938870), float2( 0.34495938,  0.29387760),
    float2(-0.91588581,  0.45771432), float2(-0.81544232, -0.87912464),
    float2(-0.38277543,  0.27676845), float2( 0.97484398,  0.75648379),
    float2( 0.44323325, -0.97511554), float2( 0.53742981, -0.47373420),
    float2(-0.26496911, -0.41893023), float2( 0.79197514,  0.19090188),
    float2(-0.24188840,  0.99706507), float2(-0.81409955,  0.91437590),
    float2( 0.19984126,  0.78641367), float2( 0.14383161, -0.14100790)
};

// Contact-hardening Percentage-Closer Soft Shadows (PCSS) for the URP directional main light.
// Near contact points (hero feet, trunk base) penumbra stays tight; tall treetops feather smoothly.
half EchoSampleMainLightPCSS(float3 posWS, float2 posCS, half fallbackShadow)
{
#if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
    float4 shadowCoord = TransformWorldToShadowCoord(posWS);
    if (BEYOND_SHADOW_FAR(shadowCoord))
        return 1.0h;

    float2 uv = shadowCoord.xy;
    float receiverDepth = shadowCoord.z;
    float2 texelSize = _MainLightShadowmapSize.xy;
    float2 mapDims = _MainLightShadowmapSize.zw;

    // Clamp every tap inside the current cascade quadrant to prevent cross-cascade bleed.
    #if defined(_MAIN_LIGHT_SHADOWS_CASCADE)
    float2 qMin = floor(uv * 2.0) * 0.5 + texelSize * 2.0;
    float2 qMax = qMin + 0.5 - texelSize * 4.0;
    #else
    float2 qMin = texelSize * 2.0;
    float2 qMax = 1.0 - texelSize * 2.0;
    #endif

    // Per-pixel Interleaved Gradient Noise rotation (cleaned up cleanly by TAA).
    float ang = frac(52.9829189 * frac(dot(floor(posCS), float2(0.06711056, 0.00583715)))) * 6.2831853;
    float s, c;
    sincos(ang, s, c);
    float2x2 rot = float2x2(c, -s, s, c);

    // Step 1: Blocker Search (12 rotated Poisson taps via raw shadow depth load).
    float2 searchRad = texelSize * 8.0;
    float blockerSum = 0.0;
    int blockerCount = 0;
    [unroll] for (int i = 0; i < 12; i++)
    {
        float2 offset = mul(rot, ECHO_POISSON_16[i]) * searchRad;
        float2 suv = clamp(uv + offset, qMin, qMax);
        float d = LOAD_TEXTURE2D(_MainLightShadowmapTexture, int2(suv * mapDims)).r;
        #if UNITY_REVERSED_Z
        if (d > receiverDepth)
        {
            blockerSum += d;
            blockerCount++;
        }
        #else
        if (d < receiverDepth)
        {
            blockerSum += d;
            blockerCount++;
        }
        #endif
    }

    // Early-out for fully sunlit pixels.
    if (blockerCount == 0)
        return 1.0h;

    // Step 2: Restrained physical penumbra — keep crisp shadow contour, only gently feather & fade far tips.
    float avgBlocker = blockerSum / (float)blockerCount;
    #if UNITY_REVERSED_Z
    float blockerDist = max(0.0, avgBlocker - receiverDepth);
    #else
    float blockerDist = max(0.0, receiverDepth - avgBlocker);
    #endif

    float softness = _EchoPcssSoftness > 0.001 ? _EchoPcssSoftness : 65.0;
    float penumbraTexels = clamp(0.85 + blockerDist * softness, 0.85, 6.2);
    float2 filterRad = texelSize * penumbraTexels;

    // Step 3: 16-tap hardware bilinear PCF with tight penumbra radius (silky, zero stipple).
    half shadowSum = 0.0h;
    [unroll] for (int j = 0; j < 16; j++)
    {
        float2 offset = mul(rot, ECHO_POISSON_16[j]) * filterRad;
        float2 suv = clamp(uv + offset, qMin, qMax);
        shadowSum += (half)SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_MainLightShadowmapTexture, float3(suv, receiverDepth));
    }
    half rawShadow = shadowSum * (1.0h / 16.0h);

    // Subtle far-end sky-wrap fade: tight dark contact at base, gently lighter/faded at tall treetop tips.
    half distDensity = 1.0h - saturate((half)(blockerDist * 3.8)) * 0.28h;
    half shadowStrength = GetMainLightShadowParams().x * distDensity;
    half atten = LerpWhiteTo(rawShadow, shadowStrength);
    half shadowFade = GetMainLightShadowFade(posWS);
    return lerp(atten, 1.0h, shadowFade);
#else
    return fallbackShadow;
#endif
}

half3 EchoComputeSunTranslucency(
    float3 posWS,
    float3 sunDir,
    half3 sunColor,
    half shadowAtten,
    half heightMask,
    half strength,
    half3 tint)
{
    float3 viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);
    half sunVis = shadowAtten * saturate((half)sunDir.y * 1.4h + 0.2h);
    half backGlow = pow(saturate(dot(viewDirWS, -sunDir)), 2.4h) * 0.68h + 0.32h;
    return sunColor * (sunVis * heightMask * backGlow * strength) * tint;
}

half3 EchoComputeSunTipSpecular(
    float3 posWS,
    float3 normalWS,
    float3 sunDir,
    half3 sunColor,
    half shadowAtten,
    half heightMask,
    half strength,
    half specPower)
{
    float3 viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);
    float3 halfVec = normalize(sunDir + viewDirWS);
    half sunVis = shadowAtten * saturate((half)sunDir.y * 1.4h + 0.2h);
    half spec = pow(saturate((half)dot(normalWS, halfVec)), specPower);
    return sunColor * (spec * sunVis * heightMask * strength);
}

half3 EchoApplySoftHdrKnee(half3 rgb, half knee, half slope)
{
    half mx = max(max(rgb.r, rgb.g), max(rgb.b, 1e-4h));
    if (mx > knee)
        rgb *= (knee + (mx - knee) * slope) / mx;
    return rgb;
}

// Samples Adaptive Probe Volumes (L1/L2) per-pixel when active, falling back cleanly to SampleSH otherwise.
inline half3 EchoSampleAmbientGI(float3 posWS, float3 normalWS, float4 posCS)
{
#if defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2)
    float3 viewDir = GetWorldSpaceNormalizeViewDir(posWS);
    return SampleProbeVolumePixel(half3(0, 0, 0), GetAbsolutePositionWS(posWS), normalWS, viewDir, posCS.xy);
#else
    return SampleSH(normalWS);
#endif
}

// Shape irradiance before it reaches the albedo. Probe specular, emission and
// local lights keep their own energy. No second environment-reflection gain.
inline half EchoWarmSun()
{
    half ratio = _MainLightColor.g / max(_MainLightColor.r, .001h);
    return saturate(_EchoFieldGain) * smoothstep(.20h, .63h, 1.0h - ratio);
}

inline half3 EchoSunSpectrum(half3 lightColor, half warmth)
{
    // Restore green and blue energy in low-angle sunlight without tinting lamps.
    half3 golden = lightColor.r * half3(.96h, .72h, .40h);
    return lerp(lightColor, golden, warmth * .79h);
}

inline half3 EchoSkyResponse(half3 gi, half3 opening, Light sun, half warmth)
{
    // Shadow maps alone miss the canopy and cloud attenuation in the cookie.
    half visibility = sun.shadowAttenuation * saturate(sun.color.r / max(.001h, _MainLightColor.r));
    half penumbra = saturate(_EchoFieldGain) * (1.0h - smoothstep(.12h, .83h, visibility));
    half3 fill = lerp(half3(.55h,.73h,.98h), half3(.60h,.92h,1.20h), warmth);
    half3 sky = gi * lerp(half3(1,1,1), fill, penumbra);
    // Broad openings remain warm. In shade, bounce follows the local sky.
    half3 bounce = opening * lerp(half3(1.24h,1.19h,1.02h), fill, penumbra * .72h);
    return sky + bounce + warmth * penumbra * half3(.04h,.12h,.19h);
}

inline half3 EchoSunBRDF(BRDFData brdf, Light sun, half3 normalWS, half3 viewWS, half warmth)
{
    half nl = saturate(dot(normalWS, sun.direction));
    half visibility = sun.shadowAttenuation * sun.distanceAttenuation;
    // Smooth transition into slanted light with a distinct plateau on lit faces.
    half lit = smoothstep(.08h, .74h, nl);
    half diffuse = lerp(nl, nl * lerp(.48h, 1.26h, lit) + .085h * lit, saturate(_EchoFieldGain));
    half3 spec = 0;
#ifndef _SPECULARHIGHLIGHTS_OFF
    half peak = DirectBRDFSpecular(brdf, normalWS, sun.direction, viewWS);
    // Broaden the shoulder on dry stone while keeping glossy materials directional.
    half rough = smoothstep(.36h, .82h, brdf.perceptualRoughness);
    half shoulder = peak / (1.0h + .16h * peak);
    spec = brdf.specular * nl * lerp(peak, shoulder * .72h, rough * saturate(_EchoFieldGain));
#endif
    return EchoSunSpectrum(sun.color, warmth) * visibility * (brdf.diffuse * diffuse + spec);
}

// URP PBR evaluation using our contact-hardening PCSS main-light shadows while preserving
// URP Cloud Cookies, SSAO, APV GI, Reflection Probes, and Additional Lights.
half4 EchoFragmentPBR(InputData inputData, SurfaceData surfaceData, float2 posCS)
{
    BRDFData brdfData;
    InitializeBRDFData(surfaceData, brdfData);

    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
    mainLight.shadowAttenuation = EchoSampleMainLightPCSS(inputData.positionWS, posCS, mainLight.shadowAttenuation);

    #if defined(_SCREEN_SPACE_OCCLUSION)
    AmbientOcclusionFactor aoFactor = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
    surfaceData.occlusion = min(surfaceData.occlusion, aoFactor.indirectAmbientOcclusion);
    mainLight.color *= aoFactor.directAmbientOcclusion;
    #endif

    half warmth = EchoWarmSun();
    half3 opening = EchoOpeningLight(inputData.positionWS, inputData.normalWS);
    inputData.bakedGI = EchoSkyResponse(inputData.bakedGI, opening, mainLight, warmth);
    half3 color = GlobalIllumination(
        brdfData,
        inputData.bakedGI,
        surfaceData.occlusion,
        inputData.positionWS,
        inputData.normalWS,
        inputData.viewDirectionWS);

    color += EchoSunBRDF(brdfData, mainLight, inputData.normalWS, inputData.viewDirectionWS, warmth);

    #if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
        #if defined(_SCREEN_SPACE_OCCLUSION)
        light.color *= aoFactor.directAmbientOcclusion;
        #endif
        color += LightingPhysicallyBased(brdfData, light, inputData.normalWS, inputData.viewDirectionWS);
    LIGHT_LOOP_END
    #endif

    color += surfaceData.emission;
    return half4(color, surfaceData.alpha);
}

half4 EchoEvaluateStandardPBR(
    float3 posWS,
    float3 normalWS,
    float4 posCS,
    float fogFactor,
    half3 albedo,
    half metallic,
    half smoothness,
    half occlusion)
{
    InputData inputData = (InputData)0;
    inputData.positionWS = posWS;
    inputData.normalWS = normalWS;
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(posWS);
    inputData.shadowCoord = TransformWorldToShadowCoord(posWS);
    inputData.fogCoord = fogFactor;
    inputData.bakedGI = EchoSampleAmbientGI(posWS, normalWS, posCS);
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(posCS);
    inputData.shadowMask = half4(1, 1, 1, 1);

    SurfaceData surfaceData = (SurfaceData)0;
    surfaceData.albedo = albedo;
    surfaceData.metallic = metallic;
    surfaceData.smoothness = smoothness;
    surfaceData.occlusion = occlusion;
    surfaceData.alpha = 1.0h;

    half4 col = EchoFragmentPBR(inputData, surfaceData, posCS.xy);
    col.rgb = MixFog(col.rgb, fogFactor);
    return half4(col.rgb, 1.0h);
}

#endif
