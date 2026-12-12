Shader "Echo/Vfx/SlashArc"
{
    Properties
    {
        _NoiseTex ("Noise RGBA (R:FBM G:Voronoi B:Streak A:Mask)", 2D) = "white" {}
        [HDR] _CoreColor ("Core Edge Color (Razor Tip)", Color) = (2.1, 1.9, 1.2, 1)
        [HDR] _MidColor ("Mid Body Color", Color) = (1.25, 0.62, 0.04, 1)
        _RimColor ("Contrast Rim Color", Color) = (0.28, 0.05, 0.01, 1)
        _Scroll ("Scroll XY DistortSpeed ZW", Vector) = (-2.6, 0.0, -1.2, 0.4)
        _NoiseScale ("NoiseTiling XY DistortStr Z EdgeSoft W", Vector) = (2.8, 1.6, 0.12, 0.10)
        _ArcParams ("TailLag X HeadSpeed Y StaticMode Z AlphaMult W", Vector) = (0.18, 1.38, 0.0, 1.35)
        _Progress ("Progress", Range(0, 1)) = 0.38
        _Speed ("Speed", Float) = 1
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+10"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Name "EchoVfxSlashArcForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _NoiseTex_ST;
                half4 _CoreColor;
                half4 _MidColor;
                half4 _RimColor;
                float4 _Scroll;
                float4 _NoiseScale;
                float4 _ArcParams;
                float _Progress;
                float _Speed;
            CBUFFER_END

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y * max(0.1, _Speed);
                float2 uv = IN.uv; // uv.x = along arc [0..1], uv.y = inner..outer [0..1]

                float2 warpSample = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv * _NoiseScale.xy + t * _Scroll.zw).rg;
                float2 warp = (warpSample - 0.5) * _NoiseScale.z;
                float4 n = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv * _NoiseScale.xy + warp + t * _Scroll.xy);
                float streak = n.b * 0.65 + n.r * 0.35;

                // Across-blade radial shape: sharp outer cutting edge near y = 0.85, turbulent eroded inner wake
                float outerCleanFade = smoothstep(1.0, 0.90, uv.y);
                float innerErodeCutoff = lerp(0.05, 0.42, 1.0 - streak);
                float acrossMask = smoothstep(innerErodeCutoff, innerErodeCutoff + max(0.04, _NoiseScale.w), uv.y) * outerCleanFade;

                // Tip taper at ends of arc
                float tipTaper = pow(saturate(sin(uv.x * 3.14159265)), 0.42);

                float alongMask = 1.0;
                if (_ArcParams.z > 0.5)
                {
                    // Spinning continuous scythe / wind blade mode
                    alongMask = tipTaper * saturate(0.75 + 0.5 * streak);
                }
                else
                {
                    // Sweeping slash mode driven by _Progress (0..1)
                    float headPos = saturate(_Progress * _ArcParams.y);
                    float tailPos = saturate((_Progress - _ArcParams.x) * (_ArcParams.y + 0.12));
                    float headMask = smoothstep(headPos + 0.04, headPos - 0.12, uv.x);
                    float tailNoise = tailPos + (streak - 0.5) * 0.24;
                    float tailMask = smoothstep(tailNoise - 0.14, tailNoise + 0.08, uv.x);
                    float endFade = smoothstep(1.0, 0.78, _Progress);
                    alongMask = saturate(headMask * tailMask * tipTaper * endFade);
                }

                float shapeAlpha = saturate(acrossMask * alongMask * (0.72 + 0.42 * streak));
                half alpha = (half)smoothstep(0.08, 0.24, shapeAlpha) * saturate(IN.color.a);
                clip(alpha - 0.01h);

                // Leading cutting edge = _CoreColor, main blade = _MidColor, inner wake/silhouette rim = _RimColor
                float coreBand = smoothstep(0.58, 0.86, uv.y) * smoothstep(1.0, 0.84, uv.y);
                float midBand = smoothstep(0.24, 0.52, uv.y);

                half3 col = lerp(_RimColor.rgb, _MidColor.rgb, (half)midBand);
                col = lerp(col, _CoreColor.rgb, (half)saturate(coreBand * (0.78 + 0.45 * streak)));
                col *= IN.color.rgb;

                return half4(col, saturate(alpha * (half)_ArcParams.w));
            }
            ENDHLSL
        }
    }
}
