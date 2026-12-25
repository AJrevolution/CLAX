#ifndef CLAX_STORED_INPUT_INCLUDED
#define CLAX_STORED_INPUT_INCLUDED

#include "ClaxDeferredCommon.hlsl"

Texture2D<float4> _ClaxG0;
#if defined(CLAX_G1_OCT8)
#include "ClaxNormalPacking.hlsl"
Texture2D<float2> _ClaxG1;
#else
Texture2D<float4> _ClaxG1;
#endif
Texture2D<float> _ClaxDepth;

int2 LogicalPixel(float2 topUV, out int mode)
{
    int2 size = (int2) _ClaxDisplay.xy;
    int2 pixel = ClaxScreenPixel(topUV);
    mode = (int) _ClaxDisplay.z;
    if (mode == 1)
    {
        int2 split = (size + 1) / 2;
        bool right = pixel.x >= split.x;
        bool bottom = pixel.y >= split.y;
        int2 origin = int2(right ? split.x : 0, bottom ? split.y : 0);
        int2 extent = int2(right ? size.x : split.x, bottom ? size.y : split.y) - origin;
        mode = 2 + (right ? 1 : 0) + (bottom ? 2 : 0);
        pixel = ((2 * (pixel - origin) + 1) * size) / (2 * extent);
    }

    return clamp(pixel, int2(0, 0), size - 1);
}

struct StoredPixel
{
    uint code;
    ClaxSurface surface;
    float eyeZ;
};

bool ReadStored(int2 pixel, out StoredPixel data)
{
    data = (StoredPixel) 0;
    int3 address = int3(ClaxMapRow(pixel), 0);

    float4 g0 = _ClaxG0.Load(address);
    data.code = ClaxSurfaceCode(g0.a);
    if (data.code == 0u)
        return true;

   #if defined(CLAX_G1_OCT8)
    if (data.code != 128u && data.code != 255u)
        return false;

    float2 rg = _ClaxG1.Load(address).xy;
    if (!ClaxDecodeOct(rg, data.surface.normalWS))
        return false;

    data.surface.albedo = g0.rgb;
    // All rigid parts share one roughness. The deck has its own.
    data.surface.roughness = (data.code == 128u ? 204.0 : 102.0) / 255.0;
    float raw = _ClaxDepth.Load(address);
#else
    float4 g1 = _ClaxG1.Load(address);
    float raw = _ClaxDepth.Load(address);
    if (!ClaxDecodeSurface(data.code, g0.rgb, g1, data.surface))
        return false;
#endif

#if defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES3)
        float2 clipScaleBias = float2(2.0, -1.0);
#else
    float2 clipScaleBias = float2(1.0, 0.0);
#endif
    return ClaxEyeDepth(raw, clipScaleBias, _ClaxDepthRows, _ProjectionParams.yz, data.eyeZ);
}

#endif