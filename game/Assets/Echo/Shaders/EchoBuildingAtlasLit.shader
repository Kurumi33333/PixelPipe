Shader "Echo/BuildingAtlasLit"
{
    Properties
    {
        [NoScaleOffset] baseColorTexture ("Base color", 2D) = "white" {}
        [NoScaleOffset] normalTexture ("RGB normal", 2D) = "bump" {}
        [NoScaleOffset] metallicRoughnessTexture ("Roughness G, metal B", 2D) = "white" {}
        [ToggleUI] _EncodedData ("Data maps imported as sRGB", Float) = 1
        _EaveHeight ("Eave height in mesh space", Float) = .335
        _WallTint ("Facade", Color) = (.39,.38,.37,1)
        _RoofTint ("Roof", Color) = (.64,.57,.48,1)
        _Smoothness ("Dry surface smoothness", Range(0,1)) = .14
        _BumpScale ("Relief", Range(0,2)) = 1.12
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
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
            #include "EchoLightingCommon.hlsl"

            TEXTURE2D(baseColorTexture); SAMPLER(samplerbaseColorTexture);
            TEXTURE2D(normalTexture); SAMPLER(samplernormalTexture);
            TEXTURE2D(metallicRoughnessTexture); SAMPLER(samplermetallicRoughnessTexture);
            CBUFFER_START(UnityPerMaterial)
                half4 _WallTint, _RoofTint;
                float _EaveHeight;
                half _Smoothness, _BumpScale, _EncodedData;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tangent : TEXCOORD2;
                float2 uv : TEXCOORD3;
                float2 heightFog : TEXCOORD4;
            };
            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normalOS);
                o.tangent = half4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w * GetOddNegativeScale());
                o.uv = v.uv;
                o.heightFog = float2(v.positionOS.y / max(_EaveHeight, .001), ComputeFogFactor(pos.positionCS.z));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 base = SAMPLE_TEXTURE2D(baseColorTexture, samplerbaseColorTexture, i.uv).rgb;
                half3 n = SAMPLE_TEXTURE2D(normalTexture, samplernormalTexture, i.uv).xyz;
                half3 mr = SAMPLE_TEXTURE2D(metallicRoughnessTexture, samplermetallicRoughnessTexture, i.uv).rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                // The embedded GLB data maps share the color atlas import format.
                n = lerp(n, LinearToSRGB(n), _EncodedData);
                mr = lerp(mr, LinearToSRGB(mr), _EncodedData);
                #endif
                half3 face = normalize(i.normal);
                half3 T = SafeNormalize(i.tangent.xyz - face * dot(face, i.tangent.xyz));
                half3 B = cross(face, T) * i.tangent.w;
                n = n * 2 - 1;
                half3 normal = SafeNormalize(face * max(.25h,n.z) + (T*n.x+B*n.y)*_BumpScale);

                half h = i.heightFog.x;
                half roof = smoothstep(.86h, 1.14h, h) * smoothstep(.12h,.62h,face.y);
                half eave = smoothstep(.50h, .99h, h) * (1 - smoothstep(1.0h, 1.19h, h));
                half shelter = max(eave, saturate(-face.y)) * (1 - roof);
                half foot = 1 - smoothstep(.0h,.24h,h);
                half visibility = 1 - max(.66h*shelter, .43h*foot);
                half3 paint = base * lerp(_WallTint.rgb, _RoofTint.rgb, roof);
                // Let the roof catch direct light while preserving the dark seams
                // of overlapping thatch, timber grain and recessed openings.
                half value = dot(base, half3(.30h, .59h, .11h));
                half dryEdge = smoothstep(.10h, .55h, value);
                half slope = smoothstep(.20h, .87h, normal.y);
                half grain = lerp(.55h, 1.10h, dryEdge);
                paint *= grain * lerp(.30h, 1.0h, visibility);
                paint *= lerp(1.0h, .48h + .66h * slope, roof);
                half gloss = saturate(_Smoothness * (1.65h - mr.g) * lerp(1.0h,.55h,roof));
                return EchoEvaluateStandardPBR(i.positionWS, normal, i.positionCS, i.heightFog.y,
                    paint, saturate(mr.b), gloss, visibility);
            }
            ENDHLSL
        }
        UsePass "Echo/RockTriplanarLit/ShadowCaster"
        UsePass "Echo/RockTriplanarLit/DepthOnly"
        UsePass "Echo/RockTriplanarLit/DepthNormals"
    }
}
