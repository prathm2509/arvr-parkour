// Thaw: the see-through ice block around a frozen coin. Pale blue, more opaque and brighter at the edges (where you
// look through more ice), so it reads as a block of ice with the coin inside.
Shader "Thaw/Ice"
{
    Properties
    {
        _Color ("Tint (alpha = how see-through)", Color) = (0.72,0.88,1,0.42)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Lambert alpha:fade
        #pragma target 3.0

        fixed4 _Color;

        struct Input
        {
            float3 viewDir;
        };

        void surf (Input IN, inout SurfaceOutput o)
        {
            o.Normal = float3(0, 0, 1);   // tangent space, so viewDir is in tangent space too
            half rim = 1.0 - saturate(dot(normalize(IN.viewDir), o.Normal));
            o.Albedo = _Color.rgb;
            o.Emission = _Color.rgb * rim * 0.6;
            o.Alpha = saturate(_Color.a + rim * 0.4);
        }
        ENDCG
    }
}
