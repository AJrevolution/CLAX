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
            _camera.orthographic = false;
            _camera.fieldOfView = 60f;
            _camera.nearClipPlane = 0.3f;
            _camera.farClipPlane = 100f;

            if (preset == Preset.Reference)
            {
                transform.SetPositionAndRotation(new Vector3(0f, 1.5f, -7f), Quaternion.identity);
            }
            else
            {
                var position = new Vector3(7f, 4f, -4f);
                var target = new Vector3(0f, 1.5f, 0f);
                transform.SetPositionAndRotation(position,
                    Quaternion.LookRotation(target - position, Vector3.up));
            }
        }
    }
}