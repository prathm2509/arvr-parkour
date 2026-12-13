// Thaw: the scenery in winter. Replaces the course's Standard materials at runtime (Thaw.cs copies each one's
// texture, colour and glow). Upward-facing surfaces carry snow, everything else is frosted (paler and bluer).
// Where the melt map says the snow has melted, the original colours come back: that is spring.
// The melt map and the other _Thaw values are set globally by Thaw.cs.
Shader "Thaw/Winter"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _EmissionColor ("Emission", Color) = (0,0,0,1)
        _EmissionMap ("Emission map", 2D) = "white" {}
        _SnowAmount ("Snow amount (roads get less)", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Lambert
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _EmissionMap;
        fixed4 _Color;
        half4 _EmissionColor;
        half _SnowAmount;

        sampler2D _ThawMask;      // red: snow melted (0-1), green: ice melted
        sampler2D _ThawNoise;     // soft noise, so the melt line is ragged, not a perfect circle
        float4 _ThawRect;         // xy: world x and z of the map's corner, zw: 1 / map size in metres
        half _ThawWinter;         // 1 = winter on
        half4 _ThawSnowColor;
        half4 _ThawFrostTint;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float3 worldNormal;
        };

        void surf (Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;

            float2 muv = (IN.worldPos.xz - _ThawRect.xy) * _ThawRect.zw;
            half melt = tex2D(_ThawMask, muv).r;
            half n = tex2D(_ThawNoise, IN.worldPos.xz * 0.07).r;
            half m = melt + (n - 0.5) * 0.45;
            half thawed = smoothstep(0.42, 0.58, m);
            half winter = (1.0 - thawed) * _ThawWinter;

            half grey = dot(c.rgb, half3(0.3, 0.59, 0.11));
            half3 frost = lerp(c.rgb, grey * _ThawFrostTint.rgb, 0.7);
            half up = saturate((IN.worldNormal.y - 0.3) * 2.5) * _SnowAmount;
            half3 snow = lerp(frost, _ThawSnowColor.rgb * (0.93 + 0.07 * n), up);

            // A damp, darker band right where the snow is melting.
            half edge = saturate(1.0 - abs(m - 0.5) * 7.0) * _ThawWinter;

            o.Albedo = lerp(c.rgb, snow, winter) * (1.0 - 0.3 * edge);
            o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
