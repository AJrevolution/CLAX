#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal enum ArenaShot { Reference, Overview, Arena }
    internal enum ArenaEnvironment { Classic, Stadium }

    internal sealed class StadiumView
    {
        private readonly Camera _camera;
        private readonly Transform _root;
        private readonly Transform _shellNode, _seatNode;
        private readonly StadiumBinding _binding;
        private readonly MeshRenderer _shell, _seats;
        private readonly MeshFilter _shellFilter, _seatFilter;
        private readonly Mesh _structure, _audience;
        private readonly Material _material;
        private readonly Shader _shader;
        private readonly int _layer;
        private readonly string _conflict;
        private readonly List<Material> _materials = new List<Material>(4);

        internal StadiumView(Camera camera)
        {
            _camera = camera;
            var scene = camera.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                _conflict = "Waiting for arena scene";
                return;
            }
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                var binding = go.GetComponent<StadiumBinding>();
                if (go.name != "Arena Stadium" && !binding)
                    continue;
                if (_root || go.name != "Arena Stadium")
                {
                    _conflict = "Check stadium roots";
                    return;
                }
                _root = go.transform;
                _binding = binding;
            }
            if (!_root)
                return;

            _layer = _root.gameObject.layer;
            _shellNode = _root.Find("Structure");
            _seatNode = _root.Find("Audience");
            if (_root.GetComponent<Renderer>() || _root.childCount != PartCount)
            {
                _conflict = "Cannot isolate stadium hierarchy";
                return;
            }
            if (_shellNode)
            {
                _shell = _shellNode.GetComponent<MeshRenderer>();
                _shellFilter = _shellNode.GetComponent<MeshFilter>();
            }
            if (_seatNode)
            {
                _seats = _seatNode.GetComponent<MeshRenderer>();
                _seatFilter = _seatNode.GetComponent<MeshFilter>();
            }
            if (!_binding)
                return;
            _structure = _binding.StructureMesh;
            _audience = _binding.AudienceMesh;
            _material = _binding.Material;
            _shader = _material ? _material.shader : null;
            if (!_shader || _shader.name != "CLAX/Arena")
                _shader = null;
        }

        private int PartCount => (_shellNode ? 1 : 0) + (_seatNode ? 1 : 0);

        private bool Isolated(Transform node, MeshRenderer renderer)
        {
            if (!node)
                return !renderer;
            return node.parent == _root && node.childCount == 0 &&
                (renderer || !node.GetComponent<Renderer>());
        }

        internal int Baked => _binding && _seats && _binding.Audience == _seats &&
            _binding.AudienceMesh == _audience && _seatFilter && _seatFilter.sharedMesh == _audience
            ? StadiumBinding.Seats(_audience) : 0;

        private static bool Identity(Transform t) =>
            t.localPosition.Equals(Vector3.zero) && t.localRotation.Equals(Quaternion.identity) &&
            t.localScale.Equals(Vector3.one);

        private bool ValidPart(MeshRenderer renderer, MeshFilter filter, Mesh mesh)
        {
            if (!renderer || !filter || filter.sharedMesh != mesh || !renderer.gameObject.activeInHierarchy ||
                renderer.transform.parent != _root || renderer.transform.childCount != 0 ||
                renderer.gameObject.layer != _layer || !Identity(renderer.transform) ||
                renderer.forceRenderingOff || renderer.isPartOfStaticBatch || renderer.HasPropertyBlock() ||
                renderer.shadowCastingMode != ShadowCastingMode.Off || renderer.receiveShadows ||
                renderer.lightProbeUsage != LightProbeUsage.Off ||
                renderer.reflectionProbeUsage != ReflectionProbeUsage.Off)
                return false;
            renderer.GetSharedMaterials(_materials);
            return _materials.Count == 1 && _materials[0] == _material;
        }

        internal string Check(ArenaEnvironment environment, bool applied, bool requireWave = false)
        {
            if (_conflict != null)
                return _conflict;
            bool stadium = environment == ArenaEnvironment.Stadium;
            bool visible = applied && stadium;
            if ((_shell && _shell.enabled != visible) || (_seats && _seats.enabled != visible))
                return "Unexpected stadium visibility";
            if ((_root && (_root.parent || _root.childCount != PartCount ||
                _root.gameObject.scene != _camera.gameObject.scene)) ||
                !Isolated(_shellNode, _shell) || !Isolated(_seatNode, _seats))
                return "Stadium hierarchy changed";
            if (!stadium)
                return null;
            if (!_root || !_binding || !_binding.isActiveAndEnabled || !_shell || !_seats ||
                _binding.Structure != _shell || _binding.Audience != _seats)
                return "Stadium binding unavailable";
            if (!Identity(_root) || _root.gameObject.layer != _layer ||
                (_camera.cullingMask & (1 << _layer)) == 0)
                return "Check stadium transform or layer";
            if (!_material || !_shader || _binding.Material != _material || _material.shader != _shader ||
                _material.renderQueue > 2500 || _material.FindPass("ArenaGBuffer") < 0 ||
                !_material.GetShaderPassEnabled("ClaxGBuffer"))
                return "Check arena material";
            if (_binding.StructureMesh != _structure || !StadiumBinding.ValidStructure(_structure) ||
                !ValidPart(_shell, _shellFilter, _structure))
                return "Check stadium structure";
            if (Baked == 0 || !ValidPart(_seats, _seatFilter, _audience))
                return "Check stadium audience";
            if (requireWave && !StadiumBinding.SupportsWave(_audience))
                return "Refresh Stadium Audience for Duel";
            return null;
        }

        internal string Apply(ArenaEnvironment environment)
        {
            bool committed = false;
            try
            {
                string reason = Check(environment, false);
                if (reason != null)
                    return reason;
                if (environment == ArenaEnvironment.Stadium)
                {
                    _shell.enabled = true;
                    _seats.enabled = true;
                }
                reason = Check(environment, true);
                committed = reason == null;
                return reason;
            }
            finally
            {
                if (!committed)
                    Hide();
            }
        }

        internal void Hide()
        {
            if (_shell && _shell.enabled) _shell.enabled = false;
            if (_seats && _seats.enabled) _seats.enabled = false;
        }
    }
}
#endif