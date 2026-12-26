using System.Collections.Generic;
using System.Linq;
using DocMe.HideIslands;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>The avatar's own iris as size, shape and place of the new eye. Both eyes get the same values.</summary>
    public sealed class IrisMatch
    {
        public float width = 1f, taper;     // the eye shaders' Aspect Ratio and Egg Taper
        public float turnOut, turnUp;       // how the iris is turned from the avatar's forward, in degrees
        public float picture = 2f;          // width of the eye's picture over the height of the iris, see EyeMaterial.Picture
        public Material painted;            // what draws the iris
        internal SocketPlan socket;         // for an iris painted on an eyeball: what takes its place

        public SkinnedMeshRenderer renderer;
        public List<int> iris;
        /// <summary>What the new eye replaces: the iris, the pupil and the highlights on it.</summary>
        public readonly List<(SkinnedMeshRenderer renderer, List<int> verts)> parts = new List<(SkinnedMeshRenderer, List<int>)>();

        const float MaxDifference = 0.15f;  // two irises further apart than this are not a pair

        /// <summary>What the avatar's irises are painted on, if they are: eyeballs too round for a flat eye, or ones it fits
        /// on, as those with a hollow for the iris.</summary>
        internal enum Eyeballs { None, Round, Fitting }

        /// <summary>Copies of the eyes that stand on the avatar's irises, or null when one of them has none that can be
        /// matched. An eye with clicks takes the clicked part.</summary>
        /// <param name="eyeballs">on round ones there is no match without a socket</param>
        /// <param name="socket">the ring of skin for <see cref="SocketPlan.Find"/>; null builds no sockets</param>
        /// <param name="cover">whether the eyes may stand on eyeballs that stay</param>
        internal static List<EyeData> Find(GameObject avatar, List<EyeData> eyes, ICollection<SkinnedMeshRenderer> only, out Eyeballs eyeballs, int? socket = null, float size = 1f, bool cover = true)
        {
            eyeballs = Eyeballs.None;
            var root = avatar.transform;
            eyes = eyes.Where(d => d.bone != null).ToList();
            if (eyes.Count == 0) return null;
            float apart = Apart(avatar, eyes);
            if (apart < 1e-5f) return null;

            var meshes = new List<BakedPieces>();
            foreach (var smr in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (only != null && only.Count > 0 ? only.Contains(smr) : Shown(smr, root))
                    if (BakedPieces.Read(smr, eyes, At, apart) is BakedPieces pieces) meshes.Add(pieces);

            // A click on a painted eyeball, or on something in front of it, says nothing about where the iris is.
            bool SaysNothing(EyeData d, IrisFit clicked)
            {
                var all = meshes.SelectMany(m => m.Near(d, d.bone.position, apart)).ToList();
                var balls = all.FindAll(p => EyeIris.IsBall(p, apart));
                return balls.Count > 0 && (clicked == null || balls.Exists(b => b.renderer == clicked.piece.renderer && b.vertices[0] == clicked.piece.vertices[0]))
                    && EyeIris.Find(all, Vector3.zero, apart, null) == null;
            }

            var found = new List<(EyeData eye, IrisFit fit)>();
            foreach (var d in eyes)
            {
                Vector3 middle = At(d);
                var near = meshes.SelectMany(m => m.Near(d, middle, apart)).ToList();
                var fit = EyeIris.Find(near, Vector3.zero, apart, d.HasSeed ? Clicked(near, d) : null);
                if (d.HasSeed && SaysNothing(d, fit))
                {
                    var plain = d.Copy();
                    plain.seeds = new List<IslandPick>();
                    return Find(avatar, eyes.ConvertAll(e => e == d ? plain : e), only, out eyeballs, socket, size, cover);
                }
                if (fit == null)
                {
                    if (!near.Any(p => EyeIris.IsBall(p, apart))) return null;
                    eyeballs = Eyeballs.Round;
                    var balls = SocketPlan.Ball.Find(eyes, meshes, apart);
                    if (balls == null) return null;
                    var covered = SocketPlan.Covers(avatar, eyes, balls, size);
                    if (covered != null) eyeballs = Eyeballs.Fitting;
                    return socket != null ? SocketPlan.Find(avatar, eyes, meshes, balls, socket.Value, size) : cover ? covered : null;
                }

                var eye = On(d, middle, fit);
                foreach (var piece in d.HasSeed ? Clicked(near, d) : near.Where(p => EyeIris.Replaces(p, fit)))
                    eye.iris.parts.Add((piece.renderer, piece.vertices.ToList()));
                found.Add((eye, fit));
            }

            if (found.Count == 2 && !MakePair(avatar, found[0].eye, found[1].eye)) return null;
            return found.ConvertAll(f => f.eye);
        }

        static Vector3 At(EyeData d) => d.HasSeed ? d.centerWorld : d.bone.position;

        static float Apart(GameObject avatar, List<EyeData> eyes)
        {
            var root = avatar.transform;
            return eyes.Count == 2 ? Mathf.Abs(Vector3.Dot(At(eyes[0]) - At(eyes[1]), root.right))
                                   : 2f * Mathf.Abs(Vector3.Dot(At(eyes[0]) - root.position, root.right));
        }

        /// <summary>New eyes so big that they touch each other. No iris is that big, so something else was measured.</summary>
        internal static bool TooBig(GameObject avatar, List<EyeData> eyes)
        {
            eyes = eyes.Where(d => d.bone != null).ToList();
            float apart = eyes.Count > 0 ? Apart(avatar, eyes) : 0f;
            return apart > 1e-5f && eyes.Any(d => d.radiusWorld > apart * 0.5f);
        }

        /// <summary>A copy of an eye that stands on a measured iris.</summary>
        internal static EyeData On(EyeData d, Vector3 middle, IrisFit fit)
        {
            var eye = d.Copy();
            eye.centerWorld = middle + d.outwardWorld * fit.centre.x + d.upWorld * fit.centre.y + d.forwardWorld * fit.centre.z;
            eye.radiusWorld = fit.halfHeight;
            eye.frontDepthWorld = d.frontDepthWorld - Vector3.Dot(eye.centerWorld - d.centerWorld, d.forwardWorld);
            eye.iris = new IrisMatch
            {
                width = fit.width, taper = fit.taper, painted = fit.piece.material, renderer = fit.piece.renderer, iris = fit.piece.vertices.ToList(),
                turnOut = Mathf.Atan2(fit.normal.x, fit.normal.z) * Mathf.Rad2Deg, turnUp = Mathf.Asin(Mathf.Clamp(fit.normal.y, -1f, 1f)) * Mathf.Rad2Deg,
            };
            return eye;
        }

        internal static bool MakePair(GameObject avatar, EyeData a, EyeData b)
        {
            if (Mathf.Abs(a.radiusWorld - b.radiusWorld) > MaxDifference * Mathf.Max(a.radiusWorld, b.radiusWorld)) return false;
            if (Mathf.Abs(a.iris.width - b.iris.width) > MaxDifference) return false;
            void Same(System.Func<IrisMatch, float> get, System.Action<IrisMatch, float> set)
            {
                float middle = (get(a.iris) + get(b.iris)) * 0.5f;
                set(a.iris, middle); set(b.iris, middle);
            }
            Same(i => i.width, (i, v) => i.width = v);
            Same(i => i.taper, (i, v) => i.taper = v);
            Same(i => i.turnOut, (i, v) => i.turnOut = v);
            Same(i => i.turnUp, (i, v) => i.turnUp = v);
            var pair = new List<EyeData> { a, b };
            EyeAvatarDetector.UnifyEyeSize(pair);
            EyeAvatarDetector.SymmetrizeCenters(avatar, pair);
            return true;
        }

        static List<IrisPiece> Clicked(List<IrisPiece> near, EyeData d) =>
            near.Where(p => d.seeds.Any(s => s.renderer == p.renderer && System.Array.IndexOf(p.vertices, s.vertex) >= 0)).ToList();

        // An avatar that is switched off as a whole still counts, a mesh switched off on it does not.
        static bool Shown(SkinnedMeshRenderer smr, Transform root)
        {
            if (!smr.enabled) return false;
            for (var t = smr.transform; t != null && t != root; t = t.parent) if (!t.gameObject.activeSelf) return false;
            return true;
        }

        /// <summary>The connected pieces of one mesh in its current pose.</summary>
        internal sealed class BakedPieces
        {
            SkinnedMeshRenderer smr;
            Vector3[] world, normals;
            int[] strongest;
            readonly Dictionary<int, List<int>> vertices = new Dictionary<int, List<int>>(), triangles = new Dictionary<int, List<int>>();
            readonly Dictionary<int, Material> material = new Dictionary<int, Material>();

            /// <summary>Null when nothing of the mesh is near an eye.</summary>
            public static BakedPieces Read(SkinnedMeshRenderer smr, List<EyeData> eyes, System.Func<EyeData, Vector3> at, float apart)
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || !mesh.isReadable) return null;
                var result = new BakedPieces { smr = smr, world = MeshBake.BakeWorldVertices(smr, out var baked) };
                result.normals = System.Array.ConvertAll(baked.normals, EyeFaceMesh.Unit);   // they carry the avatar's scale
                Object.DestroyImmediate(baked);

                var near = new HashSet<int>();
                for (int i = 0; i < result.world.Length; i++)
                    if (eyes.Any(d => IsNear(result.world[i] - at(d), d, apart))) near.Add(i);
                if (near.Count == 0) return null;

                // Points closer than 0.1 mm count as one, which on a tiny avatar would join the ball with the lids.
                float zoom = Mathf.Max(1f, 0.06f / apart);
                MeshIslands.ConnectedComponents(mesh, zoom > 1f ? System.Array.ConvertAll(result.world, p => p * zoom) : result.world, out int[] piece, out var sizes);
                foreach (int i in near)
                    if (sizes[piece[i]] >= 3 && sizes[piece[i]] <= MaxVertices && !result.vertices.ContainsKey(piece[i]))
                    {
                        result.vertices[piece[i]] = new List<int>();
                        result.triangles[piece[i]] = new List<int>();
                    }
                for (int i = 0; i < piece.Length; i++) if (result.vertices.TryGetValue(piece[i], out var own)) own.Add(i);

                var materials = smr.sharedMaterials;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    var t = mesh.GetTriangles(s);
                    for (int k = 0; k + 2 < t.Length; k += 3)
                    {
                        if (!result.triangles.TryGetValue(piece[t[k]], out var own)) continue;
                        own.Add(t[k]); own.Add(t[k + 1]); own.Add(t[k + 2]);
                        if (s < materials.Length && materials[s] != null && !result.material.ContainsKey(piece[t[k]])) result.material[piece[t[k]]] = materials[s];
                    }
                }
                return result;
            }

            const int MaxVertices = 6000;   // more than any eye part has

            static bool IsNear(Vector3 v, EyeData d, float apart)
            {
                float depth = Vector3.Dot(v, d.forwardWorld);
                return Mathf.Abs(depth) < apart * 1.5f && (v - d.forwardWorld * depth).sqrMagnitude < apart * apart * 0.25f;
            }

            /// <summary>The pieces near one eye, in its axes: x away from the nose, y up, z out of the face.</summary>
            public IEnumerable<IrisPiece> Near(EyeData d, Vector3 middle, float apart)
            {
                foreach (var pair in vertices)
                {
                    var own = pair.Value;
                    if (!own.Any(i => IsNear(world[i] - middle, d, apart))) continue;
                    var points = own.Select(i => Axes(world[i] - middle, d)).ToArray();

                    var place = new Dictionary<int, int>();
                    for (int i = 0; i < own.Count; i++) place[own[i]] = i;
                    material.TryGetValue(pair.Key, out var paint);
                    var rotation = smr.transform.rotation;
                    var piece = new IrisPiece
                    {
                        renderer = smr, vertices = own.ToArray(), points = points, material = paint, drawn = paint != null,
                        triangles = triangles[pair.Key].Select(i => place[i]).ToArray(),
                        facing = own.Select(i => i < normals.Length ? Vector3.Dot(rotation * normals[i], d.forwardWorld) : 0f).ToArray(),
                    };
                    // Big eyeballs touch in the middle of the head and count as one piece, so each eye takes its own half.
                    if (TooWide(piece)) piece = Only(piece, TurnsWith(d.bone));
                    if (piece != null && !TooWide(piece)) yield return piece;
                }

                bool TooWide(IrisPiece piece)
                {
                    EyeIris.Bounds(piece.points, out var low, out var high);
                    return Mathf.Max(high.x - low.x, high.y - low.y) > apart * 1.3f;
                }
            }

            /// <summary>Tells the vertices that follow a bone, or one below it, more than any other.</summary>
            public System.Func<int, bool> TurnsWith(Transform bone)
            {
                var rig = smr.bones;
                return i => Strongest[i] >= 0 && Strongest[i] < rig.Length && rig[Strongest[i]] != null && rig[Strongest[i]].IsChildOf(bone);
            }

            static Vector3 Axes(Vector3 v, EyeData d) => new Vector3(Vector3.Dot(v, d.outwardWorld), Vector3.Dot(v, d.upWorld), Vector3.Dot(v, d.forwardWorld));

            public SkinnedMeshRenderer Renderer => smr;

            public int[] Strongest => strongest ?? (strongest = SocketPlan.Strongest(smr.sharedMesh));

            /// <summary>The part of a piece whose vertices pass, or null when that leaves no surface.</summary>
            public IrisPiece Only(IrisPiece piece, System.Func<int, bool> passes)
            {
                var kept = Enumerable.Range(0, piece.vertices.Length).Where(i => passes(piece.vertices[i])).ToList();
                var place = new Dictionary<int, int>();
                foreach (int i in kept) place[i] = place.Count;
                var t = new List<int>();
                for (int k = 0; k + 2 < piece.triangles.Length; k += 3)
                    if (place.TryGetValue(piece.triangles[k], out int a) && place.TryGetValue(piece.triangles[k + 1], out int b) && place.TryGetValue(piece.triangles[k + 2], out int c))
                        t.AddRange(new[] { a, b, c });
                return t.Count == 0 ? null : new IrisPiece
                {
                    renderer = smr, material = piece.material, drawn = piece.drawn, triangles = t.ToArray(),
                    vertices = kept.Select(i => piece.vertices[i]).ToArray(), points = kept.Select(i => piece.points[i]).ToArray(), facing = kept.Select(i => piece.facing[i]).ToArray(),
                };
            }

            /// <summary>Which way these vertices face, in the axes of an eye.</summary>
            public Vector3[] Normals(EyeData d, int[] of)
            {
                var rotation = smr.transform.rotation;
                return System.Array.ConvertAll(of, i => i < normals.Length ? Axes(rotation * normals[i], d) : Vector3.forward);
            }

            /// <summary>The material most triangles between these vertices have, and the vertices' place in its picture.</summary>
            /// <param name="one">no triangle has another material</param>
            public Material Paint(int[] of, out Vector2[] uv, out bool one)
            {
                var mesh = smr.sharedMesh;
                var all = mesh.uv;
                uv = of.Select(i => i < all.Length ? all[i] : Vector2.zero).ToArray();
                var own = new HashSet<int>(of);
                var materials = smr.sharedMaterials;
                Material best = null;
                int most = 0, whole = 0;
                for (int s = 0; s < mesh.subMeshCount && s < materials.Length; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    int count = mesh.GetTriangles(s).Count(own.Contains);
                    whole += count;
                    if (count > most) { most = count; best = materials[s]; }
                }
                one = best != null && most == whole;
                return best;
            }

            /// <summary>The surface round an eye bone without the vertices that are <paramref name="not"/> skin, or null.
            /// <paramref name="of"/> says which vertices of the mesh its points are.</summary>
            public SocketSkin Skin(EyeData d, float reach, System.Func<int, bool> not, out int[] of)
            {
                Vector3 bone = d.bone.position;
                var place = new Dictionary<int, int>();
                var t = new List<int>();
                var mesh = smr.sharedMesh;
                bool Near(int i) => (world[i] - bone).sqrMagnitude < reach * reach;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    var own = mesh.GetTriangles(s);
                    for (int k = 0; k + 2 < own.Length; k += 3)
                    {
                        int a = own[k], b = own[k + 1], c = own[k + 2];
                        if (!Near(a) && !Near(b) && !Near(c) || not(a) || not(b) || not(c)) continue;
                        foreach (int i in new[] { a, b, c })
                        {
                            if (!place.TryGetValue(i, out int at)) place[i] = at = place.Count;
                            t.Add(at);
                        }
                    }
                }
                of = place.Keys.ToArray();
                if (t.Count == 0) return null;
                return new SocketSkin { points = of.Select(i => Axes(world[i] - bone, d)).ToArray(), triangles = t.ToArray(), normals = Normals(d, of) };
            }
        }
    }
}
