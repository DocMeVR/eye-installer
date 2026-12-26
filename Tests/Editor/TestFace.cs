using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>Changes to the test avatar's face for single tests. Vertex 36 is the first of the left eye, 45 the first
    /// of the right one; both are 3 by 3 sheets.</summary>
    static class TestFace
    {
        public const int LeftEye = 36, RightEye = 45, EyeSize = 9;

        /// <summary>Adds a square sheet of n by n vertices facing forward and returns its first vertex.</summary>
        public static int AddPart(this TestAvatar a, Vector3 center, float half, int n, int bone)
        {
            var sheet = new List<Vector3>();
            var corners = new List<int>();
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    sheet.Add(center + new Vector3((x / (n - 1f) * 2f - 1f) * half, (y / (n - 1f) * 2f - 1f) * half, 0f));
            for (int y = 0; y < n - 1; y++)
                for (int x = 0; x < n - 1; x++)
                {
                    int p = y * n + x;
                    corners.AddRange(new[] { p, p + 1, p + n, p + 1, p + n + 1, p + n });
                }
            return a.AddPart(sheet, corners, bone);
        }

        /// <summary>Adds a mesh part in one piece and returns its first vertex.</summary>
        public static int AddPart(this TestAvatar a, List<Vector3> points, List<int> corners, int bone)
        {
            var mesh = a.source;
            var v = mesh.vertices.ToList();
            var uv = mesh.uv.ToList();
            var w = mesh.boneWeights.ToList();
            var t = mesh.triangles.ToList();
            var bind = mesh.bindposes;
            int first = v.Count;
            v.AddRange(points);
            uv.AddRange(points.Select(p => new Vector2(p.x, p.y)));
            w.AddRange(points.Select(p => new BoneWeight { boneIndex0 = bone, weight0 = 1f }));
            t.AddRange(corners.Select(i => first + i));
            mesh.Clear();
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0);
            mesh.boneWeights = w.ToArray(); mesh.bindposes = bind;
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            return first;
        }

        /// <summary>The world positions of the vertices as the avatar stands now.</summary>
        public static Vector3[] Posed(this TestAvatar a, IEnumerable<int> vertices, SkinnedMeshRenderer on = null)
        {
            var world = HideIslands.MeshBake.BakeWorldVertices(on != null ? on : a.body, out var baked);
            Object.DestroyImmediate(baked);
            return vertices.Select(i => world[i]).ToArray();
        }

        public static Vector3 Middle(this IEnumerable<Vector3> points) => points.Aggregate(Vector3.zero, (s, p) => s + p) / points.Count();

        public static float Weight(this TestAvatar a, string shape)
        {
            int i = a.body.sharedMesh.GetBlendShapeIndex(shape);
            return i < 0 ? -1f : a.body.GetBlendShapeWeight(i);
        }
    }
}
