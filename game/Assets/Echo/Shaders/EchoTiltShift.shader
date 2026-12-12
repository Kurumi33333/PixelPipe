Shader "Echo/TiltShift"
{
    // Screen-space tilt-shift for the HD-2D diorama look: a sharp horizontal band through the player (_EchoFocusY, set by EchoCamera),
    // blur growing smoothly towards the top and bottom edges, a little stronger at the bottom (foreground). Depth is ignored on purpose:
    // a depth-of-field smears whatever is nearer than the player, tilt-shift only follows screen height, so nothing near the focus line is ever soft.
    // _Depth adds the OT2 part: things well behind (or in front of) the player's distance (_EchoFocusDist) blur even on the focus line, while
    // anything at the player's distance stays sharp. 0 = pure tilt-shift.
    Properties
    {
        _Band ("Sharp half-height", Float) = 0.14
        _Soft ("Falloff to full blur", Float) = 0.42
        _Radius ("Max blur radius (px at 1080p)", Float) = 7
        _Bias ("Bottom strength", Float) = 1.15
        _Top ("Top strength (far half of the frame)", Float) = 1
        _Depth ("Depth blur strength (0..1)", Float) = 0
        _DepthStart ("Relative depth error where blur starts", Float) = 0.3
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        Pass
        {
            Name "TiltShift"
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #pragma vertex Vert
            #pragma fragment Frag
            float _EchoFocusY, _EchoFocusDist, _Band, _Soft, _Radius, _Bias, _Top, _Depth, _DepthStart;
            float _EchoTiltOff;   // editor only: set to 1 while not playing so the Scene view stays sharp (EchoEditViewClean)
            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord;
                if (_EchoTiltOff > 0.5) return half4(SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb, 1);
                float d = uv.y - _EchoFocusY;
                float m = saturate((abs(d) - _Band) / _Soft); m = m * m * (3 - 2 * m); if (d < 0) m = saturate(m * _Bias); else m *= _Top;
                if (_Depth > 0 && _EchoFocusDist > 0.5)
                {
                    float z = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                    float e = abs(z - _EchoFocusDist) / _EchoFocusDist;
                    float dm = saturate((e - _DepthStart) / 0.9); dm = dm * dm * (3 - 2 * dm);
                    m = max(m, dm * _Depth);
                }
                float r = _Radius * m * (_ScreenParams.y / 1080.0);
                half3 acc = 0;
                [unroll] for (int k = 0; k < 24; k++)
                {
                    float a = k * 2.39996, rr = sqrt((k + 0.5) / 24.0);
                    acc += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(cos(a), sin(a)) * rr * r * _BlitTexture_TexelSize.xy).rgb;
                }
                return half4(acc / 24, 1);
            }
            ENDHLSL
        }
    }
}
