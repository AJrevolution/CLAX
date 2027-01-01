using System;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed class RigidAnimationPlayback : IDisposable
    {
        internal const string FixedPassName = "GpuInstancesRigid";
        internal const string CulledPassName = "GpuInstancesRigidCulled";
        internal const int StateStride = 16;
        private const string KernelName = "UpdateAnimation";
        private const int Threads = 64;
        private const long FirstPulse = 16;
        private const long Interval = 32;
        private const string Sample = "CLAX Instance Animation";

        private static readonly int PosesId = Shader.PropertyToID("_RigidPartPoses");
        private static readonly int StatesId = Shader.PropertyToID("_AnimationStates");
        private static readonly int LogicalCountId = Shader.PropertyToID("_LogicalCount");
        private static readonly int IdleStartId = Shader.PropertyToID("_IdleStart");
        private static readonly int PulseStartId = Shader.PropertyToID("_PulseStart");
        private static readonly int IdleFramesId = Shader.PropertyToID("_IdleFrames");
        private static readonly int PulseFramesId = Shader.PropertyToID("_PulseFrames");
        private static readonly int PartCountId = Shader.PropertyToID("_PartCount");
        private static readonly int IdleAdvanceId = Shader.PropertyToID("_IdleAdvance");
        private static readonly int AgeAdvanceId = Shader.PropertyToID("_AgeAdvance");
        private static readonly int HasPulseId = Shader.PropertyToID("_HasPulse");
        private static readonly int PulseGroupId = Shader.PropertyToID("_PulseGroup");
        private static readonly int EventAgeId = Shader.PropertyToID("_EventAge");

        [StructLayout(LayoutKind.Sequential)]
        internal struct State
        {
            public uint idleFrame;
            public uint clipId;
            public uint clipFrame;
            public uint poseBase;
        }

        internal readonly struct Step
        {
            public readonly long tick;
            public readonly double time;
            public readonly int frame;
            public readonly bool dispatched;

            public Step(long tick, double time, int frame, bool dispatched)
            {
                this.tick = tick;
                this.time = time;
                this.frame = frame;
                this.dispatched = dispatched;
            }
        }

        private readonly RigidAnimationClip _idle;
        private readonly RigidAnimationClip _pulse;
        private readonly ComputeShader _shader;
        private readonly int _kernel;
        private readonly int _count;
        private readonly int _groups;
        private readonly int _tickOverride;
        private readonly bool _pulses;
        private readonly int _pulseStart;
        private readonly int _records;
        private readonly int _parts;
        private readonly int _idleFrames;
        private readonly int _pulseFrames;
        private readonly int _rate;
        private readonly int _requiredSlots;
        private readonly int _availableSlots;

        private GraphicsBuffer _poses;
        private GraphicsBuffer _states;
        private bool _hasEpoch;
        private double _epoch;
        private int _lastFrame;
        private long _lastTick;

        public RigidAnimationPlayback(Mesh mesh, RigidAnimationClip idle, RigidAnimationClip pulse,
            ComputeShader shader, int count, bool culled, bool pulses, int tickOverride)
        {
            _requiredSlots = culled ? 4 : 3;
            _availableSlots = SystemInfo.maxComputeBufferInputsVertex;
            if (_availableSlots < _requiredSlots)
                throw new InvalidOperationException(
                    $"Rigid playback needs {_requiredSlots} vertex buffers, available {_availableSlots}.");
            if (!SystemInfo.supportsComputeShaders || SystemInfo.maxComputeBufferInputsCompute < 1)
                throw new InvalidOperationException("Animation needs one compute buffer binding.");
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (tickOverride < -1 || tickOverride > 127)
                throw new ArgumentOutOfRangeException(nameof(tickOverride), tickOverride,
                    "Expected -1 for live playback or a frozen tick in [0, 127].");
            if (idle == null || pulse == null || idle == pulse)
                throw new InvalidOperationException("Assign distinct IdleSweep and MechanicalPulse assets.");

            idle.Validate(mesh, RigidAnimationClip.Role.Idle);
            pulse.Validate(mesh, RigidAnimationClip.Role.Pulse);
            if (shader == null || !shader.HasKernel(KernelName))
                throw new InvalidOperationException($"Assign InstanceAnimation with kernel {KernelName}.");

            _kernel = shader.FindKernel(KernelName);
            if (!shader.IsSupported(_kernel))
                throw new InvalidOperationException($"Unsupported animation kernel {KernelName}.");
            shader.GetKernelThreadGroupSizes(_kernel, out uint x, out uint y, out uint z);
            if (x != Threads || y != 1u || z != 1u)
                throw new InvalidOperationException($"Unexpected animation group size {x}x{y}x{z}.");

            if (UnsafeUtility.SizeOf<State>() != StateStride ||
                Marshal.OffsetOf<State>(nameof(State.idleFrame)).ToInt32() != 0 ||
                Marshal.OffsetOf<State>(nameof(State.clipId)).ToInt32() != 4 ||
                Marshal.OffsetOf<State>(nameof(State.clipFrame)).ToInt32() != 8 ||
                Marshal.OffsetOf<State>(nameof(State.poseBase)).ToInt32() != 12)
                throw new InvalidOperationException("Expected four uints at offsets 0/4/8/12.");

            _idle = idle;
            _pulse = pulse;
            _shader = shader;
            _count = count;
            _groups = (count + Threads - 1) / Threads;
            _tickOverride = tickOverride;
            _pulses = pulses;
            _parts = idle.PartCount;
            _rate = idle.SampleRate;
            _idleFrames = idle.FrameCount;
            _pulseFrames = pulse.FrameCount;
            _pulseStart = idle.PoseCount;
            _records = checked(_pulseStart + pulse.PoseCount);
            if (PoseBytes > SystemInfo.maxGraphicsBufferSize || StateBytes > SystemInfo.maxGraphicsBufferSize)
                throw new InvalidOperationException("Animation buffer exceeds reported maximum size.");
        }

        private long PoseBytes => checked((long)_records * RigidAnimationClip.PoseStride);
        private long StateBytes => checked((long)_count * StateStride);

        public bool IsValid => _shader != null && _poses != null && _poses.IsValid() &&
            _states != null && _states.IsValid();

        internal State[] CreateSeed()
        {
            var result = new State[_count];
            for (int i = 0; i < result.Length; i++)
            {
                uint frame = (uint)(i % _idleFrames);
                result[i] = new State
                {
                    idleFrame = frame,
                    clipId = 0,
                    clipFrame = frame,
                    poseBase = frame * (uint)_parts
                };
            }
            return result;
        }

        public void Initialize(MaterialPropertyBlock properties)
        {
            _poses = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                _records, RigidAnimationClip.PoseStride);
            if (!_poses.IsValid() || _poses.count != _records || _poses.stride != RigidAnimationClip.PoseStride)
                throw new InvalidOperationException("Rigid pose buffer creation or layout check failed.");

            _states = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, StateStride);
            if (!_states.IsValid() || _states.count != _count || _states.stride != StateStride)
                throw new InvalidOperationException("Animation state buffer creation or layout check failed.");

            _idle.Upload(_poses, 0);
            _pulse.Upload(_poses, _pulseStart);
            _states.SetData(CreateSeed());
            properties.SetBuffer(PosesId, _poses);
            properties.SetBuffer(StatesId, _states);
        }

        public Step Record(CommandBuffer commands)
        {
            int frame = Time.frameCount;
            double time = Time.timeAsDouble;
            long tick = _tickOverride >= 0 ? _tickOverride : 0L;
            if (_tickOverride < 0 && Application.isPlaying && _hasEpoch)
            {
                tick = frame == _lastFrame ? _lastTick :
                    checked((long)Math.Floor(Math.Max(0.0, time - _epoch) * _rate));
            }

            bool dispatched = RecordUpdate(commands, _states, _lastTick, tick);
            return new Step(tick, time, frame, dispatched);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal long NextComparisonBase()
        {
            if (_rate != 8 || _idleFrames != 16 || _pulseFrames != 8 || !_pulses || _tickOverride != -1)
                throw new InvalidOperationException("Comparison requires live 8 Hz idle and scripted pulses.");
            return checked((_lastTick / 64L + 1L) * 64L);
        }

        internal Step RecordAt(CommandBuffer commands, long tick)
        {
            bool changed = RecordUpdate(commands, _states, _lastTick, tick);
            return new Step(tick, Time.timeAsDouble, Time.frameCount, changed);
        }
#endif

        internal bool RecordUpdate(CommandBuffer commands, GraphicsBuffer states, long previous, long target)
        {
            if (previous < 0 || target < previous)
                throw new InvalidOperationException("Recreate playback before rewinding.");
            if (target == previous)
                return false;

            long delta = target - previous;
            int hasPulse = 0, group = 0, age = 0;
            if (_pulses && target >= FirstPulse)
            {
                // Earlier events have expired before the latest pulse starts.
                long elapsed = target - FirstPulse;
                long eventAge = elapsed % Interval;
                long eventTick = target - eventAge;
                if (previous < eventTick && eventAge < _pulseFrames)
                {
                    hasPulse = 1;
                    group = (int)((elapsed / Interval) & 1L);
                    age = (int)eventAge;
                }
            }

            commands.BeginSample(Sample);
            commands.SetComputeBufferParam(_shader, _kernel, StatesId, states);
            commands.SetComputeIntParam(_shader, LogicalCountId, _count);
            commands.SetComputeIntParam(_shader, IdleStartId, 0);
            commands.SetComputeIntParam(_shader, PulseStartId, _pulseStart);
            commands.SetComputeIntParam(_shader, IdleFramesId, _idleFrames);
            commands.SetComputeIntParam(_shader, PulseFramesId, _pulseFrames);
            commands.SetComputeIntParam(_shader, PartCountId, _parts);
            commands.SetComputeIntParam(_shader, IdleAdvanceId, (int)(delta % _idleFrames));
            commands.SetComputeIntParam(_shader, AgeAdvanceId, (int)Math.Min(delta, _pulseFrames));
            commands.SetComputeIntParam(_shader, HasPulseId, hasPulse);
            commands.SetComputeIntParam(_shader, PulseGroupId, group);
            commands.SetComputeIntParam(_shader, EventAgeId, age);
            commands.DispatchCompute(_shader, _kernel, _groups, 1, 1);
            commands.EndSample(Sample);
            return true;
        }

        public void ReportSubmitted(Step step)
        {
            if (!_hasEpoch && Application.isPlaying && _tickOverride < 0)
            {
                _epoch = step.time;
                _hasEpoch = true;
            }
            _lastTick = step.tick;
            _lastFrame = step.frame;
        }

        public string SubmissionInfo(Step step) =>
            $"; Animation=Rigid; Idle={_idle.ClipName}; Pulse={_pulse.ClipName}; Rate={_rate}; " +
            $"Parts={_parts}; IdleFrames={_idleFrames}; PulseFrames={_pulseFrames}; " +
            $"PoseRecords={_records}; PoseStride={RigidAnimationClip.PoseStride}; PoseBytes={PoseBytes}; " +
            $"StateCapacity={_count}; StateStride={StateStride}; StateBytes={StateBytes}; " +
            $"AnimationKernel={KernelName}; AnimationThreads={Threads}x1x1; ConfiguredGroups={_groups}x1x1; " +
            $"AnimationDispatched={step.dispatched}; VertexSlotsAvailable={_availableSlots}; " +
            $"VertexSlotsRequired={_requiredSlots}; TickMode={(_tickOverride < 0 ? "Live" : "Frozen")}; " +
            $"Override={_tickOverride}; Tick={step.tick}; Pulses={_pulses}";

        public void Dispose()
        {
            _states?.Dispose();
            _states = null;
            _poses?.Dispose();
            _poses = null;
            _hasEpoch = false;
            _epoch = 0.0;
            _lastFrame = 0;
            _lastTick = 0;
        }
    }
}