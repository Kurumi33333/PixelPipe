Shader "Echo/River"
{
    // Octopath Traveler II HD-2D Crystal Refractive Water, Jewel HDR Sun Glints, Waterfall Curtains & Plunge Foam (§465 + Direction 3).
    // _WaterMode = 0: River & Creek (submerged 36 px/m river-pebble & caustic mosaic, emerald-turquoise -> deep sapphire-teal absorption,
    //                 18 px/m pixel-diamond 1.85-2.65 HDR sun glints, additional point-light reflections, pixel-stepped shore & wake foam).
    // _WaterMode = 1: Scrolling 2-layer pixel-art waterfall curtains, fountain veils & ballistic water spouts.
    // _WaterMode = 2: Churning pixel-stepped plunge foam collars & crystal fountain basin discs.
    Properties
    {
        _Shallow ("Bed tint seen through the water", Color) = (0.88, 0.95, 0.86, 1)
        _Deep ("Deep colour", Color) = (0.02, 0.14, 0.22, 1)
        _Absorb ("Absorption per metre (r, g, b)", Color) = (2.25, 0.58, 0.32, 1)
        _DepthRange ("Depth range (m)", Float) = 1.6
        _Foam ("Foam", Color) = (0.95, 0.98, 1.0, 1)
        _FoamWidth ("Foam width (m)", Float) = 0.24
        _Flow ("Speed multiplier", Float) = 1
        _Sky ("Sky reflection overhead", Color) = (0.42, 0.58, 0.68, 1)
        _SkyLow ("Sky reflection at the horizon", Color) = (0.66, 0.74, 0.72, 1)
        _BankShade ("Bank and trees reflected near the shore", Color) = (0.06, 0.12, 0.11, 1)
        _Ripple ("Ripple strength", Float) = 0.12
        _Refract ("Refraction (needs the opaque texture)", Float) = 1
        _Murk ("Murk per metre of depth", Float) = 0.20

        // Waterfall & Fountain sub-mode properties (untouched by EchoLook.SyncMaterials)
        _WaterMode ("Water Mode (0=River, 1=Curtain/Jet, 2=Collar/Basin)", Float) = 0
        _AuxTex ("Pixel Water/Foam Aux Texture", 2D) = "white" {}
        _TintColor ("Waterfall / Basin Turquoise Tint", Color) = (0.24, 0.72, 0.82, 1)
        _CrestColor ("Waterfall Foam Crest Colour", Color) = (0.96, 0.99, 1.0, 1)
        _ScrollSpeed ("Downward Scroll Speed (m/s)", Float) = 2.8
        _CurtainAlpha ("Curtain / Collar Opacity", Float) = 0.85
        _GlintBoost ("HDR Sun Glint Multiplier", Float) = 1.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep, _Foam, _Sky, _SkyLow, _BankShade, _Absorb;
                half4 _TintColor, _CrestColor;
                float _DepthRange, _FoamWidth, _Flow, _Ripple, _Refract, _Murk;
                float _WaterMode, _ScrollSpeed, _CurtainAlpha, _GlintBoost;
            CBUFFER_END

            TEXTURE2D(_EchoWaterTex); float _EchoWaterSize, _EchoWaterOn;   // §426: wave simulation (EchoWaterSim)
            TEXTURE2D(_EchoRippleTex); SAMPLER(sampler_EchoRippleTex);      // seamless slope across, slope along, height, foam noise
            TEXTURE2D(_AuxTex); SAMPLER(sampler_AuxTex);                    // point-filtered procedural waterfall/fountain pixel sheet
            float4 _EchoRipples[12]; float _EchoRippleCount;                // EchoWaterLife: x, z, radius, strength

            struct A
            {
                float4 pos : POSITION;
                float3 nrm : NORMAL;
                float2 uv  : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                float4 tan : TANGENT;
            };

            struct V
            {
                float4 pos    : SV_POSITION;
                float2 uv     : TEXCOORD0;
                float3 wpos   : TEXCOORD1;
                float4 spos   : TEXCOORD2;
                float  fog    : TEXCOORD3;
                float2 stream : TEXCOORD4;
                float3 dir    : TEXCOORD5;
                float3 wnrm   : TEXCOORD6;
            };

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            V vert(A a)
            {
                V v;
                v.wpos = TransformObjectToWorld(a.pos.xyz);
                v.pos = TransformWorldToHClip(v.wpos);
                v.uv = a.uv;
                v.spos = ComputeScreenPos(v.pos);
                v.fog = ComputeFogFactor(v.pos.z);
                float3 nrmOS = dot(a.nrm, a.nrm) > 0.01 ? a.nrm : float3(0, 1, 0);
                v.wnrm = TransformObjectToWorldNormal(nrmOS);

                if (_WaterMode > 0.5)
                {
                    v.stream = a.uv2;
                    v.dir = a.tan.xyz;
                    return v;
                }

                // Fallback when -noriverflow is active or during the first second before EchoRiverFlow rebuilds the strip
                bool flow = dot(a.tan.xz, a.tan.xz) > 0.5 && a.uv2.x > 0.0;
                v.stream = flow ? a.uv2 : float2(0.85, 0.85);
                if (flow)
                {
                    float3 worldTan = TransformObjectToWorldDir(a.tan.xyz);
                    float2 flowDir = normalize(worldTan.xz + float2(0.0, -1e-5));
                    v.dir = float3(flowDir, a.tan.w);
                }
                else
                {
                    float scaleXZ = max(length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20)), 1.0);
                    v.uv = float2(v.uv.x * 14.0 * scaleXZ, v.uv.y * scaleXZ);
                    v.dir = float3(0, -1, 1);
                }
                return v;
            }

            // Continuous derivative-aware ripple layer for smooth refraction and broad specular sheen
            float4 Layer(float2 q, float metres, float travel, float t, float period)
            {
                float p0 = frac(t / period), p1 = frac(t / period + 0.5);
                float w0 = 1.0 - abs(1.0 - 2.0 * p0), w1 = 1.0 - w0;
                float jump0 = floor(t / period), jump1 = floor(t / period + 0.5);
                float2 a = float2(q.x, q.y - travel * p0 * period) / metres + jump0 * float2(0.37, 0.61);
                float2 b = float2(q.x, q.y - travel * p1 * period) / metres + jump1 * float2(0.71, 0.23) + 0.5;
                float4 sa = SAMPLE_TEXTURE2D(_EchoRippleTex, sampler_EchoRippleTex, a);
                float4 sb = SAMPLE_TEXTURE2D(_EchoRippleTex, sampler_EchoRippleTex, b);
                float keep = rsqrt(max(w0 * w0 + w1 * w1, 1e-4));
                float4 s = sa * w0 + sb * w1;
                s = float4((s.rgb - 0.5) * keep, 0.5 + (s.a - 0.5) * keep);
                return float4(s.rg * 6.0, s.b * 6.0, s.a);
            }

            // Mip-0 LOD ripple layer for floor()-snapped pixel-grid coordinates (prevents derivative seams on cell edges!)
            float4 LayerLod0(float2 q, float metres, float travel, float t, float period)
            {
                float p0 = frac(t / period), p1 = frac(t / period + 0.5);
                float w0 = 1.0 - abs(1.0 - 2.0 * p0), w1 = 1.0 - w0;
                float jump0 = floor(t / period), jump1 = floor(t / period + 0.5);
                float2 a = float2(q.x, q.y - travel * p0 * period) / metres + jump0 * float2(0.37, 0.61);
                float2 b = float2(q.x, q.y - travel * p1 * period) / metres + jump1 * float2(0.71, 0.23) + 0.5;
                float4 sa = SAMPLE_TEXTURE2D_LOD(_EchoRippleTex, sampler_EchoRippleTex, a, 0);
                float4 sb = SAMPLE_TEXTURE2D_LOD(_EchoRippleTex, sampler_EchoRippleTex, b, 0);
                float keep = rsqrt(max(w0 * w0 + w1 * w1, 1e-4));
                float4 s = sa * w0 + sb * w1;
                s = float4((s.rgb - 0.5) * keep, 0.5 + (s.a - 0.5) * keep);
                return float4(s.rg * 6.0, s.b * 6.0, s.a);
            }

            // Synthesizes a 36 px/m pixel-snapped submerged river-pebble & caustic mosaic for shallow/mid water (depth < 1.35m)
            void EvalPebbleAndCaustics(float2 bedXZ, float2 along, float2 across, float2 nXZ, float t, float3 sunDir,
                                       half3 sunCol, half sunlit, half3 ambCol, float snapKeep, out half3 pebbleLit, out half3 causticAdd)
            {
                float2 snapped = floor(bedXZ * 36.0) / 36.0;
                float2 p = lerp(bedXZ, snapped, snapKeep);

                // Stream-aligned coordinates so pebbles are subtly water-worn along the current
                float2 st = float2(dot(p, across) * 5.8, dot(p, along) * 4.6);
                float2 cell = floor(st);
                float2 f = frac(st);

                float d1 = 8.0, d2 = 8.0;
                float2 bestVec = 0;
                float2 bestId = 0;
                [unroll] for (int oy = -1; oy <= 1; oy++)
                {
                    [unroll] for (int ox = -1; ox <= 1; ox++)
                    {
                        float2 nb = float2(ox, oy);
                        float2 cid = cell + nb;
                        float2 rnd = Hash22(cid);
                        float2 pt = nb + 0.16 + 0.68 * rnd;
                        float2 diff = f - pt;
                        float d = dot(diff, diff);
                        if (d < d1)
                        {
                            d2 = d1;
                            d1 = d;
                            bestVec = diff;
                            bestId = rnd;
                        }
                        else if (d < d2)
                        {
                            d2 = d;
                        }
                    }
                }

                float border = sqrt(max(d2, 1e-5)) - sqrt(max(d1, 1e-5));
                half stoneMask = (half)smoothstep(0.035, 0.17, border);
                half dome = (half)saturate(1.0 - d1 * 1.65);

                // Mineral palette: warm sunlit amber-ochre, river jade/celadon, golden quartz, cool river slate
                half3 cAmber  = half3(0.74h, 0.52h, 0.30h);
                half3 cJade   = half3(0.28h, 0.56h, 0.47h);
                half3 cQuartz = half3(0.70h, 0.62h, 0.43h);
                half3 cSlate  = half3(0.35h, 0.45h, 0.52h);

                half3 stoneAlb;
                if (bestId.x < 0.36)      stoneAlb = lerp(cAmber, cQuartz, (half)(bestId.y * 0.7));
                else if (bestId.x < 0.68) stoneAlb = lerp(cJade, cAmber, (half)(bestId.y * 0.35));
                else if (bestId.x < 0.86) stoneAlb = lerp(cQuartz, cJade, (half)(bestId.y * 0.5));
                else                      stoneAlb = lerp(cSlate, cJade, (half)(bestId.y * 0.45));

                // Secondary fine pixel grit inside each stone
                half grit = (half)Hash21(floor(p * 36.0));
                stoneAlb *= lerp(0.90h, 1.10h, grit);

                // Sunward pebble bevel + dark wet interstitial sand crevice
                float2 stoneNrmXZ = bestVec.x * across + bestVec.y * along;
                half sunBevel = (half)saturate(0.55 - dot(stoneNrmXZ, sunDir.xz) * 0.95) * dome;
                half3 crevAlb = half3(0.16h, 0.22h, 0.22h);
                half3 baseAlb = lerp(crevAlb, stoneAlb * (0.82h + 0.28h * dome), stoneMask);

                half3 directSun = sunCol * (sunlit * (0.26h + 0.28h * sunBevel * stoneMask));
                pebbleLit = baseAlb * (ambCol * 0.95h + directSun);

                // Pixel-stepped refracted caustic light web dancing across shallow pebbles
                float2 c1 = p * 2.45 + float2(t * 0.26, -t * 0.38) + nXZ * 0.95;
                float2 c2 = float2(p.x * 1.95 - p.y * 1.85, p.x * 1.85 + p.y * 1.95) - float2(t * 0.29, t * 0.22) + nXZ * 0.75;
                float w1 = abs(frac(c1.x + sin(c1.y * 3.14159) * 0.34) - 0.5) * 2.0;
                float w2 = abs(frac(c2.y + cos(c2.x * 3.14159) * 0.34) - 0.5) * 2.0;
                float rawCaustic = pow(saturate(1.0 - min(w1, w2)), 3.4);
                half steppedCaustic = (half)(floor(rawCaustic * 4.0) / 4.0);
                causticAdd = sunCol * (sunlit * steppedCaustic * 0.26h);
            }

            // Shared waterfall curtain / fountain veil / plunge foam sub-modes (_WaterMode == 1 or 2)
            half4 FragWaterfallOrBasin(V v, bool map)
            {
                float3 camVec = GetCameraPositionWS() - v.wpos;
                float camDist = length(camVec);
                float3 vd = camVec / max(camDist, 1e-4);
                float t = _Time.y;

                Light sun = GetMainLight(TransformWorldToShadowCoord(v.wpos), v.wpos, half4(1, 1, 1, 1));
                half sunlit = map ? 1.0h : (half)sun.shadowAttenuation;
                half3 sunNorm = sun.color / max(1.0h, max(sun.color.r, max(sun.color.g, sun.color.b)));
                half sunStrength = saturate(max(sun.color.r, max(sun.color.g, sun.color.b)));
                half sunLuma = saturate(dot(sun.color, half3(0.33h, 0.34h, 0.33h)) / 1.75h);
                half3 amb = SampleSH(normalize(v.wnrm));

                half3 addDiff = 0;
                half3 addSpec = 0;
                #ifdef _ADDITIONAL_LIGHTS
                if (!map)
                {
                    uint addCnt = GetAdditionalLightsCount();
                    for (uint li = 0u; li < addCnt; ++li)
                    {
                        Light al = GetAdditionalLight(li, v.wpos, half4(1, 1, 1, 1));
                        half att = al.distanceAttenuation * al.shadowAttenuation;
                        if (att <= 0.0005h) continue;
                        addDiff += al.color * (att * 0.45h);
                        float3 ah = SafeNormalize(al.direction + vd);
                        addSpec += al.color * (att * pow(saturate(dot(normalize(v.wnrm), ah)), 36.0) * 0.85h);
                    }
                    addSpec = min(addSpec, half3(2.0h, 1.8h, 1.4h));
                }
                #endif

                // _WaterMode == 1: 2-Layer Scrolling Pixel-Art Water Curtain, Fountain Veils & Ballistic Spouts
                if (_WaterMode < 1.5)
                {
                    // v.uv.x = width in metres (or jet strand), v.uv.y = cumulative fall distance in metres
                    // v.stream.x: 0 = inner turquoise sheet, 1 = outer foam-streak & HDR glint sheet, 2 = ballistic fountain jet, 3 = radial veil
                    // v.stream.y: 0..1 normalized progress from top crest (0) to plunge foot (1)
                    float layerKind = v.stream.x;
                    float prog = saturate(v.stream.y);
                    bool isOuter = abs(layerKind - 1.0) < 0.4;
                    bool isJet = abs(layerKind - 2.0) < 0.4;
                    bool isVeil = layerKind > 2.5;

                    float pixRes = isJet ? 28.0 : 24.0;
                    float2 pUV = floor(v.uv * pixRes) / pixRes;
                    float speed = _ScrollSpeed * (isOuter ? 1.18 : 1.0);

                    float2 uvA = float2(pUV.x * 0.55 + (isOuter ? 0.37 : 0.0), pUV.y * 0.42 - t * speed * 0.42);
                    float2 uvB = float2(pUV.x * 1.15 + 0.19, pUV.y * 0.78 - t * speed * 0.98);
                    half4 sA = SAMPLE_TEXTURE2D_LOD(_AuxTex, sampler_AuxTex, uvA, 0);
                    half4 sB = SAMPLE_TEXTURE2D_LOD(_AuxTex, sampler_AuxTex, uvB, 0);

                    // Pixel-stepped vertical water streaks & frothy foam crests
                    half rawStreak = saturate(sA.r * 0.58h + sB.g * 0.52h);
                    half crestBand = (half)(1.0 - smoothstep(0.03, 0.24, prog)) * 0.55h;
                    half footSplash = (half)smoothstep(0.72, 0.98, prog) * 0.62h;
                    half foamAmt = saturate(rawStreak * (isOuter ? 1.05h : 0.68h) + crestBand + footSplash);
                    half steppedFoam = (half)(floor(foamAmt * 3.0 + 0.28) / 3.0);

                    // Lateral edge feathering in crisp pixel steps (veils wrap 360 deg seamlessly so no lateral cut)
                    half sideMask = 1.0h;
                    if (isJet)
                    {
                        float across = abs(frac(v.uv.x) * 2.0 - 1.0);
                        sideMask = (half)(1.0 - smoothstep(0.45, 0.96, across));
                    }
                    else if (!isVeil)
                    {
                        // v.dir.x carries 0..1 across curtain width -> pixel-stepped ragged water strands along both side edges!
                        float latDist = min(v.dir.x, 1.0 - v.dir.x);
                        float latFade = smoothstep(0.0, 0.14, latDist + (sA.b - 0.5) * 0.08);
                        float steppedLat = floor(latFade * 3.0 + 0.35) / 3.0;
                        float endFade = smoothstep(0.0, 0.035, prog) * (1.0 - smoothstep(0.92, 1.0, prog) * 0.30);
                        sideMask = (half)saturate(steppedLat * endFade);
                    }

                    // Lit turquoise-emerald body -> crisp white pixel foam streaks
                    half3 litScale = amb * 0.65h + lerp(half3(1, 1, 1), sunNorm, 0.28h) * (sunLuma * (0.45h + 0.62h * sunlit)) + addDiff;
                    half3 bodyCol = _TintColor.rgb * litScale;
                    half3 crestCol = _CrestColor.rgb * min(litScale * 1.06h, half3(0.98h, 0.98h, 0.97h));
                    half3 col = lerp(bodyCol, crestCol, steppedFoam);

                    // Pixel-snapped normal flutes + dancing HDR diamond sun glints on sunlit falling water!
                    float3 baseN = normalize(v.wnrm);
                    float3 rightAxis = SafeNormalize(cross(float3(0, 1, 0), baseN));
                    float flute = (sB.r - 0.5) * 1.35 + sin(pUV.x * 22.0 + sA.g * 4.0) * 0.38;
                    float dropBead = sin((pUV.y - t * speed * 1.05) * 26.0 + pUV.x * 13.0);
                    float3 wNrm = normalize(baseN + rightAxis * (flute * 0.45) + float3(0, dropBead * 0.42 + 0.28, 0));

                    float3 h = SafeNormalize(sun.direction + vd);
                    float ndh = saturate(dot(wNrm, h));
                    half broadSheen = map ? 0.0h : (half)(pow(ndh, 32.0) * 0.26) * sunlit;

                    // Crisp pixel glint beads on the lip and falling outer strands (1.9 - 2.55 HDR -> triggers Bloom!)
                    float2 gCell = frac(v.uv * pixRes) - 0.5;
                    half beadMask = (half)(1.0 - smoothstep(0.28, 0.50, abs(gCell.x) + abs(gCell.y)));
                    beadMask *= (half)(1.0 - smoothstep(55.0, 100.0, camDist));
                    half glintGate = step(0.66h, sB.a) * (isOuter || isJet || isVeil ? 1.0h : 0.45h);
                    half hdrGlint = map ? 0.0h : (half)pow(ndh, 72.0) * beadMask * glintGate * sunlit * (half)_GlintBoost;

                    col += broadSheen * sun.color * 0.45h + hdrGlint * 2.25h * sunNorm * sunStrength + addSpec;

                    // Soft intersection where curtain meets plunge rocks or river bed
                    half softDepth = 1.0h;
                    if (!map)
                    {
                        float2 suv = v.spos.xy / max(v.spos.w, 1e-5);
                        float scD = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                        float sfD = LinearEyeDepth(v.pos.z, _ZBufferParams);
                        softDepth = (half)saturate((scD - sfD) / 0.14 + 0.25);
                    }

                    half alpha = saturate((half)_CurtainAlpha * sideMask * (isOuter ? (0.28h + 0.72h * steppedFoam) : (0.68h + 0.32h * steppedFoam)) * softDepth);
                    if (isVeil || isJet) alpha *= (half)lerp(0.55, 1.0, sunLuma);
                    col = MixFog(col, v.fog);
                    return half4(col, alpha);
                }

                // _WaterMode == 2: Churning White Pixel-Foam Plunge Collar (stream.x < 0.5) & Fountain Crystal Basin (stream.x >= 0.5)
                bool isBasin = v.stream.x > 0.5;
                float2 localP = v.uv * 2.0 - 1.0;
                // Snap local disc UV to crisp pixel grid so concentric rings & foam lace are authentic pixel art
                float discGrid = isBasin ? 36.0 : 28.0;
                float2 pSnap = floor(localP * discGrid) / discGrid;
                float r = length(pSnap);
                float rSmooth = length(localP);
                half discMask = (half)(1.0 - smoothstep(0.84, 1.0, rSmooth));

                float ang = atan2(pSnap.y, pSnap.x);
                half4 nTex = SAMPLE_TEXTURE2D_LOD(_AuxTex, sampler_AuxTex, pSnap * 0.85 + float2(t * 0.14, -t * 0.19), 0);
                half4 nTex2 = SAMPLE_TEXTURE2D_LOD(_AuxTex, sampler_AuxTex, float2(ang * 0.6366, r * 1.4 - t * 0.65), 0);

                float ringAccum = 0.0;
                if (isBasin)
                {
                    // Fountain basin: expanding concentric pixel-foam rings radiating from veil landing (r = 0.64) & outer jets (r = 0.75)
                    const float landR = 0.64;
                    [unroll] for (int k = 0; k < 3; k++)
                    {
                        float ph = frac(t * 0.48 + k / 3.0);
                        float rrOut = landR + ph * 0.30;
                        float rrIn  = landR - ph * 0.28;
                        ringAccum += (1.0 - smoothstep(0.0, 0.032, abs(r - rrOut))) * (1.0 - ph);
                        ringAccum += (1.0 - smoothstep(0.0, 0.032, abs(r - rrIn))) * (1.0 - ph) * 0.75;
                    }
                    float impactBoil = exp(-pow((r - landR) * 11.5, 2.0)) * (0.45 + nTex2.r * 0.75);
                    float outerRim = smoothstep(0.82, 0.96, r) * (0.35 + nTex.g * 0.45);
                    ringAccum = saturate(ringAccum * (0.55 + nTex.r * 0.65) + impactBoil + outerRim * 0.45);
                }
                else
                {
                    // Waterfall plunge collar: turbulent white core boil (r < 0.38) + 3 expanding concentric pixel-foam rings!
                    float coreBoil = (1.0 - smoothstep(0.16, 0.52, r + (nTex2.g - 0.5) * 0.18)) * (0.65 + nTex2.r * 0.55);
                    [unroll] for (int k = 0; k < 3; k++)
                    {
                        float ph = frac(t * 0.68 + k / 3.0);
                        float rr = 0.24 + ph * 0.66 + (nTex2.b - 0.5) * 0.08;
                        float w = (1.0 - smoothstep(0.0, 0.055, abs(r - rr))) * (1.0 - ph);
                        ringAccum += w * smoothstep(0.28, 0.72, nTex.a + 0.22);
                    }
                    ringAccum = saturate(coreBoil + ringAccum * 0.95);
                }

                half steppedRing = (half)(floor(ringAccum * 3.0 + 0.26) / 3.0);
                half3 litScale = amb * 0.65h + lerp(half3(1, 1, 1), sunNorm, 0.25h) * (sunLuma * (0.46h + 0.58h * sunlit)) + addDiff;

                // Subtle caustic shimmer in the clear fountain basin between foam rings
                half basinCaustic = isBasin ? (half)(floor(pow(saturate(nTex.b * 0.6 + nTex2.a * 0.55), 2.4) * 3.0) / 3.0) * 0.24h * sunlit : 0.0h;
                half3 waterCol = _TintColor.rgb * litScale + sun.color * basinCaustic * 0.18h;
                half3 foamCol = _CrestColor.rgb * min(litScale * 1.04h, half3(0.97h, 0.98h, 0.97h));
                half3 col = lerp(waterCol, foamCol, steppedRing);

                // Pixel-snapped HDR sun sparkles across the agitated basin / plunge surface
                float2 wPix = floor(v.wpos.xz * 18.0) / 18.0;
                float2 cellF = frac(v.wpos.xz * 18.0) - 0.5;
                half dMask = (half)(1.0 - smoothstep(0.36, 0.52, abs(cellF.x) + abs(cellF.y)));
                float2 ripTilt = float2(sin(wPix.x * 19.0 + t * 3.4 + nTex.r * 5.0), cos(wPix.y * 19.0 - t * 2.9 + nTex.g * 5.0)) * 0.52;
                float3 nPix = normalize(float3(-ripTilt.x, 1.0, -ripTilt.y));
                float3 h = SafeNormalize(sun.direction + vd);
                half glint = map ? 0.0h : (half)pow(saturate(dot(nPix, h)), 120.0) * dMask * sunlit * (half)_GlintBoost;
                col += glint * 2.2h * sunNorm * sunStrength + addSpec;

                half alpha = isBasin
                    ? saturate(discMask * ((half)_CurtainAlpha + steppedRing * 0.32h))
                    : saturate(discMask * steppedRing * (half)_CurtainAlpha);
                col = MixFog(col, v.fog);
                return half4(col, alpha);
            }

            half4 frag(V v) : SV_Target
            {
                bool map = unity_OrthoParams.w > 0.5;   // top-down minimap ortho camera
                if (_WaterMode > 0.5)
                    return FragWaterfallOrBasin(v, map);

                float2 suv = v.spos.xy / max(v.spos.w, 1e-5);
                float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                float surf = LinearEyeDepth(v.pos.z, _ZBufferParams);
                float path = map ? _DepthRange * 0.55 : max(0.0, scene - surf);

                float3 camVec = GetCameraPositionWS() - v.wpos;
                float camDist = length(camVec);
                float3 vd = camVec / max(camDist, 1e-4);
                float depth = path * saturate(vd.y + 0.02);   // vertical water depth so shoreline stays invariant to camera pitch
                float speed = v.stream.x * _Flow, t = _Time.y;

                float2 q = v.uv;
                float drift = 0.30 + 0.75 * saturate(speed / 1.6);
                float4 big = Layer(q, 16.0, drift, t, 3.4);
                float4 small = Layer(q + 13.7, 6.2, drift * 1.28, t + 0.9, 2.2);
                float4 fine = Layer(q * 1.85 + 29.3, 3.5, drift * 1.45, t + 1.7, 1.65);
                float2 slope = big.rg * 0.56 + small.rg * 0.30 + fine.rg * 0.14;

                float2 along = normalize(v.dir.xy + float2(0.0, -1e-5));
                float2 across = float2(along.y, -along.x) * v.dir.z;
                float calm = 0.28 + 0.72 * saturate(speed / 0.85);
                float2 g = (across * slope.x + along * slope.y) * _Ripple * calm;

                // Pixel-snapped coordinate (28 px/m) for crisp shoreline & wake foam lace
                float snapKeep = 1.0 - smoothstep(44.0, 82.0, camDist);
                float2 wFoamPix = lerp(v.wpos.xz, floor(v.wpos.xz * 28.0) / 28.0, snapKeep);
                float2 qFoam = q + float2(dot(wFoamPix - v.wpos.xz, across), dot(wFoamPix - v.wpos.xz, along));
                float4 foamRip = LayerLod0(qFoam + 13.7, 5.4, drift * 1.18, t + 0.9, 2.2);

                // Things standing in the water (EchoWaterLife): downstream V-wakes and crisp pixel-lace collars round reeds, rocks & boats
                half ringFoam = 0;
                if (!map)
                {
                    for (int ri = 0; ri < (int)_EchoRippleCount; ri++)
                    {
                        float4 rp = _EchoRipples[ri];
                        float2 rel = v.wpos.xz - rp.xy;
                        float al = dot(rel, along), ac = dot(rel, float2(along.y, -along.x));
                        float d = max(length(float2(ac, al > 0.0 ? al * 0.40 : al * 1.15)) - rp.z, 0.0);
                        if (d > 3.6) continue;
                        float wave = sin(d * 9.5 - t * 3.4 + big.b * 1.4) * exp(-d * 1.15) * rp.w;
                        g += normalize(rel + 0.001) * wave * 0.075;

                        float2 relP = wFoamPix - rp.xy;
                        float alP = dot(relP, along), acP = dot(relP, float2(along.y, -along.x));
                        float dP = max(length(float2(acP, alP > 0.0 ? alP * 0.38 : alP * 1.15)) - rp.z, 0.0);
                        float collar = exp(-dP * dP * 13.0) * smoothstep(0.36, 0.72, foamRip.a + 0.20) * rp.w;
                        float wakeLace = saturate(sin(dP * 10.0 - t * 3.4 + big.b * 1.3)) * exp(-dP * 1.35) * smoothstep(0.46, 0.78, foamRip.a + 0.14) * rp.w * 0.55;
                        ringFoam = max(ringFoam, (half)max(collar * 0.92, wakeLace));
                    }
                }

                // §426: simulated waves (EchoWaterSim)
                float simH = 0.0; float2 sg = 0.0;
                if (_EchoWaterOn > 0.5 && !map)
                {
                    float2 wu = v.wpos.xz / _EchoWaterSize; float e = 1.0 / 512.0;
                    simH = SAMPLE_TEXTURE2D_LOD(_EchoWaterTex, sampler_LinearRepeat, wu, 0).r;
                    sg = float2(SAMPLE_TEXTURE2D_LOD(_EchoWaterTex, sampler_LinearRepeat, wu + float2(e, 0), 0).r - SAMPLE_TEXTURE2D_LOD(_EchoWaterTex, sampler_LinearRepeat, wu - float2(e, 0), 0).r,
                                SAMPLE_TEXTURE2D_LOD(_EchoWaterTex, sampler_LinearRepeat, wu + float2(0, e), 0).r - SAMPLE_TEXTURE2D_LOD(_EchoWaterTex, sampler_LinearRepeat, wu - float2(0, e), 0).r) * 30.0;
                }
                float3 n = normalize(float3(-g.x - sg.x, 1.0, -g.y - sg.y));

                Light sun = GetMainLight(TransformWorldToShadowCoord(v.wpos), v.wpos, half4(1, 1, 1, 1));
                half sunlit = map ? 1.0h : (half)sun.shadowAttenuation;
                half3 sunNorm = sun.color / max(1.0h, max(sun.color.r, max(sun.color.g, sun.color.b)));
                half sunStrength = saturate(max(sun.color.r, max(sun.color.g, sun.color.b)));
                half sunLuma = saturate(dot(sun.color, half3(0.33h, 0.34h, 0.33h)) / 1.75h);
                half3 ambSky = SampleSH(half3(0, 1, 0));

                // ------------------------------------------------------------------
                // 2.2: Pixel-Snapped (18 px/m) Wavelet Normal & Additional Point Lights
                // ------------------------------------------------------------------
                float2 pixCoord = v.wpos.xz * 18.0;
                float2 wpPix = floor(pixCoord) / 18.0;
                float2 cellF = frac(pixCoord) - 0.5;
                float pixFW = clamp(fwidth(pixCoord.x) + fwidth(pixCoord.y), 0.04, 1.2);
                half diamondMask = (half)(1.0 - smoothstep(0.45 - pixFW * 0.22, 0.53 + pixFW * 0.22, abs(cellF.x) + abs(cellF.y)));
                diamondMask *= (half)(1.0 - smoothstep(58.0, 108.0, camDist));

                float2 qPix = q + float2(dot(wpPix - v.wpos.xz, across), dot(wpPix - v.wpos.xz, along));
                float4 pixRip = LayerLod0(qPix * 1.35 + 7.3, 4.4, drift * 1.35, t + 0.4, 1.9);
                float2 capPhase = wpPix * 11.5 + along * (t * (1.55 + speed * 0.65)) + pixRip.rg * 0.55;
                float2 capFacet = float2(sin(capPhase.x * 2.7 + capPhase.y * 1.3 + t * 2.8),
                                         cos(capPhase.y * 2.5 - capPhase.x * 1.4 - t * 2.3));
                float2 gPix = (across * pixRip.x + along * pixRip.y) * (0.14 * calm) + capFacet * (0.16 * calm) + sg * 0.85;
                float3 nPix = normalize(float3(-gPix.x, 1.0, -gPix.y));
                float3 nSpecBroad = normalize(float3(-(g.x * 2.15 + sg.x), 1.0, -(g.y * 2.15 + sg.y)));

                half3 addWaterBody = 0;
                half3 addWaterSpec = 0;
                #ifdef _ADDITIONAL_LIGHTS
                if (!map)
                {
                    uint addLightCount = GetAdditionalLightsCount();
                    for (uint li = 0u; li < addLightCount; ++li)
                    {
                        Light al = GetAdditionalLight(li, v.wpos, half4(1, 1, 1, 1));
                        half atten = al.distanceAttenuation * al.shadowAttenuation;
                        if (atten <= 0.0005h) continue;
                        addWaterBody += al.color * (atten * saturate(al.direction.y * 0.5 + 0.5) * 0.24h);
                        float3 ah = SafeNormalize(al.direction + vd);
                        float andh = saturate(dot(nSpecBroad, ah));
                        float andhPix = saturate(dot(nPix, ah));
                        half aBroad = (half)pow(andh, 28.0) * 0.36h;
                        half aGlint = (half)pow(andhPix, 160.0) * 0.65h * diamondMask;
                        addWaterSpec += al.color * (atten * (aBroad + aGlint));
                    }
                    addWaterSpec = min(addWaterSpec, half3(2.4h, 2.1h, 1.6h));
                }
                #endif

                // ------------------------------------------------------------------
                // 2.1: Crisp 36 px/m Submerged Pebble Mosaic & OT2 Crystal Depth Gradient
                // ------------------------------------------------------------------
                half3 bed = _Shallow.rgb * 0.35h;
                if (_Refract > 0.5 && !map)
                {
                    float2 ruv = suv + n.xz * (0.048 * saturate(depth / 0.45));
                    if (LinearEyeDepth(SampleSceneDepth(ruv), _ZBufferParams) < surf) ruv = suv;
                    half3 sceneRgb = SampleSceneColor(ruv);
                    // Neutralize flat olive sand muddiness while preserving submerged rock/bridge shadows
                    half sceneLum = dot(sceneRgb, half3(0.30h, 0.50h, 0.20h));
                    half3 cleanScene = lerp(sceneRgb, half3(sceneLum * 0.90h, sceneLum * 0.98h, sceneLum * 0.96h), 0.45h);
                    bed = cleanScene * _Shallow.rgb;

                    if (depth < 1.38)
                    {
                        float2 bedXZ = v.wpos.xz + n.xz * min(depth, 1.15) * 0.32;
                        half3 pebbleLit, causticAdd;
                        EvalPebbleAndCaustics(bedXZ, along, across, n.xz, t, sun.direction,
                                              sun.color, sunlit, ambSky + addWaterBody, snapKeep, pebbleLit, causticAdd);
                        half pebbleFade = (1.0h - (half)smoothstep(0.42, 1.35, depth)) * (half)smoothstep(0.015, 0.10, depth);
                        // Modulate synthesized pebbles lightly by scene shadow ratio so shore/tree shadows ground the bed seamlessly
                        half sceneShadowMod = saturate(sceneLum * 1.35h + 0.32h);
                        half3 richBed = lerp(bed, pebbleLit * sceneShadowMod, 0.68h) + causticAdd;
                        bed = lerp(bed, richBed, pebbleFade);
                    }
                }
                else if (map)
                {
                    bed = half3(0.14h, 0.46h, 0.50h);
                }

                // True crystal spectral absorption: absorbs warm red quickly, transmitting vibrant emerald-turquoise -> deep sapphire-teal
                half3 crystalAbsorb = half3(max(_Absorb.r, 2.25h), min(_Absorb.g, 0.56h), min(_Absorb.b * 0.40h, 0.30h));
                half3 T = exp(-max(path, 0.02) * crystalAbsorb);

                half deepMix = (half)smoothstep(0.24, 1.30, depth);
                half3 midEmerald   = half3(0.032h, 0.255h, 0.275h); // luminous OT2 emerald-turquoise
                half3 deepSapphire = half3(0.015h, 0.095h, 0.185h); // rich deep sapphire-teal
                half3 bodyHue = lerp(midEmerald, deepSapphire, deepMix);
                half3 bodyLight = ambSky * 0.58h + lerp(half3(1, 1, 1), sunNorm, 0.30h) * (sunLuma * (0.42h + 0.72h * sunlit)) + addWaterBody;
                half3 scatter = bodyHue * bodyLight;

                half3 col = bed * T + scatter * (1.0h - T);
                col = lerp(col, scatter, saturate(depth * _Murk * 0.38));

                // Sky & cool bank Fresnel reflection
                half fres = map ? 0.0h : (half)saturate(0.02 + 0.40 * pow(1.0 - saturate(dot(normalize(float3(n.x * 0.45, n.y, n.z * 0.45)), vd)), 3.0));
                float3 rd = reflect(-vd, n);
                half3 sky = lerp(_SkyLow.rgb, _Sky.rgb, saturate(rd.y * 1.3));
                half3 coolBank = lerp(_BankShade.rgb, half3(0.04h, 0.11h, 0.13h), 0.55h);
                sky = lerp(coolBank, sky, smoothstep(0.0, 0.36, v.stream.y));
                half3 reflLight = ambSky * 0.45h + lerp(half3(1, 1, 1), sunNorm, 0.45h) * (0.35h + 0.65h * sunLuma);
                col = lerp(col, sky * reflLight, fres);

                // ------------------------------------------------------------------
                // 2.3: Crisp Pixel-Stepped Shoreline & Wake Foam (no grey paint-smear lines!)
                // ------------------------------------------------------------------
                float shoreW = max(_FoamWidth, 0.24);
                float lap = sin(t * 1.25 + qFoam.y * 0.65 + big.b * 0.85) * 0.028;
                half fd = (map || path <= 0.001) ? 0.0h : (half)saturate(1.0 - (depth + lap) / shoreW);
                half contactLip = smoothstep(0.68h, 0.92h, fd);
                half laceBand = smoothstep(0.52h, 0.82h, (half)foamRip.a + fd * 0.58h) * fd;
                half shoreFoam = max(contactLip * 0.92h, laceBand * 0.78h);
                half simFoam = map ? 0.0h : (half)(smoothstep(0.07, 0.20, abs(simH)) * 0.55 * saturate(depth / 0.15));

                half rawFoam = saturate(max(max(shoreFoam, ringFoam), simFoam));
                half foam = (half)(floor(rawFoam * 3.0 + 0.28) / 3.0);

                half3 foamLight = ambSky * 0.62h + lerp(half3(1, 1, 1), sunNorm, 0.24h) * (sunLuma * (0.48h + 0.56h * sunlit)) + addWaterBody * 0.65h;
                half3 foamCol = _Foam.rgb * min(foamLight, half3(0.97h, 0.98h, 0.98h));
                col = lerp(col, foamCol, foam);

                // ------------------------------------------------------------------
                // 2.2: Two-Layer HD-2D Sun Specular (Silky Sheen + 1.85-2.65 HDR Diamond Glints)
                // ------------------------------------------------------------------
                float3 h = SafeNormalize(sun.direction + vd);
                float ndh = saturate(dot(nSpecBroad, h));
                float ndh_pix = saturate(dot(nPix, h));

                // Layer A: Silky broad golden sheen
                half3 specBroad = map ? 0 : (half)(pow(ndh, 42.0) * 0.26) * sun.color * sunlit;
                // Layer B: Sparse gentle sun glints (gated so water reads crystal-clear instead of noisy white speckles)
                half sparseGate = (half)step(0.76, Hash21(floor(pixCoord)));
                half glintMask = map ? 0.0h : (half)pow(ndh_pix, 280.0) * diamondMask * sparseGate * sunlit * (1.0h - foam * 0.75h) * (half)_GlintBoost;
                half3 specGlint = glintMask * 0.85h * sunNorm * sunStrength;

                col += specBroad + specGlint + addWaterSpec;

                col = MixFog(col, v.fog);
                half alpha = map ? 0.95h : saturate((half)(path / 0.10) + foam);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
