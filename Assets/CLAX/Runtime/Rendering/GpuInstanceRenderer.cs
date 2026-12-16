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
        private const int ArgsOffset = 0;
        private static readonly int InstancesId = Shader.PropertyToID("_Instances");
        private const string MotionKernel = "UpdateInstances";
        private const int MotionThreads = 64;
        private const double MotionPeriod = 4.0;
        private static readonly int RestInstancesId = Shader.PropertyToID("_RestInstances");
        private static readonly int LogicalCountId = Shader.PropertyToID("_LogicalCount");
        private static readonly int PhaseId = Shader.PropertyToID("_Phase");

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
        private readonly bool _useIndirect;
        private readonly bool _enableMotion;
        private readonly ComputeShader _motionShader;

        private GraphicsBuffer _buffer;
        private GraphicsBuffer _restInstances;
        private GraphicsBuffer _indirectArgs;
        private GraphicsBuffer.IndirectDrawIndexedArgs _uploadedArgs;
        private MaterialPropertyBlock _properties;
        private int _pass;
        private bool _unavailable;
        private bool _reportedSubmission;
        private int _motionKernel;
        private int _motionGroups;
        private bool _hasSimulationEpoch;
        private double _simulationEpoch;
        private int _lastSimulationFrame;
        private bool _hasAnimatedPose;

        public GpuInstanceRenderer(Mesh mesh, Material material, int count, bool useIndirect,
            bool enableMotion, ComputeShader motionShader)
        {
            _mesh = mesh;
            _material = material;
            _count = count;
            _useIndirect = useIndirect;
            _enableMotion = enableMotion;
            _motionShader = motionShader;

#if UNITY_EDITOR
            if (_enableMotion)
                UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
        }

        private string Mode => _useIndirect ? "Indirect" : "Direct";

        private string MotionMode => _enableMotion ? "Moving" : "Static";

#if UNITY_EDITOR
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingEditMode ||
                state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
                _hasSimulationEpoch = false;
        }
#endif

        public bool TryPrepareFrame(CommandBuffer commands, out bool recordedMotion)
        {
            recordedMotion = false;
            if (!EnsureReady())
                return false;

            if (!_enableMotion)
                return true;

            float phase = 0f;
            if (Application.isPlaying)
            {
                if (_hasSimulationEpoch && _lastSimulationFrame == Time.frameCount)
                    return true;

                if (_hasSimulationEpoch)
                {
                    double elapsed = Math.Max(0.0, Time.timeAsDouble - _simulationEpoch);
                    phase = (float)((elapsed % MotionPeriod) * (2.0 * Math.PI / MotionPeriod));
                }
            }
            else if (!_hasAnimatedPose)
            {
                return true;
            }

            commands.BeginSample("CLAX Instance Motion");
            commands.SetComputeBufferParam(_motionShader, _motionKernel, RestInstancesId, _restInstances);
            commands.SetComputeBufferParam(_motionShader, _motionKernel, InstancesId, _buffer);
            commands.SetComputeIntParam(_motionShader, LogicalCountId, _count);
            commands.SetComputeFloatParam(_motionShader, PhaseId, phase);
            commands.DispatchCompute(_motionShader, _motionKernel, _motionGroups, 1, 1);
            commands.EndSample("CLAX Instance Motion");

            recordedMotion = true;
            return true;
        }

        public void RecordDraw(CommandBuffer commands)
        {
            if (_useIndirect)
            {
                commands.DrawMeshInstancedIndirect(
                    _mesh, Submesh, _material, _pass, _indirectArgs, ArgsOffset, _properties);
            }
            else
            {
                commands.DrawMeshInstancedProcedural(
                    _mesh, Submesh, _material, _pass, _count, _properties);
            }
        }

        private bool EnsureReady()
        {
            if (_unavailable || _count == 0)
                return false;
            if (_buffer != null)
            {
                if (!_buffer.IsValid())
                    return Disable("Instance state buffer is invalid.");

                if (_enableMotion && (_restInstances == null || !_restInstances.IsValid()))
                    return Disable("Rest instance buffer is invalid.");

                if (_useIndirect && (_indirectArgs == null || !_indirectArgs.IsValid()))
                    return Disable("Indirect argument buffer is invalid.");

                return true;
            }

            try
            {
                if (_count < 0 || _count > MaxCount)
                    return Disable($"Count {_count} outside [0, {MaxCount}].");

                if (Application.platform == RuntimePlatform.Android &&
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                    return Disable("Android requires Vulkan.");

                if (_useIndirect && !SystemInfo.supportsIndirectArgumentsBuffer)
                    return Disable("Indirect arguments are unsupported.");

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

                if (_enableMotion)
                {
                    if (_motionShader == null || !_motionShader.HasKernel(MotionKernel))
                        return Disable($"Assign a compute shader with kernel {MotionKernel}.");

                    if (SystemInfo.maxComputeBufferInputsCompute < 2)
                        return Disable("Motion requires two compute buffer bindings.");

                    _motionKernel = _motionShader.FindKernel(MotionKernel);
                    if (!_motionShader.IsSupported(_motionKernel))
                        return Disable($"Kernel {MotionKernel} is unsupported.");

                    _motionShader.GetKernelThreadGroupSizes(_motionKernel,
                        out uint threadsX, out uint threadsY, out uint threadsZ);
                    if (threadsX != (uint)MotionThreads || threadsY != 1u || threadsZ != 1u)
                        return Disable($"Unexpected motion group size {threadsX}x{threadsY}x{threadsZ}.");

                    int groupWidth = (int)threadsX;
                    _motionGroups = (_count + groupWidth - 1) / groupWidth;
                }

                if (_useIndirect)
                {
                    int argsStride = GraphicsBuffer.IndirectDrawIndexedArgs.size;
                    int actualArgsStride = UnsafeUtility.SizeOf<GraphicsBuffer.IndirectDrawIndexedArgs>();
                    if (argsStride != 20 || actualArgsStride != argsStride)
                        return Disable($"Unexpected indexed argument layout; CPU={actualArgsStride}; API={argsStride}; expected 20 bytes.");

                    if (argsStride > SystemInfo.maxGraphicsBufferSize)
                        return Disable("Indexed argument buffer exceeds reported maximum size.");
                }

                InstanceData[] data = CreateInitialData(_count);
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, Stride);
                if (!_buffer.IsValid())
                    return Disable("Instance state buffer creation failed.");
                _buffer.SetData(data);

                if (_enableMotion)
                {
                    _restInstances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, Stride);
                    if (!_restInstances.IsValid())
                        return Disable("Rest instance buffer creation failed.");
                    _restInstances.SetData(data);
                }

                _properties = new MaterialPropertyBlock();
                _properties.SetBuffer(InstancesId, _buffer);

                if (_useIndirect)
                {
                    var args = new GraphicsBuffer.IndirectDrawIndexedArgs
                    {
                        indexCountPerInstance = _mesh.GetIndexCount(Submesh),
                        instanceCount = (uint)_count,
                        startIndex = _mesh.GetIndexStart(Submesh),
                        baseVertexIndex = _mesh.GetBaseVertex(Submesh),
                        startInstance = 0u
                    };

                    if (args.instanceCount > (uint)_buffer.count)
                        return Disable("Indirect instance count exceeds buffer capacity.");

                    _indirectArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,
                        1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
                    if (!_indirectArgs.IsValid())
                        return Disable("Indirect argument buffer creation failed.");

                    _indirectArgs.SetData(new[] { args });
                    _uploadedArgs = args;
                }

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
            Debug.LogWarning($"{Prefix} SKIPPED; Mode={Mode}; Motion={MotionMode}; " +
                 $"API={SystemInfo.graphicsDeviceType}; {reason} Using ordinary opaque renderer.");
            return false;
        }

        public void ReportSubmitted(bool recordedMotion)
        {
            if (recordedMotion)
            {
                if (Application.isPlaying)
                {
                    if (!_hasSimulationEpoch)
                    {
                        _simulationEpoch = Time.timeAsDouble;
                        _hasSimulationEpoch = true;
                    }

                    _lastSimulationFrame = Time.frameCount;
                    _hasAnimatedPose = true;
                }
                else
                {
                    _hasSimulationEpoch = false;
                    _hasAnimatedPose = false;
                }
            }

            if (_reportedSubmission || !Application.isPlaying)
                return;

            _reportedSubmission = true;
            uint submittedCount = _useIndirect ? _uploadedArgs.instanceCount : (uint)_count;
            string argsInfo = _useIndirect
                ? $"; ArgsIndexCount={_uploadedArgs.indexCountPerInstance}; " +
                  $"ArgsInstanceCount={_uploadedArgs.instanceCount}; " +
                  $"ArgsStartIndex={_uploadedArgs.startIndex}; " +
                  $"ArgsBaseVertex={_uploadedArgs.baseVertexIndex}; " +
                  $"ArgsStartInstance={_uploadedArgs.startInstance}; " +
                  $"ArgsOffset={ArgsOffset}; ArgsStride={GraphicsBuffer.IndirectDrawIndexedArgs.size}"
                : string.Empty;

            Debug.Log($"{Prefix} Submitted; Mode={Mode}; API={SystemInfo.graphicsDeviceType}; " +
                $"Count={submittedCount}; RequestedCount={_count}; Stride={Stride}; " +
                $"Capacity={_buffer.count}; Mesh={_mesh.name}; Submesh={Submesh}; " +
                $"Pass=GpuInstances{argsInfo}");
        }

        private void ReleaseResources()
        {
            if (_properties != null)
            {
                _properties.Clear();
                _properties = null;
            }

            _indirectArgs?.Dispose();
            _indirectArgs = null;
            _uploadedArgs = default;
            _restInstances?.Dispose();
            _restInstances = null;
            _motionKernel = 0;
            _motionGroups = 0;
            _hasSimulationEpoch = false;
            _simulationEpoch = 0.0;
            _lastSimulationFrame = 0;
            _hasAnimatedPose = false;
            _buffer?.Dispose();
            _buffer = null;
        }

        public void Dispose()
        {
#if UNITY_EDITOR
            if (_enableMotion)
                UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
            _unavailable = true;
            ReleaseResources();
        }
    }
}