// C5a passthrough: premultiply the Sekai post-processed color by the coverage-mask alpha.
Shader "Hidden/XRSandbox/MaskComposite"
{
    Properties
    {
        _MainTex ("Color", 2D) = "white" {}
        _MaskTex ("Mask", 2D) = "white" {}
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
            sampler2D _MaskTex;
            fixed4 frag (v2f_img i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                float a = tex2D(_MaskTex, i.uv).a;
                return fixed4(c.rgb * a, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
