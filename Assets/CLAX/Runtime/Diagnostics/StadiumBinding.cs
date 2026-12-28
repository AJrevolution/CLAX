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
    }
}