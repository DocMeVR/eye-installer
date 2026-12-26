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
    /// <summary>The white a flat eye gets on an avatar whose irises are painted on eyeballs: a socket in place of the ball,
    /// or a cover over the paint on a ball the eye fits on. Found on the avatar, then added to the mesh.</summary>
    internal sealed class SocketPlan
    {
        public SkinnedMeshRenderer skin;
        public Material white;             // the eyeball's own, or a variant of it without the outline
        public bool cover;                 // the ball stays, skin is the mesh it is part of
        public Vector3[] points, away;     // in the world; away is measured from what the point follows
        public Vector3[] normals;
        public Vector2[] uv;
        public int[] follows;              // vertices of the skin, -1 follows the whole rim
        public int[] rim, triangles;
        public Vector3[] edge;             // the edge of the lids in the world, in order
        public int ring, rings;            // which ring of the skin the edge is, and how many there are
        public EyeRide ride;               // what the shapes do to the eye on a ball that stays, see Ride
        Func<EyeRide> read;

        /// <summary>Copies of the eyes with a flat iris in a socket, or null when an eye has no ball or no open skin
        /// behind its lids.</summary>
        /// <param name="ring">1 for the skin's open edge, 2 for the next ring and so on; 0 finds the edge of the lids</param>
        /// <param name="size">how much bigger than the painted iris the new eye is to be</param>
        public static List<EyeData> Find(GameObject avatar, List<EyeData> eyes, List<IrisMatch.BakedPieces> meshes, List<Ball> balls, int ring, float size)
        {
            var look = LookOf(avatar);

            var result = new List<EyeData>();
            for (int e = 0; e < eyes.Count; e++)
            {
                var d = eyes[e];
                var ball = balls[e];
                var fit = PaintedOn(balls, e) ?? new IrisFit { piece = ball.piece, centre = Vector3.forward, normal = Vector3.forward, halfHeight = ball.radius * 0.45f, width = 1f };
                EyeSocket.Flatten(fit, ball.radius, size);

                SocketSkin skin = null;
                SocketLids lids = null;
                IrisMatch.BakedPieces of = null;
                int[] vertices = null;
                foreach (var mesh in meshes)
                {
                    if (mesh.Renderer.sharedMesh.bindposes.Length == 0) continue;
                    var turning = balls.ConvertAll(b => b.Turns(mesh));   // a big ball reaches as far as the other eye
                    var near = mesh.Skin(d, ball.radius * 2f, i => turning.Exists(t => t(i)), out var own);
                    var found = near != null ? EyeSocket.Lids(near, ball.radius) : null;
                    if (found == null || (lids != null && found.size <= lids.size)) continue;
                    skin = near; lids = found; of = mesh; vertices = own;
                }
                if (lids == null) return null;

                int edge = ring > 0 ? Mathf.Min(ring - 1, lids.opening.Length - 1) : lids.edge;
                var shape = EyeSocket.Build(skin, lids, edge, ball.radius, fit, size, look, Mirrored(d));

                Vector3 World(Vector3 p) => d.bone.position + Along(d, p);
                Vector3 middle = Vector3.zero;
                foreach (int i in lids.rim) middle += skin.points[i] / lids.rim.Length;
                var plan = new SocketPlan
                {
                    skin = of.Renderer, white = ball.piece.material,
                    points = shape.points.Select(World).ToArray(), triangles = shape.triangles,
                    normals = shape.points.Select(_ => d.forwardWorld).ToArray(), uv = shape.points.Select(_ => ball.white).ToArray(),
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

        /// <summary>Copies of the eyes with a flat iris laid on their eyeballs, or null when an eyeball is too round for that,
        /// does not turn with its eye or shows no painted iris.</summary>
        public static List<EyeData> Covers(GameObject avatar, List<EyeData> eyes, List<Ball> balls, float size)
        {
            var result = new List<EyeData>();
            for (int e = 0; e < eyes.Count; e++)
            {
                var ball = balls[e];
                var fit = ball.Turning && ball.oneMaterial && ball.picture != null ? PaintedOn(balls, e) : null;
                if (fit == null || !EyeCover.Lay(ball.piece, fit, ball.radius)) return null;
                result.Add(IrisMatch.On(eyes[e], eyes[e].bone.position, fit));
            }
            if (result.Count == 2 && !IrisMatch.MakePair(avatar, result[0], result[1])) return null;

            // The pair stands mirrored, so the ball that reaches further out decides for both.
            float rest = Enumerable.Range(0, result.Count).Max(e => EyeCover.Rest(balls[e].piece, Placed(result[e]), size, balls[e].radius));
            for (int e = 0; e < result.Count; e++)
            {
                var eye = result[e];
                var ball = balls[e];
                Vector3 move = Along(eye, Placed(eye).normal) * rest;
                eye.centerWorld += move;
                eye.frontDepthWorld -= Vector3.Dot(move, eye.forwardWorld);

                var fit = Placed(eye);
                var shape = EyeCover.Build(ball.piece, ball.mesh.Normals(eye, ball.piece.vertices), ball.uv, ball.picture, ball.white, fit, ball.radius, Mirrored(eye));
                if (shape == null) return null;
                Vector3 World(Vector3 p) => eye.bone.position + Along(eye, p);
                Vector3 Turn(Vector3 v) => Along(eye, v);
                eye.iris.socket = new SocketPlan
                {
                    read = () => EyeRide.Read(ball.mesh.Renderer, ball.piece.vertices, Array.ConvertAll(ball.piece.points, World), shape, fit, World(fit.centre), Turn, size, ball.radius),
                    cover = true, skin = ball.mesh.Renderer, white = ball.piece.material,
                    points = shape.points.Select(World).ToArray(), triangles = shape.triangles, uv = shape.uv,
                    normals = shape.normals.Select(n => Along(eye, n)).ToArray(),
                    away = shape.points.Select((p, i) => Along(eye, p - ball.piece.points[shape.follows[i]])).ToArray(),
                    follows = shape.follows.Select(i => ball.piece.vertices[i]).ToArray(),
                    rim = shape.follows.Distinct().Select(i => ball.piece.vertices[i]).ToArray(),
                };
                foreach (var part in ball.others)
                    if (part.drawn && (EyeIris.Replaces(part, fit) || EyeCover.IsOn(fit, part.points) || EyeSocket.IsHighlight(part.points, ball.radius, ball.painted)))
                        eye.iris.parts.Add((part.renderer, part.vertices.ToList()));
            }
            return result;
        }

        /// <summary>Reads what the shapes do to the ball, so the cover and the eye on it can follow. True when one of them moves
        /// the eye. For an install only: it goes through every shape of the mesh.</summary>
        public bool Ride()
        {
            ride = read();
            return ride.Moving;
        }

        /// <summary>A copy of the iris painted on one of the balls. The axes run away from the nose on both sides, so one
        /// eye's iris can stand in for the other's.</summary>
        static IrisFit PaintedOn(List<Ball> balls, int e)
        {
            var iris = balls[e].painted ?? balls[balls.Count - 1 - e].painted;
            return iris == null ? null : new IrisFit { piece = balls[e].piece, centre = iris.centre, normal = iris.normal, halfHeight = iris.halfHeight, width = iris.width, taper = iris.taper, off = iris.off };
        }

        /// <summary>Where a matched eye stands, from its bone and in its axes.</summary>
        static IrisFit Placed(EyeData d)
        {
            Vector3 v = d.centerWorld - d.bone.position;
            return new IrisFit
            {
                centre = new Vector3(Vector3.Dot(v, d.outwardWorld), Vector3.Dot(v, d.upWorld), Vector3.Dot(v, d.forwardWorld)),
                normal = EyeSocket.Turned(Vector3.forward, d.iris.turnOut, d.iris.turnUp),
                halfHeight = d.radiusWorld, width = d.iris.width, taper = d.iris.taper,
            };
        }

        static Vector3 Along(EyeData d, Vector3 v) => d.outwardWorld * v.x + d.upWorld * v.y + d.forwardWorld * v.z;

        static bool Mirrored(EyeData d) => Vector3.Dot(Vector3.Cross(d.outwardWorld, d.upWorld), d.forwardWorld) < 0f;

        /// <summary>The eyeball of one eye, with the bone as the origin of its points.</summary>
        internal sealed class Ball
        {
            public IrisMatch.BakedPieces mesh;
            public IrisPiece piece;
            public List<IrisPiece> others;    // what else belongs to the eye
            public IrisFit painted;
            public Vector2 white;
            public Vector2[] uv;
            public Func<Vector2, Color> picture;
            public bool oneMaterial;
            public float radius;
            Transform bone;                   // null when the ball does not hang on the eye bone

            public bool Turning => bone != null;

            /// <summary>The eyeballs of all eyes, or null when one has none.</summary>
            public static List<Ball> Find(List<EyeData> eyes, List<IrisMatch.BakedPieces> meshes, float apart)
            {
                var balls = eyes.ConvertAll(d => Find(d, meshes, apart));
                return balls.Contains(null) ? null : balls;
            }

            static Ball Find(EyeData d, List<IrisMatch.BakedPieces> meshes, float apart)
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
                        ball.piece.material = mesh.Paint(ball.piece.vertices, out ball.uv, out ball.oneMaterial);
                        ball.picture = Picture(ball.piece.material);
                        ball.painted = EyeSocket.Painted(ball.piece, ball.uv, ball.picture, ball.radius, apart, out ball.white);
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
                if (bone != null) return of.TurnsWith(bone);
                var own = new HashSet<int>(of == mesh ? piece.vertices : new int[0]);
                return own.Contains;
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

        /// <summary>The white as an object of its own, for the preview.</summary>
        public GameObject Show(string label, out Mesh mesh)
        {
            var parent = HeadOf(skin.sharedMesh, skin.bones);
            var go = new GameObject("DocMe_Socket_" + label);
            go.transform.SetParent(parent != null ? parent : skin.transform, false);
            mesh = new Mesh { name = go.name };
            mesh.SetVertices(points.Select(go.transform.InverseTransformPoint).ToList());
            mesh.SetNormals(normals.Select(go.transform.InverseTransformDirection).ToList());
            mesh.SetTangents(points.Select(_ => new Vector4(1f, 0f, 0f, -1f)).ToList());
            mesh.SetUVs(0, uv);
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

        /// <summary>A copy of the skin's mesh with the sockets or covers added. <paramref name="materials"/> is null when the skin
        /// already draws with the eyeball's material, else the skin's materials with that one as a new last slot.</summary>
        public static Mesh Add(SkinnedMeshRenderer smr, Mesh src, List<SocketPlan> sockets, out Material[] materials)
        {
            int n = src.vertexCount;
            var skin = new Skinning(smr, src);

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
            var like = new List<int>();
            var added = new List<BoneWeight1[]>();
            var tris = new List<int>();
            var starts = new List<int>();
            var backs = new List<Matrix4x4>();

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
                    var weights = of < 0 ? whole : skin.Of(of);
                    var back = skin.At(weights).inverse;
                    backs.Add(back);
                    verts.Add(s.ride != null ? back.MultiplyPoint3x4(s.points[i] - s.ride.CoverNow(i)) : (of < 0 ? middle : place[of]) + back.MultiplyVector(s.away[i]));
                    normals.Add(EyeFaceMesh.Unit(back.MultiplyVector(s.normals[i])));
                    Vector3 side = EyeFaceMesh.Unit(back.MultiplyVector(Vector3.Cross(Vector3.up, s.normals[i])));
                    tangents.Add(s.cover ? tangents[of] : new Vector4(side.x, side.y, side.z, -1f));
                    uv.Add(s.uv[i]);
                    like.Add(s.cover ? of : -1);
                    added.Add(weights);
                }
                tris.AddRange(s.triangles.Select(i => start + i));
            }

            work.ClearBlendShapes();
            if (verts.Count > 65535) work.indexFormat = IndexFormat.UInt32;
            work.SetVertices(verts);
            work.SetNormals(normals);
            work.SetTangents(tangents);
            EyeFaceMesh.CopyChannels(src, work, uv, like);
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
                    if (s.ride != null)
                    {
                        for (int i = 0; i < s.points.Length; i++) moves[starts[k] + i] = backs[starts[k] - n + i].MultiplyVector(s.ride.Cover(shape, frame, i));
                        continue;
                    }
                    Vector3 middle = Vector3.zero;
                    foreach (int i in s.rim) middle += moves[i] / s.rim.Length;
                    for (int i = 0; i < s.follows.Length; i++) moves[starts[k] + i] = s.follows[i] < 0 ? middle : moves[s.follows[i]];
                }
            });
            return work;
        }
    }
}
