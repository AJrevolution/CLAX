#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;

namespace CLAX.Rendering
{
    internal sealed class BenchmarkPresentation
    {
        private readonly Camera _camera;
        private readonly DiagnosticCameraPresets _presets;
        private readonly bool _startupSlot;
        private readonly ArenaDeckLease _deck;
        private readonly Vector3 _startupPosition;
        private readonly Quaternion _startupRotation;
        private readonly float _startupFov;
        private readonly float _startupFar;
        private Vector3 _position;
        private Quaternion _rotation;
        private float _fov;
        private float _far;
        private Matrix4x4 _view;
        private bool _ranks;

        internal bool Overview { get; private set; }
        internal int Revision { get; private set; }
        internal bool CanExpand => _deck != null && _deck.Matches(_ranks) &&
            _camera != null && (_camera.cullingMask & _deck.LayerBit) != 0;

        internal BenchmarkPresentation(Camera camera, DiagnosticCameraPresets presets)
        {
            _camera = camera;
            _presets = presets;
            _startupSlot = presets.IsOverview;
            _deck = ArenaDeckLease.Find(camera.gameObject.scene);
            Remember(_startupSlot);
            _startupPosition = _position;
            _startupRotation = _rotation;
            _startupFov = _fov;
            _startupFar = _far;
        }

        private void Remember(bool overview)
        {
            Overview = overview;
            _position = _camera.transform.position;
            _rotation = _camera.transform.rotation;
            _fov = _camera.fieldOfView;
            _far = _camera.farClipPlane;
            _view = _camera.worldToCameraMatrix;
            Revision++;
        }

        private bool OwnsView() =>
            _camera != null && _presets != null && _presets.IsOverview == Overview &&
            _camera.transform.position.Equals(_position) && _camera.transform.rotation.Equals(_rotation) &&
            _camera.fieldOfView == _fov && _camera.farClipPlane == _far &&
            _camera.nearClipPlane == 0.3f && !_camera.orthographic &&
            _camera.worldToCameraMatrix.Equals(_view);

        internal bool Matches(bool ranks) =>
            ranks == _ranks && OwnsView() && _presets.isActiveAndEnabled &&
            _camera.isActiveAndEnabled && _camera.targetTexture == null && _camera.targetDisplay == 0 &&
            _camera.rect == new Rect(0f, 0f, 1f, 1f) && (!ranks || CanExpand);

        internal void ValidateCapture()
        {
            int width = _camera.pixelWidth;
            int height = _camera.pixelHeight;
            if (!Matches(true) || width <= 0 || height <= 0 ||
                Mathf.Abs(_fov - (Overview ? 50f : 44f)) > 1e-4f || _far != (Overview ? 180f : 100f))
                throw new InvalidOperationException("Unexpected Ranks camera.");

            var expected = Matrix4x4.Perspective(_fov, (float)width / height, 0.3f, _far);
            var actual = _camera.projectionMatrix;
            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(_position, _rotation, Vector3.one).inverse;
            for (int i = 0; i < 16; i++)
                if (!(Mathf.Abs(expected[i] - actual[i]) <= 1e-4f &&
                    Mathf.Abs(view[i] - _view[i]) <= 1e-4f))
                    throw new InvalidOperationException("Check the Ranks view and projection.");
        }

        internal void Apply(bool ranks, bool overview)
        {
            if (!Matches(_ranks))
                throw new InvalidOperationException("Benchmark view or deck ownership changed.");
            if (ranks == _ranks && overview == Overview)
                return;

            if (ranks != _ranks)
            {
                if (ranks)
                {
                    if (!CanExpand || !_deck.CanAcquire(_camera))
                        throw new InvalidOperationException("Ranks requires the original Arena Deck.");
                    _deck.Expand();
                }
                else
                    _deck.Restore();
                _ranks = ranks;
            }

            _presets.SelectBenchmark(ranks, overview);
            Remember(overview);
            if (!Matches(ranks))
                throw new InvalidOperationException("Benchmark presentation did not apply.");
        }

        internal void Release(bool ownsInput)
        {
            _deck?.Restore();
            if (!ownsInput || _camera == null)
                return;

            if (OwnsView())
            {
                _presets.SelectBenchmark(false, _startupSlot);
                return;
            }

            if (_camera.transform.position.Equals(_position))
                _camera.transform.position = _startupPosition;
            if (_camera.transform.rotation.Equals(_rotation))
                _camera.transform.rotation = _startupRotation;
            if (_camera.fieldOfView == _fov)
                _camera.fieldOfView = _startupFov;
            if (_camera.farClipPlane == _far)
                _camera.farClipPlane = _startupFar;
        }
    }
}
#endif