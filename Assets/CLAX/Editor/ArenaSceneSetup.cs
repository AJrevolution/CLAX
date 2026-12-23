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
    internal static class ArenaSceneSetup
    {
        private const string ScenePath = "Assets/CLAX/Scenes/VulkanBringUp.unity";
        private const string DeckName = "Arena Deck";
        private const string Action = "Set up CLAX arena";

        [MenuItem("CLAX/Assets/Set Up Arena Scene")]
        private static void Configure()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.sceneCount != 1 ||
                scene.path != ScenePath || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Open only VulkanBringUp in Edit Mode.");

            var roots = scene.GetRootGameObjects();
            var main = roots.Single(o => o.name == "Main Camera");
            var camera = main.GetComponent<Camera>();
            var presets = main.GetComponent<DiagnosticCameraPresets>();
            if (!camera || !main.CompareTag("MainCamera") || !camera.isActiveAndEnabled ||
                !presets || !presets.enabled || camera.targetTexture || camera.targetDisplay != 0)
                throw new InvalidOperationException("Check the original camera and presets.");

            var diagnostics = new[] { "Diagnostic Capsule", "Diagnostic Cube", "Diagnostic Sphere" }
                .Select(name => roots.Single(o => o.name == name)).ToArray();
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArenaMeshBaker.MeshPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(ArenaMeshBaker.MaterialPath);
            if (!mesh || !material || !material.shader || material.shader.name != "CLAX/Arena")
                throw new InvalidOperationException("Bake the arena first.");

            var deck = roots.SingleOrDefault(o => o.name == DeckName);
            if (deck && (deck.transform.childCount != 0 || deck.GetComponents<Component>().Length != 3 ||
                !deck.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh != mesh ||
                !deck.TryGetComponent<MeshRenderer>(out var existing) ||
                existing.sharedMaterials.Length != 1 || existing.sharedMaterial != material))
                throw new InvalidOperationException("Check the existing Arena Deck root.");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Action);
            if (!deck)
            {
                deck = new GameObject(DeckName, typeof(MeshFilter), typeof(MeshRenderer));
                Undo.RegisterCreatedObjectUndo(deck, Action);
            }

            var renderer = deck.GetComponent<MeshRenderer>();
            var meshFilter = deck.GetComponent<MeshFilter>();
            Undo.RecordObjects(new UnityEngine.Object[]
                { camera, main.transform, deck, deck.transform, renderer, meshFilter }, Action);
            foreach (GameObject diagnostic in diagnostics)
            {
                Undo.RecordObject(diagnostic, Action);
                diagnostic.SetActive(false);
            }

            var eye = new Vector3(1.5f, 5f, -7.4f);
            var target = new Vector3(0f, 0.65f, -1.45f);
            main.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
            camera.orthographic = false;
            camera.fieldOfView = 44f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 100f;
            camera.backgroundColor = new Color32(0x0B, 0x11, 0x1C, 255);

            deck.SetActive(true);
            deck.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            deck.transform.localScale = Vector3.one;
            meshFilter.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { material };
            renderer.enabled = true;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}