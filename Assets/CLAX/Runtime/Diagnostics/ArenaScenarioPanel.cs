#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;
using Request = CLAX.Rendering.ArenaScenario.Request;
using Status = CLAX.Rendering.ArenaScenario.Status;
using Workload = CLAX.Rendering.ArenaScenario.Workload;
using Formation = CLAX.Rendering.ArenaScenario.Formation;

namespace CLAX.Rendering
{
    internal enum ArenaButton
    {
        None, Quiet, Field, Burst, Classic, Stadium, ClassicMotion, Duel,
        Reference, Overview, Arena, ClassicLight, Foundry, Moonlit, FinalRound,
        Manual, Preview, Run, Muster512, Muster2048, Compare, SF, SC, NF, NC, Split, Fused
    }

    internal readonly struct ArenaLayout
    {
        private readonly Rect _safe;
        private readonly int _width, _height;
        private readonly float _x, _y;
        internal readonly float Scale;

        internal ArenaLayout(Rect safe, int width, int height)
        {
            _safe = safe;
            _width = width;
            _height = height;
            Scale = Mathf.Min(safe.width / 2048f, safe.height / 970f);
            _x = safe.center.x - 1024f * Scale;
            _y = height - safe.center.y - 485f * Scale;
        }

        internal static ArenaLayout Current => new ArenaLayout(Screen.safeArea, Screen.width, Screen.height);
        internal bool Valid => Scale > 0f && _width == Screen.width && _height == Screen.height &&
            _safe.Equals(Screen.safeArea);

        internal Rect Box(float x, float y, float w, float h) =>
            new Rect(_x + x * Scale, _y + y * Scale, w * Scale, h * Scale);

        private static readonly ArenaButton[] Buttons =
        {
            ArenaButton.Compare,
            ArenaButton.Quiet, ArenaButton.Field, ArenaButton.Burst,
            ArenaButton.Classic, ArenaButton.Stadium, ArenaButton.ClassicMotion, ArenaButton.Duel,
            ArenaButton.Muster512, ArenaButton.Muster2048,
            ArenaButton.Reference, ArenaButton.Overview, ArenaButton.Arena,
            ArenaButton.ClassicLight, ArenaButton.Foundry, ArenaButton.Moonlit, ArenaButton.FinalRound,
            ArenaButton.Manual, ArenaButton.Preview, ArenaButton.Run
        };

        private static readonly ArenaButton[] ComparisonButtons =
        {
            ArenaButton.SF, ArenaButton.SC, ArenaButton.NF, ArenaButton.NC,
            ArenaButton.Split, ArenaButton.Fused,
            ArenaButton.Manual, ArenaButton.Preview, ArenaButton.Run
        };

        internal static ComparisonRoute Route(ArenaButton button) => button switch
        {
            ArenaButton.SF => ComparisonRoute.SF,
            ArenaButton.SC => ComparisonRoute.SC,
            ArenaButton.NF => ComparisonRoute.NF,
            ArenaButton.NC => ComparisonRoute.NC,
            ArenaButton.Split => ComparisonRoute.NF,
            ArenaButton.Fused => ComparisonRoute.NF,
            _ => ComparisonRoute.None
        };

        private static bool StartsPlayback(ArenaButton b) =>
            b == ArenaButton.Preview || b == ArenaButton.Run;

        internal static bool Action(ArenaButton b) =>
            b == ArenaButton.Manual || StartsPlayback(b);

        internal static bool Enabled(ArenaButton b, Status status, bool muster, bool compare)
        {
            if (b == ArenaButton.None)
                return false;
            if (Action(b))
                return !StartsPlayback(b) || status.Ready;
        
            ComparisonRoute route = Route(b);
            if (!compare)
                return route == ComparisonRoute.None && (!muster || b != ArenaButton.Stadium);
        
            if (!ArenaComparison.Enabled && (b == ArenaButton.Split || b == ArenaButton.Fused))
                return false;
            return route != ComparisonRoute.None && status.Renderer != null &&
                status.Renderer.ComparisonBlock(route) == null;
        }

        internal Rect Bounds(ArenaButton button) => button switch
        {
            ArenaButton.Compare => Box(1030, 0, 334, 76),
            ArenaButton.Split => Box(1340, 90, 300, 90),
            ArenaButton.Fused => Box(1662, 90, 300, 90),
            ArenaButton.SF => Box(86, 222, 926, 166),
            ArenaButton.SC => Box(1036, 222, 926, 166),
            ArenaButton.NF => Box(86, 410, 926, 166),
            ArenaButton.NC => Box(1036, 410, 926, 166),
            ArenaButton.Quiet => Box(86, 116, 608, 114),
            ArenaButton.Field => Box(720, 116, 608, 114),
            ArenaButton.Burst => Box(1354, 116, 608, 114),
            ArenaButton.Classic => Box(86, 268, 296, 92),
            ArenaButton.Stadium => Box(402, 268, 296, 92),
            ArenaButton.ClassicMotion => Box(718, 268, 296, 92),
            ArenaButton.Duel => Box(1034, 268, 296, 92),
            ArenaButton.Muster512 => Box(1350, 268, 296, 92),
            ArenaButton.Muster2048 => Box(1666, 268, 296, 92),
            ArenaButton.Reference => Box(86, 398, 608, 92),
            ArenaButton.Overview => Box(720, 398, 608, 92),
            ArenaButton.Arena => Box(1354, 398, 608, 92),
            ArenaButton.ClassicLight => Box(86, 528, 452, 92),
            ArenaButton.Foundry => Box(559, 528, 452, 92),
            ArenaButton.Moonlit => Box(1037, 528, 452, 92),
            ArenaButton.FinalRound => Box(1510, 528, 452, 92),
            ArenaButton.Manual => Box(86, 744, 608, 140),
            ArenaButton.Preview => Box(720, 744, 608, 140),
            ArenaButton.Run => Box(1354, 744, 608, 140),
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        };

        internal ArenaButton Hit(Vector2 position, Status status, bool muster, bool compare)
        {
            if (!Valid)
                return ArenaButton.None;
            position.y = _height - position.y;
            foreach (var b in compare ? ComparisonButtons : Buttons)
                if (Enabled(b, status, muster, compare) && Bounds(b).Contains(position))
                    return b;
            return ArenaButton.None;
        }

        internal static bool Corner(Vector2 position)
        {
            Rect area = Screen.safeArea;
            float side = Mathf.Min(area.width, area.height) * 0.1f;
            return side > 0f && position.x >= area.xMin && position.x <= area.xMin + side &&
                position.y >= area.yMax - side && position.y <= area.yMax;
        }
    }

    internal sealed class ArenaScenarioControls : IDisposable
    {
        private readonly DiagnosticCameraPresets _owner;
        private readonly Camera _camera;
        private ArenaScenarioPanel _panel;
        private InputAction _motion;
        private InputAction _contacts;
        private Status _status;
        internal StadiumView Stadium { get; private set; }
        private ArenaScenario.Selection _pending;
        private bool _compare;
        private ArenaScenario.Selection _comparison = ArenaComparison.Selection(ComparisonRoute.SF);
        private ArenaScenario.Selection Current => _compare ? _comparison : _pending;
        private bool _shortcut, _drain;
        private ArenaEnvironment _smallVenue;
        private bool Dense => ArenaScenario.IsMuster(_pending.Movement);
        private int _lockedFrame;
        private InputDevice _device;
        private int _finger;
        private ArenaLayout _layout;
        private ArenaButton _down;

        private static bool TogglePressed => Keyboard.current != null &&
            Keyboard.current.f8Key.wasPressedThisFrame;

        internal bool Captures => _status.Owns || _shortcut || _drain || _device != null ||
            (_status.Ready && TogglePressed);

        internal ArenaScenarioControls(DiagnosticCameraPresets owner, Camera camera)
        {
            _owner = owner;
            _camera = camera;
            try
            {
                Stadium = new StadiumView(camera);
                Stadium.Hide();
                _panel = owner.gameObject.AddComponent<ArenaScenarioPanel>();
                _panel.hideFlags = HideFlags.DontSave;
                _panel.enabled = false;
                _motion = new InputAction("Arena pointer motion", InputActionType.PassThrough);
                _motion.AddBinding("<Mouse>/position");
                _motion.AddBinding("<Touchscreen>/primaryTouch/position");
                _motion.performed += Moved;
                _contacts = new InputAction("Arena contacts", InputActionType.PassThrough);
                _contacts.AddBinding("<Touchscreen>/touch*/press");
                _contacts.AddBinding("<Mouse>/leftButton");
                _contacts.performed += Contact;
                SceneManager.activeSceneChanged += SceneChanged;
#if UNITY_EDITOR
                UnityEditor.EditorApplication.pauseStateChanged += EditorPause;
#endif
                Drain();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private Status Send(Request request, string reason = null)
        {
            if (RenderPipelineManager.currentPipeline is ClaxRenderPipeline live &&
                live.ScenarioControl(_camera, _owner, request, Current, reason, out Status result))
                return result;
            return default;
        }

        private void SceneChanged(Scene from, Scene to) => Suspend("scene changed", true);

#if UNITY_EDITOR
        private void EditorPause(UnityEditor.PauseState state)
        {
            if (state == UnityEditor.PauseState.Paused)
                Suspend("Editor paused", false);
        }
#endif

        internal void Suspend(string reason, bool detach)
        {
            Drain();
            try
            {
                _status = Send(detach ? Request.Detach : Request.Interrupt, reason);
            }
            finally
            {
                Stadium?.Hide();
                Show(false);
            }
        }

        public void Dispose()
        {
            SceneManager.activeSceneChanged -= SceneChanged;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.pauseStateChanged -= EditorPause;
#endif
            Suspend("controls disabled", true);
            if (_motion != null)
            {
                _motion.performed -= Moved;
                _motion.Dispose();
            }
            if (_contacts != null)
            {
                _contacts.performed -= Contact;
                _contacts.Dispose();
            }
            if (_panel)
                UnityEngine.Object.Destroy(_panel);
        }

        private void Show(bool show)
        {
            if (!_panel || _panel.enabled == show)
                return;
            _panel.enabled = show;
            if (show)
            {
                _motion.Enable();
                _contacts.Enable();
            }
            else
            {
                _motion.Disable();
                _contacts.Disable();
            }
        }

        private void Drain()
        {
            _shortcut = false;
            _device = null;
            _down = ArenaButton.None;
            _drain = true;
            _lockedFrame = Time.frameCount;
        }

        private static bool Held()
        {
            var devices = InputSystem.devices;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is Keyboard keys && keys.anyKey.isPressed)
                    return true;
                if (devices[i] is Mouse mouse && (mouse.leftButton.isPressed ||
                    mouse.rightButton.isPressed || mouse.middleButton.isPressed))
                    return true;
                if (devices[i] is Touchscreen screen)
                    for (int j = 0; j < screen.touches.Count; j++)
                        if (screen.touches[j].press.isPressed)
                            return true;
            }
            return false;
        }

        internal bool Consume(InputAction.CallbackContext context)
        {
            if (_drain || _shortcut || TogglePressed || Time.frameCount == _lockedFrame)
                return true;
            if (context.control.device is Touchscreen screen)
            {
                var touch = screen.primaryTouch;
                if (context.control != touch.press || touch.phase.ReadValue() != TouchPhase.Began)
                    return true;
                Vector2 point = touch.position.ReadValue();
                if (ArenaLayout.Corner(point))
                {
                    if (_status.Owns || _status.Ready)
                        _shortcut = true;
                    return true;
                }
                if (_status.Panel && _panel && _panel.enabled)
                    Down(screen, point, touch.touchId.ReadValue());
            }
            return _status.Owns;
        }

        private void Down(InputDevice device, Vector2 point, int finger)
        {
            if (device is Touchscreen && _device is Mouse)
                _device = null;
            if (_device != null || !_panel.Layout.Valid)
            {
                Drain();
                return;
            }
            _layout = _panel.Layout;
            _device = device;
            _finger = finger;
            _down = _layout.Hit(point, _status, Dense, _compare);
            if (_down == ArenaButton.None)
                Drain();
        }

        private void Moved(InputAction.CallbackContext context)
        {
            if (_device != null && context.control.device == _device &&
                _layout.Hit(context.ReadValue<Vector2>(), _status, Dense, _compare) != _down)
                Drain();
        }

        private void Contact(InputAction.CallbackContext context)
        {
            if (_drain || _shortcut || !_status.Panel || !_panel || !_panel.enabled)
                return;
            if (context.control.device is Mouse mouse)
            {
                if (mouse.leftButton.isPressed && _device == null)
                    Down(mouse, mouse.position.ReadValue(), 0);
                return;
            }
            if (!(context.control.parent is TouchControl touch))
                return;

            var screen = (Touchscreen)context.control.device;
            if (!touch.press.isPressed)
            {
                if (_device == screen && touch.phase.ReadValue() == TouchPhase.Canceled)
                    Drain();
                return;
            }

            if (_device is Touchscreen && (_device != screen || _finger != touch.touchId.ReadValue()))
                Drain();

            int pressed = 0;
            for (int i = 0; i < screen.touches.Count; i++)
                if (screen.touches[i].press.isPressed && ++pressed > 1)
                {
                    Drain();
                    return;
                }
        }

        private ArenaButton Released()
        {
            if (_device == null)
                return ArenaButton.None;

            Vector2 point;
            bool released;
            if (!_device.added || !_layout.Valid)
            {
                Drain();
                return ArenaButton.None;
            }
            if (_device is Touchscreen screen)
            {
                var touch = screen.primaryTouch;
                point = touch.position.ReadValue();
                released = !touch.press.isPressed;
                if (touch.touchId.ReadValue() != _finger ||
                    (released && touch.phase.ReadValue() != TouchPhase.Ended))
                {
                    Drain();
                    return ArenaButton.None;
                }
            }
            else
            {
                var pointer = (Mouse)_device;
                point = pointer.position.ReadValue();
                released = !pointer.leftButton.isPressed && pointer.leftButton.wasReleasedThisFrame;
                if (!released && !pointer.leftButton.isPressed)
                {
                    Drain();
                    return ArenaButton.None;
                }
            }

            if (_layout.Hit(point, _status, Dense, _compare) != _down)
            {
                Drain();
                return ArenaButton.None;
            }
            if (!released)
                return ArenaButton.None;

            ArenaButton command = _down;
            Drain();
            if (Held())
                return ArenaButton.None;
            _drain = false;
            return command;
        }

        private void Choose(Formation next)
        {
            if (!Dense)
                _smallVenue = _pending.Environment;
            _pending.Movement = next;
            _pending.Environment = Dense ? ArenaEnvironment.Classic : _smallVenue;
        }

        private void Apply(ArenaButton button)
        {
            if (!ArenaLayout.Enabled(button, _status, Dense, _compare))
                return;
            if (button == ArenaButton.Compare || (_compare && button == ArenaButton.Manual))
            {
                _compare = button == ArenaButton.Compare;
                Drain();
                _status = Send(Request.Poll);
                return;
            }
            if (_compare && !ArenaLayout.Action(button))
            {
                _comparison = ArenaComparison.Selection(ArenaLayout.Route(button));
                _comparison.Experiment = button switch
                {
                    ArenaButton.Split => MusterExperiment.Split,
                    ArenaButton.Fused => MusterExperiment.Fused,
                    _ => MusterExperiment.None
                };
                _status = Send(Request.Poll);
                return;
            }
            switch (button)
            {
                case ArenaButton.Quiet: _pending.Work = Workload.Quiet; break;
                case ArenaButton.Field: _pending.Work = Workload.Field; break;
                case ArenaButton.Burst: _pending.Work = Workload.Burst; break;
                case ArenaButton.Classic: _pending.Environment = ArenaEnvironment.Classic; break;
                case ArenaButton.Stadium: _pending.Environment = ArenaEnvironment.Stadium; break;
                case ArenaButton.ClassicMotion: Choose(Formation.Classic); break;
                case ArenaButton.Duel: Choose(Formation.Duel); break;
                case ArenaButton.Muster512: Choose(Formation.Muster512); break;
                case ArenaButton.Muster2048: Choose(Formation.Muster2048); break;
                case ArenaButton.Reference: _pending.Shot = ArenaShot.Reference; break;
                case ArenaButton.Overview: _pending.Shot = ArenaShot.Overview; break;
                case ArenaButton.Arena: _pending.Shot = ArenaShot.Arena; break;
                case ArenaButton.ClassicLight: _pending.Look = LightingLook.Classic; break;
                case ArenaButton.Foundry: _pending.Look = LightingLook.Foundry; break;
                case ArenaButton.Moonlit: _pending.Look = LightingLook.Moonlit; break;
                case ArenaButton.FinalRound: _pending.Look = LightingLook.FinalRound; break;
                case ArenaButton.Manual: _status = Send(Request.Manual); return;
                case ArenaButton.Preview:
                case ArenaButton.Run:
                    Stadium = new StadiumView(_camera);
                    _status = Send(button == ArenaButton.Run ? Request.Run : Request.Preview);
                    return;
                default: return;
            }
            _status = Send(Request.Poll);
        }

        internal void Tick()
        {
            Status previous = _status;
            _status = Send(Request.Poll);
            if (previous.Owns != _status.Owns || previous.Running != _status.Running)
                Drain();

            if (_drain)
            {
                if (Time.frameCount != _lockedFrame && !Held())
                    _drain = false;
            }
            else if (_shortcut || TogglePressed)
            {
                Drain();
                if (_status.Running)
                    _status = Send(Request.Cancel);
                else if (_status.Panel)
                {
                    _compare = false;
                    _status = Send(Request.Manual);
                }
                else if (_status.Ready)
                {
                    _compare = false;
                    _smallVenue = ArenaEnvironment.Classic;
                    _pending = new ArenaScenario.Selection
                    {
                        Work = Workload.Burst,
                        Environment = ArenaEnvironment.Classic,
                        Movement = Formation.Classic,
                        Look = LightingLook.Classic,
                        Shot = _owner.CurrentShot
                    };
                    Stadium = new StadiumView(_camera);
                    Stadium.Hide();
                    _status = Send(Request.Open);
                }
            }
            else if (_status.Panel && _panel && _panel.enabled)
            {
                Apply(Released());
            }

            if (!_status.Running)
            {
                Stadium.Hide();
                if (_status.Owns && previous.Running)
                    _status = Send(Request.Poll);
            }
            if (previous.Running != _status.Running || previous.Owns != _status.Owns)
                Drain();
            Show(_status.Panel);
            if (_status.Panel && _panel)
                _panel.Display(_status, Current, Stadium.Baked);
        }
    }

    public sealed class ArenaScenarioPanel : MonoBehaviour
    {
        private static readonly Color Ink = new Color32(10, 20, 29, 255);
        private static readonly Color Card = new Color32(23, 39, 54, 255);
        private static readonly Color Action = new Color32(33, 52, 69, 255);
        private static readonly Color Edge = new Color32(39, 60, 75, 255);
        private static readonly Color Selected = new Color32(17, 53, 55, 255);
        private static readonly Color Mint = new Color32(102, 221, 209, 255);
        private static readonly Color White = new Color32(242, 247, 251, 255);
        private static readonly Color Muted = new Color32(175, 193, 207, 255);
        private static readonly Color Warning = new Color32(255, 193, 125, 255);
        private GUIStyle _label;
        private Status _status;
        private ArenaScenario.Selection _pending;
        private int _baked;
        private string _size, _agents, _animation, _spectators;
        internal ArenaLayout Layout { get; private set; }

        internal void Display(Status status, ArenaScenario.Selection pending, int baked)
        {
            var info = status.Current;
            if (_agents == null || !_status.Current.Matches(info) || pending.Movement != _pending.Movement)
            {
                var a = info.Agents;
                _size = $"{info.Width} x {info.Height}";
                int wanted = ArenaScenario.Population(pending.Movement, a.Count);
                _agents = $"Pending {wanted}   |   Last submitted {a.Count}";
                string pose = !a.Rigid ? "Rigid off" :
                    a.Tick < 0 ? "Live rigid" : $"Rigid tick {a.Tick}";
                _animation = $"{pose}  |  Cull {(a.Culling ? "on" : "off")}  |  {info.Capacity} slots";
            }
            if (_spectators == null || _baked != baked)
            {
                _baked = baked;
                _spectators = baked > 0 ? $"{baked} baked spectators" : "Audience unverified";
            }
            _status = status;
            _pending = pending;
            Layout = ArenaLayout.Current;
        }

        private void Fill(Rect area, Color color, float radius = 0f)
        {
            GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill,
                true, 0f, color, 0f, radius * Layout.Scale);
        }

        private void Label(Rect area, string text, int size, Color color, bool bold = false,
            TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            _label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            _label.fontSize = Mathf.Max(10, Mathf.RoundToInt(size * Layout.Scale));
            _label.alignment = anchor;
            _label.normal.textColor = color;
            GUI.Label(area, text, _label);
        }

        private void Button(ArenaButton button, string title, string hint, bool selected = false)
        {
            Rect box = Layout.Bounds(button);
            bool action = ArenaLayout.Action(button);
            bool run = button == ArenaButton.Run;
            bool disabled = !ArenaLayout.Enabled(button, _status,
                ArenaScenario.IsMuster(_pending.Movement), _pending.Route != ComparisonRoute.None);
            float s = Layout.Scale;
            Fill(box, selected ? Mint : Edge, 13);
            float inset = 2 * s;
            Rect inner = new Rect(box.x + inset, box.y + inset, box.width - 2 * inset, box.height - 2 * inset);
            Fill(inner, disabled ? Card : selected ? Selected : run ? Mint : action ? Action : Card, 11);
            Color main = disabled ? Muted : run ? Ink : selected ? Mint : White;
            Color sub = run && !disabled ? Ink : Muted;
            bool narrow = box.width < 320f * s;
            float pad = action ? 0f : (narrow ? 18f : 32f) * s;
            float width = box.width - pad - (action ? 0f : (narrow ? 62f : 88f) * s);
            TextAnchor anchor = action ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            var titleBox = new Rect(box.x + pad, box.y, width, box.height);
            if (hint != null)
            {
                titleBox.y += (action ? 9f : 4f) * s;
                titleBox.height = (action ? 71f : 58f) * s;
                float yHint = box.y + (action ? 78f : 62f) * s;
                Label(new Rect(box.x + pad, yHint, width, (action ? 52f : 44f) * s),
                    hint, action ? 25 : 23, sub, false, anchor);
            }
            Label(titleBox, title, narrow ? 26 : action ? 32 : hint == null ? 29 : 34, main, true, anchor);
            if (!action)
            {
                float x = box.xMax - (narrow ? 34f : 55f) * s;
                float y = titleBox.center.y;
                Fill(new Rect(x - 13*s, y - 13*s, 26*s, 26*s), selected ? Mint : Muted, 13);
                Fill(new Rect(x - 10*s, y - 10*s, 20*s, 20*s), selected ? Selected : Card, 10);
                if (selected)
                    Fill(new Rect(x - 6*s, y - 6*s, 12*s, 12*s), Mint, 6);
            }
        }

        private void RouteCard(ArenaButton button, string code, string title, string hint)
        {
            var route = ArenaLayout.Route(button);
            bool selected = _pending.Experiment == MusterExperiment.None && _pending.Route == route;
            string reason = _status.Renderer == null ? "Renderer unavailable" :
                _status.Renderer.ComparisonBlock(route);
            bool enabled = reason == null;
            float s = Layout.Scale;
            Rect r = Layout.Bounds(button);
            Fill(r, selected ? Mint : Edge, 13);
            Rect inside = new Rect(r.x + 3*s, r.y + 3*s, r.width - 6*s, r.height - 6*s);
            Fill(inside, selected && enabled ? Selected : Card, 11);
            Rect badge = new Rect(r.x + 32*s, r.y + 38*s, 103*s, 90*s);
            Fill(badge, selected && enabled ? Mint : Action, 9);
            Label(badge, code, 33, selected && enabled ? Ink : White, true, TextAnchor.MiddleCenter);
            Label(new Rect(r.x + 168*s, r.y + 24*s, 665*s, 65*s), title,
                35, enabled ? (selected ? Mint : White) : Muted, true);
            Label(new Rect(r.x + 168*s, r.y + 86*s, 720*s, 50*s),
                reason ?? hint, 25, enabled ? Muted : Warning);
            float x = r.xMax - 55*s, y = r.center.y;
            Fill(new Rect(x - 16*s, y - 16*s, 32*s, 32*s), selected ? Mint : Muted, 16);
            Fill(new Rect(x - 13*s, y - 13*s, 26*s, 26*s), Card, 13);
            if (selected)
                Fill(new Rect(x - 8*s, y - 8*s, 16*s, 16*s), Mint, 8);
        }

        private void DrawComparison()
        {
            Label(Layout.Box(245, 0, 725, 76), "Compare", 37, White, true);
            string pending = _pending.Experiment == MusterExperiment.None
                ? "Pending " + _pending.Route
                : $"Pending 6C {_pending.Experiment} / NF";
            Label(Layout.Box(1000, 0, 670, 76), pending, 26, Mint, true, TextAnchor.MiddleRight);
            Label(Layout.Box(1700, 0, 262, 76), _size, 26, Muted, false, TextAnchor.MiddleRight);
            Fill(Layout.Box(86, 79, 1876, 2), Edge);
            Label(Layout.Box(86, 83, 265, 106), "Muster 2K", 37, White, true);
            Label(Layout.Box(356, 83, 970, 106), "Open deck     /     Wide     /     Field     /     Moonlit", 30, White);
            Button(ArenaButton.Split, "6C Split", null, _pending.Experiment == MusterExperiment.Split);
            Button(ArenaButton.Fused, "6C Fused", null, _pending.Experiment == MusterExperiment.Fused);
            Fill(Layout.Box(86, 190, 1876, 2), Edge);
            RouteCard(ArenaButton.SF, "SF", "Stored Full", "Sampled textures    /    RGBA8 normals");
            RouteCard(ArenaButton.SC, "SC", "Stored Compact", "Sampled textures    /    RG8 octahedral");
            RouteCard(ArenaButton.NF, "NF", "Native Full", "Input attachments    /    RGBA8 normals");
            RouteCard(ArenaButton.NC, "NC", "Native Compact", "Input attachments    /    RG8 octahedral");
            Label(Layout.Box(86, 580, 1380, 90),
                _status.Blocked ?? "Ready    •    Shared sRGB target and presentation pass",
                26, _status.Ready ? Muted : Warning);
            Label(Layout.Box(1470, 580, 492, 90), "F8 or upper-left to cancel", 25,
                Muted, false, TextAnchor.MiddleRight);
            Fill(Layout.Box(86, 674, 1876, 2), Edge);
            Label(Layout.Box(86, 678, 210, 58), "LAST RUN", 23, Muted, true);
            Label(Layout.Box(302, 678, 1660, 58), _status.Completed ?? "No run yet", 23, White);
            Button(ArenaButton.Manual, "Back", "Return to arena scenarios");
            Button(ArenaButton.Preview, "Hold pose", "Inspect the paired light cue");
            Button(ArenaButton.Run, "Run 30 s", "6 s warm-up + 5 cycles");
            Label(Layout.Box(86, 891, 1876, 69), _status.ComparisonIssue ??
                "Selection applies on Hold pose or Run. Timed runs take about 36 s.",
                23, _status.ComparisonIssue == null ? Muted : Warning);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !Layout.Valid)
                return;
            _label ??= new GUIStyle(GUI.skin.label)
            {
                padding = new RectOffset(), clipping = TextClipping.Clip, wordWrap = false
            };

            Fill(new Rect(0, 0, Screen.width, Screen.height), Ink);
            Label(Layout.Box(86, 0, 150, 76), "CLAX", 36, Mint, true);
            if (_pending.Route != ComparisonRoute.None)
            {
                DrawComparison();
                return;
            }
            Label(Layout.Box(245, 0, 725, 76), "Arena scenarios", 37, White, true);
            Rect compare = Layout.Bounds(ArenaButton.Compare);
            Fill(compare, Selected, 10);
            Label(compare, "Compare", 27, Mint, true, TextAnchor.MiddleCenter);
            Label(Layout.Box(1400, 0, 290, 76), _status.Ready ? "Ready" : "Unavailable",
                26, _status.Ready ? Mint : Warning, true);
            Label(Layout.Box(1700, 0, 262, 76), _size, 26, Muted, false, TextAnchor.MiddleRight);
            Fill(Layout.Box(86, 76, 1876, 2), Edge);

            Label(Layout.Box(86, 80, 600, 35), "WORKLOAD", 22, Muted, true);
            Button(ArenaButton.Quiet, "Quiet", "No events or sparks", _pending.Work == Workload.Quiet);
            Button(ArenaButton.Field, "Field", "Light pulses only", _pending.Work == Workload.Field);
            Button(ArenaButton.Burst, "Burst", "Light pulses and sparks", _pending.Work == Workload.Burst);

            bool dense = ArenaScenario.IsMuster(_pending.Movement);
            Label(Layout.Box(86, 232, 612, 35), "VENUE", 22, Muted, true);
            Label(Layout.Box(718, 232, 1244, 35), "MOVEMENT", 22, Muted, true);
            Button(ArenaButton.Classic, dense ? "Open deck" : "Classic", null,
                _pending.Environment == ArenaEnvironment.Classic);
            Button(ArenaButton.Stadium, "Stadium", null, _pending.Environment == ArenaEnvironment.Stadium);
            Button(ArenaButton.ClassicMotion, "Classic", null, _pending.Movement == Formation.Classic);
            Button(ArenaButton.Duel, "Duel", null, _pending.Movement == Formation.Duel);
            Button(ArenaButton.Muster512, "Muster 512", null, _pending.Movement == Formation.Muster512);
            Button(ArenaButton.Muster2048, "Muster 2K", null, _pending.Movement == Formation.Muster2048);
            Label(Layout.Box(86, 362, 600, 35), "CAMERA", 22, Muted, true);
            Button(ArenaButton.Reference, "Reference", null, _pending.Shot == ArenaShot.Reference);
            Button(ArenaButton.Overview, dense ? "Wide" : "Overview", null, _pending.Shot == ArenaShot.Overview);
            Button(ArenaButton.Arena, dense ? "Line" : "Arena", null, _pending.Shot == ArenaShot.Arena);

            Label(Layout.Box(86, 492, 600, 35), "LIGHTING", 22, Muted, true);
            Button(ArenaButton.ClassicLight, "Classic", null, _pending.Look == LightingLook.Classic);
            Button(ArenaButton.Foundry, "Foundry", null, _pending.Look == LightingLook.Foundry);
            Button(ArenaButton.Moonlit, "Moonlit", null, _pending.Look == LightingLook.Moonlit);
            Button(ArenaButton.FinalRound, "Final Round", null, _pending.Look == LightingLook.FinalRound);

            Label(Layout.Box(86, 625, 492, 50), _agents, 22, White);
            Label(Layout.Box(590, 625, 375, 50), dense ? "0 spectators" :
                _pending.Environment == ArenaEnvironment.Stadium ? _spectators : "No audience", 22, White);
            Label(Layout.Box(975, 625, 515, 50), _animation, 22, White);
            Label(Layout.Box(1510, 625, 452, 50), "F8 or upper-left to cancel", 23,
                Muted, false, TextAnchor.MiddleRight);
            Fill(Layout.Box(86, 675, 1876, 2), Edge);
            Label(Layout.Box(86, 678, 210, 58), "LAST RUN", 23, Muted, true);
            Label(Layout.Box(302, 678, 1660, 58), _status.Last ?? "No run yet", 23, White);

            Button(ArenaButton.Manual, "Return to manual", "Use touch zones or Q / E / R");
            Button(ArenaButton.Preview, "Preview", "One 6 s cycle");
            Button(ArenaButton.Run, "Run 30 s", "6 s warm-up + 5 cycles");
            Label(Layout.Box(86, 893, 1330, 69), _status.Blocked ?? "Selections apply on Preview or Run.",
                23, _status.Ready ? Muted : Warning);
            Label(Layout.Box(1428, 893, 534, 69), "Timed runs take about 36 s.", 23, Muted,
                false, TextAnchor.MiddleRight);
        }
    }
}
#endif