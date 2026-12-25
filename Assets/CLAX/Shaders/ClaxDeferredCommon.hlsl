#ifndef CLAX_DEFERRED_COMMON_INCLUDED
#define CLAX_DEFERRED_COMMON_INCLUDED

#include "UnityCG.cginc"
#include "ClaxDeferredLighting.hlsl"

float4 _ClaxDisplay;
float4 _ClaxDepthRows;
float4x4 _ClaxClipToView;
float4x4 _ClaxViewToWorld;
float4 _ClaxCameraWS;
float4 _ClaxSunDirection;
float4 _ClaxSunRGB;
float4 _ClaxPointPositionRadius;
float4 _ClaxPointRGB;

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

// The same row reflection maps in either direction.
int2 ClaxMapRow(int2 pixel)
{
    if (_ClaxDisplay.w < 0.5)
        pixel.y = (int) _ClaxDisplay.y - 1 - pixel.y;
    return pixel;
}

float4 ClaxShade(int2 pixel, ClaxSurface surface, float eyeZ)
{
    float3 positionWS, viewWS;
    if (!ClaxReconstruct(pixel, _ClaxDisplay.xy, eyeZ, _ClaxClipToView,
        _ClaxViewToWorld, _ClaxCameraWS.xyz, positionWS, viewWS))
        return float4(1, 0, 1, 1);

    float3 color;
    if (!ClaxEvaluateLighting(surface, positionWS, viewWS,
        _ClaxSunDirection.xyz, _ClaxSunRGB.xyz, _ClaxPointPositionRadius,
        _ClaxPointRGB.xyz, color))
        return float4(1, 0, 1, 1);
    return float4(color, 1);
}

#endif