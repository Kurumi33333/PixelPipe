Shader "Echo/LightShaft"
{
    // Pixel-stepped atmosphere cards. _Mode 0: a sun shaft (long quad pointing at the sun) with drifting streaks, faded at
    // both ends and the sides. _Mode 1: low ground mist (horizontal quad) of slowly drifting value noise. Additive, soft
    // where it meets geometry (scene depth), alpha quantised into a few steps and snapped to a coarse grid so it reads as
    // pixel art rather than a smooth gradient.
    Properties
    {
        _Color ("Colour", Color) = (1, 0.85, 0.6, 1)
        _Intensity ("Intensity", Float) = 0.35
        _Mode ("Mode (0 shaft, 1 mist)", Float) = 0
        _Cells ("Pixel cells across (x, y)", Vector) = (24, 96, 0, 0)
        _Soft ("Depth softness", Float) = 1.5
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend One One ZWrite Off Cull Off
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            CBUFFER_START(UnityPerMaterial) half4 _Color; half _Intensity; half _Mode; float4 _Cells; float _Soft; CBUFFER_END
            struct A { float4 pos : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 sp : TEXCOORD1; float3 wp : TEXCOORD2; float3 wn : TEXCOORD3; };
            V vert(A a)
            {
                V v;
                v.wp = TransformObjectToWorld(a.pos.xyz);
                v.wn = TransformObjectToWorldNormal(a.normal);
                v.pos = TransformWorldToHClip(v.wp);
                v.uv = a.uv;
                v.sp = ComputeScreenPos(v.pos);
                return v;
            }
            float N(float2 p) { float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                float a = frac(sin(dot(i, float2(127.1, 311.7))) * 43758.5), b = frac(sin(dot(i + float2(1, 0), float2(127.1, 311.7))) * 43758.5);
                float c = frac(sin(dot(i + float2(0, 1), float2(127.1, 311.7))) * 43758.5), d = frac(sin(dot(i + 1, float2(127.1, 311.7))) * 43758.5);
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y); }
            half4 frag(V v) : SV_Target
            {
                float2 uv = v.uv;
                float t = _Time.y; half a;
                if (_Mode < 0.5)
                {
                    // Smooth bell-curve cross profile + soft top/bottom fade so beam edges never look like straight lines
                    half side = pow(saturate(sin(uv.x * 3.14159265)), 1.65);
                    half ends = smoothstep(0.0, 0.34, uv.y) * smoothstep(1.0, 0.38, uv.y);
                    half streak = 0.62 + 0.38 * N(float2(uv.x * 4.5 + t * 0.08, uv.y * 1.2 - t * 0.04));
                    a = pow(saturate(side * ends * streak), 1.15);

                    // Grazing-angle fade: eliminate edge-on 1px bright lines when a crossed ribbon aligns with the camera ray
                    float3 viewDir = normalize(GetWorldSpaceViewDir(v.wp));
                    half ndotv = abs(dot(normalize(v.wn), viewDir));
                    a *= smoothstep(0.06, 0.42, ndotv);
                }
                else
                {
                    float2 puv = (floor(uv * _Cells.xy) + 0.5) / _Cells.xy;
                    half edge = smoothstep(0, 0.3, puv.x) * smoothstep(1, 0.7, puv.x) * smoothstep(0, 0.3, puv.y) * smoothstep(1, 0.7, puv.y);
                    a = edge * saturate(N(puv * float2(5, 4) + float2(t * 0.05, t * 0.02)) * 1.6 - 0.45);
                }
                // soft intersection with the scene + smooth fade near camera lens so close shafts never slash bright corner bands
                float2 suv = v.sp.xy / v.sp.w;
                float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams), self = LinearEyeDepth(v.pos.z, _ZBufferParams);
                a *= saturate((scene - self) / max(_Soft, 2.0));
                a *= smoothstep(5.5, 13.5, self);
                return half4(_Color.rgb * (a * _Intensity * 0.78h), 0);
            }
            ENDHLSL
        }
    }
}
