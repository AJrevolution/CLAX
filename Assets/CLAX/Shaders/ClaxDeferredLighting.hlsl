#ifndef CLAX_DEFERRED_LIGHTING_INCLUDED
#define CLAX_DEFERRED_LIGHTING_INCLUDED

struct ClaxSurface
{
    float3 albedo;
    float3 normalWS;
    float roughness;
};

bool ClaxFinite(float3 v)
{
    return all((asuint(v) & 0x7fffffffu) < 0x7f800000u);
}

uint ClaxSurfaceCode(float alpha)
{
    return (uint) round(saturate(alpha) * 255.0);
}

bool ClaxDecodeSurface(uint code, float3 albedo, float4 packedNormal, out ClaxSurface surface)
{
    surface = (ClaxSurface) 0;
    if (code != 128u && code != 255u)
        return false;

    float expected = code == 128u ? 0.80 : 0.40;
    float3 q = packedNormal.xyz * 2.0 - 1.0;
    float lengthSq = dot(q, q);
    if (!(abs(lengthSq - 1.0) < 0.02 && abs(packedNormal.w - expected) <= 0.5 / 255.0))
        return false;

    surface.albedo = albedo;
    surface.normalWS = q * rsqrt(lengthSq);
    surface.roughness = packedNormal.w;
    return true;
}

bool ClaxEyeDepth(float raw, float2 clipScaleBias, float4 rows, float2 planes, out float eyeZ)
{
    eyeZ = 0.0;
    if (!(raw > 0.0 && raw < 1.0))
        return false;

    float ndc = raw * clipScaleBias.x + clipScaleBias.y;
    float divisor = rows.x - ndc * rows.z;
    if (!(abs(divisor) > 1e-8))
        return false;

    eyeZ = (rows.y - ndc * rows.w) / divisor;
    return eyeZ > 0.0 && eyeZ >= planes.x && eyeZ <= planes.y;
}

bool ClaxReconstruct(int2 pixel, float2 size, float eyeZ, float4x4 clipToView,
    float4x4 viewToWorld, float3 cameraWS, out float3 positionWS, out float3 viewWS)
{
    positionWS = float3(0, 0, 0);
    viewWS = float3(0, 0, 0);
    float2 uv = (float2(pixel) + 0.5) / size;
    float2 xy = float2(2.0 * uv.x - 1.0, 1.0 - 2.0 * uv.y);
    float4 h = mul(clipToView, float4(xy, 0.0, 1.0));
    if (!(abs(h.z) > 1e-8) || !ClaxFinite(h.xyz))
        return false;

    // Axial depth scales a ray whose view-space Z is -1.
    float3 rayVS = h.xyz / -h.z;
    positionWS = mul(viewToWorld, float4(rayVS * eyeZ, 1.0)).xyz;
    float3 toCamera = cameraWS - positionWS;
    float lengthSq = dot(toCamera, toCamera);
    if (!ClaxFinite(positionWS) || !(lengthSq > 1e-8) || !isfinite(lengthSq))
        return false;

    viewWS = toCamera * rsqrt(lengthSq);
    return ClaxFinite(viewWS);
}

float3 ClaxLightTerm(ClaxSurface surface, float3 viewWS, float3 toward, float3 rgb, float weight)
{
    float lengthSq = dot(toward, toward);
    if (lengthSq <= 1e-8)
        return float3(0, 0, 0);

    float3 lightWS = toward * rsqrt(lengthSq);
    float nl = saturate(dot(surface.normalWS, lightWS));
    float3 sum = viewWS + lightWS;
    float sumSq = dot(sum, sum);
    float specular = 0.0;
    if (nl > 0.0 && sumSq > 1e-8)
    {
        float exponent = 8.0 + 56.0 * (1.0 - surface.roughness);
        float nh = saturate(dot(surface.normalWS, sum * rsqrt(sumSq)));
        specular = 0.12 * pow(nh, exponent);
    }

    return weight * rgb * nl * (0.75 * surface.albedo + specular);
}

bool ClaxEvaluateLighting(ClaxSurface surface, float3 positionWS, float3 viewWS,
    float3 sunDirection, float3 sunRGB, float4 pointPositionRadius, float3 pointRGB,
    out float3 result)
{
    float3 color = 0.10 * surface.albedo;
    color += ClaxLightTerm(surface, viewWS, sunDirection, sunRGB, 1.0);

    float3 delta = pointPositionRadius.xyz - positionWS;
    float distanceSq = dot(delta, delta);
    float radiusSq = pointPositionRadius.w * pointPositionRadius.w;
    if (distanceSq < radiusSq && distanceSq > 1e-8)
    {
        float falloff = saturate(1.0 - distanceSq / radiusSq);
        color += ClaxLightTerm(surface, viewWS, delta, pointRGB, falloff * falloff);
    }

    result = saturate(color);
    return ClaxFinite(color);
}

#endif