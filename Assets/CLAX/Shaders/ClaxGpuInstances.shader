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
            Name "ProbeRigidFixed"
            Tags { "LightMode" = "ClaxProbeRigidFixed" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ProbeVert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #define CLAX_PROBE_RIGID 1
            #include "MechanicalAnimationProbe.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ProbeRigidCulled"
            Tags { "LightMode" = "ClaxProbeRigidCulled" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ProbeVert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #define CLAX_PROBE_RIGID 1
            #define CLAX_PROBE_CULLED 1
            #include "MechanicalAnimationProbe.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ProbeVatFixed"
            Tags { "LightMode" = "ClaxProbeVatFixed" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ProbeVert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #define CLAX_PROBE_VAT 1
            #include "MechanicalAnimationProbe.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ProbeVatCulled"
            Tags { "LightMode" = "ClaxProbeVatCulled" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ProbeVert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #define CLAX_PROBE_VAT 1
            #define CLAX_PROBE_CULLED 1
            #include "MechanicalAnimationProbe.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}