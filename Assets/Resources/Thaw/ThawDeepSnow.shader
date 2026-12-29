// Thaw: the deep snow along the course (SnowCover.cs builds its mesh, one grid laid over the ground).
// Every vertex sits ON THE GROUND and knows how deep the snow is there; this shader raises it:
//   - where the melt map says it melted, it sinks into the ground (so there's nothing left to draw over the road);
//   - where you ploughed, it is pressed down, and heaped up along both sides;
//   - right in front of you, a wave of snow is pushed along (_ThawBow).
// Written by hand (not a surface shader) to keep it cheap: one light, no transparency.
Shader "Thaw/DeepSnow"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" }
        LOD 200

        Pass
        {
            Tags { "LightMode"="ForwardBase" }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            #include "ThawSnow.cginc"

            float4 _ThawBow;     // x, z of the wave's centre, its height (m), its radius (m)
            float4 _ThawBowDir;  // x, z of your direction of travel

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;      // of the untouched snow surface
                float2 uv : TEXCOORD0;       // x: snow depth (m), y: 0 on the road, 1 off it
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half3 data : TEXCOORD2;      // depth, off the road, how much of the bow wave shows here
                SHADOW_COORDS(3)
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Snow height above the ground (m) for a spot of the map. Below zero = gone, hidden under the ground.
            float Height(float depth, half4 map, half noise)
            {
                half push = ThawPush(map);
                // Pressed all the way, it ends just under the ground, so the road shows at once.
                float h = push < 0.0 ? depth * (1.0 + 1.15 * push) - 0.04 * saturate((-push - 0.85) * 8.0) : depth + 0.32 * push * saturate(depth * 8.0);
                half gone = smoothstep(0.12, 0.85, ThawRagged(map.r, noise));
                return lerp(h, -0.07, gone);
            }

            // The wave of snow you push: a curved ridge ahead of you that trails off along both sides.
            float Bow(float2 xz)
            {
                float2 rel = xz - _ThawBow.xy;
                float along = dot(rel, _ThawBowDir.xy);
                float across = dot(rel, float2(_ThawBowDir.y, -_ThawBowDir.x));
                float d = length(float2(across, along < 0.0 ? along * 0.4 : along * 1.15)) - _ThawBow.w;
                return _ThawBow.z * exp(-d * d * 3.8) * smoothstep(-2.4, 0.2, along);
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 w = mul(unity_ObjectToWorld, v.vertex).xyz;
                half4 map = tex2Dlod(_ThawMask, float4(ThawMapUV(w.xz), 0, 0));
                half n = tex2Dlod(_ThawNoise, float4(w.xz * 0.07, 0, 0)).r;
                float h = Height(v.uv.x, map, n);
                float keep = saturate(v.uv.x * 8.0) * saturate(1.0 - map.r * 1.5) * saturate(1.0 + 1.2 * ThawPush(map));
                w.y += h + Bow(w.xz) * keep - 0.05 * saturate(1.0 - v.uv.x * 25.0); // no snow here: stay hidden under the ground
                o.world = w;
                o.normal = v.normal;
                o.data = half3(v.uv.x, v.uv.y, keep);
                o.pos = mul(UNITY_MATRIX_VP, float4(w, 1.0));
                // Shadows fall on the snow's surface, not on the ground under it (kerbs showed through as dark dots).
                v.vertex = mul(unity_WorldToObject, float4(w + float3(0, 0.08, 0), 1.0));
                TRANSFER_SHADOW(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 xz = i.world.xz;
                half n = tex2D(_ThawNoise, xz * 0.07).r;

                // The slope of the trench walls and heaps, from the map itself, so they stay crisp between vertices.
                float2 uv = ThawMapUV(xz);
                const float e = 0.3;
                half4 map = tex2D(_ThawMask, uv);
                half4 mapX = tex2D(_ThawMask, uv + float2(e * _ThawRect.z, 0));
                half4 mapZ = tex2D(_ThawMask, uv + float2(0, e * _ThawRect.w));
                float h = Height(i.data.x, map, n);
                half2 slope = half2(Height(i.data.x, mapX, n) - h, Height(i.data.x, mapZ, n) - h) / e;
                if (_ThawBow.z > 0.01)
                {
                    float wave = Bow(xz);
                    slope += i.data.z * half2(Bow(xz + float2(e, 0)) - wave, Bow(xz + float2(0, e)) - wave) / e;
                }

                half3 grain = tex2D(_ThawSurface, xz * 0.31).rgb;
                half2 rough = (grain.rg * 2.0 - 1.0) * 0.55;
                half3 nrm = normalize(i.normal);
                nrm = normalize(half3(nrm.x - slope.x + rough.x, nrm.y, nrm.z - slope.y + rough.y));

                float3 toEye = _WorldSpaceCameraPos - i.world;
                float dist = length(toEye);
                half3 view = toEye / max(dist, 1e-3);
                half3 sun = normalize(_WorldSpaceLightPos0.xyz);

                half m = ThawRagged(map.r, n);
                half steep = saturate((1.0 - nrm.y) * 2.2);
                half pressed = saturate((0.5 - map.b) * 2.0);
                half3 albedo = _ThawSnowColor.rgb * (0.86 + 0.16 * grain.b) * (0.95 + 0.07 * n);
                albedo = lerp(albedo, albedo * half3(0.80, 0.90, 1.0), saturate(steep * 0.8 + pressed * 0.35)); // cut and packed snow: blue
                half slush = smoothstep(0.10, 0.45, m);                                   // melting: grey-blue and wet
                albedo = lerp(albedo, half3(0.62, 0.72, 0.80), slush * 0.7);

                half shadow = SHADOW_ATTENUATION(i);
                half3 sky = ShadeSH9(half4(nrm, 1.0));
                half3 col = ThawSnowLight(albedo, nrm, sun, _LightColor0.rgb, shadow, sky);
                col += _LightColor0.rgb * ThawSparkle(xz, view, sun, dist) * shadow * (1.0 - slush) * 1.6;
                half shine = pow(saturate(dot(nrm, normalize(view + sun))), 40.0);
                col += _LightColor0.rgb * shine * slush * 0.6 * shadow;

                UNITY_APPLY_FOG(i.fogCoord, col);
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
}
