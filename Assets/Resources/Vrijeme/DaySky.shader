Shader "Magistrala/DaySky"
{
    // The sky over the whole day (LightPreset, Marko 28. 11.): the clear day HDRI and the sunset HDRI (each turned so its sun stands at
    // the current sun azimuth, their baked sun discs clamped away) blended by _SetBlend, a procedural sun disc / glow where the light
    // really is, cumulus clouds (fbm on a cloud plane, lit from the sun's side; cover = global _CloudCover from WeatherSystem), the
    // night (navy gradient, stars, the moon with its halo) by _NightK, the overcast dome by _Overcast (rain / oblačno: horizon = the
    // fog colour) and the summer horizon haze into the fog colour. Sky pixels only; two texture samples + ~3 fbm. In Resources so
    // the player keeps it.
    Properties
    {
        [NoScaleOffset] _DayTex("Day HDRI (lat-long)", 2D) = "grey" {}
        [NoScaleOffset] _SetTex("Sunset HDRI (lat-long)", 2D) = "grey" {}
        _DayRot("Day Rotation", Float) = 0
        _SetRot("Sunset Rotation", Float) = 0
        _SetBlend("Sunset share", Range(0, 1)) = 0
        _DayExp("Day HDRI exposure", Float) = 0.9
        _SetExp("Sunset HDRI exposure", Float) = 1
        _SetSat("Sunset HDRI saturation", Float) = 1.8
        _Exposure("Exposure", Float) = 1
        _Tint("Tint", Color) = (1, 1, 1, 1)
        _HdrClamp("HDRI clamp (hides the baked sun)", Float) = 1.3
        _SunDir("Sun direction", Vector) = (0, 1, 0, 0)
        _SunColor("Sun colour × intensity", Color) = (1, 1, 1, 1)
        _MoonDir("Moon direction", Vector) = (0, 0.5, -0.86, 0)
        _NightK("Night", Range(0, 1)) = 0
        _NightHor("Night horizon", Color) = (0.11, 0.16, 0.34, 1)
        _NightZen("Night zenith", Color) = (0.03, 0.06, 0.18, 1)
        _CloudAmb("Cloud shade colour", Color) = (0.55, 0.62, 0.75, 1)
        _Overcast("Overcast", Range(0, 1)) = 0
        _SunsetK("Sunset clouds", Range(0, 1)) = 0
        _ZenithMul("Overcast zenith brightness", Float) = 1.3
        _CloudContrast("Overcast mottling", Range(0, 1)) = 0.22
        _Haze("Horizon Haze", Range(0, 1)) = 0.8
        _HazePow("Haze Falloff", Float) = 6
        _HazeMul("Haze Brightness", Float) = 1.15
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_DayTex); SAMPLER(sampler_DayTex);
            TEXTURE2D(_SetTex); SAMPLER(sampler_SetTex);
            float4 _DayTex_HDR, _SetTex_HDR;
            float4 _Tint, _SunDir, _SunColor, _MoonDir, _NightHor, _NightZen, _CloudAmb;
            float _SunsetK, _SetSat, _DayRot, _SetRot, _SetBlend, _DayExp, _SetExp, _Exposure, _HdrClamp, _NightK, _Overcast, _ZenithMul, _CloudContrast, _Haze, _HazePow, _HazeMul;
            float _CloudCover; // global (WeatherSystem): 0 clear … 1 full cumulus

            struct A { float4 positionOS : POSITION; };
            struct V { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            V vert(A i)
            {
                V o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.dir = i.positionOS.xyz;
                return o;
            }

            float2 PanoUV(float3 d, float rotDeg)
            {
                float a = rotDeg * PI / 180.0, s = sin(a), c = cos(a);
                float3 r = float3(c * d.x - s * d.z, d.y, s * d.x + c * d.z); // Skybox/Panoramic's RotateAroundYInDegrees
                return float2(0.5, 1.0) - float2(atan2(r.z, r.x), acos(clamp(r.y, -1, 1))) * float2(0.5 / PI, 1.0 / PI);
            }
            float3 Decode(half4 t, float4 hdr) { half alpha = max(hdr.w * (t.a - 1.0) + 1.0, 0.0); return (hdr.x * PositivePow(alpha, hdr.y)) * t.rgb; }
            float3 Clamp(float3 c) { float m = max(c.r, max(c.g, c.b)); return c * min(1.0, _HdrClamp / max(m, 1e-4)); }

            float H2(float2 p) { float3 q = frac(float3(p.x, p.y, p.x) * 0.1031); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
            float H3(float3 p) { p = frac(p * 0.1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
            float N(float2 p)
            {
                float2 c = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(H2(c), H2(c + float2(1, 0)), f.x), lerp(H2(c + float2(0, 1)), H2(c + float2(1, 1)), f.x), f.y);
            }
            float Fbm(float2 p)
            {
                float v = 0, a = 0.5;
                [unroll] for (int k = 0; k < 5; k++) { v += a * N(p); p = p * 2.03 + float2(17.1, 9.2); a *= 0.5; }
                return v;
            }
            // cumulus density on the cloud plane (cover 0..1)
            float Cloud(float2 p, float cover)
            {
                float2 w = float2(Fbm(p * 0.6 + 3.1), Fbm(p * 0.6 - 5.7)) - 0.5;
                float n = Fbm(p + w * 0.9);
                return saturate((n - (0.78 - cover * 0.42)) * 4.0);
            }

            half4 frag(V i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 sunD = normalize(_SunDir.xyz);
                // --- the two HDRIs (their sun discs clamped: the real sun is drawn below)
                float3 day = Clamp(Decode(SAMPLE_TEXTURE2D_LOD(_DayTex, sampler_DayTex, PanoUV(d, _DayRot), 0), _DayTex_HDR) * 4.59479380 * 0.5 * _DayExp);
                float3 col = day;
                UNITY_BRANCH if (_SetBlend > 0.001)
                {
                    float3 st = Clamp(Decode(SAMPLE_TEXTURE2D_LOD(_SetTex, sampler_SetTex, PanoUV(d, _SetRot), 0), _SetTex_HDR) * 4.59479380 * 0.5 * _SetExp);
                    float sl = dot(st, float3(0.2126, 0.7152, 0.0722));
                    st = max(0, lerp(sl.xxx, st, _SetSat)) * lerp(1.0, 0.85, saturate(_SetSat - 1)); // (the references' sunset: deep orange / magenta, not cream)
                    col = lerp(day, st, _SetBlend);
                }
                col *= _Tint.rgb * _Exposure;
                float up = d.y;
                // --- sun: disc + glow (Mie) where the light comes from
                float sd = dot(d, sunD);
                float3 sunC = _SunColor.rgb;
                float glow = pow(saturate(sd), 3000) * 2.0 + pow(saturate(sd), 120) * 0.12 + pow(saturate(sd), 10) * 0.05;
                float disc = smoothstep(0.99996, 0.99999, sd);
                float clear = (1 - _Overcast);
                col += sunC * (glow + disc * 60.0) * clear * smoothstep(-0.02, 0.01, up);
                // --- cumulus clouds
                float cover = _CloudCover * clear * (1 - 0.6 * _SetBlend); // (the sunset HDRI has its own clouds)
                UNITY_BRANCH if (cover > 0.01 && up > 0.0)
                {
                    float2 cp = d.xz / (up + 0.1) * 1.3 + _Time.y * float2(0.0035, 0.0012);
                    float dens = Cloud(cp, cover);
                    UNITY_BRANCH if (dens > 0.001)
                    {
                        float2 toSun = normalize(sunD.xz + 1e-4) * 0.12;
                        float sh = Cloud(cp + toSun, cover);                      // denser towards the sun = shaded side
                        float lit = saturate(1.15 - sh * 0.9);
                        float fwd = pow(saturate(sd), 6);                          // silver lining round the sun
                        float side = lerp(0.35 + 0.65 * pow(saturate(sd * 0.5 + 0.5), 3), 1, saturate(sunD.y * 4)); // low sun: lit only on its side
                        float3 c = _CloudAmb.rgb * (0.8 + 0.3 * up) + sunC * side * (0.12 + 0.5 * lit) + sunC * fwd * 1.2 * (1 - dens);
                        float a = dens * smoothstep(0.0, 0.12, up);
                        col = lerp(col, c, a);
                    }
                }
                // --- sunset clouds (Marko's references): streaks of altocumulus over the whole sky, gold / orange by the sun,
                // pink-magenta further away, purple-blue opposite; underlit, fading up and towards the zenith
                UNITY_BRANCH if (_SunsetK > 0.01 && up > 0.0)
                {
                    float2 sp = d.xz / (up + 0.06);
                    float2 sdir = normalize(sunD.xz + 1e-4);
                    float2 q = float2(dot(sp, sdir), dot(sp, float2(-sdir.y, sdir.x))); // streaks across the sun's direction
                    q = q * float2(0.9, 0.32) + _Time.y * float2(0.002, 0.0006);
                    float n = Fbm(q + float2(Fbm(q * 0.7 + 4.2), 0) * 0.8);
                    float dens = saturate((n - 0.42) * 3.6) * smoothstep(0.0, 0.06, up) * (1 - smoothstep(0.35, 0.85, up));
                    float a = saturate(sd * 0.5 + 0.5);                 // 1 at the sun, 0 opposite
                    float3 gold = float3(1.0, 0.45, 0.10), mag = float3(0.80, 0.16, 0.34), pur = float3(0.20, 0.14, 0.40);
                    float3 cc = a > 0.55 ? lerp(mag, gold, smoothstep(0.55, 0.95, a)) : lerp(pur, mag, smoothstep(0.15, 0.55, a));
                    float lum = lerp(0.45, 3.4, pow(a, 3)) * (1.1 - up);  // bright near the sun, glowing undersides low down
                    float k = dens * _SunsetK * (1 - _Overcast) * (1 - _NightK);
                    col = lerp(col, cc * lum, k * 0.95);
                    // the sky itself warmer towards the sun, violet opposite (no cream)
                    col *= lerp(1, lerp(float3(0.42, 0.40, 0.62), float3(1.2, 0.75, 0.45), a), _SunsetK * (1 - _NightK)); // deep, saturated: no cream
                }
                // --- night: navy gradient, stars, the moon
                UNITY_BRANCH if (_NightK > 0.001)
                {
                    float u = saturate(up);
                    float3 n = lerp(_NightHor.rgb, _NightZen.rgb, sqrt(u));
                    float3 sp = d * 420.0, cell = floor(sp);
                    float h = H3(cell), r = length(frac(sp) - 0.5);
                    float star = step(0.9965, h) * saturate(1.0 - r * 3.2) * (0.6 + 0.4 * sin(_Time.y * (2 + h * 9) + h * 50)) * smoothstep(0.05, 0.3, u);
                    n += star * lerp(float3(0.8, 0.85, 1), float3(1, 0.9, 0.75), frac(h * 37)) * 1.6;
                    float3 md = normalize(_MoonDir.xyz); float mdot = dot(d, md);
                    n += float3(0.9, 0.93, 1.0) * (smoothstep(0.99993, 0.99996, mdot) * 6.0 + pow(saturate(mdot), 1500) * 0.6 + pow(saturate(mdot), 60) * 0.04);
                    float3 nc = lerp(n, n * 0.25 + _NightHor.rgb * 0.5, _Overcast); // overcast night: no stars, a flat dark dome
                    col = lerp(col, nc, _NightK);
                }
                // --- overcast dome (rain, oblačno): horizon = fog colour, brighter zenith, slow mottling
                UNITY_BRANCH if (_Overcast > 0.001)
                {
                    float3 hor = unity_FogColor.rgb;
                    float u = saturate(up);
                    float3 oc = lerp(hor, hor * _ZenithMul, sqrt(u));
                    float2 cp = d.xz / (up + 0.12) * 1.6 + _Time.y * float2(0.006, 0.002);
                    float m = N(cp) * 0.55 + N(cp * 2.3 + 7.1) * 0.3 + N(cp * 5.1 - 3.7) * 0.15;
                    oc *= 1.0 + (m - 0.5) * 2.0 * _CloudContrast * smoothstep(0.0, 0.35, up);
                    oc = up < 0 ? hor * lerp(1.0, 0.75, saturate(-up * 3)) : oc;
                    col = lerp(col, oc, _Overcast);
                }
                // --- horizon haze into the fog colour
                float w = up <= 0 ? 1.0 : pow(1.0 - saturate(up), _HazePow);
                col = lerp(col, unity_FogColor.rgb * _HazeMul, saturate(_Haze * w));
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
