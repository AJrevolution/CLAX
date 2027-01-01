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
        internal enum Formation { Classic, Duel, Muster512, Muster2048 }

        internal static bool IsMuster(Formation choice) =>
            choice == Formation.Muster512 || choice == Formation.Muster2048;

        internal static int Population(Formation choice, int source) => choice switch
        {
            Formation.Classic => source,
            Formation.Duel => 32,
            Formation.Muster512 => 512,
            Formation.Muster2048 => 2048,
            _ => 0
        };

        internal enum Operation { Preview, Run, Inspect }
        internal enum Request { Poll, Open, Preview, Run, Cancel, Manual, Interrupt, Detach }
        internal enum Phase { Hold, Arm, Preview, Warm, Window, Close }
        private enum State { Manual, Panel, Arming, Playing }

        private const int Cycles = 5;
        private const int Span = ArenaFieldEvents.EndTick;
        private static readonly Ages Idle = new Ages(ArenaFieldEvents.Inactive, ArenaFieldEvents.Inactive);
        private static long s_sequence;

        static ArenaScenario() { }

        private static readonly ProfilerMarker[] MusterStarts = new ProfilerMarker[72];
        private static readonly ProfilerMarker[] Starts = BuildStarts();
        private static readonly ProfilerMarker[] ComparisonStarts =
        {
            new ProfilerMarker("CLAX Demo Begin 6B SF Field WIDE Muster2048 Moonlit"),
            new ProfilerMarker("CLAX Demo Begin 6B SC Field WIDE Muster2048 Moonlit"),
            new ProfilerMarker("CLAX Demo Begin 6B NF Field WIDE Muster2048 Moonlit"),
            new ProfilerMarker("CLAX Demo Begin 6B NC Field WIDE Muster2048 Moonlit")
        };

        private static readonly ProfilerMarker SplitStart =
            new ProfilerMarker("CLAX Demo Begin 6C Split NF Field WIDE Muster2048 Moonlit");
        private static readonly ProfilerMarker FusedStart =
            new ProfilerMarker("CLAX Demo Begin 6C Fused NF Field WIDE Muster2048 Moonlit");

        private static ProfilerMarker[] BuildStarts()
        {
            string[] looks = { "", " Foundry", " Moonlit", " FinalRound" };
            string[] workloads = { "Quiet", "Field", "Burst" };
            string[] shots = { "REF", "OVR", "ARN" };
            var markers = new ProfilerMarker[144];
#if UNITY_EDITOR
            var names = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
#endif
            int slot = 0;
            foreach (string look in looks)
            for (int duel = 0; duel < 2; duel++)
            for (int stadium = 0; stadium < 2; stadium++)
            foreach (string work in workloads)
            foreach (string shot in shots)
            {
                string name = $"CLAX Demo Begin {work} {shot}" +
                    (stadium == 1 ? " Stadium" : "") + (duel == 1 ? " Duel" : "") + look;
#if UNITY_EDITOR
                if (!names.Add(name))
                    throw new InvalidOperationException($"Duplicate marker {name}");
#endif
                markers[slot++] = new ProfilerMarker(name);
            }

            int dense = 0;
            string[] populations = { "Muster512", "Muster2048" };
            string[] views = { "REF", "WIDE", "LINE" };
            foreach (string look in looks)
            foreach (string population in populations)
            foreach (string work in workloads)
            foreach (string view in views)
            {
                string name = $"CLAX Demo Begin {work} {view} {population}{look}";
#if UNITY_EDITOR
                if (!names.Add(name))
                    throw new InvalidOperationException($"Duplicate marker {name}");
#endif
                MusterStarts[dense++] = new ProfilerMarker(name);
            }
#if UNITY_EDITOR
            if (slot != 144 || dense != 72 || names.Count != 216)
                throw new InvalidOperationException("Incomplete scenario marker table.");
#endif
            return markers;
        }

        private static readonly ProfilerMarker End = new ProfilerMarker("CLAX Demo End");
        private static readonly ProfilerMarker Abort = new ProfilerMarker("CLAX Demo Abort");

        internal struct Selection
        {
            internal Workload Work;
            internal ArenaEnvironment Environment;
            internal ArenaShot Shot;
            internal Formation Movement;
            internal LightingLook Look;
            internal ComparisonRoute Route;
            internal MusterExperiment Experiment;
        }

        internal readonly struct Plan
        {
            internal readonly Formation Movement;
            internal bool Duel => Movement == Formation.Duel;
            internal bool Wave => Duel && Environment == ArenaEnvironment.Stadium && Work != Workload.Quiet;
            internal bool IsDense => IsMuster(Movement);
            internal readonly int Count, Score, LayoutRevision;
            internal readonly string View;
            internal string Venue => IsDense ? "OpenDeck" : Environment.ToString();
            internal readonly LightingLook Look;
            internal readonly long Number;
            internal readonly Workload Work;
            internal readonly ArenaEnvironment Environment;
            internal readonly ArenaShot Shot;
            internal readonly int Baked;
            internal readonly Operation Action;
            internal readonly ComparisonRoute Route;
            internal readonly MusterExperiment Experiment;

            internal string Crowd => Environment != ArenaEnvironment.Stadium ? "Off" :
                Wave ? "Wave" : "Static";

            internal Plan(long number, Selection selection, Operation action, int baked, int sourceCount = 32)
            {
                Number = number;
                Work = selection.Work;
                Environment = selection.Environment;
                Shot = selection.Shot;
                Movement = selection.Movement;
                Look = selection.Look;
                Action = action;
                Route = selection.Route;
                Experiment = selection.Experiment;
                Baked = baked;
                bool dense = IsMuster(selection.Movement);
                Count = Population(selection.Movement, sourceCount);
                Score = dense ? 1 : selection.Movement == Formation.Duel ? DuelScore.Revision : 0;
                LayoutRevision = dense ? 1 : 0;
                View = selection.Shot == ArenaShot.Arena ? (dense ? "LINE" : "ARN") :
                    selection.Shot == ArenaShot.Overview ? (dense ? "WIDE" : "OVR") : "REF";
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
            internal readonly long Pose;
            internal readonly Ages Authored;
            internal readonly Ages Field;
            internal readonly Ages Particles;

            internal bool Playback => Run.Number > 0 && Local >= 0 && Local < ArenaFieldEvents.EndTick &&
                (PhaseId == Phase.Preview || PhaseId == Phase.Warm || PhaseId == Phase.Window);

            internal bool Moves => Playback && Run.Duel;
            internal bool Musters => Playback && Run.IsDense;

            internal Sample(Plan run, int frame, Phase phase, long tick, int cycle, int local,
                Ages authored, long pose = -1)
            {
                Pose = pose;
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

            internal readonly GpuInstanceRenderer Owner;
            internal readonly long Generation, Ticket;
            internal readonly int PassIndex;
            internal readonly StoredGBuffer.ComparisonPass Comparison;

            internal Setup(StoredGBuffer.ComparisonPass pass, GpuInstanceRenderer owner, long ticket)
            {
                Comparison = pass;
                Owner = owner;
                Agents = owner.BenchmarkSettings;
                Generation = owner.ResourceGeneration;
                PassIndex = owner.GeometryIndex;
                Ticket = ticket;
                Width = pass.Width;
                Height = pass.Height;
                Capacity = 0;
                Field = pass.FieldFormat;
                Depth = pass.DepthFormat;
                _targetVersion = pass.TargetVersion;
                _fieldVersion = pass.FieldVersion;
                _bufferVersion = 0;
            }

            internal Setup(GpuInstanceRenderer owner, long ticket, RenderTexture depth, GraphicsFormat field,
                int capacity, int targetVersion, int fieldVersion, int bufferVersion)
            {
                Comparison = null;
                Owner = owner;
                Agents = owner?.BenchmarkSettings ?? default;
                Generation = owner?.ResourceGeneration ?? 0;
                PassIndex = owner?.GeometryIndex ?? -1;
                Ticket = ticket;
                Width = depth.width;
                Height = depth.height;
                Capacity = capacity;
                Field = field;
                Depth = depth.depthStencilFormat;
                _targetVersion = targetVersion;
                _fieldVersion = fieldVersion;
                _bufferVersion = bufferVersion;
            }

            internal Setup(Setup targets, GpuInstanceRenderer owner, long ticket)
            {
                Comparison = null;
                Owner = owner;
                Agents = owner.BenchmarkSettings;
                Generation = owner.ResourceGeneration;
                PassIndex = owner.GeometryIndex;
                Ticket = ticket;
                Width = targets.Width;
                Height = targets.Height;
                Capacity = targets.Capacity;
                Field = targets.Field;
                Depth = targets.Depth;
                _targetVersion = targets._targetVersion;
                _fieldVersion = targets._fieldVersion;
                _bufferVersion = targets._bufferVersion;
            }

            internal bool Matches(Setup other) =>
                ReferenceEquals(Comparison, other.Comparison) &&
                ReferenceEquals(Owner, other.Owner) && Generation == other.Generation &&
                PassIndex == other.PassIndex && Ticket == other.Ticket &&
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

            internal readonly StoredGBuffer Renderer;
            internal readonly string Completed, ComparisonIssue;

            internal Status(bool panel, bool running, Setup current, string blocked, string last,
                StoredGBuffer renderer, string completed, string issue)
            {
                Renderer = renderer;
                Completed = completed;
                ComparisonIssue = issue;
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
        private Setup _prepared, _latest, _expected, _frozen;
        private GpuInstanceRenderer _source, _smallRanks, _largeRanks;
        private ArenaDeckLease _deck;
        private bool _restricted;
        private Matrix4x4 _culling;
        private long _lastAnimation = -1;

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

        private readonly StoredGBuffer _stored;
        private GpuInstanceRenderer _comparisonAgents;
        private string _completed, _comparisonIssue;
        private long _poseBase, _firstMeasured, _lastMeasured, _lastMeasuredAnimation;
        private bool _timedLive;

        internal ArenaScenario(ArenaFieldEvents manual, StoredGBuffer stored)
        {
            _manual = manual;
            _stored = stored;
        }

        internal StoredGBuffer.ComparisonPass ActiveComparison => Running ? _expected.Comparison : null;
        internal bool Owns => _state != State.Manual;
        private bool Running => _state == State.Arming || _state == State.Playing;
        internal bool DuelActive => Running && _plan.Duel;
        private int _claimedFrame = -1;

        internal void Bind(GpuInstanceRenderer source) => _source = source;

        internal void DisposeRenderers()
        {
            _smallRanks?.Dispose();
            _largeRanks?.Dispose();
            _comparisonAgents?.Dispose();
            _comparisonAgents = null;
            _smallRanks = _largeRanks = null;
        }

        private GpuInstanceRenderer SelectOwner()
        {
            if (_plan.Route != ComparisonRoute.None)
                return _comparisonAgents ??= _source.CreateMuster(2048);
            if (!_plan.IsDense)
                return _source;
            if (_plan.Count == 512)
                return _smallRanks ??= _source.CreateMuster(512);
            if (_plan.Count == 2048)
                return _largeRanks ??= _source.CreateMuster(2048);
            throw new InvalidOperationException("Invalid Muster count");
        }

        internal bool ClaimCamera(Camera camera)
        {
            if (!Owns)
                return true;
            if (OtherCamera(camera))
                return false;
            if (_claimedFrame == Time.frameCount)
            {
                if (Running)
                    Fail("Duplicate camera submission");
                return false;
            }
            _claimedFrame = Time.frameCount;
            return true;
        }

        internal long Ticket => Running ? _plan.Number : 0;
        internal GpuInstanceRenderer ActiveOwner => Running ? _expected.Owner : _source;

        internal string FrameFault(Camera camera, long ticket, GpuInstanceRenderer owner, string blocked)
        {
            if (!Running || ticket <= 0 || ticket != Ticket || owner == null ||
                !ReferenceEquals(owner, _expected.Owner) || _claimedFrame != Time.frameCount)
                return "Scenario owner or plan changed";
            Setup required = _state == State.Arming ? _expected : _frozen;
            if (required.Generation != owner.ResourceGeneration || required.Agents.Count != _plan.Count ||
                !required.Agents.Matches(owner.BenchmarkSettings) || required.Agents.Ranks != _plan.IsDense)
                return "Renderer generation or settings changed";
            if ((_plan.Route != ComparisonRoute.None) != (required.Comparison != null))
                return "Comparison route changed";
            return blocked ?? CameraFault(camera) ?? owner.ScenarioFault(_plan.IsDense, required.PassIndex)
                ?? required.Comparison?.Fault(camera, _plan);
        }

        internal bool Staged(long ticket) => ticket == Ticket && Candidate.HasValue &&
            Candidate.Value.Run.Number == ticket && _prepared.Ticket == ticket;

        internal Sample? Candidate => _candidate.HasValue && _candidate.Value.Frame == Time.frameCount
            ? _candidate : null;
        internal bool AcceptsManual(Camera camera) => !Owns && camera == _target &&
            _confirmed >= 0 && _confirmed >= Time.frameCount - 1 && _fault == null;
        internal bool OtherCamera(Camera camera) => Owns && (!_target || camera != _target);

        private string CameraFault(Camera camera)
        {
            if ((_timedLive || _plan.Route != ComparisonRoute.None) && Time.timeScale != 1f)
                return "Time scale must remain 1";
            if (!camera || camera != _target || !camera.isActiveAndEnabled)
                return "Camera unavailable";
            if (!_presets || !_presets.isActiveAndEnabled || _presets.CurrentShot != _plan.Shot ||
                !_presets.OwnsView(_plan.Number) || camera.gameObject.scene != _scene || !_scene.isLoaded ||
                _venue == null || _presets.Stadium != _venue)
                return "Camera or venue owner changed";
            if (camera.pixelWidth != _expected.Width || camera.pixelHeight != _expected.Height)
                return "Size changed";
            if (camera.cullingMask != _mask || !camera.worldToCameraMatrix.Equals(_view) ||
                !camera.projectionMatrix.Equals(_projection) || !camera.cullingMatrix.Equals(_culling))
                return "View or projection changed";
            if (_plan.IsDense && (_deck == null || _deck != _presets.OriginalDeck ||
                !_deck.Matches(true) || (_mask & _deck.LayerBit) == 0))
                return "Expanded deck changed";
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
                if (failure == null && Time.realtimeSinceStartupAsDouble - _armedAt >= 2.0)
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
            return new Status(_state == State.Panel, Running, _latest, unavailable, _last,
                _stored, _completed, _comparisonIssue);
        }

        private string SelectionBlock(DiagnosticCameraPresets presets, Selection selection, string duelBlock)
        {
        if (selection.Experiment != MusterExperiment.None)
        {
            if (selection.Experiment != MusterExperiment.Split &&
                selection.Experiment != MusterExperiment.Fused)
                return "Unknown Muster experiment";
            if (selection.Route != ComparisonRoute.NF)
                return "Muster experiments require Native Full";
        }
            if (selection.Route != ComparisonRoute.None)
            {
                if (!ArenaComparison.Fixed(selection))
                    return "Comparison workload changed";
                if (!ArenaComparison.Enabled)
                    return "Comparison playback disabled";
                if (ArenaComparison.Compact(selection.Route) && !ArenaComparison.CompactEnabled)
                    return "Compact playback disabled";
                if (Time.timeScale != 1f || _latest.Agents.Tick != -1)
                    return "Use time scale 1 and live animation";
                string issue = _stored.ComparisonBlock(selection.Route);
                if (issue != null)
                    return issue;
            }
            if (!presets || !presets.isActiveAndEnabled || presets.ConsumeToggle != null)
                return "Camera owner unavailable";
            if ((uint)selection.Work > (uint)Workload.Burst || (uint)selection.Shot > (uint)ArenaShot.Arena ||
                (uint)selection.Environment > (uint)ArenaEnvironment.Stadium ||
                Population(selection.Movement, _latest.Agents.Count) <= 0)
                return "Choose a valid workload, venue, movement and shot";
            if (IsMuster(selection.Movement))
            {
                if (selection.Environment != ArenaEnvironment.Classic)
                    return "Muster requires the open deck";
                var deck = presets.OriginalDeck;
                if (deck == null || !deck.Matches(false) || (deck.LayerBit & _target.cullingMask) == 0)
                    return "Original Arena Deck unavailable";
                int count = Population(selection.Movement, 32);
                string reason = _source.MusterBlock(count) ??
                    (selection.Route != ComparisonRoute.None ? _comparisonAgents :
                        count == 512 ? _smallRanks : _largeRanks)?.BenchmarkFailure;
                if (reason != null)
                    return reason;
            }
            if (!ArenaLightingScore.Valid(selection.Look))
                return "Choose a valid lighting look";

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
            if (Running || !_target || _target != camera || _confirmed < 0 || _confirmed < frame - 1 ||
                _source == null || !ReferenceEquals(_latest.Owner, _source) || _latest.Ticket != 0 ||
                _latest.Generation != _source.ResourceGeneration)
                return "Awaiting camera submission";
            if (_latest.Width != camera.pixelWidth || _latest.Height != camera.pixelHeight)
                return "Awaiting new size";
            if (_latest.Agents.Count <= 0 || string.IsNullOrEmpty(_pass) || _pass == "None")
                return "Agent draw unavailable";
            return null;
        }

        private void Hold(bool panel)
        {
            _deck?.Restore();
            _deck = null;
            _venue?.Hide();
            if (_presets)
                _presets.ReleaseView(_plan.Number);
            _prepared = _expected = _frozen = default;
            _pass = _armedPass = null;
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
            Operation action = timed ? Operation.Run :
                selection.Route == ComparisonRoute.None ? Operation.Preview : Operation.Inspect;
            _plan = new Plan(++s_sequence, selection, action,
                baked, _latest.Agents.Count);
            _id = $"{_plan.Venue}-{_plan.Work}-{_plan.View}-{_plan.Movement}-R{_plan.Number:D3}";
            _expected = _frozen = _prepared = default;
            _restricted = false;
            _armedPass = null;
            _lastTime = now;
            _lastAnimation = -1;
            _last = null;
            _started = false;
            _cycle = _beginFrame = _confirmed = -1;
            _lastTick = _firstAnimation = -1;
            _firstMeasured = _lastMeasured = _lastMeasuredAnimation = _poseBase = -1;
            _timedLive = timed && _latest.Agents.Rigid && _latest.Agents.Tick == -1;
            if (_plan.Route != ComparisonRoute.None)
                _comparisonIssue = null;
            _state = State.Arming;
            string failure;
            try
            {
                failure = PrepareRun(camera);
            }
            catch (Exception error)
            {
                failure = error.Message;
            }

            if (failure != null)
                Fail(failure);
            else
                _armedAt = Time.realtimeSinceStartupAsDouble;
        }

        private string PrepareRun(Camera camera)
        {
            if ((_timedLive || _plan.Route != ComparisonRoute.None) && Time.timeScale != 1f)
                return "Use time scale 1";
            if (!_plan.IsDense && _plan.Count != _latest.Agents.Count)
                return "Unexpected source count";
            if (_plan.IsDense && _plan.Action == Operation.Run && _latest.Agents.Tick != -1)
                return "Use live animation for timed Muster";

            GpuInstanceRenderer owner = SelectOwner();
            var intended = _latest.Agents;
            intended.Count = _plan.Count;
            intended.Ranks = _plan.IsDense;
            string reason = owner.PrepareScenario(intended, _plan.IsDense);
            if (reason != null)
                return reason;
            if (_plan.Experiment == MusterExperiment.Fused)
            {
                reason = owner.PrepareFusedMuster();
                if (reason != null)
                    return reason;
            }
            _expected = new Setup(_latest, owner, _plan.Number);
            _mask = camera.cullingMask;
            _scene = camera.gameObject.scene;

            reason = _venue.Apply(_plan.Environment);
            if (reason != null)
                return reason;
            if (_plan.IsDense)
            {
                var deck = _presets.OriginalDeck;
                if (deck == null || !deck.CanAcquire(camera))
                    return "Check original Arena Deck and camera mask";
                _deck = deck;
                _deck.Expand();
            }
            reason = _presets.AcquireView(_plan);
            if (reason != null)
                return reason;
            _view = camera.worldToCameraMatrix;
            _projection = camera.projectionMatrix;
            _culling = camera.cullingMatrix;
            reason = CameraFault(camera);
            if (reason != null)
                return reason;
            if (_plan.View == "WIDE" && !owner.CoversWide(camera, true))
            {
                if (_plan.Action == Operation.Run || _plan.Route != ComparisonRoute.None)
                    return "Wide clips Muster. Use a wider aspect";
                _restricted = true;
                Debug.LogWarning($"[CLAX][Demo] ID={_id} Restricted Wide preview");
            }
            if (_plan.Route != ComparisonRoute.None)
            {
                _poseBase = owner.NextComparisonBase();
                var pass = _stored.OpenComparison(camera, _plan, owner, _latest);
                _expected = new Setup(pass, owner, _plan.Number);
            }
            return null;
        }

        internal void Stage(Camera camera, Setup setup, string blocked)
        {
            _prepared = setup;
            if (!Owns)
                return;

            int frame = Time.frameCount;
            if (_candidate.HasValue && _candidate.Value.Frame == frame)
            {
                Fail("Duplicate staged frame");
                return;
            }

            double now = Time.unscaledTimeAsDouble;
            bool active = Running;
            Watch(camera, frame, now, blocked);
            if (active && !Running)
                return;
            if (Running && !(_state == State.Arming ? _expected : _frozen).Matches(setup))
            {
                Fail("Targets, owner or settings changed");
                return;
            }

            _candidateTime = now;
            if (_state == State.Panel || _state == State.Arming)
            {
                Phase phase = _state == State.Panel ? Phase.Hold : Phase.Arm;
                _candidate = new Sample(_plan, frame, phase, -1, -1, -1, Idle,
                    phase == Phase.Arm ? _poseBase : -1);
                return;
            }

            if (_plan.Action == Operation.Inspect)
            {
                _candidate = new Sample(_plan, frame, Phase.Preview, 311, 1, 131,
                    ArenaFieldEvents.ReplayAt(131), checked(_poseBase + 82L));
                return;
            }

            double ticks = _started ? Math.Floor((now - _origin) * ArenaFieldEvents.Rate) : 0.0;
            if (!Finite(ticks) || ticks < 0.0 || ticks >= long.MaxValue)
            {
                Fail("Tick outside clock range");
                return;
            }

            Sample next = Map(_plan, frame, (long)ticks);
            if (next.PhaseId == Phase.Close)
            {
                bool timed = _plan.Action == Operation.Run;
                if (_cycle != (timed ? Cycles : 0) || (timed && _beginFrame < 0))
                {
                    Fail("Incomplete cycle coverage");
                    return;
                }
            }
            else if (next.Cycle < _cycle || next.Cycle > _cycle + 1)
            {
                Fail("Skipped cycle");
                return;
            }

            if (_plan.Route != ComparisonRoute.None)
            {
                long pose = next.PhaseId == Phase.Close ? _lastAnimation :
                    checked(_poseBase + 8L * next.Tick / 30L);
                next = new Sample(_plan, frame, next.PhaseId, next.Tick, next.Cycle, next.Local,
                    next.Authored, pose);
            }
            _candidate = next;
        }

        internal void Confirm(Camera camera, Setup actual, string pass, long animationTick, string blocked)
        {
            int frame = Time.frameCount;
            if (_confirmed == frame && _target == camera)
            {
                if (Running)
                    Fail("Duplicate submission");
                return;
            }

            if (Running)
            {
                string failure = FrameFault(camera, actual.Ticket, actual.Owner, blocked);
                bool arm = _state == State.Arming;
                Setup required = arm ? _expected : _frozen;
                if (failure == null && (!Staged(actual.Ticket) || !_prepared.Matches(actual) ||
                    !required.Matches(actual) || (_candidate.Value.PhaseId == Phase.Arm) != arm ||
                    pass != (arm ? actual.Owner.GeometryPass : _armedPass) || animationTick < 0 ||
                    animationTick < _lastAnimation ||
                    (required.Comparison != null && animationTick != _candidate.Value.Pose)))
                    failure = "Unverified scenario submission";
                if (failure == null && arm && Time.realtimeSinceStartupAsDouble - _armedAt >= 2.0)
                    failure = "Late arming submission";
                if (failure != null)
                {
                    Fail(failure);
                    return;
                }
                _lastAnimation = animationTick;
            }
            else if (actual.Ticket != 0 || !ReferenceEquals(actual.Owner, _source))
            {
                Fail("Stale submission");
                return;
            }

            _target = camera;
            _latest = actual;
            _pass = pass;
            _confirmed = frame;
            _fault = blocked;
            if (!Running)
                return;

            Sample sample = _candidate.Value;
            _lastTime = _candidateTime;
            if (sample.PhaseId == Phase.Arm)
            {
                _frozen = actual;
                _armedPass = pass;
                _state = State.Playing;
                LogConfiguration();
                return;
            }

            if (sample.PhaseId == Phase.Close)
            {
                if (_timedLive && (_firstAnimation < 0 || _lastMeasuredAnimation <= _firstAnimation))
                {
                    Fail("Live pose clock stalled in measured window");
                    return;
                }
                if (_beginFrame >= 0)
                    Mark(End);
                Stop("Complete", null, true);

                return;
            }

            if (!_started)
            {
                _origin = _candidateTime;
                _started = true;
            }
            _cycle = sample.Cycle;
            _lastTick = sample.Tick;
            if (sample.PhaseId == Phase.Window)
            {
                if (_firstMeasured < 0)
                    _firstMeasured = sample.Tick;
                _lastMeasured = sample.Tick;
                _lastMeasuredAnimation = animationTick;
            }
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
        if (_plan.Experiment == MusterExperiment.Split)
            return SplitStart;
        if (_plan.Experiment == MusterExperiment.Fused)
            return FusedStart;

            if (_plan.Route != ComparisonRoute.None)
                return ComparisonStarts[(int)_plan.Route - 1];
            int venue = _plan.Environment == ArenaEnvironment.Stadium ? 9 : 0;
            int shot = _plan.Shot == ArenaShot.Arena ? 2 : _plan.Shot == ArenaShot.Overview ? 1 : 0;
            if (_plan.IsDense)
            {
                int population = _plan.Count == 2048 ? 9 : 0;
                return MusterStarts[18 * (int)_plan.Look + population + 3 * (int)_plan.Work + shot];
            }
            int movement = _plan.Duel ? 18 : 0;
            return Starts[36 * (int)_plan.Look + movement + venue + 3 * (int)_plan.Work + shot];
        }

        private static void Mark(ProfilerMarker marker)
        {
            marker.Begin();
            marker.End();
        }

        private static string Number(long n) =>
            n < 0 ? "NA" : n.ToString(CultureInfo.InvariantCulture);

        private string Configuration()
        {
            string request = $"ID={_id} Action={_plan.Action} Mode=13 Workload={_plan.Work} " +
                $"Camera={_plan.View} Environment={_plan.Venue} Movement={_plan.Movement} Score={_plan.Score} " +
                $"MovementRevision={_plan.Score} LayoutRevision={_plan.LayoutRevision} " +
                $"Lighting={_plan.Look} LightingRevision={ArenaLightingScore.Revision} " +
                $"Crowd={_plan.Crowd} BakedSpectators={_plan.Baked} Requested={_plan.Count} ";
            if (_plan.Route != ComparisonRoute.None)
            {
                if (_plan.Experiment != MusterExperiment.None)
                    request += $"Experiment={_plan.Experiment} ";
                request += $"Selected={_plan.Route} PoseBase={Number(_poseBase)} " +
                    (_plan.Action == Operation.Inspect ? "Held=311/1/131/82 " : "Live=8Hz ");
                request += _armedPass == null ? "Executed=Unavailable " : _frozen.Comparison.Describe() + " ";
            }
            if (_armedPass == null)
                return request + "Submitted=Unavailable";

            var a = _frozen.Agents;
            return request + $"Submitted={a.Count} Visible={(a.Culling ? "GPU" : "Fixed")} {a.LayoutInfo} " +
                $"Generation={_frozen.Generation} Pass={_armedPass} PassIndex={_frozen.PassIndex} " +
                $"Size={_frozen.Width}x{_frozen.Height} Restricted={_restricted} " +
                $"Culling={a.Culling} Motion={a.Motion} Rigid={a.Rigid} Pulses={a.Pulses} " +
                $"Override={a.Tick} Capacity={_frozen.Capacity} Field={_frozen.Field} Depth={_frozen.Depth}";
        }

        private void LogConfiguration() => Debug.Log($"[CLAX][Demo] {Configuration()}");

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
            if (_restricted)
                detail += " (restricted Wide)";
            _last = $"{_plan.Venue} | {_plan.Work} | {_plan.View} | {_plan.Movement} | " +
                $"{ArenaLightingScore.Label(_plan.Look)} | {detail}";
            if (_plan.Route != ComparisonRoute.None)
            {
                string choice = _plan.Experiment == MusterExperiment.None
                    ? _plan.Route.ToString()
                    : $"6C {_plan.Experiment} {_plan.Route}";
                if (complete)
                    _completed = $"{choice} | {_id} | {detail}";
                else if (result == "Invalid" || reason != "operator")
                    _comparisonIssue = $"{choice} | {detail}";
            }
            string measured = $"FirstMeasured={Number(_firstMeasured)} LastMeasured={Number(_lastMeasured)} " +
                $"LastMeasuredAnimation={Number(_lastMeasuredAnimation)} ";
            if (_plan.Route != ComparisonRoute.None)
                measured += $"FirstRelative={Relative(_firstAnimation)} LastRelative={Relative(_lastMeasuredAnimation)} ";
            Debug.Log($"[CLAX][Demo] {Configuration()} Result={result} Reason={reason ?? "None"} " +
                measured + $"LastAnimationTick={Number(_lastAnimation)} " +
                $"BeginFrame={Number(_beginFrame)} EndFrame={Number(complete && !preview ? Time.frameCount : -1)} " +
                $"WindowSeconds={window} ElapsedSeconds={seconds} LastTick={Number(_lastTick)} " +
                $"FirstAnimationTick={Number(_firstAnimation)} LastCycle={Number(_cycle)}");
            Hold(true);
        }

        private string Relative(long pose) =>
            pose < 0 || _poseBase < 0 ? "NA" : Number(pose - _poseBase);
    }
}
#endif