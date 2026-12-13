#ifndef ECHO_LIGHTING_FIELD
#define ECHO_LIGHTING_FIELD
#include "EchoWind.hlsl"
TEXTURE2D(_EchoLightingField);
SAMPLER(sampler_EchoLightingField);
float4 _EchoFieldMap;
half _EchoFieldGain;

inline half4 EchoField(float2 worldXZ)
{
    float2 uv = worldXZ * _EchoFieldMap.xy + _EchoFieldMap.zw;
    float2 edge = saturate(min(uv, 1.0 - uv) * 12.0);
    return SAMPLE_TEXTURE2D_LOD(_EchoLightingField, sampler_EchoLightingField, uv, 0) * edge.x * edge.y;
}

// Only wind-driven direct light moves. Keep baked ambient occlusion fixed.
inline half4 EchoWindField(float2 xz)
{
    float offset = .24 * EchoGust(xz, 1.8);
    return EchoField(xz - EchoWindDir() * offset);
}

// Broad skylight through openings, independent of the moving direct shadow.
inline half3 EchoOpeningLight(float3 worldPos, half3 normal)
{
    if (_EchoFieldGain <= 0) return 0;
    half4 f = EchoField(worldPos.xz);
    half top = saturate(normal.y * .73h + .27h);
    return _EchoFieldGain * top * f.g * (1.0h + f.a * .18h) * half3(2.16h, 1.72h, 1.03h);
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

#endif
