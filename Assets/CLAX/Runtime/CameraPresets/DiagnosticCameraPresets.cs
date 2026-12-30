using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class DiagnosticCameraPresets : MonoBehaviour
    {
        private enum Preset
        {
            Reference,
            Overview
        }

        [SerializeField] private Preset _initialPreset = Preset.Reference;

        private Camera _camera;
        private Preset _activePreset;
        private InputAction _toggleAction;
        private InputAction _warm;
        private InputAction _cool;
        private InputAction _replay;
        private bool _paused;
        private bool _unfocused;
        private bool _waitForRelease;
        private int _resumeFrame;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private ArenaScenarioControls _arena;
#endif

        private static bool EventRequested =>
            GraphicsSettings.currentRenderPipeline is ClaxRenderPipelineAsset asset &&
            asset.EventLitRequested;

        private bool Suspended => _paused || _unfocused;

        private void OnEnable()
        {
            _camera = GetComponent<Camera>();
            ApplyPreset(_initialPreset);
            _paused = false;
            _unfocused = !Application.isFocused;
            _waitForRelease = EventRequested;
            _resumeFrame = Time.frameCount;

            try
            {
                _toggleAction = new InputAction("Toggle Diagnostic Camera", InputActionType.Button);
                _toggleAction.AddBinding("<Keyboard>/space");
                _toggleAction.AddBinding("<Touchscreen>/primaryTouch/press");
                _toggleAction.performed += OnToggle;
                _toggleAction.Enable();

                if (EventRequested)
                {
                    EnableButton(ref _warm, "Warm pulse", "<Keyboard>/q");
                    EnableButton(ref _cool, "Cool pulse", "<Keyboard>/e");
                    EnableButton(ref _replay, "Replay pulses", "<Keyboard>/r");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (Application.isPlaying && _camera.CompareTag("MainCamera") &&
                        _camera.cameraType == CameraType.Game &&
                        gameObject.scene.path == "Assets/CLAX/Scenes/VulkanBringUp.unity" &&
                        GraphicsSettings.currentRenderPipeline is ClaxRenderPipelineAsset source &&
                        source.ScenarioRequested)
                        _arena = new ArenaScenarioControls(this, _camera);
#endif
                }
            }
            catch
            {
                DisposeActions();
                throw;
            }
        }

        private void EnableButton(ref InputAction action, string name, string path)
        {
            action = new InputAction(name, InputActionType.Button, path);
            action.wantsInitialStateCheck = false;
            action.performed += OnCommand;
            action.Enable();
        }

        private void OnDisable()
        {
            DisposeActions();
            ResetOwner(true);
        }

        private void DisposeActions()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            _arena?.Dispose();
            _arena = null;
#endif
            DisposeButton(ref _warm, OnCommand);
            DisposeButton(ref _cool, OnCommand);
            DisposeButton(ref _replay, OnCommand);
            DisposeButton(ref _toggleAction, OnToggle);
        }

        private static void DisposeButton(ref InputAction action,
            System.Action<InputAction.CallbackContext> callback)
        {
            if (action == null)
                return;

            action.performed -= callback;
            action.Disable();
            action.Dispose();
            action = null;
        }

        private void OnApplicationPause(bool paused)
        {
            bool wasSuspended = Suspended;
            _paused = paused;
            HandleSuspension(wasSuspended);
        }

        private void OnApplicationFocus(bool focused)
        {
            bool wasSuspended = Suspended;
            _unfocused = !focused;
            HandleSuspension(wasSuspended);
        }

        private void HandleSuspension(bool wasSuspended)
        {
            if (wasSuspended == Suspended || !isActiveAndEnabled)
                return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Suspended)
                _arena?.Suspend(_paused ? "application paused" : "focus lost", false);
#endif
            if (!EventRequested)
                return;
            _waitForRelease = true;
            _resumeFrame = Time.frameCount;
            ResetOwner(!Suspended);
        }

        private void ResetOwner(bool refresh)
        {
            if (_camera && RenderPipelineManager.currentPipeline is ClaxRenderPipeline pipeline)
                pipeline.ResetFieldEvents(_camera, refresh);
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!Suspended)
                _arena?.Tick();
#endif
            // Only rearm here. Presses come exclusively from performed callbacks.
            if (!_waitForRelease || Suspended || Time.frameCount == _resumeFrame)
                return;
            if (!Held(_warm) && !Held(_cool) && !Held(_replay) && !Held(_toggleAction))
                _waitForRelease = false;
        }

        private static bool Held(InputAction action)
        {
            if (action == null)
                return false;

            var controls = action.controls;
            for (int i = 0; i < controls.Count; ++i)
                if (controls[i] is ButtonControl button && button.isPressed)
                    return true;
            return false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal System.Func<InputAction.CallbackContext, bool> ConsumeToggle;
        internal bool IsOverview => _activePreset == Preset.Overview;
        internal void SelectBenchmark(bool ranks, bool overview)
        {
            if (!ranks || !overview)
            {
                SelectOverview(overview);
                return;
            }

            _arenaShot = false;
            _activePreset = Preset.Overview;
            SetView(new Vector3(0f, 86f, -26f), new Vector3(0f, 0.7f, 21f), 50f);
            _camera.farClipPlane = 180f;
        }
        internal void SelectOverview(bool overview) =>
            ApplyPreset(overview ? Preset.Overview : Preset.Reference);
#endif

        private void Queue(FieldCommand command)
        {
            if (RenderPipelineManager.currentPipeline is ClaxRenderPipeline pipeline)
                pipeline.TryQueueFieldEvent(_camera, command);
        }

        private void OnCommand(InputAction.CallbackContext context)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_arena != null && _arena.Captures)
                return;
#endif
            if (!EventRequested || Suspended || _waitForRelease)
                return;

            if (context.action == _warm)
                Queue(FieldCommand.Warm);
            else if (context.action == _cool)
                Queue(FieldCommand.Cool);
            else if (context.action == _replay)
                Queue(FieldCommand.Replay);
        }

        internal static bool TryClassify(Vector2 point, int width, int height, out FieldCommand command)
        {
            command = FieldCommand.None;
            if (width <= 0 || height <= 0 ||
                !(point.x >= 0f && point.x < width && point.y >= 0f && point.y < height))
                return false;

            float x = point.x / width;
            float y = point.y / height;
            if (y < 0.25f)
                command = x < 1f / 3f ? FieldCommand.Warm :
                    x < 2f / 3f ? FieldCommand.Replay : FieldCommand.Cool;
            return true;
        }

        private void OnToggle(InputAction.CallbackContext context)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (ConsumeToggle?.Invoke(context) == true)
                return;
#endif
            if (EventRequested)
            {
                if (Suspended || _waitForRelease)
                    return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (_arena != null && _arena.Consume(context))
                    return;
#endif

                if (context.control.device is Touchscreen screen)
                {
                    var touch = screen.primaryTouch;
                    if (context.control != touch.press ||
                        touch.phase.ReadValue() != UnityEngine.InputSystem.TouchPhase.Began)
                        return;

                    Vector2 point = touch.position.ReadValue();
                    if (!TryClassify(point, Screen.width, Screen.height, out FieldCommand command))
                        return;
                    if (command != FieldCommand.None)
                    {
                        Queue(command);
                        return;
                    }
                }
            }

            ApplyPreset(_activePreset == Preset.Reference ? Preset.Overview : Preset.Reference);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool _arenaShot;

        internal StadiumView Stadium => _arena?.Stadium;
        internal ArenaShot CurrentShot => _arenaShot ? ArenaShot.Arena :
            IsOverview ? ArenaShot.Overview : ArenaShot.Reference;

        internal void SelectShot(ArenaShot shot)
        {
            if (shot != ArenaShot.Arena)
            {
                SelectOverview(shot == ArenaShot.Overview);
                return;
            }

            SetView(new Vector3(0f, 7f, -14f), new Vector3(0f, 1.4f, 0f), 48f);
            _arenaShot = true;
        }
#endif

        private void ApplyPreset(Preset preset)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            _arenaShot = false;
#endif
            _activePreset = preset;
            bool overview = preset == Preset.Overview;
            var eye = overview ? new Vector3(0f, 14f, -14f) : new Vector3(1.5f, 5f, -7.4f);
            var target = overview ? new Vector3(0f, 0.5f, 0f) : new Vector3(0f, 0.65f, -1.45f);
            SetView(eye, target, overview ? 46f : 44f);
        }

        private void SetView(Vector3 eye, Vector3 target, float fieldOfView)
        {
            _camera.orthographic = false;
            _camera.fieldOfView = fieldOfView;
            _camera.nearClipPlane = 0.3f;
            _camera.farClipPlane = 100f;
            transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
        }
    }
}