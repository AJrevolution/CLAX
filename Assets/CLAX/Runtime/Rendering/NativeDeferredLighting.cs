using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CLAX.Rendering
{
    internal sealed class NativeDeferredLighting : IDisposable
    {
        private const string Prefix = "[CLAX][NativeLit]";
        private const GraphicsFormat DataFormat = GraphicsFormat.R8G8B8A8_UNorm;
        private const GraphicsFormat OutputFormat = GraphicsFormat.R8G8B8A8_SRGB;
        private static readonly int LitTexture = Shader.PropertyToID("_ClaxNativeLit");

        // Pair with the exact format used by the stored reference.
        private static readonly GraphicsFormat ReferenceDepth = GraphicsFormat.D32_SFloat;

        private readonly Material _material;
        private readonly int _count;
        private readonly DeferredFrame _frame = new DeferredFrame();
        private Targets _targets;
        private int _lightingPass;
        private int _presentationPass;
        private int _width;
        private int _height;
        private int _mask;
        private UnityEngine.SceneManagement.Scene _scene;
        private bool _failed;
        private bool _reported;
        private bool _cameraRejected;
        private bool _revalidate;

        internal NativeDeferredLighting(Material material, int count)
        {
            _material = material;
            _count = count;
            Application.focusChanged += OnFocus;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayMode;
#endif
        }

        private void OnFocus(bool focused)
        {
            if (focused)
                _revalidate = true;
        }

        internal bool TryPrepare(Camera camera, GpuInstanceRenderer agents, CullingResults culling)
        {
            if (camera.allowDynamicResolution || (camera.allowMSAA && QualitySettings.antiAliasing > 1) ||
                !DeferredFrame.SupportsProjection(camera))
            {
                if (!_cameraRejected)
                    Debug.LogWarning($"{Prefix} SKIPPED; Use 1x perspective without dynamic resolution or oblique clipping. Using forward path.");
                _cameraRejected = true;
                _reported = false;
                return false;
            }

            _cameraRejected = false;
            if (!EnsureReady(camera, agents))
                return false;

            _frame.Prepare(camera, culling, StoredGBufferView.NativeLit,
                _targets.Lighting, _targets.Presentation);
            return true;
        }

        private bool EnsureReady(Camera camera, GpuInstanceRenderer agents)
        {
            int width = camera.pixelWidth;
            int height = camera.pixelHeight;
            var scene = camera.gameObject.scene;
            bool same = width == _width && height == _height && scene == _scene &&
                camera.cullingMask == _mask;
            if (same && _failed)
                return false;

            bool valid = _targets != null && _targets.Valid(width, height);
            if (same && valid && !_revalidate)
                return true;

            bool lost = same && _targets != null && !valid;
            _width = width;
            _height = height;
            _mask = camera.cullingMask;
            _scene = scene;
            _revalidate = false;
            _failed = false;
            try
            {
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                    return Reject($"Vulkan required, active API={SystemInfo.graphicsDeviceType}.");
                if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                    return Reject("Linear color space required.");
                if (width <= 0 || height <= 0 || width > SystemInfo.maxTextureSize ||
                    height > SystemInfo.maxTextureSize)
                    return Reject("Unsupported camera extent.");
                if (SystemInfo.supportedRenderTargetCount < 2 || !Renderable(DataFormat))
                    return Reject("Two RGBA8 UNorm color outputs required.");
                if (!Renderable(OutputFormat) ||
                    !SystemInfo.IsFormatSupported(OutputFormat, GraphicsFormatUsage.Sample))
                    return Reject("RGBA8 sRGB output requires Render and Sample support.");

                if (!_material || !_material.shader || !_material.shader.isSupported ||
                    _material.shader.name != "CLAX/GBufferDebug")
                    return Reject("Assign the supported CLAX/GBufferDebug material.");
                _lightingPass = _material.FindPass("LightNative");
                _presentationPass = _material.FindPass("PresentNative");
                if (_lightingPass < 0 || !_material.GetShaderPassEnabled("ClaxNativeLighting"))
                    return Reject("LightNative unavailable.");
                if (_presentationPass < 0 || _presentationPass == _lightingPass ||
                    !_material.GetShaderPassEnabled("ClaxNativePresent"))
                    return Reject("PresentNative unavailable.");
                if (!DeferredFrame.GeometryReady(camera, _count, agents, out string reason))
                    return Reject(reason);

                GraphicsFormat depth = ReferenceDepth;
                if (depth != GraphicsFormat.D32_SFloat && depth != GraphicsFormat.D24_UNorm_S8_UInt)
                    return Reject("Unsupported reference depth format.");
                if (!Renderable(depth))
                    return Reject($"Cannot render {depth}. Check the stored depth choice.");

                if (valid && _targets.Depth == depth)
                {
                    if (!same)
                        _reported = false;
                    return true;
                }

                var next = new Targets();
                try
                {
                    next.Create(width, height, depth);
                }
                catch
                {
                    next.Dispose();
                    throw;
                }

                Targets old = _targets;
                _targets = next;
                _reported = false;
                old?.Dispose();
                if (lost)
                    Debug.LogWarning($"{Prefix} Lost native targets. Recreated {_width}x{_height} for NativeLit.");
                return true;
            }
            catch (Exception e)
            {
                return Reject($"{e.GetType().Name}: {e.Message}");
            }
        }

        private static bool Renderable(GraphicsFormat format) =>
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render);

        internal bool Reject(string reason)
        {
            if (!_failed)
                Debug.LogWarning($"{Prefix} SKIPPED; Size={_width}x{_height}; {reason} Using forward path.");
            _failed = true;
            Release();
            return false;
        }

        internal void BeginGeometry(CommandBuffer cmd)
        {
            cmd.SetGlobalMatrix(DeferredFrame.VP, _frame.GeometryVP);
            cmd.BeginSample("CLAX Native Deferred");
            cmd.BeginRenderPass(_width, _height, 1, 1, _targets.Attachments, 2, -1, _targets.Subpasses);
            cmd.SetViewport(new Rect(0, 0, _width, _height));
        }

        internal void LightAndPresent(CommandBuffer cmd, Camera camera)
        {
            cmd.NextSubPass();
            cmd.SetViewport(new Rect(0, 0, _width, _height));
            cmd.DrawProcedural(Matrix4x4.identity, _material, _lightingPass,
                MeshTopology.Triangles, 3, 1, _targets.Lighting);
            cmd.EndRenderPass();
            cmd.SetGlobalMatrix(DeferredFrame.VP, Matrix4x4.identity);
            cmd.EndSample("CLAX Native Deferred");

            cmd.BeginSample("CLAX Native Present");
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.SetViewport(camera.pixelRect);
            cmd.DrawProcedural(Matrix4x4.identity, _material, _presentationPass,
                MeshTopology.Triangles, 3, 1, _targets.Presentation);
            cmd.EndSample("CLAX Native Present");
        }

        internal void ReportSubmitted(string pass)
        {
            if (!Application.isPlaying || (_reported && !_frame.SunChanged))
                return;

            _reported = true;
            string choice = _targets.Depth == GraphicsFormat.D32_SFloat ? "Preferred" : "Stored D24 match";
            Debug.Log($"{Prefix} Submitted; Path=NativeLit; API={SystemInfo.graphicsDeviceType}; " +
                $"Size={_width}x{_height}; Samples={_targets.Output.antiAliasing}; " +
                $"RequestedG0={DataFormat}; RequestedG1={DataFormat}; RequestedD={_targets.Depth}; " +
                $"DepthChoice={choice}; RequestedA3={OutputFormat}; ActualA3={_targets.Output.graphicsFormat}; " +
                $"ReversedZ={SystemInfo.usesReversedZBuffer}; RequestedCount={_count}; AgentPass={pass}; " +
                $"Consumer=LightNative; Present=PresentNative{_frame.DescribeLights(Prefix)}");
        }

        private void Release()
        {
            _targets?.Dispose();
            _targets = null;
            _reported = false;
        }

#if UNITY_EDITOR
        private void OnPlayMode(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingEditMode ||
                state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                Release();
                _frame.Reset();
                _failed = _cameraRejected = false;
            }
        }
#endif

        public void Dispose()
        {
            Application.focusChanged -= OnFocus;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayMode;
#endif
            Release();
        }

        private sealed class Targets : IDisposable
        {
            internal readonly MaterialPropertyBlock Lighting = new MaterialPropertyBlock();
            internal readonly MaterialPropertyBlock Presentation = new MaterialPropertyBlock();
            internal NativeArray<AttachmentDescriptor> Attachments;
            internal NativeArray<SubPassDescriptor> Subpasses;
            internal RenderTexture Output;
            internal GraphicsFormat Depth;

            internal void Create(int width, int height, GraphicsFormat depth)
            {
                Depth = depth;
                var desc = new RenderTextureDescriptor(width, height, OutputFormat, GraphicsFormat.None, 1)
                {
                    dimension = TextureDimension.Tex2D,
                    volumeDepth = 1,
                    msaaSamples = 1,
                    bindMS = false,
                    useMipMap = false,
                    autoGenerateMips = false,
                    useDynamicScale = false,
                    enableRandomWrite = false,
                    memoryless = RenderTextureMemoryless.None
                };
                Output = new RenderTexture(desc);
                Output.name = "CLAX Native Lit";
                Output.filterMode = FilterMode.Point;
                Output.wrapMode = TextureWrapMode.Clamp;
                Output.hideFlags = HideFlags.HideAndDontSave;
                if (!Output.Create() || !OutputValid(width, height))
                    throw new InvalidOperationException($"Expected single-sample {OutputFormat} without depth, " +
                        $"got {Output.graphicsFormat}/{Output.depthStencilFormat}, samples={Output.antiAliasing}.");

                Attachments = new NativeArray<AttachmentDescriptor>(4, Allocator.Persistent);
                Attachments[0] = Cleared(DataFormat);
                Attachments[1] = Cleared(DataFormat);
                Attachments[2] = Cleared(depth);
                var lit = new AttachmentDescriptor(OutputFormat);
                lit.ConfigureTarget(new RenderTargetIdentifier(Output), false, true);
                if (lit.loadAction != RenderBufferLoadAction.DontCare ||
                    lit.storeAction != RenderBufferStoreAction.Store || lit.graphicsFormat != OutputFormat)
                    throw new InvalidOperationException("Unexpected native output descriptor.");
                Attachments[3] = lit;

                var geometry = new SubPassDescriptor
                {
                    inputs = new AttachmentIndexArray(0),
                    colorOutputs = new AttachmentIndexArray(2),
                    flags = SubPassFlags.None
                };
                geometry.colorOutputs[0] = 0;
                geometry.colorOutputs[1] = 1;

                var lighting = new SubPassDescriptor
                {
                    inputs = new AttachmentIndexArray(3),
                    colorOutputs = new AttachmentIndexArray(1),
                    flags = depth == GraphicsFormat.D32_SFloat
                        ? SubPassFlags.ReadOnlyDepth : SubPassFlags.ReadOnlyDepthStencil
                };
                lighting.inputs[0] = 0;
                lighting.inputs[1] = 1;
                lighting.inputs[2] = 2;
                lighting.colorOutputs[0] = 3;

                Subpasses = new NativeArray<SubPassDescriptor>(2, Allocator.Persistent);
                Subpasses[0] = geometry;
                Subpasses[1] = lighting;
                Presentation.SetTexture(LitTexture, Output);
            }

            private static AttachmentDescriptor Cleared(GraphicsFormat format)
            {
                var attachment = new AttachmentDescriptor(format)
                {
                    storeAction = RenderBufferStoreAction.DontCare
                };
                attachment.ConfigureClear(Color.clear, 1f, 0u);
                if (attachment.graphicsFormat != format || attachment.loadAction != RenderBufferLoadAction.Clear ||
                    attachment.storeAction != RenderBufferStoreAction.DontCare)
                    throw new InvalidOperationException($"Unexpected unbacked descriptor for {format}.");
                return attachment;
            }

            internal bool Valid(int width, int height) =>
                Attachments.IsCreated && Subpasses.IsCreated && OutputValid(width, height);

            private bool OutputValid(int width, int height)
            {
                if (!Output || !Output.IsCreated() || Output.graphicsFormat != OutputFormat ||
                    Output.depthStencilFormat != GraphicsFormat.None || Output.antiAliasing != 1 ||
                    !Output.sRGB || Output.mipmapCount != 1)
                    return false;

                var d = Output.descriptor;
                return d.width == width && d.height == height && d.volumeDepth == 1 &&
                    d.dimension == TextureDimension.Tex2D &&
                    !d.bindMS && !d.useMipMap && !d.autoGenerateMips && !d.useDynamicScale &&
                    !d.enableRandomWrite && d.memoryless == RenderTextureMemoryless.None;
            }

            public void Dispose()
            {
                Presentation.Clear();
                Lighting.Clear();
                if (Subpasses.IsCreated)
                    Subpasses.Dispose();
                if (Attachments.IsCreated)
                    Attachments.Dispose();
                if (Output)
                {
                    if (Application.isPlaying)
                        Object.Destroy(Output);
                    else
                        Object.DestroyImmediate(Output);
                }
                Output = null;
            }
        }
    }
}