Shader "Echo/Painterly"
{
    // Turns the low-res 3D render into painted pixel-art patches: a 4-sector Kuwahara filter flattens grass/stone noise into
    // flat colour regions with kept edges, then the colour is quantised to a few levels per channel (gamma space) so the
    // picture reads as a limited palette rather than a photo. Runs at render resolution, so one filter step = one art pixel.
    Properties
    {
        _Radius ("Kuwahara radius (render px)", Range(1, 5)) = 2
        _Levels ("Colour levels per channel", Range(4, 32)) = 14
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        Pass
        {
            Name "Painterly"
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #pragma vertex Vert
            #pragma fragment Frag
            float _Radius, _Levels;

            half3 Fetch(float2 uv) { return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv).rgb; }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord;
                float2 px = _BlitTexture_TexelSize.xy;
                int r = (int)_Radius;
                half3 mean[4];
                [unroll] for (int k = 0; k < 4; k++) mean[k] = half3(0, 0, 0);
                float var[4] = { 0, 0, 0, 0 };
                float n[4] = { 0, 0, 0, 0 };
                for (int y = -r; y <= r; y++)
                for (int x = -r; x <= r; x++)
                {
                    half3 c = Fetch(uv + float2(x, y) * px);
                    float l = dot(c, half3(0.299, 0.587, 0.114));
                    // sectors overlap on the axes, as in the classic filter
                    if (x <= 0 && y >= 0) { mean[0] += c; var[0] += l * l; n[0] += 1; }
                    if (x >= 0 && y >= 0) { mean[1] += c; var[1] += l * l; n[1] += 1; }
                    if (x <= 0 && y <= 0) { mean[2] += c; var[2] += l * l; n[2] += 1; }
                    if (x >= 0 && y <= 0) { mean[3] += c; var[3] += l * l; n[3] += 1; }
                }
                half3 best = 0; float bv = 1e9;
                for (int k = 0; k < 4; k++)
                {
                    half3 m = mean[k] / n[k];
                    float lm = dot(m, half3(0.299, 0.587, 0.114));
                    float v = var[k] / n[k] - lm * lm;
                    if (v < bv) { bv = v; best = m; }
                }
                // quantise in gamma space; HDR excess (bloom highlights) is kept above 1
                half3 hi = max(best - 1, 0);
                half3 g = pow(saturate(best), 1.0 / 2.2);
                g = floor(g * _Levels + 0.5) / _Levels;
                return half4(pow(g, 2.2) + hi, 1);
            }
            ENDHLSL
        }
    }
}
