Shader "Dead Drop/Moonroot Atmosphere"
{
    Properties
    {
        _BaseColor("Tint", Color) = (.42,.65,.67,1)
        _Density("Opacity", Range(0,1)) = .24
        _Drift("Drift", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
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
                half4 _BaseColor;
                half _Density;
                half _Drift;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 offsetUV = input.uv * 2 - 1;
                float scroll = _Time.y * .57;
                float curls = sin(offsetUV.x * 4.8 + offsetUV.y * 1.2 + scroll) *
                    sin(offsetUV.x * 2.5 - offsetUV.y * 4.4 - scroll * .62);
                float edge = saturate(1 - dot(offsetUV, offsetUV));
                float haze = edge * edge * (.62 + curls * .26);
                float spark = edge * edge * edge;
                float opacity = lerp(spark, haze, _Drift) * _Density;
                return half4(_BaseColor.rgb, opacity);
            }
            ENDHLSL
        }
    }
}
