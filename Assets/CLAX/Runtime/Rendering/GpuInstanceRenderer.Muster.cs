#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed partial class GpuInstanceRenderer
    {
        private const string MusterKernel = "BuildMusterFormation";
        private static readonly int MusterTickId = Shader.PropertyToID("_MusterTick");
        private bool _muster;
        private int _musterKernel = -1;
        private GraphicsBuffer _musterOutput;

        internal long ResourceGeneration { get; private set; }
        internal string GeometryPass => StoredPassName;
        internal int GeometryIndex => _storedPass;

        private string CheckKernel(int count, out int kernel)
        {
            kernel = -1;
            if (count != 512 && count != 2048)
                return "Choose Muster 512 or 2K";
            if (!SystemInfo.supportsComputeShaders || SystemInfo.maxComputeBufferInputsCompute < 3 ||
                SystemInfo.maxComputeBufferInputsVertex < 4 || (long)count * Stride > SystemInfo.maxGraphicsBufferSize)
                return "Insufficient compute or buffer capacity";
            if (!_motionShader || !_motionShader.HasKernel(MusterKernel))
                return "Missing BuildMusterFormation";
            kernel = _motionShader.FindKernel(MusterKernel);
            if (kernel < 0 || !_motionShader.IsSupported(kernel))
                return "Muster kernel unsupported";
            _motionShader.GetKernelThreadGroupSizes(kernel, out uint x, out uint y, out uint z);
            return x == 64 && y == 1 && z == 1 ? null : "Muster requires 64 x 1 x 1 threads";
        }

        internal string MusterBlock(int count)
        {
            if (!Application.isPlaying || _count != 32 || _ranks || !_useIndirect ||
                !_enableRigidAnimation || !_enableScriptedPulses || !_enableCulling || _enableMotion)
                return "Use 32 Fit, indirect, culled, rigid, pulses, motion off";
            if (_animationTickOverride < -1 || _animationTickOverride > 127)
                return "Invalid animation override";
#if !UNITY_EDITOR
            if (_animationTickOverride != -1)
                return "Muster requires live animation";
#endif
            if (!_mesh || _mesh.name != "MechanicalAgent" || !_rigidAnimationClip || !_pulseClip ||
                !_cullingShader || !_animationShader)
                return "Check mechanical mesh, clips and compute shaders";
            try
            {
                return CheckKernel(count, out _);
            }
            catch (Exception error)
            {
                return error.Message;
            }
        }

        internal GpuInstanceRenderer CreateMuster(int count)
        {
            string reason = MusterBlock(count);
            if (reason != null)
                throw new InvalidOperationException(reason);

            var owner = new GpuInstanceRenderer(_mesh, _material, count, true, false, _motionShader,
                true, _cullingShader, true, _rigidAnimationClip, _animationTickOverride,
                _pulseClip, _animationShader, true);
            try
            {
                owner.EnableRanks();
                owner._muster = true;
                return owner;
            }
            catch
            {
                owner.Dispose();
                throw;
            }
        }

        private bool RootBuffer(GraphicsBuffer buffer) =>
            buffer != null && buffer.IsValid() && buffer.count == _count && buffer.stride == Stride;

        private void InitializeMuster()
        {
            if (!_muster)
                return;
            string reason = CheckKernel(_count, out _musterKernel);
            if (reason != null)
                throw new InvalidOperationException(reason);
            _musterOutput = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, Stride);
            _musterOutput.name = "CLAX Muster Roots";
            if (!ValidMuster())
                throw new InvalidOperationException("Invalid Muster buffers");
        }

        private bool ValidMuster() =>
            _muster && !_duelRequested && _ranks && _useIndirect && !_enableMotion &&
            _enableCulling && _enableRigidAnimation && _enableScriptedPulses &&
            _motionShader && _musterKernel >= 0 && _motionShader.IsSupported(_musterKernel) &&
            RootBuffer(_buffer) && RootBuffer(_musterOutput) && !ReferenceEquals(_buffer, _musterOutput);

        internal string PrepareScenario(BenchmarkSettings intended, bool dense)
        {
            if (_muster != dense || !_useIndirect || !BenchmarkSettings.Matches(intended))
                return "Unexpected renderer settings";
            if (!TryResolveStoredPass(out string reason))
                return reason;
            if (!EnsureReady())
                return BenchmarkFailure ?? "Renderer unavailable";
            return ScenarioFault(dense, _storedPass);
        }

        internal string ScenarioFault(bool dense, int pass)
        {
            if (_unavailable || _muster != dense || !_material || !_mesh || !_material.enableInstancing ||
                !_material.shader || !_material.shader.isSupported || _storedPass < 0 || pass != _storedPass ||
                _material.FindPass(StoredPassName) != pass ||
                !_material.GetShaderPassEnabled(_enableCulling ?
                    "ClaxGpuInstancesRigidCulledGBuffer" : "ClaxGpuInstancesRigidGBuffer"))
                return "Stored geometry pass changed";
            if (dense && (!ValidMuster() || StoredPassName != "GpuInstancesRigidCulledGBuffer"))
                return "Muster resources unavailable";
            return null;
        }

        private void RecordMuster(CommandBuffer commands, int tick)
        {
            if (!ValidMuster() || (uint)tick >= ArenaFieldEvents.EndTick)
                throw new InvalidOperationException("Invalid Muster dispatch");

            commands.BeginSample("CLAX Muster Formation");
            commands.SetComputeBufferParam(_motionShader, _musterKernel, RestInstancesId, _buffer);
            commands.SetComputeBufferParam(_motionShader, _musterKernel, InstancesId, _musterOutput);
            commands.SetComputeIntParam(_motionShader, LogicalCountId, _count);
            commands.SetComputeIntParam(_motionShader, MusterTickId, tick);
            commands.DispatchCompute(_motionShader, _musterKernel, _count / 64, 1, 1);
            commands.EndSample("CLAX Muster Formation");
        }

        private void ReleaseMuster()
        {
            _musterOutput?.Dispose();
            _musterOutput = null;
            _musterKernel = -1;
        }
    }
}
#endif