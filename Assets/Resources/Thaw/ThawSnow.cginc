// Thaw: what all the snow shaders share, so the deep snow by the road and the painted snow on roofs and far hills
// have the same colour and light.
#ifndef THAW_SNOW_INCLUDED
#define THAW_SNOW_INCLUDED

sampler2D _ThawMask;      // red: snow melted, green: ice melted, blue: pressed down (below 0.5) or heaped up (above 0.5)
sampler2D _ThawNoise;     // soft noise
sampler2D _ThawSurface;   // the snow surface: red and green = its direction, blue = height and soft shadow
sampler2D _ThawSparkleTex;// one random direction per pixel: a grain that glints when it faces halfway to the sun
float4 _ThawRect;         // xy: world x and z of the map's corner, zw: 1 / map size in metres
half _ThawWinter;         // 1 = winter on
half4 _ThawSnowColor;
half4 _ThawShadeColor;    // the blue of snow in the shade

float2 ThawMapUV(float2 xz) { return (xz - _ThawRect.xy) * _ThawRect.zw; }

// Melt amount with a ragged edge.
half ThawRagged(half melt, half noise) { return melt + (noise - 0.5) * 0.45 * saturate(melt * 4.0); }

// How far the snow is pushed: -1 = ploughed away, 0 = untouched, 1 = heaped up.
half ThawPush(half4 map) { return (map.b * 255.0 - 128.0) / 127.0; }

// How bare the ground is: melted, or ploughed right down (which only fast rowing does).
half ThawBare(half4 map) { return max(map.r, smoothstep(0.78, 0.96, -ThawPush(map))); }

// Snow lets light through, so it's bright even where it turns away from the sun, and its shade is blue, not grey.
half3 ThawSnowLight(half3 albedo, half3 n, half3 sunDir, half3 sunColor, half shadow, half3 sky)
{
    half facing = dot(n, sunDir);
    half wrap = saturate(facing * 0.72 + 0.28);
    half lit = wrap * lerp(0.12, 1.0, shadow);
    sky = lerp(dot(sky, half3(0.3, 0.59, 0.11)).xxx, sky, 0.55); // a less blue sky light, or the snow looks grey-blue
    half3 shade = sky * lerp(_ThawShadeColor.rgb, half3(1, 1, 1), lit * 0.65);
    // The course's winter light is dim; brighten the snow until it reads as white, with a soft limit at the top.
    half3 col = albedo * (shade + sunColor * lit * 0.8) * 1.75;
    return min(col, 0.75 + (col - 0.75) * 0.3);
}

// Glints, only close by (far away they would flicker in a headset).
half ThawSparkle(float2 xz, half3 viewDir, half3 sunDir, float dist)
{
    half near = saturate(1.0 - dist / 11.0);
    if (near <= 0.0) return 0.0;
    half3 grain = tex2D(_ThawSparkleTex, xz * 1.7).rgb * 2.0 - 1.0;
    half3 h = normalize(viewDir + sunDir);
    half g = saturate(dot(normalize(grain + half3(0, 0.6, 0)), h));
    return smoothstep(0.988, 0.999, g) * near;
}
#endif
