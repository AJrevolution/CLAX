using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    public sealed class ClaxRenderPipeline : RenderPipeline
    {
        private static readonly ShaderTagId OpaquePass = new ShaderTagId("ClaxOpaque");

        private readonly CommandBuffer _commands = new CommandBuffer
        {
            name = "CLAX Camera Opaque"
        };

        private bool _hasReportedGameRender;

        private static readonly ShaderTagId StoredPass = new ShaderTagId("ClaxGBuffer");
        private readonly StoredGBuffer _stored;
        private readonly ClaxRenderPipelineAsset _eventSource;
        private readonly NativeDeferredLighting _nativeLighting;
        private readonly bool _diagnosticRequested;
        private bool _reportedCullingFailure;
        private readonly NativeSubpassProof _nativeSubpassProof;

        private readonly GpuInstanceRenderer _gpuInstances;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly int RiseLeftId = Shader.PropertyToID("_ClaxRiseLeft");
        private static readonly int RiseRightId = Shader.PropertyToID("_ClaxRiseRight");
        internal static long LastGeneration { get; private set; }
        internal long Generation { get; } = ++LastGeneration;
        internal ClaxRenderPipelineAsset Source { get; private set; }
        private string _renderFailure;
        internal string BenchmarkFailure => _renderFailure ?? _gpuInstances?.BenchmarkFailure;

        internal void BindSource(ClaxRenderPipelineAsset asset)
        {
            Source = asset;
            if (asset.Snapshot.Ranks)
                _gpuInstances.EnableRanks();
        }
#endif

        public ClaxRenderPipeline(bool enableNativeSubpassProof, Material nativeSubpassMaterial,
            bool enableGpuInstances, Mesh instanceMesh, Material instanceMaterial, int instanceCount,
            bool useIndirectInstances, bool enableInstanceMotion, ComputeShader instanceMotionShader,
            bool enableInstanceCulling, ComputeShader instanceCullingShader,
            bool enableRigidAnimation, RigidAnimationClip rigidAnimationClip, int animationTickOverride,
            RigidAnimationClip pulseClip, ComputeShader animationShader, bool enableScriptedPulses,
            StoredGBufferView storedView, Material debugMaterial, ComputeShader deferredLightingShader,
            ComputeShader arenaFieldShader, ComputeShader arenaParticlesShader)
        {
            bool deferred = storedView != StoredGBufferView.Off;
            _diagnosticRequested = deferred || enableNativeSubpassProof;
            if (deferred && enableNativeSubpassProof)
                Debug.LogWarning("[CLAX][SRP] SKIPPED; Disable the proof or set Stored View to Off. Using forward path.");
            else if (enableNativeSubpassProof)
                _nativeSubpassProof = new NativeSubpassProof(nativeSubpassMaterial);
            else if (storedView == StoredGBufferView.NativeLit)
                _nativeLighting = new NativeDeferredLighting(debugMaterial, instanceCount);
            else if (deferred)
            {
                if (StoredGBuffer.UsesEvents(storedView))
                    _eventSource = GraphicsSettings.currentRenderPipeline as ClaxRenderPipelineAsset;

                _stored = new StoredGBuffer(storedView, debugMaterial, instanceCount, deferredLightingShader,
                    StoredGBuffer.UsesField(storedView) ? arenaFieldShader : null, arenaParticlesShader);
            }

            if (enableGpuInstances && instanceCount != 0)
                _gpuInstances = new GpuInstanceRenderer(
                    instanceMesh, instanceMaterial, instanceCount, useIndirectInstances,
                    enableInstanceMotion, instanceMotionShader,
                    enableInstanceCulling, instanceCullingShader,
                    enableRigidAnimation, rigidAnimationClip, animationTickOverride,
                    pulseClip, animationShader, enableScriptedPulses);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_stored?.Scenario != null)
            {
                _gpuInstances?.RequestDuel();
                _stored.Scenario.Bind(_gpuInstances);
            }
#endif
        }

        protected override void Render(ScriptableRenderContext context, List<Camera> cameras)
        {
            BeginContextRendering(context, cameras);
            try
            {
                foreach (Camera camera in cameras)
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (camera && camera.cameraType == CameraType.Game &&
                        _stored?.Scenario != null && !_stored.Scenario.ClaimCamera(camera))
                        continue;
#endif
                    if (SupportsCamera(camera))
                        RenderCamera(context, camera);
                    else if (camera && camera.cameraType == CameraType.Game)
                        _stored?.SuspendEventInput(camera);
                }
            }
            finally
            {
                EndContextRendering(context, cameras);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private string ScenarioBlock(Camera camera)
        {
            if (!Application.isPlaying || !Application.isFocused)
                return "Waiting for focus";
            if (disposed || !ReferenceEquals(RenderPipelineManager.currentPipeline, this) ||
                !RenderPipelineManager.pipelineSwitchCompleted)
                return "Pipeline unavailable";
            if (!Source || !Source.ScenarioRequested || !ReferenceEquals(Source, _eventSource) ||
                !ReferenceEquals(GraphicsSettings.currentRenderPipeline, Source))
                return "Pipeline asset changed";
            if (!camera || !camera.isActiveAndEnabled || camera.cameraType != CameraType.Game ||
                !camera.CompareTag("MainCamera") || !SupportsCamera(camera))
                return "Main camera unavailable";
            if (camera.allowDynamicResolution || (camera.allowMSAA && QualitySettings.antiAliasing > 1) ||
                !DeferredFrame.SupportsProjection(camera))
                return "Unsupported camera settings";
            if (_gpuInstances == null || !_gpuInstances.BenchmarkIndirect ||
                !_gpuInstances.BenchmarkSettings.Matches(Source.Snapshot))
                return "Agent settings unavailable";
            return _stored?.Scenario != null && _stored.Scenario.DuelActive
                ? _gpuInstances.DuelBlock : null;
        }

        internal bool ScenarioControl(Camera camera, DiagnosticCameraPresets presets,
            ArenaScenario.Request request, ArenaScenario.Selection selection,
            string reason, out ArenaScenario.Status status)
        {
            status = default;
        
            if (disposed || _stored?.Scenario == null || !presets || !camera ||
                !ReferenceEquals(RenderPipelineManager.currentPipeline, this) ||
                presets.gameObject != camera.gameObject || _stored.Scenario.OtherCamera(camera))
                return false;
        
            string duelBlock = null;
        
            if (selection.Movement == ArenaScenario.Formation.Duel &&
                !_stored.Scenario.DuelActive)
                duelBlock = _gpuInstances == null
                    ? "Duel requires GPU instances"
                    : _gpuInstances.DuelBlock;
        
            status = _stored.Scenario.Control(camera, presets, request, selection,
                ScenarioBlock(camera), duelBlock, reason);
        
            return true;
        }
#endif

        internal bool TryQueueFieldEvent(Camera camera, FieldCommand command)
        {
            if (!Application.isPlaying || !Application.isFocused || disposed ||
                !_eventSource || !_eventSource.EventLitRequested ||
                !ReferenceEquals(RenderPipelineManager.currentPipeline, this) ||
                !RenderPipelineManager.pipelineSwitchCompleted ||
                !ReferenceEquals(GraphicsSettings.currentRenderPipeline, _eventSource) ||
                !camera || !camera.isActiveAndEnabled || camera.cameraType != CameraType.Game ||
                camera.allowDynamicResolution || (camera.allowMSAA && QualitySettings.antiAliasing > 1) ||
                !SupportsCamera(camera) || !DeferredFrame.SupportsProjection(camera))
                return false;

            return _stored != null && _stored.TryQueueEvent(camera, command);
        }

        internal void ResetFieldEvents(Camera camera, bool refresh)
        {
            if (!disposed && ReferenceEquals(RenderPipelineManager.currentPipeline, this))
                _stored?.ResetEvents(camera, refresh);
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

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void DiscardScenario(Camera camera, string reason)
        {
            _commands.Clear();
            _stored.AbortSubmission(camera, reason);
        }
#endif

        private void RenderCamera(ScriptableRenderContext context, Camera camera)
        {
            bool executingInstances = false;
            GpuInstanceRenderer agents = _gpuInstances;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            long ticket = 0;
#endif
            BeginCameraRendering(context, camera);
            try
            {
                if (camera.cameraType == CameraType.Game && _nativeSubpassProof != null &&
                    _nativeSubpassProof.TryRecord(context, camera, _commands))
                {
                    context.ExecuteCommandBuffer(_commands);
                    _commands.Clear();
                    context.Submit();
                    _nativeSubpassProof.ReportSubmitted();
                    return;
                }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                ArenaScenario scenario = Application.isPlaying && camera.cameraType == CameraType.Game
                    ? _stored?.Scenario : null;
                ticket = scenario?.Ticket ?? 0;
                var comparison = scenario?.ActiveComparison;
                if (ticket != 0)
                {
                    agents = scenario.ActiveOwner;
                    string fault = scenario.FrameFault(camera, ticket, agents, ScenarioBlock(camera));
                    if (fault != null)
                    {
                        DiscardScenario(camera, fault);
                        return;
                    }
                }
#endif
                bool hasCullingParameters = camera.TryGetCullingParameters(out var cullingParameters);
                CullingResults cullingResults = default;
                if (hasCullingParameters)
                    cullingResults = context.Cull(ref cullingParameters);

                bool game = camera.cameraType == CameraType.Game;
                if (game && (_stored != null || _nativeLighting != null) &&
                    !hasCullingParameters && !_reportedCullingFailure)
                {
                    _reportedCullingFailure = true;
                    string tag = _nativeLighting != null ? "[CLAX][NativeLit]" : "[CLAX][Stored]";
                    Debug.LogWarning($"{tag} SKIPPED; No culling parameters. Clearing the camera only.");
                }

                bool eligible = game && hasCullingParameters;
                bool native, stored;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (comparison != null)
                {
                    native = false;
                    stored = eligible && comparison.Prepare(camera, cullingResults);
                }
                else
#endif
                {
                    native = eligible && _nativeLighting != null &&
                        _nativeLighting.TryPrepare(camera, _gpuInstances, cullingResults);
                    stored = eligible && _stored != null &&
                        _stored.TryPrepare(camera, agents, cullingResults);
                }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                ArenaScenario.Sample? candidate = null;
                if (stored && scenario != null && (scenario.Owns || camera.CompareTag("MainCamera")))
                {
                    if (comparison != null)
                        scenario.Stage(camera, new ArenaScenario.Setup(comparison, agents, ticket),
                            ScenarioBlock(camera));
                    else
                        _stored.StageScenario(camera, agents, ticket, ScenarioBlock(camera));
                    candidate = scenario.Candidate;
                }
                if (ticket != 0 && (!stored || !scenario.Staged(ticket)))
                {
                    DiscardScenario(camera, "Missing stored scenario frame");
                    return;
                }
#endif
                context.SetupCameraProperties(camera);
                GpuInstanceRenderer.Submission submission = default;
                bool prepare = eligible && agents != null;
                executingInstances = (native || stored) && prepare;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (ticket != 0)
                    executingInstances = false;
#endif
                bool recordedInstances = prepare && agents.TryPrepareFrame(camera, _commands,
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    candidate,
#endif
                    out submission);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (ticket != 0 && (!recordedInstances || submission.duelError != null))
                {
                    DiscardScenario(camera, submission.duelError ?? agents.BenchmarkFailure ??
                        "Scenario agent preparation failed");
                    return;
                }
#endif
                if (prepare && !recordedInstances)
                {
                    const string reason = "Agent preparation failed. Check the instance diagnostic.";
                    if (native)
                        native = _nativeLighting.Reject(reason);
                    if (stored)
                        stored = _stored.Reject(reason);
                }

                if (game && !stored)
                    _stored?.SuspendEventInput(camera);

                bool deferred = native || stored;
                RendererList opaqueList = default;
                if (hasCullingParameters)
                {
                    var sortingSettings = new SortingSettings(camera)
                    {
                        criteria = SortingCriteria.CommonOpaque
                    };
                    var drawingSettings = new DrawingSettings(deferred ? StoredPass : OpaquePass, sortingSettings)
                    {
                        enableDynamicBatching = false,
                        enableInstancing = false
                    };
                    var filteringSettings = new FilteringSettings(
                        RenderQueueRange.opaque, camera.cullingMask);
                    var listParameters = new RendererListParams(
                        cullingResults, drawingSettings, filteringSettings);
                    opaqueList = context.CreateRendererList(ref listParameters);
                }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (comparison != null)
                {
                    comparison.Record(_commands, camera, opaqueList, agents, ref submission, candidate.Value);
                }
                else
#endif
                {
                    if (native)
                        _nativeLighting.BeginGeometry(_commands);
                    else if (stored)
                        _stored.BeginGeometry(_commands);
                    else
                    {
                        _commands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                        _commands.SetViewport(camera.pixelRect);
                        Color clearColor = camera.backgroundColor;
                        if (QualitySettings.activeColorSpace == ColorSpace.Linear)
                            clearColor = clearColor.linear;
                        clearColor.a = 1f;
                        _commands.ClearRenderTarget(true, true, clearColor);
                    }

                    if (hasCullingParameters)
                    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        bool bindCrowd = _stored?.Scenario != null;
                        if (bindCrowd)
                        {
                            DuelScore.Crowd(stored ? candidate : null, out Vector4 left, out Vector4 right);
                            _commands.SetGlobalVector(RiseLeftId, left);
                            _commands.SetGlobalVector(RiseRightId, right);
                        }
#endif
                        _commands.DrawRendererList(opaqueList);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        if (bindCrowd)
                        {
                            _commands.SetGlobalVector(RiseLeftId, Vector4.zero);
                            _commands.SetGlobalVector(RiseRightId, Vector4.zero);
                        }
#endif
                        if (recordedInstances)
                            agents.RecordDraw(_commands, deferred, ref submission);

                        if (native)
                            _nativeLighting.LightAndPresent(_commands, camera);
                        else if (stored)
                            _stored.Present(_commands, camera);
                    }
                }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (ticket != 0 && (!scenario.Staged(ticket) || !ReferenceEquals(agents, scenario.ActiveOwner) ||
                    (comparison != null && (!comparison.Recorded(ticket) ||
                        scenario.FrameFault(camera, ticket, agents, ScenarioBlock(camera)) != null))))
                {
                    DiscardScenario(camera, "Scenario changed during recording");
                    return;
                }
#endif
                executingInstances = recordedInstances;
                context.ExecuteCommandBuffer(_commands);
                _commands.Clear();
                context.Submit();
                executingInstances = false;

                if (recordedInstances)
                {
                    agents.ReportSubmitted(submission);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (!_diagnosticRequested)
                        BenchmarkProbe.Active?.SubmittedDraw(this, camera, agents,
                            submission.animation.tick);
#endif
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (comparison != null)
                    comparison.Commit(camera, agents, ticket, submission.passName,
                        submission.animation.tick, ScenarioBlock(camera));
                else
#endif
                if (native)
                    _nativeLighting.ReportSubmitted(recordedInstances ? submission.passName : "None");
                else if (stored)
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    bool hasTick = recordedInstances && agents.BenchmarkSettings.Rigid;
                    _stored.ReportSubmitted(recordedInstances ? submission.passName : "None", camera,
                        hasTick ? submission.animation.tick : -1L,
                        scenario != null ? ScenarioBlock(camera) : null, agents, ticket);
#else
                    _stored.ReportSubmitted(recordedInstances ? submission.passName : "None", camera);
#endif
                }
                else if (!_hasReportedGameRender && hasCullingParameters &&
                    camera.cameraType == CameraType.Game && Application.isPlaying)
                {
                    _hasReportedGameRender = true;
                    Debug.Log("[CLAX][SRP] ClaxRenderPipeline active; first Game camera clear and opaque renderer list submitted.");
                }
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            catch (System.Exception error)
#else
            catch
#endif
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (ticket != 0)
                    _stored.Scenario.Fail(error.Message);
                else if (camera.cameraType == CameraType.Game)
                    _renderFailure ??= agents?.BenchmarkFailure ?? error.Message;
#endif
                _stored?.AbortSubmission(camera);
                if (executingInstances)
                    agents.InvalidateSubmission();
                _commands.Clear();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (ticket != 0 && !executingInstances)
                {
                    Debug.LogException(error);
                    return;
                }
#endif
                throw;
            }
            finally
            {
                EndCameraRendering(context, camera);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal bool CoversStaticRanks(Camera camera, BenchmarkSettings settings) =>
            _gpuInstances != null && _gpuInstances.BenchmarkSettings.Matches(settings) &&
            _gpuInstances.CoversWide(camera, false);
#endif

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _commands.Release();
                _stored?.Dispose();
                _nativeLighting?.Dispose();
                _nativeSubpassProof?.Dispose();
                _gpuInstances?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}