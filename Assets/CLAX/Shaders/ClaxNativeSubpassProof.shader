Shader "CLAX/NativeSubpassProof"
{
    SubShader
    {
        Tags { "RenderPipeline" = "ClaxRenderPipeline" }

        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off

        HLSLINCLUDE
        #include "HLSLSupport.cginc"

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        Varyings FullscreenVert(uint vertexID : SV_VertexID)
        {
            Varyings output;
            float2 uv = float2((vertexID << 1u) & 2u, vertexID & 2u);
            output.positionCS = float4(uv * 2.0 - 1.0, 0.5, 1.0);
            output.uv = uv;
            return output;
        }
        ENDHLSL

        Pass
        {
            Name "WritePattern"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex FullscreenVert
            #pragma fragment WritePatternFrag

            float4 WritePatternFrag(Varyings input) : SV_Target
            {
                if (input.uv.x < 0.25)
                    return float4(1.0, 0.0, 0.0, 1.0);
                if (input.uv.x < 0.625)
                    return float4(0.0, 1.0, 0.0, 1.0);
                return float4(0.0, 0.0, 1.0, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "RemapInput"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex FullscreenVert
            #pragma fragment RemapInputFrag

            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(0);

            float4 RemapInputFrag(Varyings input) : SV_Target
            {
                float4 source = UNITY_READ_FRAMEBUFFER_INPUT(0, input.positionCS);
                return float4(source.gbr, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}