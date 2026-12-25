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

        Pass
        {
            Name "ArenaGBuffer"
            Tags { "LightMode" = "ClaxGBuffer" }
            Cull Back
            ZWrite On
            ZTest LEqual
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex StoredDeckVert
            #pragma fragment StoredDeckFrag
            #pragma multi_compile _ CLAX_G1_OCT8
            #include "UnityCG.cginc"
            #include "ClaxGBuffer.hlsl"

            struct DeckInput
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
            };

            StoredVertex StoredDeckVert(DeckInput input)
            {
                float3 world = mul(unity_ObjectToWorld, float4(input.positionOS, 1.0)).xyz;
                return ProjectStored(world, UnityObjectToWorldNormal(input.normalOS), input.color.rgb);
            }

            StoredTargets StoredDeckFrag(StoredVertex input)
            {
                return PackStored(input, 128.0 / 255.0, 0.80);
            }
            ENDHLSL
        }
    }
    FallBack Off
}