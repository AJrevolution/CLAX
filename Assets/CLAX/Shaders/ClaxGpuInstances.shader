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

        Pass
        {
            Name "GpuInstancesRigid"
            Tags { "LightMode" = "ClaxGpuInstancesRigid" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RigidVert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup

            #include "RigidAnimationVertex.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "GpuInstancesRigidCulled"
            Tags { "LightMode" = "ClaxGpuInstancesRigidCulled" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RigidVert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup

            #define CLAX_COMPACTED 1
            #include "RigidAnimationVertex.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "GpuInstancesRigidGBuffer"
            Tags { "LightMode" = "ClaxGpuInstancesRigidGBuffer" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RigidVert
            #pragma fragment RigidStoredFrag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #pragma multi_compile _ CLAX_G1_OCT8

            #define CLAX_STORED 1
            #include "RigidAnimationVertex.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "GpuInstancesRigidCulledGBuffer"
            Tags { "LightMode" = "ClaxGpuInstancesRigidCulledGBuffer" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RigidVert
            #pragma fragment RigidStoredFrag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #pragma multi_compile _ CLAX_G1_OCT8

            #define CLAX_COMPACTED 1
            #define CLAX_STORED 1
            #include "RigidAnimationVertex.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}