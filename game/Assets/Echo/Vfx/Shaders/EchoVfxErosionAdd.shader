Shader "Echo/Vfx/ErosionAdd"
{
    Properties
    {
        _NoiseTex ("Noise RGBA (R:FBM G:Voronoi B:Streak A:Mask)", 2D) = "white" {}
        _ShapeTex ("Shape Mask (Used when MaskMode = 3)", 2D) = "white" {}
        [HDR] _CoreColor ("Core Color (Hot)", Color) = (2.2, 1.9, 1.1, 1)
        [HDR] _MidColor ("Mid Color (Body)", Color) = (1.25, 0.48, 0.05, 1)
        _RimColor ("Rim Color (Outer Glow)", Color) = (0.45, 0.08, 0.01, 1)
        _Scroll ("Scroll XY DistortSpeed ZW", Vector) = (0.0, -1.2, 0.5, -0.8)
        _NoiseScale ("NoiseTiling XY DistortStr Z EdgeSoft W", Vector) = (1.35, 1.35, 0.16, 0.14)
        _RampStops ("RimEnd X CoreStart Y AlphaBoost Z RimWidth W", Vector) = (0.30, 0.62, 1.25, 0.25)
        _MaskMode ("MaskMode (0:Radial 1:Ribbon 2:Crystal3D 3:ShapeTex 4:Cylinder)", Float) = 0
        _Progress ("Progress", Range(0, 1)) = 0
        _Speed ("Speed", Float) = 1
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+15"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        Blend SrcAlpha One
        Cull Off
        ZWrite Off

        Pass
        {
            Name "EchoVfxErosionAddForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _NoiseTex_ST;
                float4 _ShapeTex_ST;
                half4 _CoreColor;
                half4 _MidColor;
                half4 _RimColor;
                float4 _Scroll;
                float4 _NoiseScale;
                float4 _RampStops;
                float _MaskMode;
                float _Progress;
                float _Speed;
            CBUFFER_END

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            TEXTURE2D(_ShapeTex); SAMPLER(sampler_ShapeTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                float3 worldPos   : TEXCOORD1;
                float3 worldNrm   : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.worldPos = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.worldNrm = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(OUT.worldPos);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y * max(0.1, _Speed);
                float2 uv = IN.uv;
                float2 noiseUV = uv * _NoiseScale.xy;
                float2 warpSample = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, noiseUV + t * _Scroll.zw).rg;
                float2 warp = (warpSample - 0.5) * _NoiseScale.z;
                float4 n = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, noiseUV + warp + t * _Scroll.xy);

                float density = 0.0;
                if (_MaskMode > 3.5)
                {
                    float vert = pow(saturate(sin(uv.y * 3.14159265)), 0.75);
                    float streak = n.b * 0.65 + n.r * 0.35;
                    density = saturate(vert * (0.38 + 0.88 * streak));
                }
                else if (_MaskMode > 2.5)
                {
                    half shape = SAMPLE_TEXTURE2D(_ShapeTex, sampler_ShapeTex, uv + warp * 0.28).a;
                    float noiseMod = lerp(0.88, 1.15, n.r * 0.6 + n.g * 0.4);
                    density = saturate(shape * noiseMod);
                }
                else if (_MaskMode > 1.5)
                {
                    float3 viewDir = normalize(GetWorldSpaceViewDir(IN.worldPos));
                    float ndotv = abs(dot(normalize(IN.worldNrm), viewDir));
                    float fresnel = pow(saturate(1.0 - ndotv), 1.4);
                    density = saturate(0.45 + fresnel * 0.55 + (n.g - 0.45) * 0.35);
                }
                else if (_MaskMode > 0.5)
                {
                    float across = saturate(sin(uv.y * 3.14159265));
                    float along = 1.0 - smoothstep(0.65, 1.0, uv.x);
                    float streak = n.b * 0.65 + n.r * 0.35;
                    density = saturate(across * (0.65 + 0.65 * streak) * lerp(0.45, 1.0, along));
                }
                else
                {
                    float2 centered = (uv - 0.5) * 2.0;
                    float2 warpedCentered = centered + (warpSample - 0.5) * (1.25 * _NoiseScale.z / max(0.05, 0.22));
                    float dist = length(warpedCentered);
                    float baseMask = saturate(1.0 - dist);
                    float turb = n.r * 0.55 + n.g * 0.45;
                    density = saturate(baseMask * (0.35 + 1.38 * turb));
                }

                half lifeAlpha = saturate(IN.color.a);
                float erode = (1.0 - lifeAlpha) * 0.85;
                float edgeSoft = max(0.025, _NoiseScale.w);
                half alpha = (half)smoothstep(erode, erode + edgeSoft, density) * smoothstep(0.0h, 0.14h, lifeAlpha);
                clip(alpha - 0.005h);

                float heat = saturate((density - erode) / max(0.06, 1.0 - erode));
                half rimT = (half)smoothstep(0.0, max(0.05, _RampStops.x), heat);
                half coreT = (half)smoothstep(min(0.95, _RampStops.y), 1.0, heat);

                half3 col = lerp(_RimColor.rgb, _MidColor.rgb, rimT);
                col = lerp(col, _CoreColor.rgb, coreT);
                col *= IN.color.rgb;

                return half4(col, saturate(alpha * (half)_RampStops.z));
            }
            ENDHLSL
        }
    }
}
