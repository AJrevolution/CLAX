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

#if defined(CLAX_COMPACTED)
StructuredBuffer<uint> _VisibleIndices;
#endif

struct RigidSurface
{
    float3 positionWS;
    float3 normalWS;
    float3 albedo;
};

RigidSurface EvaluateRigid(RigidAttributes input)
{
    uint logicalId = input.instanceID;
#if defined(CLAX_COMPACTED)
    logicalId = _VisibleIndices[logicalId];
#endif
    AnimationState state = _AnimationStates[logicalId];
    uint part = (uint) input.ids.x;
    RigidPartPose pose = _RigidPartPoses[state.poseBase + part];
    InstanceData instance = _Instances[logicalId];
    float3 positionOS = RotateByQuaternion(input.positionOS, pose.rotation) + pose.translation.xyz;
    float3 normalOS = RotateByQuaternion(input.normalOS, pose.rotation);

    RigidSurface surface;
    surface.positionWS = InstancePositionWS(positionOS, instance);
    surface.normalWS = normalize(RotateByQuaternion(normalOS, instance.rotation));
    surface.albedo = RigidAlbedo(instance.color.rgb, part);
    return surface;
}

#if defined(CLAX_STORED)
#include "ClaxGBuffer.hlsl"

StoredVertex RigidVert(RigidAttributes input)
{
    RigidSurface s = EvaluateRigid(input);
    return ProjectStored(s.positionWS, s.normalWS, s.albedo);
}

StoredTargets RigidStoredFrag(StoredVertex input)
{
    return PackStored(input, 1.0, 0.40);
}
#else
Varyings RigidVert(RigidAttributes input)
{
    RigidSurface s = EvaluateRigid(input);
    float shade = 0.25 + 0.75 * saturate(dot(s.normalWS, normalize(float3(0.4, 0.8, -0.5))));
    Varyings output;
    output.positionCS = mul(UNITY_MATRIX_VP, float4(s.positionWS, 1.0));
    output.color = float4(s.albedo * shade, 1.0);
    return output;
}
#endif

#endif