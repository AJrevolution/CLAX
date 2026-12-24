#ifndef CLAX_GBUFFER_INCLUDED
#define CLAX_GBUFFER_INCLUDED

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
    float4 normalRoughness : SV_Target1;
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
    output.normalRoughness = float4(0.5 * normalize(input.normalWS) + 0.5, roughness);
    return output;
}

#endif