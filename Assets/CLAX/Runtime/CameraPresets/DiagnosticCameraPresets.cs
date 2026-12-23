using UnityEngine;
using UnityEngine.InputSystem;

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

        private void OnEnable()
        {
            _camera = GetComponent<Camera>();
            ApplyPreset(_initialPreset);

            _toggleAction = new InputAction("Toggle Diagnostic Camera", InputActionType.Button);
            _toggleAction.AddBinding("<Keyboard>/space");
            _toggleAction.AddBinding("<Touchscreen>/primaryTouch/press");
            _toggleAction.performed += OnToggle;
            _toggleAction.Enable();
        }

        private void OnDisable()
        {
            if (_toggleAction == null)
                return;

            _toggleAction.performed -= OnToggle;
            _toggleAction.Disable();
            _toggleAction.Dispose();
            _toggleAction = null;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal System.Func<InputAction.CallbackContext, bool> ConsumeToggle;
        internal bool IsOverview => _activePreset == Preset.Overview;

        internal void SelectOverview(bool overview) =>
            ApplyPreset(overview ? Preset.Overview : Preset.Reference);
#endif

        private void OnToggle(InputAction.CallbackContext context)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (ConsumeToggle?.Invoke(context) == true)
                return;
#endif
            ApplyPreset(_activePreset == Preset.Reference ? Preset.Overview : Preset.Reference);
        }

        private void ApplyPreset(Preset preset)
        {
            _activePreset = preset;
            bool overview = preset == Preset.Overview;
            var eye = overview ? new Vector3(0f, 14f, -14f) : new Vector3(1.5f, 5f, -7.4f);
            var target = overview ? new Vector3(0f, 0.5f, 0f) : new Vector3(0f, 0.65f, -1.45f);

            _camera.orthographic = false;
            _camera.fieldOfView = overview ? 46f : 44f;
            _camera.nearClipPlane = 0.3f;
            _camera.farClipPlane = 100f;
            transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
        }
    }
}