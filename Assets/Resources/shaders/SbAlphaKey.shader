// P3 passthrough helper: turns near-black background pixels transparent (premultiplied alpha)
// after the camera render, because URP/Sekai's post chain stamps alpha back to 1.
Shader "Hidden/XRSandbox/AlphaKey"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Cut ("Luminance Cut", Float) = 0.012
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Cut;
            fixed4 frag (v2f_img i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                float a = (c.r + c.g + c.b > _Cut) ? 1.0 : 0.0;
                return fixed4(c.rgb * a, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
