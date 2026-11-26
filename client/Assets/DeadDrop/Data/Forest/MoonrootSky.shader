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

            float Hash(float2 cell)
            {
                float3 p = frac(cell.xyx * .1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 ray = normalize(input.ray);
                float elevation = saturate(ray.y);
                float skyBlend = smoothstep(0, .78, elevation);
                half3 sky = lerp(_Horizon.rgb, _Zenith.rgb, skyBlend);
                float3 moon = normalize(float3(.94, .31, .24));
                float distanceToMoon = length(ray - moon);
                float disc = 1 - smoothstep(.039, .0415, distanceToMoon);
                float glow = exp(-distanceToMoon * 15) * .16 + exp(-distanceToMoon * 43) * .23;
                float longitude = atan2(ray.z, ray.x);
                float drift = _Time.y * .024;
                float clouds = sin(elevation * 31 + sin(longitude * 13 + drift) * 1.15
                    + sin(longitude * 7 + elevation * 6) * 1.35);
                clouds += sin(elevation * 61 + longitude * 19 + drift * 1.3) * .24;
                float wisps = smoothstep(.49, 1.12, clouds) * smoothstep(.025, .10, elevation)
                    * (1 - smoothstep(.17, .52, elevation));

                // Angular cells keep the stars anchored in the sky while the camera rotates.
                float2 cells = float2(longitude, elevation) * float2(51, 107);
                float starSeed = Hash(floor(cells));
                float2 star = float2(starSeed, frac(starSeed * 11.37)) * .52 + .24;
                float pin = (1 - smoothstep(.035, .13, length(frac(cells) - star))) * step(.966, starSeed);
                sky += _MoonTint.rgb * pin * .36 * smoothstep(.18, .48, elevation)
                    * (1 - wisps) * smoothstep(.05, .14, distanceToMoon);

                float2 lunar = (ray.zy - moon.zy) / .041;
                float maria = sin(lunar.x * 9 + lunar.y * 5) * sin(lunar.y * 12 - lunar.x * 2);
                float limb = 1 - smoothstep(.007, .038, distanceToMoon);
                float moonLight = (.77 + maria * .11 + limb * .23) * (1 - .63 * wisps);
                sky += _MoonTint.rgb * (disc * moonLight + glow + wisps * .061);
                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
