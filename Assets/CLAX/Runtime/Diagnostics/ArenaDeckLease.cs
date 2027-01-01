#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CLAX.Rendering
{
    internal sealed class ArenaDeckLease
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
        private readonly int _layer;
        private int _rootCount;

        internal bool CanAcquire(Camera camera)
        {
            if (!camera || !Matches(false) || camera.gameObject.scene != _scene ||
                (camera.cullingMask & LayerBit) == 0)
                return false;
            var current = Find(_scene);
            return current != null && current._root == _root && current._mesh == _mesh &&
                current._material == _material && current._shader == _shader;
        }

        internal int LayerBit => 1 << _root.gameObject.layer;

        internal static ArenaDeckLease Find(Scene scene)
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

            var deck = new ArenaDeckLease(scene, filter, renderer);
            // Discovery can run before the scene finishes loading.
            return deck.Matches(false, true) ? deck : null;
        }

        private ArenaDeckLease(Scene scene, MeshFilter filter, MeshRenderer renderer)
        {
            _scene = scene;
            _root = filter.transform;
            _layer = _root.gameObject.layer;
            _filter = filter;
            _renderer = renderer;
            _mesh = filter.sharedMesh;
            _material = renderer.sharedMaterial;
            _shader = _material.shader;
            _position = _root.position;
            _rotation = _root.rotation;
            _scale = _root.localScale;
        }

        internal bool Matches(bool expanded, bool discovering = false)
        {
            if (expanded != _expanded || (!discovering && !_scene.isLoaded) ||
                (expanded && _scene.rootCount != _rootCount) || _root == null ||
                _root.gameObject.layer != _layer ||
                _root.gameObject.scene != _scene || !_root.gameObject.activeInHierarchy ||
                _root.parent != null || _root.childCount != 0 || _renderer == null ||
                !_renderer.enabled || _renderer.forceRenderingOff || _renderer.isPartOfStaticBatch ||
                _filter == null || _mesh == null || _filter.sharedMesh != _mesh ||
                _material == null || _shader == null || _material.shader != _shader ||
                !_shader.isSupported || _material.renderQueue > 2500 ||
                !_material.GetShaderPassEnabled("ClaxGBuffer") || _material.FindPass("ArenaGBuffer") < 0 ||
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
            _rootCount = _scene.rootCount;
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
#endif