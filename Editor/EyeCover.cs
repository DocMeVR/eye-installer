using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>The white over the iris painted on an eyeball that stays.</summary>
    internal sealed class CoverShape
    {
        public Vector3[] points, normals;
        public Vector2[] uv;
        public int[] follows;              // the point of the ball each one hangs on the bones like
        public int[] triangles;
        public int flat;                   // so many of the points, the first ones, lie in one plane with the eye
        public EyeCover.Spot[] on;         // what each of the others lies on
        public EyeCover.Spot[] rim;        // the ball under the edge of the painted iris
    }

    /// <summary>
    /// Plain geometry for eyeballs a flat eye fits on, as those with a hollow where the iris is painted: lays the eye on
    /// the ball and builds the white that hides the paint. Axes as in <see cref="IrisPiece"/>, with the eye bone as the
    /// origin. All lengths are relative to the ball's radius.
    /// </summary>
    internal static class EyeCover
    {
        const int Around = 32;
        const float Off = 0.03f;           // between a flat eye's edge and the ball. A round ball has 0.07 and more
        public const float Lift = 0.005f;  // of the cover off the ball
        const float Step = 0.1f;           // from ring to ring, in shares of the iris
        const int MaxSteps = 6;            // paint that goes on past 1.5 times the iris is no soft edge
        const float SameColour = 0.03f;

        /// <summary>Moves a painted iris to where a flat eye of its size rests on the ball. False when the ball is too round
        /// for one, so its edge would stand off.</summary>
        public static bool Lay(IrisPiece ball, IrisFit iris, float radius)
        {
            Vector3 centre = iris.centre, normal = iris.normal;
            for (int round = 0; round < 3; round++)
            {
                var edge = new Seen(ball, centre, normal, iris, 1f).Ring(iris, 1f);
                if (edge == null) return false;
                var points = Array.ConvertAll(edge, s => s.point);
                Vector3 middle = Vector3.zero;
                foreach (var p in points) middle += p / points.Length;
                centre += normal * Vector3.Dot(middle - centre, normal);
                normal = EyeIris.PlaneNormal(points, middle);
                if (normal.z < 0.8f) return false;
            }

            var seen = new Seen(ball, centre, normal, iris, 1f);
            var rim = seen.Ring(iris, 1f);
            if (rim == null) return false;
            float top = seen.Top(iris, 1f, rim);
            if (top - rim.Average(s => s.height) > Off * radius || top - rim.Min(s => s.height) > 2f * Off * radius) return false;
            iris.centre = centre + normal * top;
            iris.normal = normal;
            return true;
        }

        /// <summary>How far a laid eye has to move out of the face to rest on the ball with room for the cover.</summary>
        /// <param name="size">how much bigger than the painted iris the eye is to be</param>
        public static float Rest(IrisPiece ball, IrisFit eye, float size, float radius)
        {
            size = Mathf.Max(size, 1f);
            var seen = new Seen(ball, eye.centre, eye.normal, eye, size);
            var rim = seen.Ring(eye, size) ?? seen.Ring(eye, 1f);
            return rim == null ? 0f : seen.Top(eye, size, rim) + Lift * radius;
        }

        /// <summary>A flat white under the eye that runs out onto the ball where the paint has ended. Every point takes its
        /// place in the ball's picture from there, so shadows and outline masks go on without a border. Null when the ball
        /// is too rough for a smooth cover.</summary>
        /// <param name="normals">of the ball's points</param>
        /// <param name="white">a spot of plain white, for a picture that is cut up round the iris</param>
        /// <param name="mirrored">the axes are left for right, as for one of two eyes</param>
        public static CoverShape Build(IrisPiece ball, Vector3[] normals, Vector2[] uv, Func<Vector2, Color> picture, Vector2 white, IrisFit eye, float radius, bool mirrored)
        {
            var seen = new Seen(ball, eye.centre, eye.normal, eye, 1f + MaxSteps * Step);
            var rings = new List<Spot[]>();
            for (int k = 0; k <= MaxSteps && seen.Ring(eye, 1f + k * Step) is Spot[] ring; k++) rings.Add(ring);
            if (rings.Count < 2) return null;

            Vector2 Place(Spot s) => s.Mix(uv[s.a], uv[s.b], uv[s.c]);
            int last = End(rings.ConvertAll(ring => Array.ConvertAll(ring, s => picture(Place(s)))));
            var edge = rings[last];
            var spots = Array.ConvertAll(edge, Place);
            if (IsCut(spots)) spots = Array.ConvertAll(spots, _ => white);

            float rough = Rough(seen, eye, rings, last);
            if (rough > Off * radius) return null;
            float lift = Lift * radius + 2f * rough;   // the last ring lies on the ball, so half way to it half of this is left

            var outer = Array.ConvertAll(edge, s => EyeFaceMesh.Unit(s.Mix(normals[s.a], normals[s.b], normals[s.c])));
            Vector3 middle = Vector3.zero;
            foreach (var n in outer) middle += n;
            middle = EyeFaceMesh.Unit(middle);

            // The middle and the first ring are flat. The middle is one point per direction, so each keeps its own shade.
            var points = new List<Vector3>();
            var turned = new List<Vector3>();
            for (int i = 0; i < Around; i++) { points.Add(eye.centre); turned.Add(middle); }
            for (int k = 0; k <= last; k++)
                for (int i = 0; i < Around; i++)
                {
                    var s = rings[k][i];
                    // Under a big eye the ball already comes up to just below it.
                    float up = Mathf.Max(Lift * radius, Mathf.Min(lift, -s.height));
                    points.Add(s.point + eye.normal * (k == 0 ? -s.height : k < last ? up : 0f));
                    turned.Add(EyeFaceMesh.Unit(Vector3.Lerp(middle, outer[i], (1f + k * Step) / (1f + last * Step))));
                }

            var triangles = new List<int>();
            void Face(int a, int b, int c) => triangles.AddRange(mirrored ? new[] { a, c, b } : new[] { a, b, c });
            for (int i = 0; i < Around; i++)
            {
                int next = (i + 1) % Around;
                Face(i, Around + i, Around + next);
                for (int k = 1; k <= last; k++)
                {
                    int inside = k * Around, outside = inside + Around;
                    Face(inside + i, outside + i, outside + next);
                    Face(inside + i, outside + next, inside + next);
                }
            }
            return new CoverShape
            {
                points = points.ToArray(), normals = turned.ToArray(), triangles = triangles.ToArray(),
                uv = Enumerable.Range(0, points.Count).Select(i => spots[i % Around]).ToArray(),
                follows = Enumerable.Range(0, points.Count).Select(i => edge[i % Around].Nearest).ToArray(),
                flat = 2 * Around, rim = rings[0], on = Enumerable.Range(0, points.Count).Select(i => rings[Mathf.Max(0, i / Around - 1)][i % Around]).ToArray(),
            };
        }

        /// <summary>Whether a piece that turns with the eye stands in front of the iris and no further out, as a lens does.</summary>
        public static bool IsOn(IrisFit iris, Vector3[] piece)
        {
            EyeIris.Frame(iris.normal, out var right, out var up);
            return piece.All(p => Share(iris, Vector3.Dot(p - iris.centre, right), Vector3.Dot(p - iris.centre, up)) < 1.1f)
                && piece.Any(p => Vector3.Dot(p - iris.centre, iris.normal) > 0f);
        }

        /// <summary>0 in the middle of the iris, 1 on its edge.</summary>
        public static float Share(IrisFit iris, float x, float y)
        {
            y /= iris.halfHeight;
            x /= iris.halfHeight * iris.width * (1f + iris.taper * Mathf.Clamp(y, -1f, 1f));
            return Mathf.Sqrt(x * x + y * y);
        }

        /// <summary>The ring where the paint has ended: further out nothing changes any more. One further than needed, since
        /// from far away the picture's smaller copies blur the paint into what is next to it.</summary>
        static int End(List<Color[]> rings)
        {
            int best = rings.Count - 1;
            float least = float.MaxValue;
            for (int k = 1; k + 1 < rings.Count; k++)
            {
                // A vein or a lash shadow across the ring does not count.
                float change = rings[k].Select((c, i) => EyeSocket.Distance(c, rings[k + 1][i])).OrderBy(d => d).ElementAt(Around * 9 / 10);
                if (change < SameColour) return k + 1;
                if (change < least) { least = change; best = k; }
            }
            return best;
        }

        /// <summary>Whether a ring crosses from one part of the picture to another.</summary>
        static bool IsCut(Vector2[] ring)
        {
            var steps = ring.Select((p, i) => (ring[(i + 1) % ring.Length] - p).magnitude).OrderBy(d => d).ToList();
            return steps[steps.Count - 1] > 6f * steps[steps.Count / 2] + 0.01f;
        }

        /// <summary>How far the ball comes out between the places the rings were measured at.</summary>
        static float Rough(Seen seen, IrisFit eye, List<Spot[]> rings, int last)
        {
            float most = 0f;
            for (int k = 0; k < last; k++)
                for (int i = 0; i < Around; i++)
                {
                    int next = (i + 1) % Around;
                    float a = rings[k][i].height, b = rings[k][next].height, c = rings[k + 1][i].height, d = rings[k + 1][next].height;
                    void At(float across, float turn, float flat)
                    {
                        if (seen.At(eye, 1f + (k + across) * Step, i + turn, out var s)) most = Mathf.Max(most, s.height - flat);
                    }
                    At(0.5f, 0.5f, (a + b + c + d) * 0.25f);
                    At(0.5f, 0f, (a + c) * 0.5f);
                    if (k > 0) At(0f, 0.5f, (a + b) * 0.5f);   // the first ring is flat, above all of the ball
                }
            return most;
        }

        /// <summary>A point on the ball: which triangle it lies in, and where.</summary>
        public struct Spot
        {
            public int a, b, c;
            public float v, w;
            public float height;           // over the plane the ball is seen in
            public Vector3 point;

            public Vector3 Mix(Vector3 x, Vector3 y, Vector3 z) => x + (y - x) * v + (z - x) * w;
            public Vector2 Mix(Vector2 x, Vector2 y, Vector2 z) => x + (y - x) * v + (z - x) * w;
            public int Nearest => v + w < 0.5f ? a : v > w ? b : c;
        }

        /// <summary>The front of the ball round an iris, seen along a direction.</summary>
        sealed class Seen
        {
            readonly IrisPiece ball;
            readonly Vector3 centre, right, up, normal;
            readonly Vector3[] flat;       // x right, y up, z toward the viewer
            readonly List<int> near = new List<int>();

            /// <param name="far">up to how many times the iris's size it is looked at</param>
            public Seen(IrisPiece ball, Vector3 centre, Vector3 normal, IrisFit iris, float far)
            {
                this.ball = ball; this.centre = centre; this.normal = normal;
                EyeIris.Frame(normal, out right, out up);
                Vector3 x = right, y = up;
                flat = Array.ConvertAll(ball.points, p => new Vector3(Vector3.Dot(p - centre, x), Vector3.Dot(p - centre, y), Vector3.Dot(p - centre, normal)));
                float reach = iris.halfHeight * far * 1.01f * Mathf.Max(1f, iris.width * (1f + Mathf.Abs(iris.taper)));
                var t = ball.triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 a = flat[t[i]], b = flat[t[i + 1]], c = flat[t[i + 2]], low = Vector3.Min(a, Vector3.Min(b, c)), high = Vector3.Max(a, Vector3.Max(b, c));
                    if (low.x < reach && low.y < reach && high.x > -reach && high.y > -reach) near.Add(i);
                }
            }

            /// <summary>The ball under the iris's edge times <paramref name="at"/>, or null where it does not reach that far.</summary>
            public Spot[] Ring(IrisFit iris, float at)
            {
                var ring = new Spot[Around];
                for (int i = 0; i < Around; i++) if (!At(iris, at, i, out ring[i])) return null;
                return ring;
            }

            public bool At(IrisFit iris, float at, float corner, out Spot spot)
            {
                float turn = corner * 2f * Mathf.PI / Around, y = Mathf.Sin(turn), x = Mathf.Cos(turn) * iris.width * (1f + iris.taper * y);
                return Hit(x * iris.halfHeight * at, y * iris.halfHeight * at, out spot);
            }

            /// <summary>The highest place of the ball inside the iris's edge times <paramref name="at"/>.</summary>
            public float Top(IrisFit iris, float at, Spot[] rim)
            {
                float top = rim.Max(s => s.height);
                foreach (var p in flat) if (p.z > top && Share(iris, p.x, p.y) < at) top = p.z;
                return top;
            }

            bool Hit(float x, float y, out Spot spot)
            {
                spot = new Spot { height = float.MinValue };
                var t = ball.triangles;
                foreach (int i in near)
                {
                    Vector3 a = flat[t[i]], b = flat[t[i + 1]], c = flat[t[i + 2]];
                    double area = (double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x);
                    if (area == 0.0) continue;
                    double v = ((double)(x - a.x) * (c.y - a.y) - (double)(y - a.y) * (c.x - a.x)) / area;
                    double w = ((double)(b.x - a.x) * (y - a.y) - (double)(b.y - a.y) * (x - a.x)) / area;
                    if (v < -1e-4 || w < -1e-4 || v + w > 1.0001) continue;
                    float height = (float)(a.z + v * (b.z - a.z) + w * (c.z - a.z));
                    if (height <= spot.height) continue;
                    spot = new Spot { a = t[i], b = t[i + 1], c = t[i + 2], v = (float)v, w = (float)w, height = height };
                }
                if (spot.height == float.MinValue) return false;
                spot.point = centre + right * x + up * y + normal * spot.height;
                return true;
            }
        }
    }
}
