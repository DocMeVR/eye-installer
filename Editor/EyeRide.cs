using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>
    /// What the avatar's blendshapes do to a flat eye that stands on an eyeball, and to the white under it. A shape moves the
    /// eye the way it moves the edge of the painted iris, but as one flat sheet, and out far enough that the ball stays
    /// behind it. So an expression that makes the old iris small, shuts it or takes it away does the same to the new eye.
    /// </summary>
    internal sealed class EyeRide
    {
        const float Still = 1e-3f;         // smaller moves than this share of the ball's radius are none
        const float MostRaise = 0.15f;     // of the radius
        const int Steps = 4;               // at how many strengths of a shape the ball is looked at

        /// <summary>A move of a flat sheet: the same everywhere, plus what grows to the right and up. x right, y up, z out.</summary>
        struct Sheet
        {
            public Vector3 at, right, up;
            public Vector3 Of(float x, float y) => at + right * x + up * y;
        }

        sealed class Moves { public Sheet eye; public Vector3[] cover; }

        readonly Dictionary<(int shape, int frame), Moves> all = new Dictionary<(int, int), Moves>();
        Moves now;                         // what the shapes that are on already did
        Vector3 centre, right, up, front;  // the sheet in the world

        /// <summary>Whether any shape moves the eye.</summary>
        public bool Moving => all.Count > 0;

        /// <summary>Where a shape frame takes a point of the eye, in the world.</summary>
        public Vector3 Eye(int shape, int frame, Vector3 at) => all.TryGetValue((shape, frame), out var m) ? Eye(m, at) : Vector3.zero;
        /// <summary>The same for all shapes at their present weight.</summary>
        public Vector3 EyeNow(Vector3 at) => Eye(now, at);

        public Vector3 Cover(int shape, int frame, int point) => all.TryGetValue((shape, frame), out var m) ? World(m.cover[point]) : Vector3.zero;
        public Vector3 CoverNow(int point) => World(now.cover[point]);

        Vector3 Eye(Moves m, Vector3 at) => World(m.eye.Of(Vector3.Dot(at - centre, right), Vector3.Dot(at - centre, up)));
        Vector3 World(Vector3 v) => right * v.x + up * v.y + front * v.z;
        Vector3 Flat(Vector3 v) => new Vector3(Vector3.Dot(v, right), Vector3.Dot(v, up), Vector3.Dot(v, front));

        /// <param name="ball">vertices of the mesh, with their places in the world</param>
        /// <param name="along">turns the axes of <paramref name="fit"/> into the world's</param>
        /// <param name="size">how much bigger than the painted iris the eye is</param>
        public static EyeRide Read(SkinnedMeshRenderer smr, int[] ball, Vector3[] world, CoverShape cover, IrisFit fit, Vector3 centre, Func<Vector3, Vector3> along, float size, float radius)
        {
            size = Mathf.Max(size, 1f);    // the cover is never smaller than the iris
            EyeIris.Frame(fit.normal, out var x, out var y);
            var ride = new EyeRide { centre = centre, right = along(x), up = along(y), front = along(fit.normal) };
            var mesh = smr.sharedMesh;
            var skin = new Skinning(smr, mesh);
            var to = Array.ConvertAll(ball, i => skin.At(skin.Of(i)));
            var place = mesh.vertices;

            var points = Array.ConvertAll(world, p => ride.Flat(p - centre));
            var rim = Array.ConvertAll(cover.rim, s => s.Mix(points[s.a], points[s.b], points[s.c]));
            var fitted = new Fitted(rim);

            Moves Of(Vector3[] moves) => new Moves
            {
                eye = fitted.Sheet(Array.ConvertAll(cover.rim, s => s.Mix(moves[s.a], moves[s.b], moves[s.c]))),
                cover = Array.ConvertAll(cover.on, s => s.Mix(moves[s.a], moves[s.b], moves[s.c])),
            };
            void Lay(Moves m)
            {
                for (int i = 0; i < cover.flat; i++) m.cover[i] = m.eye.Of(Vector3.Dot(cover.points[i] - fit.centre, x), Vector3.Dot(cover.points[i] - fit.centre, y));
            }

            ride.now = Of(ball.Select((v, i) => ride.Flat(world[i] - to[i].MultiplyPoint3x4(place[v]))).ToArray());
            Lay(ride.now);

            var white = Array.ConvertAll(cover.points, p => new Vector3(Vector3.Dot(p - fit.centre, x), Vector3.Dot(p - fit.centre, y), Vector3.Dot(p - fit.centre, fit.normal)));
            var delta = new Vector3[mesh.vertexCount];
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                {
                    mesh.GetBlendShapeFrameVertices(shape, frame, delta, null, null);
                    if (Array.TrueForAll(ball, i => delta[i] == Vector3.zero)) continue;
                    var moves = ball.Select((v, i) => ride.Flat(to[i].MultiplyVector(delta[v]))).ToArray();
                    var m = Of(moves);

                    float raise = 0f;
                    for (int k = 1; k <= Steps; k++)
                    {
                        float on = k / (float)Steps;
                        raise = Mathf.Max(raise, Through(m.eye, on, points, moves, 0, EyeCover.Lift * radius, fit, size));
                        raise = Mathf.Max(raise, Through(m.eye, on, white, m.cover, cover.flat, 0f, fit, size));
                    }
                    m.eye.at.z += Mathf.Min(raise, MostRaise * radius);
                    Lay(m);
                    if (rim.All(p => m.eye.Of(p.x, p.y).magnitude < Still * radius) && Array.TrueForAll(m.cover, c => c.magnitude < Still * radius)) continue;
                    ride.all[(shape, frame)] = m;
                }
            return ride;
        }

        /// <summary>How much further out the sheet has to go so that no point comes nearer to it than it was, or than
        /// <paramref name="room"/> if there was more.</summary>
        static float Through(Sheet eye, float on, Vector3[] points, Vector3[] moves, int first, float room, IrisFit iris, float size)
        {
            double a = 1.0 + on * eye.right.x, b = on * eye.up.x, c = on * eye.right.y, d = 1.0 + on * eye.up.y, area = a * d - b * c;
            if (area < 0.02) return 0f;    // pressed to a line or a point, so nothing of it shows
            float most = 0f;
            for (int i = first; i < points.Length; i++)
            {
                Vector3 p = points[i] + on * (moves[i] - eye.at);   // the place on the sheet it is at now
                float x = (float)((d * p.x - b * p.y) / area), y = (float)((a * p.y - c * p.x) / area);
                if (EyeCover.Share(iris, x, y) > size * 1.02f) continue;
                float behind = on * (eye.right.z * x + eye.up.z * y) - p.z;
                most = Mathf.Max(most, (Mathf.Clamp(-points[i].z, 0f, room) - behind) / on);
            }
            return most;
        }

        /// <summary>Finds the sheet's move that comes closest to how the points of the rim move, least squares.</summary>
        sealed class Fitted
        {
            readonly Vector3[] rim;
            readonly double[] inverse;

            public Fitted(Vector3[] rim)
            {
                this.rim = rim;
                double n = rim.Length, x = 0, y = 0, xx = 0, xy = 0, yy = 0;
                foreach (var p in rim) { x += p.x; y += p.y; xx += (double)p.x * p.x; xy += (double)p.x * p.y; yy += (double)p.y * p.y; }
                double A = xx * yy - xy * xy, B = xy * y - x * yy, C = x * xy - xx * y, det = n * A + x * B + y * C;
                inverse = new[] { A, B, C, n * yy - y * y, x * y - n * xy, n * xx - x * x };
                for (int i = 0; i < 6; i++) inverse[i] /= det;
            }

            public Sheet Sheet(Vector3[] moves)
            {
                double[] s = new double[3], sx = new double[3], sy = new double[3];
                for (int i = 0; i < rim.Length; i++)
                    for (int k = 0; k < 3; k++) { s[k] += moves[i][k]; sx[k] += (double)rim[i].x * moves[i][k]; sy[k] += (double)rim[i].y * moves[i][k]; }
                var sheet = new Sheet();
                for (int k = 0; k < 3; k++)
                {
                    sheet.at[k] = (float)(inverse[0] * s[k] + inverse[1] * sx[k] + inverse[2] * sy[k]);
                    sheet.right[k] = (float)(inverse[1] * s[k] + inverse[3] * sx[k] + inverse[4] * sy[k]);
                    sheet.up[k] = (float)(inverse[2] * s[k] + inverse[4] * sx[k] + inverse[5] * sy[k]);
                }
                return sheet;
            }
        }
    }

    /// <summary>How the bones hold the vertices of a mesh right now.</summary>
    internal sealed class Skinning
    {
        readonly Matrix4x4[] bones;
        readonly BoneWeight1[] weights;
        readonly int[] first;

        public Skinning(SkinnedMeshRenderer smr, Mesh mesh)
        {
            var binds = mesh.bindposes;
            bones = smr.bones.Select((b, i) => b != null && i < binds.Length ? b.localToWorldMatrix * binds[i] : Matrix4x4.identity).ToArray();
            var counts = mesh.GetBonesPerVertex().ToArray();
            weights = mesh.GetAllBoneWeights().ToArray();
            first = new int[counts.Length + 1];
            for (int i = 0; i < counts.Length; i++) first[i + 1] = first[i] + counts[i];
        }

        public BoneWeight1[] Of(int vertex)
        {
            var own = new BoneWeight1[first[vertex + 1] - first[vertex]];
            Array.Copy(weights, first[vertex], own, 0, own.Length);
            return own;
        }

        /// <summary>From the mesh into the world.</summary>
        public Matrix4x4 At(BoneWeight1[] of)
        {
            var m = Matrix4x4.zero;
            foreach (var w in of) for (int k = 0; k < 16; k++) m[k] += bones[w.boneIndex][k] * w.weight;
            return m;
        }
    }
}
