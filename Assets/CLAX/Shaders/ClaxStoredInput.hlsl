#ifndef CLAX_STORED_INPUT_INCLUDED
#define CLAX_STORED_INPUT_INCLUDED

#include "UnityCG.cginc"
#include "ClaxDeferredLighting.hlsl"

Texture2D<float4> _ClaxG0;
Texture2D<float4> _ClaxG1;
Texture2D<float> _ClaxDepth;
float4 _ClaxDisplay;
float4 _ClaxDepthRows;
float4x4 _ClaxClipToView;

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

int2 LogicalPixel(float2 topUV, out int mode)
{
    int2 size = (int2) _ClaxDisplay.xy;
    int2 pixel = min((int2) (saturate(topUV) * size), size - 1);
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
    int3 address = int3(pixel, 0);
    if (_ClaxDisplay.w < 0.5)
        address.y = (int) _ClaxDisplay.y - 1 - pixel.y;

    float4 g0 = _ClaxG0.Load(address);
    data.code = ClaxSurfaceCode(g0.a);
    if (data.code == 0u)
        return true;

    float4 g1 = _ClaxG1.Load(address);
    float raw = _ClaxDepth.Load(address);
    if (!ClaxDecodeSurface(data.code, g0.rgb, g1, data.surface))
        return false;

#if defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES3)
        float2 clipScaleBias = float2(2.0, -1.0);
#else
    float2 clipScaleBias = float2(1.0, 0.0);
#endif
    return ClaxEyeDepth(raw, clipScaleBias, _ClaxDepthRows, _ProjectionParams.yz, data.eyeZ);
}

#endif