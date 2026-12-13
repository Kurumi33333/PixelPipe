Shader "Echo/TerraceCliffBlend"
{
    Properties
    {
        [NoScaleOffset] _GroundContact ("Baked Ground Contact", 2D) = "black" {}
        [Header(Top Grass)]
        _GrassMap ("Grass Albedo", 2D) = "white" {}
        _GrassBump ("Grass Normal", 2D) = "bump" {}
        _GrassColor ("Grass Tint", Color) = (0.86, 0.90, 0.80, 1)

        [Header(Cliff Rock)]
        _CliffMap ("Cliff Albedo", 2D) = "white" {}
        _CliffBump ("Cliff Normal", 2D) = "bump" {}
        _CliffColor ("Cliff Tint", Color) = (0.68, 0.72, 0.76, 1)

        [Header(Blend and Lighting)]
        _BumpScale ("Normal Scale", Range(0, 2)) = 0.75
        _BlendSharpness ("Height Blend Sharpness", Range(0.05, 0.5)) = 0.18
        _Smoothness ("Smoothness", Range(0, 1)) = 0.18
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 200

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #define ECHO_GROUND_RECEIVER
            #include "Assets/Echo/Shaders/EchoLightingCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0; // Cliff rock UV (zero-shear)
                float2 uv1        : TEXCOORD1; // Top grass UV (world XZ)
                float4 color      : COLOR;     // r = grass blend, g = geometric recess, b = turf
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uvCliff    : TEXCOORD2;
                float2 uvGrass    : TEXCOORD3;
                float3 surfaceMask : TEXCOORD4;
                float  fogCoord   : TEXCOORD5;
            };

            TEXTURE2D(_GrassMap);  SAMPLER(sampler_GrassMap);
            TEXTURE2D(_GrassBump); SAMPLER(sampler_GrassBump);
            TEXTURE2D(_CliffMap);  SAMPLER(sampler_CliffMap);
            TEXTURE2D(_CliffBump); SAMPLER(sampler_CliffBump);

            CBUFFER_START(UnityPerMaterial)
                float4 _GrassMap_ST;
                float4 _CliffMap_ST;
                half4 _GrassColor;
                half4 _CliffColor;
                half _BumpScale;
                half _BlendSharpness;
                half _Smoothness;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = NormalizeNormalPerVertex(normInputs.normalWS);
                OUT.uvCliff = TRANSFORM_TEX(IN.uv0, _CliffMap);
                OUT.uvGrass = TRANSFORM_TEX(IN.uv1, _GrassMap);
                OUT.surfaceMask = IN.color.rgb;
                OUT.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 grassCol = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, IN.uvGrass) * _GrassColor;
                half4 cliffCol = SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, IN.uvCliff) * _CliffColor;

                half3 grassN = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassBump, sampler_GrassBump, IN.uvGrass), _BumpScale);
                half3 cliffN = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffBump, sampler_CliffBump, IN.uvCliff), _BumpScale);

                // Height-modulated organic blend so grass hugs crevices and rock pokes through ridges
                half rockLuma = dot(cliffCol.rgb, half3(0.3, 0.59, 0.11));
                half ridgeContrast = lerp(0.85h, 1.14h, saturate((rockLuma - 0.16h) * 2.4h));
                half footShade = lerp(0.84h, 1.06h, saturate((IN.positionWS.y + 0.30h) * 0.45h));
                cliffCol.rgb *= ridgeContrast * footShade;
                half w = saturate((IN.surfaceMask.r - 0.5h) / max(0.05h, _BlendSharpness) + 0.5h + (0.5h - rockLuma) * 0.48h);

                // Break up the lower edge using the existing grass texture and
                // rock relief. Keep the dark underside and sparse gaps exposed.
                half blade = saturate(grassCol.g * 6.0h + grassN.x * .55h);
                float2 cell = floor(IN.positionWS.xz * 14.0);
                half strand = frac(52.982 * frac(dot(cell, float2(.06711, .00584))));
                half edge = IN.surfaceMask.b + .37h * (blade - .5h) - .16h * cliffN.y
                    + .42h * (strand - .5h);
                half turf = smoothstep(.39h, .59h, edge) * smoothstep(-.48h, -.08h, IN.normalWS.y)
                    * saturate(IN.surfaceMask.b * 4.0h);
                w = max(w, turf);
                half fringe = turf * (1.0h - saturate(IN.normalWS.y));
                grassCol.rgb *= lerp(1.0h, .85h + .43h * blade, fringe);
                half3 albedo = lerp(cliffCol.rgb, grassCol.rgb, w);
                half3 nTS = normalize(lerp(cliffN, grassN, w));

                // Construct world normal perturbation from surface normal
                // Fine blades lean up even when rooted on the vertical lip.
                half3 nWS = normalize(lerp(IN.normalWS, half3(0, 1, 0), .57h * fringe));
                half3 upRef = abs(nWS.y) > 0.99h ? half3(0, 0, 1) : half3(0, 1, 0);
                half3 tangent = normalize(cross(upRef, nWS));
                half3 bitangent = cross(nWS, tangent);
                half3 finalNormal = normalize(tangent * nTS.x + bitangent * nTS.y + nWS * nTS.z);

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = finalNormal;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = IN.fogCoord;
                inputData.bakedGI = EchoSampleAmbientGI(IN.positionWS, finalNormal, IN.positionCS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.alpha = 1.0h;
                surfaceData.metallic = 0.0h;
                half rockSpecVar = saturate(rockLuma * 1.4h + 0.35h);
                surfaceData.smoothness = lerp(saturate(_Smoothness * lerp(0.68h, 1.32h, rockSpecVar)), 0.10h, w);
                // Let the shared lighting path combine rock cavities with SSAO
                // and prop contact by minimum visibility, before applying fog.
                half recess = smoothstep(.03h, .72h, IN.surfaceMask.g) * (1.0h - w);
                surfaceData.occlusion = 1.0h - .82h * recess;

                half4 col = EchoFragmentPBR(inputData, surfaceData, IN.positionCS.xy);
                col.rgb = MixFog(col.rgb, IN.fogCoord);
                return col;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }
        // Static opaque geometry shares the rock depth and normal passes.
        UsePass "Echo/RockTriplanarLit/DepthOnly"
        UsePass "Echo/RockTriplanarLit/DepthNormals"
    }
    Fallback "Universal Render Pipeline/Lit"
}
