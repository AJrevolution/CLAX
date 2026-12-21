using System;
using System.IO;
using CLAX.Rendering;
using UnityEditor;
using UnityEngine;
using Author = CLAX.Editor.MechanicalAgentAuthoring;
using Role = CLAX.Rendering.RigidAnimationClip.Role;

namespace CLAX.Editor
{
    internal static class RigidAnimationClipBaker
    {
        private const string IdlePath = "Assets/CLAX/Meshes/MechanicalIdleSweep.asset";
        private const string PulsePath = "Assets/CLAX/Meshes/MechanicalPulse.asset";

        [MenuItem("CLAX/Assets/Bake Mechanical Clips")]
        private static void Bake() => Process(true);

        [MenuItem("CLAX/Assets/Validate Mechanical Clips")]
        private static void Validate() => Process(false);

        private static void Process(bool bake)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run mechanical authoring outside Play Mode.");

            var data = Author.Build();
            Mesh mesh = AssetDatabase.LoadMainAssetAtPath(Author.MeshPath) as Mesh;
            Author.ValidateMesh(mesh, data);

            var idle = Convert(data, 0, Author.FrameCount);
            var pulse = Convert(data, Author.FrameCount, Author.PulseFrames);
            string idleGuid = CheckPath(IdlePath);
            string pulseGuid = CheckPath(PulsePath);
            if (bake)
            {
                var a = ScriptableObject.CreateInstance<RigidAnimationClip>();
                RigidAnimationClip b = null;
                try
                {
                    b = ScriptableObject.CreateInstance<RigidAnimationClip>();
                    a.name = "MechanicalIdleSweep";
                    b.name = "MechanicalPulse";
                    a.InitializeForBake(mesh, Role.Idle, Author.ClipName, true, Author.PartCount,
                        Author.FrameCount, Author.SamplesPerSecond, Author.VertexCount,
                        Author.IndexCount, data.bounds, idle);
                    b.InitializeForBake(mesh, Role.Pulse, "MechanicalPulse", false, Author.PartCount,
                        Author.PulseFrames, Author.SamplesPerSecond, Author.VertexCount,
                        Author.IndexCount, data.bounds, pulse);

                    Save(a, IdlePath, idleGuid);
                    Save(b, PulsePath, pulseGuid);
                    AssetDatabase.SaveAssets();
                    const ImportAssetOptions flags = ImportAssetOptions.ForceUpdate |
                        ImportAssetOptions.ForceSynchronousImport;
                    AssetDatabase.ImportAsset(IdlePath, flags);
                    AssetDatabase.ImportAsset(PulsePath, flags);
                }
                finally
                {
                    ReleaseTemporary(a);
                    ReleaseTemporary(b);
                }
            }

            CheckSaved(IdlePath, idleGuid, Role.Idle, mesh, data.bounds, idle);
            CheckSaved(PulsePath, pulseGuid, Role.Pulse, mesh, data.bounds, pulse);
            int records = checked(idle.Length + pulse.Length);
            Debug.Log($"[CLAX][RigidBake] PASS; IdleSweep={idle.Length}; MechanicalPulse={pulse.Length}; " +
                $"PoseRecords={records}; PoseStride={RigidAnimationClip.PoseStride}; " +
                $"LogicalBytes={checked(records * RigidAnimationClip.PoseStride)}; " +
                $"Samples={data.positions.Length * (Author.FrameCount + Author.PulseFrames)}; " +
                $"Bounds={data.bounds}; MaxPositionError={data.maxRigidPositionError:G9}; " +
                $"MinNormalDot={data.minRigidNormalDot:G9}", mesh);
        }

        private static string CheckPath(string path)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset is RigidAnimationClip)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!string.IsNullOrEmpty(guid))
                    return guid;
            }
            if (asset != null || File.Exists(path) || Directory.Exists(path))
                throw new InvalidOperationException($"Occupied or unreadable asset path: {path}");
            return null;
        }

        private static RigidPartPose[] Convert(Author.BakeData data, int first, int frames)
        {
            var result = new RigidPartPose[checked(frames * Author.PartCount)];
            int start = checked(first * Author.PartCount);
            for (int i = 0; i < result.Length; i++)
            {
                var pose = data.poses[start + i];
                result[i] = new RigidPartPose
                {
                    rotation = pose.rotation,
                    translation = pose.translation
                };
            }
            return result;
        }

        private static void Save(RigidAnimationClip source, string path, string guid)
        {
            if (guid == null)
            {
                AssetDatabase.CreateAsset(source, path);
                if (!AssetDatabase.Contains(source))
                    throw new InvalidOperationException($"Could not create {path}.");
                return;
            }

            var existing = AssetDatabase.LoadAssetAtPath<RigidAnimationClip>(path);
            if (existing == null || AssetDatabase.AssetPathToGUID(path) != guid)
                throw new InvalidOperationException($"Asset changed during bake: {path}");
            EditorUtility.CopySerialized(source, existing);
            EditorUtility.SetDirty(existing);
        }

        private static void CheckSaved(string path, string previous, Role role, Mesh mesh,
            Bounds bounds, RigidPartPose[] expected)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            var asset = AssetDatabase.LoadMainAssetAtPath(path) as RigidAnimationClip;
            if (asset == null || string.IsNullOrEmpty(guid) || (previous != null && previous != guid))
                throw new InvalidOperationException($"Missing asset or GUID changed: {path}");
            asset.ValidateBakedData(mesh, role, bounds, expected);
        }

        private static void ReleaseTemporary(RigidAnimationClip clip)
        {
            if (clip != null && !AssetDatabase.Contains(clip))
                UnityEngine.Object.DestroyImmediate(clip);
        }
    }
}