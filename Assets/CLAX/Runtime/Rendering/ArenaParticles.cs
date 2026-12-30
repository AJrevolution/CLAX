using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Ages = CLAX.Rendering.ArenaFieldEvents.Ages;

namespace CLAX.Rendering
{
    internal sealed class ArenaParticles
    {
        private const string KernelName = "UpdateArenaParticles";
        private const string PassName = "DrawArenaParticles";
        private const string PassTag = "ClaxArenaParticles";
        private const string UpdateSample = "CLAX Particle Update";
        private const string DrawSample = "CLAX Particle Draw";
        private const int BankSize = 64;
        private const int Groups = 2;
        private const int Capacity = BankSize * Groups;
        private const int Stride = 8 * sizeof(float);
        private const int VertexCount = 6 * Capacity;

        private static readonly int Records = Shader.PropertyToID("_ClaxParticles");
        private static readonly int Depth = Shader.PropertyToID("_ClaxDepth");
        private static readonly int WarmAge = Shader.PropertyToID("_ClaxWarmAge");
        private static readonly int CoolAge = Shader.PropertyToID("_ClaxCoolAge");
        private static readonly int WarmSource = Shader.PropertyToID("_ClaxWarmSource");
        private static readonly int CoolSource = Shader.PropertyToID("_ClaxCoolSource");
        private static readonly int WarmColor = Shader.PropertyToID("_ClaxWarmRGB");
        private static readonly int CoolColor = Shader.PropertyToID("_ClaxCoolRGB");

        private readonly ComputeShader _shader;
        private readonly Material _material;
        private readonly MaterialPropertyBlock _properties = new MaterialPropertyBlock();
        private GraphicsBuffer _buffer;
        private int _kernel = -1;
        private int _pass = -1;
        private ArenaSparkInputs? _active;
        private ArenaSparkInputs? _pending;
        private ArenaSparkInputs? _submitted;
        private bool _drew;

        internal ArenaParticles(ComputeShader shader, Material material)
        {
            _shader = shader;
            _material = material;
        }

        internal void ResolvePrograms()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan ||
                !SystemInfo.supportsComputeShaders)
                throw new InvalidOperationException("Arena particles require Vulkan compute.");
            if (SystemInfo.maxComputeBufferInputsVertex < 1)
                throw new InvalidOperationException("Arena particles require one vertex buffer binding.");
            if (!_shader)
                throw new InvalidOperationException("Assign ArenaParticles.compute.");
            if (!_shader.HasKernel(KernelName))
                throw new InvalidOperationException($"{KernelName} kernel missing.");

            int kernel = _shader.FindKernel(KernelName);
            if (kernel < 0 || !_shader.IsSupported(kernel))
                throw new InvalidOperationException($"{KernelName} kernel unsupported.");
            _shader.GetKernelThreadGroupSizes(kernel, out uint x, out uint y, out uint z);
            if (x != BankSize || y != 1 || z != 1)
                throw new InvalidOperationException($"{KernelName} requires 64x1x1 threads, got {x}x{y}x{z}.");

            if (!_material || !_material.shader || !_material.shader.isSupported)
                throw new InvalidOperationException("Arena particle material unavailable.");
            int pass = _material.FindPass(PassName);
            if (pass < 0 || !_material.GetShaderPassEnabled(PassTag))
                throw new InvalidOperationException($"{PassName} missing or {PassTag} disabled.");

            _kernel = kernel;
            _pass = pass;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal int Slots => _buffer.count;
        internal int BufferVersion { get; private set; }
#endif

        private bool ValidBuffer() =>
            _buffer != null && _buffer.IsValid() && _buffer.count == Capacity && _buffer.stride == Stride;

        internal void Prepare(DeferredFrame frame, Camera camera, RenderTexture depth)
        {
            if (_kernel < 0 || _pass < 0 || !_shader || !_material)
                ResolvePrograms();

            if (!depth || !depth.IsCreated() || depth.depthStencilFormat == GraphicsFormat.None ||
                depth.antiAliasing != 1 || depth.width != camera.pixelWidth || depth.height != camera.pixelHeight)
                throw new InvalidOperationException("Arena particles require matching stored opaque depth.");

            if (!ValidBuffer())
            {
                ReleaseBuffer();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Capacity, Stride);
                if (!ValidBuffer())
                    throw new InvalidOperationException("Arena particle buffer requires 128 records of 32 bytes.");
                _buffer.name = "CLAX Arena Particles";
                _properties.SetBuffer(Records, _buffer);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                ++BufferVersion;
#endif
            }

            _properties.SetTexture(Depth, depth, RenderTextureSubElement.Depth);
            frame.BindParticles(camera, _properties);
        }

        private static bool Matches(ArenaSparkInputs? key, in ArenaSparkInputs inputs) =>
            key.HasValue && key.Value.Matches(inputs);

        private static bool ValidAge(int age) =>
            age == ArenaFieldEvents.Inactive || (age >= 0 && age < ArenaFieldEvents.Duration);

        internal void RecordUpdate(CommandBuffer cmd, Ages ages) =>
            RecordUpdate(cmd, ArenaSparkInputs.Classic(ages));

        internal void RecordUpdate(CommandBuffer cmd, in ArenaSparkInputs inputs)
        {
            if (_pending.HasValue)
                throw new InvalidOperationException("An arena particle update is still pending.");

            Ages ages = inputs.Ages;
            if (!ValidAge(ages.Warm) || !ValidAge(ages.Cool))
                throw new ArgumentOutOfRangeException(nameof(inputs), "Particle ages must be -1 or 0 through 29.");
            if (!ArenaLightingField.Finite(inputs.Warm) || !ArenaLightingField.Finite(inputs.Cool) ||
                !ArenaLightingField.ValidRGB(inputs.WarmRGB) || !ArenaLightingField.ValidRGB(inputs.CoolRGB))
                throw new InvalidOperationException("Invalid particle launch position or colour.");

            _drew = false;
            if (ages.Quiet)
            {
                Invalidate();
                return;
            }

            if (!ValidBuffer())
                throw new InvalidOperationException("Arena particle buffer lost after preparation.");

            _active = inputs;
            if (Matches(_submitted, inputs))
                return;

            // Invalidate reuse on abort even if command recording fails.
            _pending = inputs;
            cmd.BeginSample(UpdateSample);
            cmd.SetComputeIntParam(_shader, WarmAge, ages.Warm);
            cmd.SetComputeIntParam(_shader, CoolAge, ages.Cool);
            cmd.SetComputeVectorParam(_shader, WarmSource, inputs.Warm);
            cmd.SetComputeVectorParam(_shader, CoolSource, inputs.Cool);
            cmd.SetComputeVectorParam(_shader, WarmColor, inputs.WarmRGB);
            cmd.SetComputeVectorParam(_shader, CoolColor, inputs.CoolRGB);
            cmd.SetComputeBufferParam(_shader, _kernel, Records, _buffer);
            cmd.DispatchCompute(_shader, _kernel, Groups, 1, 1);
            cmd.EndSample(UpdateSample);
        }

        internal void RecordDraw(CommandBuffer cmd)
        {
            if (!_active.HasValue)
                return;

            if (!ValidBuffer() || !Matches(_pending ?? _submitted, _active.Value))
                throw new InvalidOperationException("Arena particle draw has no matching records.");

            cmd.BeginSample(DrawSample);
            cmd.DrawProcedural(Matrix4x4.identity, _material, _pass, MeshTopology.Triangles,
                VertexCount, 1, _properties);
            cmd.EndSample(DrawSample);
            _drew = true;
        }

        internal bool CommitSubmission()
        {
            bool updated = _pending.HasValue;
            if (updated)
                _submitted = _pending;
            _pending = null;
            _active = null;
            return updated;
        }

        private void Invalidate()
        {
            _active = null;
            _pending = null;
            _submitted = null;
            _drew = false;
        }

        internal void AbortSubmission()
        {
            if (_pending.HasValue)
                _submitted = null;
            _pending = null;
            _active = null;
            _drew = false;
        }

        internal void Reset()
        {
            Invalidate();
            _kernel = -1;
            _pass = -1;
        }

        private void ReleaseBuffer()
        {
            Invalidate();
            _properties.Clear();
            _buffer?.Dispose();
            _buffer = null;
        }

        internal void Release()
        {
            ReleaseBuffer();
            _kernel = -1;
            _pass = -1;
        }

        internal string Describe(bool updated) =>
            $"; ParticleCapacity={_buffer.count}; ParticleStride={_buffer.stride}; " +
            $"ParticleKernel={KernelName}; ConfiguredParticleGroups={Groups}x1x1; " +
            $"ParticlePass={PassName}[{_pass}]; ConfiguredParticleVertices={VertexCount}; " +
            $"ParticleUpdateSubmitted={updated}; ParticleDrawSubmitted={_drew}";
    }
}