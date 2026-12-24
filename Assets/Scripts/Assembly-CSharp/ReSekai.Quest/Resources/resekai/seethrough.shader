// The room behind the performers (ReSekaiSeeThrough).
Shader "Hidden/ReSekai/SeeThrough"
{
    Properties { _MainTex ("Eye", 2D) = "black" {} }

    CGINCLUDE
    #include "UnityCG.cginc"
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off

        // Where nothing was drawn: a triangle over the whole picture at the far end, against the scene's own depth.
        Pass
        {
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #if defined(UNITY_REVERSED_Z)
            #define FAR_END 0
            #else
            #define FAR_END 1
            #endif

            float4 vert (uint id : SV_VertexID) : SV_POSITION
            {
                return float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, FAR_END, 1);
            }

            fixed4 frag () : SV_Target { return 0; }
            ENDCG
        }

        // The finished picture with that as its alpha. The colour stays as it is: it was drawn over black, so a glow that
        // covers nothing (alpha 0) is still added to the room. The coverage is all or nothing, the picture's edges are not:
        // along an outline both are averaged over the same pixels, or it would get a dark rim or a bright one.
        Pass
        {
            ZTest Always

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _ReSekaiCoverage;
            float _ReSekaiFlip; // 1: left and right swapped

            fixed4 At (float2 uv)
            {
                return fixed4(tex2D(_MainTex, uv).rgb, tex2D(_ReSekaiCoverage, uv).r);
            }

            fixed4 frag (v2f_img i) : SV_Target
            {
                float2 uv = float2(lerp(i.uv.x, 1 - i.uv.x, _ReSekaiFlip), i.uv.y);
                float2 h = _MainTex_TexelSize.xy * 0.5;
                fixed4 around = (At(uv + h) + At(uv - h) + At(uv + float2(h.x, -h.y)) + At(uv + float2(-h.x, h.y))) * 0.25;
                return around.a > 0.004 && around.a < 0.996 ? around : At(uv);
            }
            ENDCG
        }
    }
}
