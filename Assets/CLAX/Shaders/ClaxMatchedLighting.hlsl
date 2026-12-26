#ifndef CLAX_MATCHED_LIGHTING_INCLUDED
#define CLAX_MATCHED_LIGHTING_INCLUDED

#include "ClaxDeferredShading.hlsl"

Texture2D<float4> _ClaxG0;
Texture2D<float4> _ClaxG1;
Texture2D<float> _ClaxDepth;
float4 _ClaxPlanes;

float4 ClaxLightTexel(int2 texel)
{
    int3 address = int3(texel, 0);
    float4 g0 = _ClaxG0.Load(address);
    uint code = ClaxSurfaceCode(g0.a);
    if (code == 0u)
        return float4(0, 0, 0, 1);

    ClaxSurface surface;
    if (!ClaxDecodeSurface(code, g0.rgb, _ClaxG1.Load(address), surface))
        return float4(1, 0, 1, 1);

    float raw = _ClaxDepth.Load(address);
    float eyeZ;
    if (!ClaxEyeDepth(raw, float2(1, 0), _ClaxDepthRows, _ClaxPlanes.xy, eyeZ))
        return float4(1, 0, 1, 1);

    // Only reconstruction uses the logical row.
    return ClaxShade(ClaxMapRow(texel), surface, eyeZ);
}

#endif