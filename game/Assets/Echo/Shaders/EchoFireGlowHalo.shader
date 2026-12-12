Shader "Echo/FireGlowHalo"
{
    Properties
    {
        [HDR] _CoreColor ("Inner Glow Color (HDR)", Color) = (3.8, 1.85, 0.45, 1.0)
        [HDR] _OuterColor ("Outer Air Scatter Color", Color) = (1.15, 0.34, 0.05, 1.0)
        _CoreFalloff ("Core Inverse-Square Sharpness", Float) = 18.0
        _OuterFalloff ("Outer Air Scatter Falloff", Float) = 3.2
        _SoftDepth ("Soft Depth Fade Distance", Float) = 0.85
        _Intensity ("Overall Glow Intensity", Float) = 1.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+20" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "FireVolumetricGlow"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            half4 _CoreColor;
            half4 _OuterColor;
            float _CoreFalloff;
            float _OuterFalloff;
            float _SoftDepth;
            float _Intensity;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                float eyeDepth : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                // Camera-facing billboard around local origin so the volumetric air-glow wraps 360° smoothly
                float3 centerWS = TransformObjectToWorld(float3(0, 0, 0));
                float3 scaleWS = float3(
                    length(float3(UNITY_MATRIX_M[0].x, UNITY_MATRIX_M[1].x, UNITY_MATRIX_M[2].x)),
                    length(float3(UNITY_MATRIX_M[0].y, UNITY_MATRIX_M[1].y, UNITY_MATRIX_M[2].y)),
                    length(float3(UNITY_MATRIX_M[0].z, UNITY_MATRIX_M[1].z, UNITY_MATRIX_M[2].z))
                );
                float3 rightWS = UNITY_MATRIX_I_V[0].xyz * scaleWS.x;
                float3 upWS = UNITY_MATRIX_I_V[1].xyz * scaleWS.y;
                float3 worldPos = centerWS + rightWS * IN.positionOS.x + upWS * IN.positionOS.y;

                OUT.positionCS = TransformWorldToHClip(worldPos);
                OUT.uv = IN.uv;
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                OUT.eyeDepth = -TransformWorldToView(worldPos).z;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.uv * 2.0 - 1.0;
                // Slightly taller vertical ellipse matching rising fire heat column
                p.y *= 0.88;
                float r2 = dot(p, p);
                if (r2 >= 1.0) return half4(0, 0, 0, 0);

                // Smooth zero-at-boundary window so quad edges are 100% invisible
                float edgeMask = pow(saturate(1.0 - r2), 2.2);

                // AE Deep Glow dual-lobe inverse-square physical falloff:
                // 1) Tight incandescent inner glow (drives URP multi-mip Bloom smoothly)
                // 2) Wide velvety atmospheric air scatter (volumetric light-pocket feel)
                float coreLobe = (1.0 / (1.0 + r2 * _CoreFalloff)) * edgeMask;
                float outerLobe = exp(-r2 * _OuterFalloff) * edgeMask;

                // Soft-particle depth fade so the glow wraps gently around logs/stones without hard intersection lines
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float sceneZ = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float depthDiff = sceneZ - IN.eyeDepth;
                float softFade = saturate((depthDiff + 0.35) / max(0.05, _SoftDepth));

                half3 glow = (_CoreColor.rgb * (half)coreLobe + _OuterColor.rgb * (half)outerLobe) * (half)(_Intensity * softFade);
                return half4(glow, 1.0h);
            }
            ENDHLSL
        }
    }
}
