Shader "Magistrala/Sea"
{
    Properties
    {
        [Normal] [NoScaleOffset] _NormalMap("Wave Normal (OpenGL)", 2D) = "bump" {}
        _NormalScale1("First Normal Tile Size (m)", Float) = 38
        _NormalScale2("Second Normal Tile Size (m)", Float) = 11
        _Speed1("First Scroll Speed (tiles/s, XY)", Vector) = (0.020,0.012,0,0)
        _Speed2("Second Scroll Speed (tiles/s, XY)", Vector) = (-0.015,0.025,0,0)
        _Speed1b("First Layer, Crossing Copy Speed (tiles/s, XY)", Vector) = (-0.022,0.027,0,0)
        _Speed2b("Second Layer, Crossing Copy Speed (tiles/s, XY)", Vector) = (0.08,0.03,0,0)
        _NormalScale3("Third Normal Tile Size (m)", Float) = 97
        _Speed3("Third Scroll Speed (tiles/s, XY)", Vector) = (0.006,-0.009,0,0)
        _DetailFade("Small Waves Fade Out (m from camera: start, end)", Vector) = (80,1400,0,0)
        _MacroWarp("Tile Break-up: UV warp (m), strength variation", Vector) = (9,0.55,0,0)
        _NormalStrength("Normal Strength", Range(0,2)) = 0.55
        _Smoothness("Smoothness", Range(0,1)) = 0.94
        _FresnelPower("Fresnel Power", Float) = 5
        _ReflectionStrength("Environment Reflection Strength", Range(0,2)) = 0.85
        _SunSpec("Sun Glint Strength", Float) = 6
        _SunSpecPower("Sun Glint Exponent", Float) = 900
        [MainColor] _Tint("Body Colour Multiplier", Color) = (1,1,1,1)
        _FoamShore("Shore Foam (reserved)", Range(0,1)) = 0
        _Swell("Soft Swell: slope, wavelength (m), speed (m/s), second-wave angle (rad)", Vector) = (0.06, 20, 5.5, 0.6)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Back
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"


        // One identical material layout for ForwardLit, DepthOnly and DepthNormals.
        CBUFFER_START(UnityPerMaterial)
            float4 _Speed1;
            float4 _Speed2;
            float4 _Speed3;
            float4 _Speed1b;
            float4 _Speed2b;
            float4 _DetailFade;
            float4 _MacroWarp;
            float _NormalScale3;
            float4 _Tint;
            float _NormalScale1;
            float _NormalScale2;
            float _NormalStrength;
            float _Smoothness;
            float _FresnelPower;
            float _ReflectionStrength;
            float _SunSpec;
            float _SunSpecPower;
            float _FoamShore;
            float4 _Swell;
        CBUFFER_END
        float _LowSunGlitter; // global (LightPreset)
        TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            half4 color : COLOR; // Body colour is already LINEAR.
            float2 lightmapUV : TEXCOORD1; // Optional; TEXCOORD0 is unused.
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS : TEXCOORD1;
            half4 color : COLOR;
            half4 fogAndLight : TEXCOORD2;
            float2 lightmapUV : TEXCOORD3;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };
        Varyings LitVertex(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
            output.positionCS = p.positionCS;
            output.positionWS = p.positionWS;
            output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            output.color = input.color;
            output.fogAndLight.x = ComputeFogFactor(p.positionCS.z);
            output.fogAndLight.yzw = VertexLighting(p.positionWS, output.normalWS);
            output.lightmapUV = input.lightmapUV * unity_LightmapST.xy + unity_LightmapST.zw;
            return output;
        }
        float Hash21(float2 c) { return frac(sin(dot(c, float2(127.1, 311.7))) * 43758.5453); }
        // smooth value noise, 0..1 (low frequency only: breaks the tile grid and the sameness of the water)
        float ValueNoise(float2 x)
        {
            float2 i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
        }
        // one wave layer: world XZ rotated by 'angle' (so the three tile grids are not parallel), scaled, scrolled; tangent-space xy turned back
        float2 WaveXY(float2 p, float tile, float angle, float2 speed, float strength)
        {
            float sn, cs; sincos(angle, sn, cs);
            float2 q = float2(cs * p.x - sn * p.y, sn * p.x + cs * p.y);
            float3 n = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, q / max(tile, 0.001) + _Time.y * speed), strength);
            return float2(cs * n.x + sn * n.y, -sn * n.x + cs * n.y);
        }
        float3 SurfaceNormalWS(Varyings input)
        {
            // Velocities are normalized tile scroll rates: worldXZ/scale + time*speed.
            float2 p = input.positionWS.xz;
            float dist = distance(input.positionWS, _WorldSpaceCameraPos);
            // low-frequency warp bends the straight tile rows; slow macro noise varies the wave strength from patch to patch
            float2 warp = float2(ValueNoise(p / 53.0 + float2(3.1, 7.7)), ValueNoise(p / 47.0 + float2(11.3, 2.9))) - 0.5;
            p += warp * _MacroWarp.x;
            float macro = lerp(1.0 - _MacroWarp.y * 0.5, 1.0 + _MacroWarp.y * 0.5, ValueNoise(p / 170.0 + float2(5.2, 1.3)));
            // small waves fade with distance (their tiling and shimmer are what shows from far / above), big swell stays
            float fSmall = lerp(1.0, 0.15, smoothstep(_DetailFade.x, _DetailFade.y, dist));
            float fMid = lerp(1.0, 0.45, smoothstep(_DetailFade.y * 0.5, _DetailFade.y * 6.0, dist));
            // each ripple layer = two copies at slightly different tile sizes and angles scrolling in crossing directions: their sum
            // changes shape over time (waves form and fade) instead of one sheet sliding — the sea reads as moving, not static
            float2 xy = (WaveXY(p, _NormalScale1, 0.35, _Speed1.xy, _NormalStrength * macro * fMid)
                       + WaveXY(p, _NormalScale1 * 0.79, 2.45, _Speed1b.xy, _NormalStrength * macro * fMid)) * 0.72
                      + (WaveXY(p, _NormalScale2, -0.83, _Speed2.xy, _NormalStrength * fSmall)
                       + WaveXY(p, _NormalScale2 * 0.77, 1.63, _Speed2b.xy, _NormalStrength * fSmall)) * 0.72
                      + WaveXY(p, _NormalScale3, 1.21, _Speed3.xy, _NormalStrength * 0.8 * macro);
            // light swell: three long wavelets travelling roughly together (a bay with a light breeze: slow broad undulation, no
            // regular sine pattern), fading far away
            float2 d1 = float2(0.8, 0.6), d2 = float2(cos(_Swell.w) * 0.8 - sin(_Swell.w) * 0.6, sin(_Swell.w) * 0.8 + cos(_Swell.w) * 0.6);
            float2 d3 = float2(cos(-0.45) * 0.8 - sin(-0.45) * 0.6, sin(-0.45) * 0.8 + cos(-0.45) * 0.6);
            float k1 = 6.2831853 / max(_Swell.y, 1.0), k2 = k1 * 1.37, k3 = k1 * 0.71;
            float fSwell = lerp(1.0, 0.25, smoothstep(_DetailFade.x, _DetailFade.y, dist));
            float2 ws = input.positionWS.xz;
            // phase speed of each wavelet ~ sqrt(wavelength) (deep water), _Swell.z for the first
            xy += (d1 * cos(dot(d1, ws) * k1 - _Time.y * _Swell.z * k1)
                 + d2 * 0.7 * cos(dot(d2, ws) * k2 - _Time.y * _Swell.z * 0.854 * k2 + 1.7)
                 + d3 * 0.6 * cos(dot(d3, ws) * k3 - _Time.y * _Swell.z * 1.187 * k3 + 4.1)) * _Swell.x * fSwell;
            float3 normalTS = normalize(float3(xy, 1.0));
            float3 n = normalize(input.normalWS);
            // World X/Z mapping: +normal-map X points +world X, +Y points +world Z.
            float3 axis = abs(n.x) < 0.99 ? float3(1,0,0) : float3(0,0,1);
            float3 t = normalize(axis - n * dot(axis, n));
            float3 b = normalize(cross(t, n));
            return normalize(t * normalTS.x + b * normalTS.y + n * normalTS.z);
        }
        half3 WaterLambert(Light light, half3 normalWS)
        {
            return light.color * half(light.distanceAttenuation * light.shadowAttenuation)
                * saturate(dot(normalWS, light.direction));
        }
        float4 ShadowCoordinates(float3 positionWS)
        {
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                return ComputeScreenPos(TransformWorldToHClip(positionWS));
            #else
                return TransformWorldToShadowCoord(positionWS);
            #endif
        }
        half4 LitFragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            // Float precision for reflection direction and exponent 900 on Metal.
            float3 n = SurfaceNormalWS(input);
            float3 v = normalize(GetWorldSpaceViewDir(input.positionWS));
            float3 r = reflect(-v, n);
            // ripples tilted away from a grazing view reflect below the horizon: the probe / sky's lower half (ground) came back as
            // brown streaks all over the bay (riva review 2026-11-27) — keep every reflection on the sky side
            r.y = max(r.y, 0.03 + 0.25 * saturate(v.y)); r = normalize(r);
            float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(n, v)), max(_FresnelPower, 0.001));
            InputData inputData = (InputData)0; // Also used by the URP cluster light-loop macro.
            inputData.positionWS = input.positionWS;
            inputData.positionCS = input.positionCS;
            inputData.normalWS = half3(n);
            inputData.viewDirectionWS = half3(v);
            inputData.shadowCoord = ShadowCoordinates(input.positionWS);
            inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            inputData.shadowMask = SAMPLE_SHADOWMASK(input.lightmapUV);
            #if defined(LIGHTMAP_ON)
                inputData.bakedGI = SampleLightmap(input.lightmapUV, float2(0,0), inputData.normalWS);
            #else
                inputData.bakedGI = SampleSH(inputData.normalWS);
            #endif
            AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
            half4 shadowMask = CalculateShadowMask(inputData);
            Light mainLight = GetMainLight(inputData, shadowMask, ao);
            MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI);
            half3 diffuse = WaterLambert(mainLight, inputData.normalWS);
            #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                #if USE_CLUSTER_LIGHT_LOOP
                    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); ++lightIndex)
                    {
                        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                        diffuse += WaterLambert(light, inputData.normalWS);
                    }
                #endif
                LIGHT_LOOP_BEGIN(lightCount)
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, ao);
                    diffuse += WaterLambert(light, inputData.normalWS);
                LIGHT_LOOP_END
            #endif
            #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                diffuse += input.fogAndLight.yzw * ao.directAmbientOcclusion;
            #endif
            float3 body = float3(input.color.rgb) * _Tint.rgb;
            // Preserve the authored turquoise/blue, with a low Lambert contribution.
            float3 bodyLighting = (0.55 + 0.20 * float3(inputData.bakedGI)) * float(ao.indirectAmbientOcclusion)
                                + 0.20 * float3(diffuse);
            half perceptualRoughness = half(1.0 - saturate(_Smoothness));
            half3 environment = GlossyEnvironmentReflection(half3(r), perceptualRoughness, half(1.0));
            // _LowSunGlitter (LightPreset, global): a low sun / the moon lays a broad glitter path on the sea (the n·l term ~0 there)
            float glint = pow(saturate(dot(r, float3(mainLight.direction))), lerp(max(_SunSpecPower, 1.0), 160.0, _LowSunGlitter))
                        * max(_SunSpec, 0.0) * lerp(1.0, 3.0, _LowSunGlitter) * lerp(saturate(dot(n, float3(mainLight.direction))), 1.0, _LowSunGlitter)
                        * mainLight.distanceAttenuation * float(mainLight.shadowAttenuation);
            float3 color = body * bodyLighting * (1.0 - fresnel)
                         + float3(environment) * fresnel * _ReflectionStrength * float(ao.indirectAmbientOcclusion)
                         + glint * float3(mainLight.color);
            half fog = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogAndLight.x);
            return half4(MixFog(half3(color), fog), 1.0);
        }

        Varyings DepthVertex(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            return output;
        }
        half4 DepthFragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            return half4(input.positionCS.zzz, 1.0);
        }
        half4 NormalsFragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            // flat water for the depth-normals (SSAO): the ripple normals made SSAO darken whole stretches of water (the harbour
            // basin, near the camera) and cost 7 texture reads more
            float3 n = normalize(input.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(n);
                return half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
            #else
                return half4(n, 0.0);
            #endif
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex LitVertex
            #pragma fragment LitFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS
            #pragma multi_compile_fog
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex LitVertex
            #pragma fragment NormalsFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
    FallBack Off
}
