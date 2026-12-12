#ifndef ECHO_LIGHTING_FIELD
#define ECHO_LIGHTING_FIELD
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

// Broad skylight through openings, independent of the moving direct shadow.
inline half3 EchoOpeningLight(float3 worldPos, half3 normal)
{
    if (_EchoFieldGain <= 0) return 0;
    half4 f = EchoField(worldPos.xz);
    half top = saturate(normal.y * .73h + .27h);
    return _EchoFieldGain * top * f.g * (1.0h + f.a * .18h) * half3(2.16h, 1.72h, 1.03h);
}
#endif
