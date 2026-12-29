#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Globalization;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Ages = CLAX.Rendering.ArenaFieldEvents.Ages;

namespace CLAX.Rendering
{
    internal sealed class ArenaScenario
    {
        internal enum Workload { Quiet, Field, Burst }
        internal enum Formation { Classic, Duel }
        internal enum Operation { Preview, Run }
        internal enum Request { Poll, Open, Preview, Run, Cancel, Manual, Interrupt, Detach }
        internal enum Phase { Hold, Arm, Preview, Warm, Window, Close }
        private enum State { Manual, Panel, Arming, Playing }

        private const int Cycles = 5;
        private const int Span = ArenaFieldEvents.EndTick;
        private static readonly Ages Idle = new Ages(ArenaFieldEvents.Inactive, ArenaFieldEvents.Inactive);
        private static long s_sequence;

        static ArenaScenario() { }

        private static readonly ProfilerMarker[] Starts =
        {
            new ProfilerMarker("CLAX Demo Begin Quiet REF"),
            new ProfilerMarker("CLAX Demo Begin Quiet OVR"),
            new ProfilerMarker("CLAX Demo Begin Quiet ARN"),
            new ProfilerMarker("CLAX Demo Begin Field REF"),
            new ProfilerMarker("CLAX Demo Begin Field OVR"),
            new ProfilerMarker("CLAX Demo Begin Field ARN"),
            new ProfilerMarker("CLAX Demo Begin Burst REF"),
            new ProfilerMarker("CLAX Demo Begin Burst OVR"),
            new ProfilerMarker("CLAX Demo Begin Burst ARN"),
            new ProfilerMarker("CLAX Demo Begin Quiet REF Stadium"),
            new ProfilerMarker("CLAX Demo Begin Quiet OVR Stadium"),
            new ProfilerMarker("CLAX Demo Begin Quiet ARN Stadium"),
            new ProfilerMarker("CLAX Demo Begin Field REF Stadium"),
            new ProfilerMarker("CLAX Demo Begin Field OVR Stadium"),
            new ProfilerMarker("CLAX Demo Begin Field ARN Stadium"),
            new ProfilerMarker("CLAX Demo Begin Burst REF Stadium"),
            new ProfilerMarker("CLAX Demo Begin Burst OVR Stadium"),
            new ProfilerMarker("CLAX Demo Begin Burst ARN Stadium"),
            new ProfilerMarker("CLAX Demo Begin Quiet REF Duel"),
            new ProfilerMarker("CLAX Demo Begin Quiet OVR Duel"),
            new ProfilerMarker("CLAX Demo Begin Quiet ARN Duel"),
            new ProfilerMarker("CLAX Demo Begin Field REF Duel"),
            new ProfilerMarker("CLAX Demo Begin Field OVR Duel"),
            new ProfilerMarker("CLAX Demo Begin Field ARN Duel"),
            new ProfilerMarker("CLAX Demo Begin Burst REF Duel"),
            new ProfilerMarker("CLAX Demo Begin Burst OVR Duel"),
            new ProfilerMarker("CLAX Demo Begin Burst ARN Duel"),
            new ProfilerMarker("CLAX Demo Begin Quiet REF Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Quiet OVR Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Quiet ARN Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Field REF Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Field OVR Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Field ARN Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Burst REF Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Burst OVR Stadium Duel"),
            new ProfilerMarker("CLAX Demo Begin Burst ARN Stadium Duel")
        };

        private static readonly ProfilerMarker End = new ProfilerMarker("CLAX Demo End");
        private static readonly ProfilerMarker Abort = new ProfilerMarker("CLAX Demo Abort");

        internal struct Selection
        {
            internal Workload Work;
            internal ArenaEnvironment Environment;
            internal ArenaShot Shot;
            internal Formation Movement;
        }

        internal readonly struct Plan
        {
            internal readonly Formation Movement;
            internal bool Duel => Movement == Formation.Duel;
            internal bool Wave => Duel && Environment == ArenaEnvironment.Stadium && Work != Workload.Quiet;
            internal int Score => Duel ? DuelScore.Revision : 0;
            internal const string Lighting = "Classic";
            internal readonly long Number;
            internal readonly Workload Work;
            internal readonly ArenaEnvironment Environment;
            internal readonly ArenaShot Shot;
            internal readonly int Baked;
            internal readonly Operation Action;
            internal string View => Shot == ArenaShot.Arena ? "ARN" :
            Shot == ArenaShot.Overview ? "OVR" : "REF";
            internal string Crowd => Environment != ArenaEnvironment.Stadium ? "Off" :
                Wave ? "Wave" : "Static";

            internal Plan(long number, Selection selection, Operation action, int baked)
            {
                Number = number;
                Work = selection.Work;
                Environment = selection.Environment;
                Shot = selection.Shot;
                Movement = selection.Movement;
                Action = action;
                Baked = baked;
            }
        }

        internal readonly struct Sample
        {
            internal readonly Plan Run;
            internal readonly int Frame;
            internal readonly Phase PhaseId;
            internal readonly long Tick;
            internal readonly int Cycle;
            internal readonly int Local;
            internal readonly Ages Authored;
            internal readonly Ages Field;
            internal readonly Ages Particles;

            internal bool Moves => Run.Number > 0 && Run.Duel && Local >= 0 &&
                Local < ArenaFieldEvents.EndTick &&
                (PhaseId == Phase.Preview || PhaseId == Phase.Warm || PhaseId == Phase.Window);

            internal Sample(Plan run, int frame, Phase phase, long tick, int cycle, int local, Ages authored)
            {
                Run = run;
                Frame = frame;
                PhaseId = phase;
                Tick = tick;
                Cycle = cycle;
                Local = local;
                Authored = authored;
                Field = run.Work == Workload.Quiet ? Idle : authored;
                Particles = run.Work == Workload.Burst ? authored : Idle;
            }
        }

        internal static Sample Map(Plan run, int frame, long tick)
        {
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));

            bool preview = run.Action == Operation.Preview;
            if (tick >= (preview ? Span : (Cycles + 1) * Span))
                return new Sample(run, frame, Phase.Close, tick, -1, -1, Idle);

            int cycle = (int)(tick / Span);
            int local = (int)(tick % Span);
            Phase phase = preview ? Phase.Preview : cycle == 0 ? Phase.Warm : Phase.Window;
            return new Sample(run, frame, phase, tick, cycle, local, ArenaFieldEvents.ReplayAt(local));
        }

        internal readonly struct Setup
        {
            internal readonly BenchmarkSettings Agents;
            internal readonly int Width, Height, Capacity;
            internal readonly GraphicsFormat Field, Depth;
            private readonly int _targetVersion, _fieldVersion, _bufferVersion;

            internal Setup(BenchmarkSettings agents, RenderTexture depth, GraphicsFormat field,
                int capacity, int targetVersion, int fieldVersion, int bufferVersion)
            {
                Agents = agents;
                Width = depth.width;
                Height = depth.height;
                Capacity = capacity;
                Field = field;
                Depth = depth.depthStencilFormat;
                _targetVersion = targetVersion;
                _fieldVersion = fieldVersion;
                _bufferVersion = bufferVersion;
            }

            internal bool Matches(Setup other) =>
                Agents.Matches(other.Agents) && Width == other.Width && Height == other.Height &&
                Capacity == other.Capacity && Depth == other.Depth && Field == other.Field &&
                _targetVersion == other._targetVersion && _fieldVersion == other._fieldVersion &&
                _bufferVersion == other._bufferVersion;
        }

        internal readonly struct Status
        {
            internal readonly bool Panel, Running;
            internal readonly Setup Current;
            internal readonly string Blocked, Last;
            internal bool Ready => Blocked == null && Current.Width > 0;
            internal bool Owns => Panel || Running;

            internal Status(bool panel, bool running, Setup current, string blocked, string last)
            {
                Panel = panel;
                Running = running;
                Current = current;
                Blocked = blocked;
                Last = last;
            }
        }

        private readonly ArenaFieldEvents _manual;
        private State _state;
        private Camera _target;
        private DiagnosticCameraPresets _presets;
        private StadiumView _venue;
        private Setup _prepared, _latest, _frozen;
        private string _pass, _armedPass, _id, _last, _fault;
        private Plan _plan;
        private Matrix4x4 _view, _projection;
        private int _mask;
        private UnityEngine.SceneManagement.Scene _scene;
        private int _confirmed = -1;
        private int _beginFrame = -1;
        private int _cycle = -1;
        private long _firstAnimation = -1;
        private long _lastTick = -1;
        private double _armedAt, _origin, _beginTime, _lastTime, _candidateTime;
        private bool _started;
        private Sample? _candidate;

        internal ArenaScenario(ArenaFieldEvents manual) => _manual = manual;
        internal bool Owns => _state != State.Manual;
        private bool Running => _state == State.Arming || _state == State.Playing;
        internal bool DuelActive => Running && _plan.Duel;
        private int _claimedFrame = -1;

        internal bool ClaimCamera(Camera camera)
        {
            if (!Owns)
                return true;
            if (OtherCamera(camera) || _claimedFrame == Time.frameCount)
                return false;
            _claimedFrame = Time.frameCount;
            return true;
        }

        internal Sample? PreparedSample()
        {
            if (!Owns)
                return null;
            Sample? current = Candidate;
            if (!current.HasValue || (Running && current.Value.Run.Number != _plan.Number))
                RejectCandidate("Missing or stale arena sample");
            return Candidate;
        }

        internal void RejectCandidate(string reason) => Recover(Time.frameCount, reason);
        internal Sample? Candidate => _candidate.HasValue && _candidate.Value.Frame == Time.frameCount
            ? _candidate : null;
        internal bool AcceptsManual(Camera camera) => !Owns && camera == _target &&
            _confirmed >= 0 && _confirmed >= Time.frameCount - 1 && _fault == null;
        internal bool OtherCamera(Camera camera) => Owns && _target && camera != _target;

        private string CameraFault(Camera camera)
        {
            if (!camera || camera != _target || !camera.isActiveAndEnabled)
                return "Camera unavailable";
            if (!_presets || !_presets.isActiveAndEnabled || _presets.CurrentShot != _plan.Shot ||
                camera.gameObject.scene != _scene || _venue == null || _presets.Stadium != _venue)
                return "Camera or venue owner changed";
            if (camera.pixelWidth != _frozen.Width || camera.pixelHeight != _frozen.Height)
                return "Size changed";
            if (camera.cullingMask != _mask || !camera.worldToCameraMatrix.Equals(_view) ||
                !camera.projectionMatrix.Equals(_projection))
                return "View or projection changed";
            return _venue.Check(_plan.Environment, true, _plan.Duel);
        }

        private static bool Finite(double time) => !double.IsNaN(time) && !double.IsInfinity(time);

        private void Watch(Camera camera, int frame, double now, string blocked)
        {
            if (!Running)
                return;

            string failure = blocked ?? CameraFault(camera);
            if (!Finite(now) || !Finite(_lastTime) || now < _lastTime)
                failure = "Invalid clock";
            if (_state == State.Arming)
            {
                if (failure == null && now - _armedAt >= 2.0)
                    failure = "No arming submission in 2 s";
            }
            else if (_confirmed < frame - 1)
                failure ??= "Missing target submission";

            if (failure != null)
                Fail(failure);
        }

        internal Status Control(Camera camera, DiagnosticCameraPresets presets, Request request,
            Selection selection, string blocked, string duelBlock, string reason)
        {
            int frame = Time.frameCount;
            double now = Time.unscaledTimeAsDouble;
            if (request == Request.Interrupt || request == Request.Detach)
            {
                Interrupt(reason, request == Request.Detach);
            }
            else if (request == Request.Cancel && Running)
            {
                Stop("Canceled", "operator", false);
            }
            else if (request == Request.Manual && _state == State.Panel)
            {
                Hold(false);
            }
            else
            {
                Watch(camera, frame, now, blocked);
                if (CanStart(camera, frame, blocked) == null)
                {
                    if (request == Request.Open && !Owns)
                        Hold(true);
                    else if (_state == State.Panel && (request == Request.Preview || request == Request.Run) &&
                        SelectionBlock(presets, selection, duelBlock) == null)
                        Arm(camera, presets, selection, request == Request.Run, now);
                }
            }

            string unavailable = CanStart(camera, frame, blocked);
            if (_state == State.Panel && unavailable == null)
                unavailable = SelectionBlock(presets, selection, duelBlock);
            return new Status(_state == State.Panel, Running, _latest, unavailable, _last);
        }

        private static string SelectionBlock(DiagnosticCameraPresets presets, Selection selection,
            string duelBlock)
        {
            if (selection.Movement == Formation.Duel && duelBlock != null)
                return duelBlock;
            return presets.Stadium == null ? "Venue owner unavailable" :
                presets.Stadium.Check(selection.Environment, false, selection.Movement == Formation.Duel);
        }

        private string CanStart(Camera camera, int frame, string blocked)
        {
            if (blocked != null)
                return blocked;
            if (_fault != null)
                return _fault;
            if (_target != camera || _confirmed < 0 || _confirmed < frame - 1)
                return "Awaiting camera submission";
            if (_latest.Width != camera.pixelWidth || _latest.Height != camera.pixelHeight)
                return "Awaiting new size";
            if (_latest.Agents.Count <= 0 || string.IsNullOrEmpty(_pass) || _pass == "None")
                return "Agent draw unavailable";
            return null;
        }

        private void Hold(bool panel)
        {
            _state = panel ? State.Panel : State.Manual;
            _manual.Reset();
            _candidate = null;
            _presets = null;
            _venue = null;
            _plan = default;
            _confirmed = -1;
        }

        private void Arm(Camera camera, DiagnosticCameraPresets presets, Selection selection,
            bool timed, double now)
        {
            _manual.Reset();
            _candidate = null;
            _presets = presets;
            _venue = presets.Stadium;
            int baked = selection.Environment == ArenaEnvironment.Stadium ? _venue.Baked : 0;
            _plan = new Plan(++s_sequence, selection, timed ? Operation.Run : Operation.Preview, baked);
            _id = $"{_plan.Environment}-{_plan.Work}-{_plan.View}-{_plan.Movement}-R{_plan.Number:D3}";
            _frozen = _latest;
            _armedPass = _pass;
            _lastTime = _armedAt = now;
            _started = false;
            _cycle = _beginFrame = _confirmed = -1;
            _lastTick = _firstAnimation = -1;
            _state = State.Arming;
            LogConfiguration();

            ArenaShot old = presets.CurrentShot;
            string failure;
            try
            {
                failure = _venue.Apply(_plan.Environment);
                if (failure == null)
                {
                    presets.SelectShot(_plan.Shot);
                    _view = camera.worldToCameraMatrix;
                    _projection = camera.projectionMatrix;
                    _mask = camera.cullingMask;
                    _scene = camera.gameObject.scene;
                    failure = CameraFault(camera);
                }
            }
            catch (Exception error)
            {
                failure = error.Message;
            }
            if (failure == null)
                return;

            _venue.Hide();
            if (presets && camera)
                presets.SelectShot(old);
            Fail(failure);
        }

        internal void Stage(Camera camera, Setup setup, string blocked)
        {
            _prepared = setup;
            if (!Owns)
                return;

            int frame = Time.frameCount;
            if (_candidate.HasValue && _candidate.Value.Frame == frame)
                return;

            double now = Time.unscaledTimeAsDouble;
            Watch(camera, frame, now, blocked);
            if (Running && !_frozen.Matches(setup))
                Fail("Targets, buffers or settings changed");

            _candidateTime = now;
            if (_state == State.Panel || _state == State.Arming)
            {
                Phase phase = _state == State.Panel ? Phase.Hold : Phase.Arm;
                _candidate = new Sample(_plan, frame, phase, -1, -1, -1, Idle);
                return;
            }

            double ticks = _started ? Math.Floor((now - _origin) * ArenaFieldEvents.Rate) : 0.0;
            if (!Finite(ticks) || ticks < 0.0 || ticks >= long.MaxValue)
            {
                Recover(frame, "Tick outside clock range");
                return;
            }

            Sample next = Map(_plan, frame, (long)ticks);
            if (next.PhaseId == Phase.Close)
            {
                bool timed = _plan.Action == Operation.Run;
                if (_cycle != (timed ? Cycles : 0) || (timed && _beginFrame < 0))
                {
                    Recover(frame, "Incomplete cycle coverage");
                    return;
                }
            }
            else if (next.Cycle < _cycle || next.Cycle > _cycle + 1)
            {
                Recover(frame, "Skipped cycle");
                return;
            }

            _candidate = next;
        }

        private void Recover(int frame, string reason)
        {
            Fail(reason);
            _candidate = new Sample(default, frame, Phase.Hold, -1, -1, -1, Idle);
        }

        internal void Confirm(Camera camera, string pass, long animationTick, string blocked)
        {
            int frame = Time.frameCount;
            if (_confirmed == frame && _target == camera)
                return;

            if (Running)
            {
                string failure = blocked ?? CameraFault(camera);
                if (failure == null && pass != _armedPass)
                    failure = "Agent pass changed";
                if (failure == null && (!_candidate.HasValue || _candidate.Value.Frame != frame ||
                    _candidate.Value.Run.Number != _plan.Number))
                    failure = "Missing staged sample";
                if (failure != null)
                {
                    Fail(failure);
                    return;
                }
            }

            _target = camera;
            _latest = _prepared;
            _pass = pass;
            _confirmed = frame;
            _fault = blocked;
            if (!Running)
                return;

            Sample sample = _candidate.Value;
            _lastTime = _candidateTime;
            if (sample.PhaseId == Phase.Arm)
            {
                _state = State.Playing;
                return;
            }

            if (sample.PhaseId == Phase.Close)
            {
                if (_beginFrame >= 0)
                    Mark(End);
                Stop("Complete", null, true);
                _candidate = sample;
                _confirmed = frame;
                return;
            }

            if (!_started)
            {
                _origin = _candidateTime;
                _started = true;
            }
            _cycle = sample.Cycle;
            _lastTick = sample.Tick;
            if (sample.PhaseId == Phase.Window && _beginFrame < 0)
            {
                _beginFrame = frame;
                _beginTime = _candidateTime;
                _firstAnimation = _frozen.Agents.Rigid ? animationTick : -1;
                Mark(BeginMarker());
            }
        }

        internal void Fail(string reason)
        {
            if (Running)
                Stop("Invalid", reason, false);
            _fault = reason;
            _manual.ClearPending();
            _confirmed = -1;
            _candidate = null;
        }

        internal void Interrupt(string reason, bool detach)
        {
            if (Running)
                Stop("Canceled", reason, false);
            Hold(Owns && !detach);
            _fault = reason;
            if (detach)
            {
                _target = null;
                _claimedFrame = -1;
            }
        }

        private ProfilerMarker BeginMarker()
        {
            int venue = _plan.Environment == ArenaEnvironment.Stadium ? 9 : 0;
            int shot = _plan.Shot == ArenaShot.Arena ? 2 : _plan.Shot == ArenaShot.Overview ? 1 : 0;
            int movement = _plan.Duel ? 18 : 0;
            return Starts[movement + venue + 3 * (int)_plan.Work + shot];
        }

        private static void Mark(ProfilerMarker marker)
        {
            marker.Begin();
            marker.End();
        }

        private static string Number(long n) =>
            n < 0 ? "NA" : n.ToString(CultureInfo.InvariantCulture);

        private void LogConfiguration()
        {
            BenchmarkSettings a = _frozen.Agents;
            Debug.Log($"[CLAX][Demo] ID={_id} Action={_plan.Action} Mode=13 Workload={_plan.Work} " +
                $"Camera={_plan.View} Environment={_plan.Environment} Movement={_plan.Movement} Score={_plan.Score} " +
                $"Lighting={Plan.Lighting} Crowd={_plan.Crowd} BakedSpectators={_plan.Baked} " +
                $"Size={_frozen.Width}x{_frozen.Height} Requested={a.Count} Pass={_armedPass} " +
                $"Culling={a.Culling} Motion={a.Motion} Rigid={a.Rigid} Pulses={a.Pulses} " +
                $"Override={a.Tick} Capacity={_frozen.Capacity} Field={_frozen.Field} Depth={_frozen.Depth}");
        }

        private void Stop(string result, string reason, bool complete)
        {
            if (!complete && _beginFrame >= 0 && Application.isPlaying)
                Mark(Abort);

            bool preview = _plan.Action == Operation.Preview;
            double stop = complete ? _candidateTime : Time.unscaledTimeAsDouble;
            string seconds = _started && Finite(stop) && stop >= _origin
                ? (stop - _origin).ToString("F3", CultureInfo.InvariantCulture) : "NA";
            string window = _beginFrame >= 0 && Finite(stop) && stop >= _beginTime
                ? (stop - _beginTime).ToString("F3", CultureInfo.InvariantCulture) : "NA";
            string detail = complete ? (preview ? "Preview complete" : $"Complete · {window} s")
                : $"{result} · {reason}";
            _last = $"{_plan.Environment} | {_plan.Work} | {_plan.View} | {_plan.Movement} | {detail}";
            BenchmarkSettings a = _frozen.Agents;
            Debug.Log($"[CLAX][Demo] ID={_id} Result={result} Reason={reason ?? "None"} " +
                $"Environment={_plan.Environment} Camera={_plan.View} Workload={_plan.Work} " +
                $"Movement={_plan.Movement} Score={_plan.Score} Lighting={Plan.Lighting} " +
                $"Crowd={_plan.Crowd} BakedSpectators={_plan.Baked} Requested={a.Count} " +
                $"Size={_frozen.Width}x{_frozen.Height} Pass={_armedPass} Motion={a.Motion} " +
                $"Rigid={a.Rigid} Pulses={a.Pulses} Override={a.Tick} Culling={a.Culling} " +
                $"Capacity={_frozen.Capacity} Field={_frozen.Field} Depth={_frozen.Depth} " +
                $"BeginFrame={Number(_beginFrame)} EndFrame={Number(complete && !preview ? Time.frameCount : -1)} " +
                $"WindowSeconds={window} ElapsedSeconds={seconds} LastTick={Number(_lastTick)} " +
                $"FirstAnimationTick={Number(_firstAnimation)} LastCycle={Number(_cycle)}");
            Hold(true);
        }
    }
}
#endif