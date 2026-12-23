#ifndef CLAX_RIGID_ANIMATION_VERTEX_INCLUDED
#define CLAX_RIGID_ANIMATION_VERTEX_INCLUDED

#include "InstanceVertex.hlsl"
#include "AnimationState.hlsl"

struct RigidPartPose
{
    float4 rotation;
    float4 translation;
};

StructuredBuffer<RigidPartPose> _RigidPartPoses;
StructuredBuffer<AnimationState> _AnimationStates;

struct RigidAttributes
{
    float3 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 ids : TEXCOORD1;
    uint instanceID : SV_InstanceID;
};

float3 RigidAlbedo(float3 primary, uint part)
{
    if (part == 1u)
        return lerp(primary, float3(0.84, 0.94, 1.0), 0.65);
    if (part == 2u || part == 3u)
        return 0.73 * primary;
    if (part == 4u)
        return 0.19 * primary;
    return primary;
}

Varyings BuildRigidVertex(RigidAttributes input, uint logicalId)
{
    AnimationState state = _AnimationStates[logicalId];
    uint part = (uint) input.ids.x;
    RigidPartPose pose = _RigidPartPoses[state.poseBase + part];
    InstanceData instance = _Instances[logicalId];

    Attributes rootInput;
    rootInput.positionOS = RotateByQuaternion(input.positionOS, pose.rotation) + pose.translation.xyz;
    rootInput.instanceID = logicalId;

    Varyings output = BuildInstanceVertex(rootInput, instance);
    float3 normalOS = RotateByQuaternion(input.normalOS, pose.rotation);
    float3 normalWS = normalize(RotateByQuaternion(normalOS, instance.rotation));
    float shade = 0.25 + 0.75 * saturate(dot(normalWS, normalize(float3(0.4, 0.8, -0.5))));
    output.color = float4(RigidAlbedo(instance.color.rgb, part) * shade, 1.0);
    return output;
}

#endif