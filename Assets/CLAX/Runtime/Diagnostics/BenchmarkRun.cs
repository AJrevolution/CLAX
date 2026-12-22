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

        internal BenchmarkRun(Camera camera, bool overview, BenchmarkSettings settings)
        {
            _overview = overview;
            _view = camera.worldToCameraMatrix;
            _projection = camera.projectionMatrix;
            _width = camera.pixelWidth;
            _height = camera.pixelHeight;
            _mask = camera.cullingMask;
            _key = $"{settings.Id(overview)}-R{++s_sequence:D3}";
        }

        internal bool ViewMatches(Camera camera) =>
            camera != null && camera.isActiveAndEnabled && camera.targetTexture == null &&
            camera.pixelWidth == _width && camera.pixelHeight == _height &&
            camera.cullingMask == _mask && camera.worldToCameraMatrix.Equals(_view) &&
            camera.projectionMatrix.Equals(_projection) && Time.timeScale == 1f;

        internal bool Matches(Camera camera, DiagnosticCameraPresets presets) =>
            presets != null && presets.isActiveAndEnabled && presets.IsOverview == _overview &&
            ViewMatches(camera);

        internal string Invalid(string reason) =>
            $"Invalid {_key} Begin={_beginFrame} At={Time.frameCount} {reason}";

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
                Debug.Log($"[CLAX][Benchmark] Begin {_key} Frame={frame} " +
                    $"Warm={Seconds(now - probe.FirstTime)}s {probe.DrawInfo}");
                return null;
            }

            if (now - _beginTime < 16.0)
                return null;

            End.Begin();
            int frames = frame - _beginFrame - 1;
            End.End();
            if (frames <= 0)
            {
                failure = "No complete interior frames";
                return null;
            }

            return $"End {_key} Begin={_beginFrame} End={frame} " +
                $"Interior={_beginFrame + 1}..{frame - 1} Frames={frames} " +
                $"Elapsed={Seconds(now - _beginTime)}s";
        }

        private static string Seconds(double value) =>
            value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif