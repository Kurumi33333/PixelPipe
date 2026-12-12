Shader "Echo/PixelSprite"
{
    // Body layer of a pixelfx sheet: alpha blended, vertex colour, ZTest [_ZT] so a vertical billboard standing on the ground
    // is not cut off by the terrain in front of its lower half (handbook §541/§543; Sprites/Default ignores SetFloat on its ZTest).
    Properties { _ZT ("ZTest", Float) = 8 _Push ("Push to camera (m)", Float) = 0 _MainTex ("Sprite", 2D) = "white" {} _Emit ("HDR emit boost (1 = off)", Float) = 1 _Knee ("Emit knee", Range(0,1)) = 0.55 _Sat ("Emit saturation", Range(0,2)) = 0.9 _Tint ("Element tint (a = strength)", Color) = (1,1,1,0) _Lit ("Scene lit critters (0 off, 1 on)", Float) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest [_ZT] Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float _Push, _Emit, _Knee, _Sat, _Lit; half4 _Tint; float4 _MainTex_TexelSize; TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; float3 wpos : TEXCOORD1; };
            V vert(A a)
            {
                V v;
                float3 raw = TransformObjectToWorld(a.pos.xyz);
                v.wpos = raw;
                float3 wp = raw + normalize(_WorldSpaceCameraPos - raw) * _Push;
                v.pos = TransformWorldToHClip(wp);
                v.uv = a.uv;
                v.col = a.col;
                return v;
            }
            half4 frag(V v) : SV_Target
            {
                float uvFlipX = ddx(v.uv.x) < 0.0 ? -1.0 : 1.0;
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv) * v.col;
                if (_Lit > 0.5)
                {
                    if (c.a < 0.01h) return half4(0, 0, 0, 0);
                    Light sun = GetMainLight(TransformWorldToShadowCoord(v.wpos), v.wpos, half4(1, 1, 1, 1));
                    half3 amb = SampleSH(float3(0, 1, 0));
                    half formShade = lerp(0.90h, 1.00h, saturate(v.uv.y));
                    half shadowAtt = lerp(0.28h, 1.0h, sun.shadowAttenuation);
                    half3 lit = amb + sun.color * (sun.distanceAttenuation * shadowAtt * saturate(sun.direction.y * 0.60 + 0.40));
                    #ifdef _ADDITIONAL_LIGHTS
                    uint cnt = GetAdditionalLightsCount();
                    for (uint li = 0u; li < cnt; ++li)
                    {
                        Light l = GetAdditionalLight(li, v.wpos);
                        lit += l.color * (l.distanceAttenuation * l.shadowAttenuation * 0.85h);
                    }
                    #endif
                    half3 rgb = c.rgb * min(lit * 0.90h, half3(1.15h, 1.15h, 1.15h)) * formShade;
                    rgb *= min(1.0h, 0.96h / max(max(rgb.r, rgb.g), max(rgb.b, 1e-4h)));
                    c.rgb = rgb;
                    return c;
                }
                // §598: lift the brightest pixels above 1.0 (HDR) so the scene Bloom (threshold 1) makes them glow; the pixels themselves stay crisp.
                // The lift scales the colour, so the hue is kept; the dim parts of the sprite are untouched.
                half l = max(c.r, max(c.g, c.b));
                // §599: a palette that ends in near-white makes every hot core white. Pull the whitish pixels toward the effect's element colour (fire orange, water cyan ...) first.
                half white = min(c.r, min(c.g, c.b)) / max(l, 1e-4);
                c.rgb = lerp(c.rgb, _Tint.rgb * l, _Tint.a * saturate(white * 1.2) * smoothstep(0.35, 0.9, l));
                half g = smoothstep(_Knee, 1.0, l);
                // a hot pixel that is simply scaled goes white after tonemapping; deepen its hue first (hue^(1+sat), max channel stays 1) so the glow keeps its colour.
                // Pure white / grey pixels have no hue and stay white: they are the hot core.
                half3 hue = pow(max(c.rgb / max(l, 1e-4), 1e-4), 1.0 + _Sat);
                // near-white pixels (the hot core) get only a quarter of the lift: scaled white just blows out; coloured ones take the full boost and carry the glow.
                half chroma = 1.0 - min(c.r, min(c.g, c.b)) / max(l, 1e-4);
                half boost = lerp(1.0 + (_Emit - 1.0) * 0.25, _Emit * 0.8, saturate(chroma * 1.6));
                c.rgb = lerp(c.rgb, hue * l, g * 0.85) * (1.0 + g * (boost - 1.0));
                return c;
            }
            ENDHLSL
        }
        Pass
        {
            // Living critters (_Lit > 0.5, AlphaTest queue) write their billboard silhouette into _CameraDepthTexture so URP Bokeh DoF keeps them 100% razor-sharp!
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            Cull Off ZWrite On ZTest [_ZT] ColorMask R
            HLSLPROGRAM
            #pragma vertex vertD
            #pragma fragment fragD
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Push, _Lit; TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct AD { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct VD { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half a : TEXCOORD1; };
            VD vertD(AD a)
            {
                VD v;
                float3 raw = TransformObjectToWorld(a.pos.xyz);
                float3 wp = raw + normalize(_WorldSpaceCameraPos - raw) * _Push;
                v.pos = TransformWorldToHClip(wp);
                v.uv = a.uv;
                v.a = a.col.a;
                return v;
            }
            half fragD(VD v) : SV_TARGET
            {
                clip(_Lit - 0.5);
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a * v.a;
                clip(alpha - 0.35h);
                return v.pos.z;
            }
            ENDHLSL
        }
    }
}
