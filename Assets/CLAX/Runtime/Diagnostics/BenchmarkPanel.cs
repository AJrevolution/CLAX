#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.InputSystem;
using Command = CLAX.Rendering.BenchmarkController.Command;

namespace CLAX.Rendering
{
    public sealed class BenchmarkPanel : MonoBehaviour
    {
        private struct Button
        {
            internal Rect Bounds;
            internal Command Command;
            internal int Value;
        }

        private static readonly string[] Pages = { "Run", "Agents", "Pose", "Log" };
        private readonly Button[] _buttons =
            new Button[Pages.Length + BenchmarkSettings.Counts.Length + 1 + 2 + 3];
        private BenchmarkController _owner;
        private BenchmarkSession _session;
        private InputAction _press;
        private InputDevice _device;
        private Button _down;
        private int _count;
        private Rect _safe;
        private float _row;
        private float _scale;
        private GUIStyle _style;
        internal int Page { get; set; }

        internal void Initialize(BenchmarkController owner, BenchmarkSession session)
        {
            _owner = owner;
            _session = session;
        }

        private void OnEnable()
        {
            if (_owner == null)
                return;
            _press = new InputAction("Benchmark button", InputActionType.Button);
            _press.AddBinding("<Touchscreen>/primaryTouch/press");
            _press.AddBinding("<Mouse>/leftButton");
            _press.performed += Down;
            _press.canceled += Up;
            _press.Enable();
        }

        private void OnDisable()
        {
            _count = 0;
            _device = null;
            if (_press == null)
                return;
            _press.performed -= Down;
            _press.canceled -= Up;
            _press.Dispose();
            _press = null;
        }

        private Button Hit(InputDevice device)
        {
            Vector2 point = device is Touchscreen screen
                ? screen.primaryTouch.position.ReadValue()
                : ((Mouse)device).position.ReadValue();
            point.y = Screen.height - point.y;
            for (int i = 0; i < _count; i++)
                if (_buttons[i].Bounds.Contains(point))
                    return _buttons[i];
            return default;
        }

        private void Down(InputAction.CallbackContext context)
        {
            _device = context.control.device;
            _down = Hit(_device);
        }

        private void Up(InputAction.CallbackContext context)
        {
            if (_device == null || context.control.device != _device)
                return;
            if (_device is Touchscreen screen &&
                screen.primaryTouch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled)
            {
                _device = null;
                return;
            }
            var button = Hit(_device);
            _device = null;
            if (button.Command != Command.None && button.Command == _down.Command &&
                button.Value == _down.Value)
                _owner.Queue(button.Command, button.Value);
        }

        private void Label(Rect rect, string text, int size, Color color)
        {
            _style.fontSize = Mathf.Max(10, Mathf.RoundToInt(size * _scale));
            _style.normal.textColor = color;
            GUI.Label(rect, text, _style);
        }

        private Rect Row(float row, float rows = 1) =>
            new Rect(_safe.x, _safe.y + row * _row, _safe.width, rows * _row);

        private void Cell(int row, int column, int columns, string text, Command command,
            int value = 0, bool active = true, bool selected = false)
        {
            var rect = Row(row);
            rect.width /= columns;
            rect.x += column * rect.width;
            float gap = 3f * _scale;
            rect.xMin += gap;
            rect.xMax -= gap;
            rect.yMin += gap;
            rect.yMax -= gap;

            active &= !_session.Busy &&
                (_session.Ready || command == Command.Close || command == Command.Page);
            if (active)
            {
                if (_count >= _buttons.Length)
                    throw new System.InvalidOperationException("Benchmark hit capacity exceeded.");
                _buttons[_count++] = new Button { Bounds = rect, Command = command, Value = value };
            }

            Color fill = selected ? new Color(0.02f, 0.42f, 0.4f) : new Color(0.15f, 0.23f, 0.31f);
            Fill(rect, active ? fill : new Color(0.11f, 0.14f, 0.17f));
            Label(rect, text, 25, active ? Color.white : Color.gray);
        }

        private static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint)
                return;

            _style ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                padding = new RectOffset()
            };
            _safe = Screen.safeArea;
            _safe.y = Screen.height - _safe.yMax;
            _row = _safe.height / 8f;
            _scale = Mathf.Min(_safe.width / 760f, _safe.height / 640f);
            _count = 0;

            Fill(_safe, new Color(0.035f, 0.065f, 0.1f, 0.98f));
            var edit = _session.Pending;
            string current = _session.Recent && !_session.Confirmed.Ranks ? "Fit " : string.Empty;
            Label(Row(0, 0.65f), $"{_session.Status}   {current}{_session.Scenario}", 20, Color.white);
            Label(Row(0.65f, 0.7f), _session.Detail, 19, Color.cyan);
            string pending = edit.Ranks ? "Pending   " : "Pending   Fit ";
            Label(Row(1.35f, 0.65f), pending + edit.Id(_session.Overview), 20,
                _session.Dirty ? Color.yellow : Color.white);

            for (int i = 0; i < Pages.Length; i++)
                Cell(2, i, 4, Pages[i], Command.Page, i, selected: i == Page);

            switch (Page)
            {
                case 0:
                    Cell(3, 0, 2, "Reference", Command.Reference, selected: !_session.Overview);
                    Cell(3, 1, 2, _session.Confirmed.Ranks ? "Wide" : "Overview",
                        Command.Overview, selected: _session.Overview);
                    Cell(4, 0, 2, "Restart", Command.Restart, active: !_session.Dirty);
                    Cell(4, 1, 2, "Capture  8 + 16 s", Command.Capture,
                        active: !_session.Dirty && _session.Recent);
                    Cell(5, 0, 1, "Restore startup", Command.Restore);
                    break;
                case 1:
                    for (int i = 0; i < BenchmarkSettings.Counts.Length; i++)
                    {
                        int n = BenchmarkSettings.Counts[i];
                        Cell(3 + i / 4, i % 4, 4, n.ToString(), Command.Count, n, selected: n == edit.Count);
                    }
                    bool available = _session.RanksAvailable;
                    Cell(4, 3, 4, edit.Ranks ? "Ranks" : available ? "Fit" : "Fit only",
                        Command.Layout, active: edit.Ranks || available, selected: edit.Ranks);
                    Cell(5, 0, 2, edit.Motion ? "Moving" : "Static", Command.Motion, selected: edit.Motion);
                    Cell(5, 1, 2, edit.Culling ? "Culled" : "Fixed", Command.Culling, selected: edit.Culling);
                    break;
                case 2:
                    Cell(3, 0, 2, edit.Rigid ? "Rigid on" : "Rigid off", Command.Rigid, selected: edit.Rigid);
                    Cell(3, 1, 2, !edit.Rigid ? "Pulses inactive" : edit.Pulses ? "Pulses on" : "Pulses off",
                        Command.Pulses, active: edit.Rigid, selected: edit.Pulses);
                    Tick(4, 0, 4, 0);
                    Tick(4, 1, 4, 19);
                    Tick(4, 2, 4, 24);
                    Tick(4, 3, 4, 51);
                    Tick(5, 0, 3, -1);
                    Cell(5, 1, 3, "-1", Command.Tick, edit.Tick - 1, edit.Rigid && edit.Tick > 0);
                    Cell(5, 2, 3, "+1", Command.Tick, edit.Tick + 1, edit.Rigid && edit.Tick < 127);
                    break;
                case 3:
                    Label(Row(3, 3), _session.Notice ?? "No run or failure recorded.", 17, Color.white);
                    break;
            }

            string hint = _session.Notice == null
                ? "Indexed indirect    /    Changes wait for Apply"
                : _session.Failed ? "Failed. See Log." : "Capture ended. See Log.";
            if (Page == 1 && !_session.Failed)
                hint = _session.RanksAvailable
                    ? "Tap Fit / Ranks to change layout, then Apply"
                    : "Ranks unavailable. Check Arena Deck.";
            Label(Row(6), hint, 20, _session.Failed ? Color.yellow : Color.white);
            Cell(7, 0, 3, "Apply", Command.Apply, active: _session.Dirty);
            Cell(7, 1, 3, "Discard", Command.Discard, active: _session.Dirty);
            Cell(7, 2, 3, "Close", Command.Close);
        }

        private void Tick(int row, int column, int columns, int tick) =>
            Cell(row, column, columns, tick < 0 ? "Live" : tick.ToString(), Command.Tick,
                tick, _session.Pending.Rigid, _session.Pending.Tick == tick);
    }
}
#endif