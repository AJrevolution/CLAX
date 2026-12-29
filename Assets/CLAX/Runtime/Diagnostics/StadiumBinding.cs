using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Rendering
{
    [DisallowMultipleComponent]
    public sealed class StadiumBinding : MonoBehaviour
    {
        public const int SeatVertices = 68;
        [SerializeField] private MeshRenderer _structure;
        [SerializeField] private MeshRenderer _audience;
        [SerializeField] private Mesh _structureMesh;
        [SerializeField] private Mesh _audienceMesh;
        [SerializeField] private Material _material;

        public MeshRenderer Structure => _structure;
        public MeshRenderer Audience => _audience;
        public Mesh StructureMesh => _structureMesh;
        public Mesh AudienceMesh => _audienceMesh;
        public Material Material => _material;

        private static bool Layout(Mesh mesh, int vertices, uint indices) =>
            mesh && mesh.vertexCount == vertices && mesh.subMeshCount == 1 &&
            mesh.indexFormat == IndexFormat.UInt16 && mesh.GetTopology(0) == MeshTopology.Triangles &&
            mesh.GetIndexCount(0) == indices && mesh.HasVertexAttribute(VertexAttribute.Normal) &&
            mesh.HasVertexAttribute(VertexAttribute.Color) && mesh.bounds.size.sqrMagnitude > 0f;

        public static bool ValidStructure(Mesh mesh) => Layout(mesh, 2556, 3924);

        public static int Seats(Mesh mesh) =>
            Layout(mesh, 192 * SeatVertices, 192 * 102) ? mesh.vertexCount / SeatVertices : 0;

        public static bool SupportsWave(Mesh mesh)
        {
            const VertexAttribute uv = VertexAttribute.TexCoord0;
            if (Seats(mesh) != 192 || !mesh.HasVertexAttribute(uv) ||
                mesh.GetVertexAttributeDimension(uv) != 3 ||
                mesh.GetVertexAttributeDimension(VertexAttribute.Color) != 4)
                return false;

            VertexAttributeFormat format = mesh.GetVertexAttributeFormat(uv);
            return (format == VertexAttributeFormat.Float32 || format == VertexAttributeFormat.Float16) &&
                CoversWave(mesh.bounds) && CoversWave(mesh.GetSubMesh(0).bounds);
        }

        private static bool CoversWave(Bounds bounds) =>
            bounds.Contains(new Vector3(-12.90f, 0.70f, 2.255f)) &&
            bounds.Contains(new Vector3(12.90f, 3.119f, 8.25f));
    }
}