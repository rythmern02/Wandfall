Shader "Dead Drop/Moonroot Sky"
{
    Properties
    {
        _Horizon("Horizon", Color) = (.10,.18,.23,1)
        _Zenith("Zenith", Color) = (.025,.043,.085,1)
        _MoonTint("Moon", Color) = (.55,.84,1,1)
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Horizon;
                half4 _Zenith;
                half4 _MoonTint;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 ray : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.ray = input.positionOS.xyz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 ray = normalize(input.ray);
                float elevation = saturate(ray.y);
                float skyBlend = smoothstep(0, .78, elevation);
                half3 sky = lerp(_Horizon.rgb, _Zenith.rgb, skyBlend);
                float3 moon = normalize(float3(.94, .24, .24));
                float distanceToMoon = length(ray - moon);
                float disc = 1 - smoothstep(.036, .045, distanceToMoon);
                float glow = exp(-distanceToMoon * 12) * .21;
                float longitude = atan2(ray.z, ray.x);
                float clouds = sin(elevation * 27 + sin(longitude * 13) * .95
                    + sin(longitude * 7 + elevation * 6) * 1.2);
                float wisps = smoothstep(.28, 1, clouds) * smoothstep(.025, .12, elevation)
                    * (1 - smoothstep(.10, .32, elevation));
                sky += _MoonTint.rgb * (disc * (.85 - wisps * .55) + glow + wisps * .032);
                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
