using System;
using UnityEngine;

namespace CLAX.Rendering
{
    internal sealed class RigidAnimationPlayback : IDisposable
    {
        internal const string FixedPassName = "GpuInstancesRigid";
        internal const string CulledPassName = "GpuInstancesRigidCulled";

        private static readonly int PosesId = Shader.PropertyToID("_RigidPartPoses");
        private static readonly int PartCountId = Shader.PropertyToID("_RigidPartCount");
        private static readonly int FrameCountId = Shader.PropertyToID("_RigidFrameCount");
        private static readonly int BaseTickId = Shader.PropertyToID("_RigidBaseTick");

        private readonly string _clipName;
        private readonly int _partCount;
        private readonly int _frameCount;
        private readonly int _sampleRate;
        private readonly int _poseCount;
        private readonly long _logicalBytes;
        private readonly double _duration;
        private readonly int _tickOverride;

        private GraphicsBuffer _poses;
        private bool _hasEpoch;
        private double _epoch;
        private int _lastSubmittedFrame;
        private int _lastSubmittedTick;
        private double _preparedTime;
        private int _preparedFrame;
        private int _preparedTick;

        public RigidAnimationPlayback(RigidAnimationClip clip, int tickOverride)
        {
            _clipName = clip.ClipName;
            _partCount = clip.PartCount;
            _frameCount = clip.FrameCount;
            _sampleRate = clip.SampleRate;
            _poseCount = clip.PoseCount;
            _logicalBytes = clip.LogicalBytes;
            _duration = clip.Duration;
            _tickOverride = tickOverride;
        }

        public bool IsValid => _poses != null && _poses.IsValid();

        public void Initialize(RigidAnimationClip clip, MaterialPropertyBlock properties)
        {
            _poses = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                _poseCount, RigidAnimationClip.PoseStride);
            if (!_poses.IsValid() || _poses.count != _poseCount ||
                _poses.stride != RigidAnimationClip.PoseStride)
                throw new InvalidOperationException("Rigid pose buffer creation or layout check failed.");

            clip.Upload(_poses);
            properties.SetBuffer(PosesId, _poses);
            properties.SetInteger(PartCountId, _partCount);
            properties.SetInteger(FrameCountId, _frameCount);
            properties.SetInteger(BaseTickId, 0);
        }

        public void PrepareDraw(MaterialPropertyBlock properties)
        {
            int tick = _tickOverride >= 0 ? _tickOverride : 0;
            if (_tickOverride < 0 && Application.isPlaying)
            {
                _preparedFrame = Time.frameCount;
                _preparedTime = Time.timeAsDouble;

                if (_hasEpoch)
                {
                    if (_lastSubmittedFrame == _preparedFrame)
                        tick = _lastSubmittedTick;
                    else
                    {
                        double elapsed = Math.Max(0.0, _preparedTime - _epoch);
                        tick = Math.Min(_frameCount - 1,
                            (int)Math.Floor((elapsed % _duration) * _sampleRate));
                    }
                }
            }

            _preparedTick = tick;
            properties.SetInteger(BaseTickId, tick);
        }

        public void ReportSubmitted()
        {
            if (_tickOverride >= 0 || !Application.isPlaying)
                return;

            // Commit the clock only after the draw is submitted.
            if (!_hasEpoch)
            {
                _epoch = _preparedTime;
                _hasEpoch = true;
            }

            _lastSubmittedFrame = _preparedFrame;
            _lastSubmittedTick = _preparedTick;
        }

        public string SubmissionInfo =>
            $"; Animation=Rigid; Clip={_clipName}; Parts={_partCount}; Frames={_frameCount}; " +
            $"Rate={_sampleRate}; PoseRecords={_poseCount}; PoseStride={RigidAnimationClip.PoseStride}; " +
            $"LogicalBytes={_logicalBytes}; PhaseSource=LogicalId; Override={_tickOverride}; " +
            $"BaseTick={_preparedTick}";

        public void Dispose()
        {
            _poses?.Dispose();
            _poses = null;
        }
    }
}