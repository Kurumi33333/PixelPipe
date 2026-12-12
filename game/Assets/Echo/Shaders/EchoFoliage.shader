Shader "Echo/Foliage"
{
    // Leaf / needle cards for the procedural trees: alpha-clipped, double sided. The vertex normal is the card's *canopy* normal (pointing
    // away from the crown's centre), so a crown of flat cards shades like one round volume; vertex colour rgb = tint + baked inner shade,
    // alpha = wind phase. Sun shadows are cast and received; lamps add light; a little sun is let through backlit leaves.
    Properties
    {
        _Dither ("Fade (1 solid, 0 gone; set per renderer by EchoNearFade)", Range(0, 1)) = 1
        _MainTex ("Leaves", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Wind ("Wind amplitude", Float) = 0.1
        _PixelLevels ("Pixel Levels", Float) = 9
        _Soft ("Filter the leaf texture (0 = point)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Echo/Shaders/EchoCutout.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial) half4 _Tint; float _Wind, _PixelLevels, _Soft, _Dither; CBUFFER_END
        half4 LeafTex(float2 uv) { return _Soft > 0.5 ? SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv) : SAMPLE_TEXTURE2D(_MainTex, sampler_PointClamp, uv); }
        struct A { float4 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; half4 col : COLOR; };
        float3 Sway(float3 w, float3 objPos, half phase)
        {
            float k = saturate(objPos.y * 0.1);   // the crown moves, the foot does not
            float s = sin(_Time.y * 1.1 + w.x * 0.21 + w.z * 0.17 + phase * 6.28) + 0.5 * sin(_Time.y * 2.3 + phase * 12.0 + w.x * 0.6);
            return w + float3(0.8, 0.15 * s, 0.4) * s * _Wind * k;
        }
        ENDHLSL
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
            #pragma multi_compile_fog
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 wpos : TEXCOORD1; float3 nrm : TEXCOORD2; half4 col : COLOR; float fog : TEXCOORD3; };
            V vert(A a)
            {
                V v; float3 w = Sway(TransformObjectToWorld(a.pos.xyz), a.pos.xyz, a.col.a);
                v.wpos = w; v.pos = TransformWorldToHClip(w); v.uv = a.uv; v.col = a.col; v.nrm = TransformObjectToWorldNormal(a.nrm); v.fog = ComputeFogFactor(v.pos.z); return v;
            }
            half4 frag(V v) : SV_Target
            {
                half4 t = LeafTex(v.uv); clip(t.a - 0.5);
                clip(_Dither - EchoBayer4(v.pos.xy) - 0.001);   // §509: EchoNearFade fades a crown out through this instead of switching it off
                if (EchoCanopyCutoutDebugPixel(-TransformWorldToView(v.wpos).z, v.pos))
                    return half4(1, 0, 1, 1);
                EchoApplyCanopyCutout(v.wpos, v.pos);
                half3 n = normalize(v.nrm);
                // Ground & inner-crown AO contrast curve from baked clump vertex colour (recesses inner gaps, keeps outer clumps bright)
                half3 crownAO = saturate(pow(max(v.col.rgb, 0.001h), 1.45h) * 1.08h);
                half aoScalar = dot(crownAO, half3(0.333h, 0.334h, 0.333h));
                half3 albedo = t.rgb * crownAO * _Tint.rgb;
                Light sun = GetMainLight(TransformWorldToShadowCoord(v.wpos), v.wpos, half4(1, 1, 1, 1));
                half ndl = dot(n, sun.direction);
                // Rich 3-tier HD-2D canopy volume: 0.14 in deep shadow underside up to 1.05 on sunlit crown tops
                half wrap = lerp(0.14h, 1.05h, smoothstep(-0.32h, 0.68h, ndl));
                half3 view = normalize(v.wpos - _WorldSpaceCameraPos);
                half back = pow(saturate(dot(-sun.direction, view)), 4.0h) * 0.28h * saturate(0.35h + aoScalar);
                half3 topWarmth = sun.color * (pow(saturate(ndl), 2.2h) * 0.22h) * half3(1.15h, 1.05h, 0.72h);
                half3 lit = SampleSH(n) * lerp(0.48h, 1.0h, aoScalar) + sun.color * sun.shadowAttenuation * (wrap + back) + topWarmth * sun.shadowAttenuation;
                #ifdef _ADDITIONAL_LIGHTS
                uint cnt = GetAdditionalLightsCount();
                for (uint i = 0; i < cnt; i++) { Light l = GetAdditionalLight(i, v.wpos); lit += l.color * l.distanceAttenuation * (0.28h + 0.72h * saturate(dot(n, l.direction))); }
                #endif
                half3 finalColor = MixFog(albedo * lit, v.fog);
                half3 gammaColor;
                #if defined(UNITY_COLORSPACE_GAMMA)
                gammaColor = saturate(finalColor);
                #else
                gammaColor = LinearToSRGB(saturate(finalColor));
                #endif
                half levels = max(_PixelLevels, 2.0);
                gammaColor = floor(gammaColor * (levels - 1.0) + 0.5) / (levels - 1.0);
                #if defined(UNITY_COLORSPACE_GAMMA)
                return half4(gammaColor, 1);
                #else
                return half4(SRGBToLinear(gammaColor), 1);
                #endif
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection; float3 _LightPosition;
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a)
            {
                V v; float3 w = Sway(TransformObjectToWorld(a.pos.xyz), a.pos.xyz, a.col.a); float3 n = TransformObjectToWorldNormal(a.nrm);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 ld = normalize(_LightPosition - w);
                #else
                float3 ld = _LightDirection;
                #endif
                float4 p = TransformWorldToHClip(ApplyShadowBias(w, n, ld));
                #if UNITY_REVERSED_Z
                p.z = min(p.z, UNITY_NEAR_CLIP_VALUE * p.w);
                #else
                p.z = max(p.z, UNITY_NEAR_CLIP_VALUE * p.w);
                #endif
                v.pos = p; v.uv = a.uv; return v;
            }
            half4 frag(V v) : SV_Target { clip(LeafTex(v.uv).a - 0.5); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A a) { V v; v.pos = TransformWorldToHClip(Sway(TransformObjectToWorld(a.pos.xyz), a.pos.xyz, a.col.a)); v.uv = a.uv; return v; }
            half4 frag(V v) : SV_Target { clip(LeafTex(v.uv).a - 0.5); clip(_Dither - EchoBayer4(v.pos.xy) - 0.001); EchoApplyCanopyCutoutFromDepth(v.pos); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 nrm : TEXCOORD1; };
            V vert(A a)
            {
                V v; float3 w = Sway(TransformObjectToWorld(a.pos.xyz), a.pos.xyz, a.col.a);
                v.pos = TransformWorldToHClip(w); v.uv = a.uv; v.nrm = TransformObjectToWorldNormal(a.nrm); return v;
            }
            void frag(V v, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                clip(LeafTex(v.uv).a - 0.5); clip(_Dither - EchoBayer4(v.pos.xy) - 0.001);
                EchoApplyCanopyCutoutFromDepth(v.pos);
                float3 normalWS = normalize(v.nrm);
                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
                    float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
                    outNormalWS = half4(PackFloat2To888(remappedOctNormalWS), 0.0);
                #else
                    outNormalWS = half4(NormalizeNormalPerPixel(normalWS), 0.0);
                #endif
                #ifdef _WRITE_RENDERING_LAYERS
                    outRenderingLayers = EncodeMeshRenderingLayer();
                #endif
            }
            ENDHLSL
        }
    }
}
