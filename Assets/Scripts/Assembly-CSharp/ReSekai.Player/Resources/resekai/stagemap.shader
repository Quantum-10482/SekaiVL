// The part of the stage that is in the picture, on the stage map (ReSekaiPlayerHud.DrawMapPicture): the area within
// straight sides, lit more near the camera, with a brighter edge. Worked out at every pixel, so nothing is enlarged.
Shader "Hidden/ReSekai/StageMap"
{
    Properties { _MainTex ("Unused", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        // As the interface's own shaders: the alpha adds up (ReSekaiHdrDisplay tells the interface by it).
        Blend SrcAlpha OneMinusSrcAlpha, One One

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            #define SIDES 9
            float4 _MapSides[SIDES]; // x, y: direction inwards; z: offset; metres from the middle of the map
            float4 _MapArea; // x, y: the map's size in metres (negative: turned round); z, w: the camera
            float4 _MapPixels; // x: pixels a metre; y: width of the edge in pixels
            float4 _MapColor;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 spot = (i.uv - 0.5) * _MapArea.xy;
                float inside = 1e4;
                for (int n = 0; n < SIDES; n++) inside = min(inside, dot(_MapSides[n].xy, spot) + _MapSides[n].z);
                inside *= _MapPixels.x;
                float edge = 0.85 * saturate(1.5 - abs(inside - 0.7 * _MapPixels.y) / _MapPixels.y);
                float light = 0.2 + 0.16 * exp(-distance(spot, _MapArea.zw) / 5.0);
                return float4(_MapColor.rgb, _MapColor.a * saturate(inside + 0.5) * max(light, edge));
            }
            ENDCG
        }
    }
}
