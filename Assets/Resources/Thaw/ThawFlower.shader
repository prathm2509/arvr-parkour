// Thaw: flowers and the finish tree's blossoms. All of them are one mesh placed in world coordinates (the object sits
// at the origin, unrotated, unscaled). Each vertex knows the base point of its flower (texcoord1 = base x and z,
// texcoord2.x = base y), and the vertex shader scales the flower around that point:
//   _BloomMode 0 (flowers):   it grows (with a little pop) once the melt map says the snow there has melted.
//   _BloomMode 1 (blossoms):  each blossom has its turn (texcoord2.y, 0-1) and opens once _ThawBloom passes it,
//                             so _ThawBloom = 0.6 means 60% of the blossoms are out.
// Until then it is shrunk to a point, so nothing is drawn.
Shader "Thaw/Flower"
{
    Properties
    {
        _BloomMode ("0 = grow where melted, 1 = open with _ThawBloom", Float) = 0
        _ThawBloom ("Bloom (0-1)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Cull Off

        CGPROGRAM
        #pragma surface surf Lambert vertex:vert noshadow
        #pragma target 3.0

        sampler2D _ThawMask;
        sampler2D _ThawNoise;
        float4 _ThawRect;
        half _ThawWinter;
        half _BloomMode;
        half _ThawBloom;

        struct Input
        {
            fixed4 color : COLOR;
        };

        void vert (inout appdata_full v)
        {
            float3 basePos = float3(v.texcoord1.x, v.texcoord2.x, v.texcoord1.y);
            half grow;
            if (_BloomMode < 0.5)
            {
                float2 muv = (basePos.xz - _ThawRect.xy) * _ThawRect.zw;
                half melt = tex2Dlod(_ThawMask, float4(muv, 0, 0)).r;
                half n = tex2Dlod(_ThawNoise, float4(basePos.xz * 0.07, 0, 0)).r;
                half m = melt + (n - 0.5) * 0.45;
                grow = lerp(1.0, smoothstep(0.55, 0.8, m), _ThawWinter);
            }
            else
            {
                half turn = v.texcoord2.y;
                grow = smoothstep(turn, turn + 0.04, _ThawBloom);
            }
            half pop = grow * (1.0 + 0.3 * sin(grow * 3.14159));
            v.vertex.xyz = basePos + (v.vertex.xyz - basePos) * pop;
        }

        void surf (Input IN, inout SurfaceOutput o)
        {
            o.Albedo = IN.color.rgb;
            o.Alpha = 1.0;
        }
        ENDCG
    }
}
