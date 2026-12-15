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

        Pass
        {
            Name "GpuInstances"
            Tags { "LightMode" = "ClaxGpuInstances" }

            Cull Back
            ZWrite On
            ZTest LEqual
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup

            #include "UnityCG.cginc"

            struct InstanceData
            {
                float4 positionScale;
                float4 rotation;
                float4 color;
            };

            StructuredBuffer<InstanceData> _Instances;

            // Procedural instancing variant hook. We do not populate Unity's
            // object matrices: all instance transforms are explicit below.
            void Setup() { }

            struct Attributes
            {
                float3 positionOS : POSITION;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR0;
            };

            float3 RotateByQuaternion(float3 p, float4 q)
            {
                float3 t = 2.0 * cross(q.xyz, p);
                return p + q.w * t + cross(q.xyz, t);
            }

            Varyings Vert(Attributes input)
            {
                // Raw non-XR draw instance ID; no Unity object matrix or
                // per-instance constant-buffer arrays are consumed here.
                InstanceData instance = _Instances[input.instanceID];
                float3 scaled = input.positionOS * instance.positionScale.w;
                float3 positionWS = RotateByQuaternion(scaled, instance.rotation)
                                    + instance.positionScale.xyz;

                Varyings output;
                output.positionCS = mul(UNITY_MATRIX_VP, float4(positionWS, 1.0));
                output.color = instance.color;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                return float4(input.color.rgb, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}