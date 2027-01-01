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
        CompactLit = 8,
        MatchedFragment = 9,
        ComputeLit = 10,
        FieldLit = 11,
        EventLit = 12,
        ParticleLit = 13
    }

    internal sealed partial class StoredGBuffer : IDisposable
    {
        private const string Prefix = "[CLAX][Stored]";
        private const string KernelName = "LightDeferred";
        private const string PresentName = "PresentMatched";
        private const int GroupSize = 8;
        private const GraphicsFormat SurfaceFormat = GraphicsFormat.R8G8B8A8_UNorm;
        private const GraphicsFormat CompactNormalFormat = GraphicsFormat.R8G8_UNorm;

        private static readonly int G0 = Shader.PropertyToID("_ClaxG0");
        private static readonly int G1 = Shader.PropertyToID("_ClaxG1");
        private static readonly int Depth = Shader.PropertyToID("_ClaxDepth");
        private static readonly int LightingOutput = Shader.PropertyToID("_ClaxLightingOutput");
        private static readonly int MatchedLit = Shader.PropertyToID("_ClaxMatchedLit");

        private readonly DeferredFrame _frame = new DeferredFrame();
        private readonly StoredGBufferView _view;
        private readonly GraphicsFormat _normalFormat;
        private readonly GlobalKeyword _octKeyword;
        private readonly Material _debug;
        private readonly ComputeShader _lighting;
        private readonly ArenaLightingField _field;
        private readonly ArenaFieldEvents _events;
        private readonly ArenaParticles _particles;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal readonly ArenaScenario Scenario;
        private int _targetVersion;

        private ArenaScenario.Setup Snapshot(GpuInstanceRenderer owner, long ticket) =>
            new ArenaScenario.Setup(owner, ticket, _targets.D, _field.ActualFormat,
                _particles.Slots, _targetVersion, _field.TextureVersion, _particles.BufferVersion);

        internal void StageScenario(Camera camera, GpuInstanceRenderer owner, long ticket, string blocked)
        {
            Scenario.Stage(camera, Snapshot(owner, ticket), blocked);
        }
#endif
        private Camera _eventCamera;
        private bool _eventReported;
        private readonly int _sourceCount;
        private int _activeCount;

        private Targets _targets;
        private int _consumerPass;
        private int _presentPass;
        private int _kernel;
        private int _width;
        private int _height;
        private int _mask;
        private UnityEngine.SceneManagement.Scene _scene;
        private bool _unsupportedProjection;
        private bool _invalidSampling;
        private bool _failed;
        private bool _reported;

        private bool IsCompute => _view == StoredGBufferView.ComputeLit;
        private bool IsMatched => IsCompute || _view == StoredGBufferView.MatchedFragment;
        internal static bool UsesEvents(StoredGBufferView view) =>
            view == StoredGBufferView.EventLit || view == StoredGBufferView.ParticleLit;
        internal static bool UsesField(StoredGBufferView view) =>
            view == StoredGBufferView.FieldLit || UsesEvents(view);
        private bool IsField => UsesField(_view);
        private bool IsDirectLit => IsField || _view == StoredGBufferView.Lit || _view == StoredGBufferView.CompactLit;
        private bool IsLit => IsDirectLit || IsMatched;
        private int GroupsX => (_width + GroupSize - 1) / GroupSize;
        private int GroupsY => (_height + GroupSize - 1) / GroupSize;

        private string ConsumerName => _view switch
        {
            _ when IsField => "LightFieldStored",
            StoredGBufferView.ComputeLit => KernelName,
            StoredGBufferView.MatchedFragment => "LightMatched",
            _ => IsDirectLit ? "LightStored" : "DisplayStored"
        };

        internal StoredGBuffer(StoredGBufferView view, Material debug, int count,
            ComputeShader lighting, ComputeShader arenaFieldShader, ComputeShader arenaParticlesShader)
        {
            _view = view;
            _normalFormat = view == StoredGBufferView.CompactLit ? CompactNormalFormat : SurfaceFormat;
            _octKeyword = GlobalKeyword.Create("CLAX_G1_OCT8");
            _debug = debug;
            _sourceCount = count;
            _lighting = lighting;
            if (UsesEvents(view))
                _events = new ArenaFieldEvents();
            if (IsField)
                _field = new ArenaLightingField(arenaFieldShader, _events != null);
            if (view == StoredGBufferView.ParticleLit)
                _particles = new ArenaParticles(arenaParticlesShader, debug);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_particles != null)
                Scenario = new ArenaScenario(_events, this);
#endif
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayMode;
#endif
        }

        internal bool TryQueueEvent(Camera camera, FieldCommand command)
        {
            if (_events == null || _eventCamera != camera || _failed || _unsupportedProjection)
                return false;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Scenario != null && !Scenario.AcceptsManual(camera))
                return false;
#endif

            _events.Queue(command);
            return true;
        }

        internal void SuspendEventInput(Camera camera)
        {
            if (_events == null || (_eventCamera && _eventCamera != camera))
                return;

            _events.ClearPending();
            _eventCamera = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!_failed && Scenario != null && !Scenario.OtherCamera(camera))
                Scenario.Fail(_unsupportedProjection ? "Unsupported projection" : "Missing camera cull");
#endif
        }

        internal void ResetEvents(Camera camera, bool refresh)
        {
            if (_events == null || (_eventCamera && _eventCamera != camera))
                return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Scenario?.Interrupt("camera reset", false);
#endif

            _events.Reset();
            _particles?.Reset();
            _eventCamera = null;
            if (refresh)
                _field.InvalidateContents();
        }

        internal bool TryPrepare(Camera camera, GpuInstanceRenderer agents, CullingResults culling)
        {
            _activeCount = _sourceCount;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Scenario != null && agents != null)
                _activeCount = agents.BenchmarkSettings.Count;
#endif
            if (IsLit && !DeferredFrame.SupportsProjection(camera))
            {
                if (!_unsupportedProjection)
                    Debug.LogWarning($"{Prefix} SKIPPED; View={_view}; Non-oblique perspective required. Using forward path.");
                _unsupportedProjection = true;
                _reported = false;
                return false;
            }

            _unsupportedProjection = false;
            if (!TryPrepareTargets(camera, agents))
                return false;

            if (_field != null)
            {
                try
                {
                    _field.Prepare();
                    _field.Bind(_targets.Properties);
                }
                catch (Exception error)
                {
                    return Reject(error.Message);
                }
            }

            _frame.Prepare(camera, culling, _view, _targets.Properties, _targets.Presentation);
            if (_particles != null)
            {
                try
                {
                    _particles.Prepare(_frame, camera, _targets.D);
                }
                catch (Exception error)
                {
                    return Reject($"Arena particle preparation failed. {error.Message}");
                }
            }
            return true;
        }

        private bool TryPrepareTargets(Camera camera, GpuInstanceRenderer agents)
        {
            int width = camera.pixelWidth;
            int height = camera.pixelHeight;
            var scene = camera.gameObject.scene;
            bool invalidSampling = camera.allowDynamicResolution ||
                                   (camera.allowMSAA && QualitySettings.antiAliasing > 1);
            if (_width == width && _height == height && _scene == scene &&
                _mask == camera.cullingMask && _invalidSampling == invalidSampling)
            {
                if (_failed)
                    return false;
                if (_targets != null && _targets.Valid(width, height, _normalFormat, IsMatched))
                    return true;
            }

            _width = width;
            _height = height;
            _scene = scene;
            _mask = camera.cullingMask;
            _invalidSampling = invalidSampling;
            _reported = false;
            _failed = false;
            try
            {
                bool standard = (int)_view >= (int)StoredGBufferView.OverviewGrid &&
                                (int)_view <= (int)StoredGBufferView.Lit;
                if (!standard && _view != StoredGBufferView.CompactLit && !IsMatched && !IsField)
                    return Reject("Invalid stored view.");
                if ((IsMatched || IsField) && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                    return Reject(IsField ? "Arena field requires Vulkan." : "Matched lighting requires Vulkan.");
                if (SystemInfo.supportedRenderTargetCount < 2)
                    return Reject("Two simultaneous color targets required.");
                if (!Supports(SurfaceFormat))
                    return Reject($"G0 requires Render and Sample support for {SurfaceFormat}.");
                if (!Supports(_normalFormat))
                    return Reject($"G1 requires Render and Sample support for {_normalFormat}.");
                if (IsMatched && !SystemInfo.IsFormatSupported(SurfaceFormat, GraphicsFormatUsage.LoadStore))
                    return Reject($"Matched output requires LoadStore support for {SurfaceFormat}.");
                if (width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize ||
                    (_view == StoredGBufferView.OverviewGrid && (width < 2 || height < 2)))
                    return Reject("Unsupported viewport extent.");
                if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                    return Reject("Linear color space required.");
                if (invalidSampling)
                    return Reject("Use a single-sample camera without dynamic resolution.");
                if (!_debug || !_debug.shader || !_debug.shader.isSupported ||
                    _debug.shader.name != "CLAX/GBufferDebug")
                    return Reject("Assign the supported CLAX/GBufferDebug material.");
                if (!ResolvePrograms())
                    return false;
                if (!DeferredFrame.GeometryReady(camera, _activeCount, agents, out string reason))
                    return Reject(reason);

                var next = new Targets();
                try
                {
                    next.Create(width, height, _normalFormat, IsMatched);
                }
                catch
                {
                    next.Dispose();
                    throw;
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                ReleaseComparison();
#endif
                Targets old = _targets;
                _targets = next;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                ++_targetVersion;
#endif
                old?.Dispose();
                return true;
            }
            catch (Exception error)
            {
                return Reject($"{error.GetType().Name}: {error.Message}");
            }
        }

        private bool ResolvePrograms()
        {
            if (IsMatched)
            {
                _presentPass = _debug.FindPass(PresentName);
                if (_presentPass < 0 || !_debug.GetShaderPassEnabled("ClaxMatchedPresent"))
                    return Reject($"{PresentName} pass unavailable.");
            }

            _particles?.ResolvePrograms();

            if (!IsCompute)
            {
                string tag = IsField ? "ClaxFieldLighting" :
                    IsMatched ? "ClaxMatchedLighting" :
                    IsDirectLit ? "ClaxStoredLighting" : "ClaxGBufferDebug";
                _consumerPass = _debug.FindPass(ConsumerName);
                if (_consumerPass < 0 || !_debug.GetShaderPassEnabled(tag))
                    return Reject($"{ConsumerName} pass unavailable.");
                return true;
            }

            if (!SystemInfo.supportsComputeShaders)
                return Reject("Compute shaders unavailable.");
            if (!_lighting)
                return Reject("Assign DeferredLighting.compute.");
            if (!_lighting.HasKernel(KernelName))
                return Reject($"{KernelName} kernel missing.");
            _kernel = _lighting.FindKernel(KernelName);
            if (_kernel < 0 || !_lighting.IsSupported(_kernel))
                return Reject($"{KernelName} kernel unsupported.");
            _lighting.GetKernelThreadGroupSizes(_kernel, out uint x, out uint y, out uint z);
            if (x != GroupSize || y != GroupSize || z != 1)
                return Reject($"{KernelName} requires 8x8x1 threads, got {x}x{y}x{z}.");
            return true;
        }

        private static bool Supports(GraphicsFormat format) =>
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render) &&
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample);

        internal bool Reject(string reason)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Scenario != null && Scenario.Ticket > 0)
            {
                Scenario.Fail(reason);
                return false;
            }
#endif
            if (!_failed)
                Debug.LogWarning($"{Prefix} SKIPPED; View={_view}; Size={_width}x{_height}; " +
                    $"{reason} Using forward path.");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Scenario != null)
                Scenario.Fail(reason);
#endif
            _failed = true;
            Release();
            return false;
        }

        internal void BeginGeometry(CommandBuffer cmd)
        {
            if (_events != null)
            {
                ArenaLightingInputs lighting;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (Scenario != null && Scenario.Owns)
                {
                    var staged = Scenario.Candidate;
                    if (!staged.HasValue || staged.Value.Frame != Time.frameCount)
                        throw new InvalidOperationException("Missing arena scenario sample.");
                
                    lighting = ArenaLightingScore.Evaluate(staged.Value);
                    _frame.ApplyArenaLighting(_targets.Properties, lighting.SunScale, lighting.PointScale);
                }
                else
#endif
                {
                    int frame = Time.frameCount;
                    if (!_events.HasSample(frame))
                        _events.Sample(frame, Time.unscaledTimeAsDouble);

                    lighting = ArenaLightingInputs.Classic(_events.Current, _events.Current);
                }

                _field.SetPulses(lighting.Pools);
                _field.RecordIfNeeded(cmd);
                _particles?.RecordUpdate(cmd, lighting.Sparks);
            }
            else
            {
                _field?.RecordIfNeeded(cmd);
            }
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

            if (IsMatched)
            {
                if (IsCompute)
                    DispatchLighting(cmd);
                else
                    DrawMatchedLighting(cmd);

                cmd.BeginSample("CLAX Matched Present");
                DrawToCamera(cmd, camera, _presentPass, _targets.Presentation);
                cmd.EndSample("CLAX Matched Present");
            }
            else
            {
                string sample = IsField ? "CLAX Field Lighting" :
                    IsDirectLit ? "CLAX Stored Lighting" : "CLAX GBuffer Debug";
                cmd.BeginSample(sample);
                DrawToCamera(cmd, camera, _consumerPass, _targets.Properties);
                cmd.EndSample(sample);
                _particles?.RecordDraw(cmd);
            }

            cmd.SetKeyword(_octKeyword, false);
        }

        private void DrawMatchedLighting(CommandBuffer cmd)
        {
            cmd.BeginSample("CLAX Matched Fragment");
            cmd.SetRenderTarget(_targets.L, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetViewport(new Rect(0, 0, _width, _height));
            cmd.DrawProcedural(Matrix4x4.identity, _debug, _consumerPass,
                MeshTopology.Triangles, 3, 1, _targets.Properties);
            cmd.EndSample("CLAX Matched Fragment");
        }

        private void DispatchLighting(CommandBuffer cmd)
        {
            cmd.BeginSample("CLAX Compute Lighting");
            // Detach both colors and depth before binding them for compute reads.
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _frame.BindCompute(cmd, _lighting);
            cmd.SetComputeTextureParam(_lighting, _kernel, G0, _targets.Surface);
            cmd.SetComputeTextureParam(_lighting, _kernel, G1, _targets.Normal);
            cmd.SetComputeTextureParam(_lighting, _kernel, Depth, _targets.D, 0, RenderTextureSubElement.Depth);
            cmd.SetComputeTextureParam(_lighting, _kernel, LightingOutput, _targets.L, 0);
            cmd.DispatchCompute(_lighting, _kernel, GroupsX, GroupsY, 1);
            cmd.EndSample("CLAX Compute Lighting");
        }

        private void DrawToCamera(CommandBuffer cmd, Camera camera, int pass, MaterialPropertyBlock block)
        {
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.SetViewport(camera.pixelRect);
            cmd.DrawProcedural(Matrix4x4.identity, _debug, pass, MeshTopology.Triangles, 3, 1, block);
        }

        internal void AbortSubmission(Camera camera, string reason = "Submission aborted")
        {
            _field?.AbortSubmission();
            _particles?.AbortSubmission();
            if (!camera || camera.cameraType != CameraType.Game)
                return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Scenario != null && !Scenario.OtherCamera(camera))
                Scenario.Fail(reason);
#endif
            if (!_eventCamera || _eventCamera == camera)
            {
                _events?.ClearPending();
                _eventCamera = null;
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void ReportSubmitted(string pass, Camera camera, long animationTick, string blocked,
            GpuInstanceRenderer owner, long ticket)
#else
        internal void ReportSubmitted(string pass, Camera camera)
#endif
        {
            bool fieldBuilt = _field?.CommitSubmission() ?? false;
            bool particlesUpdated = _particles?.CommitSubmission() ?? false;

            if (!Application.isPlaying)
                return;

            if (_events != null)
            {
                if (!_eventCamera || !_eventCamera.isActiveAndEnabled)
                    _eventCamera = camera;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (Scenario != null && (ticket != 0 || Scenario.Owns || camera.CompareTag("MainCamera")) &&
                    !Scenario.OtherCamera(camera))
                    Scenario.Confirm(camera, Snapshot(owner, ticket), pass, animationTick,
                        _eventCamera == camera ? blocked : "Input camera changed");
#endif
                if (_eventReported)
                    return;
                _eventReported = true;
            }
            else if (_reported && !fieldBuilt && (!IsLit || !_frame.SunChanged))
            {
                return;
            }

            string lights = IsLit ? _frame.DescribeLights(Prefix) : string.Empty;
            string output = _field?.Describe(fieldBuilt) ?? string.Empty;
            if (_particles != null)
                output += _particles.Describe(particlesUpdated);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Scenario != null)
                output += "; Arena scenarios: F8 or top-left safe-area corner";
#endif
            if (IsMatched)
            {
                RenderTexture lit = _targets.L;
                string groups = IsCompute ? $"{GroupsX}x{GroupsY}x1" : "None";
                output = $"; L={lit.name}/{lit.graphicsFormat}; LSize={lit.width}x{lit.height}; " +
                    $"LSamples={lit.antiAliasing}; LSRGB={lit.sRGB}; RandomWrite={lit.enableRandomWrite}; " +
                    $"Present={PresentName}; Groups={groups}";
            }
            _reported = true;
            Debug.Log($"{Prefix} Submitted; Path=Stored; View={_view}; API={SystemInfo.graphicsDeviceType}; " +
                $"Size={_width}x{_height}; Samples={_targets.D.antiAliasing}; " +
                $"G0={_targets.Surface.name}/{_targets.Surface.graphicsFormat}; " +
                $"G1={_targets.Normal.name}/{_targets.Normal.graphicsFormat}; " +
                $"D={_targets.D.name}/{_targets.D.depthStencilFormat}; " +
                $"DepthChoice={_targets.DepthChoice}; ReversedZ={SystemInfo.usesReversedZBuffer}; " +
                $"AgentPass={pass}; SourceCount={_sourceCount}; RequestedCount={_activeCount}; Consumer={ConsumerName}{output}{lights}");
        }

        private void Release(bool disposing = false)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (disposing || !_failed)
                Scenario?.Interrupt(disposing ? "pipeline disposed" : "Play transition", true);
            ReleaseComparison();
#endif
            _events?.Reset();
            _eventCamera = null;
            _particles?.Release();
            _targets?.Dispose();
            _targets = null;
            if (disposing)
                _field?.Dispose();
            else
                _field?.Release();
            _reported = false;
        }

#if UNITY_EDITOR
        private void OnPlayMode(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingEditMode ||
                state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                _failed = false;
                Release();
                _frame.Reset();
                _eventReported = false;
                _unsupportedProjection = false;
            }
        }
#endif

        public void Dispose()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayMode;
#endif
            Release(disposing: true);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Scenario?.DisposeRenderers();
#endif
        }

        private sealed class Targets : IDisposable
        {
            internal readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            internal MaterialPropertyBlock Presentation;
            internal RenderTargetBinding Binding;
            internal RenderTexture Surface;
            internal RenderTexture Normal;
            internal RenderTexture D;
            internal RenderTexture L;
            internal string DepthChoice;
            private GraphicsFormat _depthFormat;

            internal void Create(int width, int height, GraphicsFormat normalFormat, bool matched)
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

                if (matched)
                {
                    L = CreateLightingTarget(width, height);
                    Presentation = new MaterialPropertyBlock();
                    Presentation.SetTexture(MatchedLit, L);
                }

                if (!Valid(width, height, normalFormat, matched))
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

            private static RenderTexture CreateLightingTarget(int width, int height)
            {
                var descriptor = new RenderTextureDescriptor(width, height, SurfaceFormat, GraphicsFormat.None, 1)
                {
                    dimension = TextureDimension.Tex2D,
                    volumeDepth = 1,
                    msaaSamples = 1,
                    sRGB = false,
                    shadowSamplingMode = ShadowSamplingMode.None,
                    useMipMap = false,
                    autoGenerateMips = false,
                    enableRandomWrite = true,
                    useDynamicScale = false,
                    memoryless = RenderTextureMemoryless.None
                };
                var target = new RenderTexture(descriptor);
                try
                {
                    target.name = "CLAX Matched Lit";
                    target.hideFlags = HideFlags.HideAndDontSave;
                    target.filterMode = FilterMode.Point;
                    target.wrapMode = TextureWrapMode.Clamp;
                    if (!target.Create() || !MatchesLighting(target, width, height))
                        throw new InvalidOperationException($"Matched output requires linear {SurfaceFormat} " +
                            $"with random write. Got {target.graphicsFormat}/{target.depthStencilFormat}, " +
                            $"{target.width}x{target.height}, samples={target.antiAliasing}, " +
                            $"sRGB={target.sRGB}, randomWrite={target.enableRandomWrite}.");
                    return target;
                }
                catch
                {
                    DestroyTarget(target);
                    throw;
                }
            }

            private static bool MatchesLighting(RenderTexture rt, int width, int height) =>
                rt && rt.IsCreated() && rt.width == width && rt.height == height &&
                rt.graphicsFormat == SurfaceFormat && rt.depthStencilFormat == GraphicsFormat.None &&
                !rt.sRGB && rt.antiAliasing == 1 && rt.dimension == TextureDimension.Tex2D &&
                rt.volumeDepth == 1 && !rt.useMipMap && rt.mipmapCount == 1 && !rt.autoGenerateMips &&
                rt.enableRandomWrite && !rt.useDynamicScale && rt.memorylessMode == RenderTextureMemoryless.None &&
                rt.filterMode == FilterMode.Point && rt.wrapMode == TextureWrapMode.Clamp;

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


            internal static RenderTexture Allocate(string label, int width, int height,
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

            internal bool Valid(int width, int height, GraphicsFormat normalFormat, bool matched) =>
                Matches(Surface, width, height, SurfaceFormat, GraphicsFormat.None) &&
                Matches(Normal, width, height, normalFormat, GraphicsFormat.None) &&
                Matches(D, width, height, GraphicsFormat.None, _depthFormat) &&
                (matched ? Presentation != null && MatchesLighting(L, width, height) :
                    Presentation == null && L == null);

            internal static bool Matches(RenderTexture rt, int w, int h,
                GraphicsFormat color, GraphicsFormat depth) =>
                rt && rt.IsCreated() && rt.width == w && rt.height == h &&
                rt.graphicsFormat == color && rt.depthStencilFormat == depth &&
                rt.antiAliasing == 1 && rt.dimension == TextureDimension.Tex2D &&
                rt.volumeDepth == 1 && !rt.useMipMap && !rt.enableRandomWrite &&
                !rt.useDynamicScale && rt.memorylessMode == RenderTextureMemoryless.None &&
                rt.descriptor.shadowSamplingMode == ShadowSamplingMode.None;

            internal static void DestroyTarget(RenderTexture rt)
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
                Presentation?.Clear();
                Presentation = null;
                Binding = default;
                DestroyTarget(Surface);
                DestroyTarget(Normal);
                DestroyTarget(D);
                DestroyTarget(L);
                Surface = Normal = D = L = null;
            }
        }
    }
}