using System;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed partial class GpuInstanceRenderer : IDisposable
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
        private const string CullingKernel = "CullInstances";
        private const int CullingThreads = 64;
        private const uint ArgsInstanceCountOffset = 4u;
        private const string FixedPassName = "GpuInstances";
        private const string CulledPassName = "GpuInstancesCulled";
        private static readonly int VisibleIndicesId = Shader.PropertyToID("_VisibleIndices");
        private static readonly int FrustumPlanesId = Shader.PropertyToID("_FrustumPlanes");
        private static readonly int MeshSphereId = Shader.PropertyToID("_MeshSphere");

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
        private readonly bool _enableCulling;
        private readonly ComputeShader _cullingShader;
        private readonly bool _enableRigidAnimation;
        private readonly RigidAnimationClip _rigidAnimationClip;
        private readonly int _animationTickOverride;
        private readonly RigidAnimationClip _pulseClip;
        private readonly ComputeShader _animationShader;
        private readonly bool _enableScriptedPulses;

        private RigidAnimationPlayback _animation;
        private GraphicsBuffer _buffer;
        private GraphicsBuffer _restInstances;
        private GraphicsBuffer _visibleIndices;
        private GraphicsBuffer _indirectArgs;
        private GraphicsBuffer.IndirectDrawIndexedArgs _uploadedArgs;
        private MaterialPropertyBlock _properties;
        private int _pass;
        private bool _unavailable;
        private int _storedPass = -1;
        internal string SubmittedPass { get; private set; }
        private int _motionKernel;
        private int _motionGroups;
        private bool _hasSimulationEpoch;
        private double _simulationEpoch;
        private int _lastSimulationFrame;
        private bool _hasAnimatedPose;
        private int _cullingKernel;
        private int _cullingGroups;
        private Plane[] _frustumPlanes;
        private Vector4[] _packedPlanes;
        private Vector4 _meshSphere;

        public GpuInstanceRenderer(Mesh mesh, Material material, int count, bool useIndirect,
            bool enableMotion, ComputeShader motionShader,
            bool enableCulling, ComputeShader cullingShader,
            bool enableRigidAnimation, RigidAnimationClip rigidAnimationClip, int animationTickOverride,
            RigidAnimationClip pulseClip, ComputeShader animationShader, bool enableScriptedPulses)
        {
            _mesh = mesh;
            _material = material;
            _count = count;
            _useIndirect = useIndirect;
            _enableMotion = enableMotion;
            _motionShader = motionShader;
            _enableCulling = enableCulling;
            _cullingShader = cullingShader;
            _enableRigidAnimation = enableRigidAnimation;
            _rigidAnimationClip = rigidAnimationClip;
            _animationTickOverride = animationTickOverride;
            _pulseClip = pulseClip;
            _animationShader = animationShader;
            _enableScriptedPulses = enableScriptedPulses;

#if UNITY_EDITOR
            if (_enableMotion || _enableRigidAnimation)
                UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
        }

        private string Mode => _useIndirect ? "Indirect" : "Direct";
        private string MotionMode => _enableMotion ? "Moving" : "Static";
        private string CullingMode => _enableCulling ? "On" : "Off";
        private string AnimationMode => _enableRigidAnimation ? "Rigid" : "Off";
        private string SelectedFixedPass => _enableRigidAnimation
            ? RigidAnimationPlayback.FixedPassName : FixedPassName;
        private string SelectedCulledPass => _enableRigidAnimation
            ? RigidAnimationPlayback.CulledPassName : CulledPassName;
        private string DrawPassName => _enableCulling ? SelectedCulledPass : SelectedFixedPass;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal string BenchmarkFailure { get; private set; }
        internal string BenchmarkPass => SubmittedPass;
        internal long NextComparisonBase() => _animation.NextComparisonBase();
        internal bool BenchmarkIndirect => _useIndirect;
        internal int BenchmarkFixedCount => (int)_uploadedArgs.instanceCount;
        internal BenchmarkSettings BenchmarkSettings => new BenchmarkSettings
        {
            Ranks = _ranks,
            Count = _count,
            Motion = _enableMotion,
            Culling = _enableCulling,
            Rigid = _enableRigidAnimation,
            Pulses = _enableScriptedPulses,
            Tick = _animationTickOverride
        };
#endif

#if UNITY_EDITOR
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingEditMode ||
                state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                if (_enableRigidAnimation)
                {
                    ReleaseResources();
                    SubmittedPass = null;
                }
                else
                    _hasSimulationEpoch = false;
            }
        }
#endif

        private string StoredPassName => _enableCulling
            ? "GpuInstancesRigidCulledGBuffer" : "GpuInstancesRigidGBuffer";

        internal bool TryResolveStoredPass(out string reason)
        {
            if (!_useIndirect || !_enableRigidAnimation)
            {
                reason = "Stored agents require rigid animation and indexed indirect.";
                return false;
            }
            if (!_material || !_material.shader || !_material.shader.isSupported ||
                _material.shader.name != "CLAX/GpuInstances" || !_material.enableInstancing)
            {
                reason = "Check the instanced CLAX/GpuInstances material.";
                return false;
            }

            _storedPass = _material.FindPass(StoredPassName);
            if (_storedPass < 0 || !_material.GetShaderPassEnabled("Clax" + StoredPassName))
            {
                reason = $"{StoredPassName} unavailable.";
                return false;
            }
            reason = null;
            return true;
        }

        internal struct Submission
        {
            internal string passName;
            internal bool recordedMotion;
            internal RigidAnimationPlayback.Step animation;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            internal GraphicsBuffer roots;
            internal string duelError;
#endif
        }

        public bool TryPrepareFrame(Camera camera, CommandBuffer commands,
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        ArenaScenario.Sample? candidate,
#endif
        out Submission submission)
        {
            submission = default;
            if (!EnsureReady())
                return false;

            if (_enableCulling)
                PackFrustumPlanes(camera);

            GraphicsBuffer roots = _buffer;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        bool fusedRecorded = false;
        if (_muster && (!candidate.HasValue || !candidate.Value.Run.IsDense ||
            candidate.Value.Run.Count != _count || !ValidMuster()))
            return false;
    
        if (candidate.HasValue && candidate.Value.Musters)
        {
            var sample = candidate.Value;
            if (sample.Run.Experiment == MusterExperiment.Fused)
            {
                RecordFusedMuster(commands, sample.Local);
                fusedRecorded = true;
            }
            else
            {
                RecordMuster(commands, sample.Local);
            }
            roots = _musterOutput;
        }
        else if (candidate.HasValue && candidate.Value.Moves)
        {
            submission.duelError = RecordDuel(commands, candidate.Value.Local);
            if (submission.duelError == null)
                roots = _duelOutput;
        }
        else
#endif
            {
                submission.recordedMotion = TryRecordMotion(commands);
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        submission.roots = roots;
#endif
            if (_animation != null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (candidate.HasValue && candidate.Value.Run.Route != ComparisonRoute.None)
            submission.animation = _animation.RecordAt(commands, candidate.Value.Pose);
        else
#endif
                submission.animation = _animation.Record(commands);
            }

            if (_enableCulling)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (fusedRecorded)
            commands.CopyCounterValue(_visibleIndices, _indirectArgs, ArgsInstanceCountOffset);
        else
#endif
                RecordCulling(commands, roots);
            }

            return true;
        }

        private bool TryRecordMotion(CommandBuffer commands)
        {
            if (!_enableMotion)
                return false;

            float phase = 0f;
            if (Application.isPlaying)
            {
                if (_hasSimulationEpoch && _lastSimulationFrame == Time.frameCount)
                    return false;

                if (_hasSimulationEpoch)
                {
                    double elapsed = Math.Max(0.0, Time.timeAsDouble - _simulationEpoch);
                    phase = (float)((elapsed % MotionPeriod) * (2.0 * Math.PI / MotionPeriod));
                }
            }
            else if (!_hasAnimatedPose)
            {
                return false;
            }

            commands.BeginSample("CLAX Instance Motion");
            commands.SetComputeBufferParam(_motionShader, _motionKernel, RestInstancesId, _restInstances);
            commands.SetComputeBufferParam(_motionShader, _motionKernel, InstancesId, _buffer);
            commands.SetComputeIntParam(_motionShader, LogicalCountId, _count);
            commands.SetComputeFloatParam(_motionShader, PhaseId, phase);
            commands.DispatchCompute(_motionShader, _motionKernel, _motionGroups, 1, 1);
            commands.EndSample("CLAX Instance Motion");

            return true;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private void PackFrustumPlanes(Camera camera)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, _frustumPlanes);

            for (int i = 0; i < _frustumPlanes.Length; i++)
            {
                Plane plane = _frustumPlanes[i];
                Vector3 normal = plane.normal;
                float length = normal.magnitude;
                if (!IsFinite(normal) || !IsFinite(plane.distance) ||
                    !IsFinite(length) || length <= 1e-6f)
                {
                    throw new InvalidOperationException($"Invalid frustum plane {i} for {camera.name}.");
                }

                normal /= length;
                float distance = plane.distance / length;
                if (!IsFinite(normal) || !IsFinite(distance))
                    throw new InvalidOperationException($"Nonfinite frustum plane {i} for {camera.name}.");

                _frustumPlanes[i].normal = normal;
                _frustumPlanes[i].distance = distance;
                _packedPlanes[i] = new Vector4(normal.x, normal.y, normal.z, distance);
            }
        }

        private void RecordCulling(CommandBuffer commands, GraphicsBuffer roots)
        {
            commands.BeginSample("CLAX Instance Culling");
            commands.SetBufferCounterValue(_visibleIndices, 0u);
            commands.SetComputeBufferParam(_cullingShader, _cullingKernel, InstancesId, roots);
            commands.SetComputeBufferParam(_cullingShader, _cullingKernel, VisibleIndicesId, _visibleIndices);
            commands.SetComputeIntParam(_cullingShader, LogicalCountId, _count);
            commands.SetComputeVectorArrayParam(_cullingShader, FrustumPlanesId, _packedPlanes);
            commands.SetComputeVectorParam(_cullingShader, MeshSphereId, _meshSphere);
            commands.DispatchCompute(_cullingShader, _cullingKernel, _cullingGroups, 1, 1);
            commands.CopyCounterValue(_visibleIndices, _indirectArgs, ArgsInstanceCountOffset);
            commands.EndSample("CLAX Instance Culling");
        }

        public void RecordDraw(CommandBuffer commands, bool stored, ref Submission submission)
        {
            submission.passName = stored ? StoredPassName : DrawPassName;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!ReferenceEquals(submission.roots, _buffer))
            {
                try
                {
                    _properties.SetBuffer(InstancesId, submission.roots);
                    DrawInstances(commands, stored);
                }
                finally
                {
                    _properties.SetBuffer(InstancesId, _buffer);
                }
                return;
            }
#endif
            DrawInstances(commands, stored);
        }

        private void DrawInstances(CommandBuffer commands, bool stored)
        {
            if (_useIndirect)
            {
                commands.DrawMeshInstancedIndirect(
                    _mesh, Submesh, _material, stored ? _storedPass : _pass,
                    _indirectArgs, ArgsOffset, _properties);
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

                if (_enableCulling && (_visibleIndices == null || !_visibleIndices.IsValid()))
                    return Disable("Visible index buffer is invalid.");

                if (_enableRigidAnimation && (_animation == null || !_animation.IsValid))
                    return Disable("Animation shader, poses or state are invalid.");

                return true;
            }

            try
            {
                if (_count < 0 || _count > MaxCount)
                    return Disable($"Count {_count} outside [0, {MaxCount}].");

                if (_enableCulling && !_useIndirect)
                    return Disable("GPU culling requires indirect rendering.");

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

                int fixedPass = _material.FindPass(SelectedFixedPass);
                if (fixedPass < 0)
                    return Disable($"{SelectedFixedPass} shader pass not found.");

                _pass = fixedPass;
                if (_enableCulling)
                {
                    _pass = _material.FindPass(SelectedCulledPass);
                    if (_pass < 0 || _pass == fixedPass)
                        return Disable($"{SelectedCulledPass} shader pass not found.");
                }

                if (_enableRigidAnimation)
                {
                    _animation = new RigidAnimationPlayback(_mesh, _rigidAnimationClip, _pulseClip,
                        _animationShader, _count, _enableCulling, _enableScriptedPulses, _animationTickOverride);
                }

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

                if (_enableCulling)
                {
                    if (SystemInfo.maxComputeBufferInputsVertex < 2 ||
                        SystemInfo.maxComputeBufferInputsCompute < 3)
                        return Disable("Culling requires two vertex and three compute buffer slots.");

                    if (_cullingShader == null || !_cullingShader.HasKernel(CullingKernel))
                        return Disable($"Assign a compute shader with kernel {CullingKernel}.");

                    _cullingKernel = _cullingShader.FindKernel(CullingKernel);
                    if (!_cullingShader.IsSupported(_cullingKernel))
                        return Disable($"Kernel {CullingKernel} is unsupported.");

                    _cullingShader.GetKernelThreadGroupSizes(_cullingKernel,
                        out uint threadsX, out uint threadsY, out uint threadsZ);
                    if (threadsX != (uint)CullingThreads || threadsY != 1u || threadsZ != 1u)
                        return Disable($"Unexpected culling group size {threadsX}x{threadsY}x{threadsZ}.");

                    int groupWidth = (int)threadsX;
                    _cullingGroups = (_count + groupWidth - 1) / groupWidth;

                    long visibleBytes = checked((long)_count * sizeof(uint));
                    if (visibleBytes > SystemInfo.maxGraphicsBufferSize)
                        return Disable("Visible index buffer exceeds reported maximum size.");

                    Bounds bounds = _mesh.bounds;
                    Vector3 centre = bounds.center;
                    Vector3 extents = bounds.extents;
                    float radius = extents.magnitude;
                    if (!IsFinite(centre) || !IsFinite(extents) || !IsFinite(radius) ||
                        extents.x < 0f || extents.y < 0f || extents.z < 0f)
                        return Disable("Mesh bounds are invalid.");

                    _meshSphere = new Vector4(centre.x, centre.y, centre.z, radius);
                    _frustumPlanes = new Plane[6];
                    _packedPlanes = new Vector4[6];
                }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                InstanceData[] data = _ranks ? CreateRanks(_count) : CreateInitialData(_count);
#else
                InstanceData[] data = CreateInitialData(_count);
#endif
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
                        instanceCount = _enableCulling ? 0u : (uint)_count,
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

                if (_enableCulling)
                {
                    _visibleIndices = new GraphicsBuffer(GraphicsBuffer.Target.Append,
                        _count, sizeof(uint));
                    if (!_visibleIndices.IsValid() || _visibleIndices.count != _count ||
                        _visibleIndices.stride != sizeof(uint))
                        return Disable("Visible index buffer creation or layout check failed.");

                    _properties.SetBuffer(VisibleIndicesId, _visibleIndices);
                }

                _animation?.Initialize(_properties);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                InitializeDuel();
                InitializeMuster();
                ResourceGeneration++;
#endif

                return true;
            }
            catch (Exception exception)
            {
                return Disable($"Initialization failed: {exception.GetType().Name}: {exception.Message}");
            }
        }

        private static int ArenaSide(int count) =>
            count == 0 ? 0 : count <= 32 ? 4 : count <= 128 ? 8 : 32;

        private static Vector4 Facing(float yaw)
        {
            Quaternion q = Quaternion.AngleAxis(yaw, Vector3.up).normalized;
            return new Vector4(q.x, q.y, q.z, q.w);
        }

        private static Vector4 PrimaryTint(bool left, int variant)
        {
            if (left)
            {
                switch (variant)
                {
                    case 0: return new Vector4(0.015f, 0.56f, 0.90f, 1f);
                    case 1: return new Vector4(0.015f, 0.84f, 0.72f, 1f);
                    default: return new Vector4(0.065f, 0.70f, 1.00f, 1f);
                }
            }

            switch (variant)
            {
                case 0: return new Vector4(1.00f, 0.22f, 0.035f, 1f);
                case 1: return new Vector4(1.00f, 0.40f, 0.035f, 1f);
                default: return new Vector4(0.94f, 0.115f, 0.034f, 1f);
            }
        }

        private static InstanceData[] CreateInitialData(int count)
        {
            if (count == 0)
                return Array.Empty<InstanceData>();

            var data = new InstanceData[count];
            int side = ArenaSide(count);
            int half = side / 2;
            float pitch = 8f / side;
            float scale = 0.60f * pitch;
            Vector4 leftFacing = Facing(-38f);
            Vector4 rightFacing = Facing(38f);

            for (int id = 0; id < count; id++)
            {
                bool left = (id & 1) == 0;
                int pair = id >> 1;
                int u = pair % half;
                int v = (pair / half) % half;
                int layer = pair / (half * half);

                // Fill one corner of every 2x2 cell before taking the opposite corner.
                int column = 2 * u + ((v ^ layer) & 1);
                int row = 2 * v + ((u ^ layer ^ (layer >> 1)) & 1);
                int variant = (u + 2 * v + layer) % 3;
                float x = 1f + (column + 0.5f) * pitch;
                float z = -4f + (row + 0.5f) * pitch;

                data[id] = new InstanceData
                {
                    positionScale = new Vector4(left ? -x : x, 0.58f * scale, z, scale),
                    rotation = left ? leftFacing : rightFacing,
                    color = PrimaryTint(left, variant)
                };
            }

            return data;
        }

        private bool Disable(string reason)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            BenchmarkFailure ??= reason;
#endif
            _unavailable = true;
            ReleaseResources();
            Debug.LogWarning($"{Prefix} SKIPPED; Mode={Mode}; Motion={MotionMode}; Culling={CullingMode}; " +
                $"Animation={AnimationMode}; API={SystemInfo.graphicsDeviceType}; " +
                $"VertexSlotsAvailable={SystemInfo.maxComputeBufferInputsVertex}; " +
                $"{reason} Using ordinary opaque renderer.");
            return false;
        }

        public void InvalidateSubmission()
        {
            if (_animation != null)
                Disable("Animation execution is uncertain. Recreate the pipeline to reseed.");
        }

        public void ReportSubmitted(Submission submission)
        {
            _animation?.ReportSubmitted(submission.animation);

            if (submission.recordedMotion)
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

            if (!Application.isPlaying || SubmittedPass == submission.passName)
                return;

            SubmittedPass = submission.passName;
            int side = ArenaSide(_count);
            string countInfo = _enableCulling
                ? "VisibleCount=GPU"
                : $"Count={(_useIndirect ? _uploadedArgs.instanceCount : (uint)_count)}";

            string argsInfo = string.Empty;
            if (_useIndirect)
            {
                string argCountName = _enableCulling ? "InitialArgsInstanceCount" : "ArgsInstanceCount";
                argsInfo = $"; ArgsIndexCount={_uploadedArgs.indexCountPerInstance}; " +
                    $"{argCountName}={_uploadedArgs.instanceCount}; " +
                    $"ArgsStartIndex={_uploadedArgs.startIndex}; " +
                    $"ArgsBaseVertex={_uploadedArgs.baseVertexIndex}; " +
                    $"ArgsStartInstance={_uploadedArgs.startInstance}; " +
                    $"ArgsOffset={ArgsOffset}; ArgsStride={GraphicsBuffer.IndirectDrawIndexedArgs.size}";
            }

            string motionInfo = _enableMotion
                ? $"; MotionKernel={MotionKernel}; MotionThreads={MotionThreads}x1x1; MotionGroups={_motionGroups}x1x1"
                : string.Empty;

            string cullingInfo = _enableCulling
                ? $"; CullingKernel={CullingKernel}; CullingThreads={CullingThreads}x1x1; " +
                  $"CullingGroups={_cullingGroups}x1x1; VisibleCapacity={_visibleIndices.count}; " +
                  $"VisibleStride={sizeof(uint)}; CountOffset={ArgsInstanceCountOffset}"
                : string.Empty;

            Debug.Log($"{Prefix} Submitted; Mode={Mode}; Motion={MotionMode}; Culling={CullingMode}; " +
                $"API={SystemInfo.graphicsDeviceType}; {countInfo}; RequestedCount={_count}; " +
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                (_ranks ? BenchmarkSettings.LayoutInfo + "; " : $"Arena=1; Tier={side}x{side}; ") +
#else
                $"Arena=1; Tier={side}x{side}; " +
#endif
                $"Stride={Stride}; Capacity={_buffer.count}; Mesh={_mesh.name}; Submesh={Submesh}; " +
                $"Pass={SubmittedPass}{argsInfo}{motionInfo}{cullingInfo}" +
                (_animation != null ? _animation.SubmissionInfo(submission.animation) : "; Animation=Off"));
        }

        private void ReleaseResources()
        {
            if (_properties != null)
            {
                _properties.Clear();
                _properties = null;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            ReleaseMuster();
            ReleaseDuel();
            _duelFailure = null;
#endif
            _animation?.Dispose();
            _animation = null;
            _visibleIndices?.Dispose();
            _visibleIndices = null;
            _frustumPlanes = null;
            _packedPlanes = null;
            _meshSphere = default;
            _cullingKernel = 0;
            _cullingGroups = 0;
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
            if (_enableMotion || _enableRigidAnimation)
                UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
            _unavailable = true;
            ReleaseResources();
        }
    }
}