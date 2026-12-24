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
        SurfaceClass = 5
    }

    internal sealed class StoredGBuffer : IDisposable
    {
        private const string Prefix = "[CLAX][Stored]";
        private const GraphicsFormat ColorFormat = GraphicsFormat.R8G8B8A8_UNorm;
        private static readonly int VP = Shader.PropertyToID("_ClaxStoredVP");
        private static readonly int G0 = Shader.PropertyToID("_ClaxG0");
        private static readonly int G1 = Shader.PropertyToID("_ClaxG1");
        private static readonly int Depth = Shader.PropertyToID("_ClaxDepth");
        private static readonly int Display = Shader.PropertyToID("_ClaxDisplay");
        private static readonly int DepthRows = Shader.PropertyToID("_ClaxDepthRows");
        private static readonly int ClipToView = Shader.PropertyToID("_ClaxClipToView");

        private readonly StoredGBufferView _view;
        private readonly Material _debug;
        private readonly int _count;
        private Targets _targets;
        private int _debugPass;
        private int _width;
        private int _height;
        private UnityEngine.SceneManagement.Scene _scene;
        private bool _failed;
        private bool _reported;

        internal StoredGBuffer(StoredGBufferView view, Material debug, int count)
        {
            _view = view;
            _debug = debug;
            _count = count;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayMode;
#endif
        }

        internal bool TryPrepare(Camera camera, GpuInstanceRenderer agents)
        {
            int width = camera.pixelWidth;
            int height = camera.pixelHeight;
            var scene = camera.gameObject.scene;
            if (_width == width && _height == height && _scene == scene)
            {
                if (_failed)
                    return false;
                if (_targets != null && _targets.Valid(width, height))
                    return true;
            }

            _width = width;
            _height = height;
            _scene = scene;
            _reported = false;
            _failed = false;
            try
            {
                if ((int)_view < 1 || (int)_view > 5)
                    return Reject("Invalid stored view.");
                if (SystemInfo.supportedRenderTargetCount < 2 || !Supports(ColorFormat))
                    return Reject("Two renderable, sampleable RGBA8 UNorm targets required.");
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
                _debugPass = _debug.FindPass("DisplayStored");
                if (_debugPass < 0 || !_debug.GetShaderPassEnabled("ClaxGBufferDebug"))
                    return Reject("DisplayStored pass unavailable.");
                if (!DeckReady(camera))
                    return Reject("Check Arena Deck, baked normals and the ClaxGBuffer pass.");
                if (_count != 0)
                {
                    if (agents == null)
                        return Reject("Enable GPU instances or set count to zero.");
                    if (!agents.TryResolveStoredPass(out string error))
                        return Reject(error);
                }

                var next = new Targets();
                try
                {
                    next.Create(width, height);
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

        private static bool DeckReady(Camera camera)
        {
            foreach (GameObject root in camera.gameObject.scene.GetRootGameObjects())
            {
                if (root.name != "Arena Deck")
                    continue;
                if (!root.activeInHierarchy || (camera.cullingMask & (1 << root.layer)) == 0 ||
                    !root.TryGetComponent<MeshRenderer>(out var renderer) || !renderer.enabled ||
                    renderer.forceRenderingOff || !root.TryGetComponent<MeshFilter>(out var filter))
                    return false;

                Mesh mesh = filter.sharedMesh;
                Material mat = renderer.sharedMaterial;
                return mesh && mesh.subMeshCount == 1 && mesh.HasVertexAttribute(VertexAttribute.Normal)
                    && mesh.HasVertexAttribute(VertexAttribute.Color) && mat && mat.shader
                    && mat.shader.isSupported && mat.shader.name == "CLAX/Arena"
                    && mat.renderQueue <= RenderQueueRange.opaque.upperBound
                    && mat.FindPass("ArenaGBuffer") >= 0 && mat.GetShaderPassEnabled("ClaxGBuffer");
            }
            return false;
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

        internal void BeginGeometry(CommandBuffer cmd, Camera camera)
        {
            Matrix4x4 logical = camera.projectionMatrix;
            Matrix4x4 gpu = GL.GetGPUProjectionMatrix(logical, true);
            bool rowZeroTop = SystemInfo.graphicsUVStartsAtTop == (gpu.m11 * logical.m11 > 0f);
            MaterialPropertyBlock block = _targets.Properties;
            block.SetVector(Display, new Vector4(_width, _height, (int)_view, rowZeroTop ? 1f : 0f));
            block.SetVector(DepthRows, new Vector4(gpu.m22, gpu.m23, gpu.m32, gpu.m33));
            block.SetMatrix(ClipToView, logical.inverse);

            cmd.BeginSample("CLAX Stored Geometry");
            cmd.SetRenderTarget(_targets.Binding);
            cmd.SetViewport(new Rect(0, 0, _width, _height));
            // Unity converts the logical far clear for reversed depth.
            cmd.ClearRenderTarget(true, true, Color.clear, 1f);
            cmd.SetGlobalMatrix(VP, gpu * camera.worldToCameraMatrix);
        }

        internal void Present(CommandBuffer cmd, Camera camera)
        {
            cmd.SetGlobalMatrix(VP, Matrix4x4.identity);
            cmd.EndSample("CLAX Stored Geometry");
            cmd.BeginSample("CLAX GBuffer Debug");
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.SetViewport(camera.pixelRect);
            cmd.DrawProcedural(Matrix4x4.identity, _debug, _debugPass,
                MeshTopology.Triangles, 3, 1, _targets.Properties);
            cmd.EndSample("CLAX GBuffer Debug");
        }

        internal void ReportSubmitted(string pass)
        {
            if (_reported || !Application.isPlaying)
                return;

            _reported = true;
            Debug.Log($"{Prefix} Submitted; Path=Stored; View={_view}; API={SystemInfo.graphicsDeviceType}; " +
                $"Size={_width}x{_height}; Samples={_targets.D.antiAliasing}; " +
                $"G0={_targets.Surface.name}/{_targets.Surface.graphicsFormat}; " +
                $"G1={_targets.Normal.name}/{_targets.Normal.graphicsFormat}; " +
                $"D={_targets.D.name}/{_targets.D.depthStencilFormat}; " +
                $"DepthChoice={_targets.DepthChoice}; ReversedZ={SystemInfo.usesReversedZBuffer}; " +
                $"AgentPass={pass}; RequestedCount={_count}");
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

            internal void Create(int width, int height)
            {
                Surface = Allocate("CLAX G0", width, height, ColorFormat, GraphicsFormat.None);
                Normal = Allocate("CLAX G1", width, height, ColorFormat, GraphicsFormat.None);
                if (TryDepth(GraphicsFormat.D32_SFloat, width, height, out string preferredError))
                    DepthChoice = "Preferred";
                else
                {
                    if (!TryDepth(GraphicsFormat.D24_UNorm_S8_UInt, width, height, out string otherError))
                        throw new InvalidOperationException($"D32: {preferredError}. D24S8: {otherError}.");
                    DepthChoice = $"D24S8 fallback (D32: {preferredError})";
                }

                if (!Valid(width, height))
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

            internal bool Valid(int width, int height) =>
                Matches(Surface, width, height, ColorFormat, GraphicsFormat.None) &&
                Matches(Normal, width, height, ColorFormat, GraphicsFormat.None) &&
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