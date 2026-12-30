#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed class BenchmarkProbe
    {
        private static long s_request;
        internal static BenchmarkProbe Active { get; private set; }

        internal static long NextRequest() => ++s_request;

        internal readonly long Request;
        private readonly BenchmarkPresentation _presentation;
        internal int ViewRevision { get; private set; }
        internal bool Overview { get; private set; }
        internal readonly ClaxRenderPipelineAsset Source;
        internal readonly Camera Target;
        internal readonly BenchmarkSettings Expected;
        internal readonly int Started = Time.frameCount;
        internal readonly double Deadline = Time.realtimeSinceStartupAsDouble + 5.0;
        private readonly long _generationFloor;

        internal ClaxRenderPipeline Pipeline { get; private set; }
        internal long Generation { get; private set; }
        internal int Frame { get; private set; } = -1;
        internal double FirstTime { get; private set; }
        internal string Pass { get; private set; }
        internal long Tick { get; private set; }
        internal BenchmarkSettings Submitted { get; private set; }
        internal int FixedCount { get; private set; }
        internal string Failure { get; private set; }
        internal BenchmarkRun Run;

        internal BenchmarkProbe(long request, ClaxRenderPipelineAsset source, Camera target,
            BenchmarkPresentation presentation, BenchmarkSettings expected, bool fresh)
        {
            Request = request;
            _presentation = presentation;
            Source = source;
            Target = target;
            Expected = expected;
            _generationFloor = fresh ? ClaxRenderPipeline.LastGeneration : 0;
            Active = this;
        }

        internal void Cancel()
        {
            if (Active == this)
                Active = null;
        }

        internal static void CreationFailed(ClaxRenderPipelineAsset source, string reason)
        {
            if (Active != null && ReferenceEquals(Active.Source, source))
                Active.Failure ??= reason;
        }

        internal void SubmittedDraw(ClaxRenderPipeline pipeline, Camera camera,
            GpuInstanceRenderer renderer, long tick)
        {
            if (Active != this || Failure != null || !ReferenceEquals(camera, Target) ||
                !ReferenceEquals(pipeline.Source, Source) || pipeline.Generation <= _generationFloor ||
                pipeline != RenderPipelineManager.currentPipeline)
                return;

            if (pipeline.BenchmarkFailure != null)
            {
                Failure = pipeline.BenchmarkFailure;
                return;
            }
            if (Pipeline == null)
            {
                Pipeline = pipeline;
                Generation = pipeline.Generation;
                FirstTime = Time.realtimeSinceStartupAsDouble;
            }
            if (Pipeline != pipeline || Generation != pipeline.Generation)
                Failure = "Pipeline replaced";
            else if (!renderer.BenchmarkIndirect || !Expected.Matches(renderer.BenchmarkSettings))
                Failure = "Submitted settings differ";
            else if (renderer.BenchmarkPass != Expected.ExpectedPass)
                Failure = "Wrong forward pass";
            else if (!_presentation.Matches(Expected.Ranks))
                Failure = "Submitted view or deck differs";
            else if (Run != null && !Expected.Rigid &&
                (renderer.BenchmarkSettings.Pulses || renderer.BenchmarkSettings.Tick != -1))
                Failure = "Rigid-off controls still active";
            else if (!Expected.Culling && renderer.BenchmarkFixedCount != Expected.Count)
                Failure = "Fixed argument count differs";
            else if (Expected.Rigid && Expected.Tick >= 0 && tick != Expected.Tick)
                Failure = "Wrong frozen tick";
            else if (Run != null && !Run.ViewMatches(camera))
                Failure = "View changed during submission";
            else if (Run != null && Frame >= 0 && Time.frameCount != Frame + 1)
                Failure = "Missing or duplicate target frame";

            if (Failure != null)
                return;

            Overview = _presentation.Overview;
            ViewRevision = _presentation.Revision;
            Submitted = renderer.BenchmarkSettings;
            Pass = renderer.BenchmarkPass;
            FixedCount = renderer.BenchmarkFixedCount;
            Tick = tick;
            Frame = Time.frameCount;
        }

        internal string Check()
        {
            if (Failure != null)
                return Failure;

            var current = RenderPipelineManager.currentPipeline as ClaxRenderPipeline;
            if (Pipeline != null && (current != Pipeline || Pipeline.disposed ||
                Pipeline.Generation != Generation))
                return "Pipeline replaced";

            if (current != null && ReferenceEquals(current.Source, Source) &&
                current.Generation > _generationFloor && current.BenchmarkFailure != null)
                return current.BenchmarkFailure;

            if (Source == null || !Source.BenchmarkCompatible || !Expected.Matches(Source.Snapshot))
                return "Asset settings changed";
            return null;
        }

        internal string DrawInfo =>
            $"Gen={Generation} Pass={Pass} Requested={Submitted.Count} " +
            (Submitted.Culling ? "Visible=GPU" : $"Fixed={FixedCount}") +
            (Submitted.Rigid ? $" Tick={Tick}" : " Tick=NA");
    }
}
#endif