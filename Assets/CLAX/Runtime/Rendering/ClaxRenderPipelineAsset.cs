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

        [Header("Rigid Animation")]
        [SerializeField] private bool _enableRigidAnimation;
        [SerializeField] private RigidAnimationClip _rigidAnimationClip;
        [SerializeField] private RigidAnimationClip _pulseClip;
        [SerializeField] private ComputeShader _animationShader;
        [SerializeField] private bool _enableScriptedPulses = true;
        [SerializeField, Range(-1, 127)] private int _animationTickOverride = -1;

        protected override RenderPipeline CreatePipeline()
        {
            return new ClaxRenderPipeline(_enableNativeSubpassProof, _nativeSubpassMaterial,
                _enableGpuInstances, _instanceMesh, _instanceMaterial, _instanceCount,
                _useIndirectInstances, _enableInstanceMotion, _instanceMotionShader,
                _enableInstanceCulling, _instanceCullingShader,
                _enableRigidAnimation, _rigidAnimationClip, _animationTickOverride,
                _pulseClip, _animationShader, _enableScriptedPulses);
        }
    }
}