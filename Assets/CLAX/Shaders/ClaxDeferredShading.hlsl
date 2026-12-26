#ifndef CLAX_DEFERRED_SHADING_INCLUDED
#define CLAX_DEFERRED_SHADING_INCLUDED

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

#if defined(CLAX_ARENA_FIELD)
Texture2D<float4> _ClaxArenaField;
SamplerState sampler_ClaxArenaField;
float4 _ClaxFieldBounds;
int _ClaxFieldWidth;
int _ClaxFieldHeight;

bool ClaxReadField(float2 worldXZ, out float3 field)
{
    field = 0.0;
    if (_ClaxFieldWidth <= 0 || _ClaxFieldHeight <= 0)
        return false;

    float2 uv = (worldXZ - _ClaxFieldBounds.xy) / _ClaxFieldBounds.zw;
    if (any(uv < 0.0) || any(uv >= 1.0))
        return true;

    field = _ClaxArenaField.SampleLevel(sampler_ClaxArenaField, uv, 0.0).rgb;
    return ClaxFinite(field);
}
#endif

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
#if defined(CLAX_ARENA_FIELD)
    float3 field;
    if (!ClaxReadField(positionWS.xz, field))
        return float4(1, 0, 1, 1);

    float up = saturate(surface.normalWS.y);
    float3 added = field * (0.12 + 0.88 * surface.albedo) * (0.35 + 0.65 * up);
    color += added;
    if (!ClaxFinite(color))
        return float4(1, 0, 1, 1);

    color = saturate(color);
#endif
    return float4(color, 1);
}

#endif