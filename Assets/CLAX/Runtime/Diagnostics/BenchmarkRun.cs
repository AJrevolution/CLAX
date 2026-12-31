#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Globalization;
using Unity.Profiling;
using UnityEngine;

namespace CLAX.Rendering
{
    internal sealed class BenchmarkRun
    {
        private static readonly ProfilerMarker Begin = new ProfilerMarker("CLAX Benchmark Begin");
        private static readonly ProfilerMarker End = new ProfilerMarker("CLAX Benchmark End");
        private static readonly ProfilerMarker[] Cases =
        {
            new ProfilerMarker("CLAX Ranks1 A N0512 WIDE C0 R1"),
            new ProfilerMarker("CLAX Ranks1 B N2048 WIDE C0 R1"),
            new ProfilerMarker("CLAX Ranks1 C N2048 REF C0 R1"),
            new ProfilerMarker("CLAX Ranks1 D N2048 REF C1 R1"),
            new ProfilerMarker("CLAX Ranks1 E N2048 WIDE C0 R0"),
            new ProfilerMarker("CLAX Ranks1 F N2048 WIDE C1 R1")
        };

        private static int Classify(BenchmarkSettings s, bool overview)
        {
            if (!s.Ranks || s.Motion || s.Tick != -1 || s.Pulses != s.Rigid)
                return -1;
            if (!s.Rigid)
                return overview && s.Count == 2048 && !s.Culling ? 4 : -1;
            if (s.Count == 512)
                return overview && !s.Culling ? 0 : -1;
            if (s.Count != 2048)
                return -1;
            if (overview)
                return s.Culling ? 5 : 1;
            return s.Culling ? 3 : 2;
        }

        private readonly int _case;
        private readonly string _setup;
        private readonly BenchmarkPresentation _presentation;
        private readonly bool _checkDeck;
        private readonly int _revision;

        private static int s_sequence;

        private readonly bool _overview;
        private readonly Matrix4x4 _view;
        private readonly Matrix4x4 _projection;
        private readonly int _width;
        private readonly int _height;
        private readonly int _mask;
        private readonly string _key;
        private int _beginFrame = -1;
        private int _previousFrame = -1;
        private double _beginTime;

        internal BenchmarkRun(Camera camera, bool overview, BenchmarkSettings settings,
            BenchmarkPresentation presentation)
        {
            _overview = overview;
            _view = camera.worldToCameraMatrix;
            _projection = camera.projectionMatrix;
            _width = camera.pixelWidth;
            _height = camera.pixelHeight;
            _mask = camera.cullingMask;
            _presentation = presentation;
            _revision = presentation.Revision;
            _checkDeck = !settings.Ranks && presentation.CanExpand;
            if (settings.Ranks)
                presentation.ValidateCapture();
            _case = Classify(settings, overview);
            if (overview && _case >= 0 &&
                (!(UnityEngine.Rendering.RenderPipelineManager.currentPipeline is ClaxRenderPipeline live) ||
                 !live.CoversStaticRanks(camera, settings)))
                throw new System.InvalidOperationException("Wide clips Ranks. Use a wider aspect for capture.");
            string label = _case < 0 ? "Other" : "ABCDEF"[_case].ToString();
            _key = $"{settings.Id(overview)}-R{++s_sequence:D3}";
            _setup = $"Case={label} {settings.LayoutInfo} Camera={settings.Shot(overview)} " +
                $"Size={_width}x{_height} Motion={settings.Motion} Culling={settings.Culling} " +
                $"Rigid={settings.Rigid} Pulses={settings.Pulses} Override={settings.Tick}";
        }

        internal bool ViewMatches(Camera camera) =>
            camera != null && camera.isActiveAndEnabled && camera.targetTexture == null &&
            _presentation.Revision == _revision && (!_checkDeck || _presentation.CanExpand) &&
            camera.pixelWidth == _width && camera.pixelHeight == _height &&
            camera.cullingMask == _mask && camera.worldToCameraMatrix.Equals(_view) &&
            camera.projectionMatrix.Equals(_projection) && Time.timeScale == 1f;

        internal bool Matches(Camera camera, DiagnosticCameraPresets presets) =>
            presets != null && presets.isActiveAndEnabled && presets.IsOverview == _overview &&
            ViewMatches(camera);

        internal string Invalid(string reason, BenchmarkProbe probe) =>
            $"Invalid {_key} Begin={_beginFrame} At={Time.frameCount} {_setup} " +
            $"Request={probe.Request} Gen={probe.Generation} Pass={probe.Pass ?? "None"} " +
            $"Requested={probe.Expected.Count} Reason={reason}";

        internal string Advance(BenchmarkProbe probe, out string failure)
        {
            failure = null;
            int frame = Time.frameCount;
            double now = Time.realtimeSinceStartupAsDouble;
            if (probe.Frame != frame - 1 || (_previousFrame >= 0 && frame != _previousFrame + 1))
            {
                failure = "Missing target frame";
                return null;
            }
            _previousFrame = frame;

            if (_beginFrame < 0)
            {
                if (now - probe.FirstTime < 8.0)
                    return null;

                Begin.Begin();
                _beginFrame = frame;
                _beginTime = now;
                Begin.End();
                if (_case >= 0)
                {
                    Cases[_case].Begin();
                    Cases[_case].End();
                }
                Debug.Log($"[CLAX][Benchmark] Begin {_key} Frame={frame} " +
                    $"Warm={Seconds(now - probe.FirstTime)}s {_setup} Request={probe.Request} {probe.DrawInfo}");
                return null;
            }

            if (now - _beginTime < 16.0)
                return null;

            int frames = frame - _beginFrame - 1;
            if (frames <= 0)
            {
                failure = "No complete interior frames";
                return null;
            }

            if (BenchmarkBootstrap.ReferenceOwner(probe.Source, QualitySettings.GetQualityLevel()) != null)
            {
                failure = "Capture clone is shared";
                return null;
            }
            End.Begin();
            End.End();
            return $"End {_key} Begin={_beginFrame} End={frame} " +
                $"Interior={_beginFrame + 1}..{frame - 1} Frames={frames} " +
                $"Elapsed={Seconds(now - _beginTime)}s {_setup} Request={probe.Request} {probe.DrawInfo}";
        }

        private static string Seconds(double value) =>
            value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif