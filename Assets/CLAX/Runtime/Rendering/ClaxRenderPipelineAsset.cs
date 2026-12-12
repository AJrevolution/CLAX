using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [CreateAssetMenu(menuName = "CLAX/Render Pipeline", fileName = "ClaxRenderPipeline")]
    public sealed class ClaxRenderPipelineAsset : RenderPipelineAsset<ClaxRenderPipeline>
    {
        protected override RenderPipeline CreatePipeline()
        {
            return new ClaxRenderPipeline();
        }
    }
}