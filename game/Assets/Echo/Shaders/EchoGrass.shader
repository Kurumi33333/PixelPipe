Shader "Echo/Grass"
{
    // Cut-out grass / wheat cards: darker at the root, sun-lit tips, wind sway on the upper half, sun shadows + lamps received.
    // _NewLook 1 (set by EchoGrass at runtime) switches to the standing-clump look: the card comes from the runtime atlas in
    // _CardTex instead of _MainTex, the sway is a smooth per-frame vertex bend (GrassSway, §499), and the clump gets a gentle
    // half-lambert plus a fake ground occlusion at the root. Default 0 keeps the old look byte for byte.
    Properties
    {
        _MainTex ("Blades", 2D) = "white" {}
        _CardTex ("Blades (runtime card atlas)", 2D) = "white" {}
        _CardNormal ("Blade normals (OpenGL)", 2D) = "bump" {}
        _NormalStrength ("Normal strength", Range(0,2)) = 0
        _Cutoff ("Cutoff", Range(0,1)) = 0.45
        _Root ("Root tint", Color) = (0.22, 0.31, 0.16, 1)
        _Tip ("Tip tint", Color) = (0.56, 0.66, 0.34, 1)
        _Wind ("Wind amplitude", Float) = 0.12
        _PixelLevels ("Pixel colour levels", Float) = 10
        _NewLook ("New look (0 old, 1 clumps)", Float) = 0
        _LawnTint ("Take the lawn colour (1 grass tufts)", Float) = 0
        _Translucency ("Sun Backlight Translucency", Range(0, 2)) = 0.68
        _TipSpec ("Sun Tip Specular", Range(0, 1)) = 0.28
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            AlphaToMask On   // with MSAA the blade edges get coverage instead of a hard stair (§417)
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            float4 _EchoLights[4];
            half4 _EchoLightColors[4];
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Echo/Shaders/EchoLightingCommon.hlsl"
            TEXTURE2D(_MainTex); TEXTURE2D(_CardTex); TEXTURE2D(_CardNormal);
            SAMPLER(sampler_point_clamp); SAMPLER(sampler_linear_clamp);
            float4 _EchoLawn;   // global: lawn colour (rgb) and how far the sprites take it (a), set by EchoGrass
            CBUFFER_START(UnityPerMaterial) half4 _Root, _Tip; float _Cutoff, _Wind, _PixelLevels, _NewLook, _LawnTint, _NormalStrength, _Translucency, _TipSpec; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; float3 nrm : NORMAL; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 wpos : TEXCOORD1; half4 col : COLOR; float fog : TEXCOORD2; float3 nrm : TEXCOORD3; };
            // Wind sway in the vertex shader (cheap: a few sines per vertex, no extra passes). Runs every rendered frame, smooth, not stepped:
            // a travelling gust across the field, a per-tuft phase (vertex alpha) and a faster flutter, bending the card from the root up (uv.y^2).
            float2 GrassSway(float3 w, float phase, float h)
            {
                float t = _Time.y;
                float gust = sin(t * 1.1 - dot(w.xz, float2(0.16, 0.09))) * 0.6 + 0.4;
                float flutter = sin(t * 3.1 + w.x * 0.9 + phase * 6.28) * 0.35;
                float sway = sin(t * 1.7 + w.x * 0.33 + w.z * 0.21 + phase * 6.28) * 0.5 + gust + flutter;
                return float2(0.8, 0.35) * sway * _Wind * h * h;
            }
            V vert(A a)
            {
                V v; float3 w = TransformObjectToWorld(a.pos.xyz);
                if (a.uv.y < 0.0)
                {
                    // §619/§620: 360-deg sun-facing orthogonal shadow width (nrm.x) + dynamic length (nrm.y) + GrassSway, zero edge-on collapse
                    float tip = saturate((-a.uv.y - 0.05) / 0.95);
                    float3 sunTo = normalize(_MainLightPosition.xyz + float3(0.0, 1e-4, 0.0));
                    float2 sDir = -sunTo.xz / max(length(sunTo.xz), 1e-4);
                    float2 sRight = float2(-sDir.y, sDir.x);
                    float sLen = clamp(length(sunTo.xz) / max(sunTo.y, 0.25), 0.35, 1.35);
                    w.xz += sRight * (a.nrm.x * 0.85) + sDir * (max(a.nrm.y, 0.25) * sLen * tip);
                    w.xz += GrassSway(w, a.col.a, tip) * (0.85 * tip);
                    w.y -= 0.015 * tip;
                }
                else
                {
                    w.xz += GrassSway(w, a.col.a, a.uv.y);
                }
                v.wpos = w; v.pos = TransformWorldToHClip(w); v.uv = a.uv; v.col = a.col; v.nrm = TransformObjectToWorldNormal(a.nrm); v.fog = ComputeFogFactor(v.pos.z); return v;
            }
            // Quantise in gamma space, 1/_PixelLevels per channel; HDR excess (lamps, bloom) is kept above 1.
            half3 Quantise(half3 c, float levels)
            {
                levels = max(1.0, levels);
                half3 hi = max(c - 1, 0);
                half3 g = pow(saturate(c), 1.0 / 2.2);
                g = floor(g * levels + 0.5) / levels;
                return pow(g, 2.2) + hi;
            }
            half4 frag(V v) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_point_clamp, v.uv);
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_linear_clamp, v.uv).a;
                if (_NewLook > 0.5)
                {
                    t = SAMPLE_TEXTURE2D(_CardTex, sampler_point_clamp, float2(v.uv.x, abs(v.uv.y)));
                    alpha = t.a;   // the sprite's own pixels: hard edge, no filtered alpha
                }
                clip(alpha - 0.5);
                if (_NewLook > 0.5 && v.uv.y < 0.0)
                {
                    // Match global PCSS shadow tone: neutral dark ground lit ONLY by real indirect Ambient/APV GI + local firelights (zero green _EchoLawn tint, zero 38% sun leak).
                    Light sl = GetMainLight(TransformWorldToShadowCoord(v.wpos), v.wpos, half4(1, 1, 1, 1));
                    sl.shadowAttenuation = EchoSampleMainLightPCSS(v.wpos, v.pos.xy, sl.shadowAttenuation);
                    clip(sl.shadowAttenuation - 0.12h);
                    half3 gi = EchoSampleAmbientGI(v.wpos, float3(0, 1, 0), v.pos);
                    #ifdef _ADDITIONAL_LIGHTS
                    uint nA = GetAdditionalLightsCount();
                    for (uint ai = 0; ai < nA; ai++)
                    {
                        Light al = GetAdditionalLight(ai, v.wpos);
                        gi += al.color * (al.distanceAttenuation * 0.30h);
                    }
                    #endif
                    half3 sc = half3(0.050h, 0.052h, 0.050h) * gi;
                    sc = MixFog(sc, v.fog);
                    return half4(sc, 1.0h);
                }
                float3 flatN = normalize(v.nrm);
                float3 cardN = flatN;
                bool useCardNormal = _NewLook > 0.5 && _NormalStrength > 0.0;
                if (useCardNormal)
                {
                    // One extra fetch, no extra pass or mesh tangents. UV derivatives also preserve random horizontal mirroring.
                    half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_CardNormal, sampler_point_clamp, v.uv), _NormalStrength);
                    float3 dp1 = ddx(v.wpos), dp2 = ddy(v.wpos);
                    float2 duv1 = ddx(v.uv), duv2 = ddy(v.uv);
                    float3 dp2perp = cross(dp2, flatN), dp1perp = cross(flatN, dp1);
                    float3 T = dp2perp * duv1.x + dp1perp * duv2.x;
                    float3 B = dp2perp * duv1.y + dp1perp * duv2.y;
                    float invmax = rsqrt(max(max(dot(T, T), dot(B, B)), 1e-8));
                    cardN = normalize(T * (invmax * nTS.x) + B * (invmax * nTS.y) + flatN * nTS.z);
                }
                half3 albedo = t.rgb * lerp(_Root.rgb, _Tip.rgb, v.uv.y) * v.col.rgb;
                Light sun = GetMainLight(TransformWorldToShadowCoord(v.wpos), v.wpos, half4(1, 1, 1, 1));
                sun.shadowAttenuation = EchoSampleMainLightPCSS(v.wpos, v.pos.xy, sun.shadowAttenuation);
                half warmth = EchoWarmSun();
                half3 sky = EchoSkyResponse(EchoSampleAmbientGI(v.wpos, float3(0, 1, 0), v.pos),
                    EchoOpeningLight(v.wpos, half3(0,1,0)) * .16h, sun, warmth);
                sun.color = EchoSunSpectrum(sun.color, warmth);
                half3 lit = sky + sun.color * sun.shadowAttenuation * (0.55 + 0.45 * v.uv.y);
                if (_NewLook > 0.5)
                {
                    half lt = dot(t.rgb, half3(0.299, 0.587, 0.114));
                    // flowers (_LawnTint 0.5): green and dark pixels are leaf, the rest is petal and keeps its own colour
                    bool leaf = _LawnTint > 0.75 || (_LawnTint > 0.25 && (lt < 0.13 || (t.g > t.r * 1.05 && t.g > t.b * 1.05)));
                    if (leaf)
                    {
                        // §501: grounded HD-2D olive-moss root (_Root) to sunlit golden-meadow tip (_Tip) blended with lawn colour
                        half shade = lt < 0.13 ? 0.46 : lerp(0.72, 1.14, smoothstep(0.18, 0.72, lt));
                        half tintBlend = _LawnTint > 0.75 ? 0.68 : 0.48;
                        half3 rootTone = lerp(_EchoLawn.rgb * 0.52, _Root.rgb, tintBlend);
                        half3 tipTone  = lerp(_EchoLawn.rgb * 1.18, _Tip.rgb, tintBlend) * lerp(half3(0.96, 0.98, 0.92), half3(1.08, 1.05, 0.82), v.uv.y * v.col.r);
                        albedo = lerp(rootTone, tipTone * shade, smoothstep(0.0, 0.72, v.uv.y)) * lerp(0.90, 1.06, v.col.g);
                        albedo *= 1.0 + 0.11 * sin(_Time.y * 1.1 - dot(v.wpos.xz, float2(0.16, 0.09))) * v.uv.y;
                        // grounded root AO + warm sun on tips
                        lit = sky * lerp(0.74, 1.0, v.uv.y) + sun.color * sun.shadowAttenuation * saturate(sun.direction.y) * (0.72 + 0.40 * v.uv.y);
                    }
                    else if (_LawnTint > 0.25)
                    {
                        albedo = t.rgb * lerp(0.92, 1.0, v.col.g);
                        lit = sky + sun.color * sun.shadowAttenuation * saturate(sun.direction.y) * 1.05;
                    }
                    else
                    {
                        // Wheat / non-lawn cards: soften pitch-black pixel outline slightly & ground the root with subtle AO so tufts match Grass/Flowers cohesively
                        half lumaW = dot(t.rgb, half3(0.299, 0.587, 0.114));
                        half3 softInk = lumaW < 0.08 ? half3(0.11, 0.10, 0.05) : t.rgb;
                        albedo = softInk * v.col.rgb * lerp(0.68, 1.0, smoothstep(0.0, 0.45, v.uv.y));
                        lit = sky + sun.color * sun.shadowAttenuation * saturate(sun.direction.y) * (0.86 + 0.24 * v.uv.y);
                    }
                }
                if (useCardNormal)
                {
                    // Normals add relief relative to the old flat card: no global brightening, and no extra SH work when disabled.
                    half sunRelief = saturate(dot(cardN, sun.direction) * 0.5 + 0.5) - saturate(dot(flatN, sun.direction) * 0.5 + 0.5);
                    lit *= 1.0 + sunRelief * 0.8;
                    lit += (EchoSampleAmbientGI(v.wpos, cardN, v.pos) - EchoSampleAmbientGI(v.wpos, flatN, v.pos)) * 0.35;
                }
                #ifdef _ADDITIONAL_LIGHTS
                uint n = GetAdditionalLightsCount();
                for (uint i = 0; i < n; i++) { Light l = GetAdditionalLight(i, v.wpos); lit += l.color * l.distanceAttenuation * 0.7; }
                #endif
                [unroll] for (int k = 0; k < 4; k++) { float dk = distance(v.wpos, _EchoLights[k].xyz); half ak = saturate(1.0 - dk / max(0.01, _EchoLights[k].w)); lit += _EchoLightColors[k].rgb * ak * ak; }
                // View-dependent sunlight translucency & soft tip specular (strictly gated by real shadow + cloud cookie)
                half bladeTip = smoothstep(0.25h, 1.0h, (half)v.uv.y);
                half3 transGlow = EchoComputeSunTranslucency(v.wpos, sun.direction, sun.color, sun.shadowAttenuation, bladeTip, (half)_Translucency, half3(1.05h, 1.08h, 0.72h));
                half3 tipSpec = EchoComputeSunTipSpecular(v.wpos, cardN, sun.direction, sun.color, sun.shadowAttenuation, bladeTip, (half)_TipSpec, 26.0h);
                tipSpec = lerp(tipSpec, EchoApplySoftHdrKnee(tipSpec, .18h, .25h), saturate(_EchoFieldGain));
                half3 c = MixFog(albedo * (lit + transGlow) + tipSpec, v.fog);
                if (_NewLook > 0.5) c *= min(1.0h, 4.2h / max(max(c.r, c.g), max(c.b, 1e-4h)));
                return half4(Quantise(c, _PixelLevels), _NewLook > 0.5 ? 1.0 : saturate((alpha - 0.5) / max(fwidth(alpha), 1e-4) + 0.5));
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); TEXTURE2D(_CardTex); SAMPLER(sampler_linear_clamp); SAMPLER(sampler_point_clamp);
            CBUFFER_START(UnityPerMaterial) half4 _Root, _Tip; float _Cutoff, _Wind, _PixelLevels, _NewLook, _LawnTint, _NormalStrength, _Translucency, _TipSpec; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            // Wind sway in the vertex shader (cheap: a few sines per vertex, no extra passes). Runs every rendered frame, smooth, not stepped:
            // a travelling gust across the field, a per-tuft phase (vertex alpha) and a faster flutter, bending the card from the root up (uv.y^2).
            float2 GrassSway(float3 w, float phase, float h)
            {
                float t = _Time.y;
                float gust = sin(t * 1.1 - dot(w.xz, float2(0.16, 0.09))) * 0.6 + 0.4;
                float flutter = sin(t * 3.1 + w.x * 0.9 + phase * 6.28) * 0.35;
                float sway = sin(t * 1.7 + w.x * 0.33 + w.z * 0.21 + phase * 6.28) * 0.5 + gust + flutter;
                return float2(0.8, 0.35) * sway * _Wind * h * h;
            }
            V vert(A a)
            {
                V v; float3 w = TransformObjectToWorld(a.pos.xyz);
                w.xz += GrassSway(w, a.col.a, max(a.uv.y, 0.0));   // uv.y < 0 is the tuft's shadow on the ground: it stays put
                v.pos = TransformWorldToHClip(w); v.uv = a.uv; return v;
            }
            half4 frag(V v) : SV_Target
            {
                if (_NewLook > 0.5 && v.uv.y < 0.0) clip(-1);
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_linear_clamp, v.uv).a;
                if (_NewLook > 0.5) alpha = SAMPLE_TEXTURE2D(_CardTex, sampler_point_clamp, v.uv).a;
                clip(alpha - 0.5); return 0;
            }
            ENDHLSL
        }
    }
}
