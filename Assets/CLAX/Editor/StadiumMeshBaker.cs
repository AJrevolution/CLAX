using System;
using System.Collections.Generic;
using System.IO;
using CLAX.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Editor
{
    internal sealed class StadiumMeshBaker
    {
        internal const string StructurePath = "Assets/CLAX/Meshes/StadiumStructure.asset";
        internal const string AudiencePath = "Assets/CLAX/Meshes/StadiumAudience.asset";
        private const float Base = -0.33f;
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<int> _indices = new List<int>();
        private Vector3 _origin, _along, _back;
        private int _count;
        private readonly List<Vector3> _wave = new List<Vector3>();

        [MenuItem("CLAX/Assets/Refresh Stadium Audience")]
        private static void RefreshAudience()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before refreshing.");
            RequireDeckMaterial();
            Mesh current = Existing(AudiencePath, "StadiumAudience");
            if (StadiumBinding.Seats(current) != 192 || !current.isReadable)
                throw new InvalidOperationException("Restore the readable StadiumAudience asset.");

            var seats = new StadiumMeshBaker();
            seats.BuildAudience();
            Mesh next = seats.Finish("StadiumAudience");
            try
            {
                CheckStaticData(current, next);
                Mesh saved = Store(next, current, AudiencePath);
                seats.VerifyWave(saved);
                Debug.Log("StadiumAudience refreshed. 192 spectators, 8 sections.", saved);
            }
            finally
            {
                if (!EditorUtility.IsPersistent(next))
                    UnityEngine.Object.DestroyImmediate(next);
            }
        }

        private static void CheckStaticData(Mesh current, Mesh next)
        {
            Vector3[] p = current.vertices, q = next.vertices;
            Vector3[] n = current.normals, m = next.normals;
            Color[] a = current.colors, b = next.colors;
            for (int i = 0; i < p.Length; i++)
                if (!p[i].Equals(q[i]) || !n[i].Equals(m[i]) ||
                    a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b)
                    throw new InvalidOperationException($"Audience geometry changed at vertex {i}.");

            int[] before = current.GetIndices(0), after = next.GetIndices(0);
            for (int i = 0; i < before.Length; i++)
                if (before[i] != after[i])
                    throw new InvalidOperationException($"Audience index changed at {i}.");
        }

        private void VerifyWave(Mesh mesh)
        {
            if (_count != 192 || !StadiumBinding.SupportsWave(mesh) ||
                mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) != VertexAttributeFormat.Float32)
                throw new InvalidOperationException("Invalid audience streams or bounds.");
            var uv = new List<Vector3>(mesh.vertexCount);
            mesh.GetUVs(0, uv);
            Color[] colors = mesh.colors;
            if (uv.Count != mesh.vertexCount || colors.Length != uv.Count)
                throw new InvalidOperationException("Incomplete audience attributes.");
            for (int i = 0; i < uv.Count; i++)
                if (!uv[i].Equals(_wave[i]) || colors[i].a != 0f)
                    throw new InvalidOperationException($"Invalid audience tag or UV at {i}.");
        }

        [MenuItem("CLAX/Assets/Bake Stadium")]
        private static void Bake()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before baking.");

            RequireDeckMaterial();
            Mesh oldShell = Existing(StructurePath, "StadiumStructure");
            Mesh oldSeats = Existing(AudiencePath, "StadiumAudience");
            var shell = new StadiumMeshBaker();
            var seats = new StadiumMeshBaker();
            shell.BuildStructure();
            seats.BuildAudience();

            Mesh a = null, b = null;
            try
            {
                a = shell.Finish("StadiumStructure");
                b = seats.Finish("StadiumAudience");
                if (!StadiumBinding.ValidStructure(a) || StadiumBinding.Seats(b) != seats._count ||
                    seats._count != 192 || (a.GetIndexCount(0) + b.GetIndexCount(0)) / 3 > 8000)
                    throw new InvalidOperationException("Check stadium topology and triangle budget.");

                Mesh structure = Store(a, oldShell, StructurePath);
                Mesh crowd = Store(b, oldSeats, AudiencePath);
                Debug.Log($"StadiumStructure {structure.vertexCount} vertices, " +
                    $"{structure.GetIndexCount(0) / 3} triangles. StadiumAudience {crowd.vertexCount} vertices, " +
                    $"{crowd.GetIndexCount(0) / 3} triangles. {seats._count} baked spectators.", crowd);
            }
            finally
            {
                if (a && !EditorUtility.IsPersistent(a)) UnityEngine.Object.DestroyImmediate(a);
                if (b && !EditorUtility.IsPersistent(b)) UnityEngine.Object.DestroyImmediate(b);
            }
        }

        internal static Material RequireDeckMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(ArenaMeshBaker.MaterialPath);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/CLAX/Shaders/ClaxArena.shader");
            if (!m || !shader || m.shader != shader || shader.name != "CLAX/Arena" ||
                !shader.isSupported || ShaderUtil.ShaderHasError(shader) || m.FindPass("ArenaGBuffer") < 0)
                throw new InvalidOperationException("Check the ArenaDeck material and arena shader.");
            return m;
        }

        internal static Mesh Existing(string path, string expected)
        {
            var main = AssetDatabase.LoadMainAssetAtPath(path);
            if (main is Mesh mesh && mesh.name == expected &&
                AssetDatabase.LoadAllAssetsAtPath(path).Length == 1 && AssetDatabase.IsOpenForEdit(mesh, out _))
                return mesh;
            if (main || File.Exists(path) || Directory.Exists(path) || File.Exists(path + ".meta"))
                throw new InvalidOperationException("Resolve asset conflict or read-only file at " + path);
            return null;
        }

        private static Mesh Store(Mesh source, Mesh target, string path)
        {
            if (!target)
            {
                AssetDatabase.CreateAsset(source, path);
                target = source;
            }
            else
            {
                EditorUtility.CopySerialized(source, target);
                EditorUtility.SetDirty(target);
                AssetDatabase.SaveAssetIfDirty(target);
            }
            if (Existing(path, source.name) != target)
                throw new InvalidOperationException("Could not save " + path);
            return target;
        }

        private static Color Linear(int rgb)
        {
            Color c = new Color32((byte)(rgb >> 16), (byte)((rgb >> 8) & 255), (byte)(rgb & 255), 255);
            return c.linear;
        }

        private Mesh Finish(string label)
        {
            int count = _vertices.Count;
            bool audience = label == "StadiumAudience";
            if (_wave.Count != (audience ? count : 0) ||
                count == 0 || count > ushort.MaxValue || _colors.Count != count ||
                _normals.Count != count || _indices.Count == 0 || _indices.Count % 3 != 0)
                throw new InvalidOperationException("Invalid streams in " + label);

            for (int i = 0; i < count; i++)
            {
                Vector3 p = _vertices[i];
                Color c = _colors[i];
                if (!(p.sqrMagnitude < float.PositiveInfinity &&
                    Mathf.Abs(_normals[i].sqrMagnitude - 1f) < 0.00001f &&
                    c.r >= 0 && c.r <= 1 && c.g >= 0 && c.g <= 1 && c.b >= 0 && c.b <= 1 &&
                    c.a == (audience ? 0f : 1f)))
                    throw new InvalidOperationException($"{label} invalid vertex {i}");
            }
            for (int i = 0; i < _indices.Count; i += 3)
            {
                int a = _indices[i], b = _indices[i + 1], c = _indices[i + 2];
                if ((uint)a >= count || (uint)b >= count || (uint)c >= count)
                    throw new InvalidOperationException("Invalid index in " + label);
                Vector3 n = Vector3.Cross(_vertices[b] - _vertices[a], _vertices[c] - _vertices[a]);
                if (!(n.sqrMagnitude > 1e-10f && Vector3.Dot(n.normalized, _normals[a]) > 0.99999f &&
                    _normals[a].Equals(_normals[b]) && _normals[b].Equals(_normals[c])))
                    throw new InvalidOperationException($"{label} invalid triangle {i / 3}");
            }

            var mesh = new Mesh { name = label, indexFormat = IndexFormat.UInt16 };
            try
            {
                mesh.SetVertices(_vertices);
                mesh.SetNormals(_normals);
                mesh.SetColors(_colors);
                if (audience)
                    mesh.SetUVs(0, _wave);
                mesh.subMeshCount = 1;
                mesh.SetTriangles(_indices, 0, true);
                Bounds bounds = mesh.bounds;
                bounds.Expand(0.0001f);
                foreach (Vector3 p in _vertices)
                    if (!bounds.Contains(p))
                        throw new InvalidOperationException("Invalid bounds in " + label);
                if (audience)
                {
                    bounds.SetMinMax(bounds.min, bounds.max + Vector3.up * 0.182f);
                    SubMeshDescriptor sub = mesh.GetSubMesh(0);
                    sub.bounds = bounds;
                    mesh.SetSubMesh(0, sub, MeshUpdateFlags.DontRecalculateBounds);
                }
                mesh.bounds = bounds;
                if (audience)
                    VerifyWave(mesh);
                return mesh;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                throw;
            }
        }

        // Each convex part supplies its own interior point, including mirrored returns.
        private void Face(Vector3 inside, int rgb, params Vector3[] points)
        {
            Vector3 n = Vector3.Cross(points[1] - points[0], points[2] - points[0]);
            if (Vector3.Dot(n, points[0] - inside) < 0)
            {
                Array.Reverse(points);
                n = -n;
            }
            n.Normalize();
            Color color = Linear(rgb);
            int first = _vertices.Count;
            foreach (Vector3 p in points)
            {
                if (!(Vector3.Dot(n, p - inside) > 0.00001f))
                    throw new InvalidOperationException("Invalid outward face.");
                _vertices.Add(p);
                _normals.Add(n);
                _colors.Add(color);
            }
            for (int i = 2; i < points.Length; i++)
            {
                _indices.Add(first);
                _indices.Add(first + i - 1);
                _indices.Add(first + i);
            }
        }

        private void Prism(Vector3 offset, int color, int bevel, params Vector3[] profile)
        {
            Vector3 mid = Vector3.zero;
            var end = new Vector3[profile.Length];
            for (int i = 0; i < profile.Length; i++)
            {
                mid += profile[i];
                end[i] = profile[i] + offset;
            }
            mid = mid / profile.Length + offset * 0.5f;
            for (int i = 0; i < profile.Length; i++)
            {
                int j = (i + 1) % profile.Length;
                Face(mid, i == 1 ? bevel : color, profile[i], profile[j], end[j], end[i]);
            }
            Face(mid, color, profile);
            Face(mid, color, end);
        }

        private Vector3 P(float x, float y, float z) =>
            _origin + _along * x + Vector3.up * y + _back * z;

        private void Box(float l, float r, float low, float high, float front, float rear, int color)
        {
            Prism(_back * (rear - front), color, color, P(l, low, front), P(l, high, front),
                P(r, high, front), P(r, low, front));
        }

        private void Section(int section)
        {
            int sign = section < 4 ? -1 : 1;
            bool side = section == 0 || section == 7;
            float x = section < 4 ? 4 - section : section - 3;
            _origin = side ? new Vector3(sign * 11.2f, 0, 3.6f) :
                new Vector3(sign * (1.65f + (x - 1) * 3.2f), 0, 6.55f);
            _along = side ? Vector3.forward : Vector3.right;
            _back = side ? Vector3.right * sign : Vector3.forward;
        }

        private static float Tread(int row) => 0.70f + 0.72f * row;

        private void BuildStructure()
        {
            for (int section = 0; section < 8; section++)
            {
                Section(section);
                int stripe = section < 4 ? 0x307A86 : 0x9D593C;
                for (int row = 0; row < 3; row++)
                {
                    float f = 0.8f * row - 0.4f;
                    float h = Tread(row);
                    Prism(_along * 2.84f, 0x28364B, 0x536680,
                        P(-1.42f, Base, f), P(-1.42f, h - 0.08f, f),
                        P(-1.42f, h, f + 0.08f), P(-1.42f, h, f + 0.8f), P(-1.42f, Base, f + 0.8f));
                }
                Box(-1.42f, 1.42f, Base, 0.48f, -0.56f, -0.4f, 0x172339);
                Box(-1.14f, 1.14f, 0.29f, 0.36f, -0.58f, -0.56f, stripe);
            }

            _origin = Vector3.zero;
            _along = Vector3.right;
            _back = Vector3.forward;
            Box(-9.47f, 9.47f, Base, -0.08f, 5.2f, 5.99f, 0x151F31);
            for (int gap = -2; gap <= 2; gap++)
            {
                float x = gap == 0 ? 0 : gap * 3.2f + (gap < 0 ? -0.05f : 0.05f);
                float w = gap == 0 ? 0.23f : 0.18f;
                for (int i = 0; i < 6; i++)
                    Box(x - w, x + w, Base, 0.34f + 0.36f * i,
                        6.15f + 0.4f * i, 6.55f + 0.4f * i, 0x1C283A);
            }
            Wing(-1);
            Wing(1);
        }

        private void Wing(int sign)
        {
            _origin = Vector3.zero;
            _along = Vector3.right * sign;
            _back = Vector3.forward;
            int trim = sign < 0 ? 0x4499A2 : 0xC57648;
            Prism(Vector3.up * 1.55f, 0x1C2A40, 0x32415A, P(9.47f, Base, 5.99f),
                P(10.64f, Base, 5.02f), P(13.2f, Base, 5.02f),
                P(10.75f, Base, 8.55f), P(9.47f, Base, 8.55f));
            const float gateCenter = 0.15f;
            const float gateWidthScale = 0.8f;
            Box(10.0f, 10.64f, Base, -0.08f, gateCenter + 1.28f * gateWidthScale, 5.02f, 0x151F31);
            for (int k = 0; k < 2; k++)
            {
                float x = k == 0 ? 3.25f : 9.68f;
                Box(x - 0.22f, x + 0.22f, Base, 2.3f, 8.55f, 8.94f, 0x1A2639);
                Prism(Vector3.forward * 0.16f, trim, trim, P(x - 0.16f, 2.3f, 8.65f),
                    P(x - 0.16f, 3.96f, 8.65f), P(x + 0.16f, 4.3f, 8.65f), P(x + 0.16f, 2.3f, 8.65f));
            }

            _along = Vector3.forward * gateWidthScale;
            _back = Vector3.right * sign;
            _origin = Vector3.forward * gateCenter;
            Box(-1.28f, 1.28f, Base, 0.02f, 10, 11.3f, 0x29394E);
            Box(-1.04f, 1.04f, 0.02f, 2.17f, 10.70f, 10.84f, 0x101929);
            for (int k = 0; k < 2; k++)
            {
                float x = k == 0 ? -1.12f : 1.12f;
                Prism(_back * 0.44f, 0x394B64, 0x62748A, P(x - 0.19f, 0.02f, 10.26f),
                    P(x - 0.19f, 1.8f, 10.26f), P(x - 0.08f, 2.17f, 10.26f),
                    P(x + 0.19f, 2.17f, 10.26f), P(x + 0.19f, 0.02f, 10.26f));
                Box(x - 0.06f, x + 0.06f, 0.25f, 1.8f, 10.23f, 10.26f, trim);
            }
            Box(-1.31f, 1.31f, 2.17f, 2.49f, 10.21f, 10.84f, 0x41536C);
            Box(-0.8f, 0.8f, 2.24f, 2.38f, 10.18f, 10.21f, trim);
        }

        private void BuildAudience()
        {
            for (int section = 0; section < 8; section++)
            {
                Section(section);
                for (int row = 0; row < 3; row++)
                    for (int seat = 0; seat < 8; seat++)
                    {
                        int id = (section * 3 + row) * 8 + seat;
                        Vector3 foot = P((seat - 3.5f) * 0.34f, Tread(row), row * 0.8f);
                        int before = _vertices.Count;
                        Spectator(foot, id, section < 4);
                        if (id != _count || _vertices.Count - before != StadiumBinding.SeatVertices)
                            throw new InvalidOperationException("Invalid seat " + id);
                        _count++;
                    }
            }
        }

        private void Spectator(Vector3 foot, int id, bool left)
        {
            int variant = (id * 17 + id / 5 + id / 24) % 11;
            float height = 0.66f + (variant - 5) * 0.005f;
            float width = 0.14f + (variant % 4) * 0.005f;
            int accent = left ? 0x438999 : 0xAD6A4C;
            int armor = left ? 0x305267 : 0x6D4744;
            int helmet = variant < 5 ? accent : 0x68788B;
            int body = variant > 8 ? accent : armor;
            float chin = height - 0.113f;
            float collar = chin - 0.087f;
            int first = _vertices.Count;
            Band(foot, 0, collar, 0.096f, width, 0.093f, body, true);
            Band(foot, collar, chin, 0.063f, 0.063f, 0.056f, 0x121D2D, false);

            Vector3 center = foot + Vector3.up * height;
            Vector3 f = center - _back * 0.1f;
            Vector3 l = f - _along * 0.11f;
            Vector3 r = f + _along * 0.11f;
            Vector3 d = _back * 0.2f;
            Vector3 up = Vector3.up * 0.113f;
            Vector3 low = Vector3.up * -0.027f;
            Vector3 high = Vector3.up * 0.031f;
            Face(center, helmet, l - up, l + low, r + low, r - up);
            Face(center, 0x101D2B, l + low, l + high, r + high, r + low);
            Face(center, helmet, l + high, l + up, r + up, r + high);
            Face(center, helmet, l + up, r + up, r + up + d, l + up + d);
            Face(center, armor, l - up, r - up, r - up + d, l - up + d);
            Face(center, helmet, l - up, l + up, l + up + d, l - up + d);
            Face(center, helmet, r - up, r + up, r + up + d, r - up + d);
            Face(center, armor, l - up + d, l + up + d, r + up + d, r - up + d);

            if (_wave.Count != first || _vertices.Count - first != StadiumBinding.SeatVertices ||
                !(collar > 0f))
                throw new InvalidOperationException($"Invalid audience span for seat {id}.");

            int feet = 0;
            for (int i = first; i < _vertices.Count; i++)
            {
                bool torso = i - first < 16;
                bool footRing = torso && Mathf.Approximately(_vertices[i].y, foot.y);
                if (footRing)
                    feet++;
                else if (torso && !Mathf.Approximately(_vertices[i].y, foot.y + collar))
                    throw new InvalidOperationException($"Unexpected collar for seat {id}.");

                _wave.Add(new Vector3(1 + id / 24, footRing ? 0f : 1f, torso ? 1f / collar : 0f));
                Color color = _colors[i];
                color.a = 0f;
                _colors[i] = color;
            }
            if (feet != 8)
                throw new InvalidOperationException($"Invalid foot ring for seat {id}.");
        }

        // The tread closes the torso base. Both neck caps are buried.
        private void Band(Vector3 foot, float y0, float y1, float bottom, float top,
            float depth, int color, bool cap)
        {
            Vector3 lo = foot + Vector3.up * y0;
            Vector3 hi = foot + Vector3.up * y1;
            Vector3 mid = (lo + hi) * 0.5f;
            Vector3 a = _along * bottom;
            Vector3 b = _along * top;
            Vector3 d = _back * depth;
            Face(mid, color, lo - a - d, lo + a - d, hi + b - d, hi - b - d);
            Face(mid, color, lo - a + d, lo + a + d, hi + b + d, hi - b + d);
            Face(mid, color, lo - a - d, lo - a + d, hi - b + d, hi - b - d);
            Face(mid, color, lo + a - d, lo + a + d, hi + b + d, hi + b - d);
            if (cap)
                Face(mid, color, hi - b - d, hi + b - d, hi + b + d, hi - b + d);
        }
    }
}