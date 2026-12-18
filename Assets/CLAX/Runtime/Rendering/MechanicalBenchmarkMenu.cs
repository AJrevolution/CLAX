#if UNITY_EDITOR || DEVELOPMENT_BUILD

using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    public sealed class MechanicalBenchmarkMenu : MonoBehaviour
    {
        private static readonly int[] Counts =
        {
            1, 32, 128, 512, 1024, 2048
        };

        private static readonly string[] CountLabels =
        {
            "1", "32", "128", "512", "1024", "2048"
        };

        private static readonly string[] ModeLabels =
        {
            "Rigid", "VAT"
        };

        private ClaxRenderPipelineAsset _original;
        private ClaxRenderPipelineAsset _runtime;

        private RenderPipelineAsset _originalQualityOverride;

        private int _mode;
        private int _countIndex = 1;
        private int _frame = -1;

        private bool _motion;
        private bool _culling;
        private bool _visible = true;
        private bool _applying;

        private string _status = "Ready";

        private void Start()
        {
            _original = GraphicsSettings.currentRenderPipeline
                as ClaxRenderPipelineAsset;

            if (_original == null)
            {
                Debug.LogError(
                    "[CLAX][Benchmark] CLAX pipeline not found.");

                enabled = false;
                return;
            }

            _originalQualityOverride =
                QualitySettings.renderPipeline;
        }

        private void OnGUI()
        {
            Matrix4x4 previousMatrix = GUI.matrix;

            float scale = Mathf.Min(
                Screen.width / 960f,
                Screen.height / 540f);

            GUI.matrix = Matrix4x4.Scale(
                new Vector3(scale, scale, 1f));

            if (!_visible)
            {
                if (GUI.Button(
                    new Rect(10, 10, 110, 40),
                    "Benchmark"))
                {
                    _visible = true;
                }

                GUI.matrix = previousMatrix;
                return;
            }

            GUILayout.BeginArea(
                new Rect(10, 10, 480, 510),
                GUI.skin.box);

            GUILayout.Label("CLAX Animation Benchmark");

            GUILayout.Space(8);
            GUILayout.Label("Representation");

            _mode = GUILayout.SelectionGrid(
                _mode, ModeLabels, 2,
                GUILayout.Height(38));

            GUILayout.Space(8);
            GUILayout.Label("Instance count");

            _countIndex = GUILayout.SelectionGrid(
                _countIndex, CountLabels, 3,
                GUILayout.Height(76));

            GUILayout.Space(8);

            GUILayout.Label(
                _frame == -1
                    ? "Animation: Loop"
                    : $"Animation: Frame {_frame}");

            _frame = Mathf.RoundToInt(
                GUILayout.HorizontalSlider(
                    _frame, -1, 15));

            if (GUILayout.Button(
                "Loop animation",
                GUILayout.Height(30)))
            {
                _frame = -1;
            }

            GUILayout.Space(8);

            _motion = GUILayout.Toggle(
                _motion, "Root motion");

            _culling = GUILayout.Toggle(
                _culling, "Instance culling");

            GUILayout.Space(8);

            GUI.enabled = !_applying && _original != null;

            if (GUILayout.Button(
                "Apply configuration",
                GUILayout.Height(42)))
            {
                _applying = true;
                StartCoroutine(ApplyConfiguration());
            }

            GUI.enabled = true;

            if (GUILayout.Button(
                "Hide menu",
                GUILayout.Height(36)))
            {
                _visible = false;
            }

            GUILayout.Label(_status);

            GUILayout.EndArea();

            GUI.matrix = previousMatrix;
        }

        private IEnumerator ApplyConfiguration()
        {
            MechanicalProbeMode mode = _mode == 0
                ? MechanicalProbeMode.Rigid
                : MechanicalProbeMode.Vat;

            int count = Counts[_countIndex];
            int frame = _frame;
            bool motion = _motion;
            bool culling = _culling;

            var next = Instantiate(_original);

            next.name = "CLAX Benchmark Runtime";
            next.hideFlags = HideFlags.DontSave;

            next.ApplyBenchmarkConfiguration(
                mode, count, frame, motion, culling);

            var previous = _runtime;

            // Switch to a new asset identity so Unity
            // recreates the active render pipeline.
            QualitySettings.renderPipeline = next;

            _runtime = next;

            // Allow the pipeline transition to occur.
            yield return null;
            yield return new WaitForEndOfFrame();

            if (previous != null)
                Destroy(previous);

            _status =
                $"{mode} | Count={count} | Frame={frame}";

            Debug.Log(
                $"[CLAX][Benchmark] Requested; " +
                $"Representation={mode}; " +
                $"Count={count}; Frame={frame}; " +
                $"Motion={motion}; Culling={culling}; " +
                $"API={SystemInfo.graphicsDeviceType}");

            _applying = false;
            _visible = false;
        }

        private void OnDestroy()
        {
            if (_runtime == null)
                return;

            if (QualitySettings.renderPipeline == _runtime)
            {
                QualitySettings.renderPipeline =
                    _originalQualityOverride;
            }

            Destroy(_runtime);
            _runtime = null;
        }
    }
}

#endif