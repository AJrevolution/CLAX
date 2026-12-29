#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed partial class GpuInstanceRenderer
    {
        private const string DuelKernel = "BuildDuelFormation";
        private static readonly int DuelRanksId = Shader.PropertyToID("_DuelRanks");
        private bool _duelRequested;
        private GraphicsBuffer _duelOutput;
        private Vector4[] _duelRanks;
        private int _duelKernel = -1;
        private string _duelFailure;

        internal void RequestDuel() => _duelRequested = true;

        private bool ValidDuelBuffer(GraphicsBuffer buffer) =>
            buffer != null && buffer.IsValid() && buffer.count == 32 && buffer.stride == Stride;

        private string DuelConfiguration()
        {
            if (!_duelRequested) return "Duel requires Particle Lit";
            if (_count != 32) return "Duel requires 32 requested combatants";
            if (!_useIndirect || !_enableCulling) return "Duel requires indirect rendering and GPU culling";
            if (_enableMotion) return "Disable legacy instance motion for Duel";
            if (!_enableRigidAnimation || !_enableScriptedPulses) return "Enable rigid animation and scripted pulses";
#if !UNITY_EDITOR
            if (_animationTickOverride != -1) return "Duel requires live animation on device";
#endif
            if (!_motionShader) return "Assign InstanceMotion.compute for Duel";
            return null;
        }

        internal string DuelBlock
        {
            get
            {
                string reason = _duelFailure ?? DuelConfiguration();
                if (reason != null) return reason;
                if (_duelKernel < 0 || !_motionShader.IsSupported(_duelKernel))
                    return "Duel kernel unavailable";
                if (!ValidDuelBuffer(_buffer) || !ValidDuelBuffer(_duelOutput) ||
                    ReferenceEquals(_buffer, _duelOutput) || _duelRanks == null)
                    return "Duel instance buffer unavailable";
                return null;
            }
        }

        private void InitializeDuel()
        {
            if (!_duelRequested || !Application.isPlaying)
                return;
            _duelFailure = DuelConfiguration();
            if (_duelFailure != null)
                return;

            try
            {
                if (SystemInfo.maxComputeBufferInputsCompute < 2 || !ValidDuelBuffer(_buffer))
                    _duelFailure = "Duel requires two structured buffers";
                else if (!_motionShader.HasKernel(DuelKernel))
                    _duelFailure = "BuildDuelFormation kernel missing";
                else
                {
                    _duelKernel = _motionShader.FindKernel(DuelKernel);
                    if (_duelKernel < 0 || !_motionShader.IsSupported(_duelKernel))
                    {
                        _duelFailure = "BuildDuelFormation unsupported";
                        return;
                    }
                    _motionShader.GetKernelThreadGroupSizes(_duelKernel, out uint x, out uint y, out uint z);
                    if (x != 64 || y != 1 || z != 1)
                    {
                        _duelFailure = "Duel requires a 64 x 1 x 1 thread group";
                        return;
                    }
                    _duelRanks = new Vector4[4];
                    _duelOutput = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _count, Stride);
                    _duelOutput.name = "CLAX Duel Roots";
                    _duelFailure = DuelBlock;
                }
            }
            catch (Exception e)
            {
                _duelFailure = $"Duel initialization failed ({e.GetType().Name})";
            }
            finally
            {
                if (_duelFailure != null)
                    ReleaseDuel();
            }
        }

        private void ReleaseDuel()
        {
            _duelOutput?.Dispose();
            _duelOutput = null;
            _duelRanks = null;
            _duelKernel = -1;
        }

        // Record first so a failed optional dispatch can be discarded before pose or cull work.
        private string RecordDuel(CommandBuffer commands, int tick)
        {
            string reason = DuelBlock;
            if (reason != null)
                return reason;
            for (int i = 0; i < _duelRanks.Length; i++)
                _duelRanks[i] = DuelScore.Rank(tick, i);

            try
            {
                commands.BeginSample("CLAX Duel Formation");
                commands.SetComputeBufferParam(_motionShader, _duelKernel, RestInstancesId, _buffer);
                commands.SetComputeBufferParam(_motionShader, _duelKernel, InstancesId, _duelOutput);
                commands.SetComputeIntParam(_motionShader, LogicalCountId, _count);
                commands.SetComputeVectorArrayParam(_motionShader, DuelRanksId, _duelRanks);
                commands.DispatchCompute(_motionShader, _duelKernel, 1, 1, 1);
                commands.EndSample("CLAX Duel Formation");
                return null;
            }
            catch (Exception e)
            {
                commands.Clear();
                _duelFailure = $"Duel recording failed ({e.GetType().Name})";
                return _duelFailure;
            }
        }
    }
}
#endif