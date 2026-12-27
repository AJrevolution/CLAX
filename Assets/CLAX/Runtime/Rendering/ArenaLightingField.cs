using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CLAX.Rendering
{
    internal sealed class ArenaLightingField : IDisposable
    {
        private const string KernelName = "BuildArenaField";
        private const string BuildSample = "CLAX Field Build";
        private const GraphicsFormat Format = GraphicsFormat.R8G8B8A8_UNorm;
        private const int Width = 128;
        private const int Height = 128;
        private const int GroupSize = 8;
        private const int GroupsX = (Width + GroupSize - 1) / GroupSize;
        private const int GroupsY = (Height + GroupSize - 1) / GroupSize;

        private static readonly Vector4 Domain = new Vector4(-12f, -6f, 24f, 12f);
        internal static readonly Vector4 Warm = new Vector4(-2f, -2.5f, 3f, 1f);
        internal static readonly Vector4 WarmRGB = new Vector4(0.94f, 0.28f, 0.06f, 0f);
        internal static readonly Vector4 Cool = new Vector4(2f, -1f, 3f, 1f);
        internal static readonly Vector4 CoolRGB = new Vector4(0.04f, 0.64f, 0.95f, 0f);

        private static readonly int OutputId = Shader.PropertyToID("_ClaxFieldOutput");
        private static readonly int TextureId = Shader.PropertyToID("_ClaxArenaField");
        private static readonly int WidthId = Shader.PropertyToID("_ClaxFieldWidth");
        private static readonly int HeightId = Shader.PropertyToID("_ClaxFieldHeight");
        private static readonly int BoundsId = Shader.PropertyToID("_ClaxFieldBounds");
        private static readonly int CountId = Shader.PropertyToID("_ClaxSourceCount");
        private static readonly int WarmId = Shader.PropertyToID("_ClaxWarmSource");
        private static readonly int WarmRGBId = Shader.PropertyToID("_ClaxWarmRGB");
        private static readonly int CoolId = Shader.PropertyToID("_ClaxCoolSource");
        private static readonly int CoolRGBId = Shader.PropertyToID("_ClaxCoolRGB");

        private readonly ComputeShader _shader;
        private RenderTexture _texture;
        private int _kernel = -1;
        private int _sourceCount = 2;
        private Vector4 _warm = Warm;
        private Vector4 _cool = Cool;
        private ArenaFieldEvents.Ages? _applied;
        private ulong _requested = 1;
        private ulong? _pending;
        private ulong? _submitted;

        internal ArenaLightingField(ComputeShader shader, bool eventDriven)
        {
            _shader = shader;
            if (eventDriven)
            {
                SetPulseAges(new ArenaFieldEvents.Ages(ArenaFieldEvents.Inactive, ArenaFieldEvents.Inactive));
                return;
            }
#if !UNITY_EDITOR
            Application.focusChanged += OnFocus;
#endif
        }

#if !UNITY_EDITOR
        private void OnFocus(bool focused)
        {
            if (focused)
                InvalidateContents();
        }
#endif

        internal void SetSourceCount(int count)
        {
            if (_applied.HasValue)
                throw new InvalidOperationException("Event lighting requires both source slots.");
            if (count == _sourceCount)
                return;

            ValidateInputs(count, _warm, _cool);
            _sourceCount = count;
            ++_requested;
        }

        internal static Vector4 Pulse(Vector4 source, int age)
        {
            if (age == ArenaFieldEvents.Inactive)
                return new Vector4(source.x, source.y, 3f, 0f);
            if (age < 0 || age >= ArenaFieldEvents.Duration)
                throw new ArgumentOutOfRangeException(nameof(age));

            float radius = 1f + Math.Min(age, 6) / 3f;
            float intensity = Math.Min(1f, (ArenaFieldEvents.Duration - age) / 24f);
            return new Vector4(source.x, source.y, radius, intensity);
        }

        internal void SetPulseAges(ArenaFieldEvents.Ages ages)
        {
            if (_applied.HasValue && _applied.Value.Warm == ages.Warm && _applied.Value.Cool == ages.Cool)
                return;

            Vector4 warm = Pulse(Warm, ages.Warm);
            Vector4 cool = Pulse(Cool, ages.Cool);
            ValidateInputs(2, warm, cool);

            _warm = warm;
            _cool = cool;
            _sourceCount = 2;
            _applied = ages;
            ++_requested;
        }

        private static bool Finite(Vector4 value)
        {
            for (int i = 0; i < 4; ++i)
                if (float.IsNaN(value[i]) || float.IsInfinity(value[i]))
                    return false;
            return true;
        }

        private static void ValidateInputs(int count, Vector4 warm, Vector4 cool)
        {
            if (count < 0 || count > 2)
                throw new ArgumentOutOfRangeException(nameof(count), "Expected zero, one or two field sources.");
            if (!Finite(Domain) || Domain.z <= 0f || Domain.w <= 0f)
                throw new InvalidOperationException("Invalid arena field bounds.");
            if (!Finite(warm) || !Finite(WarmRGB) || !Finite(cool) || !Finite(CoolRGB))
                throw new InvalidOperationException("Non-finite arena field input.");
            if ((count >= 1 && warm.z <= 0f) || (count >= 2 && cool.z <= 0f))
                throw new InvalidOperationException("Active field sources require positive radii.");
            if (warm.w < 0f || warm.w > 1f || cool.w < 0f || cool.w > 1f)
                throw new InvalidOperationException("Field intensity must be in [0, 1].");
        }

        private static void RequireUsage(GraphicsFormatUsage usage)
        {
            if (!SystemInfo.IsFormatSupported(Format, usage))
                throw new InvalidOperationException($"Arena field requires {usage} support for {Format}.");
        }

        private int ResolveKernel()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                throw new InvalidOperationException("Arena field requires Vulkan.");
            if (!SystemInfo.supportsComputeShaders)
                throw new InvalidOperationException("Arena field requires compute support.");
            if (!_shader)
                throw new InvalidOperationException("Assign ArenaLightingField.compute.");
            if (!_shader.HasKernel(KernelName))
                throw new InvalidOperationException($"{KernelName} kernel missing.");

            int kernel = _shader.FindKernel(KernelName);
            if (kernel < 0 || !_shader.IsSupported(kernel))
                throw new InvalidOperationException($"{KernelName} kernel unsupported.");
            _shader.GetKernelThreadGroupSizes(kernel, out uint x, out uint y, out uint z);
            if (x != GroupSize || y != GroupSize || z != 1)
                throw new InvalidOperationException($"{KernelName} requires 8x8x1 threads, got {x}x{y}x{z}.");

            RequireUsage(GraphicsFormatUsage.LoadStore);
            RequireUsage(GraphicsFormatUsage.Sample);
            RequireUsage(GraphicsFormatUsage.Linear);
            if (Width > SystemInfo.maxTextureSize || Height > SystemInfo.maxTextureSize)
                throw new InvalidOperationException("Arena field exceeds the texture size limit.");
            return kernel;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal GraphicsFormat ActualFormat => _texture.graphicsFormat;
        internal int TextureVersion { get; private set; }
#endif

        internal void Prepare()
        {
            if (Matches(_texture))
                return;

            ValidateInputs(_sourceCount, _warm, _cool);
            Release();
            _kernel = ResolveKernel();
            var descriptor = new RenderTextureDescriptor(Width, Height, Format, GraphicsFormat.None, 1)
            {
                dimension = TextureDimension.Tex2D,
                volumeDepth = 1,
                msaaSamples = 1,
                sRGB = false,
                shadowSamplingMode = ShadowSamplingMode.None,
                useMipMap = false,
                autoGenerateMips = false,
                enableRandomWrite = true,
                useDynamicScale = false,
                memoryless = RenderTextureMemoryless.None
            };

            _texture = new RenderTexture(descriptor);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            ++TextureVersion;
#endif

            try
            {
                _texture.name = "CLAX Arena Field";
                _texture.hideFlags = HideFlags.HideAndDontSave;
                _texture.filterMode = FilterMode.Bilinear;
                _texture.wrapMode = TextureWrapMode.Clamp;
                _texture.anisoLevel = 0;
                if (!_texture.Create() || !Matches(_texture))
                    throw new InvalidOperationException($"Arena field requires {Width}x{Height} linear {Format}. " +
                        $"Got {_texture.width}x{_texture.height} {_texture.graphicsFormat}/{_texture.depthStencilFormat}, " +
                        $"sRGB={_texture.sRGB}, samples={_texture.antiAliasing}, writable={_texture.enableRandomWrite}, " +
                        $"filter={_texture.filterMode}, wrap={_texture.wrapModeU}/{_texture.wrapModeV}.");
            }
            catch
            {
                Release();
                throw;
            }
        }

        private static bool Matches(RenderTexture rt) =>
            rt && rt.IsCreated() && rt.width == Width && rt.height == Height &&
            rt.dimension == TextureDimension.Tex2D && rt.volumeDepth == 1 &&
            rt.graphicsFormat == Format && rt.depthStencilFormat == GraphicsFormat.None &&
            !rt.sRGB && rt.antiAliasing == 1 && rt.enableRandomWrite &&
            !rt.useMipMap && rt.mipmapCount == 1 && !rt.autoGenerateMips &&
            !rt.useDynamicScale && rt.memorylessMode == RenderTextureMemoryless.None &&
            rt.filterMode == FilterMode.Bilinear &&
            rt.wrapModeU == TextureWrapMode.Clamp && rt.wrapModeV == TextureWrapMode.Clamp;

        internal void Bind(MaterialPropertyBlock block)
        {
            block.SetTexture(TextureId, _texture);
            block.SetVector(BoundsId, Domain);
            block.SetInteger(WidthId, Width);
            block.SetInteger(HeightId, Height);
        }

        internal void RecordIfNeeded(CommandBuffer cmd)
        {
            if (_submitted == _requested || _pending.HasValue)
                return;

            _pending = _requested;
            cmd.BeginSample(BuildSample);
            cmd.SetComputeIntParam(_shader, WidthId, Width);
            cmd.SetComputeIntParam(_shader, HeightId, Height);
            cmd.SetComputeVectorParam(_shader, BoundsId, Domain);
            cmd.SetComputeIntParam(_shader, CountId, _sourceCount);
            cmd.SetComputeVectorParam(_shader, WarmId, _warm);
            cmd.SetComputeVectorParam(_shader, WarmRGBId, WarmRGB);
            cmd.SetComputeVectorParam(_shader, CoolId, _cool);
            cmd.SetComputeVectorParam(_shader, CoolRGBId, CoolRGB);
            cmd.SetComputeTextureParam(_shader, _kernel, OutputId, _texture, 0);
            cmd.DispatchCompute(_shader, _kernel, GroupsX, GroupsY, 1);
            cmd.EndSample(BuildSample);
        }

        internal bool CommitSubmission()
        {
            if (!_pending.HasValue)
                return false;

            _submitted = _pending;
            _pending = null;
            return true;
        }

        internal void AbortSubmission()
        {
            if (_pending.HasValue)
                InvalidateContents();
        }

        internal void InvalidateContents()
        {
            _pending = null;
            _submitted = null;
        }

        internal string Describe(bool built) =>
            $"; Field={_texture.width}x{_texture.height}/{_texture.graphicsFormat}; " +
            $"Bounds={Domain.ToString("G9", System.Globalization.CultureInfo.InvariantCulture)}; " +
            $"Sources={_sourceCount}; Revision={_submitted}; " +
            $"FieldBuild={(built ? "Submitted" : "Reused")}; FieldGroups={GroupsX}x{GroupsY}x1";

        internal void Release()
        {
            InvalidateContents();
            _kernel = -1;
            if (_texture)
            {
                if (Application.isPlaying)
                    Object.Destroy(_texture);
                else
                    Object.DestroyImmediate(_texture);
            }
            _texture = null;
        }

        public void Dispose()
        {
#if !UNITY_EDITOR
            Application.focusChanged -= OnFocus;
#endif
            Release();
        }
    }
}