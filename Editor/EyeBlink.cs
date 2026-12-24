using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>React when blinking: which blendshapes close the avatar's eyes, and what they do to the new eye's own
    /// vertices so that its shader can follow the eyelid.</summary>
    public sealed class EyeBlink
    {
        /// <summary>SubShader tag of the eye shaders that can use it.</summary>
        public const string ShaderTag = "DocMeBlink";

        const float LidShare = 0.2f;     // a vertex belongs to the lid from this share of the blink's largest move on
        const float CloseShare = 0.75f;  // a shape closes the eye from this share of the blink's move on
        const float SameWay = 0.6f;      // and only when it moves the lid the way the blink does (cosine)

        public static bool Supports(Material material) => material != null && material.GetTag(ShaderTag, false) != "";

        /// <summary>The mesh VRChat blinks with and its blink shape, from the avatar descriptor. The descriptor is read by
        /// name, so the installer compiles without the avatars SDK.</summary>
        public static bool TryFind(GameObject avatar, out SkinnedMeshRenderer face, out int shape)
        {
            face = null; shape = -1;
            if (avatar == null) return false;
            foreach (var c in avatar.GetComponents<MonoBehaviour>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                using (var so = new SerializedObject(c))
                {
                    var look = so.FindProperty("customEyeLookSettings");
                    var type = look?.FindPropertyRelative("eyelidType");
                    var shapes = look?.FindPropertyRelative("eyelidsBlendshapes");
                    var mesh = look?.FindPropertyRelative("eyelidsSkinnedMesh");
                    if (type == null || shapes == null || mesh == null || shapes.arraySize == 0) return false;
                    if (type.enumValueIndex < 0 || type.enumNames[type.enumValueIndex] != "Blendshapes") return false;
                    face = mesh.objectReferenceValue as SkinnedMeshRenderer;
                    shape = shapes.GetArrayElementAtIndex(0).intValue;
                }
                if (face != null && face.sharedMesh != null && face.transform.IsChildOf(avatar.transform)
                    && shape >= 0 && shape < face.sharedMesh.blendShapeCount) return true;
                face = null;
                return false;
            }
            return false;
        }

        sealed class Lid
        {
            public readonly List<int> verts = new List<int>();
            public readonly List<Vector3> moves = new List<Vector3>();   // what the blink does to them
            public double square;
            public readonly List<(int vertex, Vector3 tangent)> eye = new List<(int, Vector3)>();
            public float rest;                                           // how far the shapes already on shut it
        }

        readonly List<EyeData> eyes;
        readonly Lid[] lids;
        float[][][] closed;   // [shape][frame][eye], 0 to 1; null for a shape that closes neither eye

        EyeBlink(List<EyeData> eyes)
        {
            this.eyes = eyes;
            lids = new Lid[eyes.Count];
            for (int e = 0; e < lids.Length; e++) lids[e] = new Lid();
        }

        /// <summary>Null when the blink shape moves nothing near the eyes. Shapes are told apart by what they do to the
        /// lids and never by name, so winks, closed smiles and face tracking shapes count as well.</summary>
        public static EyeBlink Read(SkinnedMeshRenderer face, int blinkShape, List<EyeData> allEyes)
        {
            var eyes = allEyes.FindAll(d => d.bone != null);
            if (eyes.Count == 0) return null;
            var blink = new EyeBlink(eyes);
            var mesh = face.sharedMesh;
            var moves = new Vector3[mesh.vertexCount];
            mesh.GetBlendShapeFrameVertices(blinkShape, mesh.GetBlendShapeFrameCount(blinkShape) - 1, moves, null, null);
            var world = DocMe.HideIslands.MeshBake.BakeWorldVertices(face, out var baked);
            Object.DestroyImmediate(baked);
            if (!blink.FindLids(moves, world)) return null;

            blink.closed = new float[mesh.blendShapeCount][][];
            for (int s = 0; s < blink.closed.Length; s++) blink.closed[s] = blink.Measure(mesh, s, moves);
            for (int s = 0; s < blink.closed.Length; s++)
                for (int e = 0; e < eyes.Count; e++)
                    blink.lids[e].rest += blink.At(mesh, s, e, face.GetBlendShapeWeight(s));
            return blink;
        }

        bool FindLids(Vector3[] moves, Vector3[] world)
        {
            var side = new int[moves.Length];
            var most = new float[eyes.Count];
            for (int i = 0; i < moves.Length; i++)
            {
                if (moves[i] == Vector3.zero) continue;
                float nearest = float.MaxValue;
                for (int e = 0; e < eyes.Count; e++)
                {
                    float far = (world[i] - eyes[e].centerWorld).sqrMagnitude;
                    if (far < nearest) { nearest = far; side[i] = e; }
                }
                most[side[i]] = Mathf.Max(most[side[i]], moves[i].magnitude);
            }

            float largest = Mathf.Max(most);
            if (largest <= 0f) return false;
            for (int i = 0; i < moves.Length; i++)
            {
                float reach = most[side[i]];
                if (reach < largest * 0.05f || moves[i].magnitude < reach * LidShare) continue;
                var lid = lids[side[i]];
                lid.verts.Add(i); lid.moves.Add(moves[i]);
                lid.square += Dot(moves[i], moves[i]);
            }
            return true;
        }

        float[][] Measure(Mesh mesh, int shape, Vector3[] moves)
        {
            int frames = mesh.GetBlendShapeFrameCount(shape);
            var result = new float[frames][];
            bool any = false;
            for (int f = frames - 1; f >= 0; f--)   // the last frame decides whether the shape counts
            {
                if (f < frames - 1 && !any) return null;
                mesh.GetBlendShapeFrameVertices(shape, f, moves, null, null);
                result[f] = new float[lids.Length];
                for (int e = 0; e < lids.Length; e++)
                {
                    if (f < frames - 1 && result[frames - 1][e] == 0f) continue;
                    float share = Share(lids[e], moves);
                    if (f == frames - 1 && share < CloseShare) continue;
                    result[f][e] = Mathf.Min(share, 1f);
                    any |= share > 0f;
                }
            }
            return any ? result : null;
        }

        // The part of the blink's move this shape makes on the lid, 0 when it goes another way.
        static float Share(Lid lid, Vector3[] moves)
        {
            double along = 0, own = 0;
            for (int k = 0; k < lid.verts.Count; k++)
            {
                Vector3 m = moves[lid.verts[k]];
                along += Dot(m, lid.moves[k]);
                own += Dot(m, m);
            }
            if (along <= 0 || along < SameWay * System.Math.Sqrt(own * lid.square)) return 0f;
            return (float)(along / lid.square);
        }

        static double Dot(Vector3 a, Vector3 b) => (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;

        float At(Mesh mesh, int shape, int eye, float weight)
        {
            var frames = closed[shape];
            if (frames == null || weight <= 0f) return 0f;
            float before = 0f, from = 0f;
            for (int f = 0; f < frames.Length; f++)
            {
                float at = mesh.GetBlendShapeFrameWeight(shape, f);
                if (weight <= at) return Mathf.Lerp(from, frames[f][eye], Mathf.InverseLerp(before, at, weight));
                before = at; from = frames[f][eye];
            }
            return from;
        }

        /// <summary>Names a vertex of a new eye. <paramref name="tangent"/> is its tangent on the finished mesh.</summary>
        public void AddVertex(EyeData eye, int vertex, Vector3 tangent)
        {
            int e = eyes.IndexOf(eye);
            if (e >= 0) lids[e].eye.Add((vertex, tangent));
        }

        /// <summary>Takes the shapes that are on at rest out of the new eyes' normals: a face that rests with half shut
        /// eyes counts as open.</summary>
        public void Rest(Vector3[] normals)
        {
            foreach (var lid in lids)
                foreach (var (vertex, tangent) in lid.eye) normals[vertex] -= tangent * lid.rest;
        }

        /// <summary>Sets what one shape frame does to the new eyes' normals. A shape that closes no eye leaves them flat.</summary>
        public void Edit(int shape, int frame, Vector3[] normals, Vector3[] tangents)
        {
            for (int e = 0; e < lids.Length; e++)
            {
                float amount = closed[shape] != null ? closed[shape][frame][e] : 0f;
                foreach (var (vertex, tangent) in lids[e].eye)
                {
                    normals[vertex] = tangent * amount;
                    tangents[vertex] = Vector3.zero;
                }
            }
        }

        /// <summary>Marks the new eyes for the shader: UV3 holds the gaze bias in xy and 1 in z on their vertices. The
        /// rest of the channel stays as it is.</summary>
        public void Mark(Mesh mesh, IReadOnlyList<Vector2> gaze)
        {
            const UnityEngine.Rendering.VertexAttribute channel = UnityEngine.Rendering.VertexAttribute.TexCoord3;
            int size = mesh.HasVertexAttribute(channel) ? mesh.GetVertexAttributeDimension(channel) : 0;
            var uv = new List<Vector4>();
            mesh.GetUVs(3, uv);
            while (uv.Count < mesh.vertexCount) uv.Add(Vector4.zero);
            foreach (var lid in lids)
                foreach (var (vertex, _) in lid.eye) uv[vertex] = new Vector4(gaze[vertex].x, gaze[vertex].y, 1f, 0f);
            EyeMeshReshader.SetUVs(mesh, 3, uv, Mathf.Max(size, 3));
        }
    }
}
