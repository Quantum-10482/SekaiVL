// C6h: end-stage sRGB->Linear decode for the Quest compositor.
// Our pipeline is authored in Gamma (v2.4.3 parity) so the eye RT holds gamma-encoded bytes; the Quest
// compositor treats submitted textures as linear and applies the sRGB output encode itself, which double-encodes
// and brightens everything. Decoding here (exact sRGB curve, alpha untouched) makes the two conversions cancel.
Shader "Hidden/XRSandbox/LinearizeEye"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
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
            float3 SrgbToLinear(float3 c)
            {
                float3 lo = c / 12.92;
                float3 hi = pow((max(c, 0.0) + 0.055) / 1.055, 2.4);
                return lerp(lo, hi, step(0.04045, c));
            }
            fixed4 frag (v2f_img i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                return fixed4(SrgbToLinear(c.rgb), c.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
