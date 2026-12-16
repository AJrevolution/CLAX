Shader "CLAX/GpuInstances"
{
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "ClaxRenderPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Cull Back
        ZWrite On
        ZTest LEqual
        Blend Off

        Pass
        {
            Name "GpuInstances"
            Tags { "LightMode" = "ClaxGpuInstances" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup

            #include "InstanceVertex.hlsl"

            Varyings Vert(Attributes input)
            {
                return BuildInstanceVertex(input, _Instances[input.instanceID]);
            }
            ENDHLSL
        }
        
        Pass
        {
            Name "GpuInstancesCulled"
            Tags { "LightMode" = "ClaxGpuInstancesCulled" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup

            #include "InstanceVertex.hlsl"

            StructuredBuffer<uint> _VisibleIndices;

            Varyings Vert(Attributes input)
            {
                uint index = _VisibleIndices[input.instanceID];
                return BuildInstanceVertex(input, _Instances[index]);
            }
            ENDHLSL
        }
    }
    FallBack Off
}