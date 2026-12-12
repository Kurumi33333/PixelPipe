Shader "Echo/Vfx/Erosion"
{
    Properties
    {
        _NoiseTex ("Noise RGBA (R:FBM G:Voronoi B:Streak A:Mask)", 2D) = "white" {}
        _ShapeTex ("Shape Mask (Used when MaskMode = 3)", 2D) = "white" {}
        [HDR] _CoreColor ("Core Color (Hot)", Color) = (1.85, 1.45, 0.45, 1)
        [HDR] _MidColor ("Mid Color (Body)", Color) = (1.10, 0.30, 0.02, 1)
        _RimColor ("Rim Color (Contrast Edge)", Color) = (0.14, 0.02, 0.01, 1)
        _Scroll ("Scroll XY DistortSpeed ZW", Vector) = (0.0, -1.1, 0.45, -0.65)
        _NoiseScale ("NoiseTiling XY DistortStr Z EdgeSoft W", Vector) = (1.35, 1.35, 0.20, 0.11)
        _RampStops ("RimEnd X CoreStart Y AlphaBoost Z RimWidth W", Vector) = (0.34, 0.68, 1.35, 0.24)
        _MaskMode ("MaskMode (0:Radial 1:Ribbon 2:Crystal3D 3:ShapeTex 4:Cylinder)", Float) = 0
        _Progress ("Progress", Range(0, 1)) = 0
        _Speed ("Speed", Float) = 1
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Name "EchoVfxErosionForward"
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
                    // Mode 4: Seamless 360-deg Cylinder / Pillar / Funnel (no uv.x seam or cutoff)
                    float vert = pow(saturate(sin(uv.y * 3.14159265)), 0.72);
                    float streak = n.b * 0.62 + n.r * 0.38;
                    density = saturate(vert * (0.42 + 0.85 * streak));
                }
                else if (_MaskMode > 2.5)
                {
                    // Mode 3: Explicit Shape Mask via alpha (rings, stars, arcane runes)
                    half shape = SAMPLE_TEXTURE2D(_ShapeTex, sampler_ShapeTex, uv + warp * 0.45).a;
                    float noiseMod = lerp(0.86, 1.14, n.r * 0.6 + n.g * 0.4);
                    density = saturate(shape * noiseMod);
                }
                else if (_MaskMode > 1.5)
                {
                    // Mode 2: 3D Crystal / Shard with Fresnel rim and cellular shimmer
                    float3 viewDir = normalize(GetWorldSpaceViewDir(IN.worldPos));
                    float3 wn = normalize(IN.worldNrm);
                    float ndotv = abs(dot(wn, viewDir));
                    float fresnel = pow(saturate(1.0 - ndotv), 1.35);
                    float facet = saturate(dot(wn, normalize(float3(0.45, 0.82, -0.35))) * 0.5 + 0.5);
                    density = saturate(0.52 + facet * 0.34 + fresnel * 0.42 + (n.g - 0.4) * 0.25);
                }
                else if (_MaskMode > 0.5)
                {
                    // Mode 1: Continuous Ribbon / Trail / Cylinder
                    float across = saturate(sin(uv.y * 3.14159265));
                    float along = 1.0 - smoothstep(0.65, 1.0, uv.x);
                    float streak = n.b * 0.6 + n.r * 0.4;
                    density = saturate(across * (0.65 + 0.65 * streak) * lerp(0.45, 1.0, along));
                }
                else
                {
                    // Mode 0: Domain-warped organic flame tongues & ragged spray silhouettes
                    float2 centered = (uv - 0.5) * 2.0;
                    float2 warpedCentered = centered + (warpSample - 0.5) * (1.25 * _NoiseScale.z / max(0.05, 0.22));
                    float dist = length(warpedCentered);
                    float baseMask = saturate(1.0 - dist);
                    float turb = n.r * 0.55 + n.g * 0.45;
                    density = saturate(baseMask * (0.35 + 1.38 * turb));
                }

                half lifeAlpha = saturate(IN.color.a);
                float erode = (_MaskMode > 1.5 && _MaskMode < 2.5)
                    ? (1.0 - lifeAlpha) * 0.55
                    : (1.0 - lifeAlpha) * 0.88;
                float edgeSoft = max(0.025, _NoiseScale.w);
                half alpha = (half)smoothstep(erode, erode + edgeSoft, density);
                if (_MaskMode > 1.5 && _MaskMode < 2.5)
                {
                    alpha = saturate(alpha * smoothstep(0.0h, 0.18h, lifeAlpha));
                }
                else
                {
                    alpha *= (half)smoothstep(0.0h, 0.14h, lifeAlpha);
                }
                clip(alpha - 0.01h);

                float heat = saturate((density - erode) / max(0.06, 1.0 - erode));
                half rimT = (half)smoothstep(0.0, max(0.05, _RampStops.x), heat);
                half coreT = (half)smoothstep(min(0.95, _RampStops.y), 1.0, heat);

                half3 col = lerp(_RimColor.rgb, _MidColor.rgb, rimT);
                col = lerp(col, _CoreColor.rgb, coreT);
                col *= IN.color.rgb;

                half outAlpha = saturate(alpha * (half)_RampStops.z);
                return half4(col, outAlpha);
            }
            ENDHLSL
        }
    }
}
