using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace DocMe.EyeInstaller
{
    /// <summary>Placed eyes as the last submesh of the avatar's face mesh, each one skinned to its own eye bone, so it
    /// moves like an eye object under that bone and still belongs to the mesh whose blendshapes blink or move its eyeball.</summary>
    static class EyeFaceMesh
    {
        public class Placed
        {
            public EyeData eye;
            public Mesh mesh;            // UV3 holds its gaze bias and side
            public Matrix4x4 toWorld;
            public EyeRide ride;         // null for an eye no blendshape moves
        }

        /// <summary>A copy of the face's mesh with the eyes added, or null when the face has no bones to hang them on.
        /// <paramref name="bones"/> holds the face's bones and any eye bone it lacked. The eyes' submesh is the last.</summary>
        /// <param name="blink">null for eyes that do not react to it</param>
        public static Mesh Add(SkinnedMeshRenderer face, List<Placed> eyes, EyeBlink blink, bool sides, out Transform[] bones)
        {
            var src = face.sharedMesh;
            int n = src.vertexCount;
            var binds = src.bindposes.ToList();
            var rig = face.bones.ToList();
            bones = null;
            if (binds.Count == 0 || rig.Count < binds.Count) return null;
            rig.RemoveRange(binds.Count, rig.Count - binds.Count);

            var work = Object.Instantiate(src);
            work.name = src.name.EndsWith(EyeInstallerCore.MeshSuffix) ? src.name : src.name + EyeInstallerCore.MeshSuffix;
            if (!work.HasVertexAttribute(VertexAttribute.Normal)) work.RecalculateNormals();
            if (!work.HasVertexAttribute(VertexAttribute.Tangent)) work.RecalculateTangents();

            var verts = work.vertices.ToList();
            var normals = work.normals.ToList();
            var tangents = work.tangents.ToList();
            while (tangents.Count < n) tangents.Add(new Vector4(1f, 0f, 0f, 1f));
            var gaze = Enumerable.Repeat(Vector4.zero, n).ToList();
            var uv = new List<Vector4>();
            var tris = new List<int>();
            var added = new List<BoneWeight1[]>();
            var riding = new List<(EyeRide ride, int start, Vector3[] at, Matrix4x4 back)>();

            foreach (var p in eyes)
            {
                int b = rig.IndexOf(p.eye.bone);
                if (b < 0)
                {
                    b = rig.Count;
                    rig.Add(p.eye.bone);
                    binds.Add(p.eye.bone.worldToLocalMatrix * face.transform.localToWorldMatrix);
                }
                var back = (p.eye.bone.localToWorldMatrix * binds[b]).inverse;   // undoes the skinning of that bone
                var turn = p.toWorld.inverse.transpose;

                int start = verts.Count, count = p.mesh.vertexCount;
                var whole = new[] { new BoneWeight1 { boneIndex = b, weight = 1f } };
                Vector3[] v = p.mesh.vertices, nrm = p.mesh.normals;
                Vector4[] tan = p.mesh.tangents;
                Vector2[] uv0 = p.mesh.uv;
                var bias = new List<Vector4>();
                p.mesh.GetUVs(3, bias);
                EyeInstallerCore.MeshFrame(p.mesh, out Vector3 front, out _);
                var at = System.Array.ConvertAll(v, p.toWorld.MultiplyPoint3x4);
                if (p.ride != null) riding.Add((p.ride, start, at, back));
                for (int i = 0; i < count; i++)
                {
                    Vector3 normal = Unit(back.MultiplyVector(turn.MultiplyVector(nrm.Length == count ? nrm[i] : front)));
                    Vector4 t = tan.Length == count ? tan[i] : new Vector4(1f, 0f, 0f, -1f);
                    Vector3 tangent = Unit(back.MultiplyVector(p.toWorld.MultiplyVector(t)));
                    verts.Add(back.MultiplyPoint3x4(p.ride != null ? at[i] - p.ride.EyeNow(at[i]) : at[i]));
                    normals.Add(normal);
                    tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, t.w));
                    uv.Add(uv0.Length == count ? uv0[i] : Vector2.zero);
                    Vector4 g = bias.Count == count ? bias[i] : Vector4.zero;
                    gaze.Add(new Vector4(g.x, g.y, 0f, sides ? g.w : 0f));
                    added.Add(whole);
                    blink?.AddVertex(p.eye, start + i, tangent);
                }
                foreach (int i in p.mesh.GetTriangles(0)) tris.Add(start + i);   // an eye object draws its first submesh only
            }

            var rested = normals.ToArray();
            blink?.Rest(rested);

            work.ClearBlendShapes();
            work.bindposes = binds.ToArray();
            if (verts.Count > 65535) work.indexFormat = IndexFormat.UInt32;
            work.SetVertices(verts);
            work.SetNormals(rested);
            work.SetTangents(tangents);
            CopyChannels(src, work, uv);
            CopyWeights(src, work, added);
            CopySubmeshes(src, work, face.sharedMaterials.Length, tris);
            if (blink != null) blink.Mark(work, gaze);
            else EyeBlink.Mark(work, Enumerable.Range(n, verts.Count - n), gaze, 0f);
            work.bounds = src.bounds;
            EyeMeshReshader.CopyShapes(src, work, (s, f, dv, dn, dt) =>
            {
                blink?.Edit(s, f, dn, dt);
                foreach (var (ride, start, at, back) in riding)
                    for (int i = 0; i < at.Length; i++) dv[start + i] = back.MultiplyVector(ride.Eye(s, f, at[i]));
            });

            bones = rig.ToArray();
            return work;
        }

        // By hand: Vector3.normalized gives zero for the short vectors of a small avatar.
        internal static Vector3 Unit(Vector3 v) => v / Mathf.Max(v.magnitude, 1e-30f);

        /// <param name="follows">the vertex each added one takes its colour and other UVs from, -1 for none</param>
        internal static void CopyChannels(Mesh src, Mesh work, List<Vector4> eyeUv, List<int> follows = null)
        {
            int n = src.vertexCount;
            for (int channel = 0; channel < 8; channel++)
            {
                var attribute = VertexAttribute.TexCoord0 + channel;
                bool has = src.HasVertexAttribute(attribute);
                if (!has && channel != 0) continue;
                var uv = new List<Vector4>();
                src.GetUVs(channel, uv);
                while (uv.Count < n) uv.Add(Vector4.zero);
                for (int i = 0; i < eyeUv.Count; i++) uv.Add(channel == 0 ? eyeUv[i] : follows != null && follows[i] >= 0 ? uv[follows[i]] : Vector4.zero);
                EyeMeshReshader.SetUVs(work, channel, uv, has ? src.GetVertexAttributeDimension(attribute) : 2);
            }

            if (!src.HasVertexAttribute(VertexAttribute.Color)) return;
            var colors = src.colors32.ToList();
            for (int i = 0; i < eyeUv.Count; i++) colors.Add(follows != null && follows[i] >= 0 ? colors[follows[i]] : new Color32(255, 255, 255, 255));
            work.SetColors(colors);
        }

        internal static void CopyWeights(Mesh src, Mesh work, List<BoneWeight1[]> added)
        {
            var perVertex = src.GetBonesPerVertex();
            var weights = src.GetAllBoneWeights();
            using (var counts = new NativeArray<byte>(perVertex.Length + added.Count, Allocator.Temp))
            using (var all = new NativeArray<BoneWeight1>(weights.Length + added.Sum(own => own.Length), Allocator.Temp))
            {
                NativeArray<byte>.Copy(perVertex, counts, perVertex.Length);
                NativeArray<BoneWeight1>.Copy(weights, all, weights.Length);
                var c = counts; var w = all;
                int at = weights.Length;
                for (int i = 0; i < added.Count; i++)
                {
                    c[perVertex.Length + i] = (byte)added[i].Length;
                    foreach (var own in added[i]) w[at++] = own;
                }
                work.SetBoneWeights(counts, all);
            }
        }

        // The eyes need a submesh and a material slot at the same place. A slot past the last submesh draws that submesh
        // once more, so it gets a copy of it; a submesh without a slot was never drawn, so it stays empty.
        internal static void CopySubmeshes(Mesh src, Mesh work, int slots, List<int> eyeTris)
        {
            int subs = src.subMeshCount, eye = Mathf.Max(subs, slots);
            work.subMeshCount = eye + 1;
            for (int s = 0; s < eye; s++)
            {
                int from = Mathf.Min(s, subs - 1);
                var indices = s < slots ? src.GetIndices(from) : new int[0];
                work.SetIndices(indices, src.GetTopology(from), s, false);
            }
            work.SetTriangles(eyeTris, eye, false);
        }
    }
}
