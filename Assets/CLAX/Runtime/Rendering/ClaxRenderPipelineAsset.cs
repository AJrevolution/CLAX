using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [CreateAssetMenu(menuName = "CLAX/Render Pipeline", fileName = "ClaxRenderPipeline")]
    public sealed class ClaxRenderPipelineAsset : RenderPipelineAsset<ClaxRenderPipeline>
    {
        [SerializeField] private bool _enableNativeSubpassProof;
        [SerializeField] private Material _nativeSubpassMaterial;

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

        [Header("Mechanical Animation Probe")]
        [SerializeField] private MechanicalProbeMode _animationProbeMode;
        [SerializeField] private TextAsset _animationProbeData;
        [SerializeField, Range(-1, 15)] private int _animationProbeFrame = -1;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void ApplyBenchmarkConfiguration(
            MechanicalProbeMode mode,
            int count,
            int frame,
            bool motion,
            bool culling)
        {
            _enableNativeSubpassProof = false;
            _enableGpuInstances = true;
            _useIndirectInstances = true;

            _animationProbeMode = mode;
            _instanceCount = Mathf.Clamp(count, 1, 2048);
            _animationProbeFrame = Mathf.Clamp(frame, -1, 15);

            _enableInstanceMotion = motion;
            _enableInstanceCulling = culling;
        }
#endif

        protected override RenderPipeline CreatePipeline()
        {
            return new ClaxRenderPipeline(_enableNativeSubpassProof, _nativeSubpassMaterial,
                _enableGpuInstances, _instanceMesh, _instanceMaterial, _instanceCount,
                _useIndirectInstances, _enableInstanceMotion, _instanceMotionShader,
                _enableInstanceCulling, _instanceCullingShader,
                _animationProbeMode, _animationProbeData, _animationProbeFrame);
        }
    }
}