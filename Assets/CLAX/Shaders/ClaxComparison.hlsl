#ifndef CLAX_COMPARISON_INCLUDED
#define CLAX_COMPARISON_INCLUDED

#define CLAX_ARENA_FIELD 1
#include "ClaxDeferredShading.hlsl"
#include "ClaxNormalPacking.hlsl"

float4 _ClaxPlanes;

float4 CompareVert(uint id : SV_VertexID) : SV_POSITION
{
    float2 uv = float2((id << 1u) & 2u, id & 2u);
    return float4(uv * 2.0 - 1.0, 0.5, 1.0);
}

float4 CompareShade(int2 pixel, float4 g0, float4 g1, float raw)
{
    uint code = ClaxSurfaceCode(g0.a);
    if (code == 0u)
        return float4(0, 0, 0, 1);

    ClaxSurface surface;
#if defined(CLAX_G1_OCT8)
    if (code != 128u && code != 255u)
        return float4(1, 0, 1, 1);
    if (!ClaxDecodeOct(g1.rg, surface.normalWS))
        return float4(1, 0, 1, 1);
    surface.albedo = g0.rgb;
    surface.roughness = (code == 128u ? 204.0 : 102.0) / 255.0;
#else
    if (!ClaxDecodeSurface(code, g0.rgb, g1, surface))
        return float4(1, 0, 1, 1);
#endif

    float eyeZ;
    if (!ClaxEyeDepth(raw, float2(1, 0), _ClaxDepthRows, _ClaxPlanes.xy, eyeZ))
        return float4(1, 0, 1, 1);

    return ClaxShade(ClaxMapRow(pixel), surface, eyeZ);
}

#endif