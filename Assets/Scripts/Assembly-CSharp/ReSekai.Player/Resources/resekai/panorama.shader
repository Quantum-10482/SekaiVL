// Panorama recording (ReSekaiPanorama): copies one perspective render into its part of an equirectangular frame.
// Every output pixel of the eye's rectangle is a direction; the pixels this view owns sample it, the rest are left
// to the other views.
Shader "Hidden/ReSekai/Panorama"
{
    Properties { _MainTex ("View", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4x4 _VLToView;    // direction in the panorama's frame -> in the view's (rotation only; the view looks down +z)
            float4 _VLTan;         // x, y: tangent of the view's half width and half height
            float4 _VLOutRect;     // the eye's rectangle in output uv: x, y, w, h
            float4 _VLSphere;      // longitude and latitude (radians) at the rectangle's edges: lon0, lon1, lat0, lat1
            float4 _VLRegion;      // x: 0 cube face, 1 strip, 2 top cap, 3 bottom cap; y: strip half width; z, w: latitudes where strips fade out
            float4 _VLOutputSize;  // w, h, 1/w, 1/h of the output
            float4 _VLParams;      // x: samples per axis

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            float3 Direction(float2 local, out float lat)
            {
                float lon = lerp(_VLSphere.x, _VLSphere.y, local.x);
                lat = lerp(_VLSphere.z, _VLSphere.w, local.y);
                return float3(cos(lat) * sin(lon), sin(lat), cos(lat) * cos(lon));
            }

            // How much of this pixel the view owns: cube faces split the sphere along the major axis, strips by
            // longitude (fading out towards the poles, where the caps take over).
            float Ownership(float3 v, float lat)
            {
                if (v.z <= 0) return 0;
                int mode = (int)(_VLRegion.x + 0.5);
                if (mode == 0) return (v.z >= abs(v.x) && v.z >= abs(v.y)) ? 1 : 0;
                if (mode == 1)
                {
                    float yaw = atan2(v.x, v.z);
                    if (yaw < -_VLRegion.y || yaw >= _VLRegion.y) return 0;
                    return saturate((_VLRegion.w - abs(lat)) / max(_VLRegion.w - _VLRegion.z, 1e-4));
                }
                if (mode == 2) return lat > _VLRegion.z ? 1 : 0;
                return lat < -_VLRegion.z ? 1 : 0;
            }

            float2 ViewUv(float3 d)
            {
                float3 v = mul((float3x3)_VLToView, d);
                return v.xy / (max(v.z, 1e-5) * _VLTan.xy) * 0.5 + 0.5;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 local = (i.uv - _VLOutRect.xy) / _VLOutRect.zw;
                if (any(local < 0) || any(local >= 1)) discard;
                float lat;
                float3 d = Direction(local, lat);
                float w = Ownership(mul((float3x3)_VLToView, d), lat);
                if (w <= 0) discard;

                int n = max((int)_VLParams.x, 1);
                float2 pixel = _VLOutputSize.zw / _VLOutRect.zw;
                float3 sum = 0;
                [loop] for (int y = 0; y < n; y++)
                {
                    [loop] for (int x = 0; x < n; x++)
                    {
                        float2 o = ((float2(x, y) + 0.5) / n - 0.5) * pixel;
                        float subLat;
                        sum += tex2Dlod(_MainTex, float4(ViewUv(Direction(local + o, subLat)), 0, 0)).rgb;
                    }
                }
                return float4(sum / (n * n), w);
            }
            ENDCG
        }

        // 360° 3D: adds the glow (the one-eyed panorama with bloom minus the one without) to an eye's rectangle.
        Pass
        {
            Blend One One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;     // with bloom
            sampler2D _VLGlowBase;  // without
            float4 _VLOutRect;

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
                float2 local = (i.uv - _VLOutRect.xy) / _VLOutRect.zw;
                if (any(local < 0) || any(local >= 1)) discard;
                float3 glow = tex2D(_MainTex, local).rgb - tex2D(_VLGlowBase, local).rgb;
                return float4(max(glow, 0), 0);
            }
            ENDCG
        }
    }
}
