#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CLAX.Rendering
{
    public sealed class BenchmarkBootstrap : MonoBehaviour
    {
        private const string ScenePath = "Assets/CLAX/Scenes/VulkanBringUp.unity";
        private BenchmarkController _owner;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!Application.isPlaying)
                return;
            var host = new GameObject("CLAX Benchmark Bootstrap");
            DontDestroyOnLoad(host);
            host.AddComponent<BenchmarkBootstrap>();
        }

        private void OnEnable()
        {
            SceneManager.activeSceneChanged += SceneChanged;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += PlayModeChanged;
#endif
            SceneChanged(default, SceneManager.GetActiveScene());
        }

#if UNITY_EDITOR
        private void PlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
                StopSession();
        }
#endif

        private void OnApplicationQuit()
        {
            enabled = false;
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= SceneChanged;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= PlayModeChanged;
#endif
            StopSession();
#if !UNITY_EDITOR
            if (s_draining)
                CancelDrain();
#endif
        }

        private void StopSession()
        {
            _startAfterCleanup = false;
            if (_owner == null)
                return;

            _owner.enabled = false;
            Destroy(_owner.gameObject);
            _owner = null;
        }

        private void SceneChanged(Scene previous, Scene scene)
        {
            StopSession();
            if (!Application.isPlaying || scene.path != ScenePath)
                return;

            if (Application.unityVersion == "6000.5.6f1" || Application.unityVersion == "6000.5.7f1")
            {
                Debug.LogWarning("[CLAX][Benchmark] Inactive asset disposal requires the Unity patch.");
                return;
            }

            if (s_draining)
            {
                _startAfterCleanup = true;
                return;
            }
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i] != null && Slots[i].Asset == null)
                    Slots[i] = null;
            }
            if (Pending)
            {
                Debug.LogWarning("[CLAX][Benchmark] Previous retirement is unresolved. Session disabled.");
                return;
            }

            Camera target = null;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var camera in root.GetComponentsInChildren<Camera>())
            {
                if (!camera.isActiveAndEnabled || camera.cameraType != CameraType.Game ||
                    !camera.CompareTag("MainCamera"))
                    continue;
                if (target != null)
                {
                    Debug.LogWarning("[CLAX][Benchmark] Multiple active main Game cameras.");
                    return;
                }
                target = camera;
            }

            if (target == null || target.targetTexture != null || target.targetDisplay != 0 ||
                target.rect != new Rect(0f, 0f, 1f, 1f) ||
                !target.TryGetComponent(out DiagnosticCameraPresets presets) ||
                !presets.isActiveAndEnabled || presets.ConsumeToggle != null)
            {
                Debug.LogWarning("[CLAX][Benchmark] Require one full-screen main camera on display 0 with available presets.");
                return;
            }

            var source = GraphicsSettings.currentRenderPipeline as ClaxRenderPipelineAsset;
            if (source != null && source.StoredRequested)
            {
                Debug.Log("[CLAX][Benchmark] Stored view selected. Set Stored View to Off for benchmarks.");
                return;
            }
            if (source == null || !source.BenchmarkCompatible || source.Snapshot.Count == 0)
            {
                Debug.LogWarning("[CLAX][Benchmark] Require CLAX indirect instances, count > 0 and native proof off.");
                return;
            }

            try
            {
                source.ValidateBenchmark(source.Snapshot);
                var host = new GameObject("CLAX Benchmark");
                _owner = host.AddComponent<BenchmarkController>();
                _owner.Initialize(this, source, target, presets);
            }
            catch (System.Exception error)
            {
                StopSession();
                Debug.LogWarning($"[CLAX][Benchmark] {error.Message}");
            }
        }

        private sealed class Retirement
        {
            internal readonly ClaxRenderPipelineAsset Asset;
            internal readonly long Request;
            internal readonly long Deadline = System.Diagnostics.Stopwatch.GetTimestamp() +
                5L * System.Diagnostics.Stopwatch.Frequency;
            internal bool Requested;
            internal string Failure;

            internal Retirement(ClaxRenderPipelineAsset asset, long request)
            {
                Asset = asset;
                Request = request;
            }

            internal void Block(string reason)
            {
                if (Failure != null)
                    return;

                Failure = $"Retirement #{Request} blocked by {reason}";
                Debug.LogError($"[CLAX][Benchmark] {Failure}", Asset);
            }
        }

        // Teardown can detach both sides of an unfinished switch.
        private static readonly Retirement[] Slots = new Retirement[2];
        private static bool s_draining;
        private bool _startAfterCleanup;

        internal bool Pending => Slots[0] != null || Slots[1] != null;
        internal string RetirementFailure => Slots[0]?.Failure ?? Slots[1]?.Failure;

        internal static string ReferenceOwner(ClaxRenderPipelineAsset asset, int allowedLevel)
        {
            if (asset == null)
                return null;
            if (ReferenceEquals(GraphicsSettings.defaultRenderPipeline, asset))
                return "Graphics default";

            for (int i = 0; i < QualitySettings.count; i++)
            {
                if (i != allowedLevel && ReferenceEquals(QualitySettings.GetRenderPipelineAssetAt(i), asset))
                    return $"quality slot {i}";
            }
            return null;
        }

        internal void Retire(ClaxRenderPipelineAsset asset, long request, bool conflictReported = false)
        {
            if (asset == null)
                return;

            foreach (var item in Slots)
                if (item != null && ReferenceEquals(item.Asset, asset))
                    return;

            int index = Slots[0] == null ? 0 : 1;
            if (Slots[index] != null)
                throw new System.InvalidOperationException("Both retirement slots are occupied.");

            Slots[index] = new Retirement(asset, request);
            if (conflictReported)
            {
                Slots[index].Failure = "Ownership conflict reported by session";
                return;
            }
            if (s_draining)
                return;

            s_draining = true;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += Drain;
            UnityEditor.EditorApplication.quitting += CancelDrain;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += CancelDrain;
#endif
        }

        private static void EndDrain()
        {
            s_draining = false;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= Drain;
            UnityEditor.EditorApplication.quitting -= CancelDrain;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= CancelDrain;
#endif
        }

        private static void CancelDrain()
        {
            EndDrain();
            foreach (var item in Slots)
                if (item != null && item.Asset != null)
                    item.Block("shutdown before release was observed");
        }

        private static void Drain()
        {
            bool waiting = false;
            for (int i = 0; i < Slots.Length; i++)
            {
                var item = Slots[i];
                if (item == null || item.Failure != null)
                    continue;

                try
                {
                    if (item.Asset != null)
                        Advance(item);
                }
                catch (System.Exception error)
                {
                    item.Block(error.Message);
                }

                if (item.Asset == null)
                    Slots[i] = null;
                else if (item.Failure == null)
                    waiting = true;
            }
            if (!waiting)
                EndDrain();
        }

        private static void Advance(Retirement item)
        {
            var asset = item.Asset;
            bool expired = System.Diagnostics.Stopwatch.GetTimestamp() >= item.Deadline;
            if (item.Requested)
            {
                if (expired)
                    item.Block("native object still live after Destroy");
                return;
            }

            string owner = ReferenceOwner(asset, -1);
            if (owner != null)
            {
                item.Block(owner);
                return;
            }

            var effective = GraphicsSettings.currentRenderPipeline;
            var current = RenderPipelineManager.currentPipeline;
            string wait = null;
            if (ReferenceEquals(effective, asset))
                wait = "effective pipeline asset";
            else if (current is ClaxRenderPipeline clax &&
                (clax.Source == null || ReferenceEquals(clax.Source, asset) ||
                 !ReferenceEquals(clax.Source, effective)))
                wait = $"current CLAX source, generation {clax.Generation}";
            else if (current != null && (current.disposed || !RenderPipelineManager.pipelineSwitchCompleted))
                wait = "incomplete pipeline switch";
            else if (current == null && effective != null && Application.isPlaying)
                wait = "no current pipeline for the effective asset";

            if (expired)
            {
                item.Block(wait ?? "cleanup deadline");
                return;
            }
            if (wait != null)
                return;

            item.Requested = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                DestroyImmediate(asset);
                return;
            }
#endif
            Destroy(asset);
        }

        private void LateUpdate()
        {
#if !UNITY_EDITOR
            if (s_draining)
                Drain();
#endif
            if (_startAfterCleanup && !s_draining)
                SceneChanged(default, SceneManager.GetActiveScene());
        }
    }
}
#endif