Shader "Magistrala/Asphalt"
{
    Properties
    {
        [NoScaleOffset] _PatchMap("Repair asphalt", 2D) = "white" {}
        [NoScaleOffset] _OilMap("Oil (alpha)", 2D) = "black" {}
        [NoScaleOffset] _DustMap("Sand (alpha)", 2D) = "black" {}
        [NoScaleOffset] _CoverMap("Manhole (alpha)", 2D) = "black" {}
        [NoScaleOffset] _DrainMap("Drain (alpha)", 2D) = "black" {}
        _CesteMaps("Patch, tar, oil, dust available", Vector) = (0,0,0,0)
        _CesteCovers("Cover, drain available", Vector) = (0,0,0,0)
        _OverlaySize("Oil, dust, cover, drain size (m)", Vector) = (1.5,4,.8,.5)
        _DetailSize("Patch tile size (m)", Vector) = (2,0,0,0)

        [MainTexture] [NoScaleOffset] _BaseMap("Asphalt Albedo (fine aggregate)", 2D) = "white" {}
        [Normal] [NoScaleOffset] _BumpMap("Asphalt Normal (OpenGL)", 2D) = "bump" {}
        [NoScaleOffset] _RoughMap("Roughness (R)", 2D) = "white" {}
        [NoScaleOffset] _WearMap("Worn Asphalt Albedo (cracks)", 2D) = "white" {}
        [Normal] [NoScaleOffset] _WearBump("Worn Asphalt Normal (OpenGL)", 2D) = "bump" {}
        [MainColor] _BaseColor("Mean Albedo (sRGB)", Color) = (0.35,0.345,0.335,1)
        _Tiling("Texture Tile Size (m)", Float) = 2.2
        _BaseMean("Albedo Map Linear Mean", Float) = 0.0112
        _FineContrast("Aggregate Contrast", Range(0,1.5)) = 0.55
        _WearTiling("Worn Tile Size (m)", Float) = 7
        _WearMean("Worn Map Linear Mean", Float) = 0.113
        _WearAmount("Worn Patch Coverage", Range(0,1)) = 0.35
        _WearScale("Worn Patch Size (m)", Float) = 38
        _BumpScale("Normal Strength", Range(0,2)) = 1
        _SmoothMin("Minimum Smoothness", Range(0,1)) = 0.18
        _SmoothMax("Maximum Smoothness", Range(0,1)) = 0.62
        _SheenScale("Sheen Patch Size (m)", Float) = 22
        _SheenAmount("Sheen Amount", Range(0,1)) = 0.55
        _ColorVar("Macro Brightness Variation", Range(0,1)) = 0.10
        _PatchAmount("Repairs per 60 m lane cell", Range(0,1)) = 0.9
        _PatchFeather("Repair edge feather (m)", Float) = .3
        _SealWidth("Tar seal full width (m)", Float) = .015
        _SealOpacity("Tar seal opacity", Range(0,1)) = .5
        _TrackDarken("Polished Wheel Track Lightening", Range(0,.05)) = 0.03
        _TrackSmooth("Tyre Track Extra Smoothness", Range(0,1)) = 0.25
        _EdgeDust("Edge Dust", Range(0,1)) = 0.15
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


        // Shared by every pass, including ShadowCaster and depth passes.
        CBUFFER_START(UnityPerMaterial)
            float4 _CesteMaps, _CesteCovers, _DetailSize, _OverlaySize;
            float4 _BaseColor;
            float _Tiling;
            float _BumpScale;
            float _SmoothMin;
            float _SmoothMax;
            float _SheenScale;
            float _SheenAmount;
            float _ColorVar;
            float _PatchAmount, _PatchFeather, _SealWidth, _SealOpacity;
            float _TrackDarken;
            float _TrackSmooth;
            float _EdgeDust;
            float _BaseMean;
            float _FineContrast;
            float _WearTiling;
            float _WearMean;
            float _WearAmount;
            float _WearScale;
        CBUFFER_END
        TEXTURE2D(_PatchMap); TEXTURE2D(_OilMap);
        TEXTURE2D(_DustMap); TEXTURE2D(_CoverMap); TEXTURE2D(_DrainMap);
        // Global default 0 means full detail in the Editor; quality 0 sets this to 1.
        float _CesteLowQuality;
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
        TEXTURE2D(_RoughMap); SAMPLER(sampler_RoughMap);
        TEXTURE2D(_WearMap); SAMPLER(sampler_WearMap);
        TEXTURE2D(_WearBump);
        // global (WeatherSystem): 0 dry .. 1 soaked — darker porous binder, mirror-smooth film, puddles in the ruts / at the edge
        float _Wetness;
        float _Heat;          // global (WeatherSystem): dry sunny day — mirage far down the road
        float _RainIntensity; // global (WeatherSystem): rain falling now (ripples in the puddles)

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 tangentOS : TANGENT;
            float2 groundMetres : TEXCOORD0;
            float2 roadUS : TEXCOORD1;
            float2 roadWidths : TEXCOORD2;
            float2 lightmapUV : TEXCOORD3; // Optional: UV1/UV2 are road data.
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS : TEXCOORD1;
            float4 tangentWS : TEXCOORD2;
            float2 uv : TEXCOORD3;
            float2 roadUS : TEXCOORD4;
            float2 roadWidths : TEXCOORD5;
            float2 lightmapUV : TEXCOORD6;
            half4 fogAndLight : TEXCOORD7;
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
            VertexNormalInputs n = GetVertexNormalInputs(input.normalOS, input.tangentOS);
            output.positionCS = p.positionCS;
            output.positionWS = p.positionWS;
            output.normalWS = n.normalWS;
            output.tangentWS = float4(n.tangentWS, input.tangentOS.w * GetOddNegativeScale());
            output.uv = input.groundMetres; // world metres (tiling in the fragment: two scales + worn layer)
            output.roadUS = input.roadUS;
            output.roadWidths = input.roadWidths;
            output.lightmapUV = input.lightmapUV * unity_LightmapST.xy + unity_LightmapST.zw;
            output.fogAndLight.x = ComputeFogFactor(p.positionCS.z);
            output.fogAndLight.yzw = VertexLighting(p.positionWS, n.normalWS);
            return output;
        }
        float3 ToWorld(Varyings input, float3 normalTS)
        {
            float3 n = normalize(input.normalWS);
            float3 t = normalize(input.tangentWS.xyz - n * dot(n, input.tangentWS.xyz));
            float3 b = cross(n, t) * input.tangentWS.w;
            return normalize(t * normalTS.x + b * normalTS.y + n * normalTS.z);
        }
        float3 SurfaceNormalWS(Varyings input)
        {
            return ToWorld(input, UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv / max(_Tiling, 0.001)), _BumpScale));
        }
        float Hash21(float2 p)
        {
            float3 q = frac(float3(p.x, p.y, p.x) * 0.1031);
            q += dot(q, q.yzx + 33.33);
            return frac((q.x + q.y) * q.z);
        }
        float ValueNoise(float2 p)
        {
            float2 cell = floor(p);
            float2 f = frac(p);
            f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(Hash21(cell), Hash21(cell + float2(1,0)), f.x),
                        lerp(Hash21(cell + float2(0,1)), Hash21(cell + float2(1,1)), f.x), f.y);
        }
        float MacroFBM(float2 p)
        {
            // Three octaves only; shared by sheen and brightness variation.
            return (ValueNoise(p) * 4.0 + ValueNoise(p * 2.03 + 17.1) * 2.0
                    + ValueNoise(p * 4.11 + 41.7)) / 7.0;
        }
        float RepairMask(float2 us, float2 widths)
        {
            float laneWidth = max(widths.y, 3.1);
            float2 size = float2(laneWidth, 60);
            float2 cell = floor(float2(us.x + widths.x, us.y) / size);
            float2 local = frac(float2(us.x + widths.x, us.y) / size) * size;
            float seed = Hash21(cell + 71.3);
            float enabled = step(1.0 - saturate(_PatchAmount), seed);
            float2 centre = size * float2(.35 + Hash21(cell+9.2)*.3, .25 + Hash21(cell+21.8)*.5);
            // Most are narrow longitudinal trench repairs; one fifth are small irregular repairs.
            float small = step(.8, Hash21(cell+53.6));
            float2 extent = lerp(float2(.35, 2.0 + seed*2.5), float2(.55,.65), small);
            float2 d = abs(local-centre)-extent;
            float broken = (ValueNoise(us*6.0 + cell)-.5)*.16;
            float distanceToEdge = max(d.x,d.y) + broken;
            float feather = max(_PatchFeather, fwidth(distanceToEdge));
            return enabled * (1-smoothstep(-feather*.5,feather*.5,distanceToEdge));
        }
        float SealMask(float2 us, float2 widths)
        {
            // Physical centimetre width, antialiased with coverage preserved at distance.
            float lane = max(widths.y,3.1);
            float joint = round((us.x+widths.x)/lane)*lane-widths.x;
            float wiggle = (ValueNoise(float2(us.y*.6,joint))-.5)*.09;
            float longitudinal = abs(us.x-joint-wiggle);
            float gate = smoothstep(.67,.8,ValueNoise(float2(us.y/9,joint+23)));
            float crossCell = floor(us.y/35);
            float transverse = abs(us.y-(crossCell+.3+Hash21(float2(crossCell,7))*.4)*35
                -(ValueNoise(float2(us.x*1.7,crossCell))-.5)*.12);
            float crossGate = step(.8,Hash21(float2(crossCell,11)));
            float aa = max(fwidth(longitudinal),.001);
            float halfWidth = clamp(_SealWidth,.01,.02)*.5;
            float along = (1-smoothstep(halfWidth-aa,halfWidth+aa,longitudinal))*min(1,halfWidth/aa)*gate;
            aa = max(fwidth(transverse),.001);
            float across = (1-smoothstep(halfWidth-aa,halfWidth+aa,transverse))*min(1,halfWidth/aa)*crossGate;
            return max(along,across);
        }
        float TrackMask(float2 us, float2 widths)
        {
            if (widths.x <= 0.0 || widths.y <= 0.0) return 0.0;
            float halfWidth = widths.x;
            float laneWidth = widths.y;
            float lane = floor((us.x + halfWidth) / laneWidth);
            float laneCentre = -halfWidth + (lane + 0.5) * laneWidth;
            float distanceToBand = abs(abs(us.x - laneCentre) - 0.9);
            float aa = max(fwidth(us.x), 0.015);
            // 0.55 m full width, including soft shoulders.
            float band = 1.0 - smoothstep(0.19 - aa, 0.275 + aa, distanceToBand);
            // (12 m cells: long, fading streaks — 3 m cells read as dark dashes on the cleaner aggregate)
            float breaks = smoothstep(0.25, 0.65, ValueNoise(float2(us.y * 0.08, lane * 7.1)));
            return band * breaks * (1.0 - smoothstep(halfWidth - 0.08, halfWidth, abs(us.x)));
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
            float macro = MacroFBM(input.positionWS.xz / max(_SheenScale, 0.001));
            float sheenMask = saturate(_SheenAmount * smoothstep(0.25, 0.75, macro));
            float tracks = TrackMask(input.roadUS, input.roadWidths);
            bool hasRoadFrame = input.roadWidths.x > 0.0 && input.roadWidths.y > 0.0;
            float repairs = RepairMask(hasRoadFrame ? input.roadUS : input.positionWS.xz, input.roadWidths);
            // fine aggregate (asphalt_track, ~2 m real size) at two scales / rotations: the 2.2 m repeat is broken up by a second
            // sample 2.7× larger and turned 37°; normalised by the map's mean so _BaseColor IS the mean albedo
            float2 uvA = input.uv / max(_Tiling, 0.001);
            float2 uvB = float2(input.uv.x * 0.7986 - input.uv.y * 0.6018, input.uv.x * 0.6018 + input.uv.y * 0.7986) / max(_Tiling * 2.7, 0.001) + 0.37;
            float3 fineA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvA).rgb, fineB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvB).rgb;
            // (luminance only: the map is a warm brown-black, divided per channel it turned the road mauve; the hue is _BaseColor's)
            float fineL = dot(fineA * 0.6 + fineB * 0.4, float3(0.2126, 0.7152, 0.0722));
            // mid-scale mottling (0.4–3 m: binder / aggregate unevenness, oil drops) — the aggregate alone averages out beyond ~10 m
            float mott = ValueNoise(input.uv * 0.11 + 7.1) * 0.45 + ValueNoise(input.uv * 0.45 - 3.3) * 0.35 + ValueNoise(input.uv * 1.9 + 1.7) * 0.2;
            float3 fine = lerp(1.0, fineL / max(_BaseMean, 1e-4), _FineContrast) * (1.0 + (mott - 0.5) * 0.36);
            float roughness = SAMPLE_TEXTURE2D(_RoughMap, sampler_RoughMap, uvA).r;
            float3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvA), _BumpScale);
            // older, cracked surface (asphalt_02) in patches of ~_WearScale m, world metres (a road-frame uv would seam at the
            // junction cores, which have none): its sealed cracks run north–south, across the D8 like thermal cracks
            float2 wp = input.uv;
            float wn = ValueNoise(input.positionWS.xz / max(_WearScale, 0.001) + 13.7) * 0.7 + ValueNoise(input.positionWS.xz / max(_WearScale * 0.31, 0.001) - 5.1) * 0.3;
            float wear = smoothstep(1.0 - _WearAmount - 0.08, 1.0 - _WearAmount + 0.08, wn);
            float3 albedo = fine;
            UNITY_BRANCH if (wear > 0.002)
            {
                float2 uvW = wp / max(_WearTiling, 0.001);
                float3 wornC = SAMPLE_TEXTURE2D(_WearMap, sampler_WearMap, uvW).rgb;
                float3 worn = lerp(dot(wornC, float3(0.2126, 0.7152, 0.0722)).xxx, wornC, 0.5) / max(_WearMean, 1e-4);
                albedo = lerp(albedo, worn, wear);
                float3 nW = UnpackNormalScale(SAMPLE_TEXTURE2D(_WearBump, sampler_WearMap, uvW), _BumpScale);
                nTS = normalize(lerp(nTS, nW, wear));
                roughness = lerp(roughness, 0.95, wear * 0.5);
            }
            albedo *= _BaseColor.rgb;
            float macroBig = ValueNoise(input.positionWS.xz / 95.0 + 3.3);
            albedo *= (1.0 + (macro * 2.0 - 1.0) * _ColorVar) * (1.0 + (macroBig * 2.0 - 1.0) * _ColorVar * 0.8);
            albedo *= (1.0 - 0.06 * sheenMask) * (1.0 + tracks * min(_TrackDarken,.05)) * (1.0 - 0.115 * repairs);
            float smoothness = saturate(lerp(_SmoothMin, _SmoothMax, sheenMask) * (1.0 - 0.6 * roughness));
            smoothness = saturate(smoothness + tracks * _TrackSmooth + repairs * 0.12);
            float dust = 0.0;
            if (hasRoadFrame)
                dust = smoothstep(input.roadWidths.x - 0.5, input.roadWidths.x, abs(input.roadUS.x)) * _EdgeDust;
            albedo = lerp(albedo, albedo * 1.55 + float3(0.06,0.05,0.035), dust);
            smoothness *= 1.0 - dust;
            // All details share this pass. No scene decals, projectors or extra draws.
            UNITY_BRANCH if (_CesteLowQuality < .5)
            {
                float2 frame = hasRoadFrame ? input.roadUS : input.positionWS.xz;
                float edge = hasRoadFrame ? smoothstep(input.roadWidths.x - .85, input.roadWidths.x, abs(frame.x)) : 0;
                albedo *= 1.0 - edge * .23;
                UNITY_BRANCH if (_CesteMaps.x > .5)
                {
                    float3 patch = SAMPLE_TEXTURE2D(_PatchMap,sampler_BaseMap,input.positionWS.xz/max(_DetailSize.x,.1)).rgb;
                    // Relative grain only: a dark source map must never replace the road with black.
                    float grain = dot(patch,float3(.2126,.7152,.0722));
                    albedo *= 1 + repairs * clamp((grain-.1)*.12,-.025,.025);
                }
                UNITY_BRANCH if (_CesteMaps.y > .5)
                {
                    float seal = SealMask(frame,input.roadWidths) * _SealOpacity;
                    albedo *= 1-seal*.22;
                    smoothness = saturate(smoothness + seal*.12);
                }
                UNITY_BRANCH if (_CesteMaps.z > .5 && hasRoadFrame)
                {
                    float laneCentreDist = abs(frac((frame.x + input.roadWidths.x) / input.roadWidths.y) - .5) * input.roadWidths.y;
                    float2 oilCell = float2((frame.x + input.roadWidths.x) / input.roadWidths.y, frame.y / 19.0);
                    float2 cell = floor(oilCell);
                    float2 oilUV = (frac(oilCell)-.5)*float2(input.roadWidths.y,19)/max(_OverlaySize.x,.1)+.5;
                    float4 oil = SAMPLE_TEXTURE2D(_OilMap, sampler_BaseMap, saturate(oilUV));
                    float inside = step(0,oilUV.x)*step(oilUV.x,1)*step(0,oilUV.y)*step(oilUV.y,1);
                    float stain = oil.a * inside * (1-smoothstep(.15,.8,laneCentreDist)) * step(.64,Hash21(cell+22));
                    albedo = lerp(albedo, albedo * .38, stain); smoothness = lerp(smoothness,.52,stain);
                }
                UNITY_BRANCH if (_CesteMaps.z > .5 && !hasRoadFrame)
                {
                    // Parking courts / stop areas without lane metadata use sparse world cells.
                    float2 cell = floor(input.positionWS.xz / 7.0);
                    float2 oilUV = (frac(input.positionWS.xz/7.0)-.5)*7/max(_OverlaySize.x,.1)+.5;
                    float4 oil = SAMPLE_TEXTURE2D(_OilMap,sampler_BaseMap,saturate(oilUV));
                    float inside = step(0,oilUV.x)*step(oilUV.x,1)*step(0,oilUV.y)*step(oilUV.y,1);
                    float stain = oil.a * inside * step(.82,Hash21(cell+12));
                    albedo *= 1-stain*.55; smoothness = lerp(smoothness,.45,stain);
                }
                UNITY_BRANCH if (_CesteMaps.w > .5)
                {
                    float4 sand = SAMPLE_TEXTURE2D(_DustMap, sampler_BaseMap, input.positionWS.xz / max(_OverlaySize.y,.1));
                    float sd = edge * sand.a * (.3 + .7 * macro);
                    albedo = lerp(albedo, sand.rgb * .7, sd * .6); smoothness *= 1-sd*.8;
                }
                UNITY_BRANCH if (hasRoadFrame && (_CesteCovers.x + _CesteCovers.y) > .5)
                {
                    // Manifest-sized covers every 47 m; grates at the edges every 29 m.
                    float2 cuv = float2((frame.x - .35) / max(_OverlaySize.z,.1) + .5, (frac(frame.y/47.0)-.5)*47.0/max(_OverlaySize.z,.1)+.5);
                    float2 duv = float2((abs(frame.x) - (input.roadWidths.x-.28))/max(_OverlaySize.w,.1)+.5, (frac(frame.y/29.0)-.5)*29.0/max(_OverlaySize.w,.1)+.5);
                    float cm = step(0,cuv.x)*step(cuv.x,1)*step(0,cuv.y)*step(cuv.y,1)*_CesteCovers.x;
                    float dm = step(0,duv.x)*step(duv.x,1)*step(0,duv.y)*step(duv.y,1)*_CesteCovers.y;
                    UNITY_BRANCH if (cm + dm > .01)
                    {
                        float4 cover = SAMPLE_TEXTURE2D(_CoverMap,sampler_BaseMap,saturate(cuv));
                        float4 drain = SAMPLE_TEXTURE2D(_DrainMap,sampler_BaseMap,saturate(duv));
                        float mask = saturate(cover.a*cm + drain.a*dm);
                        albedo = lerp(albedo, (cover.rgb*cm + drain.rgb*dm)/max(cm+dm,.001), mask);
                        smoothness = lerp(smoothness,.32,mask);
                    }
                }
            }
            UNITY_BRANCH if (_Wetness > 0.001)
            {
                float wet = _Wetness;
                // water stands in the tyre ruts, along the low edge (camber) and in noise-shaped dips; repairs sit a bit lower too
                float pn = ValueNoise(input.positionWS.xz * 0.21 + 5.3) * 0.65 + ValueNoise(input.positionWS.xz * 0.83 - 2.1) * 0.35;
                float edgeLow = hasRoadFrame ? smoothstep(input.roadWidths.x - 1.4, input.roadWidths.x - 0.3, abs(input.roadUS.x)) : 0.0;
                float camD = distance(input.positionWS, _WorldSpaceCameraPos);
                float puddle = smoothstep(0.64, 0.72, pn + tracks * 0.16 + edgeLow * 0.14 + repairs * 0.08) * smoothstep(0.35, 0.9, wet);
                puddle *= lerp(1.0, 0.3, saturate((camD - 30.0) / 70.0)); // far away the whole film reads as one sheen, not camouflage
                albedo *= lerp(1.0, 0.42, wet) * (1.0 - 0.3 * puddle);
                // (28. 11.: a 0.7 film mirrored the bright overcast over the whole road – it read white; the film is satin, puddles mirror)
                smoothness = lerp(smoothness, max(smoothness, 0.56 - 0.2 * dust), wet);
                smoothness = lerp(smoothness, 0.95, puddle);
                nTS = normalize(lerp(nTS, float3(0, 0, 1), saturate(wet * 0.45 + puddle)));
                // rain rings in the puddles: one random impact per 0.3 m cell, two layers; only close up (aliasing far away)
                float rip = puddle * _RainIntensity * saturate(1.0 - camD / 22.0);
                UNITY_BRANCH if (rip > 0.01)
                {
                    float2 ringN = 0;
                    [unroll] for (int L = 0; L < 2; L++)
                    {
                        float2 rp = input.positionWS.xz * (L == 0 ? 3.3 : 2.3) + L * 17.3;
                        float2 rc = floor(rp); float2 rf = frac(rp) - 0.5;
                        float h = Hash21(rc + L * 5.1);
                        float2 c = (float2(Hash21(rc + 3.1), Hash21(rc + 7.7)) - 0.5) * 0.5;
                        float ph = frac(_Time.y * (1.1 + 0.4 * L) + h);
                        float2 v = rf - c; float d = length(v) + 1e-4;
                        float r = ph * 0.42;
                        float band = saturate(1.0 - abs(d - r) / 0.035) * (1.0 - ph) * (1.0 - ph);
                        ringN += v / d * band;
                    }
                    nTS = normalize(nTS + float3(ringN * 0.5 * rip, 0));
                }
            }

            // hot dry asphalt, far away at a grazing angle: mirage patches that mirror the sky and drift (heat shimmer, no extra pass)
            UNITY_BRANCH if (_Heat > 0.001)
            {
                float hd = distance(input.positionWS, _WorldSpaceCameraPos);
                float3 hv = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float graze = saturate(1.0 - hv.y * 10.0);
                float farK = smoothstep(70.0, 170.0, hd) * graze * _Heat;
                UNITY_BRANCH if (farK > 0.01)
                {
                    float wob = ValueNoise(input.positionWS.xz * 0.045 + float2(_Time.y * 0.3, _Time.y * 0.17)) * 0.7
                              + ValueNoise(input.positionWS.xz * 0.16 - float2(_Time.y * 0.5, 0.0)) * 0.3;
                    float mir = farK * smoothstep(0.4, 0.62, wob);
                    smoothness = lerp(smoothness, 0.97, mir);
                    nTS = normalize(lerp(nTS, float3(0, 0, 1), mir));
                    albedo *= 1.0 - 0.6 * mir;
                }
            }

            InputData data = (InputData)0;
            data.positionWS = input.positionWS;
            data.positionCS = input.positionCS;
            data.normalWS = half3(ToWorld(input, nTS));
            data.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
            data.shadowCoord = ShadowCoordinates(input.positionWS);
            data.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogAndLight.x);
            data.vertexLighting = input.fogAndLight.yzw;
            #if defined(LIGHTMAP_ON)
                data.bakedGI = SampleLightmap(input.lightmapUV, float2(0,0), data.normalWS);
            #else
                data.bakedGI = SampleSH(data.normalWS);
            #endif
            data.shadowMask = SAMPLE_SHADOWMASK(input.lightmapUV);
            data.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            SurfaceData surface = (SurfaceData)0;
            surface.albedo = half3(albedo);
            surface.alpha = 1.0;
            surface.metallic = 0.0;
            surface.smoothness = half(smoothness);
            surface.normalTS = half3(0,0,1); // data.normalWS already contains the mapped normal.
            surface.occlusion = 1.0;
            half4 result = UniversalFragmentPBR(data, surface);
            result.rgb = MixFog(result.rgb, data.fogCoord);
            return result;
        }
        float3 _LightDirection;
        float3 _LightPosition;
        Varyings ShadowVertex(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            float3 p = TransformObjectToWorld(input.positionOS.xyz);
            float3 n = TransformObjectToWorldNormal(input.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDir = normalize(_LightPosition - p);
            #else
                float3 lightDir = _LightDirection;
            #endif
            output.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(p, n, lightDir)));
            return output;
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
            float3 n = SurfaceNormalWS(input);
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
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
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
