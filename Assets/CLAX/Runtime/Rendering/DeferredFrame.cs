using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    internal sealed class DeferredFrame
    {
        internal static readonly int VP = Shader.PropertyToID("_ClaxStoredVP");
        private static readonly int Display = Shader.PropertyToID("_ClaxDisplay");
        private static readonly int DepthRows = Shader.PropertyToID("_ClaxDepthRows");
        private static readonly int ClipToView = Shader.PropertyToID("_ClaxClipToView");
        private static readonly int ViewToWorld = Shader.PropertyToID("_ClaxViewToWorld");
        private static readonly int CameraWS = Shader.PropertyToID("_ClaxCameraWS");
        private static readonly int SunDirection = Shader.PropertyToID("_ClaxSunDirection");
        private static readonly int SunRGB = Shader.PropertyToID("_ClaxSunRGB");
        private static readonly int PointPositionRadius = Shader.PropertyToID("_ClaxPointPositionRadius");
        private static readonly int PointRGB = Shader.PropertyToID("_ClaxPointRGB");
        private static readonly int Planes = Shader.PropertyToID("_ClaxPlanes");
        private static readonly int ParticleView = Shader.PropertyToID("_ClaxParticleView");
        private static readonly int LogicalProjection = Shader.PropertyToID("_ClaxLogicalProjection");

        private Vector4 _display;
        private Vector4 _depthRows;
        private Vector4 _planes;
        private Matrix4x4 _clipToView;
        private Matrix4x4 _viewToWorld;

        private static class ArenaPoint
        {
            internal static readonly Vector4 PositionRadius = new Vector4(-1.25f, 3f, -4f, 5.5f);
            internal static readonly Vector4 RGB = new Vector4(0.50f, 0.75f, 1f, 0f);
        }

        private Vector4 _sunDirection;
        private Vector4 _sunRGB;
        private bool _hasSun;
        private bool? _submittedSun;

        internal Matrix4x4 GeometryVP { get; private set; }
        internal bool SunChanged => _submittedSun != _hasSun;
        internal void Reset() => _submittedSun = null;

        internal static bool SupportsProjection(Camera camera)
        {
            Matrix4x4 p = camera.projectionMatrix;
            if (camera.orthographic || !(camera.nearClipPlane > 0f && camera.farClipPlane > camera.nearClipPlane))
                return false;

            for (int i = 0; i < 16; i++)
                if (float.IsNaN(p[i]) || float.IsInfinity(p[i]))
                    return false;

            return p.m00 > 0f && p.m11 > 0f && p.m20 == 0f && p.m21 == 0f &&
                p.m30 == 0f && p.m31 == 0f && p.m32 == -1f && p.m33 == 0f &&
                Mathf.Abs(p.determinant) > 1e-8f;
        }

        internal static bool GeometryReady(Camera camera, int count, GpuInstanceRenderer agents,
            out string reason)
        {
            if (!DeckReady(camera))
            {
                reason = "Check Arena Deck, baked normals and the ClaxGBuffer pass.";
                return false;
            }
            if (count == 0)
            {
                reason = null;
                return true;
            }
            if (agents == null)
            {
                reason = "Enable GPU instances or set count to zero.";
                return false;
            }
            return agents.TryResolveStoredPass(out reason);
        }

        private static bool DeckReady(Camera camera)
        {
            foreach (GameObject root in camera.gameObject.scene.GetRootGameObjects())
            {
                if (root.name != "Arena Deck")
                    continue;
                if (!root.activeInHierarchy || (camera.cullingMask & (1 << root.layer)) == 0 ||
                    !root.TryGetComponent<MeshRenderer>(out var renderer) || !renderer.enabled ||
                    renderer.forceRenderingOff || !root.TryGetComponent<MeshFilter>(out var filter))
                    return false;

                Mesh mesh = filter.sharedMesh;
                Material mat = renderer.sharedMaterial;
                return mesh && mesh.subMeshCount == 1 && mesh.HasVertexAttribute(VertexAttribute.Normal)
                    && mesh.HasVertexAttribute(VertexAttribute.Color) && mat && mat.shader
                    && mat.shader.isSupported && mat.shader.name == "CLAX/Arena"
                    && mat.renderQueue <= RenderQueueRange.opaque.upperBound
                    && mat.FindPass("ArenaGBuffer") >= 0 && mat.GetShaderPassEnabled("ClaxGBuffer");
            }
            return false;
        }

        internal void Prepare(Camera camera, CullingResults culling, StoredGBufferView view,
            MaterialPropertyBlock block, MaterialPropertyBlock presentation = null)
        {
            Matrix4x4 logical = camera.projectionMatrix;
            Matrix4x4 gpu = GL.GetGPUProjectionMatrix(logical, true);
            GeometryVP = gpu * camera.worldToCameraMatrix;

            bool rowZeroTop = SystemInfo.graphicsUVStartsAtTop == (gpu.m11 * logical.m11 > 0f);
            _display = new Vector4(camera.pixelWidth, camera.pixelHeight, (int)view, rowZeroTop ? 1f : 0f);
            _depthRows = new Vector4(gpu.m22, gpu.m23, gpu.m32, gpu.m33);
            _clipToView = logical.inverse;
            if (presentation != null)
            {
                presentation.SetVector(Display, _display);
                presentation.SetMatrix(ClipToView, _clipToView);
            }

            bool compute = view == StoredGBufferView.ComputeLit;
            if (!compute)
            {
                block.SetVector(Display, _display);
                block.SetVector(DepthRows, _depthRows);
                block.SetMatrix(ClipToView, _clipToView);
            }

            if (view != StoredGBufferView.Lit && view != StoredGBufferView.NativeLit &&
                view != StoredGBufferView.CompactLit && view != StoredGBufferView.MatchedFragment &&
                !StoredGBuffer.UsesField(view) && !compute)
                return;

            _planes = new Vector4(camera.nearClipPlane, camera.farClipPlane, 0f, 0f);
            _viewToWorld = camera.cameraToWorldMatrix;
            SelectSun(culling);
            if (compute)
                return;

            if (view == StoredGBufferView.MatchedFragment)
                block.SetVector(Planes, _planes);
            block.SetMatrix(ViewToWorld, _viewToWorld);
            block.SetVector(CameraWS, _viewToWorld.GetColumn(3));
            block.SetVector(SunDirection, _sunDirection);
            block.SetVector(SunRGB, _sunRGB);
            block.SetVector(PointPositionRadius, ArenaPoint.PositionRadius);
            block.SetVector(PointRGB, ArenaPoint.RGB);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void ApplyArenaLighting(MaterialPropertyBlock block, Vector3 sun, Vector3 point)
        {
            block.SetVector(SunRGB, ScaleRGB(_sunRGB, sun));
            block.SetVector(PointRGB, ScaleRGB(ArenaPoint.RGB, point));
        }

        private static Vector4 ScaleRGB(Vector4 rgb, Vector3 scale) =>
            new Vector4(rgb.x * scale.x, rgb.y * scale.y, rgb.z * scale.z, rgb.w);
#endif

        internal void BindParticles(Camera camera, MaterialPropertyBlock block)
        {
            block.SetMatrix(ParticleView, camera.worldToCameraMatrix);
            block.SetMatrix(LogicalProjection, camera.projectionMatrix);
            block.SetVector(Display, _display);
            block.SetVector(DepthRows, _depthRows);
            block.SetVector(Planes, _planes);
        }

        private void SelectSun(CullingResults culling)
        {
            _sunDirection = Vector4.zero;
            _sunRGB = Vector4.zero;
            _hasSun = false;
            var lights = culling.visibleLights;
            for (int i = 0; i < lights.Length; i++)
            {
                VisibleLight light = lights[i];
                if (light.lightType != LightType.Directional)
                    continue;

                Vector3 forward = light.localToWorldMatrix.GetColumn(2);
                float lengthSq = forward.sqrMagnitude;
                if (lengthSq > 1e-8f && !float.IsInfinity(lengthSq))
                {
                    _sunDirection = -forward / Mathf.Sqrt(lengthSq);
                    Color color = light.finalColor;
                    _sunRGB = new Vector4(color.r, color.g, color.b, 0f);
                    _hasSun = true;
                }
                break;
            }
        }

        internal void BindCompute(CommandBuffer cmd, ComputeShader shader)
        {
            cmd.SetComputeVectorParam(shader, Display, _display);
            cmd.SetComputeVectorParam(shader, DepthRows, _depthRows);
            cmd.SetComputeVectorParam(shader, Planes, _planes);
            cmd.SetComputeMatrixParam(shader, ClipToView, _clipToView);
            cmd.SetComputeMatrixParam(shader, ViewToWorld, _viewToWorld);
            cmd.SetComputeVectorParam(shader, CameraWS, _viewToWorld.GetColumn(3));
            cmd.SetComputeVectorParam(shader, SunDirection, _sunDirection);
            cmd.SetComputeVectorParam(shader, SunRGB, _sunRGB);
            cmd.SetComputeVectorParam(shader, PointPositionRadius, ArenaPoint.PositionRadius);
            cmd.SetComputeVectorParam(shader, PointRGB, ArenaPoint.RGB);
        }

        internal string DescribeLights(string prefix)
        {
            if (!_hasSun && _submittedSun != false)
                Debug.LogWarning($"{prefix} No usable directional light. Directional contribution is zero.");
            _submittedSun = _hasSun;
            return $"; Sun={_hasSun}; Direction={Triplet(_sunDirection)}; SunRGB={Triplet(_sunRGB)}; " +
                $"Point={Triplet(ArenaPoint.PositionRadius)}; Radius={Number(ArenaPoint.PositionRadius.w)}; " +
                $"PointRGB={Triplet(ArenaPoint.RGB)}";
        }

        private static string Number(float value) =>
            value.ToString("G9", System.Globalization.CultureInfo.InvariantCulture);

        private static string Triplet(Vector4 value) =>
            $"({Number(value.x)}, {Number(value.y)}, {Number(value.z)})";
    }
}