#ifndef CLAX_DEFERRED_COMMON_INCLUDED
#define CLAX_DEFERRED_COMMON_INCLUDED

#include "UnityCG.cginc"
#include "ClaxDeferredShading.hlsl"

struct Interpolators
{
    float4 positionCS : SV_POSITION;
    float2 topUV : TEXCOORD0;
};

Interpolators Vert(uint id : SV_VertexID)
{
    float2 uv = float2((id << 1u) & 2u, id & 2u);
    float4 view = mul(_ClaxClipToView, float4(uv * 2.0 - 1.0, 0.0, 1.0));
    Interpolators output;
    // Preserve Unity's presentation transform, including surface rotation.
    output.positionCS = mul(UNITY_MATRIX_P, view);
    output.topUV = float2(uv.x, 1.0 - uv.y);
    return output;
}

int2 ClaxScreenPixel(float2 topUV)
{
    int2 size = (int2) _ClaxDisplay.xy;
    return min((int2) (saturate(topUV) * size), size - 1);
}

#endif