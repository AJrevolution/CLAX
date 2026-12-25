using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CLAX.Rendering
{
    public enum StoredGBufferView
    {
        Off = 0,
        OverviewGrid = 1,
        Albedo = 2,
        WorldNormal = 3,
        EyeDepth = 4,
        SurfaceClass = 5,
        Lit = 6,
        NativeLit = 7,
        CompactLit = 8
    }

    internal sealed class StoredGBuffer : IDisposable
    {
        private const string Prefix = "[CLAX][Stored]";
        private const GraphicsFormat SurfaceFormat = GraphicsFormat.R8G8B8A8_UNorm;
        private const GraphicsFormat CompactNormalFormat = GraphicsFormat.R8G8_UNorm;
        private readonly GraphicsFormat _normalFormat;
        private readonly GlobalKeyword _octKeyword;
        private static readonly int G0 = Shader.PropertyToID("_ClaxG0");
        private static readonly int G1 = Shader.PropertyToID("_ClaxG1");
        private static readonly int Depth = Shader.PropertyToID("_ClaxDepth");
        private readonly DeferredFrame _frame = new DeferredFrame();

        private readonly StoredGBufferView _view;
        private readonly Material _debug;
        private readonly int _count;
        private Targets _targets;
        private int _consumerPass;
        private bool _unsupportedProjection;
        private int _width;
        private int _height;
        private UnityEngine.SceneManagement.Scene _scene;
        private bool _failed;
        private bool _reported;

        private bool IsLit => _view == StoredGBufferView.Lit || _view == StoredGBufferView.CompactLit;
        private string ConsumerName => IsLit ? "LightStored" : "DisplayStored";
        private string ConsumerTag => IsLit ? "ClaxStoredLighting" : "ClaxGBufferDebug";
        private string ConsumerSample => IsLit ? "CLAX Stored Lighting" : "CLAX GBuffer Debug";

        internal StoredGBuffer(StoredGBufferView view, Material debug, int count)
        {
            _view = view;
            _normalFormat = view == StoredGBufferView.CompactLit ? CompactNormalFormat : SurfaceFormat;
            _octKeyword = GlobalKeyword.Create("CLAX_G1_OCT8");
            _debug = debug;
            _count = count;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayMode;
#endif
        }

        internal bool TryPrepare(Camera camera, GpuInstanceRenderer agents, CullingResults culling)
        {
            if (IsLit && !DeferredFrame.SupportsProjection(camera))
            {
                if (!_unsupportedProjection)
                    Debug.LogWarning($"{Prefix} SKIPPED; Lit requires a non-oblique perspective camera. Using forward path.");
                _unsupportedProjection = true;
                _reported = false;
                return false;
            }

            _unsupportedProjection = false;
            if (!TryPrepareTargets(camera, agents))
                return false;

            _frame.Prepare(camera, culling, _view, _targets.Properties);
            return true;
        }

        private bool TryPrepareTargets(Camera camera, GpuInstanceRenderer agents)
        {
            int width = camera.pixelWidth;
            int height = camera.pixelHeight;
            var scene = camera.gameObject.scene;
            if (_width == width && _height == height && _scene == scene)
            {
                if (_failed)
                    return false;
                if (_targets != null && _targets.Valid(width, height, _normalFormat))
                    return true;
            }

            _width = width;
            _height = height;
            _scene = scene;
            _reported = false;
            _failed = false;
            try
            {
                bool standard = (int)_view >= (int)StoredGBufferView.OverviewGrid &&
                                (int)_view <= (int)StoredGBufferView.Lit;
                if (!standard && _view != StoredGBufferView.CompactLit)
                    return Reject("Invalid stored view.");
                if (SystemInfo.supportedRenderTargetCount < 2)
                    return Reject("Two simultaneous color targets required.");
                if (!Supports(SurfaceFormat))
                    return Reject($"G0 requires Render and Sample support for {SurfaceFormat}.");
                if (!Supports(_normalFormat))
                    return Reject($"G1 requires Render and Sample support for {_normalFormat}.");
                if (width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize ||
                    (_view == StoredGBufferView.OverviewGrid && (width < 2 || height < 2)))
                    return Reject("Unsupported viewport extent.");
                if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                    return Reject("Linear color space required.");
                if (camera.allowDynamicResolution || (camera.allowMSAA && QualitySettings.antiAliasing > 1))
                    return Reject("Use a single-sample camera without dynamic resolution.");
                if (!_debug || !_debug.shader || !_debug.shader.isSupported ||
                    _debug.shader.name != "CLAX/GBufferDebug")
                    return Reject("Assign the supported CLAX/GBufferDebug material.");
                _consumerPass = _debug.FindPass(ConsumerName);
                if (_consumerPass < 0 || !_debug.GetShaderPassEnabled(ConsumerTag))
                    return Reject($"{ConsumerName} pass unavailable.");
                if (!DeferredFrame.GeometryReady(camera, _count, agents, out string reason))
                    return Reject(reason);

                var next = new Targets();
                try
                {
                    next.Create(width, height, _normalFormat);
                }
                catch
                {
                    next.Dispose();
                    throw;
                }

                Targets old = _targets;
                _targets = next;
                old?.Dispose();
                return true;
            }
            catch (Exception error)
            {
                return Reject($"{error.GetType().Name}: {error.Message}");
            }
        }        

        private static bool Supports(GraphicsFormat format) =>
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render) &&
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample);

        internal bool Reject(string reason)
        {
            if (!_failed)
                Debug.LogWarning($"{Prefix} SKIPPED; View={_view}; Size={_width}x{_height}; " +
                    $"{reason} Using forward path.");
            _failed = true;
            Release();
            return false;
        }

        internal void BeginGeometry(CommandBuffer cmd)
        {
            cmd.BeginSample("CLAX Stored Geometry");
            cmd.SetKeyword(_octKeyword, _normalFormat == CompactNormalFormat);
            cmd.SetRenderTarget(_targets.Binding);
            cmd.SetViewport(new Rect(0, 0, _width, _height));
            cmd.ClearRenderTarget(true, true, Color.clear, 1f);
            cmd.SetGlobalMatrix(DeferredFrame.VP, _frame.GeometryVP);
        }

        internal void Present(CommandBuffer cmd, Camera camera)
        {
            cmd.SetGlobalMatrix(DeferredFrame.VP, Matrix4x4.identity);
            cmd.EndSample("CLAX Stored Geometry");
            cmd.BeginSample(ConsumerSample);
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.SetViewport(camera.pixelRect);
            cmd.DrawProcedural(Matrix4x4.identity, _debug, _consumerPass,
                MeshTopology.Triangles, 3, 1, _targets.Properties);
            cmd.SetKeyword(_octKeyword, false);
            cmd.EndSample(ConsumerSample);
        }

        internal void ReportSubmitted(string pass)
        {
            if (!Application.isPlaying || (_reported && (!IsLit || !_frame.SunChanged)))
                return;

            string lights = IsLit ? _frame.DescribeLights(Prefix) : string.Empty;
            _reported = true;
            Debug.Log($"{Prefix} Submitted; Path=Stored; View={_view}; API={SystemInfo.graphicsDeviceType}; " +
                $"Size={_width}x{_height}; Samples={_targets.D.antiAliasing}; " +
                $"G0={_targets.Surface.name}/{_targets.Surface.graphicsFormat}; " +
                $"G1={_targets.Normal.name}/{_targets.Normal.graphicsFormat}; " +
                $"D={_targets.D.name}/{_targets.D.depthStencilFormat}; " +
                $"DepthChoice={_targets.DepthChoice}; ReversedZ={SystemInfo.usesReversedZBuffer}; " +
                $"AgentPass={pass}; RequestedCount={_count}; Consumer={ConsumerName}{lights}");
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
                _unsupportedProjection = false;
                _failed = false;
            }
        }
#endif

        public void Dispose()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayMode;
#endif
            Release();
        }

        private sealed class Targets : IDisposable
        {
            internal readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            internal RenderTargetBinding Binding;
            internal RenderTexture Surface;
            internal RenderTexture Normal;
            internal RenderTexture D;
            internal string DepthChoice;
            private GraphicsFormat _depthFormat;

            internal void Create(int width, int height, GraphicsFormat normalFormat)
            {
                Surface = Allocate("CLAX G0", width, height, SurfaceFormat, GraphicsFormat.None);
                string normalName = normalFormat == CompactNormalFormat ? "CLAX G1 Oct8" : "CLAX G1";
                Normal = Allocate(normalName, width, height, normalFormat, GraphicsFormat.None);
                if (TryDepth(GraphicsFormat.D32_SFloat, width, height, out string preferredError))
                    DepthChoice = "Preferred";
                else
                {
                    if (!TryDepth(GraphicsFormat.D24_UNorm_S8_UInt, width, height, out string otherError))
                        throw new InvalidOperationException($"D32: {preferredError}. D24S8: {otherError}.");
                    DepthChoice = $"D24S8 fallback (D32: {preferredError})";
                }

                if (!Valid(width, height, normalFormat))
                    throw new InvalidOperationException("Incomplete stored targets.");

                Binding = new RenderTargetBinding(
                    new[] { new RenderTargetIdentifier(Surface), new RenderTargetIdentifier(Normal) },
                    new[] { RenderBufferLoadAction.DontCare, RenderBufferLoadAction.DontCare },
                    new[] { RenderBufferStoreAction.Store, RenderBufferStoreAction.Store },
                    new RenderTargetIdentifier(D), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                Properties.SetTexture(G0, Surface);
                Properties.SetTexture(G1, Normal);
                Properties.SetTexture(Depth, D, RenderTextureSubElement.Depth);
            }


            private bool TryDepth(GraphicsFormat format, int width, int height, out string reason)
            {
                // Sample can report false for readable depth. Only render or creation failure selects the fallback.
                if (!SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render))
                {
                    reason = "unsupported depth render usage";
                    return false;
                }

                try
                {
                    D = Allocate("CLAX Depth", width, height, GraphicsFormat.None, format);
                    _depthFormat = format;
                    reason = null;
                    return true;
                }
                catch (Exception error)
                {
                    reason = error.Message;
                    return false;
                }
            }


            private static RenderTexture Allocate(string label, int width, int height,
                GraphicsFormat color, GraphicsFormat depth)
            {
                var descriptor = new RenderTextureDescriptor(width, height, color, depth, 1)
                {
                    dimension = TextureDimension.Tex2D,
                    volumeDepth = 1,
                    msaaSamples = 1,
                    shadowSamplingMode = ShadowSamplingMode.None,
                    useMipMap = false,
                    autoGenerateMips = false,
                    enableRandomWrite = false,
                    useDynamicScale = false,
                    memoryless = RenderTextureMemoryless.None
                };
                var target = new RenderTexture(descriptor);
                try
                {
                    target.name = label;
                    target.hideFlags = HideFlags.HideAndDontSave;
                    target.filterMode = FilterMode.Point;
                    target.wrapMode = TextureWrapMode.Clamp;
                    if (!target.Create() || !Matches(target, width, height, color, depth))
                        throw new InvalidOperationException($"{label} requested {color}/{depth}, " +
                            $"got {target.graphicsFormat}/{target.depthStencilFormat}, " +
                            $"{target.width}x{target.height}, samples={target.antiAliasing}.");
                    return target;
                }
                catch
                {
                    DestroyTarget(target);
                    throw;
                }
            }

            internal bool Valid(int width, int height, GraphicsFormat normalFormat) =>
                Matches(Surface, width, height, SurfaceFormat, GraphicsFormat.None) &&
                Matches(Normal, width, height, normalFormat, GraphicsFormat.None) &&
                Matches(D, width, height, GraphicsFormat.None, _depthFormat);

            private static bool Matches(RenderTexture rt, int w, int h,
                GraphicsFormat color, GraphicsFormat depth) =>
                rt && rt.IsCreated() && rt.width == w && rt.height == h &&
                rt.graphicsFormat == color && rt.depthStencilFormat == depth &&
                rt.antiAliasing == 1 && rt.dimension == TextureDimension.Tex2D &&
                rt.volumeDepth == 1 && !rt.useMipMap && !rt.enableRandomWrite &&
                !rt.useDynamicScale && rt.memorylessMode == RenderTextureMemoryless.None &&
                rt.descriptor.shadowSamplingMode == ShadowSamplingMode.None;

            private static void DestroyTarget(RenderTexture rt)
            {
                if (!rt)
                    return;
                if (Application.isPlaying)
                    Object.Destroy(rt);
                else
                    Object.DestroyImmediate(rt);
            }

            public void Dispose()
            {
                Properties.Clear();
                Binding = default;
                DestroyTarget(Surface);
                DestroyTarget(Normal);
                DestroyTarget(D);
                Surface = Normal = D = null;
            }
        }
    }
}