using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed class NativeSubpassProof : IDisposable
    {
        private const string Prefix = "[CLAX][Native]";
        private const int Width = 512;
        private const int Height = 256;
        private const GraphicsFormat Format = GraphicsFormat.R8G8B8A8_UNorm;

        // Borrowed asset; this helper owns neither the material nor its shader.
        private readonly Material _material;
        private RenderTexture _finalColour;
        private NativeArray<AttachmentDescriptor> _attachments;
        private NativeArray<SubPassDescriptor> _subPasses;
        private int _writePass;
        private int _remapPass;
        private bool _unavailable;
        private bool _reportedSubmission;

        public NativeSubpassProof(Material material)
        {
            _material = material;
        }

        public bool TryRecord(ScriptableRenderContext context, Camera camera,
            CommandBuffer commands)
        {
            if (!EnsureReady())
                return false;

            context.SetupCameraProperties(camera);
            commands.BeginSample("CLAX Native Subpass Proof");

            // One native render pass. Subpass 0 begins implicitly.
            // 2D, one sample, no depth/stencil, no shading-rate attachment.
            commands.BeginRenderPass(Width, Height, 1, 1,
                _attachments, -1, -1, _subPasses);

            commands.SetViewport(new Rect(0f, 0f, Width, Height));
            commands.DrawProcedural(Matrix4x4.identity, _material, _writePass,
                MeshTopology.Triangles, 3, 1);

            commands.NextSubPass();
            commands.SetViewport(new Rect(0f, 0f, Width, Height));
            commands.DrawProcedural(Matrix4x4.identity, _material, _remapPass,
                MeshTopology.Triangles, 3, 1);

            commands.EndRenderPass();
            commands.EndSample("CLAX Native Subpass Proof");

            // Separate presentation, after the native pass has ended.
            // This path is restricted to the existing full-viewport Game camera.
            var cameraTarget = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            commands.SetRenderTarget(cameraTarget);
            commands.SetViewport(camera.pixelRect);
            commands.Blit(new RenderTargetIdentifier(_finalColour), cameraTarget);
            return true;
        }

        private bool EnsureReady()
        {
            if (_unavailable)
                return false;

            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                return DisableProof($"API={SystemInfo.graphicsDeviceType}; Vulkan required.");

            if (_finalColour != null && _finalColour.IsCreated())
                return true;

            // Only the initialization/recreation path can fall back safely.
            // No render-pass commands have been recorded at this point.
            try
            {
                ReleaseResources();

                if (_material == null || _material.shader == null ||
                    _material.shader.name != "CLAX/NativeSubpassProof" ||
                    !_material.shader.isSupported)
                {
                    return DisableProof("Assign the supported CLAX/NativeSubpassProof material.");
                }

                _writePass = _material.FindPass("WritePattern");
                _remapPass = _material.FindPass("RemapInput");
                if (_writePass < 0 || _remapPass < 0 || _writePass == _remapPass)
                    return DisableProof("Required shader passes not found.");

                if (!SystemInfo.IsFormatSupported(Format, GraphicsFormatUsage.Render) ||
                    !SystemInfo.IsFormatSupported(Format, GraphicsFormatUsage.Sample))
                {
                    return DisableProof($"{Format} lacks Render or Sample usage support.");
                }

                var descriptor = new RenderTextureDescriptor(
                    Width, Height, Format, GraphicsFormat.None, 1)
                {
                    dimension = TextureDimension.Tex2D,
                    volumeDepth = 1,
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    enableRandomWrite = false,
                    useDynamicScale = false,
                    memoryless = RenderTextureMemoryless.None
                };

                _finalColour = new RenderTexture(descriptor)
                {
                    name = "CLAX Native Proof Final Colour",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };

                if (!_finalColour.Create() || !_finalColour.IsCreated() ||
                    _finalColour.graphicsFormat != Format ||
                    _finalColour.depthStencilFormat != GraphicsFormat.None ||
                    _finalColour.width != Width || _finalColour.height != Height ||
                    _finalColour.antiAliasing != 1)
                {
                    return DisableProof("Final colour target creation or actual format/size check failed.");
                }

                // Attachment array index 0: no backing target, DontCare load/store.
                // Attachment array index 1: explicit backing target, DontCare load, Store.
                var intermediate = new AttachmentDescriptor(Format);
                var final = new AttachmentDescriptor(Format);
                final.ConfigureTarget(new RenderTargetIdentifier(_finalColour),
                    loadExistingContents: false, storeResults: true);

                _attachments = new NativeArray<AttachmentDescriptor>(2, Allocator.Persistent);
                _attachments[0] = intermediate;
                _attachments[1] = final;

                // Subpass 0: output A (attachment 0); no input attachments.
                var write = new SubPassDescriptor
                {
                    inputs = new AttachmentIndexArray(0),
                    colorOutputs = new AttachmentIndexArray(1),
                    flags = SubPassFlags.None
                };
                write.colorOutputs[0] = 0;

                // Subpass 1: input slot 0 -> A; output slot 0 -> B (attachment 1).
                var remap = new SubPassDescriptor
                {
                    inputs = new AttachmentIndexArray(1),
                    colorOutputs = new AttachmentIndexArray(1),
                    flags = SubPassFlags.None
                };
                remap.inputs[0] = 0;
                remap.colorOutputs[0] = 1;

                _subPasses = new NativeArray<SubPassDescriptor>(2, Allocator.Persistent);
                _subPasses[0] = write;
                _subPasses[1] = remap;
                return true;
            }
            catch (Exception exception)
            {
                return DisableProof($"Initialization failed: {exception.GetType().Name}: {exception.Message}");
            }
        }

        private bool DisableProof(string reason)
        {
            _unavailable = true;
            ReleaseResources();
            Debug.LogWarning($"{Prefix} SKIPPED; {reason} Using opaque renderer.");
            return false;
        }

        public void ReportSubmitted()
        {
            if (_reportedSubmission || !Application.isPlaying)
                return;

            _reportedSubmission = true;
            Debug.Log($"{Prefix} ClaxRenderPipeline submitted diagnostic; " +
                      $"API={SystemInfo.graphicsDeviceType}; Size={Width}x{Height}; " +
                      $"Format={Format}; Samples=1; DeclaredSubpasses=2; " +
                      "Visual and Vulkan capture verification required.");
        }

        private void ReleaseResources()
        {
            if (_subPasses.IsCreated)
                _subPasses.Dispose();
            if (_attachments.IsCreated)
                _attachments.Dispose();

            if (_finalColour != null)
            {
                _finalColour.Release();
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_finalColour);
                else
                    UnityEngine.Object.DestroyImmediate(_finalColour);
            }
            _finalColour = null;
        }

        public void Dispose()
        {
            ReleaseResources();
        }
    }
}