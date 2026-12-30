using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Editor
{
    internal static class MechanicalAgentAuthoring
    {
        internal const string MeshPath = "Assets/CLAX/Meshes/MechanicalAgent.asset";
        internal const string ClipName = "IdleSweep";
        internal const int PartCount = 5;
        internal const int FrameCount = 16;
        internal const int SamplesPerSecond = 8;
        internal const int VertexCount = PartCount * 24;
        internal const int IndexCount = PartCount * 36;
        internal const int PulseFrames = 8;
        private const int TotalFrames = FrameCount + PulseFrames;
        private const float BoundsMargin = 0.005f;
        private static readonly float[] Pulse = { 0f, .6f, 1f, 1f, 1f, .6f, .25f, 0f };

        private readonly struct Part
        {
            public readonly Vector3 centre;
            public readonly Vector3 size;
            public readonly Vector3 pivot;

            public Part(Vector3 centre, Vector3 size, Vector3 pivot)
            {
                this.centre = centre;
                this.size = size;
                this.pivot = pivot;
            }
        }

        private static readonly Part[] Parts =
        {
            new Part(new Vector3(0f, -0.02f, 0f), new Vector3(0.36f, 0.34f, 0.28f),
                new Vector3(0f, -0.02f, 0f)),
            new Part(new Vector3(0f, 0.255f, 0f), new Vector3(0.26f, 0.20f, 0.23f),
                new Vector3(0f, 0.16f, 0f)),
            new Part(new Vector3(-0.26f, -0.045f, 0f), new Vector3(0.12f, 0.32f, 0.14f),
                new Vector3(-0.26f, 0.115f, 0f)),
            new Part(new Vector3(0.26f, -0.045f, 0f), new Vector3(0.12f, 0.32f, 0.14f),
                new Vector3(0.26f, 0.115f, 0f)),
            new Part(new Vector3(0f, -0.29f, 0f), new Vector3(0.36f, 0.20f, 0.26f),
                new Vector3(0f, -0.29f, 0f))
        };

        internal struct Pose
        {
            public Vector4 rotation;
            public Vector4 translation;
        }

        internal sealed class BakeData
        {
            public readonly Vector3[] positions = new Vector3[VertexCount];
            public readonly Vector3[] normals = new Vector3[VertexCount];
            public readonly Vector2[] ids = new Vector2[VertexCount];
            public readonly int[] indices = new int[IndexCount];
            public readonly Pose[] poses = new Pose[TotalFrames * PartCount];
            public readonly ushort[] vatPositions = new ushort[VertexCount * FrameCount * 4];
            public readonly ushort[] vatNormals = new ushort[VertexCount * FrameCount * 4];
            public Bounds bounds;
            public float maxPositionError;
            public float minNormalDot = 1f;
            public float maxRigidPositionError;
            public float minRigidNormalDot = 1f;
        }

        [MenuItem("CLAX/Assets/Generate Mechanical Agent")]
        private static void GenerateMesh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Generate the mesh outside Play Mode.");

            BakeData data = Build();
            if (!AssetDatabase.IsValidFolder("Assets/CLAX/Meshes"))
                AssetDatabase.CreateFolder("Assets/CLAX", "Meshes");

            string previousGuid = AssetDatabase.AssetPathToGUID(MeshPath);
            Mesh mesh = AssetDatabase.LoadMainAssetAtPath(MeshPath) as Mesh;
            bool create = mesh == null;
            if (create)
            {
                Require(AssetDatabase.LoadMainAssetAtPath(MeshPath) == null &&
                    !System.IO.File.Exists(MeshPath) && !System.IO.Directory.Exists(MeshPath),
                    $"Asset path occupied: {MeshPath}");
                mesh = new Mesh();
            }

            mesh.Clear(false);
            mesh.name = "MechanicalAgent";
            mesh.indexFormat = IndexFormat.UInt16;
            mesh.SetVertices(data.positions);
            mesh.SetNormals(data.normals);
            mesh.SetUVs(1, data.ids);
            mesh.subMeshCount = 1;
            mesh.SetIndices(data.indices, MeshTopology.Triangles, 0, false, 0);
            mesh.lodCount = 1;

            SubMeshDescriptor submesh = mesh.GetSubMesh(0);
            submesh.indexStart = 0;
            submesh.indexCount = IndexCount;
            submesh.baseVertex = 0;
            submesh.firstVertex = 0;
            submesh.vertexCount = VertexCount;
            submesh.topology = MeshTopology.Triangles;
            submesh.bounds = data.bounds;
            mesh.SetSubMesh(0, submesh, MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds = data.bounds;
            ValidateMesh(mesh, data);

            if (create)
                AssetDatabase.CreateAsset(mesh, MeshPath);
            else
                EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(MeshPath, ImportAssetOptions.ForceUpdate |
                ImportAssetOptions.ForceSynchronousImport);

            mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            ValidateMesh(mesh, data);
            string guid = AssetDatabase.AssetPathToGUID(MeshPath);
            Require(!string.IsNullOrEmpty(guid) && (create || guid == previousGuid),
                "Generated mesh GUID changed.");
            Selection.activeObject = mesh;
            Debug.Log($"[CLAX][AgentAuthoring] PASS; Mesh={mesh.name}; Vertices={VertexCount}; " +
                      $"Indices={IndexCount}; Parts={PartCount}; Clip={ClipName}; " +
                      $"Frames={FrameCount}; Rate={SamplesPerSecond}; Bounds={data.bounds}; " +
                      $"VATMaxPositionError={data.maxPositionError:G9}; " +
                      $"VATMinNormalDot={data.minNormalDot:G9}; GUID={guid}", mesh);
        }

        internal static BakeData Build()
        {
            var data = new BakeData();
            const int verticesPerPart = VertexCount / PartCount;
            int vertex = 0;
            int index = 0;
            for (int part = 0; part < PartCount; part++)
            {
                AddFace(data, part, Vector3.right, Vector3.up, Vector3.forward, ref vertex, ref index);
                AddFace(data, part, Vector3.left, Vector3.up, Vector3.back, ref vertex, ref index);
                AddFace(data, part, Vector3.up, Vector3.forward, Vector3.right, ref vertex, ref index);
                AddFace(data, part, Vector3.down, Vector3.forward, Vector3.left, ref vertex, ref index);
                AddFace(data, part, Vector3.forward, Vector3.right, Vector3.up, ref vertex, ref index);
                AddFace(data, part, Vector3.back, Vector3.right, Vector3.down, ref vertex, ref index);
            }
            Require(vertex == VertexCount && index == IndexCount, "Unexpected geometry count.");
            ValidateGeometry(data);

            for (int frame = 0; frame < TotalFrames; frame++)
            {
                for (int part = 0; part < PartCount; part++)
                {
                    EvaluatePose(frame, part, out Quaternion q, out Vector3 t);
                    Require(Finite(new Vector4(q.x, q.y, q.z, q.w)) &&
                        Mathf.Abs(Quaternion.Dot(q, q) - 1f) <= 1e-4f && Finite(t),
                        $"Invalid pose at {SampleLabel(frame, part, part * verticesPerPart)}.");
                    data.poses[frame * PartCount + part] = new Pose
                    {
                        rotation = new Vector4(q.x, q.y, q.z, q.w),
                        translation = new Vector4(t.x, t.y, t.z, 0f)
                    };
                }
            }

            for (int part = 0; part < PartCount; part++)
            {
                Pose hold = data.poses[(FrameCount + 2) * PartCount + part];
                for (int frame = 3; frame <= 4; frame++)
                {
                    Pose pose = data.poses[(FrameCount + frame) * PartCount + part];
                    Require(pose.rotation.Equals(hold.rotation) && pose.translation.Equals(hold.translation),
                        $"Pulse hold mismatch at {SampleLabel(FrameCount + frame, part, part * verticesPerPart)}.");
                }
            }

            Bounds bounds = new Bounds(data.positions[0], Vector3.zero);
            for (int i = 0; i < VertexCount; i++)
                bounds.Encapsulate(data.positions[i]);

            for (int frame = 0; frame < TotalFrames; frame++)
            {
                for (int i = 0; i < VertexCount; i++)
                {
                    int part = (int)data.ids[i].x;
                    Pose pose = data.poses[frame * PartCount + part];
                    ReferenceVertex(data, frame, i, out Vector3 p, out Vector3 n);
                    Vector3 rigidP = RotatePacked(data.positions[i], pose.rotation) + XYZ(pose.translation);
                    Vector3 rigidN = RotatePacked(data.normals[i], pose.rotation).normalized;

                    if (i == part * verticesPerPart)
                        ValidatePackedPose(pose, frame, part, i);

                    if (part == 2 || part == 3)
                    {
                        const float tolerance = 1e-5f;
                        float side = part == 2 ? -1f : 1f;
                        float gap = side * rigidP.x - 0.18f;
                        float drift = Mathf.Abs(rigidP.x - data.positions[i].x);
                        if (!(drift <= tolerance && gap >= 0.020f - tolerance))
                            throw new InvalidOperationException(
                                $"Arm clearance failed at {SampleLabel(frame, part, i)}, " +
                                $"X drift={drift:G9}, gap={gap:G9}.");
                    }

                    float rigidError = Vector3.Distance(rigidP, p);
                    float rigidDot = Mathf.Clamp(Vector3.Dot(rigidN, n), -1f, 1f);
                    Require(Finite(rigidP) && Finite(rigidN) &&
                        rigidError <= 1e-4f && rigidDot >= 0.9999f,
                        $"Rigid sample mismatch: frame {frame}, vertex {i}.");
                    data.maxRigidPositionError = Mathf.Max(data.maxRigidPositionError, rigidError);
                    data.minRigidNormalDot = Mathf.Min(data.minRigidNormalDot, rigidDot);

                    if (frame == 0 || frame == FrameCount / 2 ||
                        frame == FrameCount || frame == TotalFrames - 1)
                        Require(Vector3.Distance(rigidP, data.positions[i]) <= 1e-4f &&
                            Vector3.Dot(rigidN, data.normals[i]) >= 0.9999f,
                            $"Rest sample mismatch: frame {frame}, vertex {i}.");

                    if (frame >= FrameCount)
                    {
                        // Preserve the idle bounds across float rounding at shared extrema.
                        if (bounds.SqrDistance(p) > 1e-12f)
                            bounds.Encapsulate(p);
                        continue;
                    }

                    int offset = (frame * VertexCount + i) * 4;
                    WriteHalf(data.vatPositions, offset, p, 1f);
                    WriteHalf(data.vatNormals, offset, n, 0f);
                    Vector3 decodedP = ReadHalf(data.vatPositions, offset);
                    Vector3 decodedN = ReadHalf(data.vatNormals, offset);
                    Require(Finite(decodedP) && Finite(decodedN) && decodedN.sqrMagnitude > 0f,
                        $"Invalid VAT sample: frame {frame}, vertex {i}.");
                    float error = Vector3.Distance(decodedP, p);
                    float dot = Mathf.Clamp(Vector3.Dot(decodedN.normalized, n), -1f, 1f);
                    Require(error <= 0.001f && dot >= 0.999f &&
                        Mathf.HalfToFloat(data.vatPositions[offset + 3]) == 1f &&
                        Mathf.HalfToFloat(data.vatNormals[offset + 3]) == 0f,
                        $"VAT sample mismatch: frame {frame}, vertex {i}; error={error}; dot={dot}.");
                    data.maxPositionError = Mathf.Max(data.maxPositionError, error);
                    data.minNormalDot = Mathf.Min(data.minNormalDot, dot);
                    bounds.Encapsulate(p);
                }
            }

            Require(data.maxPositionError < BoundsMargin, "VAT error exceeds bounds margin.");
            bounds.Expand(2f * BoundsMargin);
            data.bounds = bounds;

            Bounds interior = bounds;
            interior.Expand(-2f * (BoundsMargin - 1e-6f));
            for (int i = 0; i < VertexCount; i++)
                Require(interior.Contains(data.positions[i]), $"Rest margin failure at vertex {i}.");

            for (int frame = 0; frame < TotalFrames; frame++)
            {
                for (int i = 0; i < VertexCount; i++)
                {
                    Pose pose = data.poses[frame * PartCount + (int)data.ids[i].x];
                    Vector3 p = RotatePacked(data.positions[i], pose.rotation) + XYZ(pose.translation);
                    Require(pose.translation.w == 0f && interior.Contains(p),
                        $"Animated margin or padding failure: frame {frame}, vertex {i}.");
                    if (frame < FrameCount)
                        Require(bounds.Contains(ReadHalf(data.vatPositions, (frame * VertexCount + i) * 4)),
                            $"VAT bounds failure: frame {frame}, vertex {i}.");
                }
            }
            return data;
        }

        private static void AddFace(BakeData data, int part, Vector3 normal,
            Vector3 u, Vector3 v, ref int vertex, ref int index)
        {
            Part p = Parts[part];
            Vector3 half = p.size * 0.5f;
            Vector3 centre = p.centre + Vector3.Scale(normal, half);
            u = Vector3.Scale(u, half);
            v = Vector3.Scale(v, half);
            int first = vertex;
            data.positions[first] = centre - u - v;
            data.positions[first + 1] = centre + u - v;
            data.positions[first + 2] = centre + u + v;
            data.positions[first + 3] = centre - u + v;
            for (int j = 0; j < 4; j++)
            {
                data.normals[vertex] = normal;
                data.ids[vertex] = new Vector2(part, vertex);
                vertex++;
            }
            data.indices[index++] = first;
            data.indices[index++] = first + 1;
            data.indices[index++] = first + 2;
            data.indices[index++] = first;
            data.indices[index++] = first + 2;
            data.indices[index++] = first + 3;
        }

        internal static void EvaluatePose(int frame, int part, out Quaternion q, out Vector3 t)
        {
            Require(frame >= 0 && frame < TotalFrames && part >= 0 && part < PartCount,
                "Invalid clip sample.");

            bool pulse = frame >= FrameCount;
            float weight = 0f;
            if (pulse)
                weight = Pulse[frame - FrameCount];
            else if (frame != 0 && frame != FrameCount / 2)
                weight = Mathf.Sin(2f * Mathf.PI * frame / FrameCount);

            q = Quaternion.identity;
            if (weight != 0f)
            {
                switch (part)
                {
                    case 1: q = Quaternion.AngleAxis((pulse ? 6f : 9f) * weight, Vector3.up); break;
                    case 2: q = Quaternion.AngleAxis((pulse ? 40f : 10f) * weight, Vector3.right); break;
                    case 3: q = Quaternion.AngleAxis((pulse ? 26f : -10f) * weight, Vector3.right); break;
                }
            }

            q = q.normalized;
            Vector3 pivot = Parts[part].pivot;
            t = pivot - q * pivot;
        }

        private static string SampleLabel(int frame, int part, int vertex)
        {
            string clip = frame < FrameCount ? ClipName : "MechanicalPulse";
            int local = frame < FrameCount ? frame : frame - FrameCount;
            return $"{clip} frame {local}, part {part}, vertex {vertex}";
        }

        // Independent targets in degrees, ordered by moving part ID.
        private static Vector3 ExpectedAngles(int frame)
        {
            if (frame < FrameCount)
            {
                float s = frame == 0 || frame == 8 ? 0f : (float)Math.Sin(Math.PI * frame / 8.0);
                return new Vector3(9f, 10f, -10f) * s;
            }

            switch (frame - FrameCount)
            {
                case 0: case 7: return Vector3.zero;
                case 1: case 5: return new Vector3(3.6f, 24f, 15.6f);
                case 2: case 3: case 4: return new Vector3(6f, 40f, 26f);
                case 6: return new Vector3(1.5f, 10f, 6.5f);
                default: throw new ArgumentOutOfRangeException(nameof(frame));
            }
        }

        private static void ValidatePackedPose(Pose pose, int frame, int part, int vertex)
        {
            const float tolerance = 1e-5f;
            string label = SampleLabel(frame, part, vertex);
            Vector4 q = pose.rotation;
            Require(Finite(q) && Finite(pose.translation) && pose.translation.w == 0f,
                $"Invalid packed pose at {label}.");

            float degrees = part == 0 || part == 4 ? 0f : ExpectedAngles(frame)[part - 1];
            if (degrees == 0f)
            {
                Require(q.Equals(new Vector4(0f, 0f, 0f, 1f)) && pose.translation.Equals(Vector4.zero),
                    $"Expected exact rest at {label}.");
                return;
            }

            double half = degrees * (Math.PI / 360.0);
            float s = (float)Math.Sin(half);
            float c = (float)Math.Cos(half);
            Vector4 expected = part == 1 ? new Vector4(0f, s, 0f, c) : new Vector4(s, 0f, 0f, c);
            Require(Mathf.Min((q - expected).sqrMagnitude, (q + expected).sqrMagnitude)
                <= tolerance * tolerance, $"Wrong axis or angle at {label}, expected {degrees} degrees.");

            Vector3 pivot = part == 1 ? new Vector3(0f, 0.16f, 0f) :
                new Vector3(part == 2 ? -0.26f : 0.26f, 0.115f, 0f);
            Vector3 t = XYZ(pose.translation);
            Require(Vector3.Distance(RotatePacked(pivot, q) + t, pivot) <= tolerance,
                $"Pivot moved at {label}.");

            if (part == 1)
                return;

            Vector3 tip = RotatePacked(pivot + Vector3.down * 0.32f, q) + t;
            float radians = degrees * Mathf.Deg2Rad;
            Vector3 target = pivot - 0.32f * new Vector3(0f, Mathf.Cos(radians), Mathf.Sin(radians));
            Require(Vector3.Distance(tip, target) <= tolerance,
                $"Wrong arm reach at {label}, expected {target:G9}, got {tip:G9}.");
        }

        private static void ReferenceVertex(BakeData data, int frame, int vertex,
            out Vector3 p, out Vector3 n)
        {
            int part = (int)data.ids[vertex].x;
            EvaluatePose(frame, part, out Quaternion q, out _);
            Vector3 pivot = Parts[part].pivot;
            p = q * (data.positions[vertex] - pivot) + pivot;
            n = (q * data.normals[vertex]).normalized;
        }

        private static Vector3 RotatePacked(Vector3 p, Vector4 q)
        {
            Vector3 axis = XYZ(q);
            Vector3 t = 2f * Vector3.Cross(axis, p);
            return p + q.w * t + Vector3.Cross(axis, t);
        }

        private static void WriteHalf(ushort[] dst, int offset, Vector3 v, float w)
        {
            dst[offset] = Mathf.FloatToHalf(v.x);
            dst[offset + 1] = Mathf.FloatToHalf(v.y);
            dst[offset + 2] = Mathf.FloatToHalf(v.z);
            dst[offset + 3] = Mathf.FloatToHalf(w);
        }

        private static Vector3 ReadHalf(ushort[] src, int offset)
        {
            return new Vector3(Mathf.HalfToFloat(src[offset]),
                Mathf.HalfToFloat(src[offset + 1]), Mathf.HalfToFloat(src[offset + 2]));
        }

        private static Vector3 XYZ(Vector4 v) => new Vector3(v.x, v.y, v.z);
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        private static bool Finite(Vector4 v) => Finite(XYZ(v)) && Finite(v.w);

        private static void ValidateGeometry(BakeData data)
        {
            for (int i = 0; i < VertexCount; i++)
            {
                Require(Finite(data.positions[i]) && Finite(data.normals[i]) &&
                    Mathf.Abs(data.normals[i].sqrMagnitude - 1f) <= 1e-5f &&
                    data.ids[i].x == i / 24 && data.ids[i].y == i,
                    $"Invalid vertex {i}.");
            }
            for (int i = 0; i < IndexCount; i += 3)
            {
                int a = data.indices[i], b = data.indices[i + 1], c = data.indices[i + 2];
                Require((uint)a < VertexCount && (uint)b < VertexCount && (uint)c < VertexCount,
                    $"Invalid triangle index at {i}.");
                Require(data.ids[a].x == data.ids[b].x && data.ids[a].x == data.ids[c].x,
                    $"Triangle crosses rigid parts at {i}.");
                Vector3 face = Vector3.Cross(data.positions[b] - data.positions[a],
                    data.positions[c] - data.positions[a]);
                Require(face.sqrMagnitude > 0f &&
                    Vector3.Dot(face.normalized, data.normals[a]) >= 0.9999f &&
                    data.normals[a].Equals(data.normals[b]) && data.normals[a].Equals(data.normals[c]),
                    $"Incorrect triangle winding or normals at {i}.");
            }
        }

        internal static void ValidateMesh(Mesh mesh, BakeData data)
        {
            Require(mesh != null && mesh.isReadable && mesh.vertexCount == VertexCount &&
                mesh.subMeshCount == 1 && mesh.GetTopology(0) == MeshTopology.Triangles &&
                mesh.GetIndexCount(0) == IndexCount && mesh.GetBaseVertex(0) == 0u &&
                mesh.GetIndexStart(0) == 0u && mesh.indexFormat == IndexFormat.UInt16,
                "Generated mesh metadata differs from the authoring data.");
            SubMeshDescriptor submesh = mesh.GetSubMesh(0);
            Require(submesh.indexStart == 0 && submesh.indexCount == IndexCount &&
                submesh.baseVertex == 0 && submesh.firstVertex == 0 &&
                submesh.vertexCount == VertexCount && submesh.topology == MeshTopology.Triangles,
                "Generated submesh descriptor differs from the authoring data.");
            Require(mesh.lodCount == 1, "Generated mesh must have one LOD.");
            MeshLodRange lod = mesh.GetLod(0, 0);
            Require(lod.indexStart == 0u && lod.indexCount == IndexCount,
                "Generated mesh LOD range differs from submesh 0.");
            Require(mesh.HasVertexAttribute(VertexAttribute.Position) &&
                mesh.GetVertexAttributeDimension(VertexAttribute.Position) == 3 &&
                mesh.GetVertexAttributeFormat(VertexAttribute.Position) == VertexAttributeFormat.Float32 &&
                mesh.HasVertexAttribute(VertexAttribute.Normal) &&
                mesh.GetVertexAttributeDimension(VertexAttribute.Normal) == 3 &&
                mesh.GetVertexAttributeFormat(VertexAttribute.Normal) == VertexAttributeFormat.Float32 &&
                mesh.HasVertexAttribute(VertexAttribute.TexCoord1) &&
                mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1) == 2 &&
                mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord1) == VertexAttributeFormat.Float32,
                "Generated mesh vertex attribute layout differs.");
            var ids = new List<Vector2>(VertexCount);
            mesh.GetUVs(1, ids);
            Vector3[] positions = mesh.vertices;
            Vector3[] normals = mesh.normals;
            int[] indices = mesh.GetIndices(0);
            Require(positions.Length == VertexCount && ids.Count == VertexCount &&
                normals.Length == VertexCount && indices.Length == IndexCount,
                "Generated mesh channels are incomplete.");
            for (int i = 0; i < VertexCount; i++)
            {
                Require(positions[i].Equals(data.positions[i]) && normals[i].Equals(data.normals[i]) &&
                    ids[i].Equals(data.ids[i]), $"Generated mesh vertex order/data differs at {i}.");
            }
            for (int i = 0; i < IndexCount; i++)
                Require(indices[i] == data.indices[i], $"Generated mesh index differs at {i}.");
            Require(mesh.bounds.center.Equals(data.bounds.center) &&
                mesh.bounds.extents.Equals(data.bounds.extents) &&
                submesh.bounds.center.Equals(data.bounds.center) &&
                submesh.bounds.extents.Equals(data.bounds.extents),
                "Animated mesh or submesh bounds were not retained.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}