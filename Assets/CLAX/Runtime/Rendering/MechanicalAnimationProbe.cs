using System;
using System.IO;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace CLAX.Rendering
{
    public enum MechanicalProbeMode
    {
        Off,
        Rigid,
        Vat
    }

    internal sealed class MechanicalAnimationProbe : IDisposable
    {
        private const uint Magic = 0x434C4158u;
        private const int Vertices = 120;
        private const int Indices = 180;
        private const int Parts = 5;
        private const int Frames = 16;
        private const int Rate = 8;
        private const int HeaderBytes = 16;
        private const int PoseStride = 32;
        private const int RigidBytes = Frames * Parts * PoseStride;
        private const int TextureBytes = Vertices * Frames * 8;
        private const int TotalBytes = HeaderBytes + RigidBytes + 2 * TextureBytes;
        private const GraphicsFormat VatFormat = GraphicsFormat.R16G16B16A16_SFloat;
        private static readonly int PosesId = Shader.PropertyToID("_ProbePoses");
        private static readonly int PositionsId = Shader.PropertyToID("_ProbePositions");
        private static readonly int NormalsId = Shader.PropertyToID("_ProbeNormals");
        private static readonly int FrameId = Shader.PropertyToID("_ProbeFrame");

        [StructLayout(LayoutKind.Sequential)]
        private struct Pose
        {
            public Vector4 rotation;
            public Vector4 translation;
        }

        private readonly MechanicalProbeMode _mode;
        private readonly TextAsset _data;
        private readonly int _fixedFrame;
        private GraphicsBuffer _poses;
        private Texture2D _positions;
        private Texture2D _normals;

        public MechanicalAnimationProbe(MechanicalProbeMode mode, TextAsset data, int fixedFrame)
        {
            _mode = mode;
            _data = data;
            _fixedFrame = fixedFrame;
        }

        public bool IsValid => _mode == MechanicalProbeMode.Rigid
            ? _poses != null && _poses.IsValid()
            : _positions != null && _normals != null;

        public void Initialize(Mesh mesh, bool culled, MaterialPropertyBlock properties)
        {
            if (_mode != MechanicalProbeMode.Rigid && _mode != MechanicalProbeMode.Vat)
                throw new InvalidOperationException("Invalid animation representation.");
            if (_fixedFrame < -1 || _fixedFrame >= Frames)
                throw new InvalidOperationException("Probe frame must be -1 or 0–15.");
            if (mesh == null || mesh.name != "MechanicalAgent" || mesh.vertexCount != Vertices ||
                mesh.subMeshCount != 1 || mesh.GetIndexCount(0) != Indices ||
                mesh.GetIndexStart(0) != 0u || mesh.GetBaseVertex(0) != 0u)
                throw new InvalidOperationException("Assign the generated MechanicalAgent mesh.");
            if (_data == null)
                throw new InvalidOperationException("Assign the baked probe TextAsset.");

            byte[] bytes = _data.bytes;
            if (bytes.Length != TotalBytes)
                throw new InvalidOperationException($"Unexpected bake length {bytes.Length}.");

            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                if (reader.ReadUInt32() != Magic || reader.ReadInt32() != Vertices ||
                    reader.ReadInt32() != Parts || reader.ReadInt32() != Frames)
                    throw new InvalidOperationException("Invalid probe bake header.");

                if (_mode == MechanicalProbeMode.Rigid)
                {
                    if (SystemInfo.maxComputeBufferInputsVertex < (culled ? 3 : 2))
                        throw new InvalidOperationException("Insufficient vertex buffer slots for rigid poses.");
                    if (UnsafeUtility.SizeOf<Pose>() != PoseStride ||
                        Marshal.OffsetOf<Pose>(nameof(Pose.rotation)).ToInt32() != 0 ||
                        Marshal.OffsetOf<Pose>(nameof(Pose.translation)).ToInt32() != 16 ||
                        RigidBytes > SystemInfo.maxGraphicsBufferSize)
                        throw new InvalidOperationException("Invalid rigid pose buffer layout or size.");

                    var poses = new Pose[Frames * Parts];
                    for (int i = 0; i < poses.Length; i++)
                    {
                        Vector4 q = ReadVector(reader);
                        Vector4 t = ReadVector(reader);
                        if (!Finite(q) || !Finite(t) || Mathf.Abs(Vector4.Dot(q, q) - 1f) > 1e-4f || t.w != 0f)
                            throw new InvalidOperationException($"Invalid rigid pose {i}.");
                        poses[i] = new Pose { rotation = q, translation = t };
                    }
                    _poses = new GraphicsBuffer(GraphicsBuffer.Target.Structured, poses.Length, PoseStride);
                    if (!_poses.IsValid() || _poses.count != poses.Length || _poses.stride != PoseStride)
                        throw new InvalidOperationException("Rigid pose buffer creation failed.");
                    _poses.SetData(poses);
                    properties.SetBuffer(PosesId, _poses);
                }
                else
                {
                    if (SystemInfo.maxTextureSize < Mathf.Max(Vertices, Frames) ||
                        !SystemInfo.IsFormatSupported(VatFormat, GraphicsFormatUsage.Sample))
                        throw new InvalidOperationException($"{VatFormat} sampled textures unsupported.");
                    reader.BaseStream.Position = HeaderBytes + RigidBytes;
                    _positions = CreateTexture(reader, "CLAX Probe Positions", 1f);
                    _normals = CreateTexture(reader, "CLAX Probe Normals", 0f);
                    properties.SetTexture(PositionsId, _positions);
                    properties.SetTexture(NormalsId, _normals);
                }
            }
        }

        private static Texture2D CreateTexture(BinaryReader reader, string name, float expectedW)
        {
            var half = new ushort[Vertices * Frames * 4];
            for (int i = 0; i < half.Length; i++)
            {
                half[i] = reader.ReadUInt16();
                float value = Mathf.HalfToFloat(half[i]);
                if (float.IsNaN(value) || float.IsInfinity(value) || ((i & 3) == 3 && value != expectedW))
                    throw new InvalidOperationException($"Invalid half value in {name} at {i}.");
            }

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(Vertices, Frames, VatFormat, 1, TextureCreationFlags.None)
                {
                    name = name,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (texture.graphicsFormat != VatFormat || texture.width != Vertices ||
                    texture.height != Frames || texture.mipmapCount != 1)
                    throw new InvalidOperationException($"Unexpected actual texture descriptor: {name}.");
                texture.SetPixelData(half, 0);
                texture.Apply(false, true);
                return texture;
            }
            catch
            {
                DestroyTexture(texture);
                throw;
            }
        }

        private static Vector4 ReadVector(BinaryReader reader)
        {
            return new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        private static bool Finite(Vector4 v)
        {
            for (int i = 0; i < 4; i++)
                if (float.IsNaN(v[i]) || float.IsInfinity(v[i]))
                    return false;
            return true;
        }

        public void BindFrame(MaterialPropertyBlock properties)
        {
            int frame = _fixedFrame;
            if (frame < 0)
            {
                double elapsed = Application.isPlaying ? Math.Max(0.0, Time.timeAsDouble) : 0.0;
                frame = (int)Math.Floor((elapsed % (Frames / (double)Rate)) * Rate);
            }
            properties.SetInteger(FrameId, frame);
        }

        public void ReportSubmitted(string drawMode, string cullingMode)
        {
            string storage = _mode == MechanicalProbeMode.Rigid
                ? $"PoseRecords={Frames * Parts}; PoseStride={PoseStride}; LogicalBytes={RigidBytes}"
                : $"Format={_positions.graphicsFormat}; Size={_positions.width}x{_positions.height}; " +
                  $"Mips={_positions.mipmapCount}; Textures=2; LogicalBytes={2 * TextureBytes}";
            Debug.Log($"[CLAX][AnimationProbe] Submitted; Representation={_mode}; " +
                      $"API={SystemInfo.graphicsDeviceType}; Draw={drawMode}; Culling={cullingMode}; " +
                      $"Mesh=MechanicalAgent; Vertices={Vertices}; Indices={Indices}; Parts={Parts}; " +
                      $"Clip=IdleSweep; Frames={Frames}; Rate={Rate}; SelectedFrame={_fixedFrame}; {storage}");
        }

        private static void DestroyTexture(Texture2D texture)
        {
            if (texture == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(texture);
            else
                UnityEngine.Object.DestroyImmediate(texture);
        }

        public void Dispose()
        {
            _poses?.Dispose();
            _poses = null;
            DestroyTexture(_positions);
            DestroyTexture(_normals);
            _positions = null;
            _normals = null;
        }
    }
}