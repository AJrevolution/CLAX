#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.InputSystem;
using Operation = CLAX.Rendering.BenchmarkSession.Operation;

namespace CLAX.Rendering
{
    public sealed class BenchmarkController : MonoBehaviour
    {
        internal enum Command
        {
            None, Page, Count, Layout, Motion, Culling, Rigid, Pulses, Tick,
            Reference, Overview, Apply, Discard, Restart, Restore, Capture, Close
        }

        private DiagnosticCameraPresets _presets;
        private BenchmarkPanel _panel;
        private BenchmarkSession _session;
        private Command _command;
        private int _value;
        private bool _show;
        private bool _draining;
        private bool _paused;
        private bool _unfocused;
#if UNITY_EDITOR
        private InputAction _open;
#endif

        internal void Initialize(BenchmarkBootstrap host, ClaxRenderPipelineAsset source,
            Camera target, DiagnosticCameraPresets presets)
        {
            _presets = presets;
            _presets.ConsumeToggle = Consume;
            _session = new BenchmarkSession(host, source, target, presets);
            _panel = gameObject.AddComponent<BenchmarkPanel>();
            _panel.enabled = false;
            _panel.Initialize(this, _session);
#if UNITY_EDITOR
            _open = new InputAction("Open benchmark", InputActionType.Button, "<Keyboard>/f8");
            _open.performed += Open;
            _open.Enable();
            UnityEditor.EditorApplication.pauseStateChanged += EditorPause;
#endif
            Debug.Log("[CLAX][Benchmark] F8 in Play Mode or press the top-left safe-area corner " +
                "(10% of the short side). Release to open.");
        }

#if UNITY_EDITOR
        private void Open(InputAction.CallbackContext context)
        {
            if (!_show && !_draining && !_paused && !_unfocused && !_session.Capturing)
                RequestOpen();
        }

        private void EditorPause(UnityEditor.PauseState state)
        {
            if (state == UnityEditor.PauseState.Paused)
                SuspendInput();
        }
#endif

        private bool Consume(InputAction.CallbackContext context)
        {
            if (_show || _draining || _paused || _unfocused || _session.Capturing)
                return true;

            if (context.control.device is Touchscreen screen)
            {
                Rect area = Screen.safeArea;
                float side = 0.1f * Mathf.Min(area.width, area.height);
                var corner = new Rect(area.xMin, area.yMax - side, side, side);
                var point = screen.primaryTouch.position.ReadValue();
                if (point.x >= corner.xMin && point.x <= corner.xMax &&
                    point.y >= corner.yMin && point.y <= corner.yMax)
                {
                    RequestOpen();
                    return true;
                }
            }
            if (_session.Stopped)
                return false;
            if (!_session.Busy)
                _session.ChooseCamera(!_session.Overview);
            return true;
        }

        private void RequestOpen()
        {
            _show = true;
            _draining = true;
        }

        private static bool Pressed()
        {
            var screen = Touchscreen.current;
            if (screen != null)
            {
                for (int i = 0; i < screen.touches.Count; i++)
                    if (screen.touches[i].press.isPressed)
                        return true;
            }

            var keys = Keyboard.current;
            return (keys != null && (keys.spaceKey.isPressed || keys.f8Key.isPressed)) ||
                (Mouse.current != null && Mouse.current.leftButton.isPressed);
        }

        internal void Queue(Command command, int value)
        {
            if (_command != Command.None || _draining || !_show ||
                _paused || _unfocused || _session.Busy)
                return;
            _command = command;
            _value = value;
        }

        private void Update()
        {
            if (_session == null || _paused || _unfocused)
                return;

            bool capturing = _session.Capturing;
            bool busy = _session.Busy;
            _session.Update();
            if (_session.Capturing)
                return;
            if (capturing || busy != _session.Busy)
            {
                _command = Command.None;
                _draining = true;
            }

            if (_draining || _command != Command.None)
            {
                if (Pressed())
                    return;
                _draining = false;
                var command = _command;
                _command = Command.None;
                if (command != Command.None)
                    Execute(command);
            }

            bool visible = _show && !_session.Capturing;
            if (_panel.enabled != visible)
                _panel.enabled = visible;
        }

        private void Execute(Command command)
        {
            if (_session.Busy)
                return;
            if (command == Command.Close)
            {
                _session.Discard();
                _show = false;
                return;
            }
            if (command == Command.Page)
            {
                _panel.Page = _value;
                return;
            }
            if (!_session.Ready)
                return;

            var edit = _session.Pending;
            switch (command)
            {
                case Command.Count: edit.Count = _value; break;
                case Command.Layout:
                    if (edit.Ranks || _session.RanksAvailable)
                        edit.Ranks = !edit.Ranks;
                    break;
                case Command.Motion: edit.Motion = !edit.Motion; break;
                case Command.Culling: edit.Culling = !edit.Culling; break;
                case Command.Rigid: edit.Rigid = !edit.Rigid; break;
                case Command.Pulses: if (edit.Rigid) edit.Pulses = !edit.Pulses; break;
                case Command.Tick: if (edit.Rigid) edit.Tick = Mathf.Clamp(_value, -1, 127); break;
                case Command.Reference:
                case Command.Overview:
                    _session.ChooseCamera(command == Command.Overview);
                    return;
                case Command.Discard:
                    _session.Discard();
                    return;
                case Command.Apply:
                    _session.Switch(Operation.Apply);
                    return;
                case Command.Restart:
                    _session.Switch(Operation.Restart);
                    return;
                case Command.Restore:
                    _session.Switch(Operation.Restore);
                    return;
                case Command.Capture:
                    if (!_session.Dirty && _session.Recent)
                    {
                        _panel.enabled = false;
                        _session.Switch(Operation.Capture);
                    }
                    return;
                default: return;
            }
            _session.Pending = edit;
        }

        private void SuspendInput()
        {
            _command = Command.None;
            _draining = true;
            if (_panel != null)
                _panel.enabled = false;
            _session?.Interrupt();
#if UNITY_ANDROID && !UNITY_EDITOR
            var screen = Touchscreen.current;
            if (screen != null && screen.primaryTouch.press.isPressed)
                InputSystem.ResetDevice(screen);
#endif
        }

        private void OnApplicationFocus(bool focused)
        {
            _unfocused = !focused;
            if (!focused)
                SuspendInput();
        }

        private void OnApplicationPause(bool paused)
        {
            _paused = paused;
            if (paused)
                SuspendInput();
        }

        private void OnApplicationQuit() => enabled = false;

        private void OnDisable()
        {
            if (_session == null)
            {
                if (_presets != null && _presets.ConsumeToggle == Consume)
                    _presets.ConsumeToggle = null;
                return;
            }
            if (_panel != null)
                _panel.enabled = false;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.pauseStateChanged -= EditorPause;
            if (_open != null)
            {
                _open.performed -= Open;
                _open.Dispose();
                _open = null;
            }
#endif
            _command = Command.None;
            try
            {
                _session.Dispose();
            }
            finally
            {
                if (_presets != null && _presets.ConsumeToggle == Consume)
                    _presets.ConsumeToggle = null;
                _session = null;
            }
        }
    }
}
#endif