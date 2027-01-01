#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed partial class StoredGBuffer
    {
        private const GraphicsFormat OutputFormat = GraphicsFormat.R8G8B8A8_SRGB;
        private static readonly int NativeLitId = Shader.PropertyToID("_ClaxNativeLit");
        private RenderTexture _comparisonOutput, _compactNormal;
        private ComparisonPass _preparedPass;
        private long _comparisonGeneration;

        private static bool Exact(RenderTexture texture, int w, int h, GraphicsFormat format) =>
            Targets.Matches(texture, w, h, format, GraphicsFormat.None) &&
            texture.sRGB == (format == OutputFormat) && texture.mipmapCount == 1 &&
            !texture.autoGenerateMips && texture.filterMode == FilterMode.Point &&
            texture.wrapModeU == TextureWrapMode.Clamp && texture.wrapModeV == TextureWrapMode.Clamp;

        private void ReleaseComparison()
        {
            _preparedPass?.Dispose();
            _preparedPass = null;
            Targets.DestroyTarget(_comparisonOutput);
            Targets.DestroyTarget(_compactNormal);
            _comparisonOutput = _compactNormal = null;
            ++_comparisonGeneration;
        }

        private static string Consumer(bool native) => native ? "CompareNative" : "CompareStored";

        private bool PassesValid(bool native, int light, int present) =>
            _debug && _debug.shader && _debug.shader.isSupported &&
            light >= 0 && present >= 0 && light != present &&
            _debug.FindPass(Consumer(native)) == light &&
            _debug.FindPass("PresentNative") == present &&
            _debug.GetShaderPassEnabled(native ? "ClaxCompareNative" : "ClaxCompareStored") &&
            _debug.GetShaderPassEnabled("ClaxNativePresent");

        internal string ComparisonBlock(ComparisonRoute route)
        {
            if (route == ComparisonRoute.None || (uint)route > (uint)ComparisonRoute.NC)
                return "Choose a comparison route";
            bool native = ArenaComparison.Native(route);
            bool compact = ArenaComparison.Compact(route);
            if (native && !ArenaComparison.NativeEnabled)
                return "Native disabled";
            if (route == ComparisonRoute.NC && !ArenaComparison.NativeCompactEnabled)
                return "Native RG8 disabled";
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan ||
                QualitySettings.activeColorSpace != ColorSpace.Linear)
                return "Requires Linear Vulkan";
            if (SystemInfo.supportedRenderTargetCount < 2 || !Supports(SurfaceFormat) || !Supports(OutputFormat))
                return "Requires two MRTs and sampled RGBA8 linear and sRGB";
            if (_targets == null || !_targets.D || !_targets.D.IsCreated())
                return "Awaiting baseline depth";
            var depth = _targets.D.depthStencilFormat;
            if ((depth != GraphicsFormat.D32_SFloat && depth != GraphicsFormat.D24_UNorm_S8_UInt) ||
                !SystemInfo.IsFormatSupported(depth, GraphicsFormatUsage.Render))
                return "Matched depth unavailable";
            if (compact && !SystemInfo.IsFormatSupported(CompactNormalFormat, GraphicsFormatUsage.Render))
                return "RG8 rendering unavailable";
            if (compact && !native && !Supports(CompactNormalFormat))
                return "RG8 sampling unavailable";
            if (!_debug || !_debug.shader || !_debug.shader.isSupported || _debug.shader.name != "CLAX/GBufferDebug" ||
                !PassesValid(native, _debug.FindPass(Consumer(native)), _debug.FindPass("PresentNative")))
                return native ? "Native lighting or presentation unavailable" :
                    "Stored lighting or presentation unavailable";
            return null;
        }

        private void EnsureColour(ref RenderTexture texture, string label, GraphicsFormat format)
        {
            if (Exact(texture, _width, _height, format))
                return;
            Targets.DestroyTarget(texture);
            texture = null;
            ++_comparisonGeneration;
            texture = Targets.Allocate(label, _width, _height, format, GraphicsFormat.None);
            if (!Exact(texture, _width, _height, format))
            {
                Targets.DestroyTarget(texture);
                texture = null;
                throw new InvalidOperationException(label + " format or sampling mismatch");
            }
        }

        internal ComparisonPass OpenComparison(Camera camera, ArenaScenario.Plan plan,
            GpuInstanceRenderer agents, ArenaScenario.Setup baseline)
        {
            string reason = ComparisonBlock(plan.Route);
            if (reason != null)
                throw new InvalidOperationException(reason);
            if (_view != StoredGBufferView.ParticleLit || _failed || _targets == null ||
                !_targets.Valid(_width, _height, SurfaceFormat, false) || !_field.ComparisonReady ||
                camera.pixelWidth != _width || camera.pixelHeight != _height || _eventCamera != camera ||
                !baseline.Matches(Snapshot(baseline.Owner, 0)) ||
                plan.Count != 2048 || agents.BenchmarkSettings.Count != plan.Count)
                throw new InvalidOperationException("Comparison baseline changed");
            if (!DeferredFrame.GeometryReady(camera, plan.Count, agents, out reason))
                throw new InvalidOperationException(reason);
            var depth = _targets.D.depthStencilFormat;

            _preparedPass?.Dispose();
            _preparedPass = null;
            EnsureColour(ref _comparisonOutput, "CLAX Comparison Lit", OutputFormat);
            if (plan.Route == ComparisonRoute.SC)
                EnsureColour(ref _compactNormal, "CLAX Comparison RG", CompactNormalFormat);

            var pass = new ComparisonPass(this, plan, depth);
            _preparedPass = pass;
            try
            {
                reason = pass.Fault(camera, plan);
                if (reason != null)
                    throw new InvalidOperationException(reason);
                return pass;
            }
            catch
            {
                pass.Dispose();
                _preparedPass = null;
                throw;
            }
        }

        internal sealed class ComparisonPass : IDisposable
        {
            private readonly StoredGBuffer _owner;
            private readonly Targets _baseline;
            private readonly Shader _shader;
            private readonly RenderTexture _output, _normal, _surface, _depth;
            private readonly MaterialPropertyBlock _lighting = new MaterialPropertyBlock();
            private readonly MaterialPropertyBlock _presentation = new MaterialPropertyBlock();
            private readonly RenderTargetBinding _binding;
            private NativeArray<AttachmentDescriptor> _attachments;
            private NativeArray<SubPassDescriptor> _subpasses;
            private readonly bool _native, _compact;
            private readonly int _consumer, _present;
            private readonly long _generation, _ticket;
            private readonly GraphicsFormat _normalFormat;
            private readonly string _marker;
            private readonly string _receipt;
            private int _recorded = -1;
            internal readonly ComparisonRoute Executed;
            internal readonly GraphicsFormat DepthFormat, FieldFormat;
            internal readonly int Width, Height, TargetVersion, FieldVersion;

            internal ComparisonPass(StoredGBuffer owner, ArenaScenario.Plan plan, GraphicsFormat depth)
            {
                _owner = owner;
                _shader = owner._debug.shader;
                _ticket = plan.Number;
                _generation = owner._comparisonGeneration;
                _baseline = owner._targets;
                _surface = _baseline.Surface;
                _depth = _baseline.D;
                _output = owner._comparisonOutput;
                Width = owner._width;
                Height = owner._height;
                TargetVersion = owner._targetVersion;
                FieldVersion = owner._field.TextureVersion;
                FieldFormat = owner._field.ActualFormat;
                DepthFormat = depth;
                _native = ArenaComparison.Native(plan.Route);
                _normalFormat = ArenaComparison.Compact(plan.Route) ? CompactNormalFormat : SurfaceFormat;
                _consumer = owner._debug.FindPass(Consumer(_native));
                _present = owner._debug.FindPass("PresentNative");
                _presentation.SetTexture(NativeLitId, _output);
                if (!_native)
                {
                    _normal = plan.Route == ComparisonRoute.SC ? owner._compactNormal : _baseline.Normal;
                    _binding = plan.Route == ComparisonRoute.SC ? new RenderTargetBinding(
                        new[] { new RenderTargetIdentifier(_baseline.Surface), new RenderTargetIdentifier(_normal) },
                        new[] { RenderBufferLoadAction.DontCare, RenderBufferLoadAction.DontCare },
                        new[] { RenderBufferStoreAction.Store, RenderBufferStoreAction.Store },
                        new RenderTargetIdentifier(_baseline.D), RenderBufferLoadAction.DontCare,
                        RenderBufferStoreAction.Store) : _baseline.Binding;
                    _lighting.SetTexture(G0, _surface);
                    _lighting.SetTexture(G1, _normal);
                    _lighting.SetTexture(Depth, _depth, RenderTextureSubElement.Depth);
                }

                try
                {
                    if (_native)
                        ConfigureNative(depth);
                    var actual = _native ? _attachments[1].graphicsFormat : _normal.graphicsFormat;
                    _compact = actual == CompactNormalFormat;
                    Executed = _native ? (_compact ? ComparisonRoute.NC : ComparisonRoute.NF) :
                        (_compact ? ComparisonRoute.SC : ComparisonRoute.SF);
                    _marker = _native ? (_compact ? "CLAX 6B NC" : "CLAX 6B NF") :
                        (_compact ? "CLAX 6B SC" : "CLAX 6B SF");
                    _receipt = BuildReceipt();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private void ConfigureNative(GraphicsFormat depth)
            {
                _attachments = new NativeArray<AttachmentDescriptor>(4, Allocator.Persistent);
                _attachments[0] = Cleared(SurfaceFormat);
                _attachments[1] = Cleared(_normalFormat);
                _attachments[2] = Cleared(depth);
                var lit = new AttachmentDescriptor(OutputFormat);
                lit.ConfigureTarget(new RenderTargetIdentifier(_output), false, true);
                if (lit.loadAction != RenderBufferLoadAction.DontCare ||
                    lit.storeAction != RenderBufferStoreAction.Store || lit.graphicsFormat != OutputFormat)
                    throw new InvalidOperationException("Unexpected native output descriptor.");
                _attachments[3] = lit;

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

                _subpasses = new NativeArray<SubPassDescriptor>(2, Allocator.Persistent);
                _subpasses[0] = geometry;
                _subpasses[1] = lighting;

                if (geometry.colorOutputs[0] != 0 || geometry.colorOutputs[1] != 1 ||
                    geometry.flags != SubPassFlags.None || lighting.inputs[0] != 0 ||
                    lighting.inputs[1] != 1 || lighting.inputs[2] != 2 || lighting.colorOutputs[0] != 3 ||
                    lighting.flags != (depth == GraphicsFormat.D32_SFloat ?
                        SubPassFlags.ReadOnlyDepth : SubPassFlags.ReadOnlyDepthStencil))
                    throw new InvalidOperationException("Invalid native attachment order or flags");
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

            internal string Fault(Camera camera, ArenaScenario.Plan plan)
            {
                if (plan.Number != _ticket || plan.Route != Executed || _owner._preparedPass != this ||
                    _generation != _owner._comparisonGeneration || _baseline != _owner._targets ||
                    TargetVersion != _owner._targetVersion || _output != _owner._comparisonOutput ||
                    camera.pixelWidth != Width || camera.pixelHeight != Height || _owner._eventCamera != camera ||
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan ||
                    QualitySettings.activeColorSpace != ColorSpace.Linear)
                    return "Comparison identity changed";

                if (!_baseline.Valid(Width, Height, SurfaceFormat, false) ||
                    _surface != _baseline.Surface || _depth != _baseline.D || _depth.depthStencilFormat != DepthFormat ||
                    !Exact(_surface, Width, Height, SurfaceFormat) ||
                    !Exact(_output, Width, Height, OutputFormat) ||
                    !_owner._field.ComparisonReady || _owner._field.TextureVersion != FieldVersion ||
                    FieldFormat != SurfaceFormat || FieldFormat != _owner._field.ActualFormat)
                    return "Comparison target lost or changed";

                if (!_owner.PassesValid(_native, _consumer, _present) || _owner._debug.shader != _shader)
                    return "Comparison pass changed";
                if (_native)
                {
                    if (!_attachments.IsCreated || !_subpasses.IsCreated ||
                        _attachments[0].graphicsFormat != SurfaceFormat ||
                        _attachments[1].graphicsFormat != _normalFormat ||
                        _attachments[2].graphicsFormat != DepthFormat ||
                        _attachments[3].graphicsFormat != OutputFormat)
                        return "Invalid native descriptors";
                }
                else if (_normal != (_compact ? _owner._compactNormal : _baseline.Normal) ||
                    !Exact(_normal, Width, Height, _normalFormat))
                    return "Invalid stored normal";
                return null;
            }

            internal bool Prepare(Camera camera, CullingResults culling)
            {
                _recorded = -1;
                _owner._frame.Prepare(camera, culling, StoredGBufferView.MatchedFragment,
                    _lighting, _presentation);
                _owner._field.Bind(_lighting);
                return true;
            }

            internal void Record(CommandBuffer cmd, Camera camera, RendererList opaque,
                GpuInstanceRenderer agents, ref GpuInstanceRenderer.Submission submission,
                ArenaScenario.Sample sample)
            {
                if (sample.Run.Number != _ticket || sample.Run.Route != Executed ||
                    sample.Frame != Time.frameCount || submission.animation.tick != sample.Pose)
                    throw new InvalidOperationException("Comparison sample changed");

                cmd.BeginSample(_marker);
                var lights = ArenaLightingScore.Evaluate(sample);
                _owner._frame.ApplyArenaLighting(_lighting, lights.SunScale, lights.PointScale);
                _owner._field.SetPulses(lights.Pools);
                _owner._field.RecordIfNeeded(cmd);

                var viewport = new Rect(0, 0, Width, Height);
                cmd.SetKeyword(_owner._octKeyword, _compact);
                cmd.SetGlobalMatrix(DeferredFrame.VP, _owner._frame.GeometryVP);
                if (_native)
                {
                    cmd.BeginSample("CLAX 6B Native Deferred");
                    cmd.BeginRenderPass(Width, Height, 1, 1, _attachments, 2, -1, _subpasses);
                    cmd.SetViewport(viewport);
                }
                else
                {
                    cmd.BeginSample("CLAX 6B Stored Geometry");
                    cmd.SetRenderTarget(_binding);
                    cmd.SetViewport(viewport);
                    cmd.ClearRenderTarget(true, true, Color.clear, 1f);
                }

                cmd.DrawRendererList(opaque);
                agents.RecordDraw(cmd, true, ref submission);

                if (_native)
                    cmd.NextSubPass();
                else
                {
                    cmd.EndSample("CLAX 6B Stored Geometry");
                    cmd.BeginSample("CLAX 6B Stored Lighting");
                    cmd.SetRenderTarget(_output, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                }
                cmd.SetViewport(viewport);
                cmd.DrawProcedural(Matrix4x4.identity, _owner._debug, _consumer,
                    MeshTopology.Triangles, 3, 1, _lighting);
                if (_native)
                {
                    cmd.EndRenderPass();
                    cmd.EndSample("CLAX 6B Native Deferred");
                }
                else
                    cmd.EndSample("CLAX 6B Stored Lighting");

                cmd.SetGlobalMatrix(DeferredFrame.VP, Matrix4x4.identity);
                cmd.SetKeyword(_owner._octKeyword, false);
                cmd.BeginSample("CLAX 6B Present");
                _owner.DrawToCamera(cmd, camera, _present, _presentation);
                cmd.EndSample("CLAX 6B Present");
                cmd.EndSample(_marker);
                _recorded = sample.Frame;
            }

            internal bool Recorded(long ticket) => _recorded == Time.frameCount && ticket == _ticket &&
                _owner.Scenario.ActiveComparison == this;

            internal void Commit(Camera camera, GpuInstanceRenderer agents, long ticket,
                string pass, long tick, string blocked)
            {
                if (!Recorded(ticket))
                {
                    _owner.AbortSubmission(camera, "Stale comparison submission");
                    return;
                }
                _owner._field.CommitSubmission();
                _owner.Scenario.Confirm(camera, new ArenaScenario.Setup(this, agents, ticket), pass, tick, blocked);
            }

            internal string Describe() => _receipt;

            private string BuildReceipt()
            {
                string inputs = _native ? "RequestedUnbacked[0,1,2]/Discard" : "StoredTextures[G0,G1,D.depth]/Store";
                string origin = _native ? "Requested" : "Allocated";
                return $"Executed={Executed} API={SystemInfo.graphicsDeviceType} Inputs={inputs} " +
                    $"GBuffer={origin} G0={SurfaceFormat} G1={_normalFormat} D={DepthFormat} " +
                    $"A3={_output.graphicsFormat}/sRGB/Store Samples={_output.antiAliasing} OCT8={_compact} " +
                    $"LightingPass={Consumer(_native)}/{_consumer} Present=PresentNative/{_present} " +
                    $"TargetGeneration={TargetVersion}/{_generation} FieldVersion={FieldVersion} " +
                    $"FieldSize=128x128 SourceTargetsRetained=True StoredRG8Resident={(_owner._compactNormal != null)}";
            }

            public void Dispose()
            {
                if (_subpasses.IsCreated)
                    _subpasses.Dispose();
                if (_attachments.IsCreated)
                    _attachments.Dispose();
            }
        }
    }
}
#endif