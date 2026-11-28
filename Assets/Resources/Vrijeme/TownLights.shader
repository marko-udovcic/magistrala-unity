Shader "Magistrala/TownLights"
{
    // Far town lights at night (TownLights.cs): each point a camera-facing quad about 1.5 px wide at any distance, faded in beyond
    // ~0.7 km, dimmed by distance haze, × the global _WindowLights (LightPreset.LampLevel). Additive, depth-tested (hills and houses
    // hide them), no depth write. In Resources so the player keeps it.
    Properties { _Intensity("Intensity", Float) = 3 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend One One ZWrite Off Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Intensity, _WindowLights;
            struct A { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct V { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            V vert(A i)
            {
                V o;
                float3 w = TransformObjectToWorld(i.positionOS.xyz);
                float d = distance(w, _WorldSpaceCameraPos);
                float4 c = TransformWorldToHClip(w);
                // ~1.5 px half-size whatever the distance (clip space: pixels × 2 / screen size × w)
                float2 px = 1.6 * 2.0 / _ScreenParams.xy;
                c.xy += i.uv * px * c.w;
                o.positionCS = c; o.uv = i.uv;
                float k = smoothstep(650.0, 1100.0, d) * exp(-d * 0.00011) * _WindowLights * (i.color.a);
                o.color = half4(i.color.rgb * k * _Intensity, 1);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                float r = saturate(1.0 - dot(i.uv, i.uv));
                return half4(i.color.rgb * r * r, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
