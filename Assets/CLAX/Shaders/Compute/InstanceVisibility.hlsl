#ifndef CLAX_INSTANCE_VISIBILITY_INCLUDED
#define CLAX_INSTANCE_VISIBILITY_INCLUDED

float4 _FrustumPlanes[6];
float4 _MeshSphere;

float3 RotateByQuaternion(float3 p, float4 q)
{
    float3 t = 2.0 * cross(q.xyz, p);
    return p + q.w * t + cross(q.xyz, t);
}

bool IsVisible(InstanceData root)
{
    float scale = root.positionScale.w;
    float3 centre = root.positionScale.xyz +
        RotateByQuaternion(_MeshSphere.xyz * scale, root.rotation);
    float radius = _MeshSphere.w * abs(scale) + 1e-4;

    [unroll]
    for (int i = 0; i < 6; ++i)
    {
        float4 plane = _FrustumPlanes[i];
        if (dot(plane.xyz, centre) + plane.w < -radius)
            return false;
    }

    return true;
}

#endif