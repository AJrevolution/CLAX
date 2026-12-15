using System;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed class GpuInstanceRenderer : IDisposable
    {
        private const string Prefix = "[CLAX][Instances]";
        private const int Stride = 48;
        private const int MaxCount = 2048;
        private const int Submesh = 0;
        private static readonly int InstancesId = Shader.PropertyToID("_Instances");

        [StructLayout(LayoutKind.Sequential)]
        private struct InstanceData
        {
            public Vector4 positionScale;
            public Vector4 rotation;
            public Vector4 color;
        }

        // Borrowed assets and immutable configuration for this pipeline instance.
        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly int _count;

        private GraphicsBuffer _buffer;
        private MaterialPropertyBlock _properties;
        private int _pass;
        private bool _unavailable;
        private bool _reportedSubmission;

        public GpuInstanceRenderer(Mesh mesh, Material material, int count)
        {
            _mesh = mesh;
            _material = material;
            _count = count;
        }

        public bool TryRecord(CommandBuffer commands)
        {
            if (!EnsureReady())
                return false;

            // The buffer has exactly _count records and the draw starts at ID 0.
            // This command uses the shared indexed mesh, not CPU matrix arrays.
            commands.DrawMeshInstancedProcedural(
                _mesh, Submesh, _material, _pass, _count, _properties);
            return true;
        }

        private bool EnsureReady()
        {
            if (_unavailable || _count == 0)
                return false;
            if (_buffer != null)
                return true;

            try
            {
                if (_count < 0 || _count > MaxCount)
                    return Disable($"Count {_count} outside [0, {MaxCount}].");

                if (Application.platform == RuntimePlatform.Android &&
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                    return Disable("Android requires Vulkan.");

                if (!SystemInfo.supportsInstancing || !SystemInfo.supportsComputeShaders ||
                    SystemInfo.graphicsShaderLevel < 45 ||
                    SystemInfo.maxComputeBufferInputsVertex < 1)
                    return Disable("Instancing or shader model 4.5 vertex structured-buffer support unavailable.");

                if (_mesh == null || _mesh.subMeshCount <= Submesh ||
                    _mesh.GetTopology(Submesh) != MeshTopology.Triangles ||
                    _mesh.GetIndexCount(Submesh) == 0)
                    return Disable("Assign an indexed triangle mesh with a nonempty submesh 0.");

                if (_material == null || _material.shader == null ||
                    _material.shader.name != "CLAX/GpuInstances" ||
                    !_material.shader.isSupported || !_material.enableInstancing)
                    return Disable("Assign supported CLAX/GpuInstances material with GPU instancing enabled.");

                _pass = _material.FindPass("GpuInstances");
                if (_pass < 0)
                    return Disable("GpuInstances shader pass not found.");

                int actualStride = UnsafeUtility.SizeOf<InstanceData>();
                if (actualStride != Stride ||
                    Marshal.OffsetOf<InstanceData>(nameof(InstanceData.positionScale)).ToInt32() != 0 ||
                    Marshal.OffsetOf<InstanceData>(nameof(InstanceData.rotation)).ToInt32() != 16 ||
                    Marshal.OffsetOf<InstanceData>(nameof(InstanceData.color)).ToInt32() != 32)
                    return Disable($"Unexpected instance layout; CPU size={actualStride}; expected {Stride} bytes at offsets 0/16/32.");

                long bytes = checked((long)_count * Stride);
                if (bytes > SystemInfo.maxGraphicsBufferSize)
                    return Disable($"Buffer requires {bytes} bytes; exceeds reported maximum.");

                InstanceData[] data = CreateInitialData(_count);
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, Stride);
                _buffer.SetData(data);
                _properties = new MaterialPropertyBlock();
                _properties.SetBuffer(InstancesId, _buffer);
                return true;
            }
            catch (Exception exception)
            {
                return Disable($"Initialization failed: {exception.GetType().Name}: {exception.Message}");
            }
        }

        private static InstanceData[] CreateInitialData(int count)
        {
            var data = new InstanceData[count];

            // Preserve the same rectangular footprint for the stress count.
            // Small counts occupy the beginning of the default 8 x 4 grid.
            bool dense = count > 32;
            int columns = dense ? 64 : 8;
            int rows = dense ? Mathf.Max(2, (count + columns - 1) / columns) : 4;
            float stepX = 4.2f / (columns - 1);
            float stepY = 1.8f / (rows - 1);
            float scaleA = dense ? 0.022f : 0.36f;
            float scaleB = dense ? 0.032f : 0.46f;

            Quaternion rotationA = Quaternion.Euler(18f, 25f, 12f).normalized;
            Quaternion rotationB = Quaternion.Euler(-22f, 40f, -15f).normalized;

            for (int i = 0; i < count; i++)
            {
                int column = i % columns;
                int row = i / columns;
                bool alternate = ((column + row) & 1) != 0;
                Quaternion q = alternate ? rotationB : rotationA;

                // These are already linear RGBA values, not Inspector sRGB colours.
                Vector4 color = alternate
                    ? new Vector4(0.38f, 0.10f, 0.90f, 1f)
                    : new Vector4(0.95f, 0.22f, 0.03f, 1f);
                if (i == 0)
                    color = new Vector4(0.03f, 0.85f, 0.95f, 1f);
                else if (i == count - 1)
                    color = new Vector4(1f, 0.85f, 0.04f, 1f);

                data[i] = new InstanceData
                {
                    positionScale = new Vector4(
                        -2.1f + column * stepX,
                        2.9f + row * stepY,
                        2.4f,
                        alternate ? scaleB : scaleA),
                    rotation = new Vector4(q.x, q.y, q.z, q.w),
                    color = color
                };
            }

            return data;
        }

        private bool Disable(string reason)
        {
            _unavailable = true;
            ReleaseResources();
            Debug.LogWarning($"{Prefix} SKIPPED; API={SystemInfo.graphicsDeviceType}; {reason} Using ordinary opaque renderer.");
            return false;
        }

        public void ReportSubmitted()
        {
            if (_reportedSubmission || !Application.isPlaying)
                return;

            _reportedSubmission = true;
            Debug.Log($"{Prefix} Submitted; API={SystemInfo.graphicsDeviceType}; " +
                      $"Count={_count}; Stride={Stride}; Capacity={_buffer.count}; " +
                      $"Mesh={_mesh.name}; Submesh={Submesh}; Pass=GpuInstances");
        }

        private void ReleaseResources()
        {
            if (_properties != null)
            {
                _properties.Clear();
                _properties = null;
            }

            _buffer?.Dispose();
            _buffer = null;
        }

        public void Dispose()
        {
            _unavailable = true;
            ReleaseResources();
        }
    }
}