using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace CLAX.Editor
{
    internal static class MechanicalAnimationProbeBake
    {
        private const string DataPath = "Assets/CLAX/Meshes/MechanicalAnimationProbe.bytes";
        private const uint Magic = 0x434C4158u;

        [MenuItem("CLAX/Assets/Bake Mechanical Animation Probe")]
        private static void Bake()
        {
            var data = MechanicalAgentAuthoring.Build();
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MechanicalAgentAuthoring.MeshPath);
            MechanicalAgentAuthoring.ValidateMesh(mesh, data);

            byte[] bytes;
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(Magic);
                    writer.Write(MechanicalAgentAuthoring.VertexCount);
                    writer.Write(MechanicalAgentAuthoring.PartCount);
                    writer.Write(MechanicalAgentAuthoring.FrameCount);
                    foreach (var pose in data.poses)
                    {
                        WriteVector(writer, pose.rotation);
                        WriteVector(writer, pose.translation);
                    }
                    foreach (ushort value in data.vatPositions)
                        writer.Write(value);
                    foreach (ushort value in data.vatNormals)
                        writer.Write(value);
                }
                bytes = stream.ToArray();
            }
            if (bytes.Length != 33296)
                throw new InvalidOperationException("Unexpected probe bake length.");

            File.WriteAllBytes(DataPath, bytes);
            AssetDatabase.ImportAsset(DataPath, ImportAssetOptions.ForceSynchronousImport);
            TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(DataPath);
            if (asset == null)
                throw new InvalidOperationException("Probe TextAsset import failed.");
            byte[] imported = asset.bytes;
            if (imported.Length != bytes.Length)
                throw new InvalidOperationException("Imported byte count differs.");
            for (int i = 0; i < bytes.Length; i++)
                if (imported[i] != bytes[i])
                    throw new InvalidOperationException($"Imported data differs at byte {i}.");

            Selection.activeObject = asset;
            Debug.Log($"[CLAX][AgentBake] PASS; Bytes={bytes.Length}; RigidBytes=2560; " +
                      $"VATBytes=30720; MaxPositionError={data.maxPositionError:G9}; " +
                      $"MinNormalDot={data.minNormalDot:G9}", asset);
        }

        private static void WriteVector(BinaryWriter writer, Vector4 v)
        {
            writer.Write(v.x);
            writer.Write(v.y);
            writer.Write(v.z);
            writer.Write(v.w);
        }
    }
}