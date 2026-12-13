// Thaw: the rivers. Frozen (pale ice with cracks) until the melt map's ice channel opens them, then the river's own
// flowing water texture. Cracks darken just before the ice breaks. Thaw.cs puts this shader on River.cs's material,
// so the river's flow animation (texture offset) keeps working.
Shader "Thaw/Water"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Water", 2D) = "white" {}
        _SpecColor ("Specular", Color) = (0.6,0.65,0.7,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf BlinnPhong
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;

        sampler2D _ThawMask;
        sampler2D _ThawNoise;
        sampler2D _ThawCracks;    // 1 on crack lines
        float4 _ThawRect;
        half _ThawWinter;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
        };

        void surf (Input IN, inout SurfaceOutput o)
        {
            fixed4 water = tex2D(_MainTex, IN.uv_MainTex) * _Color;

            float2 muv = (IN.worldPos.xz - _ThawRect.xy) * _ThawRect.zw;
            half open = tex2D(_ThawMask, muv).g;
            half n = tex2D(_ThawNoise, IN.worldPos.xz * 0.11).r;
            half m = open + (n - 0.5) * 0.35;
            half thawed = smoothstep(0.45, 0.55, m);
            half winter = (1.0 - thawed) * _ThawWinter;

            half crack = tex2D(_ThawCracks, IN.worldPos.xz * 0.12).r;
            half breaking = saturate(1.0 - abs(m - 0.35) * 4.0);
            half3 ice = lerp(half3(0.80, 0.88, 0.95), half3(0.93, 0.96, 1.0), n);
            ice = lerp(ice, half3(0.30, 0.45, 0.58), saturate(crack * (0.35 + 0.65 * breaking)));

            o.Albedo = lerp(water.rgb, ice, winter);
            o.Specular = 0.6;
            o.Gloss = lerp(0.9, 0.3, winter);
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
