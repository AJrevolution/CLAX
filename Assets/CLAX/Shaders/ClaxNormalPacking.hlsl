#ifndef CLAX_NORMAL_PACKING_INCLUDED
#define CLAX_NORMAL_PACKING_INCLUDED

float2 ClaxOctSign(float2 v)
{
    // Both signed zeros fold toward the positive edge.
    return float2(v.x < 0.0 ? -1.0 : 1.0, v.y < 0.0 ? -1.0 : 1.0);
}

bool ClaxTryUnitNormal(float3 v, out float3 normalWS)
{
    normalWS = 0.0;
    float lengthSq = dot(v, v);
    if (asuint(lengthSq) >= 0x7f800000u || lengthSq <= 1e-16)
        return false;

    normalWS = v * rsqrt(lengthSq);
    return true;
}

bool ClaxEncodeOct(float3 normalWS, out float2 rg)
{
    rg = 0.0;
    float3 n;
    if (!ClaxTryUnitNormal(normalWS, n))
        return false;

    float2 p = n.xy / (abs(n.x) + abs(n.y) + abs(n.z));
    if (n.z < 0.0)
        p = (1.0 - abs(p.yx)) * ClaxOctSign(p);

    rg = saturate(0.5 * p + 0.5);
    return true;
}

bool ClaxDecodeOct(float2 rg, out float3 normalWS)
{
    float2 f = 2.0 * rg - 1.0;
    float z = 1.0 - abs(f.x) - abs(f.y);
    float2 xy = f - ClaxOctSign(f) * saturate(-z);
    return ClaxTryUnitNormal(float3(xy, z), normalWS);
}

#endif