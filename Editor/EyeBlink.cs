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

        /// <summary>The mesh VRChat blinks with and the shapes that shut its eyes, from the avatar descriptor: the one blink
        /// shape, or with Eyelids set to Face Tracking the shape of each eye. The descriptor is read by name, so the
        /// installer compiles without the avatars SDK.</summary>
        public static bool TryFind(GameObject avatar, out SkinnedMeshRenderer face, out int[] blink)
        {
            face = null; blink = null;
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
                    string mode = type.enumValueIndex >= 0 ? type.enumNames[type.enumValueIndex] : "";
                    if (mode == "FaceTracking") return TryFindTracked(so, c.GetType(), avatar, out face, out blink);
                    if (mode != "Blendshapes") return false;
                    face = mesh.objectReferenceValue as SkinnedMeshRenderer;
                    blink = new[] { shapes.GetArrayElementAtIndex(0).intValue };
                }
                if (Usable(face, avatar) && blink[0] >= 0 && blink[0] < face.sharedMesh.blendShapeCount) return true;
                face = null; blink = null;
                return false;
            }
            return false;
        }

        /// <summary>The mesh of the head: the one the avatar speaks with, else the one it blinks with. Null without either.</summary>
        internal static SkinnedMeshRenderer Head(GameObject avatar)
        {
            foreach (var c in avatar.GetComponents<MonoBehaviour>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                using (var so = new SerializedObject(c))
                    foreach (var name in new[] { "VisemeSkinnedMesh", "customEyeLookSettings.eyelidsSkinnedMesh" })
                        if (so.FindProperty(name)?.objectReferenceValue is SkinnedMeshRenderer mesh && Usable(mesh, avatar)) return mesh;
                break;
            }
            return null;
        }

        static bool Usable(SkinnedMeshRenderer face, GameObject avatar)
            => face != null && face.sharedMesh != null && face.transform.IsChildOf(avatar.transform);

        // VRChat's own face tracking shuts an eye with the shape a set maps to its EyeClosed key, or with formulas that
        // read the key. Squint, wide and look formulas read it too; of those shapes the lid's moves the farthest.
        static bool TryFindTracked(SerializedObject descriptor, System.Type type, GameObject avatar, out SkinnedMeshRenderer face, out int[] blink)
        {
            face = null; blink = null;
            var keys = type.GetNestedType("FaceTrackingKey");
            var on = descriptor.FindProperty("enableFaceTracking");
            var meshes = descriptor.FindProperty("faceTrackingMeshes");
            if (keys == null || meshes == null || on == null || !on.boolValue) return false;

            var found = new List<int>();
            foreach (var key in new[] { "EyeClosedLeft", "EyeClosedRight" })
            {
                if (!System.Enum.IsDefined(keys, key)) return false;
                var names = MappedShapes(descriptor, System.Convert.ToInt32(System.Enum.Parse(keys, key)));
                if (names.Count == 0) names = FormulaShapes(descriptor, key);
                for (int m = 0; m < meshes.arraySize; m++)
                {
                    var r = meshes.GetArrayElementAtIndex(m).objectReferenceValue as SkinnedMeshRenderer;
                    if (!Usable(r, avatar) || (face != null && r != face)) continue;
                    int shape = Farthest(r.sharedMesh, names);
                    if (shape < 0) continue;
                    face = r;
                    if (!found.Contains(shape)) found.Add(shape);
                    break;
                }
            }
            blink = found.ToArray();
            return face != null;
        }

        static List<string> MappedShapes(SerializedObject descriptor, int key)
        {
            var result = new List<string>();
            var sets = descriptor.FindProperty("faceTrackingBlendshapesSetList");
            for (int s = 0; sets != null && s < sets.arraySize; s++)
            {
                var names = sets.GetArrayElementAtIndex(s).FindPropertyRelative("faceTrackingBlendshapeNames");
                if (names == null || key < 0 || key >= names.arraySize) continue;
                string name = names.GetArrayElementAtIndex(key).stringValue;
                if (!string.IsNullOrEmpty(name)) result.Add(name);
            }
            return result;
        }

        static List<string> FormulaShapes(SerializedObject descriptor, string key)
        {
            var result = new List<string>();
            var formulas = descriptor.FindProperty("faceTrackingParameterBehaviors");
            for (int b = 0; formulas != null && b < formulas.arraySize; b++)
            {
                var formula = formulas.GetArrayElementAtIndex(b);
                var target = formula.FindPropertyRelative("targetMode");
                var inputs = formula.FindPropertyRelative("inputTrackingKeyNames");
                if (target == null || target.enumValueIndex < 0 || target.enumNames[target.enumValueIndex] != "ApplyToBlendshape") continue;
                bool reads = (formula.FindPropertyRelative("customExpression")?.stringValue ?? "").Contains(key);
                for (int i = 0; inputs != null && i < inputs.arraySize; i++) reads |= inputs.GetArrayElementAtIndex(i).stringValue == key;
                if (reads) result.Add(formula.FindPropertyRelative("targetBlendshapeName")?.stringValue ?? "");
            }
            return result;
        }

        static int Farthest(Mesh mesh, List<string> names)
        {
            int best = -1;
            float most = 0f;
            var moves = new Vector3[mesh.vertexCount];
            foreach (var name in names)
            {
                int shape = mesh.GetBlendShapeIndex(name);
                if (shape < 0) continue;
                mesh.GetBlendShapeFrameVertices(shape, mesh.GetBlendShapeFrameCount(shape) - 1, moves, null, null);
                float far = 0f;
                foreach (var move in moves) far = Mathf.Max(far, move.sqrMagnitude);
                if (far > most) { most = far; best = shape; }
            }
            return best;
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

        /// <summary>Null when the blink moves nothing near the eyes. Shapes are told apart by what they do to the lids and
        /// never by name, so winks, closed smiles and face tracking shapes count as well. <paramref name="blinkOnly"/>
        /// leaves the other shapes out, which is all the preview needs.</summary>
        public static EyeBlink Read(SkinnedMeshRenderer face, int[] blinkShapes, List<EyeData> allEyes, bool blinkOnly = false)
        {
            var eyes = allEyes.FindAll(d => d.bone != null);
            if (eyes.Count == 0) return null;
            var blink = new EyeBlink(eyes);
            var mesh = face.sharedMesh;
            var moves = new Vector3[mesh.vertexCount];
            var shut = new Vector3[mesh.vertexCount];
            foreach (int s in blinkShapes)
            {
                mesh.GetBlendShapeFrameVertices(s, mesh.GetBlendShapeFrameCount(s) - 1, moves, null, null);
                for (int i = 0; i < shut.Length; i++) shut[i] += moves[i];
            }
            var world = DocMe.HideIslands.MeshBake.BakeWorldVertices(face, out var baked);
            Object.DestroyImmediate(baked);
            if (!blink.FindLids(shut, world)) return null;

            blink.closed = new float[mesh.blendShapeCount][][];
            for (int s = 0; s < blink.closed.Length; s++)
                if (!blinkOnly || System.Array.IndexOf(blinkShapes, s) >= 0) blink.closed[s] = blink.Measure(mesh, s, moves);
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

        /// <summary>How much further one shape shuts an eye at full weight than it does now.</summary>
        public float ToShut(EyeData eye, SkinnedMeshRenderer face, int shape)
        {
            int e = eyes.IndexOf(eye);
            return e < 0 ? 0f : At(face.sharedMesh, shape, e, 100f) - At(face.sharedMesh, shape, e, face.GetBlendShapeWeight(shape));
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

        /// <summary>Marks the new eyes for the shader: UV3 holds the gaze bias in xy, 1 in z and the side in w on their
        /// vertices. The rest of the channel stays as it is. Without a side the mesh keeps three values a vertex.</summary>
        public void Mark(Mesh mesh, IReadOnlyList<Vector4> gaze)
        {
            var verts = new List<int>();
            foreach (var lid in lids)
                foreach (var (vertex, _) in lid.eye) verts.Add(vertex);
            Mark(mesh, verts, gaze);
        }

        /// <param name="mark">0 for eyes that do not react to the blink</param>
        internal static void Mark(Mesh mesh, IEnumerable<int> verts, IReadOnlyList<Vector4> gaze, float mark = 1f)
        {
            const UnityEngine.Rendering.VertexAttribute channel = UnityEngine.Rendering.VertexAttribute.TexCoord3;
            int size = mesh.HasVertexAttribute(channel) ? mesh.GetVertexAttributeDimension(channel) : 0;
            var uv = new List<Vector4>();
            mesh.GetUVs(3, uv);
            while (uv.Count < mesh.vertexCount) uv.Add(Vector4.zero);
            int needed = 3;
            foreach (int i in verts)
            {
                uv[i] = new Vector4(gaze[i].x, gaze[i].y, mark, gaze[i].w);
                if (gaze[i].w != 0f) needed = 4;
            }
            EyeMeshReshader.SetUVs(mesh, 3, uv, Mathf.Max(size, needed));
        }
    }
}
