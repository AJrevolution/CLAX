#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed class BenchmarkSession : IDisposable
    {
        private const string Prefix = "[CLAX][Benchmark]";
        private enum Phase { Baseline, Ready, Switch, Restore, Rollback, Reseed, Capture, Stopped }

        private readonly BenchmarkBootstrap _host;
        private readonly Camera _camera;
        private readonly DiagnosticCameraPresets _presets;
        private readonly Delegate _gate;
        private readonly int _level;
        private readonly RenderPipelineAsset _borrowed;
        private readonly ClaxRenderPipelineAsset _original;
        private readonly BenchmarkSettings _startup;
        private readonly BenchmarkPresentation _presentation;
        private readonly bool _startupOverview;

        private ClaxRenderPipelineAsset _good;
        private ClaxRenderPipelineAsset _candidate;
        private RenderPipelineAsset _selectedSlot;
        private ClaxRenderPipelineAsset _conflict;
        private bool _settling;
        private int _releasedFrame;
        private BenchmarkProbe _probe;
        private BenchmarkRun _run;
        private Phase _phase = Phase.Baseline;
        private bool _previousOverview;
        private string _history = "No confirmed draw";
        private string _interrupt;
        private bool _released;
        private bool _reseedUsed;

        internal BenchmarkSettings Pending;
        internal BenchmarkSettings Confirmed { get; private set; }
        internal string Notice { get; private set; }
        internal bool Failed { get; private set; }
        internal bool Overview => _presentation.Overview;
        internal bool RanksAvailable => _presentation.CanExpand;
        internal bool Ready => _phase == Phase.Ready;
        internal bool Stopped => _phase == Phase.Stopped;
        internal bool Busy => !Ready && !Stopped;
        internal bool Capturing => _run != null;
        internal bool Dirty => !Confirmed.Matches(Pending);
        internal bool Recent => Ready && _probe.Frame >= Time.frameCount - 1 &&
            _probe.Failure == null && _probe.Overview == Overview &&
            _probe.ViewRevision == _presentation.Revision && _presentation.Matches(Confirmed.Ranks);

        internal string Status
        {
            get
            {
                if (Stopped)
                    return "Failed / stopped";
                if (_settling)
                    return $"Verifying #{_probe.Request}";
                if (Ready)
                    return Recent ? $"Submitted #{_probe.Request}" : "Awaiting camera";
                return (_phase == Phase.Switch || _phase == Phase.Baseline
                    ? "Switching #" : "Restoring #") + _probe.Request;
            }
        }

        internal string Scenario => Recent
            ? Confirmed.Id(Overview)
            : "Previous / " + _history;

        internal string Detail => Recent ? _probe.DrawInfo :
            Stopped ? "Capture disabled" : "Waiting for " + _probe.Expected.Id(Overview);

        internal BenchmarkSession(BenchmarkBootstrap host, ClaxRenderPipelineAsset source,
            Camera camera, DiagnosticCameraPresets presets)
        {
            _host = host;
            _camera = camera;
            _presets = presets;
            _gate = presets.ConsumeToggle;
            _level = QualitySettings.GetQualityLevel();
            _borrowed = QualitySettings.renderPipeline;
            _selectedSlot = _borrowed;
            _original = source;
            _startup = source.Snapshot;
            _presentation = new BenchmarkPresentation(camera, presets);
            _startupOverview = Overview;
            Pending = _startup;
            Arm(Phase.Baseline, source, _startup, BenchmarkProbe.NextRequest(), false);
        }

        private void Arm(Phase phase, ClaxRenderPipelineAsset source, BenchmarkSettings settings,
            long request, bool fresh)
        {
            _phase = phase;
            _probe?.Cancel();
            _probe = new BenchmarkProbe(request, source, _camera, _presentation, settings, fresh)
            {
                Run = _run
            };
        }

        private RenderPipelineAsset Slot(ClaxRenderPipelineAsset source) =>
            ReferenceEquals(source, _original) ? _borrowed : source;

        private bool OwnsSelection() =>
            QualitySettings.GetQualityLevel() == _level &&
            ReferenceEquals(QualitySettings.renderPipeline, Slot(_probe.Source)) &&
            ReferenceEquals(GraphicsSettings.currentRenderPipeline, _probe.Source);

        private void Select(ClaxRenderPipelineAsset source)
        {
            if (QualitySettings.GetQualityLevel() != _level)
                throw new InvalidOperationException("Quality changed");
            var current = QualitySettings.renderPipeline;
            if (!ReferenceEquals(current, _selectedSlot))
                throw new InvalidOperationException("Override ownership changed");

            var slot = Slot(source);
            if (ReferenceEquals(current, slot))
                return;

            try
            {
                QualitySettings.renderPipeline = slot;
            }
            finally
            {
                if (_level == QualitySettings.GetQualityLevel() &&
                    ReferenceEquals(QualitySettings.renderPipeline, slot))
                    _selectedSlot = slot;
            }
        }

        internal void ChooseCamera(bool overview)
        {
            if (!Ready || !OwnsSelection() || _presets == null ||
                !ReferenceEquals(_presets.ConsumeToggle, _gate))
                return;
            try
            {
                _presentation.Apply(Confirmed.Ranks, overview);
            }
            catch (Exception error)
            {
                Stop(error.Message);
            }
        }

        internal void Discard()
        {
            if (Ready)
                Pending = Confirmed;
        }

        internal enum Operation { Apply, Restart, Capture, Restore }

        internal void Switch(Operation operation)
        {
            bool capture = operation == Operation.Capture;
            bool restore = operation == Operation.Restore;
            if (!Ready || _host.Pending || !OwnsSelection() || (capture && (Dirty || !Recent)) ||
                (operation == Operation.Restart && Dirty) || (operation == Operation.Apply && !Dirty))
                return;
            if (!_presentation.Matches(Confirmed.Ranks) || _presets == null ||
                !ReferenceEquals(_presets.ConsumeToggle, _gate))
            {
                Stop("Lost view ownership before switch");
                return;
            }
            if (!Exclusive(_good))
                return;

            long request = BenchmarkProbe.NextRequest();
            var settings = restore ? _startup :
                operation == Operation.Apply ? Pending : Confirmed;
            _previousOverview = Overview;
            _history = Confirmed.Id(_probe.Overview);
            Notice = null;
            Failed = false;
            try
            {
                if (settings.Ranks && !RanksAvailable)
                    throw new InvalidOperationException("Ranks requires the original Arena Deck.");
                if (capture)
                {
                    if (Time.timeScale != 1f)
                        throw new InvalidOperationException("Capture requires time scale 1.");
                    _run = new BenchmarkRun(_camera, Overview, _probe.Submitted, _presentation);
                }

                if (restore)
                {
                    _original.ValidateBenchmark(_startup);
                    Pending = _startup;
                    Arm(Phase.Restore, _original, settings, request, false);
                    _presentation.Apply(_startup.Ranks, _startupOverview);
                }
                else
                {
                    _candidate = _original.CloneForBenchmark(settings);
                    Arm(Phase.Switch, _candidate, settings, request, true);
                    _presentation.Apply(settings.Ranks, _previousOverview);
                }
                _reseedUsed = false;
                Select(_probe.Source);
            }
            catch (Exception error)
            {
                if (Ready)
                    ReportFailure(request, error.Message);
                else
                    Fail(error.Message);
            }
        }

        internal void Interrupt()
        {
            if (Busy)
                _interrupt ??= "Focus or pause interruption";
        }

        internal void Update()
        {
            if (_released)
                return;

            if (_presets == null || !ReferenceEquals(_presets.ConsumeToggle, _gate))
            {
                Stop("Camera input ownership changed");
                return;
            }

            if (!OwnsSelection())
            {
                Stop("Quality level or pipeline ownership changed");
                return;
            }
            if (_host.RetirementFailure != null)
            {
                Stop("Unresolved clone. See the retirement diagnostic.");
                return;
            }

            if (!_presentation.Matches(_probe.Expected.Ranks))
            {
                Stop("Benchmark camera or deck changed");
                return;
            }

            string error = _probe.Check() ?? _interrupt;
            _interrupt = null;
            if (error == null && Capturing && !_run.Matches(_camera, _presets))
                error = "Camera or time scale changed";
            if (error == null && Capturing && _probe.Frame >= 0 && _probe.Frame != Time.frameCount - 1)
                error = "Missing target frame";
            if (error != null)
            {
                Fail(error);
                return;
            }

            if (Ready)
                return;

            if (_phase != Phase.Capture)
            {
                if (Time.realtimeSinceStartupAsDouble > _probe.Deadline)
                {
                    Fail(_settling ? "Retirement or follow-up draw timed out" :
                        "No eligible target submission within 5 s");
                    return;
                }

                if (!RenderPipelineManager.pipelineSwitchCompleted ||
                    _probe.Frame <= _probe.Started || _probe.Frame != Time.frameCount - 1 ||
                    _probe.ViewRevision != _presentation.Revision || _probe.Overview != Overview)
                    return;

                if (!_settling)
                {
                    if (!Exclusive(_good) || !Exclusive(_candidate))
                        return;
                    Confirm();
                }

                if (_host.Pending)
                    return;
                if (_releasedFrame < 0)
                    _releasedFrame = Time.frameCount;
                if (_probe.Frame <= _releasedFrame)
                    return;

                if (!Exclusive(_good))
                    return;
                _settling = false;
                _history = Confirmed.Id(_probe.Overview);
                Debug.Log($"{Prefix} Submitted #{_probe.Request} {_history} {_probe.DrawInfo} " +
                    $"Frame={_probe.Frame} Quality={_level} Action={_phase}");
                _phase = Capturing ? Phase.Capture : Phase.Ready;
            }

            if (_phase != Phase.Capture)
                return;

            string result = _run.Advance(_probe, out string failure);
            if (failure != null)
                Fail(failure);
            else if (result != null && Exclusive(_good))
            {
                Notice = result;
                Debug.Log($"{Prefix} {result}");
                _run = _probe.Run = null;
                _phase = Phase.Ready;
            }
        }

        private bool Exclusive(ClaxRenderPipelineAsset asset)
        {
            string owner = BenchmarkBootstrap.ReferenceOwner(asset, _level);
            if (owner == null)
                return true;

            _conflict = asset;
            Stop($"Clone also selected by {owner}");
            return false;
        }

        private void Confirm()
        {
            bool rollback = _phase == Phase.Rollback;
            var detached = rollback ? _candidate : _good;
            if (!rollback)
            {
                _good = _candidate;
                Confirmed = Pending = _probe.Expected;
            }
            _candidate = null;
            _settling = true;
            _releasedFrame = -1;
            _host.Retire(detached, _probe.Request);
        }

        private void ReportFailure(long request, string reason)
        {
            string message = $"Failed #{request} {reason}";
            if (_run != null)
                message = _run.Invalid(message, _probe);
            _run = _probe.Run = null;
            Notice = message;
            Failed = true;
            Debug.LogWarning($"{Prefix} {message}");
        }

        private void Fail(string reason)
        {
            if (_settling || _host.Pending || _phase == Phase.Baseline ||
                _phase == Phase.Rollback || _phase == Phase.Reseed)
            {
                Stop(reason);
                return;
            }

            if ((Ready || Capturing) && _reseedUsed)
            {
                Stop("Recovery pipeline failed: " + reason);
                return;
            }

            ReportFailure(_probe.Request, reason);
            try
            {
                long request = BenchmarkProbe.NextRequest();
                if (_phase == Phase.Capture || Ready)
                {
                    if (!Exclusive(_good))
                        return;
                    _reseedUsed = true;
                    _candidate = _original.CloneForBenchmark(Confirmed);
                    Arm(Phase.Reseed, _candidate, Confirmed, request, true);
                    _presentation.Apply(Confirmed.Ranks, Overview);
                }
                else
                {
                    _presentation.Apply(Confirmed.Ranks, _previousOverview);
                    Pending = Confirmed;
                    var previous = _good != null ? _good : _original;
                    Arm(Phase.Rollback, previous, Confirmed, request, false);
                }
                Select(_probe.Source);
            }
            catch (Exception error)
            {
                Stop(error.Message);
            }
        }

        private void Stop(string reason)
        {
            string first = Failed ? Notice : null;
            ReportFailure(_probe.Request, reason);
            if (first != null)
                Notice = first + " / " + Notice;
            Dispose();
        }

        private bool OwnsClone(RenderPipelineAsset asset) =>
            asset != null && ReferenceEquals(asset, _selectedSlot) &&
            (ReferenceEquals(asset, _good) || ReferenceEquals(asset, _candidate));

        private void ReturnOverride()
        {
            if (QualitySettings.GetQualityLevel() == _level)
            {
                if (OwnsClone(QualitySettings.renderPipeline))
                    QualitySettings.renderPipeline = _borrowed;
                return;
            }

            if (_level >= QualitySettings.names.Length ||
                !OwnsClone(QualitySettings.GetRenderPipelineAssetAt(_level)))
                return;

            QualitySettings.ForEach((index, name) =>
            {
                if (index == _level && OwnsClone(QualitySettings.renderPipeline))
                    QualitySettings.renderPipeline = _borrowed;
            });
        }

        public void Dispose()
        {
            if (_released)
                return;
            _released = true;
            if (Capturing)
                ReportFailure(_probe.Request, "Session ended");
            _phase = Phase.Stopped;
            _probe.Cancel();
            try
            {
                try
                {
                    _presentation.Release(_presets != null &&
                        ReferenceEquals(_presets.ConsumeToggle, _gate));
                }
                finally
                {
                    ReturnOverride();
                }
            }
            finally
            {
                var candidate = _candidate;
                var confirmed = _good;
                _candidate = _good = null;
                _selectedSlot = null;
                _settling = false;
                _host.Retire(candidate, _probe.Request, ReferenceEquals(candidate, _conflict));
                _host.Retire(confirmed, _probe.Request, ReferenceEquals(confirmed, _conflict));
                _conflict = null;
                _probe = null;
            }
        }
    }
}
#endif