Shader "Echo/SpriteLit"
{
    Properties { _MainTex ("Sprite", 2D) = "white" {} _Color ("Tint", Color) = (1,1,1,1) _Cutoff ("Cutoff", Range(0,1)) = 0.5 _Sway ("Sway", Float) = 0 _Bump ("Bump", Float) = 2.2
        _HazeColor ("Haze colour", Color) = (0.74, 0.83, 0.93, 1) _HazeStart ("Haze start", Float) = 45 _HazeEnd ("Haze end", Float) = 230 _HazeMax ("Haze max", Range(0,1)) = 0.85
        _NormalMap ("Normal map (sprite secondary texture)", 2D) = "black" {} _NormalStrength ("Baked normal strength", Range(0, 2)) = 1
        [ToggleUI] _ActorLighting ("Character lighting", Float) = 0
        [HideInInspector] _PlayerSilhouette ("Player silhouette", Float) = 0
        _CanopyCutout ("Canopy cutout", Float) = 0
        _Translucency ("Foliage Sun Translucency", Range(0, 2)) = 0.62
        [HideInInspector] _HitRed ("Hurt flush (set per renderer)", Range(0, 1)) = 0 [HideInInspector] _HitWhite ("Hurt white frame (set per renderer)", Range(0, 1)) = 0
        [HideInInspector] _HitElem ("Element kind (0 phys, 1 water/ice, 2 fire, 3 wind)", Float) = 0 [HideInInspector] _HitElemAmt ("Element overlay intensity (set per renderer)", Range(0, 1)) = 0 }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" "DisableBatching"="True" }
        Cull Off ZWrite On
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Assets/Echo/Shaders/EchoCutout.hlsl"
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Echo/Shaders/EchoLightingCommon.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap); float4 _EchoBounce; float4 _EchoLawn;
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; half _NormalStrength; half _CanopyCutout; half _ActorLighting; half _PlayerSilhouette; half _Translucency; half _HitRed; half _HitWhite; half _HitElem; half _HitElemAmt; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; float3 wp : TEXCOORD1; float relX : TEXCOORD2; half height01 : TEXCOORD3; };
            V vert(A a)
            {
                V v;
                float3 originWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                float3 wp0 = TransformObjectToWorld(a.pos.xyz);
                v.height01 = saturate((half)a.pos.y * 1.25h + 0.12h);
                a.pos.x += sin(_Time.y * 1.5 + wp0.x * 0.6 + wp0.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y;
                v.wp = TransformObjectToWorld(a.pos.xyz);
                v.pos = TransformWorldToHClip(v.wp);
                v.uv = a.uv;
                v.col = a.col * _Color;
                float originVX = TransformWorldToView(originWS).x;
                float vertVX = TransformWorldToView(v.wp).x;
                v.relX = clamp((vertVX - originVX) / 0.34, -1.0, 1.0);
                return v;
            }
            half Luma(half3 c) { return dot(c, half3(0.3, 0.59, 0.11)); }
            half4 frag(V v) : SV_Target
            {
                float uvFlipX = ddx(v.uv.x) < 0.0 ? -1.0 : 1.0;
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv) * v.col;
                clip(c.a - _Cutoff);
                if (_CanopyCutout > 0.5h) EchoApplyCanopyCutout(v.wp, v.pos);
                float2 t = _MainTex_TexelSize.xy * 1.2;
                half4 sx0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(t.x, 0)), sx1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(t.x, 0));
                half4 sy0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(0, t.y)), sy1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(0, t.y));
                float2 tW = _MainTex_TexelSize.xy * 2.4;
                half minAlphaNear = min(min(sx0.a, sx1.a), min(sy0.a, sy1.a));
                half minAlphaWide = min(
                    min(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(tW.x, 0.0)).a, SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(tW.x, 0.0)).a),
                    min(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - float2(0.0, tW.y)).a, SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + float2(0.0, tW.y)).a));
                // Keep outer 2-texel silhouette & 1px dark ink outline completely free of grazing normal bevels (zero white inner rim under 3/4 backlight)
                half interiorMask = smoothstep(0.45h, 0.98h, minAlphaNear * minAlphaWide);
                half hx = (Luma(sx1.rgb) - Luma(sx0.rgb)) * interiorMask * 0.45h;
                half hy = (Luma(sy1.rgb) - Luma(sy0.rgb)) * interiorMask * 0.45h;
                float3 n = normalize(float3(-hx * uvFlipX * _Bump, -hy * _Bump + 0.28, -0.96));
                half4 nm = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, v.uv);
                bool actor = _ActorLighting > .5h;
                float3 nb = float3(0, 0, -1); half baked = 0;
                float3 nTreeWS = float3(0, 1, 0);
                if (nm.a > 0.01 && dot(nm.rgb, nm.rgb) > 0.02)
                {
                    float2 bxy = (nm.xy * 2.0 - 1.0) * (0.80 * _NormalStrength * interiorMask);
                    bxy.x *= uvFlipX;
                    nb = normalize(float3(bxy.x, bxy.y, -0.68));
                    baked = actor ? 0.0h : interiorMask;
                    n = normalize(float3(nb.x, nb.y + 0.22, nb.z));
                    nTreeWS = normalize(TransformObjectToWorldDir(float3(nb.x, nb.y + 0.14, nb.z)));
                }
                // Keep the billboard tilt out of light sampling. Use a vertical body
                // above the feet so the head does not sample the ground behind it.
                float3 lightPos = v.wp;
                half body = saturate(v.uv.y);
                half groundSun = 1.0h;
                if (actor)
                {
                    float3 root = TransformObjectToWorld(float3(0,0,0));
                    float3 right = normalize(TransformObjectToWorldDir(float3(1,0,0)));
                    float3 front = normalize(cross(half3(0,1,0), right));
                    lightPos = root + right * dot(v.wp - root, right);
                    lightPos.y = v.wp.y;
#ifdef _LIGHT_COOKIES
                    // The room cookie includes moving canopy gaps. Sample at the
                    // pivot as a broad lighting cue, retaining per-pixel shadows.
                    groundSun = SampleMainLightCookie(root).r;
#endif
                    // A broad form still reads on single-colour pixels. Fine normal
                    // detail stays inside the ink contour, away from alpha transitions.
                    float side = v.relX * .93 + n.x * .44;
                    float lift = lerp(-.16, .50, body) + n.y * .34;
                    n = normalize(front + right * side + float3(0,lift,0));
                }
                // 3D scenery casts sun shadows; the upright sprite samples them per pixel (no effect when the sun has no shadows)
                // §595: step toward the sun past the sprite's own depth so only 3D scenery shadows it.
                float3 mainSunDirWS = normalize(_MainLightPosition.xyz);
                Light ml = GetMainLight(TransformWorldToShadowCoord(lightPos + mainSunDirWS * 0.75), lightPos, half4(1, 1, 1, 1));
                ml.shadowAttenuation = EchoSampleMainLightPCSS(lightPos + mainSunDirWS * 0.75, v.pos.xy, ml.shadowAttenuation);
                half warmth = EchoWarmSun();
                Light skySun = ml;
                ml.color = EchoSunSpectrum(ml.color, warmth);
                // Fold 3/4 backlit sun onto the 2D billboard's front hemisphere for characters; trees with baked normals use world-space volumetric shading
                float3 viewToSprite = normalize(v.wp - _WorldSpaceCameraPos);
                float sunAlongView = dot(normalize(ml.direction), viewToSprite);
                float3 spriteSunDir = normalize(normalize(ml.direction) - viewToSprite * (sunAlongView + abs(sunAlongView) * 0.65 + 0.35));
                half spriteSun = saturate(dot(n, spriteSunDir) * 0.45 + 0.50);
                half treeSun = smoothstep(-0.35h, 0.85h, (half)dot(nTreeWS, ml.direction));
                half3 lit = ml.color * lerp(spriteSun * 0.38h, lerp(0.20h, 1.04h, treeSun) * 0.80h, baked) * lerp(0.26h, 1.0h, ml.shadowAttenuation);
                if (actor)
                {
                    half wrap = smoothstep(-.52h, .87h, dot(n, ml.direction));
                    half amount = lerp(.018h, .43h, wrap) * lerp(.50h, 1.02h, body);
                    lit = ml.color * amount * ml.shadowAttenuation;
                }
                // §502: ambient + subtle ground bounce
                half3 ambSample = lerp(EchoSampleAmbientGI(lightPos, half3(0, 1, 0), v.pos), EchoSampleAmbientGI(lightPos, baked > 0.1h ? nTreeWS : normalize(half3(n.x, n.y, n.z)), v.pos), 0.65);
                half3 opening = EchoOpeningLight(lightPos, half3(0,1,0));
                half3 amb = actor ? EchoSkyResponse(ambSample, opening * .22h, skySun, warmth)
                                  : ambSample + opening * lerp(.23h, .10h, baked);
                if (actor)
                {
                    half shade = saturate(_EchoFieldGain) * (1.0h - smoothstep(.32h, 1.32h, groundSun * ml.shadowAttenuation));
                    amb *= lerp(half3(.90h,.91h,.94h), half3(.54h,.68h,.86h), shade);
                }
                amb += _EchoBounce.rgb * saturate(0.50 - 0.50 * (baked > 0.1h ? nTreeWS.y : n.y)) * lerp(0.85, 0.35, v.uv.y);
                #ifdef _SCREEN_SPACE_OCCLUSION
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(v.pos));
                half lowerBodyAO = 1.0h - smoothstep(0.0h, 0.45h, (half)v.uv.y);
                amb *= lerp(1.0h, lerp(1.0h, ao.indirectAmbientOcclusion, 0.70h), lowerBodyAO);
                #endif
                if (baked <= 0.05h)
                    amb *= lerp(0.72h, 1.0h, smoothstep(0.0h, 0.36h, (half)v.uv.y));
                #ifdef _ADDITIONAL_LIGHTS
                uint cnt = GetAdditionalLightsCount();
                for (uint i = 0u; i < cnt; i++)
                {
                    Light l = GetAdditionalLight(i, lightPos, half4(1, 1, 1, 1)); l.distanceAttenuation *= l.shadowAttenuation;
                    half nl = dot(n, l.direction);
                    half response = actor ? .10h + .92h * smoothstep(-.45h, .94h, nl)
                                          : saturate(nl * .55h + .45h) * 1.45h;
                    lit += l.color * l.distanceAttenuation * response;
                }
                #endif
                half up = smoothstep(0.0, 0.6, v.uv.y);
                half3 canopyTrans = 0;
                half3 litCap = half3(1.35, 1.35, 1.35);
                if (baked > 0.05h)
                {
                    half crownMask = smoothstep(0.18h, 0.92h, (half)v.uv.y) * baked;
                    canopyTrans = EchoComputeSunTranslucency(v.wp, ml.direction, ml.color, ml.shadowAttenuation, crownMask, _Translucency, half3(1.12h, 1.04h, 0.68h));
                    litCap = half3(3.6, 3.6, 3.6);
                }
                // Compress bright sprite lighting together so moonlight and fire keep their hue.
                half3 illumination = amb + lit + canopyTrans;
                if (actor)
                {
                    // Keep warm and cool ratios through the shoulder instead of
                    // saturating channels separately in direct sun or near a fire.
                    illumination = EchoApplySoftHdrKnee(illumination, .64h, .23h);
                    illumination = EchoApplySoftHdrKnee(illumination, 1.65h, .08h);
                    litCap = 65504.0h;
                }
                else if (baked <= 0.05h)
                    illumination = EchoApplySoftHdrKnee(illumination, 0.85h, 0.32h);
                half3 rgb = c.rgb * min(illumination, litCap) * lerp(0.88, 1.02, up);
                half hazeAmt = saturate((distance(v.wp, _WorldSpaceCameraPos) - _HazeStart) / (_HazeEnd - _HazeStart)) * _HazeMax;
                rgb = lerp(rgb, _HazeColor.rgb, hazeAmt);   // aerial perspective
                rgb = EchoApplySoftHdrKnee(rgb, baked > 0.05h ? 2.20h : 1.10h, baked > 0.05h ? 0.45h : 0.20h);
                // Gentle painterly cylinder form across the character (capped <= 1.0, zero outer alpha-bevel white edge)
                float3 sunVS = normalize(TransformWorldToViewDir(mainSunDirWS));
                float3 sunFormDir = normalize(float3(sunVS.x, max(sunVS.y, 0.30), -0.85));
                float3 formN = normalize(float3(v.relX * 0.42, lerp(-0.22, 0.20, v.uv.y), -0.90));
                half procForm = lerp(0.90h, 1.00h, smoothstep(-0.25h, 0.65h, (half)dot(formN, sunFormDir)));
                half bakedForm = lerp(0.76h, 1.04h, smoothstep(-0.25h, 0.72h, (half)dot(nb, sunFormDir)));
                if (!actor) rgb *= lerp(procForm, bakedForm, baked * saturate(_NormalStrength));
                // Tree/shrub root grounding: soft contact AO + subtle lawn-tint blend at the trunk base so roots sink into the soil/grass
                if (baked > 0.05h)
                {
                    half rootZone = (1.0h - smoothstep(0.01h, 0.13h, (half)v.uv.y)) * baked;
                    half3 lawnTint = max(_EchoLawn.rgb, half3(0.18h, 0.24h, 0.12h));
                    rgb = lerp(rgb, rgb * 0.60h + lawnTint * 0.09h, rootZone * 0.78h);
                }
                // Preserve deep crisp pixel-art dark ink outlines
                half inkMask = 1.0h - smoothstep(0.008h, 0.042h, Luma(c.rgb));
                rgb *= lerp(1.0h, 0.75h, inkMask);
                // §526: the hurt flash of pixelfx impacts/hit-flash on the creature's own sprite: a white frame, then its own light and
                // shade carried into a red ramp, then a red tint that cools off. Driven per renderer by EchoFeedbackHub.
                // dark red -> full red -> pale red; the luminance is squeezed so a bright shirt or skin lands on full red, not on pink
                half hq = saturate(Luma(c.rgb) * 0.75);
                half3 hurt = hq < 0.5 ? lerp(half3(0.416, 0.063, 0.110), half3(0.831, 0.165, 0.188), hq * 2.0) : lerp(half3(0.831, 0.165, 0.188), half3(1.0, 0.604, 0.541), hq * 2.0 - 1.0);
                rgb = lerp(rgb, hurt * 0.95, _HitRed);
                if (_HitElemAmt > 0.01h && _HitElem > 0.5h)
                {
                    half rim = 1.0h - interiorMask;
                    half3 elemCol = rgb;
                    if (_HitElem > 1.5h && _HitElem < 2.5h)
                    {
                        half flicker = 0.88h + 0.12h * (half)sin(_Time.y * 42.0 + v.uv.y * 24.0 + v.uv.x * 16.0);
                        half3 fireGrad = lerp(half3(1.42h, 0.62h, 0.14h), half3(1.12h, 0.20h, 0.05h), v.height01);
                        elemCol = lerp(fireGrad, half3(1.45h, 0.88h, 0.25h), saturate(rim * 0.8h + (1.0h - v.height01) * 0.2h)) * flicker;
                    }
                    else if (_HitElem < 1.5h)
                    {
                        half3 iceCore = lerp(half3(0.08h, 0.36h, 0.78h), half3(0.48h, 1.08h, 1.42h), hq);
                        half crystal = smoothstep(0.55h, 0.95h, (half)abs(sin(v.uv.x * 36.0 + v.uv.y * 28.0)));
                        elemCol = lerp(iceCore, half3(0.68h, 1.18h, 1.45h), saturate(rim * 0.85h + crystal * 0.3h));
                    }
                    else
                    {
                        half band = 0.5h + 0.5h * (half)sin(v.uv.y * 28.0 + v.uv.x * 14.0 - _Time.y * 35.0);
                        half streak = smoothstep(0.45h, 0.95h, band);
                        elemCol = lerp(half3(0.14h, 0.72h, 0.38h), half3(0.32h, 1.42h, 0.68h), saturate(streak * 0.75h + rim * 0.65h));
                    }
                    rgb = lerp(rgb, elemCol, _HitElemAmt);
                }
                rgb = lerp(rgb, half3(0.95, 0.95, 0.95), _HitWhite);
                return half4(rgb, 1);
            }
            ENDHLSL
        }
        Pass
        {
            // Runtime-injected URP pass draws only hidden pixels after opaque scene depth is available.
            Name "OccludedSilhouette"
            Tags { "LightMode"="EchoOccludedSilhouette" }
            ZTest Greater
            ZWrite Off
            Cull Off
            Blend Off
            HLSLPROGRAM
            #pragma vertex silhouetteVert
            #pragma fragment silhouetteFrag
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; half _NormalStrength; half _CanopyCutout; half _ActorLighting; half _PlayerSilhouette; half _Translucency; half _HitRed; half _HitWhite; half _HitElem; half _HitElemAmt; CBUFFER_END
            struct SilhouetteAttributes { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            struct SilhouetteVaryings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; };
            SilhouetteVaryings silhouetteVert(SilhouetteAttributes a)
            {
                SilhouetteVaryings v;
                float3 wp0 = TransformObjectToWorld(a.pos.xyz);
                a.pos.x += sin(_Time.y * 1.5 + wp0.x * 0.6 + wp0.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y;
                float3 wp = TransformObjectToWorld(a.pos.xyz);
                // Step 0.35m toward the camera so ZTest Greater never self-triggers against the sprite's own depth or feet ground contact, only real foreground walls/roofs
                wp += normalize(_WorldSpaceCameraPos - wp) * 0.35;
                v.pos = TransformWorldToHClip(wp); v.uv = a.uv; v.col = a.col * _Color; return v;
            }
            half4 silhouetteFrag(SilhouetteVaryings v) : SV_Target
            {
                clip(min(_EchoSilhouetteEnabled, _PlayerSilhouette) - 0.5);
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a * v.col.a;
                clip(alpha - _Cutoff);
                clip(0.4 - EchoBayer4(v.pos.xy));
                half3 tint = half3(0.435, 0.525, 0.722); // #6F86B8, about 40% Bayer coverage
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    tint = SRGBToLinear(tint);
                #endif
                return half4(tint, 1);
            }
            ENDHLSL
        }
        Pass
        {
            // upright sprites cast sun shadows in the 3D-scenery scene (renderer shadowCastingMode decides per sprite)
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" }
            ZWrite On ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Echo/Shaders/EchoLightingCommon.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; half _NormalStrength; half _CanopyCutout; half _ActorLighting; half _PlayerSilhouette; half _Translucency; half _HitRed; half _HitWhite; half _HitElem; half _HitElemAmt; CBUFFER_END
            float3 _LightDirection;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 localXY : TEXCOORD1; };
            V vert(A a)
            {
                V v;
                float4x4 M = GetObjectToWorldMatrix();
                float3 originWS = float3(M[0][3], M[1][3], M[2][3]);
                float3 axisX = float3(M[0][0], M[1][0], M[2][0]);
                float3 axisY = float3(M[0][1], M[1][1], M[2][1]);
                float scaleX = length(axisX);
                float scaleY = length(axisY);
                float upright = abs(axisY.y) / max(scaleY, 1e-4);
                float3 wp;
                if (upright > 0.35)
                {
                    // Rotate upright sprite shadow card to face the sun horizontally so oblique/side light never collapses it,
                    // while standing vertically from the feet pivot without camera-tilt lean or bias Peter-Panning.
                    float3 lightDir = normalize(_LightDirection);
                    float3 lh = float3(lightDir.x, 0.0, lightDir.z);
                    float lhLen = length(lh);
                    float3 sunFwd = lhLen > 1e-4 ? lh / lhLen : float3(0.0, 0.0, -1.0);
                    float3 sunRight = float3(-sunFwd.z, 0.0, sunFwd.x);
                    float swayX = sin(_Time.y * 1.5 + originWS.x * 0.6 + originWS.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y;
                    wp = originWS + sunRight * ((a.pos.x + swayX) * scaleX) + float3(0.0, 1.0, 0.0) * (a.pos.y * scaleY);
                }
                else
                {
                    wp = TransformObjectToWorld(a.pos.xyz);
                }
                v.pos = TransformWorldToHClip(wp);
                #if UNITY_REVERSED_Z
                v.pos.z = min(v.pos.z, v.pos.w * UNITY_NEAR_CLIP_VALUE);
                #else
                v.pos.z = max(v.pos.z, v.pos.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                v.uv = a.uv;
                v.localXY = a.pos.xy;
                return v;
            }
            half4 frag(V v) : SV_Target
            {
                // Spine-centered horizontal dilation gives thin side-profile legs/torso (e.g. idle_e) solid volume,
                // tapering toward outer frame edges (zero atlas bleed) and toward the head so hair keeps its silhouette.
                float heightFrac = saturate(v.localXY.y / 1.8);
                float bodyMask = saturate(1.0 - abs(v.localXY.x) / 0.34) * lerp(1.0, 0.35, smoothstep(0.35, 0.85, heightFrac));
                float2 dx = float2(_MainTex_TexelSize.x * 2.8 * bodyMask, 0.0);
                half a0 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a;
                half a1 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - dx).a;
                half a2 = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + dx).a;
                clip(max(a0, max(a1, a2)) - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
        Pass
        {
            // depth + normals prepass (used by SSAO and, when that prepass runs, by depth of field): sprites must be in it
            Name "DepthNormals" Tags { "LightMode"="DepthNormals" }
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; half _NormalStrength; half _CanopyCutout; half _ActorLighting; half _PlayerSilhouette; half _Translucency; half _HitRed; half _HitWhite; half _HitElem; half _HitElemAmt; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a)
            {
                V v; float3 wp0 = TransformObjectToWorld(a.pos.xyz);
                a.pos.x += sin(_Time.y * 1.5 + wp0.x * 0.6 + wp0.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y;
                v.pos = TransformWorldToHClip(TransformObjectToWorld(a.pos.xyz)); v.uv = a.uv; return v;
            }
            half4 frag(V v) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a * _Color.a - _Cutoff);
                if (_CanopyCutout > 0.5h) EchoApplyCanopyCutoutFromDepth(v.pos);
                float3 n = normalize(-GetViewForwardDir());   // upright card facing the camera
                #if defined(_GBUFFER_NORMALS_OCT)
                    return half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
                #else
                    return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial) float4 _MainTex_ST; float4 _MainTex_TexelSize; half4 _Color; half _Cutoff; half _Sway; half _Bump; half4 _HazeColor; float _HazeStart; float _HazeEnd; half _HazeMax; half _NormalStrength; half _CanopyCutout; half _ActorLighting; half _PlayerSilhouette; half _Translucency; half _HitRed; half _HitWhite; half _HitElem; half _HitElemAmt; CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a)
            {
                V v; float3 wp0 = TransformObjectToWorld(a.pos.xyz);
                a.pos.x += sin(_Time.y * 1.5 + wp0.x * 0.6 + wp0.z * 0.35) * _Sway * 0.025 * a.uv.y * a.uv.y;
                v.pos = TransformWorldToHClip(TransformObjectToWorld(a.pos.xyz)); v.uv = a.uv; return v;
            }
            half4 frag(V v) : SV_Target { clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv).a * _Color.a - _Cutoff); if (_CanopyCutout > 0.5h) EchoApplyCanopyCutoutFromDepth(v.pos); return 0; }
            ENDHLSL
        }
    }
}
