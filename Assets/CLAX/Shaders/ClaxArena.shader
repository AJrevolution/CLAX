Shader "CLAX/Arena"
{
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "ClaxRenderPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "Opaque"
            Tags { "LightMode" = "ClaxOpaque" }

            Cull Back
            ZWrite On
            ZTest LEqual
            Blend Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "UnityCG.cginc"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 color : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.color = input.color.rgb;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                return float4(input.color, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}