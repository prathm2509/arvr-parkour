// Thaw: the scenery in winter. Replaces the course's Standard materials at runtime (Thaw.cs copies each one's
// texture, colour and glow). Upward-facing surfaces carry snow, everything else is frosted (paler and bluer).
// Where the melt map says the snow has melted, spring comes out: fresher grass, and a wet road with puddles that
// mirror the sky (29 Dec: before, melting uncovered a nearly black road, so the reward looked worse than the snow).
// The melt map and the other _Thaw values are set globally by Thaw.cs.
Shader "Thaw/Winter"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _EmissionColor ("Emission", Color) = (0,0,0,1)
        _EmissionMap ("Emission map", 2D) = "white" {}
        _SnowAmount ("Snow amount", Range(0,1)) = 1
        _Road ("Is it a road?", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Thaw nolightmap nodirlightmap nodynlightmap
        #pragma target 3.0
        #include "ThawSnow.cginc"

        sampler2D _MainTex;
        sampler2D _EmissionMap;
        fixed4 _Color;
        half4 _EmissionColor;
        half _SnowAmount;
        half _Road;
        half4 _ThawFrostTint;
        half4 _ThawSkyColor;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float3 worldNormal;
            float3 viewDir;
        };

        struct ThawOutput
        {
            fixed3 Albedo;
            fixed3 Normal;
            half3 Emission;
            half Specular;
            fixed Gloss;
            half Snow;      // 1 = snow (soft, blue shade), 0 = the plain course look
            fixed Alpha;
        };

        half4 LightingThaw(ThawOutput s, UnityGI gi)
        {
            half3 plain = s.Albedo * (gi.light.color * saturate(dot(s.Normal, gi.light.dir)) + gi.indirect.diffuse);
            half3 snow = ThawSnowLight(s.Albedo, s.Normal, gi.light.dir, gi.light.color, 1.0, gi.indirect.diffuse);
            return half4(lerp(plain, snow, s.Snow), s.Alpha);
        }

        void LightingThaw_GI(ThawOutput s, UnityGIInput data, inout UnityGI gi)
        {
            gi = UnityGlobalIllumination(data, 1.0, s.Normal);
        }

        void surf (Input IN, inout ThawOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;

            half4 map = tex2D(_ThawMask, ThawMapUV(IN.worldPos.xz));
            half n = tex2D(_ThawNoise, IN.worldPos.xz * 0.07).r;
            half m = ThawRagged(ThawBare(map), n);
            half thawed = lerp(1.0, smoothstep(0.42, 0.58, m), _ThawWinter);
            half winter = 1.0 - thawed;
            half level = saturate((IN.worldNormal.y - 0.3) * 2.5);

            // Winter.
            half grey = dot(c.rgb, half3(0.3, 0.59, 0.11));
            half3 frost = lerp(c.rgb, grey * _ThawFrostTint.rgb, 0.7);
            half surface = tex2D(_ThawSurface, IN.worldPos.xz * 0.13).b;
            half up = level * _SnowAmount;
            half3 snow = _ThawSnowColor.rgb * (0.86 + 0.16 * surface) * (0.95 + 0.07 * n);

            // Spring: livelier greens in patches; the road a warmer, lighter grey, damp, with puddles in the hollows.
            half green = saturate((c.g - max(c.r, c.b)) * 8.0) * level * (1.0 - _Road);
            half3 spring = lerp(c.rgb, c.rgb * half3(2.6, 2.0, 0.9) * (0.62 + 0.8 * n), green * _ThawWinter);
            half road = _Road * level * _ThawWinter;
            half dark = saturate(1.0 - grey * 4.0);
            spring = lerp(spring, spring * 1.5 + half3(0.085, 0.078, 0.068), road * dark);
            half puddle = smoothstep(0.57, 0.70, tex2D(_ThawNoise, IN.worldPos.xz * 0.043 + 0.37).r) * road;
            half fresnel = 0.10 + 0.65 * pow(1.0 - saturate(dot(normalize(IN.viewDir), IN.worldNormal)), 4.0);
            half mirror = fresnel * max(puddle, 0.22 * road) * thawed;

            // A damp, darker band right where the snow is melting.
            half edge = saturate(1.0 - abs(m - 0.55) * 5.0) * _ThawWinter;

            o.Albedo = lerp(spring * (1.0 - 0.35 * puddle), lerp(frost, snow, up), winter) * (1.0 - 0.25 * edge) * (1.0 - mirror);
            o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb + _ThawSkyColor.rgb * mirror * 0.4;
            o.Snow = winter * up;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
