// Thaw: the lumps of snow you throw up (solid little shapes, not see-through, so many of them stay cheap to draw).
Shader "Thaw/Clod"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Clod vertex:vert noshadow noforwardadd nolightmap nodirlightmap nodynlightmap
        #pragma target 3.0
        #include "ThawSnow.cginc"

        struct Input { fixed4 tint; };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.tint = v.color;
        }

        half4 LightingClod(SurfaceOutput s, UnityGI gi)
        {
            return half4(ThawSnowLight(s.Albedo, s.Normal, gi.light.dir, gi.light.color, 1.0, gi.indirect.diffuse), 1.0);
        }

        void LightingClod_GI(SurfaceOutput s, UnityGIInput data, inout UnityGI gi)
        {
            gi = UnityGlobalIllumination(data, 1.0, s.Normal);
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            o.Albedo = _ThawSnowColor.rgb * IN.tint.rgb;
            o.Alpha = 1.0;
        }
        ENDCG
    }
}
