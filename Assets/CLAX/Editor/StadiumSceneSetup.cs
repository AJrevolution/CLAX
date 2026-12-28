using System;
using System.Linq;
using CLAX.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CLAX.Editor
{
    internal static class StadiumSceneSetup
    {
        private const string Action = "Set up CLAX stadium";
        private const string Root = "Arena Stadium";

        [MenuItem("CLAX/Assets/Set Up Stadium")]
        private static void Configure()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.sceneCount != 1 ||
                scene.path != "Assets/CLAX/Scenes/VulkanBringUp.unity" ||
                PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Open only VulkanBringUp in Edit Mode.");

            var roots = scene.GetRootGameObjects();
            var all = roots.SelectMany(o => o.GetComponentsInChildren<Transform>(true)).ToArray();
            var main = roots.Single(o => o.name == "Main Camera");
            var camera = main.GetComponent<Camera>();
            var presets = main.GetComponent<DiagnosticCameraPresets>();
            if (!camera || !camera.isActiveAndEnabled || !main.CompareTag("MainCamera") ||
                !presets || !presets.enabled || camera.targetTexture || camera.targetDisplay != 0 ||
                camera.rect != new Rect(0, 0, 1, 1))
                throw new InvalidOperationException("Check the main camera and presets.");

            Mesh a = StadiumMeshBaker.Existing(StadiumMeshBaker.StructurePath, "StadiumStructure");
            Mesh b = StadiumMeshBaker.Existing(StadiumMeshBaker.AudiencePath, "StadiumAudience");
            if (!StadiumBinding.ValidStructure(a) || StadiumBinding.Seats(b) != 192)
                throw new InvalidOperationException("Bake both stadium meshes first.");
            Material material = StadiumMeshBaker.RequireDeckMaterial();
            var deck = roots.Single(o => o.name == "Arena Deck");
            int layer = deck.layer;
            var deckMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArenaMeshBaker.MeshPath);
            if (!deckMesh || !deck.activeInHierarchy || deck.transform.childCount != 0 ||
                !deck.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh != deckMesh ||
                !deck.TryGetComponent<MeshRenderer>(out var renderer) || !renderer.enabled ||
                renderer.sharedMaterial != material || (camera.cullingMask & (1 << layer)) == 0)
                throw new InvalidOperationException("Check the deck and camera layer.");

            Transform root = all.SingleOrDefault(t => t.name == Root);
            Transform shell = all.SingleOrDefault(t => t.name == "Structure");
            Transform seats = all.SingleOrDefault(t => t.name == "Audience");
            if (all.Any(t => t != root && t.GetComponent<StadiumBinding>()))
                throw new InvalidOperationException("A different object owns a stadium binding.");

            StadiumBinding binding = null;
            if (root)
            {
                if (root.parent || root.childCount != 2 || PrefabUtility.IsPartOfAnyPrefab(root.gameObject) ||
                    root.GetComponents<Component>().Length != 2 ||
                    !root.TryGetComponent(out binding) || !binding.enabled)
                    throw new InvalidOperationException("Unexpected Arena Stadium root.");
                ValidatePart(root, shell, binding.Structure, a, material);
                ValidatePart(root, seats, binding.Audience, b, material);
                if (binding.Material != material || binding.StructureMesh != a || binding.AudienceMesh != b)
                    throw new InvalidOperationException("Resolve conflicting stadium references.");
            }
            else if (shell || seats)
                throw new InvalidOperationException("Resolve the Structure or Audience name conflict.");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Action);
            try
            {
                if (!root)
                {
                    root = Create(Root, null);
                    binding = Undo.AddComponent<StadiumBinding>(root.gameObject);
                    shell = Create("Structure", root);
                    seats = Create("Audience", root);
                }
                Place(root, layer);
                MeshRenderer structure = ConfigurePart(shell, layer, a, material);
                MeshRenderer audience = ConfigurePart(seats, layer, b, material);
                var so = new SerializedObject(binding);
                so.FindProperty("_structure").objectReferenceValue = structure;
                so.FindProperty("_audience").objectReferenceValue = audience;
                so.FindProperty("_structureMesh").objectReferenceValue = a;
                so.FindProperty("_audienceMesh").objectReferenceValue = b;
                so.FindProperty("_material").objectReferenceValue = material;
                so.ApplyModifiedProperties();
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private static void ValidatePart(Transform root, Transform part, MeshRenderer expected,
            Mesh mesh, Material material)
        {
            if (!part || part.parent != root || part.childCount != 0 ||
                PrefabUtility.IsPartOfAnyPrefab(part.gameObject) || part.GetComponents<Component>().Length != 3 ||
                !part.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh != mesh ||
                !part.TryGetComponent<MeshRenderer>(out var renderer) || renderer != expected ||
                renderer.sharedMaterials.Length != 1 || renderer.sharedMaterial != material)
                throw new InvalidOperationException("Unexpected stadium child or asset.");
        }

        private static Transform Create(string name, Transform parent)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, Action);
            if (parent)
            {
                Undo.SetTransformParent(go.transform, parent, Action);
                Undo.AddComponent<MeshFilter>(go);
                Undo.AddComponent<MeshRenderer>(go);
            }
            return go.transform;
        }

        private static void Place(Transform t, int layer)
        {
            Undo.RecordObject(t.gameObject, Action);
            Undo.RecordObject(t, Action);
            t.gameObject.layer = layer;
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            t.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            t.localScale = Vector3.one;
            t.gameObject.SetActive(true);
        }

        private static MeshRenderer ConfigurePart(Transform part, int layer, Mesh mesh, Material material)
        {
            Place(part, layer);
            var filter = part.GetComponent<MeshFilter>();
            var renderer = part.GetComponent<MeshRenderer>();
            Undo.RecordObject(filter, Action);
            Undo.RecordObject(renderer, Action);
            filter.sharedMesh = mesh;
            renderer.enabled = false;
            renderer.forceRenderingOff = false;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }
    }
}