#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CLAX.Rendering
{
    internal sealed class BenchmarkPresentation
    {
        private readonly Camera _camera;
        private readonly DiagnosticCameraPresets _presets;
        private readonly bool _startupSlot;
        private readonly Deck _deck;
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
            _deck = Deck.Find(camera.gameObject.scene);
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
                    if (!CanExpand)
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

        internal void Release()
        {
            _deck?.Restore();
            if (_camera == null)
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

        private sealed class Deck
        {
            private static readonly Vector3 ExpandedPosition = new Vector3(0f, 0f, 28f);
            private static readonly Vector3 ExpandedScale = new Vector3(7f, 1f, 7f);
            private readonly Scene _scene;
            private readonly Transform _root;
            private readonly MeshFilter _filter;
            private readonly MeshRenderer _renderer;
            private readonly Mesh _mesh;
            private readonly Material _material;
            private readonly Shader _shader;
            private readonly Vector3 _position;
            private readonly Vector3 _scale;
            private readonly Quaternion _rotation;
            private readonly List<Material> _materials = new List<Material>(1);
            private readonly List<Renderer> _renderers = new List<Renderer>(1);
            private bool _expanded;

            internal int LayerBit => 1 << _root.gameObject.layer;

            internal static Deck Find(Scene scene)
            {
                GameObject target = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root.name != "Arena Deck")
                        continue;
                    if (target != null)
                        return null;
                    target = root;
                }

                if (target == null || !target.activeInHierarchy || target.transform.childCount != 0 ||
                    !target.TryGetComponent(out MeshFilter filter) ||
                    !target.TryGetComponent(out MeshRenderer renderer) ||
                    target.GetComponents<Renderer>().Length != 1 ||
                    !target.transform.position.Equals(Vector3.zero) ||
                    !target.transform.rotation.Equals(Quaternion.identity) ||
                    !target.transform.localScale.Equals(Vector3.one))
                    return null;

                Mesh mesh = filter.sharedMesh;
                Material material = renderer.sharedMaterial;
                if (mesh == null || mesh.name != "ArenaDeck" || mesh.vertexCount != 1322 ||
                    mesh.subMeshCount != 1 || mesh.GetIndexCount(0) != 1884 ||
                    !mesh.bounds.extents.Equals(new Vector3(10f, 0.165f, 5.2f)) ||
                    !mesh.bounds.center.Equals(new Vector3(0f, -0.165f, 0f)) ||
                    material == null || material.name != "ArenaDeck" ||
                    material.shader == null || !material.shader.isSupported || material.shader.name != "CLAX/Arena")
                    return null;

                var deck = new Deck(scene, filter, renderer);
                return deck.Matches(false) ? deck : null;
            }

            private Deck(Scene scene, MeshFilter filter, MeshRenderer renderer)
            {
                _scene = scene;
                _root = filter.transform;
                _filter = filter;
                _renderer = renderer;
                _mesh = filter.sharedMesh;
                _material = renderer.sharedMaterial;
                _shader = _material.shader;
                _position = _root.position;
                _rotation = _root.rotation;
                _scale = _root.localScale;
            }

            internal bool Matches(bool expanded)
            {
                if (expanded != _expanded || !_scene.isLoaded || _root == null ||
                    _root.gameObject.scene != _scene || !_root.gameObject.activeInHierarchy ||
                    _root.parent != null || _root.childCount != 0 || _renderer == null ||
                    !_renderer.enabled || _renderer.forceRenderingOff || _renderer.isPartOfStaticBatch ||
                    _filter == null || _mesh == null || _filter.sharedMesh != _mesh ||
                    _material == null || _shader == null || _material.shader != _shader ||
                    !_root.position.Equals(expanded ? ExpandedPosition : _position) ||
                    !_root.rotation.Equals(_rotation) ||
                    !_root.localScale.Equals(expanded ? ExpandedScale : _scale))
                    return false;

                _root.GetComponents(_renderers);
                _renderer.GetSharedMaterials(_materials);
                return _renderers.Count == 1 && _renderers[0] == _renderer &&
                    _materials.Count == 1 && _materials[0] == _material;
            }

            internal void Expand()
            {
                _expanded = true;
                _root.position = ExpandedPosition;
                _root.localScale = ExpandedScale;
            }

            internal void Restore()
            {
                if (!_expanded)
                    return;
                _expanded = false;
                if (_root == null || _root.parent != null || _root.gameObject.scene != _scene)
                    return;

                // Release each value only if it still belongs to this session.
                if (_root.position.Equals(ExpandedPosition))
                    _root.position = _position;
                if (_root.localScale.Equals(ExpandedScale))
                    _root.localScale = _scale;
            }
        }
    }
}
#endif