Shader "Echo/Haze"
{
    Properties
    {
        _SunDir ("Sun Direction", Vector) = (0.541, 0.588, 0.601, 0)
        _HazeColor ("Haze Color", Color) = (0.85, 0.77, 0.62, 1)
        _NearStart ("Haze Near Start Distance", Float) = 20.0
        _Density ("Haze Density", Float) = 0.0078
        _Scatter ("Mie Scatter", Float) = 0.85
        _Dapple ("Canopy dapple strength", Float) = 0.0
        _EdgeLight ("Convex edge light", Float) = 0.20
        _BaseAO ("Surface base occlusion", Float) = 0.0
        _DappleScale ("Canopy dapple size (world units)", Float) = 5
        _Masonry ("Stone course on low walls", Float) = 0.0
        _Grime ("Wall grime and moss", Float) = 0.0
        _FarColor ("Far haze colour (aerial perspective)", Color) = (0.62, 0.70, 0.84, 1)
        _FarMix ("Far haze cool mix", Float) = 0.72
        _Facade ("Facade timber, plaster speckle and bounce light", Float) = 0.0
        _Ridge ("Sky ridge silhouettes", Float) = 0.0
        _GrassVar ("Meadow patches and wildflowers", Float) = 0.22
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        Pass
        {
            Name "EchoHaze"
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #pragma vertex Vert
            #pragma fragment Frag

            float3 _SunDir;
            float4 _HazeColor;
            float _NearStart, _Density, _Scatter, _Dapple, _DappleScale, _Masonry, _Grime, _FarMix, _GrassVar, _Facade, _Ridge;
            float _EdgeLight, _BaseAO;
            float4 _FarColor;

            // Wrap coordinates into [0, 64) before sin() so large/negative world positions (e.g. BattleStage at x = -750) never lose precision or NaN.
            float H21(float2 p)
            {
                p = p - floor(p * (1.0 / 64.0)) * 64.0;
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }
            float VNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(H21(i), H21(i + float2(1.0, 0.0)), f.x), lerp(H21(i + float2(0.0, 1.0)), H21(i + 1.0), f.x), f.y);
            }

            float IsSkyDepth(float depth)
            {
                #if UNITY_REVERSED_Z
                return depth <= 0.00001 ? 1.0 : 0.0;
                #else
                return depth >= 0.99999 ? 1.0 : 0.0;
                #endif
            }

            float3 WorldAt(float2 uv, out float valid)
            {
                uv = saturate(uv);
                float depth = SampleSceneDepth(uv);
                valid = 1.0 - IsSkyDepth(depth);
                return ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
            }

            float3 SurfaceNormal(float3 vertical, float3 horizontal, float3 position)
            {
                float3 normal = cross(vertical, horizontal);
                normal *= rsqrt(max(dot(normal, normal), 1e-8));
                if (dot(normal, _WorldSpaceCameraPos - position) < 0.0) normal = -normal;
                return normal;
            }

            float ConvexEdge(float3 center, float3 centerNormal, float3 neighbor, float3 neighborNormal)
            {
                float normalChange = 1.0 - saturate(dot(centerNormal, neighborNormal));
                float crease = smoothstep(0.18, 0.42, normalChange);
                float frontSide = dot(center - neighbor, neighborNormal) / max(length(center - neighbor), 0.001);
                return crease * smoothstep(0.01, 0.18, frontSide);
            }

            float WallContact(float valid, float3 samplePos, float3 sampleNormal, float3 centerPos)
            {
                float normalValid = step(0.5, dot(sampleNormal, sampleNormal));
                float vertical = 1.0 - smoothstep(0.25, 0.55, abs(sampleNormal.y));
                float higher = smoothstep(0.0, 0.12, samplePos.y - centerPos.y);
                float horizontalDistance = length(samplePos.xz - centerPos.xz);
                float nearSurface = 1.0 - smoothstep(0.15, 0.6, horizontalDistance);
                return valid * normalValid * vertical * higher * nearSurface;
            }

            float GroundContact(float valid, float3 samplePos, float3 sampleNormal, float3 centerPos)
            {
                float normalValid = step(0.5, dot(sampleNormal, sampleNormal));
                float groundFacing = smoothstep(0.55, 0.9, sampleNormal.y);
                float lower = smoothstep(0.0, 0.04, centerPos.y - samplePos.y);
                float aboveGround = 1.0 - smoothstep(0.02, 0.4, centerPos.y - samplePos.y);
                float horizontalDistance = length(samplePos.xz - centerPos.xz);
                float nearSurface = 1.0 - smoothstep(0.08, 0.4, horizontalDistance);
                return valid * normalValid * groundFacing * lower * aboveGround * nearSurface;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.texcoord;
                float rawDepth = SampleSceneDepth(uv);
                bool sky = rawDepth <= 0.00001;
                #if !UNITY_REVERSED_Z
                sky = rawDepth >= 0.99999;
                #endif

                // Strictly camera-relative ray & distance so both Valley (0,0,0) and BattleStage (x = -750) render identically.
                float3 worldPos = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float3 ray = worldPos - _WorldSpaceCameraPos;
                float rawDist = max(length(ray), 0.001);
                float3 viewDir = ray / rawDist;
                float distanceToPixel = sky ? 190.0 : min(rawDist, 260.0);

                // Camera-relative elevation keeps valley basins softly pooled while ensuring tall BattleStage / mountain ridges still receive rich haze.
                float relHeight = sky ? 0.0 : (worldPos.y - (_WorldSpaceCameraPos.y - 6.0));
                float heightDensity = clamp(exp(-max(0.0, relHeight) * 0.020), 0.62, 1.15);
                float effectiveDist = max(0.0, distanceToPixel - max(0.0, _NearStart));
                float fogAmount = saturate(1.0 - exp(-effectiveDist * max(0.0, _Density) * heightDensity));
                if (sky)
                {
                    // Softly blend horizon sky into aerial mist while preserving clear upper sky.
                    float horizonMask = saturate(1.0 - max(0.0, viewDir.y) * 3.6);
                    fogAmount *= horizonMask * 0.72;
                }

                float3 sunDirNorm = dot(_SunDir, _SunDir) > 1e-6 ? normalize(_SunDir) : float3(0.541, 0.588, 0.601);
                float sunAlignment = saturate(dot(viewDir, sunDirNorm));
                float mie = pow(saturate((sunAlignment - 0.10) / 0.90), 3.2);

                half4 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float2 texel = _BlitTexture_TexelSize.xy;
                float validUL = 0, validU = 0, validUR = 0, validL = 0, validR = 0, validDL = 0, validD = 0, validDR = 0;
                float3 pUL = 0, pU = 0, pUR = 0, pL = 0, pR = 0, pDL = 0, pD = 0, pDR = 0;
                float3 nrm = float3(0, 1, 0);
                if (!sky)
                {
                    pUL = WorldAt(uv + texel * float2(-1, 1), validUL);
                    pU  = WorldAt(uv + texel * float2( 0, 1), validU);
                    pUR = WorldAt(uv + texel * float2( 1, 1), validUR);
                    pL  = WorldAt(uv + texel * float2(-1, 0), validL);
                    pR  = WorldAt(uv + texel * float2( 1, 0), validR);
                    pDL = WorldAt(uv + texel * float2(-1,-1), validDL);
                    pD  = WorldAt(uv + texel * float2( 0,-1), validD);
                    pDR = WorldAt(uv + texel * float2( 1,-1), validDR);

                    float3 dx = validR > 0 ? pR - worldPos : 0;
                    if (validL > 0 && (validR <= 0 || length(worldPos - pL) < length(pR - worldPos))) dx = worldPos - pL;
                    float3 dy = validU > 0 ? pU - worldPos : 0;
                    if (validD > 0 && (validU <= 0 || length(worldPos - pD) < length(pU - worldPos))) dy = worldPos - pD;
                    nrm = SurfaceNormal(dy, dx, worldPos);
                }

                float surfaceFade80 = saturate((80.0 - distanceToPixel) / 20.0);
                if (!sky && _Dapple > 0.001)
                {
                    float2 dp = worldPos.xz / max(0.5, _DappleScale);
                    float leaf = VNoise(dp) * 0.6 + VNoise(dp * 2.3 + 17.0) * 0.4;
                    float dap = _Dapple * smoothstep(0.42, 0.74, leaf) * saturate(abs(nrm.y) * 3.0 - 1.5) * surfaceFade80;
                    scene.rgb *= lerp(half3(1.0, 1.0, 1.0), half3(0.62, 0.7, 0.8), saturate(dap * 2.5));
                }

                if (!sky && (_Masonry > 0.001 || _Grime > 0.001 || _Facade > 0.001))
                {
                    float vert = saturate(1.0 - abs(nrm.y) * 3.0);
                    float along = worldPos.x * 0.8 + worldPos.z * 0.6;
                    if (_Masonry > 0.001)
                    {
                        float2 mp = floor(float2(along, worldPos.y) / 0.06) * 0.06;
                        float row = floor(mp.y / 0.2), col = mp.x / 0.46 + row * 0.37;
                        float mortar = (frac(col) < 0.07 || frac(mp.y / 0.2) < 0.12) ? 1.0 : 0.0;
                        float tone = H21(float2(floor(col), row)) - 0.5;
                        float low = smoothstep(1.5, 1.1, worldPos.y);
                        scene.rgb *= 1.0 + vert * low * _Masonry * (mortar > 0.0 ? -0.5 : tone * 0.55);
                    }
                    if (_Grime > 0.001)
                    {
                        float mossN = VNoise(floor(float2(along, worldPos.y) / 0.12) * 0.5);
                        scene.rgb *= 1.0 - vert * _Grime * 0.3 * saturate(1.0 - worldPos.y / 3.0);
                        scene.rgb = lerp(scene.rgb, scene.rgb * half3(0.78, 1.0, 0.66), vert * _Grime * smoothstep(0.35, 0.8, mossN) * smoothstep(1.2, 0.0, worldPos.y));
                    }
                    if (_Facade > 0.001)
                    {
                        float fz = vert * smoothstep(1.2, 1.6, worldPos.y) * smoothstep(7.0, 5.5, worldPos.y) * _Facade;
                        float stud = (frac(along / 1.15) < 0.075 ? 1.0 : 0.0) + (frac(worldPos.y / 2.4) < 0.07 ? 1.0 : 0.0);
                        float speck = H21(floor(float2(along, worldPos.y) / 0.07) + 11.0);
                        scene.rgb *= 1.0 - fz * 0.35 * saturate(stud);
                        scene.rgb *= 1.0 + fz * (speck > 0.9 ? 0.22 : (speck < 0.08 ? -0.18 : 0.0));
                        scene.rgb += fz * 0.035 * half3(0.9, 0.62, 0.45);
                    }
                }

                if (!sky && _GrassVar > 0.001)
                {
                    float grassM = smoothstep(0.0, 0.07, scene.g - max(scene.r, scene.b) * 0.9) * saturate(abs(nrm.y) * 3.0 - 1.5);
                    float2 gp = worldPos.xz;
                    float patch = VNoise(floor(gp / 0.18) * 0.18 / 7.0) * 0.65 + VNoise(floor(gp / 0.18) * 0.18 / 2.2 + 9.0) * 0.35;
                    scene.rgb *= 1.0 + _GrassVar * grassM * (patch - 0.5) * 0.55;
                    scene.rgb = lerp(scene.rgb, scene.rgb * half3(0.86, 0.92, 1.06), _GrassVar * grassM * smoothstep(0.55, 0.75, VNoise(gp / 9.0 + 31.0)) * 0.35);
                }

                if (!sky)
                {
                    if (_EdgeLight > 0.001)
                    {
                        float3 nL = SurfaceNormal(pUL - pDL, worldPos - pL, pL);
                        float3 nR = SurfaceNormal(pUR - pDR, pR - worldPos, pR);
                        float3 nU = SurfaceNormal(pU - worldPos, pUR - pUL, pU);
                        float3 nD = SurfaceNormal(worldPos - pD, pDR - pDL, pD);
                        float edge = 0.0;
                        if (validL > 0 && validUL > 0 && validDL > 0) edge = max(edge, ConvexEdge(worldPos, nrm, pL, nL));
                        if (validR > 0 && validUR > 0 && validDR > 0) edge = max(edge, ConvexEdge(worldPos, nrm, pR, nR));
                        if (validU > 0 && validUL > 0 && validUR > 0) edge = max(edge, ConvexEdge(worldPos, nrm, pU, nU));
                        if (validD > 0 && validDL > 0 && validDR > 0) edge = max(edge, ConvexEdge(worldPos, nrm, pD, nD));
                        float edgeFade = saturate(1.0 - distanceToPixel / 60.0);
                        float litSide = saturate(dot(nrm, sunDirNorm) + 0.2);
                        scene.rgb += _EdgeLight * edge * edgeFade * litSide * half3(1.0, 0.9, 0.74);
                    }

                    if (_BaseAO > 0.001 && surfaceFade80 > 0.0)
                    {
                        float2 aoStep = texel * 6.0;
                        float validAUL, validAU, validAUR, validAL, validAR, validADL, validAD, validADR;
                        float3 aUL = WorldAt(uv + aoStep * float2(-1, 1), validAUL);
                        float3 aU = WorldAt(uv + aoStep * float2(0, 1), validAU);
                        float3 aUR = WorldAt(uv + aoStep * float2(1, 1), validAUR);
                        float3 aL = WorldAt(uv + aoStep * float2(-1, 0), validAL);
                        float3 aR = WorldAt(uv + aoStep * float2(1, 0), validAR);
                        float3 aDL = WorldAt(uv + aoStep * float2(-1, -1), validADL);
                        float3 aD = WorldAt(uv + aoStep * float2(0, -1), validAD);
                        float3 aDR = WorldAt(uv + aoStep * float2(1, -1), validADR);
                        float3 anL = SurfaceNormal(aUL - aDL, worldPos - aL, aL);
                        float3 anR = SurfaceNormal(aUR - aDR, aR - worldPos, aR);
                        float3 anU = SurfaceNormal(aU - worldPos, aUR - aUL, aU);
                        float3 anD = SurfaceNormal(worldPos - aD, aDR - aDL, aD);
                        float wallAO = max(max(WallContact(validAL * validAUL * validADL, aL, anL, worldPos), WallContact(validAR * validAUR * validADR, aR, anR, worldPos)), max(WallContact(validAU * validAUL * validAUR, aU, anU, worldPos), WallContact(validAD * validADL * validADR, aD, anD, worldPos)));
                        float groundAO = max(max(GroundContact(validAL * validAUL * validADL, aL, anL, worldPos), GroundContact(validAR * validAUR * validADR, aR, anR, worldPos)), max(GroundContact(validAU * validAUL * validAUR, aU, anU, worldPos), GroundContact(validAD * validADL * validADR, aD, anD, worldPos)));
                        float upFacing = smoothstep(0.45, 0.85, nrm.y);
                        float verticalFacing = 1.0 - smoothstep(0.25, 0.6, abs(nrm.y));
                        float baseAO = max(upFacing * wallAO, verticalFacing * groundAO);
                        scene.rgb *= 1.0 - saturate(_BaseAO) * baseAO * surfaceFade80;
                    }
                }

                // Aerial perspective: warm golden-sand/amber near mist blending into cool misty slate-blue far horizon haze, warmed toward the sun by Mie scatter.
                float farK = saturate((distanceToPixel - 32.0) / 115.0) * saturate(_FarMix) * (1.0 - mie * 0.72);
                half3 hazeCol = lerp(_HazeColor.rgb, _FarColor.rgb, farK);
                half3 haze = lerp(scene.rgb, hazeCol, fogAmount);

                if (sky && _Ridge > 0.001)
                {
                    float az = atan2(viewDir.x, viewDir.z) * 8.0; float el = viewDir.y;
                    float h1 = 0.06 + 0.05 * VNoise(float2(floor(az * 6) / 6, 3.0)) + 0.03 * VNoise(float2(floor(az * 20) / 20 * 3, 8.0));
                    float h2 = 0.02 + 0.04 * VNoise(float2(floor(az * 6) / 6 + 40.0, 5.0)) + 0.025 * VNoise(float2(floor(az * 20) / 20 * 3 + 40.0, 2.0));
                    if (el < h2 && el > -0.05) haze = lerp(haze, half3(0.46, 0.52, 0.68), _Ridge * 0.45);
                    else if (el < h1 && el > -0.05) haze = lerp(haze, half3(0.56, 0.62, 0.76), _Ridge * 0.35);
                }

                // Warm golden-amber forward Mie scatter across misty depths.
                haze += half3(1.0, 0.78, 0.48) * (mie * _Scatter * fogAmount * 0.46);
                return half4(haze, scene.a);
            }
            ENDHLSL
        }
    }
}
