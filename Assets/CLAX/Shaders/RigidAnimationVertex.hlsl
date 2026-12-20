#ifndef CLAX_RIGID_ANIMATION_VERTEX_INCLUDED
#define CLAX_RIGID_ANIMATION_VERTEX_INCLUDED

#include "InstanceVertex.hlsl"

struct RigidPartPose
{
    float4 rotation;
    float4 translation;
};

StructuredBuffer<RigidPartPose> _RigidPartPoses;
int _RigidPartCount;
int _RigidFrameCount;
int _RigidBaseTick;

struct RigidAttributes
{
    float3 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 ids : TEXCOORD1;
    uint instanceID : SV_InstanceID;
};

Varyings BuildRigidVertex(RigidAttributes input, uint logicalId)
{
    uint frameCount = (uint) _RigidFrameCount;
    uint frame = ((uint) _RigidBaseTick + logicalId % frameCount) % frameCount;
    uint part = (uint) input.ids.x;
    RigidPartPose pose = _RigidPartPoses[frame * (uint) _RigidPartCount + part];
    InstanceData instance = _Instances[logicalId];

    Attributes rootInput;
    rootInput.positionOS = RotateByQuaternion(input.positionOS, pose.rotation) + pose.translation.xyz;
    rootInput.instanceID = logicalId;

    Varyings output = BuildInstanceVertex(rootInput, instance);
    float3 normalOS = RotateByQuaternion(input.normalOS, pose.rotation);
    float3 normalWS = normalize(RotateByQuaternion(normalOS, instance.rotation));
    float shade = 0.25 + 0.75 * saturate(dot(normalWS, normalize(float3(0.4, 0.8, -0.5))));
    output.color.rgb *= shade;
    return output;
}

#endif