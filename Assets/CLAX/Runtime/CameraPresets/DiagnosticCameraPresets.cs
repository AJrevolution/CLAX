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
                    {
                        OriginalDeck = ArenaDeckLease.Find(gameObject.scene);
                        _arena = new ArenaScenarioControls(this, _camera);
                    }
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
            ReleaseView(_viewOwner);
            OriginalDeck = null;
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
            _viewOwner = 0;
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
        internal ArenaDeckLease OriginalDeck { get; private set; }
        private long _viewOwner;
        private Preset _savedPreset;
        private bool _savedArena;
        private View _before, _applied;

        private readonly struct View
        {
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;
            internal readonly float Fov, Near, Far;

            internal View(Camera camera)
            {
                Position = camera.transform.position;
                Rotation = camera.transform.rotation;
                Fov = camera.fieldOfView;
                Near = camera.nearClipPlane;
                Far = camera.farClipPlane;
            }

            internal bool Matches(Camera camera) =>
                camera && !camera.orthographic && !camera.usePhysicalProperties &&
                camera.transform.position.Equals(Position) &&
                camera.transform.rotation.Equals(Rotation) && camera.fieldOfView == Fov &&
                camera.nearClipPlane == Near && camera.farClipPlane == Far;
        }

        internal bool OwnsView(long number) =>
            number > 0 && _viewOwner == number && ConsumeToggle == null && _applied.Matches(_camera);

        internal string AcquireView(ArenaScenario.Plan plan)
        {
            if (_viewOwner != 0 || ConsumeToggle != null || !_camera || _camera.orthographic ||
                _camera.usePhysicalProperties || !isActiveAndEnabled)
                return "Camera in use or unsupported lens";

            _before = new View(_camera);
            _savedPreset = _activePreset;
            _savedArena = _arenaShot;
            try
            {
                if (!plan.IsDense)
                    SelectShot(plan.Shot);
                else if (plan.Shot != ArenaShot.Arena)
                    SelectBenchmark(true, plan.Shot == ArenaShot.Overview);
                else
                {
                    SetView(new Vector3(8f, 6f, -11f), new Vector3(0f, 0.65f, 4f), 42f);
                    _camera.farClipPlane = 180f;
                    _arenaShot = true;
                }
            }
            finally
            {
                _applied = new View(_camera);
                _viewOwner = plan.Number;
            }

            Matrix4x4 projection = Matrix4x4.Perspective(_applied.Fov,
                (float)_camera.pixelWidth / _camera.pixelHeight, _applied.Near, _applied.Far);
            Matrix4x4 view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(_applied.Position, _applied.Rotation, Vector3.one).inverse;
            Matrix4x4 culling = _camera.projectionMatrix * _camera.worldToCameraMatrix;
            for (int i = 0; i < 16; i++)
                if (!(Mathf.Abs(_camera.projectionMatrix[i] - projection[i]) <= 0.0001f &&
                    Mathf.Abs(_camera.worldToCameraMatrix[i] - view[i]) <= 0.0001f &&
                    Mathf.Abs(_camera.cullingMatrix[i] - culling[i]) <= 0.0001f))
                    return "Unexpected camera matrices";
            return null;
        }

        internal void ReleaseView(long number)
        {
            if (number <= 0 || _viewOwner != number)
                return;
            _viewOwner = 0;
            if (!_camera || ConsumeToggle != null)
                return;

            _activePreset = _savedPreset;
            _arenaShot = _savedArena;
            if (transform.position.Equals(_applied.Position))
                transform.position = _before.Position;
            if (transform.rotation.Equals(_applied.Rotation))
                transform.rotation = _before.Rotation;
            if (!_camera.usePhysicalProperties && _camera.fieldOfView == _applied.Fov)
                _camera.fieldOfView = _before.Fov;
            if (_camera.nearClipPlane == _applied.Near)
                _camera.nearClipPlane = _before.Near;
            if (_camera.farClipPlane == _applied.Far)
                _camera.farClipPlane = _before.Far;
        }
        internal StadiumView Stadium => _arena?.Stadium;
        internal ArenaShot CurrentShot => _arenaShot ? ArenaShot.Arena :
            IsOverview ? ArenaShot.Overview : ArenaShot.Reference;

        internal void SelectShot(ArenaShot shot)
        {
            _viewOwner = 0;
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
            _viewOwner = 0;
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