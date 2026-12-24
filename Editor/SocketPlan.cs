using System;
using System.Collections.Generic;
using System.Linq;
using DocMe.HideIslands;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DocMe.EyeInstaller
{
    /// <summary>The socket one eye gets in place of its eyeball: found on the avatar, then added to its skin.</summary>
    internal sealed class SocketPlan
    {
        public SkinnedMeshRenderer skin;
        public Material white;             // the eyeball's own
        public Vector2 whiteUv;
        public Vector3[] points, away;     // in the world; away is measured from what the point follows
        public Vector3 front;
        public int[] follows;              // vertices of the skin, -1 follows the whole rim
        public int[] rim, triangles;
        public Vector3[] edge;             // the edge of the lids in the world, in order
        public int ring, rings;            // which ring of the skin the edge is, and how many there are

        /// <summary>Copies of the eyes with a flat iris in a socket, or null when an eye has no ball or no open skin
        /// behind its lids.</summary>
        /// <param name="ring">1 for the skin's open edge, 2 for the next ring and so on; 0 finds the edge of the lids</param>
        /// <param name="size">how much bigger than the painted iris the new eye is to be</param>
        public static List<EyeData> Find(GameObject avatar, List<EyeData> eyes, List<IrisMatch.BakedPieces> meshes, float apart, int ring, float size)
        {
            var balls = eyes.Select(d => Ball.Find(d, meshes, apart)).ToList();
            if (balls.Any(b => b == null)) return null;
            var look = LookOf(avatar);

            var result = new List<EyeData>();
            for (int e = 0; e < eyes.Count; e++)
            {
                var d = eyes[e];
                var ball = balls[e];
                // The axes run away from the nose on both sides, so one eye's iris can stand in for the other's.
                var iris = ball.painted ?? balls[eyes.Count - 1 - e].painted;
                var fit = iris != null
                    ? new IrisFit { piece = ball.piece, centre = iris.centre, normal = iris.normal, halfHeight = iris.halfHeight, width = iris.width, taper = iris.taper, off = iris.off }
                    : new IrisFit { piece = ball.piece, centre = Vector3.forward, normal = Vector3.forward, halfHeight = ball.radius * 0.45f, width = 1f };
                EyeSocket.Flatten(fit, ball.radius, size);

                SocketSkin skin = null;
                SocketLids lids = null;
                IrisMatch.BakedPieces of = null;
                int[] vertices = null;
                foreach (var mesh in meshes)
                {
                    if (mesh.Renderer.sharedMesh.bindposes.Length == 0) continue;
                    var near = mesh.Skin(d, ball.radius * 2f, ball.Turns(mesh), out var own);
                    var found = near != null ? EyeSocket.Lids(near, ball.radius) : null;
                    if (found == null || (lids != null && found.size <= lids.size)) continue;
                    skin = near; lids = found; of = mesh; vertices = own;
                }
                if (lids == null) return null;

                int edge = ring > 0 ? Mathf.Min(ring - 1, lids.opening.Length - 1) : lids.edge;
                bool mirrored = Vector3.Dot(Vector3.Cross(d.outwardWorld, d.upWorld), d.forwardWorld) < 0f;
                var shape = EyeSocket.Build(skin, lids, edge, ball.radius, fit, size, look, mirrored);

                Vector3 World(Vector3 p) => d.bone.position + d.outwardWorld * p.x + d.upWorld * p.y + d.forwardWorld * p.z;
                Vector3 middle = Vector3.zero;
                foreach (int i in lids.rim) middle += skin.points[i] / lids.rim.Length;
                var plan = new SocketPlan
                {
                    skin = of.Renderer, white = ball.piece.material, whiteUv = ball.white, front = d.forwardWorld,
                    points = shape.points.Select(World).ToArray(), triangles = shape.triangles,
                    follows = shape.follows.Select(i => i < 0 ? -1 : vertices[i]).ToArray(),
                    rim = lids.rim.Select(i => vertices[i]).ToArray(),
                    edge = EyeSocket.InOrder(lids, edge, skin.points).Select(World).ToArray(),
                    ring = edge + 1, rings = lids.opening.Length,
                };
                plan.away = shape.points.Select((p, i) => World(p) - World(shape.follows[i] < 0 ? middle : skin.points[shape.follows[i]])).ToArray();

                var eye = IrisMatch.On(d, d.bone.position, fit);
                eye.iris.socket = plan;
                eye.iris.parts.Add((ball.mesh.Renderer, ball.piece.vertices.ToList()));
                foreach (var part in ball.others)
                    if (EyeSocket.ComesOut(part.points, shape, look)) eye.iris.parts.Add((part.renderer, part.vertices.ToList()));
                result.Add(eye);
            }
            return result.Count == 2 && !IrisMatch.MakePair(avatar, result[0], result[1]) ? null : result;
        }

        /// <summary>The eyeball of one eye, with the bone as the origin of its points.</summary>
        sealed class Ball
        {
            public IrisMatch.BakedPieces mesh;
            public IrisPiece piece;
            public List<IrisPiece> others;    // what else belongs to the eye
            public IrisFit painted;
            public Vector2 white;
            public float radius;
            Transform bone;                   // null when the ball does not hang on the eye bone

            public static Ball Find(EyeData d, List<IrisMatch.BakedPieces> meshes, float apart)
            {
                Ball best = null;
                foreach (var mesh in meshes)
                {
                    var near = mesh.Near(d, d.bone.position, apart).ToList();
                    foreach (var whole in near.Where(p => EyeIris.IsBall(p, apart)).OrderByDescending(p => p.points.Length))
                    {
                        var ball = new Ball { mesh = mesh, bone = d.bone };
                        // Lashes that touch the ball count as one piece with it, but they hang on the head.
                        var turns = ball.Turns(mesh);
                        ball.piece = mesh.Only(whole, turns);
                        if (ball.piece == null || !EyeIris.IsBall(ball.piece, apart)) { ball.piece = whole; ball.bone = null; }
                        ball.radius = EyeSocket.Radius(ball.piece.points);
                        ball.piece.material = mesh.Paint(ball.piece.vertices, out var uv);
                        ball.painted = EyeSocket.Painted(ball.piece, uv, Picture(ball.piece.material), ball.radius, apart, out ball.white);
                        ball.others = new List<IrisPiece>();
                        foreach (var m in meshes)
                        {
                            var with = ball.bone != null ? ball.Turns(m) : _ => false;
                            ball.others.AddRange(m.Near(d, d.bone.position, apart).Where(p => (p.renderer != whole.renderer || p.vertices[0] != whole.vertices[0])
                                && (p.vertices.All(with) || EyeSocket.IsHighlight(p.points, ball.radius, ball.painted))));
                        }
                        if (ball.painted != null) return ball;
                        best = best ?? ball;
                    }
                }
                return best;
            }

            /// <summary>Tells the vertices that turn with the eye.</summary>
            public Func<int, bool> Turns(IrisMatch.BakedPieces of)
            {
                if (bone == null) { var own = new HashSet<int>(of == mesh ? piece.vertices : new int[0]); return own.Contains; }
                var rig = of.Renderer.bones;
                var strongest = of.Strongest;
                return i => strongest[i] >= 0 && strongest[i] < rig.Length && rig[strongest[i]] != null && rig[strongest[i]].IsChildOf(bone);
            }
        }

        /// <summary>The material's picture as a function of the UV, or null without one.</summary>
        static Func<Vector2, Color> Picture(Material material)
        {
            if (material == null || !material.HasProperty("_MainTex") || !(material.GetTexture("_MainTex") is Texture2D texture)) return null;
            int w = Mathf.Min(texture.width, 1024), h = Mathf.Min(texture.height, 1024);
            Color32[] pixels;
            if (texture.isReadable && texture.width == w && texture.height == h) pixels = texture.GetPixels32();
            else
            {
                var target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var before = RenderTexture.active;
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(target);
                pixels = copy.GetPixels32();
                Object.DestroyImmediate(copy);
            }
            Vector2 scale = material.GetTextureScale("_MainTex"), offset = material.GetTextureOffset("_MainTex");
            return uv =>
            {
                float u = uv.x * scale.x + offset.x, v = uv.y * scale.y + offset.y;
                return pixels[Mathf.Min((int)((v - Mathf.Floor(v)) * h), h - 1) * w + Mathf.Min((int)((u - Mathf.Floor(u)) * w), w - 1)];
            };
        }

        /// <summary>How far the avatar descriptor lets the eyes turn, and at least as far as usual.</summary>
        static EyeLook LookOf(GameObject avatar)
        {
            var look = EyeLook.Usual;
            foreach (var c in avatar.GetComponents<MonoBehaviour>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                using (var so = new SerializedObject(c))
                {
                    if (so.FindProperty("enableEyeLook")?.boolValue != true) break;
                    float Turn(string to, string eye)
                    {
                        var at = so.FindProperty("customEyeLookSettings." + to + "." + eye);
                        var rest = so.FindProperty("customEyeLookSettings.eyesLookingStraight." + eye);
                        return at == null || rest == null ? 0f : Mathf.Min(Quaternion.Angle(rest.quaternionValue, at.quaternionValue), 30f);
                    }
                    look.outward = Mathf.Max(look.outward, Turn("eyesLookingLeft", "left"), Turn("eyesLookingRight", "right"));
                    look.inward = Mathf.Max(look.inward, Turn("eyesLookingRight", "left"), Turn("eyesLookingLeft", "right"));
                    look.up = Mathf.Max(look.up, Turn("eyesLookingUp", "left"), Turn("eyesLookingUp", "right"));
                    look.down = Mathf.Max(look.down, Turn("eyesLookingDown", "left"), Turn("eyesLookingDown", "right"));
                }
                break;
            }
            return look;
        }

        /// <summary>The socket as an object of its own, for the preview.</summary>
        public GameObject Show(string label, out Mesh mesh)
        {
            var parent = HeadOf(skin.sharedMesh, skin.bones);
            var go = new GameObject("DocMe_Socket_" + label);
            go.transform.SetParent(parent != null ? parent : skin.transform, false);
            mesh = new Mesh { name = go.name };
            mesh.SetVertices(points.Select(go.transform.InverseTransformPoint).ToList());
            mesh.SetNormals(points.Select(_ => go.transform.InverseTransformDirection(front)).ToList());
            mesh.SetTangents(points.Select(_ => new Vector4(1f, 0f, 0f, -1f)).ToList());
            mesh.SetUVs(0, points.Select(_ => whiteUv).ToList());
            mesh.SetTriangles(triangles, 0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = white;
            r.shadowCastingMode = skin.shadowCastingMode;
            r.receiveShadows = skin.receiveShadows;
            r.lightProbeUsage = skin.lightProbeUsage;
            r.probeAnchor = skin.probeAnchor;
            return go;
        }

        Transform HeadOf(Mesh mesh, Transform[] rig)
        {
            int bone = RimBone(mesh);
            return bone >= 0 && bone < rig.Length ? rig[bone] : null;
        }

        int RimBone(Mesh mesh)
        {
            var strongest = Strongest(mesh);
            return rim.Select(i => strongest[i]).GroupBy(b => b).OrderByDescending(g => g.Count()).First().Key;
        }

        /// <summary>Per vertex the bone it follows most, -1 without any.</summary>
        public static int[] Strongest(Mesh mesh)
        {
            var result = new int[mesh.vertexCount];
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();   // the strongest comes first
            for (int i = 0, at = 0; i < result.Length; i++)
            {
                result[i] = i < counts.Length && counts[i] > 0 ? weights[at].boneIndex : -1;
                if (i < counts.Length) at += counts[i];
            }
            return result;
        }

        /// <summary>A copy of the skin's mesh with the sockets added. <paramref name="materials"/> is null when the skin already
        /// draws with the eyeball's material, else the skin's materials with that one as a new last slot.</summary>
        public static Mesh Add(SkinnedMeshRenderer smr, Mesh src, List<SocketPlan> sockets, out Material[] materials)
        {
            int n = src.vertexCount;
            var binds = src.bindposes;
            var rig = smr.bones;
            var counts = src.GetBonesPerVertex().ToArray();
            var all = src.GetAllBoneWeights().ToArray();
            var first = new int[n + 1];
            for (int i = 0; i < n; i++) first[i + 1] = first[i] + counts[i];

            var skinning = rig.Select((b, i) => b != null && i < binds.Length ? b.localToWorldMatrix * binds[i] : Matrix4x4.identity).ToArray();
            Matrix4x4 Back(BoneWeight1[] weights)
            {
                var m = Matrix4x4.zero;
                foreach (var w in weights) for (int k = 0; k < 16; k++) m[k] += skinning[w.boneIndex][k] * w.weight;
                return m.inverse;
            }

            var work = Object.Instantiate(src);
            work.name = src.name;
            if (!work.HasVertexAttribute(VertexAttribute.Normal)) work.RecalculateNormals();
            if (!work.HasVertexAttribute(VertexAttribute.Tangent)) work.RecalculateTangents();
            var place = src.vertices;
            var verts = place.ToList();
            var normals = work.normals.ToList();
            var tangents = work.tangents.ToList();
            while (tangents.Count < n) tangents.Add(new Vector4(1f, 0f, 0f, 1f));
            var uv = new List<Vector4>();
            var added = new List<BoneWeight1[]>();
            var tris = new List<int>();
            var starts = new List<int>();

            foreach (var s in sockets)
            {
                int start = verts.Count;
                starts.Add(start);
                var whole = new[] { new BoneWeight1 { boneIndex = s.RimBone(src), weight = 1f } };
                Vector3 middle = Vector3.zero;
                foreach (int i in s.rim) middle += place[i] / s.rim.Length;
                for (int i = 0; i < s.points.Length; i++)
                {
                    int of = s.follows[i];
                    var weights = of < 0 ? whole : all.Skip(first[of]).Take(counts[of]).ToArray();
                    var back = Back(weights);
                    verts.Add((of < 0 ? middle : place[of]) + back.MultiplyVector(s.away[i]));
                    normals.Add(EyeFaceMesh.Unit(back.MultiplyVector(s.front)));
                    Vector3 side = EyeFaceMesh.Unit(back.MultiplyVector(Vector3.Cross(Vector3.up, s.front)));
                    tangents.Add(new Vector4(side.x, side.y, side.z, -1f));
                    uv.Add(s.whiteUv);
                    added.Add(weights);
                }
                tris.AddRange(s.triangles.Select(i => start + i));
            }

            work.ClearBlendShapes();
            if (verts.Count > 65535) work.indexFormat = IndexFormat.UInt32;
            work.SetVertices(verts);
            work.SetNormals(normals);
            work.SetTangents(tangents);
            EyeFaceMesh.CopyChannels(src, work, uv);
            EyeFaceMesh.CopyWeights(src, work, added);

            var slots = smr.sharedMaterials;
            int slot = Array.IndexOf(slots, sockets[0].white);
            materials = null;
            if (slot >= 0 && slot < src.subMeshCount && src.GetTopology(slot) == MeshTopology.Triangles)
                work.SetTriangles(src.GetTriangles(slot).Concat(tris).ToList(), slot, false);
            else
            {
                EyeFaceMesh.CopySubmeshes(src, work, slots.Length, tris);
                materials = new Material[work.subMeshCount];
                slots.CopyTo(materials, 0);
                materials[work.subMeshCount - 1] = sockets[0].white;
            }
            work.bounds = src.bounds;

            EyeMeshReshader.CopyShapes(src, work, (shape, frame, moves, dn, dt) =>
            {
                for (int k = 0; k < sockets.Count; k++)
                {
                    var s = sockets[k];
                    Vector3 middle = Vector3.zero;
                    foreach (int i in s.rim) middle += moves[i] / s.rim.Length;
                    for (int i = 0; i < s.follows.Length; i++) moves[starts[k] + i] = s.follows[i] < 0 ? middle : moves[s.follows[i]];
                }
            });
            return work;
        }
    }
}
