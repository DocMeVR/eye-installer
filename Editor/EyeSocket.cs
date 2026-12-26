using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>The skin round an eyeball. Axes as in <see cref="IrisPiece"/>, with the eye bone as the origin.</summary>
    internal sealed class SocketSkin
    {
        public Vector3[] points, normals;
        public int[] triangles;            // indices into points
    }

    /// <summary>How the skin runs into the eye: rings of vertices, counted from its open edge behind the lids.</summary>
    internal sealed class SocketLids
    {
        public int[] place;                // per point, the first point at the same spot
        public int[] ring;                 // per point, -1 when it is further out than the last ring
        public int[] rim;                  // the open edge, in order
        public float[] opening;            // per ring, the area it leaves open seen from the front
        public int edge;                   // the ring that is the edge of the lids
        public int size;                   // how many points the piece of skin has here
    }

    /// <summary>How far the avatar turns its eyes, in degrees.</summary>
    internal struct EyeLook
    {
        public float outward, inward, up, down;
        public static readonly EyeLook Usual = new EyeLook { outward = 12f, inward = 10f, up = 5f, down = 5f };
    }

    /// <summary>A white socket: the lids' inner skin lined, and a flat floor behind the new eye.</summary>
    internal sealed class SocketShape
    {
        public Vector3[] points;
        public int[] follows;              // the skin point a socket point moves with, -1 for the floor, which moves with the whole rim
        public int[] triangles;
        public Vector3 floorNormal;
        public float floorDepth;           // of the floor's plane along its normal
    }

    /// <summary>
    /// Plain geometry for avatars whose irises are painted on eyeballs: finds the lids round the ball, reads the painted
    /// iris off its picture, and builds the socket a flat eye needs. All lengths are relative to the ball's radius.
    /// </summary>
    internal static class EyeSocket
    {
        const float Reach = 1.5f;          // skin further from the bone than this many radii does not belong to the eye
        const float Margin = 0.045f;       // between the new eye's rim and the ball the lids slide over
        const float Gap = 0.027f;          // between the new eye and the floor wherever it looks
        const float Lift = 0.018f;         // of the lining off the skin
        const float Inset = 0.08f;         // of the floor's rim inside the open edge
        const int MaxRings = 16;

        /// <summary>The radius of the ball round the eye bone.</summary>
        public static float Radius(IEnumerable<Vector3> ball)
        {
            var far = ball.Select(p => p.magnitude).OrderBy(d => d).ToList();
            return far.Count == 0 ? 0f : far[(int)(far.Count * 0.9f)];
        }

        // ---- the lids

        /// <summary>The rings of skin round the eye, or null when the skin has no open edge there.</summary>
        public static SocketLids Lids(SocketSkin skin, float radius)
        {
            var place = Weld(skin.points, radius * 5e-4f);
            var uses = new Dictionary<(int, int), int>();
            var links = new Dictionary<int, HashSet<int>>();
            var t = skin.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = place[t[i + k]], b = place[t[i + (k + 1) % 3]];
                    if (a == b) continue;
                    var side = a < b ? (a, b) : (b, a);
                    uses[side] = uses.TryGetValue(side, out int n) ? n + 1 : 1;
                    Link(links, a, b);
                }

            bool Near(int i) => skin.points[i].magnitude < Reach * radius;
            var open = new Dictionary<int, HashSet<int>>();
            foreach (var side in uses)
                if (side.Value == 1 && Near(side.Key.Item1) && Near(side.Key.Item2)) Link(open, side.Key.Item1, side.Key.Item2);

            // Lashes and lid lines can be closed loops round the eye too: the skin is the largest piece.
            SocketLids best = null;
            foreach (var loop in Loops(open))
            {
                if (Math.Abs(Winding(loop.Select(i => skin.points[i]))) != 1) continue;
                int size = Spread(links, loop, int.MaxValue).Count;
                if (best == null || size > best.size) best = new SocketLids { place = place, rim = loop.ToArray(), size = size };
            }
            if (best == null) return null;

            var rings = Spread(links, best.rim, MaxRings);
            var opening = new List<float>();
            for (int k = 0; k <= MaxRings; k++)
            {
                var ring = rings.Where(r => r.Value == k).Select(r => r.Key).ToList();
                if (ring.Count < 6 || !ring.All(Near)) break;
                opening.Add(Opening(ring.Select(i => skin.points[i])));
            }
            if (opening.Count == 0) return null;
            best.opening = opening.ToArray();
            best.edge = Edge(opening);
            best.ring = place.Select(p => rings.TryGetValue(p, out int k) && k < opening.Count ? k : -1).ToArray();
            return best;
        }

        /// <summary>The skin folds round the lid's edge, so the opening is smallest there. A thick lid has more than one ring
        /// that small, and the white starts at the innermost.</summary>
        internal static int Edge(List<float> opening)
        {
            float least = opening.Min();
            return opening.FindIndex(o => o <= least * 1.1f);
        }

        static void Link(Dictionary<int, HashSet<int>> links, int a, int b)
        {
            if (!links.TryGetValue(a, out var of)) links[a] = of = new HashSet<int>();
            of.Add(b);
            if (!links.TryGetValue(b, out of)) links[b] = of = new HashSet<int>();
            of.Add(a);
        }

        static int[] Weld(Vector3[] points, float size)
        {
            var first = new Dictionary<(long, long, long), int>();
            var place = new int[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 p = points[i] / size;
                var cell = ((long)Math.Round(p.x), (long)Math.Round(p.y), (long)Math.Round(p.z));
                if (!first.TryGetValue(cell, out place[i])) first[cell] = place[i] = i;
            }
            return place;
        }

        static IEnumerable<List<int>> Loops(Dictionary<int, HashSet<int>> open)
        {
            var left = new HashSet<int>(open.Keys);
            while (left.Count > 0)
            {
                int start = left.First(), at = start, from = -1;
                var loop = new List<int>();
                while (left.Remove(at))
                {
                    loop.Add(at);
                    int next = open[at].FirstOrDefault(n => n != from && left.Contains(n), -1);
                    if (next < 0) break;
                    from = at;
                    at = next;
                }
                if (loop.Count > 5 && open[loop[loop.Count - 1]].Contains(start)) yield return loop;
            }
        }

        static int FirstOrDefault(this HashSet<int> set, Func<int, bool> fits, int none)
        {
            foreach (int i in set) if (fits(i)) return i;
            return none;
        }

        static Dictionary<int, int> Spread(Dictionary<int, HashSet<int>> links, IEnumerable<int> from, int most)
        {
            var steps = from.ToDictionary(i => i, i => 0);
            var next = new Queue<int>(steps.Keys);
            while (next.Count > 0)
            {
                int at = next.Dequeue(), step = steps[at] + 1;
                if (step > most) continue;
                foreach (int n in links[at]) if (!steps.ContainsKey(n)) { steps[n] = step; next.Enqueue(n); }
            }
            return steps;
        }

        /// <summary>How often a closed line runs round the view axis.</summary>
        static int Winding(IEnumerable<Vector3> line)
        {
            var p = line.ToList();
            double sum = 0.0;
            for (int i = 0; i < p.Count; i++)
            {
                Vector2 a = p[i], b = p[(i + 1) % p.Count];
                sum += Math.Atan2((double)a.x * b.y - (double)a.y * b.x, (double)a.x * b.x + (double)a.y * b.y);
            }
            return (int)Math.Round(sum / (2.0 * Math.PI));
        }

        static float Opening(IEnumerable<Vector3> ring)
        {
            var points = Around(ring);
            float area = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 a = points[i] - points[0], b = points[(i + 1) % points.Count] - points[0];
                area += (a.x * b.y - a.y * b.x) * 0.5f;
            }
            return area;
        }

        /// <summary>Points of a ring in the order they come round its middle, seen from the front.</summary>
        static List<Vector3> Around(IEnumerable<Vector3> ring)
        {
            var points = ring.ToList();
            Vector3 middle = Vector3.zero;
            foreach (var p in points) middle += p / points.Count;
            return points.OrderBy(p => Math.Atan2(p.y - middle.y, p.x - middle.x)).ToList();
        }

        public static List<Vector3> InOrder(SocketLids lids, int ring, Vector3[] points) =>
            Around(Enumerable.Range(0, points.Length).Where(i => lids.ring[i] == ring && lids.place[i] == i).Select(i => points[i]));

        // ---- the painted iris

        /// <summary>What the ball's picture shows: the iris, null when none stands out, and a spot of the plain white round it.</summary>
        public static IrisFit Painted(IrisPiece ball, Vector2[] uv, Func<Vector2, Color> picture, float radius, float apart, out Vector2 white)
        {
            white = uv.Length > 0 ? uv[0] : Vector2.zero;
            if (picture == null) return null;
            const int N = 128;
            float cell = 2f * radius / N;
            var at = new Vector3[N * N];
            var spot = new Vector2[N * N];
            var seen = new bool[N * N];
            var t = ball.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int ia = t[i], ib = t[i + 1], ic = t[i + 2];
                if (ball.facing[ia] + ball.facing[ib] + ball.facing[ic] < 0.6f) continue;
                Vector3 a = ball.points[ia], b = ball.points[ib], c = ball.points[ic];
                double area = (double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x);
                if (area == 0.0) continue;
                int Cell(float v) => (int)Math.Floor((v + radius) / cell);
                for (int y = Math.Max(0, Cell(Math.Min(a.y, Math.Min(b.y, c.y)))); y <= Math.Min(N - 1, Cell(Math.Max(a.y, Math.Max(b.y, c.y)))); y++)
                    for (int x = Math.Max(0, Cell(Math.Min(a.x, Math.Min(b.x, c.x)))); x <= Math.Min(N - 1, Cell(Math.Max(a.x, Math.Max(b.x, c.x)))); x++)
                    {
                        float px = (x + 0.5f) * cell - radius, py = (y + 0.5f) * cell - radius;
                        float v = (float)(((double)(px - a.x) * (c.y - a.y) - (double)(py - a.y) * (c.x - a.x)) / area);
                        float w = (float)(((double)(b.x - a.x) * (py - a.y) - (double)(b.y - a.y) * (px - a.x)) / area);
                        if (v < 0f || w < 0f || v + w > 1f) continue;
                        var p = a + (b - a) * v + (c - a) * w;
                        int k = y * N + x;
                        if (seen[k] && at[k].z >= p.z) continue;
                        seen[k] = true;
                        at[k] = p;
                        spot[k] = uv[ia] + (uv[ib] - uv[ia]) * v + (uv[ic] - uv[ia]) * w;
                    }
            }

            var colour = new Color[N * N];
            for (int k = 0; k < colour.Length; k++) if (seen[k]) colour[k] = picture(spot[k]);

            // The colour most of the outer part has is the white of the eye.
            float Out(int k) => ((Vector2)at[k]).magnitude / radius;
            var outer = Enumerable.Range(0, N * N).Where(k => seen[k] && Out(k) > 0.6f && Out(k) < 0.95f).ToList();
            if (outer.Count == 0) return null;
            white = spot[outer[0]];
            var common = outer.GroupBy(k => ((int)(colour[k].r * 7.99f), (int)(colour[k].g * 7.99f), (int)(colour[k].b * 7.99f))).OrderByDescending(g => g.Count()).First();
            Color plain = Color.clear;
            foreach (int k in common) plain += colour[k] / common.Count();

            var isPlain = new bool[N * N];
            for (int k = 0; k < colour.Length; k++) isPlain[k] = seen[k] && Plain(colour[k], plain);

            // The white is taken where it is brightest and nothing else is near.
            float brightest = -1f;
            for (int y = 3; y < N - 3; y++)
                for (int x = 3; x < N - 3; x++)
                {
                    float least = float.MaxValue;
                    for (int j = -3; j <= 3 && least >= 0f; j++)
                        for (int i = -3; i <= 3; i++)
                        {
                            int k = (y + j) * N + x + i;
                            least = isPlain[k] ? Math.Min(least, Bright(colour[k])) : -1f;
                            if (least < 0f) break;
                        }
                    if (least > brightest) { brightest = least; white = spot[y * N + x]; }
                }

            // An iris can be as light as the white inside its dark edge, so the white counts only where it reaches in from outside.
            IrisPiece Inside(Func<int, bool> isWhite)
            {
                var around = new bool[N * N];
                var next = new Queue<int>(outer.Where(isWhite));
                foreach (int k in next) around[k] = true;
                while (next.Count > 0)
                {
                    int from = next.Dequeue();
                    foreach (int k in Beside(N, from)) if (!around[k] && isWhite(k)) { around[k] = true; next.Enqueue(k); }
                }

                var iris = Largest(N, k => seen[k] && !around[k], group => group.Average(k => at[k].x) is float mx && group.Average(k => at[k].y) is float my
                                                                             && mx * mx + my * my < 0.36f * radius * radius);
                if (iris == null) return null;
                var points = iris.Select(k => at[k]).ToArray();
                EyeIris.Bounds(points, out var low, out var high);
                float across = Math.Max(high.x - low.x, high.y - low.y);
                if (across < 0.3f * radius || across > 1.7f * radius) return null;
                return new IrisPiece { renderer = ball.renderer, material = ball.material, vertices = ball.vertices, points = points, triangles = new int[0], facing = new float[0] };
            }

            var piece = Inside(k => isPlain[k]);
            var fit = piece != null ? EyeIris.Measure(piece, apart) : null;
            // The light lower part of an iris can pass for white in a shadow. The white without shadows leaves it whole.
            if (fit == null && Inside(k => seen[k] && Distance(colour[k], plain) < Same) is IrisPiece whole) fit = EyeIris.Measure(whole, apart);
            if (fit != null || piece == null) return fit;
            Vector3 middle = Vector3.zero;
            foreach (var p in piece.points) middle += p;
            int count = piece.points.Length;
            return new IrisFit { piece = piece, centre = middle / count, normal = Vector3.forward, halfHeight = (float)Math.Sqrt(count * cell * cell / Math.PI), width = 1f };
        }

        static float Bright(Color c) => Math.Max(c.r, Math.Max(c.g, c.b));

        /// <summary>The same colour, or the same colour in a painted shadow.</summary>
        static bool Plain(Color c, Color plain)
        {
            if (Distance(c, plain) < Same) return true;
            float shade = Bright(c) / Math.Max(Bright(plain), 1e-3f);
            return shade > 0.6f && shade < 1.2f && Distance(c, plain * shade) < 0.12f;
        }

        const float Same = 0.15f;   // colours closer than this count as one

        internal static float Distance(Color a, Color b) => (float)Math.Sqrt((a.r - b.r) * (a.r - b.r) + (a.g - b.g) * (a.g - b.g) + (a.b - b.b) * (a.b - b.b));

        static IEnumerable<int> Beside(int n, int k)
        {
            int x = k % n, y = k / n;
            if (x > 0) yield return k - 1;
            if (x < n - 1) yield return k + 1;
            if (y > 0) yield return k - n;
            if (y < n - 1) yield return k + n;
        }

        static List<int> Largest(int n, Func<int, bool> part, Func<List<int>, bool> fits)
        {
            var done = new bool[n * n];
            List<int> best = null;
            for (int start = 0; start < n * n; start++)
            {
                if (done[start] || !part(start)) continue;
                var group = new List<int> { start };
                done[start] = true;
                for (int i = 0; i < group.Count; i++)
                    foreach (int o in Beside(n, group[i])) if (!done[o] && part(o)) { done[o] = true; group.Add(o); }
                if ((best == null || group.Count > best.Count) && fits(group)) best = group;
            }
            return best;
        }

        /// <summary>Moves a painted iris to where a flat eye of that size fits inside the ball, square to the line from the bone.</summary>
        /// <param name="size">how much bigger than the painted iris the eye is to be</param>
        public static void Flatten(IrisFit iris, float radius, float size)
        {
            float room = radius * (1f - Margin);
            iris.halfHeight = Math.Min(iris.halfHeight, room * 0.8f / size);
            iris.normal = iris.centre / iris.centre.magnitude;
            iris.centre = iris.normal * (float)Math.Sqrt(room * room - iris.halfHeight * iris.halfHeight * size * size);
        }

        // ---- the socket

        /// <param name="edge">the ring that is the edge of the lids; the skin inside it gets the lining</param>
        /// <param name="mirrored">the axes are left for right, as for one of two eyes</param>
        public static SocketShape Build(SocketSkin skin, SocketLids lids, int edge, float radius, IrisFit eye, float size, EyeLook look, bool mirrored)
        {
            var points = new List<Vector3>();
            var follows = new List<int>();
            var triangles = new List<int>();
            int Add(Vector3 p, int source) { points.Add(p); follows.Add(source); return points.Count - 1; }

            var lined = new Dictionary<int, int>();
            int Lining(int i)
            {
                i = lids.place[i];
                if (lined.TryGetValue(i, out int own)) return own;
                return lined[i] = Add(skin.points[i] + skin.normals[i] * (lids.ring[i] < edge ? Lift * radius : 0f), i);
            }
            var t = skin.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int a = lids.ring[t[i]], b = lids.ring[t[i + 1]], c = lids.ring[t[i + 2]];
                if (a < 0 || b < 0 || c < 0 || a > edge || b > edge || c > edge || (a == edge && b == edge && c == edge)) continue;
                for (int k = 0; k < 3; k++) triangles.Add(Lining(t[i + k]));
            }

            var shape = new SocketShape();
            Floor(eye, size, look, radius, out shape.floorNormal, out shape.floorDepth);
            Vector3 n = shape.floorNormal, foot = n * shape.floorDepth;
            float room = radius * (1f - Margin - 0.01f);

            Vector2 middle = Vector2.zero;
            foreach (int i in lids.rim) middle += (Vector2)skin.points[i];
            middle /= lids.rim.Length;

            // The floor stands under the open edge and never leaves the ball, or it would come out of the head.
            var floor = lids.rim.Select(i =>
            {
                Vector2 o = middle + ((Vector2)skin.points[i] - middle) * (1f - Inset);
                var p = new Vector3(o.x, o.y, (shape.floorDepth - n.x * o.x - n.y * o.y) / n.z);
                if (p.magnitude <= room) return p;
                Vector3 side = p - foot;
                return foot + side * ((float)Math.Sqrt(Math.Max(0f, room * room - shape.floorDepth * shape.floorDepth)) / side.magnitude);
            }).ToArray();
            var centre = Vector3.zero;
            foreach (var p in floor) centre += p;
            centre /= floor.Length;

            int hub = Add(centre, -1), first = points.Count;
            foreach (var p in floor) Add(p, -1);
            var rim = lids.rim.Select(Lining).ToArray();
            int count = rim.Length;
            var made = new List<int>();
            float front = 0f;
            for (int k = 0; k < count; k++)
            {
                int next = (k + 1) % count;
                front += Vector3.Cross(floor[k] - centre, floor[next] - centre).z;
                made.AddRange(new[] { hub, first + k, first + next, first + k, rim[k], rim[next], first + k, rim[next], first + next });
            }
            if (front < 0f != mirrored)
                for (int k = 0; k < made.Count; k += 3) (made[k + 1], made[k + 2]) = (made[k + 2], made[k + 1]);
            triangles.AddRange(made);

            shape.points = points.ToArray();
            shape.follows = follows.ToArray();
            shape.triangles = triangles.ToArray();
            return shape;
        }

        /// <summary>The plane that stays behind the eye wherever it looks, and is as near to it as that allows.</summary>
        static void Floor(IrisFit eye, float size, EyeLook look, float radius, out Vector3 normal, out float depth)
        {
            Vector3 right = Vector3.Cross(Vector3.up, eye.normal).normalized, up = Vector3.Cross(eye.normal, right);
            var disc = new List<Vector3> { eye.centre };
            for (int k = 0; k < 24; k++)
            {
                float turn = k * Mathf.PI / 12f;
                disc.Add(eye.centre + (right * Mathf.Cos(turn) + up * Mathf.Sin(turn)) * (eye.halfHeight * size));
            }
            var reach = new List<Vector3>();
            foreach (float x in new[] { -look.inward, 0f, look.outward })
                foreach (float y in new[] { -look.down, 0f, look.up })
                    foreach (var p in disc) reach.Add(Turned(p, x, y));

            normal = Vector3.forward;
            depth = 0f;
            float best = float.MaxValue;
            float outward = 7.5f, upward = 0f;
            foreach (var (span, step) in new[] { (22.5f, 2.5f), (2.5f, 0.5f) })   // there is one lowest place, so a rough search leads to it
            {
                float fromYaw = outward - span, fromPitch = upward - span;
                int steps = (int)Math.Round(2f * span / step);
                for (int i = 0; i <= steps; i++)
                    for (int k = 0; k <= steps; k++)
                    {
                        float yaw = fromYaw + i * step, pitch = fromPitch + k * step, d = float.MaxValue;
                        var n = Turned(Vector3.forward, yaw, pitch);
                        foreach (var p in reach) d = Math.Min(d, Vector3.Dot(n, p));
                        d -= Gap * radius;
                        float behind = Vector3.Dot(n, eye.centre) - d;   // the disc is even, so its middle speaks for all of it
                        if (behind < best) { best = behind; normal = n; depth = d; outward = yaw; upward = pitch; }
                    }
            }
        }

        /// <summary>Whether a piece is a highlight on the painted iris. It lies on the ball like a sticker, while lashes stand off
        /// it: up to 0.97 of the radius against 1.06 and more on the avatar measured.</summary>
        public static bool IsHighlight(Vector3[] piece, float radius, IrisFit iris)
        {
            if (iris == null) return false;
            EyeIris.Bounds(piece, out var low, out var high);
            Vector3 size = high - low, middle = (low + high) * 0.5f;
            float large = Math.Max(size.x, size.y), near = piece.Min(p => p.magnitude), far = piece.Max(p => p.magnitude);
            return large < 1.6f * iris.halfHeight && far < 1.03f * radius && near > 0.9f * radius && far - near < 0.05f * radius
                && (middle * (iris.centre.magnitude / Math.Max(middle.magnitude, 1e-30f)) - iris.centre).magnitude < iris.halfHeight;
        }

        /// <summary>Whether a piece that turns with the eye shows in front of the floor wherever the eye looks.</summary>
        public static bool ComesOut(Vector3[] piece, SocketShape socket, EyeLook look)
        {
            foreach (float x in new[] { -look.inward, 0f, look.outward })
                foreach (float y in new[] { -look.down, 0f, look.up })
                    foreach (var p in piece) if (Vector3.Dot(socket.floorNormal, Turned(p, x, y)) > socket.floorDepth) return true;
            return false;
        }

        /// <summary>A point of the eye after it looks this many degrees outward and up.</summary>
        internal static Vector3 Turned(Vector3 v, float outward, float up)
        {
            float y = outward * Mathf.Deg2Rad, p = up * Mathf.Deg2Rad;
            float h = v.y * Mathf.Cos(p) + v.z * Mathf.Sin(p), z = v.z * Mathf.Cos(p) - v.y * Mathf.Sin(p);
            return new Vector3(v.x * Mathf.Cos(y) + z * Mathf.Sin(y), h, z * Mathf.Cos(y) - v.x * Mathf.Sin(y));
        }
    }
}
