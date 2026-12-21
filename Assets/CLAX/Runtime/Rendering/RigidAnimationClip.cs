using System;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct RigidPartPose
    {
        public Vector4 rotation;
        public Vector4 translation;
    }

    public sealed class RigidAnimationClip : ScriptableObject
    {
        public enum Role { Idle, Pulse }

        public const int PoseStride = 32;
        private const int SchemaVersion = 1;

        [SerializeField] private int _schemaVersion;
        [SerializeField] private Mesh _mesh;
        [SerializeField] private string _clipName;
        [SerializeField] private int _partCount;
        [SerializeField] private int _frameCount;
        [SerializeField] private int _sampleRate;
        [SerializeField] private bool _loop;
        [SerializeField] private int _vertexCount;
        [SerializeField] private int _indexCount;
        [SerializeField] private int _subMeshCount;
        [SerializeField] private MeshTopology _topology;
        [SerializeField] private int _indexStart;
        [SerializeField] private int _baseVertex;
        [SerializeField] private Bounds _animatedBounds;
        [SerializeField] private RigidPartPose[] _poses;

        public string ClipName => _clipName;
        public int PartCount => _partCount;
        public int FrameCount => _frameCount;
        public int SampleRate => _sampleRate;
        public bool Loop => _loop;
        public double Duration => (double)_frameCount / _sampleRate;
        public int PoseCount => _poses?.Length ?? 0;
        public long LogicalBytes => checked((long)PoseCount * PoseStride);

        internal void Validate(Mesh mesh, Role role)
        {
            Require(_schemaVersion == SchemaVersion, "Unsupported rigid clip schema.");
            Require(mesh != null && _mesh == mesh, "Rigid clip does not reference the assigned mesh.");
            Require(_partCount == 5 && _sampleRate == 8, "Expected five parts at 8 Hz.");
            switch (role)
            {
                case Role.Idle:
                    Require(_clipName == "IdleSweep" && _frameCount == 16 && Loop,
                        "Idle slot requires looping IdleSweep with 16 frames.");
                    break;
                case Role.Pulse:
                    Require(_clipName == "MechanicalPulse" && _frameCount == 8 && !Loop,
                        "Pulse slot requires non-looping MechanicalPulse with 8 frames.");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(role));
            }
            Require(_vertexCount == 120 && _indexCount == 180 &&
                _subMeshCount == 1 && _topology == MeshTopology.Triangles &&
                _indexStart == 0 && _baseVertex == 0 &&
                mesh.vertexCount == _vertexCount && mesh.subMeshCount == _subMeshCount &&
                mesh.indexFormat == IndexFormat.UInt16 && mesh.lodCount == 1,
                "Rigid clip mesh metadata differs.");

            SubMeshDescriptor submesh = mesh.GetSubMesh(0);
            Require(submesh.topology == _topology &&
                submesh.indexStart == _indexStart && submesh.indexCount == _indexCount &&
                submesh.baseVertex == _baseVertex && submesh.firstVertex == 0 &&
                submesh.vertexCount == _vertexCount, "Rigid clip submesh metadata differs.");

            MeshLodRange lod = mesh.GetLod(0, 0);
            Require(lod.indexStart == 0u && lod.indexCount == (uint)_indexCount,
                "Rigid clip LOD range differs from submesh 0.");

            Require(HasStream(mesh, VertexAttribute.Position, 3) &&
                HasStream(mesh, VertexAttribute.Normal, 3) &&
                HasStream(mesh, VertexAttribute.TexCoord1, 2),
                "Rigid mesh requires POSITION, NORMAL and two-component TEXCOORD1.");

            Vector3 extents = _animatedBounds.extents;
            Require(Finite(_animatedBounds.center) && Finite(extents) &&
                Finite(_animatedBounds.min) && Finite(_animatedBounds.max) &&
                extents.x > 0f && extents.y > 0f && extents.z > 0f &&
                SameBounds(mesh.bounds, _animatedBounds) &&
                SameBounds(submesh.bounds, _animatedBounds),
                "Rigid clip bounds differ from mesh or submesh bounds.");

            Require(PoseCount == checked(_partCount * _frameCount), "Invalid rigid pose count.");
            Require(UnsafeUtility.SizeOf<RigidPartPose>() == PoseStride &&
                Marshal.OffsetOf<RigidPartPose>(nameof(RigidPartPose.rotation)).ToInt32() == 0 &&
                Marshal.OffsetOf<RigidPartPose>(nameof(RigidPartPose.translation)).ToInt32() == 16,
                "Unexpected rigid pose layout; expected 32 bytes at offsets 0/16.");

            for (int i = 0; i < _poses.Length; i++)
            {
                RigidPartPose pose = _poses[i];
                if (!Finite(pose.rotation) || !Finite(pose.translation) ||
                    Mathf.Abs(Vector4.Dot(pose.rotation, pose.rotation) - 1f) > 1e-4f ||
                    pose.translation.w != 0f)
                    throw new InvalidOperationException($"Invalid rigid pose record {i}.");
            }
        }

        internal void Upload(GraphicsBuffer buffer, int startRecord)
        {
            if (startRecord < 0 || checked(startRecord + PoseCount) > buffer.count ||
                buffer.stride != PoseStride)
                throw new ArgumentOutOfRangeException(nameof(startRecord));
            buffer.SetData(_poses, 0, startRecord, PoseCount);
        }

        private static bool HasStream(Mesh mesh, VertexAttribute attribute, int dimension)
        {
            return mesh.HasVertexAttribute(attribute) &&
                mesh.GetVertexAttributeDimension(attribute) == dimension &&
                mesh.GetVertexAttributeFormat(attribute) == VertexAttributeFormat.Float32;
        }

        private static bool SameBounds(Bounds a, Bounds b)
        {
            return a.center.Equals(b.center) && a.extents.Equals(b.extents);
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        private static bool Finite(Vector4 v) => Finite(v.x) && Finite(v.y) && Finite(v.z) && Finite(v.w);

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

#if UNITY_EDITOR
        public void InitializeForBake(Mesh mesh, Role role, string clipName, bool loop,
            int partCount, int frameCount,
            int sampleRate, int vertexCount, int indexCount, Bounds bounds, RigidPartPose[] poses)
        {
            _schemaVersion = SchemaVersion;
            _mesh = mesh;
            _clipName = clipName;
            _partCount = partCount;
            _frameCount = frameCount;
            _sampleRate = sampleRate;
            _loop = loop;
            _vertexCount = vertexCount;
            _indexCount = indexCount;
            _subMeshCount = mesh.subMeshCount;
            SubMeshDescriptor submesh = mesh.GetSubMesh(0);
            _topology = submesh.topology;
            _indexStart = submesh.indexStart;
            _baseVertex = submesh.baseVertex;
            _animatedBounds = bounds;
            _poses = (RigidPartPose[])poses.Clone();
            Validate(mesh, role);
        }

        public void ValidateBakedData(Mesh mesh, Role role, Bounds bounds, RigidPartPose[] expected)
        {
            Validate(mesh, role);
            Require(SameBounds(_animatedBounds, bounds) && expected.Length == PoseCount,
                "Rigid clip differs from the current authoring data. Rebake the clip.");
            for (int i = 0; i < expected.Length; i++)
            {
                if (!_poses[i].rotation.Equals(expected[i].rotation) ||
                    !_poses[i].translation.Equals(expected[i].translation))
                    throw new InvalidOperationException($"Stale rigid pose record {i}. Rebake the clip.");
            }
        }
#endif
    }
}