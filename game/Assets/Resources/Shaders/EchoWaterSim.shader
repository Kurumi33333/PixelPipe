Shader "Hidden/EchoWaterSim"
{
    // §426: one step of the 2D wave equation on a toroidal height field. R = height now, G = height one step ago.
    // new = (average of the four neighbours * 2 - previous) * damping, plus up to 8 radial impulses (x, y = uv, z = radius in uv, w = strength).
    Properties { _MainTex ("State", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _MainTex_TexelSize; float4 _Imp[8]; float _ImpN; float _Damp;
            float4 frag(v2f_img i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy;
                float2 s = tex2D(_MainTex, i.uv).rg;
                float hL = tex2D(_MainTex, i.uv - float2(t.x, 0)).r, hR = tex2D(_MainTex, i.uv + float2(t.x, 0)).r;
                float hD = tex2D(_MainTex, i.uv - float2(0, t.y)).r, hU = tex2D(_MainTex, i.uv + float2(0, t.y)).r;
                float n = ((hL + hR + hD + hU) * 0.5 - s.g) * _Damp;
                for (int k = 0; k < 8; k++)
                {
                    if (k >= (int)_ImpN) break;
                    float2 d = i.uv - _Imp[k].xy; d -= round(d);
                    float a = saturate(1 - length(d) / _Imp[k].z);
                    n += _Imp[k].w * a * a;
                }
                return float4(n, s.r, 0, 0);
            }
            ENDCG
        }
    }
}
