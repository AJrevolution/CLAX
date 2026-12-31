#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;

namespace CLAX.Rendering
{
    internal sealed partial class GpuInstanceRenderer
    {
        private bool _ranks;

        internal void EnableRanks()
        {
            if (_ranks || _buffer != null || _unavailable || !_useIndirect)
                throw new InvalidOperationException("Select Ranks once before initialisation.");
            _ranks = true;
        }

        private static InstanceData[] CreateRanks(int count)
        {
            if (count < 0 || count > MaxCount)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0)
                return Array.Empty<InstanceData>();

            const float scale = 1.2f;
            var data = new InstanceData[count];
            Vector4 left = Facing(-38f);
            Vector4 right = Facing(38f);
            for (int id = 0; id < count; id++)
            {
                bool even = (id & 1) == 0;
                int tile = id >> 5;
                int pair = (id >> 1) & 15;

                // Deinterleave the tile coordinates, then repeat the original 32 roots.
                int tx = (tile & 1) | ((tile >> 1) & 2) | ((tile >> 2) & 4);
                int tz = ((tile >> 1) & 1) | ((tile >> 2) & 2) | ((tile >> 3) & 4);
                int u = pair % 2;
                int v = (pair / 2) % 2;
                int q = pair / 4;
                int col = 4 * tx + 2 * u + ((v ^ q) & 1);
                int row = 4 * tz + 2 * v + ((u ^ q ^ (q >> 1)) & 1);
                float x = 2 + 2 * col;
                data[id] = new InstanceData
                {
                    positionScale = new Vector4(even ? -x : x, 0.58f * scale, -3 + 2 * row, scale),
                    rotation = even ? left : right,
                    color = PrimaryTint(even, (u + 2 * v + q) % 3)
                };
            }
            return data;
        }

        internal bool CoversWide(Camera camera, bool moving)
        {
            if (!_ranks || !_mesh || _count <= 0 || !camera)
                return false;

            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera.projectionMatrix * camera.worldToCameraMatrix);
            Bounds bounds = _mesh.bounds;
            float radius = 1.2f * (bounds.extents.magnitude +
                (moving ? bounds.center.magnitude : 0f)) + 0.0001f;
            foreach (InstanceData root in CreateRanks(_count))
            {
                Vector3 p = root.positionScale;
                if (!moving)
                {
                    Vector4 v = root.rotation;
                    p += new Quaternion(v.x, v.y, v.z, v.w) * (1.2f * bounds.center);
                }
                Vector3 advanced = p;
                if (moving)
                    advanced.x -= Mathf.Sign(p.x) * 0.48f;

                foreach (Plane plane in planes)
                {
                    float length = plane.normal.magnitude;
                    if (!(length > 0f && plane.GetDistanceToPoint(p) / length > radius &&
                        plane.GetDistanceToPoint(advanced) / length > radius))
                        return false;
                }
            }
            return true;
        }

#if UNITY_EDITOR
        [UnityEditor.MenuItem("CLAX/Diagnostics/Validate Ranks")]
        private static void ValidateRanks()
        {
            InstanceData[] tile = CreateInitialData(32);
            InstanceData[] full = CreateRanks(MaxCount);
            foreach (int count in global::CLAX.Rendering.BenchmarkSettings.Counts)
                CheckRanks(count, tile, full);
            foreach (int count in new[] { 0, 33, 129, 2047 })
                CheckRanks(count, tile, full);
            Debug.Log("[CLAX][Ranks] PASS 11 prefixes, 2048 unique cells, Fit tile and mirror pairs");
        }

        private static void CheckRanks(int count, InstanceData[] tile, InstanceData[] full)
        {
            InstanceData[] rows = CreateRanks(count);
            if (rows.Length != count)
                throw new InvalidOperationException($"Ranks length at {count}");

            var occupied = new System.Collections.Generic.HashSet<Vector2>();
            for (int id = 0; id < count; id++)
            {
                InstanceData row = rows[id];
                InstanceData original = tile[id % 32];
                Vector4 expected = original.positionScale;
                int side = (id & 1) == 0 ? -1 : 1;
                for (int bit = 0; bit < 3; bit++)
                {
                    int distance = 8 << bit;
                    if ((id & (1 << (5 + 2 * bit))) != 0)
                        expected.x += side * distance;
                    if ((id & (1 << (6 + 2 * bit))) != 0)
                        expected.z += distance;
                }

                Vector4 p = row.positionScale;
                if (!p.Equals(expected) || !row.rotation.Equals(Facing(side * 38f)) ||
                    !row.rotation.Equals(original.rotation) || !row.color.Equals(original.color) ||
                    !p.Equals(full[id].positionScale) || !row.color.Equals(full[id].color) ||
                    !row.rotation.Equals(full[id].rotation) || !occupied.Add(new Vector2(p.x, p.z)))
                    throw new InvalidOperationException($"Ranks record at N={count}, ID={id}");

                if ((id & 1) == 0)
                    continue;
                Vector4 mirror = rows[id - 1].positionScale;
                mirror.x = -mirror.x;
                if (!p.Equals(mirror))
                    throw new InvalidOperationException($"Ranks pair at N={count}, ID={id}");
            }
        }
#endif
    }
}
#endif