using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace CLAX.Editor
{
    internal sealed class ArenaMeshBaker
    {
        internal const string MeshPath = "Assets/CLAX/Meshes/ArenaDeck.asset";
        internal const string MaterialPath = "Assets/CLAX/Materials/ArenaDeck.mat";
        private const string ShaderPath = "Assets/CLAX/Shaders/ClaxArena.shader";
        private const float End = 5.2f;
        private const float Floor = -0.33f;

        private readonly List<Vector3> _positions = new List<Vector3>();
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<int> _indices = new List<int>();
        private Vector3[] _normals;
        private readonly Color _deck = Linear(0x263247);
        private int _side;

        [MenuItem("CLAX/Assets/Bake Arena Deck")]
        private static void Bake()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before baking.");

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (!shader || ShaderUtil.ShaderHasError(shader) || !shader.isSupported)
                throw new InvalidOperationException("Check the arena shader import.");

            Mesh mesh = Existing<Mesh>(MeshPath);
            Material material = Existing<Material>(MaterialPath);
            if (material && material.shader != shader)
                throw new InvalidOperationException("Unexpected shader on " + MaterialPath);

            var baker = new ArenaMeshBaker();
            baker.Build();
            baker.Validate();

            bool create = !mesh;
            if (create)
                mesh = new Mesh { name = "ArenaDeck" };
            else
                mesh.Clear(false);

            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(baker._positions);
            mesh.SetNormals(baker._normals);
            mesh.SetColors(baker._colors);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(baker._indices, 0, true);

            if (create)
                AssetDatabase.CreateAsset(mesh, MeshPath);
            else
            {
                EditorUtility.SetDirty(mesh);
                AssetDatabase.SaveAssetIfDirty(mesh);
            }

            if (!material)
            {
                material = new Material(shader) { name = "ArenaDeck" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            if (Existing<Mesh>(MeshPath) != mesh || Existing<Material>(MaterialPath) != material)
                throw new InvalidOperationException("Arena assets were not saved.");

            Debug.Log($"ArenaDeck {mesh.vertexCount} vertices, {mesh.GetIndexCount(0) / 3} triangles, " +
                $"mesh {AssetDatabase.AssetPathToGUID(MeshPath)}, material {AssetDatabase.AssetPathToGUID(MaterialPath)}", mesh);
        }

        private static T Existing<T>(string path) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset is T expected)
                return expected;
            if (asset || File.Exists(path) || Directory.Exists(path) || File.Exists(path + ".meta"))
                throw new InvalidOperationException("Resolve asset conflict at " + path);
            return null;
        }

        private static Color Linear(int rgb)
        {
            Color display = new Color32((byte)((rgb >> 16) & 255), (byte)((rgb >> 8) & 255),
                (byte)(rgb & 255), 255);
            return display.linear;
        }

        private void Build()
        {
            Half(-1, Linear(0x1B3649), Linear(0x3CDEDB));
            Half(1, Linear(0x383040), Linear(0xFF9956));

            var corners = new[]
            {
                new Vector3(-10f, 0f, -End), new Vector3(-10f, 0f, End),
                new Vector3(10f, 0f, End), new Vector3(10f, 0f, -End)
            };
            Vector3 down = Vector3.up * Floor;
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = corners[i];
                Vector3 b = corners[(i + 1) % 4];
                Quad(a, a + down, b + down, b, Linear(i == 3 ? 0x192235 : 0x131D2E));
            }
            Quad(corners[3] + down, corners[2] + down, corners[1] + down, corners[0] + down,
                Linear(0x111928));
        }

        private void Half(int side, Color panel, Color accent)
        {
            _side = side;
            Rect(0f, 0.04f, -End, End, _deck);
            float last = -End;
            for (int i = -5; i <= 5; i++)
            {
                float z = 0.8f * i;
                float lo = z - 0.15f;
                float hi = z + 0.15f;
                Rect(0.04f, 0.24f, last, lo, _deck);
                Vector3 tip = Point(0.04f, z);
                Vector3 a = Point(0.24f, lo);
                Vector3 b = Point(0.24f, hi);
                Top(tip, b, a, accent);
                Top(tip, a, Point(0.04f, lo), _deck);
                Top(tip, Point(0.04f, hi), b, _deck);
                last = hi;
            }
            Rect(0.04f, 0.24f, last, End, _deck);
            Rect(0.24f, 0.29f, -End, End, _deck);
            Rect(0.29f, 0.35f, -End, End, accent);

            Rect(0.35f, 0.78f, -4.3f, 4.3f, _deck);
            Rect(9.22f, 10f, -4.3f, 4.3f, _deck);
            Color line = Color.Lerp(panel, Linear(0x8999B0), 0.095f);
            float start = 0.78f;
            for (int i = 1; i <= 9; i += 2)
            {
                PanelBand(start, i - 0.012f, panel, line);
                Rect(i - 0.012f, i + 0.012f, -4.3f, 4.3f, line);
                start = i + 0.012f;
            }
            PanelBand(start, 9.22f, panel, line);
            Border(-1, accent);
            Border(1, accent);
        }

        private void PanelBand(float x0, float x1, Color panel, Color line)
        {
            float start = -4.3f;
            for (int i = -4; i <= 4; i += 2)
            {
                Rect(x0, x1, start, i - 0.012f, panel);
                Rect(x0, x1, i - 0.012f, i + 0.012f, line);
                start = i + 0.012f;
            }
            Rect(x0, x1, start, 4.3f, panel);
        }

        private void Border(int sign, Color accent)
        {
            void Band(float x0, float x1, float a, float b, Color color) =>
                Rect(x0, x1, sign > 0 ? a : -b, sign > 0 ? b : -a, color);

            Band(0.35f, 10f, 4.3f, 4.61f, _deck);
            Band(0.35f, 0.58f, 4.61f, 4.67f, _deck);
            Band(0.58f, 9.42f, 4.61f, 4.67f, accent);
            Band(9.42f, 10f, 4.61f, 4.67f, _deck);
            Band(0.35f, 10f, 4.67f, 4.73f, _deck);
            float start = 0.35f;
            for (int i = 1; i <= 9; i++)
            {
                Band(start, i - 0.08f, 4.73f, 4.83f, _deck);
                Band(i - 0.08f, i + 0.08f, 4.73f, 4.83f, accent);
                start = i + 0.08f;
            }
            Band(start, 10f, 4.73f, 4.83f, _deck);
            Band(0.35f, 10f, 4.83f, End, _deck);
        }

        private Vector3 Point(float distance, float z) => new Vector3(_side * distance, 0f, z);

        private void Rect(float x0, float x1, float z0, float z1, Color color)
        {
            if (x0 >= x1 || z0 >= z1)
                throw new InvalidOperationException("Empty deck tile.");

            Vector3 a = Point(x0, z0);
            Vector3 b = Point(x0, z1);
            Vector3 c = Point(x1, z1);
            Vector3 d = Point(x1, z0);
            if (_side > 0)
                Quad(a, b, c, d, color);
            else
                Quad(a, d, c, b, color);
        }

        private void Top(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int first = _positions.Count;
            Vertex(a, color);
            Vertex(_side > 0 ? b : c, color);
            Vertex(_side > 0 ? c : b, color);
            Triangle(first, first + 1, first + 2);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            int first = _positions.Count;
            Vertex(a, color);
            Vertex(b, color);
            Vertex(c, color);
            Vertex(d, color);
            Triangle(first, first + 1, first + 2);
            Triangle(first, first + 2, first + 3);
        }

        private void Vertex(Vector3 position, Color color)
        {
            _positions.Add(position);
            _colors.Add(color);
        }

        private void Triangle(int a, int b, int c)
        {
            _indices.Add(a);
            _indices.Add(b);
            _indices.Add(c);
        }

        private void Validate()
        {
            if (_positions.Count != _colors.Count || _positions.Count >= ushort.MaxValue)
                throw new InvalidOperationException("Invalid deck streams.");

            if (_positions.Count != 1322 || _indices.Count != 1884)
                throw new InvalidOperationException("Unexpected deck topology.");

            _normals = new Vector3[_positions.Count];
            double area = 0;
            var center = new Vector3(0f, Floor * 0.5f, 0f);
            for (int i = 0; i < _indices.Count; i += 3)
            {
                Vector3 a = _positions[_indices[i]];
                Vector3 b = _positions[_indices[i + 1]];
                Vector3 c = _positions[_indices[i + 2]];
                Vector3 normal = Vector3.Cross(b - a, c - a);
                if (!(Vector3.Dot(normal, a - center) > 0f))
                    throw new InvalidOperationException($"Invalid deck triangle {i / 3}.");
                if (normal.y > 0f)
                    area += normal.y * 0.5;

                Vector3 face = normal.normalized;
                for (int j = 0; j < 3; j++)
                {
                    int index = _indices[i + j];
                    Vector3 previous = _normals[index];
                    if (previous.sqrMagnitude > 0f && !(Vector3.Dot(previous, face) > 0.99999f))
                        throw new InvalidOperationException($"Shared hard edge at vertex {index}.");
                    _normals[index] = face;
                }
            }

            for (int i = 0; i < _normals.Length; i++)
                if (!(Mathf.Abs(_normals[i].sqrMagnitude - 1f) < 0.00001f))
                    throw new InvalidOperationException($"Invalid deck normal at vertex {i}.");

            if (Math.Abs(area - 208.0) > 0.001)
                throw new InvalidOperationException($"Unexpected deck area {area}.");
        }
    }
}