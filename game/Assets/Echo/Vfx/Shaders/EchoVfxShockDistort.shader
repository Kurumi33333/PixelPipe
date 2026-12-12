Shader "Echo/Vfx/ShockDistort"
{
    Properties
    {
        _NoiseTex ("Noise RGBA", 2D) = "white" {}
        _RimColor ("Subtle Rim Tint", Color) = (0.85, 0.94, 1.0, 0.30)
        _RefractStrength ("Refract Strength", Range(0, 1)) = 0.42
        _Progress ("Progress", Range(0, 1)) = 0.25
        _Speed ("Speed", Float) = 1
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+50"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Name "EchoVfxShockDistortForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _NoiseTex_ST;
                half4 _RimColor;
                float _RefractStrength;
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
                float4 screenPos  : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 screenUV = IN.screenPos.xy / max(1e-5, IN.screenPos.w);
                float2 delta = IN.uv - 0.5;
                float len = length(delta);
                float2 dir = len > 1e-4 ? (delta / len) : float2(0.0, 1.0);

                float4 n = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, IN.uv * 2.0 + _Time.y * 0.45 * _Speed);
                float lifeFade = saturate(1.0 - _Progress * 0.90);
                float mask = saturate(IN.color.a) * lifeFade;
                clip(mask - 0.01);

                float2 offset = (dir + (n.rg - 0.5) * 0.55) * (_RefractStrength * mask * 0.028);
                half3 bg = SampleSceneColor(saturate(screenUV + offset));
                half3 col = lerp(bg, bg + _RimColor.rgb * 0.45h, (half)(mask * _RimColor.a));

                return half4(col, saturate(mask * 0.78));
            }
            ENDHLSL
        }
    }
}
