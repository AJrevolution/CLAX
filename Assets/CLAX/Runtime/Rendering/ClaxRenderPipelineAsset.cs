using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [CreateAssetMenu(menuName = "CLAX/Render Pipeline", fileName = "ClaxRenderPipeline")]
    public sealed class ClaxRenderPipelineAsset : RenderPipelineAsset<ClaxRenderPipeline>
    {
        [SerializeField] private bool _enableNativeSubpassProof;
        [SerializeField] private Material _nativeSubpassMaterial;
        [SerializeField] private StoredGBufferView _storedView = StoredGBufferView.Off;
        [SerializeField] private Material _gbufferDebugMaterial;
        [SerializeField] private ComputeShader _deferredLightingShader;
        [SerializeField] private ComputeShader _arenaFieldShader;
        [SerializeField] private ComputeShader _arenaParticlesShader;

        [Header("GPU Instances")]
        [SerializeField] private bool _enableGpuInstances;
        [SerializeField] private bool _useIndirectInstances;
        [SerializeField] private bool _enableInstanceMotion;
        [SerializeField] private ComputeShader _instanceMotionShader;
        [SerializeField] private bool _enableInstanceCulling;
        [SerializeField] private ComputeShader _instanceCullingShader;
        [SerializeField] private Mesh _instanceMesh;
        [SerializeField] private Material _instanceMaterial;
        [SerializeField, Range(0, 2048)] private int _instanceCount = 32;

        [Header("Rigid Animation")]
        [SerializeField] private bool _enableRigidAnimation;
        [SerializeField] private RigidAnimationClip _rigidAnimationClip;
        [SerializeField] private RigidAnimationClip _pulseClip;
        [SerializeField] private ComputeShader _animationShader;
        [SerializeField] private bool _enableScriptedPulses = true;
        [SerializeField, Range(-1, 127)] private int _animationTickOverride = -1;
        internal bool EventLitRequested => !_enableNativeSubpassProof && StoredGBuffer.UsesEvents(_storedView);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [System.NonSerialized] private bool _ranks;
        internal bool StoredRequested => _storedView != StoredGBufferView.Off;
        internal bool ScenarioRequested =>
            !_enableNativeSubpassProof && _storedView == StoredGBufferView.ParticleLit;
        internal bool BenchmarkCompatible =>
            !_enableNativeSubpassProof && !StoredRequested && _enableGpuInstances && _useIndirectInstances;

        internal BenchmarkSettings Snapshot => new BenchmarkSettings
        {
            Ranks = _ranks,
            Count = _instanceCount,
            Motion = _enableInstanceMotion,
            Culling = _enableInstanceCulling,
            Rigid = _enableRigidAnimation,
            Pulses = _enableScriptedPulses,
            Tick = _animationTickOverride
        };

        internal void ValidateBenchmark(BenchmarkSettings value)
        {
            if (!BenchmarkCompatible)
                throw new System.InvalidOperationException(value.Ranks
                    ? "Ranks requires Off, proof disabled and indexed indirect."
                    : "Enable indirect GPU instances and disable both diagnostics.");
            if (System.Array.IndexOf(BenchmarkSettings.Counts, value.Count) < 0 ||
                value.Tick < -1 || value.Tick > 127)
                throw new System.ArgumentException("Unsupported count or tick.");
            if (_instanceMesh == null || _instanceMesh.name != "MechanicalAgent" ||
                _instanceMaterial == null || !_instanceMaterial.enableInstancing ||
                _instanceMaterial.shader == null || _instanceMaterial.shader.name != "CLAX/GpuInstances")
                throw new System.InvalidOperationException("Check MechanicalAgent and its instanced material.");
            if ((value.Motion && _instanceMotionShader == null) ||
                (value.Culling && _instanceCullingShader == null))
                throw new System.InvalidOperationException("Missing motion or culling shader.");
            if (!value.Rigid)
                return;
            if (_animationShader == null || _rigidAnimationClip == null || _pulseClip == null)
                throw new System.InvalidOperationException("Rigid playback requires both clips and animation compute.");
            _rigidAnimationClip.Validate(_instanceMesh, RigidAnimationClip.Role.Idle);
            _pulseClip.Validate(_instanceMesh, RigidAnimationClip.Role.Pulse);
        }

        internal ClaxRenderPipelineAsset CloneForBenchmark(BenchmarkSettings value)
        {
            ValidateBenchmark(value);
            var clone = Instantiate(this);
            clone.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            clone.name = "CLAX Benchmark";
            clone._ranks = value.Ranks;
            clone._instanceCount = value.Count;
            clone._enableInstanceMotion = value.Motion;
            clone._enableInstanceCulling = value.Culling;
            clone._enableRigidAnimation = value.Rigid;
            clone._enableScriptedPulses = value.Rigid && value.Pulses;
            clone._animationTickOverride = value.Rigid ? value.Tick : -1;
            return clone;
        }
#endif

        protected override RenderPipeline CreatePipeline()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            try
            {
                if (_ranks)
                    ValidateBenchmark(Snapshot);
                var pipeline = BuildPipeline();
                pipeline.BindSource(this);
                return pipeline;
            }
            catch (System.Exception error)
            {
                BenchmarkProbe.CreationFailed(this, error.Message);
                throw;
            }
#else
            return BuildPipeline();
#endif
        }

        private ClaxRenderPipeline BuildPipeline()
        {
            return new ClaxRenderPipeline(_enableNativeSubpassProof, _nativeSubpassMaterial,
                _enableGpuInstances, _instanceMesh, _instanceMaterial, _instanceCount,
                _useIndirectInstances, _enableInstanceMotion, _instanceMotionShader,
                _enableInstanceCulling, _instanceCullingShader,
                _enableRigidAnimation, _rigidAnimationClip, _animationTickOverride,
                _pulseClip, _animationShader, _enableScriptedPulses,
                _storedView, _gbufferDebugMaterial, _deferredLightingShader, _arenaFieldShader,
                _storedView == StoredGBufferView.ParticleLit ? _arenaParticlesShader : null);
        }
    }
}