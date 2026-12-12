using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    public sealed class ClaxRenderPipeline : RenderPipeline
    {
        private readonly CommandBuffer _commands = new CommandBuffer
        {
            name = "CLAX Camera Clear"
        };

        private bool _hasReportedGameRender;

        protected override void Render(ScriptableRenderContext context, List<Camera> cameras)
        {
            BeginContextRendering(context, cameras);
            try
            {
                foreach (Camera camera in cameras)
                {
                    if (SupportsCamera(camera))
                        RenderCamera(context, camera);
                }
            }
            finally
            {
                EndContextRendering(context, cameras);
            }
        }

        private static bool SupportsCamera(Camera camera)
        {
            if (camera == null || camera.stereoEnabled ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
                return false;

#if UNITY_EDITOR
            if (camera.cameraType == CameraType.SceneView)
                return true;
#endif

            return camera.cameraType == CameraType.Game &&
                   camera.targetTexture == null &&
                   camera.targetDisplay == 0 &&
                   camera.rect == new Rect(0f, 0f, 1f, 1f);
        }

        private void RenderCamera(ScriptableRenderContext context, Camera camera)
        {
            BeginCameraRendering(context, camera);
            try
            {
                context.SetupCameraProperties(camera);

                // CameraTarget is relative to the current camera, not a fixed screen.
                _commands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                _commands.SetViewport(camera.pixelRect);

                Color clearColor = camera.backgroundColor;
                if (QualitySettings.activeColorSpace == ColorSpace.Linear)
                    clearColor = clearColor.linear;
                clearColor.a = 1f;

                // Unity's conventional depth clear; do not use raw Vulkan Z here.
                _commands.ClearRenderTarget(true, true, clearColor);
                context.ExecuteCommandBuffer(_commands);
                _commands.Clear();
                context.Submit();

                if (!_hasReportedGameRender && camera.cameraType == CameraType.Game &&
                    Application.isPlaying)
                {
                    _hasReportedGameRender = true;
                    Debug.Log("[CLAX][SRP] ClaxRenderPipeline active; first Game camera clear submitted.");
                }
            }
            catch
            {
                _commands.Clear();
                throw;
            }
            finally
            {
                EndCameraRendering(context, camera);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _commands.Release();

            base.Dispose(disposing);
        }
    }
}