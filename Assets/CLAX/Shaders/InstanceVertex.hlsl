#ifndef CLAX_INSTANCE_VERTEX_INCLUDED
#define CLAX_INSTANCE_VERTEX_INCLUDED

#include "UnityCG.cginc"
#include "InstanceData.hlsl"

StructuredBuffer<InstanceData> _Instances;

void Setup()
{
}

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

float3 InstancePositionWS(float3 positionOS, InstanceData instance)
{
    return RotateByQuaternion(positionOS * instance.positionScale.w, instance.rotation)
        + instance.positionScale.xyz;
}

Varyings BuildInstanceVertex(Attributes input, InstanceData instance)
{
    float3 positionWS = InstancePositionWS(input.positionOS, instance);

    Varyings output;
    output.positionCS = mul(UNITY_MATRIX_VP, float4(positionWS, 1.0));
    output.color = instance.color;
    return output;
}

float4 Frag(Varyings input) : SV_Target
{
    return float4(input.color.rgb, 1.0);
}

#endif