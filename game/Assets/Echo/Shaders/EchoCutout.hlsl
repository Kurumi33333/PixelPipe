#ifndef ECHO_CUTOUT_INCLUDED
#define ECHO_CUTOUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

// Set once per frame by EchoCanopyCutout. Radius, soft edge and depth bias are world-independent.
float3 _EchoCutPos;
float3 _EchoCutCameraPos;
float _EchoCutRadius;
float _EchoCutSoft;
float _EchoCutDepthBias;
float _EchoCutStrength;
float _EchoCutHidden;
float _EchoCutDebug;
float _EchoSilhouetteEnabled;

// Ordered 4x4 threshold shared by foliage, kit geometry and the player silhouette.
float EchoBayer4(float2 pixelPosition)
{
    const float values[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    int2 cell = int2(abs(fmod(pixelPosition, 4.0)));
    return (values[cell.y * 4 + cell.x] + 0.5) / 16.0;
}

bool EchoIsCutCamera()
{
    float3 cameraDelta = _WorldSpaceCameraPos - _EchoCutCameraPos;
    return dot(cameraDelta, cameraDelta) < 0.0001;
}

bool EchoGetCanopyCutoutData(float eyeDepth, float4 positionCS, out float strength, out float distanceFromPlayer, out float radius, out float soft)
{
    strength = 0.0;
    distanceFromPlayer = 0.0;
    radius = 0.0;
    soft = 0.0;
    if (!EchoIsCutCamera())
        return false;

    strength = saturate(_EchoCutStrength);
    if (strength <= 0.0001)
        return false;

    float playerDepth = -TransformWorldToView(_EchoCutPos).z;
    if (eyeDepth >= playerDepth - max(_EchoCutDepthBias, 0.0))
        return false;

    float4 playerClip = TransformWorldToHClip(_EchoCutPos);
    if (playerClip.w <= 0.0001)
        return false;

    float2 playerUv = ComputeScreenPos(playerClip).xy / playerClip.w;
    float2 fragmentUv = GetNormalizedScreenSpaceUV(positionCS);
    float2 pixelDelta = (fragmentUv - playerUv) * _ScreenParams.xy;
    distanceFromPlayer = length(pixelDelta) / max(_ScreenParams.y, 1.0);
    radius = max(_EchoCutRadius, 0.0);
    soft = max(_EchoCutSoft, 0.0001);
    return true;
}

bool EchoCanopyCutoutDebugPixel(float eyeDepth, float4 positionCS)
{
    float strength, distanceFromPlayer, radius, soft;
    return _EchoCutDebug > 0.5
        && EchoGetCanopyCutoutData(eyeDepth, positionCS, strength, distanceFromPlayer, radius, soft)
        && distanceFromPlayer < radius + soft;
}

void EchoApplyCanopyCutoutAtDepth(float eyeDepth, float4 positionCS)
{
    float strength, distanceFromPlayer, radius, soft;
    if (!EchoGetCanopyCutoutData(eyeDepth, positionCS, strength, distanceFromPlayer, radius, soft))
        return;
    // Debug frames keep the marked geometry intact so the forward pass can paint the exact cutout footprint magenta.
    if (_EchoCutDebug > 0.5 && distanceFromPlayer < radius + soft)
        return;

    float edge = smoothstep(radius, radius + soft, distanceFromPlayer);
    // A 4x4 Bayer cell advances in 6.25% steps; keep two cells at minimum (12.5%) to guarantee at least 8% visibility.
    float hidden = max(saturate(_EchoCutHidden), 0.09375);
    float keep = lerp(hidden, 1.0, edge);
    keep = lerp(1.0, keep, strength);
    clip(keep - EchoBayer4(positionCS.xy));
}

void EchoApplyCanopyCutout(float3 positionWS, float4 positionCS)
{
    EchoApplyCanopyCutoutAtDepth(-TransformWorldToView(positionWS).z, positionCS);
}

void EchoApplyCanopyCutoutFromDepth(float4 positionCS)
{
    EchoApplyCanopyCutoutAtDepth(LinearEyeDepth(positionCS.z, _ZBufferParams), positionCS);
}

// A building between the camera and the player stays solid and opens a soft hole round the player (§463). A whole-building
// dither laid a dot pattern across half the screen. Per renderer strength from EchoOcclusion, the player and camera are global.
float _EchoHole;
float3 _EchoHolePos;
float3 _EchoHoleCamera;

void EchoApplyHole(float eyeDepth, float4 positionCS)
{
    if (_EchoHole <= 0.001)
        return;
    float3 cameraDelta = _WorldSpaceCameraPos - _EchoHoleCamera;
    if (dot(cameraDelta, cameraDelta) > 0.0001)
        return;
    if (eyeDepth >= -TransformWorldToView(_EchoHolePos).z - 0.8)
        return;
    float4 playerClip = TransformWorldToHClip(_EchoHolePos);
    if (playerClip.w <= 0.0001)
        return;
    float2 playerUv = ComputeScreenPos(playerClip).xy / playerClip.w;
    float2 pixelDelta = (GetNormalizedScreenSpaceUV(positionCS) - playerUv) * _ScreenParams.xy;
    float edge = smoothstep(0.17, 0.25, length(pixelDelta) / max(_ScreenParams.y, 1.0));
    clip(lerp(1.0 - _EchoHole, 1.0, edge) - EchoBayer4(positionCS.xy));
}

// A whole-renderer fade (EchoNearFade) wins; otherwise the hole applies. The always-armed canopy cutout is for leaves only: solid things open only when they really block the player.
void EchoApplyKitOcclusion(float3 positionWS, float4 positionCS, float dither, float alpha)
{
    if (dither < 0.999)
        clip(min(alpha, dither) - EchoBayer4(positionCS.xy));
}

void EchoApplyKitOcclusionFromDepth(float4 positionCS, float dither, float alpha)
{
    // Keep the existing property-block fade in depth passes too; foliage itself uses the canopy cutout.
    if (dither < 0.999)
        clip(min(alpha, dither) - EchoBayer4(positionCS.xy));
}

#endif
