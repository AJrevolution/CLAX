using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [CreateAssetMenu(menuName = "CLAX/Render Pipeline", fileName = "ClaxRenderPipeline")]
    public sealed class ClaxRenderPipelineAsset : RenderPipelineAsset<ClaxRenderPipeline>
    {
        [SerializeField] private bool _enableNativeSubpassProof;
        [SerializeField] private Material _nativeSubpassMaterial;

        protected override RenderPipeline CreatePipeline()
        {
            return new ClaxRenderPipeline(_enableNativeSubpassProof, _nativeSubpassMaterial);
        }
    }
}