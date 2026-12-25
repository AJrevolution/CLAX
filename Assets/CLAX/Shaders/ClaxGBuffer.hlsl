#ifndef CLAX_GBUFFER_INCLUDED
#define CLAX_GBUFFER_INCLUDED

#if defined(CLAX_G1_OCT8)
#include "ClaxNormalPacking.hlsl"
#endif

float4x4 _ClaxStoredVP;

struct StoredVertex
{
    float4 positionCS : SV_POSITION;
    float3 albedo : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
};

struct StoredTargets
{
    float4 surface : SV_Target0;
#if defined(CLAX_G1_OCT8)
    float2 octNormal : SV_Target1;
#else
    float4 normalRoughness : SV_Target1;
#endif
};

StoredVertex ProjectStored(float3 positionWS, float3 normalWS, float3 albedo)
{
    StoredVertex output;
    output.positionCS = mul(_ClaxStoredVP, float4(positionWS, 1.0));
    output.albedo = albedo;
    output.normalWS = normalWS;
    return output;
}

StoredTargets PackStored(StoredVertex input, float code, float roughness)
{
    StoredTargets output;
    output.surface = float4(input.albedo, code);
#if defined(CLAX_G1_OCT8)
    // RG stores only the normal. Roughness is fixed per class.
    if (!ClaxEncodeOct(input.normalWS, output.octNormal))
        output.surface.a = 1.0 / 255.0;
#else
    output.normalRoughness = float4(0.5 * normalize(input.normalWS) + 0.5, roughness);
#endif
    return output;
}

#endif