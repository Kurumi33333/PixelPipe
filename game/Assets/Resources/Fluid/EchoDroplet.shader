Shader "Echo/Droplet"
{
    // §431: one soft billboard per SPH particle (EchoFluid), read straight from the solver's particle buffer. Parked particles collapse.
    Properties { _Color ("Colour", Color) = (0.85, 0.93, 0.95, 0.55) _Size ("Size (m)", Float) = 0.1 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct Particle { float4 pos; float4 vel; };
            StructuredBuffer<Particle> _Particles;
            float3 _FluidOrigin; float _FluidScale; half4 _Color; float _Size;
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half sp : TEXCOORD1; };
            V vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                static const float2 q[6] = { float2(-1,-1), float2(1,-1), float2(1,1), float2(-1,-1), float2(1,1), float2(-1,1) };
                Particle p = _Particles[iid]; V o;
                bool parked = p.pos.x > 5000.0;
                float3 w = _FluidOrigin + p.pos.xyz * _FluidScale;
                float2 c = q[vid];
                // §431: stretch each droplet along its velocity so the spray reads as streaks of water, not floating dots
                float3 vel = p.vel.xyz * _FluidScale;
                float3 vd = normalize(_WorldSpaceCameraPos - w);
                float3 ax = length(vel) > 0.05 ? normalize(vel) : float3(0, 1, 0);
                float3 side = normalize(cross(ax, vd));
                float len = _Size + min(length(vel) * 0.035, 0.22);
                float k = parked ? 0 : 1;
                w += (side * c.x * _Size * 0.7 + ax * c.y * len) * k;
                o.pos = TransformWorldToHClip(w); o.uv = c; o.sp = saturate(length(p.vel.xyz) * _FluidScale / 4.0); return o;
            }
            half4 frag(V v) : SV_Target
            {
                float d = dot(v.uv, v.uv); if (d > 1) discard;
                half a = (1 - d); a *= a;
                Light l = GetMainLight();
                half3 col = _Color.rgb * (0.55 + 0.45 * l.color) + v.sp * 0.25;
                return half4(col, saturate(a * _Color.a * 1.6));
            }
            ENDHLSL
        }
    }
}
