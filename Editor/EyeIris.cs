using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>One connected piece of a mesh near an eye. Axes: x away from the nose, y up, z out of the face.</summary>
    internal sealed class IrisPiece
    {
        public SkinnedMeshRenderer renderer;
        public int[] vertices;             // where the points sit in the mesh
        public Material material;
        public bool drawn = true;          // has a material
        public Vector3[] points;
        public int[] triangles;            // indices into points
        public float[] facing;             // per point, how much its normal looks out of the face
    }

    /// <summary>An iris and the oval the DocMe eye shaders draw for it.</summary>
    internal sealed class IrisFit
    {
        public IrisPiece piece;
        public Vector3 centre, normal;
        public float halfHeight;
        public float width;                // the shaders' Aspect Ratio
        public float taper;                // the shaders' Egg Taper
        public float off;                  // typical distance from the real edge, as a share of halfHeight
    }

    /// <summary>
    /// Finds the iris among the mesh pieces round an eye bone by its shape: the front-most piece whose edge is the oval
    /// the eye shaders can draw. All sizes are relative to the distance between the eyes, so tall and small avatars work alike.
    /// </summary>
    internal static class EyeIris
    {
        const int EdgePoints = 48;
        const double MaxOff = 0.02;        // an edge further off than 2 % is no oval
        const float MaxCover = 0.8f;       // hidden behind a bigger piece: a spare behind a painted eyeball

        static readonly double[] Low = { 0.6, -0.3, -25.0 }, High = { 1.2, 0.3, 25.0 };   // width, taper, tilt in the shaders

        /// <summary>The iris, or null. With <paramref name="clicked"/> it is the biggest clicked piece with such an edge.</summary>
        public static IrisFit Find(IReadOnlyList<IrisPiece> pieces, Vector3 bone, float apart, IReadOnlyList<IrisPiece> clicked = null)
        {
            var found = new List<IrisFit>();
            foreach (var piece in clicked ?? pieces)
                if ((clicked != null ? piece.points.Length >= 8 : CouldBeIris(piece, bone, apart)) && !IsBall(piece, apart) && Measure(piece, apart) is IrisFit fit) found.Add(fit);
            if (clicked != null) return found.OrderByDescending(f => f.halfHeight).FirstOrDefault();
            return found.OrderByDescending(f => f.centre.z).FirstOrDefault(f => Cover(pieces, f, apart) < MaxCover);
        }

        /// <summary>Whether the new eye takes the place of a piece: the iris itself, and the pupil and highlights on it.</summary>
        public static bool Replaces(IrisPiece piece, IrisFit iris)
        {
            if (piece == iris.piece) return true;
            Bounds(piece.points, out var low, out var high);
            Vector3 size = high - low, away = (low + high) * 0.5f - iris.centre;
            float height = iris.halfHeight * 2f, large = Mathf.Max(size.x, size.y), small = Mathf.Min(size.x, size.y);
            if (large > 4f * small || large > 0.8f * height) return false;
            // Highlights lie flat on the iris, lashes and lids stand in front of it: at least 0.074 on the avatars measured,
            // where no highlight outside the middle came past 0.064.
            float at = new Vector2(away.x / iris.width, away.y).magnitude / iris.halfHeight, front = Vector3.Dot(away, iris.normal) / height;
            return at < 1f && front > -0.25f && front < (at < 0.45f ? 0.15f : 0.07f);
        }

        /// <summary>An eyeball: a big piece round the eye bone that bulges out of the face like a ball.</summary>
        public static bool IsBall(IrisPiece piece, float apart)
        {
            if (!piece.drawn || piece.points.Length < 20) return false;
            Bounds(piece.points, out var low, out var high);
            Vector3 size = high - low;
            float across = Mathf.Max(size.x, size.y);
            if (across < 0.25f * apart || ((Vector2)(low + high)).magnitude > 0.9f * apart || FrontShare(piece) < 0.4f) return false;

            if (FitsSphere(piece.points, apart, 0.05f, 0.8f, out var centre, out float radius)) return true;

            // A deep hollow for the iris pulls the sphere out of place, so the rest of the ball has to tell: what lies well
            // inside the sphere goes, step by step.
            var rest = piece.points;
            for (int round = 0; round < 8; round++)
            {
                Vector3 c = centre;
                float r = radius;
                var outer = System.Array.FindAll(rest, p => p.z <= c.z || (p - c).magnitude >= Hollow * r);
                if (outer.Length == rest.Length) break;
                if (outer.Length < 20 || outer.Length < 0.4f * piece.points.Length) return false;
                rest = outer;
                FitsSphere(rest, apart, 0f, 0f, out centre, out radius);
            }
            if (!FitsSphere(rest, apart, 0.02f, 0.6f, out centre, out radius)) return false;
            // A flat ring lies on many spheres, a ball has depth.
            Vector3 middle = Vector3.zero;
            foreach (var p in rest) middle += p / rest.Length;
            Vector3 thin = PlaneNormal(rest, middle);
            if (rest.Max(p => Vector3.Dot(p, thin)) - rest.Min(p => Vector3.Dot(p, thin)) < 0.4f * radius) return false;
            foreach (var p in piece.points)
            {
                Vector3 from = p - centre;
                if (from.magnitude < Hollow * radius && (from.z < 0f || ((Vector2)from).magnitude > 0.85f * radius)) return false;
            }
            return true;
        }

        const float Hollow = 0.97f;        // a point this far from the ball's middle, in radii, is in a hollow

        /// <summary>The sphere through the points, least squares: p·p = 2 centre·p + (radius² - centre²). True when they lie
        /// on a wide enough part of its front.</summary>
        static bool FitsSphere(Vector3[] points, float apart, float off, float front, out Vector3 centre, out float radius)
        {
            var m = new double[4, 5];
            foreach (var point in points)
            {
                Vector3 p = point / apart;
                var row = new[] { 2.0 * p.x, 2.0 * p.y, 2.0 * p.z, 1.0, p.sqrMagnitude };
                for (int i = 0; i < 4; i++) for (int j = 0; j < 5; j++) m[i, j] += row[i] * row[j];
            }
            var sphere = Solve(m);
            Vector3 c = new Vector3((float)sphere[0], (float)sphere[1], (float)sphere[2]) * apart;
            float r = Mathf.Sqrt(Mathf.Max(0f, (float)sphere[3] * apart * apart + c.sqrMagnitude));
            centre = c;
            radius = r;
            Bounds(points, out var low, out var high);
            if (r <= 0f || Mathf.Max(high.x - low.x, high.y - low.y) < 1.3f * r || high.z - c.z < front * r) return false;
            return points.Average(p => Mathf.Abs((p - c).magnitude / r - 1f)) < off;
        }

        static bool CouldBeIris(IrisPiece piece, Vector3 bone, float apart)
        {
            if (!piece.drawn || piece.points.Length < 8) return false;
            Bounds(piece.points, out var low, out var high);
            Vector3 size = high - low, middle = (low + high) * 0.5f;
            float across = Mathf.Max(size.x, size.y);
            return across > 0.18f * apart && across < 0.85f * apart
                && ((Vector2)(middle - bone)).magnitude <= 0.45f * apart
                && size.x > 0.5f * size.y && size.x < 1.6f * size.y
                && FrontShare(piece) >= 0.4f;
        }

        /// <summary>How much of the surface is drawn toward a viewer in front, so a closed lens counts like a flat disc.</summary>
        static float FrontShare(IrisPiece piece)
        {
            float front = 0f, all = 0f;
            var t = piece.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = piece.points[t[i]];
                float area = Vector3.Cross(piece.points[t[i + 1]] - a, piece.points[t[i + 2]] - a).magnitude;
                all += area;
                if (piece.facing[t[i]] + piece.facing[t[i + 1]] + piece.facing[t[i + 2]] > 0.9f) front += area;
            }
            return all > 0f ? front / all : 0f;
        }

        internal static IrisFit Measure(IrisPiece piece, float apart)
        {
            var points = piece.points;
            Vector3 normal = Vector3.forward, middle = Vector3.zero;
            foreach (var p in points) middle += p;
            middle /= points.Length;

            // The plane the edge lies in. The edge depends on the plane, so three rounds.
            for (int round = 0; round < 3; round++)
            {
                Frame(normal, out var x, out var y);
                var edge = EvenHull(Flatten(points, middle, x, y));
                if (edge == null) return null;
                var corners = edge.Select(e => Nearest(points, middle, x, y, e)).ToArray();
                Vector3 centre = Vector3.zero;
                foreach (var c in corners) centre += c;
                centre /= corners.Length;
                normal = PlaneNormal(corners, centre);
                if (normal.z < 0.6f) return null;
                if (round == 2) middle = centre;
            }

            Frame(normal, out var right, out var up);
            var outline = EvenHull(Flatten(points, middle, right, up));
            if (outline == null) return null;

            Fit(outline, true, apart, out double off);
            if (off >= MaxOff) return null;
            // The values come from a fit without tilt: it is under 1 mm off, and a tilted eye needs a mirrored material.
            var oval = Fit(outline, false, apart, out off);
            return new IrisFit
            {
                piece = piece,
                centre = middle + right * (float)oval[0] + up * (float)oval[1],
                normal = normal,
                halfHeight = (float)oval[2], width = (float)oval[3], taper = (float)oval[4], off = (float)off
            };
        }

        /// <summary>The share of the iris that one bigger piece of the same mesh hides from the front.</summary>
        static float Cover(IReadOnlyList<IrisPiece> pieces, IrisFit fit, float apart)
        {
            Frame(fit.normal, out var right, out var up);
            var samples = new List<Vector3>();
            foreach (float ring in new[] { 0.15f, 0.4f, 0.65f, 0.85f })
                for (int i = 0; i < 24; i++)
                {
                    float turn = i * Mathf.PI / 12f, y = Mathf.Sin(turn), x = Mathf.Cos(turn) * fit.width * (1f + fit.taper * y);
                    samples.Add(fit.centre + (right * x + up * y) * (fit.halfHeight * ring));
                }

            Bounds(fit.piece.points, out var low, out var high);
            float size = Mathf.Max(high.x - low.x, high.y - low.y), best = 0f;
            foreach (var other in pieces)
            {
                if (other == fit.piece || other.renderer != fit.piece.renderer || !other.drawn) continue;
                Bounds(other.points, out low, out high);
                if (Mathf.Max(high.x - low.x, high.y - low.y) < size * 1.05f) continue;
                best = Mathf.Max(best, samples.Count(s => InFront(other, s, apart * 0.0016f)) / (float)samples.Count);
            }
            return best;
        }

        static bool InFront(IrisPiece piece, Vector3 point, float gap)
        {
            var t = piece.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = piece.points[t[i]], ab = piece.points[t[i + 1]] - a, ac = piece.points[t[i + 2]] - a, w = point - a;
                double area = (double)ab.x * ac.y - (double)ab.y * ac.x;
                if (area == 0.0) continue;
                double u = ((double)w.x * ac.y - (double)w.y * ac.x) / area, v = ((double)ab.x * w.y - (double)ab.y * w.x) / area;
                if (u >= 0.0 && v >= 0.0 && u + v <= 1.0 && a.z + u * ab.z + v * ac.z > point.z + gap) return true;
            }
            return false;
        }

        // ---- the oval

        /// <summary>1 on the outline the eye shaders draw. oval: middle x, middle y, half height, width, taper, tilt.</summary>
        static double Radius(double[] oval, Vector2 p)
        {
            double rx = p.x - oval[0], ry = p.y - oval[1], tilt = oval[5] * Math.PI / 180.0;
            double x = rx * Math.Cos(tilt) - ry * Math.Sin(tilt), y = rx * Math.Sin(tilt) + ry * Math.Cos(tilt);
            double width = oval[3] * (1.0 + oval[4] * Math.Max(-1.0, Math.Min(1.0, y / oval[2])));
            x /= Math.Max(width, 0.05);
            return Math.Sqrt(x * x + y * y) / oval[2];
        }

        /// <summary>Damped least squares from three starts, so a tilted iris is not missed.</summary>
        static double[] Fit(Vector2[] edge, bool tilted, float apart, out double off)
        {
            Vector2 low = edge[0], high = edge[0];
            foreach (var p in edge) { low = Vector2.Min(low, p); high = Vector2.Max(high, p); }
            Vector2 size = high - low, middle = (low + high) * 0.5f;
            var step = new[] { size.y * 1e-3, size.y * 1e-3, size.y * 1e-3, 1e-3, 1e-3, 0.05 };

            double[] best = null;
            double bestCost = 0.0;
            foreach (double start in tilted ? new[] { 0.0, 12.0, -12.0 } : new[] { 0.0 })
            {
                var oval = new[] { middle.x, middle.y, size.y / 2.0, Clamp(size.x / size.y, 0.65, 1.15), 0.0, start };
                var error = Errors(oval, edge);
                double cost = Square(error), damp = 1e-3;
                for (int round = 0; round < 40; round++)
                {
                    var slope = new double[6][];
                    for (int i = 0; i < 6; i++)
                    {
                        var moved = (double[])oval.Clone();
                        moved[i] += step[i];
                        slope[i] = Errors(moved, edge).Zip(error, (a, b) => (a - b) / step[i]).ToArray();
                    }
                    var matrix = new double[6, 7];
                    for (int i = 0; i < 6; i++)
                    {
                        for (int j = 0; j < 6; j++) matrix[i, j] = Dot(slope[i], slope[j]);
                        matrix[i, 6] = Dot(slope[i], error);
                    }
                    for (int i = 0; i < 6; i++) matrix[i, i] += damp * (matrix[i, i] + 1e-12);
                    var change = Solve(matrix);

                    var next = (double[])oval.Clone();
                    for (int i = 0; i < 6; i++) next[i] -= change[i];
                    for (int i = 0; i < 3; i++) next[3 + i] = Clamp(next[3 + i], Low[i], High[i]);
                    if (!tilted) next[5] = 0.0;
                    var nextError = Errors(next, edge);
                    double nextCost = Square(nextError);
                    if (nextCost < cost)
                    {
                        bool done = cost - nextCost < 1e-9;
                        oval = next; error = nextError; cost = nextCost; damp *= 0.3;
                        if (done) break;
                    }
                    else if ((damp *= 5.0) > 1e6) break;
                }
                if (best == null || cost < bestCost) { best = oval; bestCost = cost; }
            }

            double sum = 0.0;
            foreach (var p in edge) { double d = Radius(best, p) - 1.0; sum += d * d; }
            off = Math.Sqrt(sum / edge.Length);
            return best;
        }

        // The last two keep an almost round iris from getting an odd taper or tilt.
        static double[] Errors(double[] oval, Vector2[] edge)
        {
            var e = new double[edge.Length + 2];
            for (int i = 0; i < edge.Length; i++) e[i] = Radius(oval, edge[i]) - 1.0;
            double weight = Math.Sqrt(edge.Length);
            e[edge.Length] = 0.004 * oval[4] * weight;
            e[edge.Length + 1] = 0.0002 * oval[5] * weight;
            return e;
        }

        static double Dot(double[] a, double[] b) { double s = 0.0; for (int i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }
        static double Square(double[] a) => Dot(a, a);
        static double Clamp(double v, double low, double high) => Math.Max(low, Math.Min(high, v));

        /// <summary>Gauss with row swaps. The right side is the last column.</summary>
        static double[] Solve(double[,] m)
        {
            int n = m.GetLength(0);
            for (int c = 0; c < n; c++)
            {
                int best = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[best, c])) best = r;
                for (int k = 0; k <= n; k++) (m[c, k], m[best, k]) = (m[best, k], m[c, k]);
                if (Math.Abs(m[c, c]) < 1e-300) continue;
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    double f = m[r, c] / m[c, c];
                    for (int k = c; k <= n; k++) m[r, k] -= f * m[c, k];
                }
            }
            var x = new double[n];
            for (int i = 0; i < n; i++) x[i] = Math.Abs(m[i, i]) < 1e-300 ? 0.0 : m[i, n] / m[i, i];
            return x;
        }

        // ---- the edge

        internal static void Frame(Vector3 normal, out Vector3 right, out Vector3 up)
        {
            right = Vector3.Cross(Vector3.up, normal).normalized;
            up = Vector3.Cross(normal, right);
        }

        static Vector2[] Flatten(Vector3[] points, Vector3 middle, Vector3 right, Vector3 up) =>
            points.Select(p => new Vector2(Vector3.Dot(p - middle, right), Vector3.Dot(p - middle, up))).ToArray();

        static Vector3 Nearest(Vector3[] points, Vector3 middle, Vector3 right, Vector3 up, Vector2 at)
        {
            Vector3 best = points[0];
            float distance = float.MaxValue;
            foreach (var p in points)
            {
                float d = (new Vector2(Vector3.Dot(p - middle, right), Vector3.Dot(p - middle, up)) - at).sqrMagnitude;
                if (d < distance) { distance = d; best = p; }
            }
            return best;
        }

        /// <summary>The outer edge as evenly spaced points, so a side with many vertices does not count more. Null for a sliver.</summary>
        static Vector2[] EvenHull(Vector2[] points)
        {
            var sorted = points.OrderBy(p => p.x).ThenBy(p => p.y).ToList();
            var hull = Half(sorted);
            sorted.Reverse();
            hull.AddRange(Half(sorted));
            if (hull.Count < 8) return null;

            float length = 0f;
            for (int i = 0; i < hull.Count; i++) length += (hull[(i + 1) % hull.Count] - hull[i]).magnitude;
            if (length <= 0f) return null;
            var even = new Vector2[EdgePoints];
            int side = 0;
            float passed = 0f, own = (hull[1] - hull[0]).magnitude;
            for (int i = 0; i < EdgePoints; i++)
            {
                float at = length * i / EdgePoints;
                while (passed + own < at && side < hull.Count - 1)
                {
                    passed += own;
                    side++;
                    own = (hull[(side + 1) % hull.Count] - hull[side]).magnitude;
                }
                even[i] = Vector2.Lerp(hull[side], hull[(side + 1) % hull.Count], own > 0f ? (at - passed) / own : 0f);
            }
            return even;
        }

        static List<Vector2> Half(List<Vector2> sorted)
        {
            var h = new List<Vector2>();
            foreach (var p in sorted)
            {
                while (h.Count > 1)
                {
                    Vector2 a = h[h.Count - 2], b = h[h.Count - 1];
                    if (((double)b.x - a.x) * ((double)p.y - a.y) - ((double)b.y - a.y) * ((double)p.x - a.x) > 0.0) break;
                    h.RemoveAt(h.Count - 1);
                }
                h.Add(p);
            }
            h.RemoveAt(h.Count - 1);
            return h;
        }

        /// <summary>The direction in which the points spread least (Jacobi rotations on their 3 x 3 spread), out of the face.</summary>
        internal static Vector3 PlaneNormal(Vector3[] points, Vector3 centre)
        {
            var a = new double[3, 3];
            foreach (var p in points)
            {
                Vector3 d = p - centre;
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) a[i, j] += (double)d[i] * d[j];
            }
            var v = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 12; sweep++)
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-30) continue;
                        double turn = 0.5 * Math.Atan2(2.0 * a[p, q], a[q, q] - a[p, p]), c = Math.Cos(turn), s = Math.Sin(turn);
                        for (int k = 0; k < 3; k++) (a[k, p], a[k, q]) = (c * a[k, p] - s * a[k, q], s * a[k, p] + c * a[k, q]);
                        for (int k = 0; k < 3; k++) (a[p, k], a[q, k]) = (c * a[p, k] - s * a[q, k], s * a[p, k] + c * a[q, k]);
                        for (int k = 0; k < 3; k++) (v[k, p], v[k, q]) = (c * v[k, p] - s * v[k, q], s * v[k, p] + c * v[k, q]);
                    }
            int least = a[0, 0] < a[1, 1] ? 0 : 1;
            if (a[2, 2] < a[least, least]) least = 2;
            var normal = new Vector3((float)v[0, least], (float)v[1, least], (float)v[2, least]).normalized;
            return normal.z < 0f ? -normal : normal;
        }

        internal static void Bounds(Vector3[] points, out Vector3 low, out Vector3 high)
        {
            low = high = points[0];
            foreach (var p in points) { low = Vector3.Min(low, p); high = Vector3.Max(high, p); }
        }
    }
}
