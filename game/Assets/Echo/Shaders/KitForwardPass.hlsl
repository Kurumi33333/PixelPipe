#ifndef UNIVERSAL_FORWARD_LIT_PASS_INCLUDED
#define UNIVERSAL_FORWARD_LIT_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Echo/Shaders/EchoCutout.hlsl"

#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif

#if defined(_PARALLAXMAP)
#define REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR
#endif

#if (defined(_NORMALMAP) || (defined(_PARALLAXMAP) && !defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR))) || defined(_DETAIL)
#define REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR
#endif

// keep this file in sync with LitGBufferPass.hlsl

TEXTURE2D(_GrainTex); SAMPLER(sampler_GrainTex);
#if defined(_ECHO_MATTILES)
TEXTURE2D_ARRAY(_EchoTiles); SAMPLER(sampler_EchoTiles);
#endif

struct Attributes
{
    float4 positionOS   : POSITION;
    float3 normalOS     : NORMAL;
    float4 tangentOS    : TANGENT;
    float2 texcoord     : TEXCOORD0;
    float2 staticLightmapUV   : TEXCOORD1;
    float2 dynamicLightmapUV  : TEXCOORD2;
#if defined(_ECHO_MATTILES)
    float4 echoTile     : TEXCOORD3;    // xy tile uv, z layer, w bump strength (0 = glass and the like, no tile)
    float4 echoFace     : TEXCOORD4;    // plaster walls: x across the face (m), distance below its top (m), face width (m), w 1 = compose stone and stains
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float2 uv                       : TEXCOORD0;

#if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)
    float3 positionWS               : TEXCOORD1;
#endif

    float3 normalWS                 : TEXCOORD2;
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
    half4 tangentWS                : TEXCOORD3;    // xyz: tangent, w: sign
#endif

#ifdef _ADDITIONAL_LIGHTS_VERTEX
    half4 fogFactorAndVertexLight   : TEXCOORD5; // x: fogFactor, yzw: vertex light
#else
    half  fogFactor                 : TEXCOORD5;
#endif

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
    float4 shadowCoord              : TEXCOORD6;
#endif

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS                : TEXCOORD7;
#endif

    DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 8);
#ifdef DYNAMICLIGHTMAP_ON
    float2  dynamicLightmapUV : TEXCOORD9; // Dynamic lightmap UVs
#endif

#ifdef USE_APV_PROBE_OCCLUSION
    float4 probeOcclusion : TEXCOORD10;
#endif

#if defined(_ECHO_MATTILES)
    float4 echoTile : TEXCOORD11;
    float3 echoT    : TEXCOORD12;
    float4 echoFace : TEXCOORD13;
#endif

    float4 positionCS               : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

float4 _EchoBounce;       // global, set by EchoBounce.cs
half4  _EchoWindowGlow;   // global, set by EchoTimeOfDay.cs (rgb = HDR candlelit tint, w = dusk weight)

void InitializeInputData(Varyings input, half3 normalTS, out InputData inputData)
{
    inputData = (InputData)0;

#if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)
    inputData.positionWS = input.positionWS;
#endif

#if defined(DEBUG_DISPLAY)
    inputData.positionCS = input.positionCS;
#endif

    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
#if defined(_NORMALMAP) || defined(_DETAIL)
    float sgn = input.tangentWS.w;      // should be either +1 or -1
    float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
    half3x3 tangentToWorld = half3x3(input.tangentWS.xyz, bitangent.xyz, input.normalWS.xyz);

    #if defined(_NORMALMAP)
    inputData.tangentToWorld = tangentToWorld;
    #endif
    inputData.normalWS = TransformTangentToWorld(normalTS, tangentToWorld);
#else
    inputData.normalWS = input.normalWS;
#endif

    inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS);
    inputData.viewDirectionWS = viewDirWS;

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
    inputData.shadowCoord = input.shadowCoord;
#elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
#else
    inputData.shadowCoord = float4(0, 0, 0, 0);
#endif
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactorAndVertexLight.x);
    inputData.vertexLighting = input.fogFactorAndVertexLight.yzw;
#else
    inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
#endif

    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

    #if defined(DEBUG_DISPLAY)
    #if defined(DYNAMICLIGHTMAP_ON)
    inputData.dynamicLightmapUV = input.dynamicLightmapUV;
    #endif
    #if defined(LIGHTMAP_ON)
    inputData.staticLightmapUV = input.staticLightmapUV;
    #else
    inputData.vertexSH = input.vertexSH;
    #endif
    #if defined(USE_APV_PROBE_OCCLUSION)
    inputData.probeOcclusion = input.probeOcclusion;
    #endif
    #endif
}

void InitializeBakedGIData(Varyings input, inout InputData inputData)
{
    #if defined(_SCREEN_SPACE_IRRADIANCE)
    inputData.bakedGI = SAMPLE_GI(_ScreenSpaceIrradiance, input.positionCS.xy);
    #elif defined(DYNAMICLIGHTMAP_ON)
    inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.dynamicLightmapUV, input.vertexSH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
    #elif !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
    inputData.bakedGI = SAMPLE_GI(input.vertexSH,
        GetAbsolutePositionWS(inputData.positionWS),
        inputData.normalWS,
        inputData.viewDirectionWS,
        input.positionCS.xy,
        input.probeOcclusion,
        inputData.shadowMask);
    #else
    inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
    inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
    #endif
}

///////////////////////////////////////////////////////////////////////////////
//                  Vertex and Fragment functions                            //
///////////////////////////////////////////////////////////////////////////////

// Echo: screen-door dither for camera occlusion (1 = solid, 0 = fully gone).
// EchoBayer4 is shared with canopy cutout and player silhouette in EchoCutout.hlsl.
float _Dither;

// Used in Standard (Physically Based) shader
Varyings LitPassVertex(Attributes input)
{
    Varyings output = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);

    // normalWS and tangentWS already normalize.
    // this is required to avoid skewing the direction during interpolation
    // also required for per-vertex lighting and SH evaluation
    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

    half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);

    half fogFactor = 0;
    #if !defined(_FOG_FRAGMENT)
        fogFactor = ComputeFogFactor(vertexInput.positionCS.z);
    #endif

    output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);

    // already normalized from normal transform to WS.
    output.normalWS = normalInput.normalWS;
#if defined(_ECHO_MATTILES)
    output.echoTile = input.echoTile;
    output.echoT = TransformObjectToWorldDir(input.tangentOS.xyz);
    output.echoFace = input.echoFace;
#endif
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR) || defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    real sign = input.tangentOS.w * GetOddNegativeScale();
    half4 tangentWS = half4(normalInput.tangentWS.xyz, sign);
#endif
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
    output.tangentWS = tangentWS;
#endif

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);
    half3 viewDirTS = GetViewDirectionTangentSpace(tangentWS, output.normalWS, viewDirWS);
    output.viewDirTS = viewDirTS;
#endif

    OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
#ifdef DYNAMICLIGHTMAP_ON
    output.dynamicLightmapUV = input.dynamicLightmapUV.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
#endif
    OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.vertexSH, output.probeOcclusion);
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    output.fogFactorAndVertexLight = half4(fogFactor, vertexLight);
#else
    output.fogFactor = fogFactor;
#endif

#if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)
    output.positionWS = vertexInput.positionWS;
#endif

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
    output.shadowCoord = GetShadowCoord(vertexInput);
#endif

    output.positionCS = vertexInput.positionCS;

    return output;
}

// Used in Standard (Physically Based) shader
void LitPassFragment(
    Varyings input
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#if defined(_PARALLAXMAP)
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS = input.viewDirTS;
#else
    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
    half3 viewDirTS = GetViewDirectionTangentSpace(input.tangentWS, input.normalWS, viewDirWS);
#endif
    ApplyPerPixelDisplacement(viewDirTS, input.uv);
#endif

    SurfaceData surfaceData;
    InitializeStandardLitSurfaceData(input.uv, surfaceData);

#ifdef LOD_FADE_CROSSFADE
    LODFadeCrossFade(input.positionCS);
#endif

    InputData inputData;
    InitializeInputData(input, surfaceData.normalTS, inputData);
    {   // Echo: world-space triplanar grain, so flat atlas colours read as worn material (wood fibre, plaster grit, stone)
        float3 wp = input.positionWS; float3 tn = abs(inputData.normalWS); tn /= (tn.x + tn.y + tn.z + 1e-4);
        float3 gf = SAMPLE_TEXTURE2D(_GrainTex, sampler_GrainTex, wp.zy * 0.8).rgb * tn.x + SAMPLE_TEXTURE2D(_GrainTex, sampler_GrainTex, wp.xz * 0.8).rgb * tn.y + SAMPLE_TEXTURE2D(_GrainTex, sampler_GrainTex, wp.xy * 0.8).rgb * tn.z;
        float3 gc = SAMPLE_TEXTURE2D(_GrainTex, sampler_GrainTex, wp.zy * 0.17).rgb * tn.x + SAMPLE_TEXTURE2D(_GrainTex, sampler_GrainTex, wp.xz * 0.17).rgb * tn.y + SAMPLE_TEXTURE2D(_GrainTex, sampler_GrainTex, wp.xy * 0.17).rgb * tn.z;
        float fade = saturate(1.4 - distance(_WorldSpaceCameraPos, wp) / 90.0);
        float wall = 1 - saturate(tn.y * 1.6);
        float relY = wp.y - UNITY_MATRIX_M._m13;                          // height above building/object foot (terrace-safe!)
        float low = lerp(0.68, 1.0, saturate((relY + 0.15) / 1.45));      // subtle earthy contact grounding creeping up wall bases
        float footOcc = lerp(0.72, 1.0, saturate(relY / 0.80));
#if defined(_ECHO_MATTILES)
        // Painted material tiles (§458, Phase 1 PBR upgrade): native 1024x1024 Mip 0 sampling (zero forced Mip2/3 blur!).
        float4 et = input.echoTile;
        if (et.w > 0.001)
        {
            float2 tuv = et.xy; float layer = round(et.z);
            bool isShingle = abs(layer - 4.0) < 0.5;
            bool isStone = abs(layer - 3.0) < 0.5;
            // Per-object variation for masonry/timber so neighboring houses & walls do not repeat the exact same brick alignment
            float2 objOff = frac(float2(UNITY_MATRIX_M._m03 * 0.317 + UNITY_MATRIX_M._m23 * 0.193, UNITY_MATRIX_M._m23 * 0.431 - UNITY_MATRIX_M._m03 * 0.137));
            if (isStone) tuv += objOff;
            float4 tl = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, tuv, layer);
            float2 e = float2((isShingle ? 6.0 : 3.0) / 1024.0, 0);
            float hU = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, tuv + e.xy, layer).a;
            float hV = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, tuv + e.yx, layer).a;
            float2 fw = fwidth(tuv * 1024.0);
            float bumpK = et.w, grainN = 0.1; float3 stainMul = 1;
            float3 wTint = 1.0; float matSmooth = 0.04; float matOcc = 1.0;
            float4 mkM = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, wp.xz * 0.09 + float2(wp.y * 0.05, 0.0), 5);
            if (isShingle)
            {
                float s = saturate((max(fw.x, fw.y) - 0.5) / 1.2);
                bumpK *= lerp(0.75, 0.25, s);
                grainN *= lerp(0.45, 0.15, s);
            }
            float isWall = input.echoFace.w > 0.5 ? 1.0 : 0.0;
            if (layer < 0.5 && isWall > 0.5)
            {
                // Plaster wall (§463): warm aged parchment-stucco, exposed fieldstone courses at foot, gentle eave under-shadow.
                wTint = float3(1.03, 0.99, 0.92);
                float h = tuv.y * 6.0;
                float2 ob = frac(float2(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m23) * 0.137);
                float4 mk = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, tuv + ob, 5);
                float side = min(input.echoFace.x, input.echoFace.z - input.echoFace.x);
                float foot = 1 - smoothstep(0.45, 1.45, h);
                float nearSide = 1 - smoothstep(0.0, 1.1, side);
                float reveal = mk.r + foot * 0.62 + nearSide * 0.10 * saturate(1.6 - h * 0.2) + (mk.a - 0.5) * 0.14 + (mk.b - 0.5) * 0.22;
                float st = smoothstep(0.87, 0.885, reveal);
                float lip = smoothstep(0.84, 0.87, reveal) * (1 - st);
                float eave = 1 - smoothstep(0.05, 1.25, input.echoFace.y + (mk.g - 0.5) * 2.0);
                float damp = 1 - smoothstep(0.7, 2.1, h + (mk.b - 0.5) * 1.5);
                float dirt = 1 - smoothstep(0.0, 0.28, side);
                stainMul = (1 - eave * 0.28) * (1 - damp * 0.18) * (1 - dirt * 0.12) * (1 + (mk.b - 0.5) * 0.1) * (1 - lip * 0.32);
                matSmooth = 0.03;
                matOcc = (1.0 - lip * 0.22) * (1.0 - eave * 0.14);
                if (st > 0.001)
                {
                    float2 suv = tuv * 1.65 + ob;
                    float4 ts = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, suv, 3);
                    float suh = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, suv + e.xy, 3).a;
                    float svh = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, suv + e.yx, 3).a;
                    tl = lerp(tl, float4(ts.rgb * float3(0.74, 0.70, 0.64), ts.a), st);
                    wTint = lerp(wTint, float3(1.0, 1.0, 1.0), st);
                    hU = lerp(hU, suh, st); hV = lerp(hV, svh, st); bumpK = lerp(bumpK, 4.0, st);
                    stainMul = lerp(stainMul, (1 - eave * 0.20) * (1 - damp * 0.10), st);
                    matSmooth = lerp(matSmooth, 0.04, st);
                    matOcc = lerp(matOcc, lerp(0.54, 1.0, saturate(ts.a * 1.2)), st);
                }
                grainN = 0.035;
            }
            else if (layer < 0.5)
            {
                wTint = float3(1.03, 0.99, 0.92);
                grainN = 0.035;
                matSmooth = 0.03;
            }
            else if (layer < 2.5)
            {
                // Beam (1) & Planks (2): matte aged timber + grain AO
                matSmooth = 0.05;
                matOcc = lerp(0.54, 1.0, saturate(tl.a * 1.16));
                wTint = lerp(0.86, 1.08, mkM.g) * lerp(0.82, 1.0, saturate((input.normalWS.y + 0.6) * 1.2)) * float3(0.92, 0.88, 0.83);
            }
            else if (isStone)
            {
                // Stone (3): crisp matte fieldstone
                matSmooth = 0.04;
                matOcc = lerp(0.50, 1.0, saturate(tl.a * 1.20));
                float2 mkSuv = wp.xz * 0.16 + float2(wp.y * 0.11, wp.z * 0.07);
                float4 mkS = SAMPLE_TEXTURE2D_ARRAY(_EchoTiles, sampler_EchoTiles, mkSuv, 5);
                float mossS = smoothstep(0.58, 0.85, mkS.g) * saturate(1.2 - max(0.0, relY) * 0.35) * 0.28;
                float3 stoneHue = float3(lerp(0.86, 1.10, mkS.r), lerp(0.90, 1.04, mkS.b), lerp(1.04, 0.84, mkS.r));
                wTint = stoneHue * lerp(0.80, 1.08, mkS.a) * lerp(float3(1.0, 1.0, 1.0), float3(0.70, 0.88, 0.58), mossS);
            }
            else if (isShingle)
            {
                // Shingle (4): rich warm burnt-terracotta / deep charcoal-slate depth (prevents chalky pale grey roofs), deep overlap shadow & crisp relief
                float roofLum = dot(surfaceData.albedo, float3(0.3, 0.55, 0.15));
                float roofWarmth = saturate((surfaceData.albedo.r - surfaceData.albedo.b) * 4.5 + 0.35);
                float3 deepRoof = lerp(float3(0.28, 0.31, 0.36), float3(0.48, 0.29, 0.21), roofWarmth);
                surfaceData.albedo = lerp(surfaceData.albedo, deepRoof, saturate((roofLum - 0.32) * 1.55) * fade);

                float specKeep = 1.0 - saturate((max(fw.x, fw.y) - 0.35) / 0.9);
                float moss = smoothstep(0.64, 0.88, mkM.r) * saturate(1.25 - input.normalWS.y * 0.85) * 0.24;
                matSmooth = lerp(0.03, 0.20, smoothstep(0.48, 0.78, tl.a)) * specKeep * (1.0 - moss * 2.5);
                matOcc = lerp(0.45, 1.0, saturate(tl.a * 1.25));
                wTint = lerp(float3(1.0, 1.0, 1.0), float3(0.76, 0.90, 0.64), moss) * lerp(0.88, 1.06, mkM.g) * lerp(0.78, 1.08, saturate(tl.a * 1.2));
            }
            else
            {
                // Thatch (6) & Cloth (7): dry matte weave/straw + fibre AO
                matSmooth = 0.03;
                matOcc = lerp(0.52, 1.0, saturate(tl.a * 1.2));
            }
            float3 nG = normalize(input.normalWS); float3 tG = normalize(input.echoT - nG * dot(input.echoT, nG)); float3 bG = cross(nG, tG);
            surfaceData.albedo *= lerp(1.0, tl.rgb * 2.0 * wTint * lerp(0.95, 1.05, gf.r) * stainMul * lerp(1.0, low, wall * 0.85), fade);
            inputData.normalWS = normalize(inputData.normalWS - (tG * (hU - tl.a) + bG * (hV - tl.a)) * bumpK * fade + (gf - 0.5) * grainN * fade);
            surfaceData.smoothness = lerp(surfaceData.smoothness, matSmooth, fade);
            surfaceData.occlusion = min(surfaceData.occlusion, lerp(1.0, matOcc, fade));
            surfaceData.occlusion = min(surfaceData.occlusion, lerp(1.0, footOcc, wall * fade));
        }
        else if (et.z < -2.5 && et.z > -3.5)
        {
            // Wrought iron ties / hinges / brackets
            surfaceData.metallic = 0.72;
            surfaceData.smoothness = 0.42;
            surfaceData.occlusion = min(surfaceData.occlusion, 0.85);
        }
        else if (et.z < -1.5)
        {
            // Window glass panes: deep reflective tint + sky specular + cozy tavern-warm interior candlelit glow at dusk
            surfaceData.albedo *= lerp(1.0, float3(0.42, 0.52, 0.68), fade);
            surfaceData.metallic = 0.06;
            surfaceData.smoothness = 0.88;
            float winHash = frac(sin(dot(floor(wp.xz * 0.5) + float2(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m23), float2(12.9898, 78.233))) * 43758.5453);
            float hearthGrad = lerp(1.14, 0.82, saturate(frac(max(0.0, relY) * 0.55)));
            float winWarm = _EchoWindowGlow.w * lerp(0.68, 1.28, winHash) * hearthGrad;
            surfaceData.albedo = lerp(surfaceData.albedo, float3(1.0, 0.68, 0.28), saturate(winWarm * 0.85));
            surfaceData.emission += _EchoWindowGlow.rgb * winWarm;
        }
        else
        {
            surfaceData.smoothness = 0.05;
            surfaceData.occlusion = min(surfaceData.occlusion, lerp(1.0, footOcc, wall * fade));
        }
        surfaceData.albedo = lerp(surfaceData.albedo, dot(surfaceData.albedo, float3(0.3, 0.55, 0.15)).xxx, 0.07);   // keep warm terracotta, stucco & walnut rich
#else
        surfaceData.albedo *= lerp(1.0, lerp(0.76, 1.24, gf.r) * lerp(0.86, 1.12, gc.g) * lerp(1.0, low, wall * 0.85), fade);
        surfaceData.albedo = lerp(surfaceData.albedo, dot(surfaceData.albedo, float3(0.3, 0.55, 0.15)).xxx, 0.07);
        surfaceData.occlusion = min(surfaceData.occlusion, lerp(1.0, footOcc, wall * fade));
        float glassGate = 1.0 - smoothstep(0.45, 0.75, surfaceData.smoothness);
        float3 bump = (float3(gf.g, gc.b, gf.b) - 0.5) * 0.75 * fade * glassGate;
        inputData.normalWS = normalize(inputData.normalWS + bump);
#endif
    }
    SETUP_DEBUG_TEXTURE_DATA(inputData, UNDO_TRANSFORM_TEX(input.uv, _BaseMap));

#if defined(_DBUFFER)
    ApplyDecalToSurfaceData(input.positionCS, surfaceData, inputData);
#endif

    InitializeBakedGIData(input, inputData);

    half4 color = UniversalFragmentPBR(inputData, surfaceData);
    {   // Echo §502: one bounce of sunlight off the ground (EchoBounce sets the colour = sun x ground albedo). Walls and undersides
        // catch it, roofs do not; it fades with height above the building's foot and is held back in creases by the SSAO.
        AmbientOcclusionFactor ebAo = CreateAmbientOcclusionFactor(inputData, surfaceData);
        half ebW = saturate(0.55 - 0.55 * inputData.normalWS.y);
        half ebH = 1.0 / (1.0 + max(0.0, input.positionWS.y - UNITY_MATRIX_M._m13) * 0.3);
        color.rgb += surfaceData.albedo * _EchoBounce.rgb * ebW * ebH * ebAo.indirectAmbientOcclusion;
    }
    color.rgb = MixFog(color.rgb, inputData.fogCoord);
    color.a *= saturate(1.0 - 0.6 * _EchoHole);   // see-through (§593): EchoOcclusion swaps a blocking building to a transparent twin and drops its opacity by 60%
    color.a = OutputAlpha(color.a, IsSurfaceTypeTransparent(_Surface));

    // EchoOcclusion's whole-renderer fade remains visible; the shared include adds a local cutout otherwise.
    bool cutDebugPixel = EchoCanopyCutoutDebugPixel(-TransformWorldToView(input.positionWS).z, input.positionCS);
    if (cutDebugPixel)
        color.rgb = half3(1, 0, 1);
    else
        EchoApplyKitOcclusion(input.positionWS, input.positionCS, _Dither, color.a);

    outColor = color;

#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
