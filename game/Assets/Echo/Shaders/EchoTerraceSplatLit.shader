Shader "Echo/TerraceSplatLit"
{
    Properties
    {
        [NoScaleOffset] _GroundContact ("Baked Ground Contact", 2D) = "black" {}
        _GrassMap ("Grass Diffuse", 2D) = "white" {}
        _GrassBump ("Grass Normal", 2D) = "bump" {}
        _CobbleMap ("Cobble Diffuse", 2D) = "white" {}
        _CobbleBump ("Cobble Normal", 2D) = "bump" {}
        _DirtMap ("Dirt Diffuse", 2D) = "white" {}
        _DirtBump ("Dirt Normal", 2D) = "bump" {}
        _SoilMap ("Soil Diffuse", 2D) = "white" {}
        _SoilBump ("Soil Normal", 2D) = "bump" {}
        _TempleMap ("Temple Flagstone Diffuse", 2D) = "white" {}
        _TempleBump ("Temple Flagstone Normal", 2D) = "bump" {}
        _CliffMap ("Cliff Diffuse", 2D) = "white" {}
        _CliffBump ("Cliff Normal", 2D) = "bump" {}
        _BoulderMap ("Boulder Top Diffuse", 2D) = "white" {}
        _BoulderBump ("Boulder Top Normal", 2D) = "bump" {}
        _GravelMap ("Road Edge Gravel Diffuse", 2D) = "black" {}
        _GravelBump ("Road Edge Gravel Normal", 2D) = "bump" {}
        _BumpStrength ("Bump Strength", Range(0, 2)) = 1.0
        _CliffBumpStrength ("Cliff Bump Strength", Range(0, 2)) = 1.35
        _CobbleScale ("Cobble World Scale", Float) = 6.2
        _GrassScale ("Grass World Scale", Float) = 7.2
        _DirtScale ("Dirt World Scale", Float) = 7.0
        _RoadSmoothness ("Road Smoothness", Range(0, 1)) = 0.28
        _CobbleMacro ("Cobble Macro Variation", Range(0, 1)) = 0.0
        _CliffScale ("Cliff Triplanar Scale", Float) = 12.0
        _CliffSlopeMin ("Slope Rock Start", Range(0.02, 0.5)) = 0.24
        _CliffSlopeMax ("Slope Rock Full", Range(0.1, 0.8)) = 0.56
        _SlopeSoilBlend ("Slope Upper Soil Blend", Range(0, 1)) = 0.0
        _StandardRoadTex ("Standard Horizontal Road Texture", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        TEXTURE2D(_GrassMap);  SAMPLER(sampler_GrassMap);
        TEXTURE2D(_GrassBump); SAMPLER(sampler_GrassBump);
        TEXTURE2D(_CobbleMap); TEXTURE2D(_CobbleBump);
        TEXTURE2D(_DirtMap);   TEXTURE2D(_DirtBump);
        TEXTURE2D(_SoilMap);   TEXTURE2D(_SoilBump);
        TEXTURE2D(_TempleMap); TEXTURE2D(_TempleBump);
        TEXTURE2D(_CliffMap);  TEXTURE2D(_CliffBump);
        TEXTURE2D(_BoulderMap); TEXTURE2D(_BoulderBump);
        TEXTURE2D(_GravelMap); TEXTURE2D(_GravelBump);
        float4 _EchoBounce;

        CBUFFER_START(UnityPerMaterial)
            float _BumpStrength;
            float _CliffBumpStrength;
            float _CobbleScale;
            float _GrassScale;
            float _DirtScale;
            float _RoadSmoothness;
            float _CobbleMacro;
            float _CliffScale;
            float _CliffSlopeMin;
            float _CliffSlopeMax;
            float _SlopeSoilBlend;
            float _StandardRoadTex;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float2 uv0        : TEXCOORD0;
            float2 uv1        : TEXCOORD1; // (cobbleW, dirtW)
            float2 uv2        : TEXCOORD2; // (+soilW or -templeW, cliffW)
            float2 meadow     : TEXCOORD4;
            float2 uv3        : TEXCOORD3; // (roadFwd.x, roadFwd.y)
        };

        float3 BlendPlanarSlopeNormalWS(float3 wn, float3 topSum)
        {
            float3 topTS = normalize(float3(topSum.xy, max(topSum.z, 1e-3)));
            // Orthonormal RNM rotation mapping flat +Y planar XZ tangent space onto sloped macro normal wn without skew
            float3 rnmT = float3(wn.x, wn.y + 1.0, wn.z);
            float3 rnmU = float3(-topTS.x, topTS.z, -topTS.y);
            return normalize(rnmT * (dot(rnmT, rnmU) / max(rnmT.y, 1e-4)) - rnmU);
        }

        float3 SampleTerraceCliffNormalWS(float3 wp, float3 wn, float3 bf, float2 uvRX, float2 uvRY, float2 uvRZ)
        {
            float3 nRX = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffBump,   sampler_GrassBump, uvRX), _CliffBumpStrength);
            float3 nRY = UnpackNormalScale(SAMPLE_TEXTURE2D(_BoulderBump, sampler_GrassBump, uvRY), _CliffBumpStrength * 0.85);
            float3 nRZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffBump,   sampler_GrassBump, uvRZ), _CliffBumpStrength);

            float3 wsRX = float3(wn.x * nRX.z, nRX.y + wn.y, nRX.x + wn.z);
            float3 wsRY = float3(nRY.x + wn.x, wn.y * nRY.z, nRY.y + wn.z);
            float3 wsRZ = float3(nRZ.x + wn.x, nRZ.y + wn.y, wn.z * nRZ.z);
            return normalize(wsRX * bf.x + wsRY * bf.y + wsRZ * bf.z);
        }

        float VNoise2D(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            float a = frac(sin(dot(i + float2(0.0, 0.0), float2(127.1, 311.7))) * 43758.5453);
            float b = frac(sin(dot(i + float2(1.0, 0.0), float2(127.1, 311.7))) * 43758.5453);
            float c = frac(sin(dot(i + float2(0.0, 1.0), float2(127.1, 311.7))) * 43758.5453);
            float d = frac(sin(dot(i + float2(1.0, 1.0), float2(127.1, 311.7))) * 43758.5453);
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }

        float Fbm2(float2 p)
        {
            return VNoise2D(p) * 0.65 + VNoise2D(p * 2.13 + float2(17.3, 9.2)) * 0.35;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #pragma multi_compile_fog
            #define ECHO_GROUND_RECEIVER
            #include "Assets/Echo/Shaders/EchoLightingCommon.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 splat      : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                float2 meadow     : TEXCOORD5;
                float4 roadUVDir  : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wpos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionWS = wpos;
                o.positionCS = TransformWorldToHClip(wpos);
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                o.splat      = float4(v.uv1.x, v.uv1.y, v.uv2.x, v.uv2.y);
                o.fogFactor  = ComputeFogFactor(o.positionCS.z);
                o.meadow = v.meadow;
                o.roadUVDir  = float4(v.uv0.x, v.uv0.y, v.uv3.x, v.uv3.y);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 wp = i.positionWS;
                float3 wn = normalize(i.normalWS);

                float2 uvG = (wp.xz + 315.0) / max(_GrassScale, 0.5);
                float2 uvC = (wp.xz + 315.0) / max(_CobbleScale, 0.5);
                float2 uvD = (wp.xz + 315.0) / max(_DirtScale, 0.5);
                float2 uvS = (wp.xz + 315.0) / 6.5;
                float2 uvT = (wp.xz + 315.0) / max(_CobbleScale, 0.5);

                // Rotate UV 90 deg when using OT2 raw EnvMdrTX_City_B_Grd_A_Field (_CobbleMacro > 0 && _StandardRoadTex < 0.5); keep unrotated for standard horizontal road textures
                float2 uvC_ot2 = float2(uvC.y * 1.65, uvC.x * 1.22);
                float useOt2Road = step(0.01, _CobbleMacro) * (1.0 - step(0.5, _StandardRoadTex));
                float2 uvC_eff = lerp(uvC, uvC_ot2, useOt2Road);

                // Full native Mip 0 clarity (zero SnapPixelUV Mip2 clamping, zero smeared multi-lerp mud)
                half3 aG = SAMPLE_TEXTURE2D(_GrassMap,  sampler_GrassMap, uvG).rgb;
                half4 cobRGBA = SAMPLE_TEXTURE2D(_CobbleMap, sampler_GrassMap, uvC_eff);
                half3 aC_raw = cobRGBA.rgb;
                half3 aD = SAMPLE_TEXTURE2D(_DirtMap,   sampler_GrassMap, uvD).rgb;
                half3 aS = SAMPLE_TEXTURE2D(_SoilMap,   sampler_GrassMap, uvS).rgb;

                float2 warp = float2(Fbm2(wp.xz * 0.26 + 3.1), Fbm2(wp.xz * 0.26 + 11.7));
                float nMacro = Fbm2(wp.xz * 0.32 + warp * 0.90);
                float nTone  = Fbm2(wp.xz * 0.58 - warp * 0.65 + 41.2);
                float nMid   = Fbm2(wp.xz * 1.25 + warp * 1.05 + 27.4);
                float nFine  = Fbm2(wp.xz * 3.90 + 51.9);

                float3 nS_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_SoilBump,   sampler_GrassBump, uvS), 0.90 * _BumpStrength);

                float dirLen = length(i.roadUVDir.zw);
                float useRoadSpline = step(0.25, dirLen) * step(0.5, _StandardRoadTex);
                float3 nG_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassBump,  sampler_GrassBump, uvG), lerp(0.85, 0.44, useRoadSpline) * _BumpStrength);
                float2 F = lerp(float2(0.0, 1.0), i.roadUVDir.zw / max(dirLen, 1e-4), useRoadSpline);
                float2 R = float2(F.y, -F.x);

                half3 aD_road = aD;
                float3 nD_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtBump, sampler_GrassBump, uvD), 1.00 * _BumpStrength);
                float dampMask = 0.0;
                float grassHeight = saturate((sqrt(max(0.0, dot(aG, half3(.30h,.55h,.15h)))) - .14) / .14);
                float verge = 0.0;
                float erosion = 0.0;
                // Across a fork the nearest branch changes abruptly. Detect that
                // stretch in metres so the fallback does not depend on zoom.
                float2 roadDX = ddx(i.roadUVDir.xy), roadDY = ddy(i.roadUVDir.xy);
                float2 groundDX = ddx(wp.xz), groundDY = ddy(wp.xz);
                float stretch = (dot(roadDX,roadDX) + dot(roadDY,roadDY))
                    / max(1e-8, dot(groundDX,groundDX) + dot(groundDY,groundDY));

                if (useRoadSpline > 0.5)
                {
                    float dirtScale = max(_DirtScale, 0.5);
                    float2 wobble = float2((nMacro - 0.5) * 0.16, (nTone - 0.5) * 0.22);
                    float2 roadM = i.roadUVDir.xy;
                    float2 uvD1 = (roadM + wobble) / dirtScale;
                    float2 uvD2 = float2(-roadM.x + 1.43 + wobble.x * 0.5, roadM.y + 1.91 - wobble.y * 0.5) / dirtScale;

                    half3 aD1 = SAMPLE_TEXTURE2D(_DirtMap, sampler_GrassMap, uvD1).rgb;
                    half3 aD2 = SAMPLE_TEXTURE2D(_DirtMap, sampler_GrassMap, uvD2).rgb;
                    float3 nD1_local = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtBump, sampler_GrassBump, uvD1), 1.05 * _BumpStrength);
                    float3 nD2_local = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtBump, sampler_GrassBump, uvD2), 1.05 * _BumpStrength);
                    nD2_local.x = -nD2_local.x; // Keep tangent normal consistent across mirrored -roadM.x

                    float patchMask = smoothstep(0.28, 0.72, Fbm2(roadM * 0.24 + float2(7.3, 19.1)));
                    float h1 = dot(aD1, half3(0.30h, 0.55h, 0.15h));
                    float h2 = dot(aD2, half3(0.30h, 0.55h, 0.15h));
                    float sharpW = smoothstep(0.30, 0.70, saturate(patchMask + (h2 - h1) * 1.15));

                    aD_road = lerp(aD1, aD2, (half)sharpW);
                    float3 nD_local = normalize(lerp(nD1_local, nD2_local, sharpW));
                    float2 nD_xz = R * nD_local.x + F * nD_local.y;
                    // Use the continuous world-space soil at forks and eroded margins.
                    float margin = saturate(i.splat.y);
                    verge = smoothstep(.035, .34, margin) * (1.0 - smoothstep(.69, .96, margin))
                        * (1.0 - saturate(i.splat.x + abs(i.splat.z) + i.splat.w)) * i.meadow.y;
                    // Raised blades survive in ragged islands. Adjacent pits expose soil.
                    erosion = (nMid - .5) * .79 + (nFine - .5) * .62 + (.5 - i.meadow.x) * .35
                        + (.5 - grassHeight) * .32;
                    float planar = max(verge * .80, i.meadow.y * smoothstep(1.75, 4.0, stretch));
                    aD_road = lerp(aD_road, aD, planar);
                    nD_ts = normalize(lerp(float3(nD_xz.x, nD_xz.y, nD_local.z), nD_ts, planar));

                    // Cross-sectional road crown (compacted lighter center vs damp darker shoulder) & macro dry/damp variation
                    float roadEdgeT = saturate(abs(roadM.x) / 1.55);
                    dampMask = smoothstep(0.30, 0.76, nMacro * 0.58 + nTone * 0.42);
                    half3 dryTint = half3(1.09h, 1.04h, 0.96h);
                    half3 dampTint = half3(0.72h, 0.69h, 0.65h);
                    half crossShade = lerp(1.06h, 0.82h, (half)smoothstep(0.25, 0.95, roadEdgeT));
                    aD_road *= lerp(dryTint, dampTint, (half)dampMask) * crossShade;

                    // Damp moss/soil seepage in road crevices & outer shoulders
                    float dirtCrevice = 1.0 - smoothstep(0.18, 0.48, dot(aD_road, half3(0.30h, 0.55h, 0.15h)));
                    float shoulderMoss = lerp(smoothstep(.45, .98, roadEdgeT) * .36,
                        verge * smoothstep(.23, .74, dampMask + .4 * nFine - erosion) * .68, i.meadow.y);
                    float mossInDirt = saturate((dampMask * dirtCrevice * 0.42 + shoulderMoss) * (0.45 + 0.55 * nMid));
                    aD_road = lerp(aD_road, aS * half3(0.88h, 0.90h, 0.82h), (half)mossInDirt);
                    nD_ts = normalize(lerp(nD_ts, nS_ts, mossInDirt * 0.65));
                }

                // Legacy plaza cobble tint when _CobbleMacro == 0 (preserves Valley.unity), or true weathered brick tint when _StandardRoadTex >= 0.5
                half3 aC_legacy_valley = lerp(aC_raw, half3(0.47h, 0.39h, 0.29h), 0.18h) * half3(1.12h, 1.09h, 1.03h);
                half3 aC_legacy = lerp(aC_legacy_valley, aC_raw * half3(1.42h, 1.40h, 1.36h), (half)step(0.5, _StandardRoadTex));

                // In EnvMdrTX_City_B_Grd_A_Field_cl, narrow innermost mortar joints sit above A=0.76; for standard RGB road textures derive mortar from darkness
                half mortarMaskOt2 = (half)smoothstep(0.78, 0.97, cobRGBA.a);
                half mortarMaskStd = (half)(1.0 - smoothstep(0.07, 0.24, dot(cobRGBA.rgb, half3(0.30h, 0.55h, 0.15h))));
                half mortarMask = lerp(mortarMaskOt2, mortarMaskStd, (half)step(0.5, _StandardRoadTex));
                half stoneCrown = (half)(1.0 - (float)mortarMask);
                half3 smoothStone = lerp(cobRGBA.rgb, half3(0.023h, 0.021h, 0.017h), 0.34h);
                half3 baseStoneOt2 = smoothStone * half3(2.10h, 1.88h, 1.78h) + half3(0.015h, 0.014h, 0.012h);
                half3 baseStone = lerp(baseStoneOt2, cobRGBA.rgb * half3(1.06h, 1.02h, 0.96h), (half)step(0.5, _StandardRoadTex));
                // Break repeating tile color: subtle shift between cool weathered ash-grey stone and muted dusty taupe
                half3 toneTint = lerp(half3(0.86h, 0.89h, 0.94h), half3(1.02h, 0.96h, 0.90h), (half)smoothstep(0.28, 0.72, nTone));
                baseStone *= toneTint * lerp(0.91h, 1.05h, (half)nMid);

                // Irregular soil/dust overlay wash (mirrors OT2 GrdV2 LndTX_Cave_Grd_Soil_Dark layer) filling seams & softening contrast
                float soilWash = smoothstep(0.26, 0.78, nMacro * 0.62 + nMid * 0.38);
                half3 dustySoil = aD * half3(0.72h, 0.68h, 0.61h);
                half3 mortarCol = lerp(baseStone * half3(0.72h, 0.69h, 0.66h), dustySoil * 0.92h, (half)(0.45 + 0.45 * soilWash));
                half3 ot2Decoded = lerp(baseStone, mortarCol, mortarMask);
                half3 aC_macro = lerp(ot2Decoded, dustySoil, (half)(soilWash * (0.16 + 0.28 * (float)mortarMask)));
                aC_macro *= lerp(0.82h, 1.04h, (half)smoothstep(0.20, 0.75, nMacro));

                // Crevice moss/grass stain seeping inside damp stone cracks & worn edges
                float interiorMoss = smoothstep(0.56, 0.86, nMacro * 0.55 + nMid * 0.45) * smoothstep(0.36, 0.90, (float)mortarMask + (1.0 - nFine) * 0.24);
                aC_macro = lerp(aC_macro, aG * half3(0.80h, 0.84h, 0.66h), (half)(interiorMoss * 0.52));

                // Sparse tiny fallen olive/autumn leaf flecks across flagstones
                float2 leafCell = floor((wp.xz + 315.0) * 1.85);
                float2 leafF = frac((wp.xz + 315.0) * 1.85) - 0.5;
                float lh = frac(sin(dot(leafCell, float2(127.1, 311.7))) * 43758.5453);
                float leafMask = step(0.92, lh) * smoothstep(0.12, 0.04, length(leafF + (frac(lh * float2(17.3, 31.7)) - 0.5) * 0.45));
                half3 leafCol = lerp(half3(0.15h, 0.14h, 0.07h), half3(0.19h, 0.13h, 0.06h), (half)frac(lh * 9.7));
                aC_macro = lerp(aC_macro, leafCol, (half)(leafMask * 0.34));
                half3 aC = lerp(aC_legacy, aC_macro, (half)_CobbleMacro);
                half3 aT_legacy = SAMPLE_TEXTURE2D(_TempleMap, sampler_GrassMap, uvT).rgb;
                half3 aT = lerp(aT_legacy, aC_macro, (half)_CobbleMacro);

                float3 nC_ts_raw = UnpackNormalScale(SAMPLE_TEXTURE2D(_CobbleBump, sampler_GrassBump, uvC_eff), lerp(0.58, 1.10, step(0.5, _StandardRoadTex)) * _BumpStrength);
                // OT2 normal has R=-dH/du and G=+dH/dv rotated 90 deg; standard OpenGL normal (+X right, +Y up) maps to BlendPlanarSlopeNormalWS N=(-tx, tz, -ty) via (-nx, -ny, nz)
                float3 nC_ts_ot2 = float3(-nC_ts_raw.y, nC_ts_raw.x, nC_ts_raw.z);
                float3 nC_ts_std = float3(-nC_ts_raw.x, -nC_ts_raw.y, nC_ts_raw.z);
                float3 nC_ts = lerp(nC_ts_raw, lerp(nC_ts_ot2, nC_ts_std, step(0.5, _StandardRoadTex)), step(0.01, _CobbleMacro));
                float3 nT_ts_legacy = UnpackNormalScale(SAMPLE_TEXTURE2D(_TempleBump, sampler_GrassBump, uvT), 0.90 * _BumpStrength);
                float3 nT_ts = lerp(nT_ts_legacy, nC_ts_ot2, step(0.01, _CobbleMacro));

                // Whiteout World-Space Triplanar Cliff (strong side projection on slopes so boulder top doesn't wash out rock blocks)
                float3 bf = pow(abs(wn), 3.0);
                bf /= max(bf.x + bf.y + bf.z, 1e-4);
                float3 bfSide = float3(bf.x, bf.y * 0.22, bf.z);
                bfSide /= max(bfSide.x + bfSide.y + bfSide.z, 1e-4);

                float cScale = max(1.0, _CliffScale);
                float2 uvRX = float2(wp.z + 315.0, wp.y + 2.0) / float2(cScale, cScale * 0.85);
                float2 uvRY = (wp.xz + 315.0) / cScale;
                float2 uvRZ = float2(wp.x + 315.0, wp.y + 2.0) / float2(cScale, cScale * 0.85);

                half3 aR = SAMPLE_TEXTURE2D(_CliffMap,   sampler_GrassMap, uvRX).rgb * bfSide.x
                         + SAMPLE_TEXTURE2D(_BoulderMap, sampler_GrassMap, uvRY).rgb * bfSide.y
                         + SAMPLE_TEXTURE2D(_CliffMap,   sampler_GrassMap, uvRZ).rgb * bfSide.z;

                float3 nR_ws = SampleTerraceCliffNormalWS(wp, wn, bfSide, uvRX, uvRY, uvRZ);

                float4 sp = float4(saturate(i.splat.xy), clamp(i.splat.z, -1.0, 1.0), saturate(i.splat.w));
                float slopeMax = max(_CliffSlopeMin + 0.04, _CliffSlopeMax);
                float cliffSlope = smoothstep(_CliffSlopeMin, slopeMax, 1.0 - max(wn.y, 0.0));
                float wR_raw = max(sp.w, cliffSlope);

                // Luminance-driven rock height: bright stone ridges protrude, dark crevices invite low-opacity grass permeation
                float rockLuma = dot(aR, half3(0.30h, 0.55h, 0.15h));
                float rockRidge = saturate((rockLuma - 0.10) * 2.6);
                if (_SlopeSoilBlend > 0.01 && wR_raw > 0.01)
                {
                    float crevice = (1.0 - rockRidge) * saturate(1.0 - cliffSlope * 0.55);
                    float mossPermeate = crevice * (0.28 + nMacro * 0.34) * _SlopeSoilBlend * 0.65;
                    aR = lerp(aR, aG * half3(0.88h, 0.94h, 0.82h), (half)mossPermeate);
                }
                float groundScale = max(0.0, 1.0 - wR_raw);
                float wC_raw = sp.x * groundScale;
                float wD_raw = sp.y * groundScale;
                float wS_raw = max(0.0, sp.z) * groundScale;
                float wT_raw = max(0.0, -sp.z) * groundScale;
                float sum5 = wC_raw + wD_raw + wS_raw + wT_raw;
                if (sum5 > groundScale && sum5 > 1e-4)
                {
                    float k = groundScale / sum5;
                    wC_raw *= k; wD_raw *= k; wS_raw *= k; wT_raw *= k;
                }
                float wG_raw = max(0.0, 1.0 - wC_raw - wD_raw - wS_raw - wT_raw - wR_raw);

                // Irregular grass/dirt creeping along stone joints & ragged edge tongues when _CobbleMacro > 0
                if (_CobbleMacro > 0.01)
                {
                    float edgeBand = saturate(1.0 - smoothstep(0.18, 0.999, wC_raw)) * step(0.01, wC_raw);
                    float nTongue = nMacro * 0.58 + nMid * 0.42 + (nFine - 0.5) * 0.24;
                    float creviceInvade = edgeBand * smoothstep(0.25, 0.72, nTongue + (float)mortarMask * 0.40);
                    float crownPush = edgeBand * smoothstep(0.52, 0.86, (float)stoneCrown + (1.0 - nMacro) * 0.28);
                    float shiftToGrass = (creviceInvade * 0.72 - crownPush * 0.28) * wC_raw * _CobbleMacro;
                    float shiftToDirt  = edgeBand * smoothstep(0.36, 0.78, nTone * 0.6 + nMid * 0.4) * 0.34 * wC_raw * _CobbleMacro;
                    float takeC = clamp(shiftToGrass + shiftToDirt, -0.30 * wG_raw, 0.94 * wC_raw);
                    wC_raw = max(0.0, wC_raw - takeC);
                    wG_raw = max(0.0, wG_raw + max(0.0, takeC) * 0.70 + min(0.0, takeC));
                    wD_raw = max(0.0, wD_raw + max(0.0, takeC) * 0.30);
                }

                // Trade only dirt and grass coverage. Keep the road crown,
                // stairs, cobbles and steep terrain outside the erosion band.
                float worn = clamp(erosion * verge, -wD_raw, wG_raw);
                wD_raw += worn;
                wG_raw -= worn;

                half hG_base = dot(aG, half3(0.30h, 0.55h, 0.15h));
                half hG = lerp(hG_base, hG_base + (half)(nMid * 0.18 + nFine * 0.09), (half)_CobbleMacro);
                half hC_base = dot(aC, half3(0.30h, 0.55h, 0.15h)) + 0.14h;
                half hC = lerp(hC_base, dot(aC, half3(0.30h, 0.55h, 0.15h)) + stoneCrown * 0.13h + (half)(nMid - 0.5) * 0.11h, (half)_CobbleMacro);
                half hD = dot(aD_road, half3(0.30h, 0.55h, 0.15h)) + 0.04h;
                half hS = dot(aS, half3(0.30h, 0.55h, 0.15h)) + 0.04h;
                half hT = dot(aT, half3(0.30h, 0.55h, 0.15h)) + 0.16h;
                half hR = (half)rockRidge * 0.62h + dot(aR, half3(0.30h, 0.55h, 0.15h)) * 0.55h + 0.24h;

                float fG, fC, fD, fS, fT, fR;
                if (useRoadSpline > 0.5)
                {
                    // Gamma-corrected perceptual micro-heights [0..1] so dark grass/soil/brick texels interlock cleanly
                    float dLumaP = sqrt(max(0.0, dot(aD_road, half3(0.30h, 0.55h, 0.15h))));
                    float cLumaP = sqrt(max(0.0, dot(aC, half3(0.30h, 0.55h, 0.15h))));
                    float microD = saturate((dLumaP - 0.16) / 0.20);
                    float microC = saturate((cLumaP - 0.08) / 0.18);

                    float clumpN = smoothstep(0.24, 0.76, Fbm2(wp.xz * 0.55 + warp * 0.95));
                    clumpN = lerp(clumpN, i.meadow.x, 0.62 * i.meadow.y);
                    float fineClump = smoothstep(0.25, 0.75, Fbm2(wp.xz * 1.90 + float2(17.3, 9.1)));

                    float actG = step(0.005, wG_raw);
                    float actC = step(0.005, wC_raw);
                    float actD = step(0.005, wD_raw);
                    float actS = step(0.005, wS_raw);
                    float actT = step(0.005, wT_raw);

                    float H_G = wG_raw + (grassHeight * 0.28 + clumpN * 0.52 + fineClump * 0.16) * actG;
                    float H_D = wD_raw + (microD * 0.28 + (1.0 - clumpN) * 0.50 + (1.0 - fineClump) * 0.14) * actD;
                    float H_C = wC_raw + (microC * 0.44 + (1.0 - clumpN) * 0.18 + 0.06) * actC;
                    float H_S = wS_raw + (0.22 + clumpN * 0.20) * actS;
                    float H_T = wT_raw + (microC * 0.40 + 0.06) * actT;

                    float maxH = max(H_G, max(H_C, max(H_D, max(H_S, H_T))));
                    float hbDepth = lerp(.30, .16, verge);
                    float bG = max(0.0, H_G - (maxH - hbDepth)) * actG;
                    float bC = max(0.0, H_C - (maxH - hbDepth)) * actC;
                    float bD = max(0.0, H_D - (maxH - hbDepth)) * actD;
                    float bS = max(0.0, H_S - (maxH - hbDepth)) * actS;
                    float bT = max(0.0, H_T - (maxH - hbDepth)) * actT;

                    float invGnd = 1.0 / max(bG + bC + bD + bS + bT, 1e-4);
                    fR = saturate(smoothstep(0.05, 0.95, wR_raw + (hR - 0.55) * 0.25 * step(0.02, wR_raw)));
                    float keepGnd = 1.0 - fR;
                    fG = bG * invGnd * keepGnd;
                    fC = bC * invGnd * keepGnd;
                    fD = bD * invGnd * keepGnd;
                    fS = bS * invGnd * keepGnd;
                    fT = bT * invGnd * keepGnd;
                }
                else
                {
                    // Legacy path for Valley.unity (zero behavior change)
                    float sharpPow = lerp(lerp(1.65, 1.85, _CobbleMacro), 2.85, step(0.5, _StandardRoadTex));
                    float aW_G = pow(max(0.0, wG_raw * (0.52 + hG * 0.92)), sharpPow);
                    float aW_C = pow(max(0.0, wC_raw * (0.50 + hC * 1.00)), sharpPow);
                    float aW_D = pow(max(0.0, wD_raw * (0.52 + hD * 0.92)), sharpPow);
                    float aW_S = pow(max(0.0, wS_raw * (0.52 + hS * 0.92)), sharpPow);
                    float aW_T = pow(max(0.0, wT_raw * (0.50 + hT * 1.00)), sharpPow);
                    float aW_R = pow(max(0.0, wR_raw * (0.52 + hR * 0.92)), sharpPow);

                    float invSum = 1.0 / max(aW_G + aW_C + aW_D + aW_S + aW_T + aW_R, 1e-4);
                    fG = aW_G * invSum;
                    fC = aW_C * invSum;
                    fD = aW_D * invSum;
                    fS = aW_S * invSum;
                    fT = aW_T * invSum;
                    fR = aW_R * invSum;
                }

                // Harmonize dirt, grass, and brick patio palette toward OT2 deep earthy brown + dark woodland green (gated on useRoadSpline)
                half aDLuma = dot(aD_road, half3(0.30h, 0.55h, 0.15h));
                half3 aD_muted = lerp((half3)aDLuma, aD_road, 0.58h) * half3(0.66h, 0.60h, 0.54h);
                half3 aD_std = lerp(aD_road, lerp(aD_road * half3(0.82h, 0.82h, 0.90h), aD_muted, (half)useRoadSpline), (half)step(0.5, _StandardRoadTex));
                half3 aD_eff = lerp(aD_std, aD_road * half3(0.76h, 0.72h, 0.65h), (half)(_CobbleMacro * 0.85));

                half aGLuma = dot(aG, half3(0.30h, 0.55h, 0.15h));
                half3 aG_ot2 = lerp((half3)aGLuma, aG, 0.58h) * half3(0.56h, 0.66h, 0.54h);
                half3 aG_eff = lerp(aG, aG_ot2, (half)useRoadSpline);
                half3 aC_eff = lerp(aC, aC * half3(0.86h, 0.83h, 0.76h), (half)useRoadSpline);

                half3 meadowTint = lerp(half3(1.13h, 0.93h, 0.79h), half3(0.76h, 0.95h, 0.84h), (half)i.meadow.x);
                aG_eff *= lerp(1.0h, meadowTint, (half)i.meadow.y);
                half3 aG_blend = aG_eff;
                half3 aD_blend = aD_eff;
                half3 aC_blend = aC_eff;
                if (useRoadSpline > 0.5)
                {
                    float softBorder = saturate(4.0 * fG * fD) * (1.0 - i.meadow.y);
                    aG_blend = lerp(aG_eff, aD_eff * half3(.92h, .98h, .94h), (half)(softBorder * .34));
                    aD_blend = lerp(aD_eff, aG_eff * half3(1.0h, .98h, .95h), (half)(softBorder * .28));
                    // Let the two materials keep their own highlights and normals.
                    // Darken exposed damp earth around individual grass clumps.
                    float exposed = verge * smoothstep(.16, .73, nTone + erosion);
                    aD_blend *= lerp(1.0h, half3(.69h, .72h, .68h), (half)exposed);
                    float patioRimDust = saturate(1.0 - smoothstep(0.15, 0.82, wC_raw)) * 0.42;
                    aC_blend = lerp(aC_eff, aD_eff * half3(0.95h, 0.95h, 0.92h), (half)patioRimDust);
                }

                half3 albedo = aG_blend * fG + aC_blend * fC + aD_blend * fD + aS * fS + aT * fT + aR * fR;
                float3 topSum = nG_ts * fG + nC_ts * fC + nD_ts * fD + nS_ts * fS + nT_ts * fT;

                if (_CobbleMacro > 0.01)
                {
                    float2 uvP = (wp.xz + 315.0) / 1.85;
                    half3 aP_raw = SAMPLE_TEXTURE2D(_GravelMap, sampler_GrassMap, uvP).rgb;
                    // Calibrate OT2 raw gravel to muted earthy grey-taupe (matching stone mortar & turf shadow, never bleached sand)
                    half3 aP = aP_raw * half3(1.18h, 1.06h, 0.96h) + half3(0.005h, 0.004h, 0.004h);
                    float3 nP_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_GravelBump, sampler_GrassBump, uvP), 0.34 * _BumpStrength);
                    nP_ts.y = -nP_ts.y; // Raw EnvLndTX_Cty_Grd_Gravel_Light_no has G inverted
                    float pebbleMask = smoothstep(0.025, 0.056, dot(aP, half3(0.30h, 0.55h, 0.15h)));

                    // Focused permeable pebble/soil fringe right across stone-to-grass border (no wide bottom-meadow spillover)
                    float borderBell = smoothstep(0.04, 0.42, wC_raw) * smoothstep(0.99, 0.34, wC_raw);
                    float outerSpill = smoothstep(0.06, 0.24, sp.x) * (1.0 - smoothstep(0.24, 0.62, wC_raw));
                    float gravelCover = saturate(borderBell * (0.58 + nMacro * 0.42) + outerSpill * (0.35 + nMid * 0.35) + wD_raw * 0.30);
                    float pebbleBlend = saturate(gravelCover * (0.30 + pebbleMask * 0.65)) * (1.0 - fR);
                    albedo = lerp(albedo, aP, (half)(pebbleBlend * _CobbleMacro * lerp(0.68, 0.35, step(0.5, _StandardRoadTex))));
                    topSum = lerp(topSum, nP_ts, pebbleBlend * _CobbleMacro * lerp(0.55, 0.14, step(0.5, _StandardRoadTex)));
                }

                float3 topWN = BlendPlanarSlopeNormalWS(wn, topSum);
                float3 N = normalize(topWN * (1.0 - fR) + nR_ws * fR);

                InputData inputData = (InputData)0;
                inputData.positionWS = wp;
                inputData.normalWS = N;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(wp);
                inputData.shadowCoord = TransformWorldToShadowCoord(wp);
                inputData.fogCoord = i.fogFactor;
                inputData.bakedGI = EchoSampleAmbientGI(wp, N, i.positionCS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = 0.0h;
                float roadMask = saturate(fC + fT);
                float stoneSmooth = _RoadSmoothness * roadMask * lerp(1.0, 0.32 + (float)stoneCrown * 1.05, _CobbleMacro);
                float rockSmooth = fR * lerp(0.28, 0.56, saturate(1.0 - N.y * 0.50) * (0.40 + 0.60 * saturate(nFine)));
                float dirtSmooth = useRoadSpline * fD * lerp(0.05, 0.18, dampMask);
                float grassSmooth = useRoadSpline * fG * 0.12;
                surfaceData.smoothness = (half)saturate(max(max(stoneSmooth, rockSmooth), max(dirtSmooth, grassSmooth)));
                float turfAO = lerp(1.0, 0.78 + 0.22 * saturate(nMid * 0.6 + nFine * 0.4), useRoadSpline * (fG + fD) * 0.75);
                surfaceData.occlusion = (half)(turfAO * (1.0 - saturate((float)mortarMask * 0.38 * roadMask * _CobbleMacro)));
                surfaceData.alpha = 1.0h;

                half4 col = EchoFragmentPBR(inputData, surfaceData, i.positionCS.xy);
                col.rgb += albedo * _EchoBounce.rgb * (half)(useRoadSpline * saturate(1.0 - max(N.y, 0.0)) * 0.55);
                col.rgb = MixFog(col.rgb, i.fogFactor);
                return half4(col.rgb, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;
            struct V { float4 pos : SV_POSITION; };
            V vertShadow(Attributes a)
            {
                V v;
                float3 w = TransformObjectToWorld(a.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(a.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 ld = normalize(_LightPosition - w);
                #else
                    float3 ld = _LightDirection;
                #endif
                float4 p = TransformWorldToHClip(ApplyShadowBias(w, n, ld));
                #if UNITY_REVERSED_Z
                    p.z = min(p.z, UNITY_NEAR_CLIP_VALUE * p.w);
                #else
                    p.z = max(p.z, UNITY_NEAR_CLIP_VALUE * p.w);
                #endif
                v.pos = p;
                return v;
            }
            half4 fragShadow(V v) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            struct V { float4 pos : SV_POSITION; };
            V vertDepth(Attributes a) { V v; v.pos = TransformWorldToHClip(TransformObjectToWorld(a.positionOS.xyz)); return v; }
            half4 fragDepth(V v) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vertDN
            #pragma fragment fragDN
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            struct V
            {
                float4 pos   : SV_POSITION;
                float3 wp    : TEXCOORD0;
                float3 nrm   : TEXCOORD1;
                float4 splat : TEXCOORD2;
            };
            V vertDN(Attributes a)
            {
                V v;
                float3 wpos = TransformObjectToWorld(a.positionOS.xyz);
                v.wp    = wpos;
                v.pos   = TransformWorldToHClip(wpos);
                v.nrm   = TransformObjectToWorldNormal(a.normalOS);
                v.splat = float4(a.uv1.x, a.uv1.y, a.uv2.x, a.uv2.y);
                return v;
            }
            void fragDN(V v, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                float3 wp = v.wp;
                float3 wn = normalize(v.nrm);

                float4 sp = float4(saturate(v.splat.xy), clamp(v.splat.z, -1.0, 1.0), saturate(v.splat.w));
                float cliffSlope = smoothstep(0.24, 0.56, 1.0 - max(wn.y, 0.0));
                float wR = max(sp.w, cliffSlope);
                float groundScale = max(0.0, 1.0 - wR);
                float wC = sp.x * groundScale;
                float wD = sp.y * groundScale;
                float wS = max(0.0, sp.z) * groundScale;
                float wT = max(0.0, -sp.z) * groundScale;
                float sum5 = wC + wD + wS + wT;
                if (sum5 > groundScale && sum5 > 1e-4)
                {
                    float k = groundScale / sum5;
                    wC *= k; wD *= k; wS *= k; wT *= k;
                }
                float wG = max(0.0, 1.0 - wC - wD - wS - wT - wR);

                float2 uvG = (wp.xz + 315.0) / max(_GrassScale, 0.5);
                float2 uvC = (wp.xz + 315.0) / max(_CobbleScale, 0.5);
                float2 uvD = (wp.xz + 315.0) / max(_DirtScale, 0.5);
                float2 uvS = (wp.xz + 315.0) / 6.5;
                float2 uvT = (wp.xz + 315.0) / 5.4;

                float3 nG_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassBump,  sampler_GrassBump, uvG), lerp(0.85, 0.44, step(0.5, _StandardRoadTex)) * _BumpStrength);
                float3 nC_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_CobbleBump, sampler_GrassBump, uvC), 0.62 * _BumpStrength);
                float3 nD_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtBump,   sampler_GrassBump, uvD), 0.88 * _BumpStrength);
                float3 nS_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_SoilBump,   sampler_GrassBump, uvS), 0.90 * _BumpStrength);
                float3 nT_ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_TempleBump, sampler_GrassBump, uvT), 0.90 * _BumpStrength);

                float3 topSum = nG_ts * wG + nC_ts * wC + nD_ts * wD + nS_ts * wS + nT_ts * wT;
                float3 topWN = BlendPlanarSlopeNormalWS(wn, topSum);

                float3 bf = pow(abs(wn), 3.0);
                bf /= max(bf.x + bf.y + bf.z, 1e-4);
                float2 uvRX = float2(wp.z + 315.0, wp.y + 2.0) / float2(12.0, 9.0);
                float2 uvRY = (wp.xz + 315.0) / 12.0;
                float2 uvRZ = float2(wp.x + 315.0, wp.y + 2.0) / float2(12.0, 9.0);
                float3 nR_ws = SampleTerraceCliffNormalWS(wp, wn, bf, uvRX, uvRY, uvRZ);

                float3 n = normalize(topWN * (1.0 - wR) + nR_ws * wR);
                #if defined(_GBUFFER_NORMALS_OCT)
                    outNormalWS = half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
                #else
                    outNormalWS = half4(NormalizeNormalPerPixel(n), 0.0);
                #endif
                #ifdef _WRITE_RENDERING_LAYERS
                    outRenderingLayers = EncodeMeshRenderingLayer();
                #endif
            }
            ENDHLSL
        }
    }
}
