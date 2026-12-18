#ifndef CLAX_MECHANICAL_ANIMATION_PROBE_INCLUDED
#define CLAX_MECHANICAL_ANIMATION_PROBE_INCLUDED

#include "InstanceVertex.hlsl"

int _ProbeFrame;

#if defined(CLAX_PROBE_RIGID)
struct PartPose
{
    float4 rotation;
    float4 translation;
};
StructuredBuffer<PartPose> _ProbePoses;
#elif defined(CLAX_PROBE_VAT)
Texture2D<float4> _ProbePositions;
Texture2D<float4> _ProbeNormals;
#endif

#if defined(CLAX_PROBE_CULLED)
StructuredBuffer<uint> _VisibleIndices;
#endif

struct ProbeAttributes
{
    float3 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 ids : TEXCOORD1;
    uint instanceID : SV_InstanceID;
};

void SamplePose(ProbeAttributes input, out float3 p, out float3 n)
{
#if defined(CLAX_PROBE_RIGID)
    uint part = (uint)input.ids.x;
    PartPose pose = _ProbePoses[(uint)_ProbeFrame * 5u + part];
    p = RotateByQuaternion(input.positionOS, pose.rotation) + pose.translation.xyz;
    n = RotateByQuaternion(input.normalOS, pose.rotation);
#elif defined(CLAX_PROBE_VAT)
    int3 texel = int3((int)input.ids.y, _ProbeFrame, 0);
    p = _ProbePositions.Load(texel).xyz;
    n = normalize(_ProbeNormals.Load(texel).xyz);
#endif
}

Varyings ProbeVert(ProbeAttributes input)
{
    uint index = input.instanceID;
#if defined(CLAX_PROBE_CULLED)
    index = _VisibleIndices[index];
#endif
    InstanceData instance = _Instances[index];
    float3 p;
    float3 n;
    SamplePose(input, p, n);

    Attributes rootInput;
    rootInput.positionOS = p;
    rootInput.instanceID = input.instanceID;
    Varyings output = BuildInstanceVertex(rootInput, instance);
    float3 normalWS = normalize(RotateByQuaternion(n, instance.rotation));
    float shade = 0.25 + 0.75 * saturate(dot(normalWS, normalize(float3(0.4, 0.8, -0.5))));
    output.color.rgb *= shade;
    return output;
}

#endif