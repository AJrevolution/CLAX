using System;
using CLAX.Rendering;
using UnityEditor;
using UnityEngine;

namespace CLAX.Editor
{
    internal static class RigidAnimationClipBaker
    {
        private const string AssetPath = "Assets/CLAX/Meshes/MechanicalIdleSweep.asset";

        [MenuItem("CLAX/Assets/Bake Mechanical Idle Sweep")]
        private static void Bake()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Bake the clip outside Play Mode.");

            var data = MechanicalAgentAuthoring.Build();
            Mesh mesh = LoadValidatedMesh(data);
            RigidPartPose[] poses = ConvertPoses(data);

            UnityEngine.Object existing = AssetDatabase.LoadMainAssetAtPath(AssetPath);
            if (existing != null && !(existing is RigidAnimationClip))
                throw new InvalidOperationException($"Asset path occupied: {AssetPath}");

            bool update = existing != null;
            string previousGuid = AssetDatabase.AssetPathToGUID(AssetPath);
            var candidate = ScriptableObject.CreateInstance<RigidAnimationClip>();
            try
            {
                candidate.name = "MechanicalIdleSweep";
                candidate.InitializeForBake(mesh, MechanicalAgentAuthoring.ClipName,
                    MechanicalAgentAuthoring.PartCount, MechanicalAgentAuthoring.FrameCount,
                    MechanicalAgentAuthoring.SamplesPerSecond, MechanicalAgentAuthoring.VertexCount,
                    MechanicalAgentAuthoring.IndexCount, data.bounds, poses);

                if (existing == null)
                    AssetDatabase.CreateAsset(candidate, AssetPath);
                else
                {
                    EditorUtility.CopySerialized(candidate, existing);
                    EditorUtility.SetDirty(existing);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceUpdate |
                    ImportAssetOptions.ForceSynchronousImport);

                string guid = AssetDatabase.AssetPathToGUID(AssetPath);
                if (string.IsNullOrEmpty(guid) || (update && guid != previousGuid))
                    throw new InvalidOperationException("Rigid clip asset GUID changed.");

                RigidAnimationClip clip = LoadValidatedClip(mesh, data, poses);
                Selection.activeObject = clip;
                Report(clip, data, guid);
            }
            finally
            {
                if (candidate != null && !AssetDatabase.Contains(candidate))
                    UnityEngine.Object.DestroyImmediate(candidate);
            }
        }

        [MenuItem("CLAX/Assets/Validate Mechanical Idle Sweep")]
        private static void Validate()
        {
            var data = MechanicalAgentAuthoring.Build();
            Mesh mesh = LoadValidatedMesh(data);
            RigidAnimationClip clip = LoadValidatedClip(mesh, data, ConvertPoses(data));
            Report(clip, data, AssetDatabase.AssetPathToGUID(AssetPath));
        }

        private static Mesh LoadValidatedMesh(MechanicalAgentAuthoring.BakeData data)
        {
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MechanicalAgentAuthoring.MeshPath);
            MechanicalAgentAuthoring.ValidateMesh(mesh, data);
            return mesh;
        }

        private static RigidPartPose[] ConvertPoses(MechanicalAgentAuthoring.BakeData data)
        {
            var poses = new RigidPartPose[data.poses.Length];
            for (int i = 0; i < poses.Length; i++)
            {
                poses[i] = new RigidPartPose
                {
                    rotation = data.poses[i].rotation,
                    translation = data.poses[i].translation
                };
            }
            return poses;
        }

        private static RigidAnimationClip LoadValidatedClip(Mesh mesh,
            MechanicalAgentAuthoring.BakeData data, RigidPartPose[] poses)
        {
            var clip = AssetDatabase.LoadAssetAtPath<RigidAnimationClip>(AssetPath);
            if (clip == null)
                throw new InvalidOperationException($"Rigid clip asset missing: {AssetPath}");

            clip.ValidateBakedData(mesh, data.bounds, poses);
            return clip;
        }

        private static void Report(RigidAnimationClip clip, MechanicalAgentAuthoring.BakeData data,
            string guid)
        {
            Debug.Log($"[CLAX][RigidBake] PASS; Clip={clip.ClipName}; Parts={clip.PartCount}; " +
                $"Frames={clip.FrameCount}; Rate={clip.SampleRate}; PoseRecords={clip.PoseCount}; " +
                $"Stride={RigidAnimationClip.PoseStride}; LogicalBytes={clip.LogicalBytes}; " +
                $"Vertices={MechanicalAgentAuthoring.VertexCount}; Indices={MechanicalAgentAuthoring.IndexCount}; " +
                $"Bounds={data.bounds}; MaxPositionError={data.maxRigidPositionError:G9}; " +
                $"MinNormalDot={data.minRigidNormalDot:G9}; GUID={guid}", clip);
        }
    }
}