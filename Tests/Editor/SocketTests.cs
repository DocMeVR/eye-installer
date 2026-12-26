using System.Collections.Generic;
using System.Linq;
using DocMe.HideIslands;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Result = DocMe.EyeInstaller.EyeInstallerCore.InstallResult;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>An eye socket for an avatar whose irises are painted on eyeballs, or a cover over the paint when the balls have
    /// a hollow for the iris. Its lids fold inward round the balls.</summary>
    public class SocketTests
    {
        const float R = 0.018f, IrisOut = 0.1f, IrisUp = -0.08f, IrisHalf = 0.42f;   // the painted iris in shares of the ball's radius
        const int Corners = 24, BallRings = 8;

        // Half width, half height and distance from the bone of each ring of skin, from its open edge outward.
        static readonly Vector3[] Rings = { new Vector3(0.80f, 0.62f, 1f), new Vector3(0.72f, 0.50f, 1f), new Vector3(0.62f, 0.31f, 1.03f), new Vector3(0.66f, 0.33f, 1.08f),
                                            new Vector3(0.80f, 0.50f, 1.14f), new Vector3(0.95f, 0.75f, 1.3f), new Vector3(2.4f, 2.4f, 3.42f) };
        const int LidEdge = 3, NearRings = 6;   // counted from 1; the last one lies on the cheek

        TestAvatar a;
        Material skin, ball;
        readonly Dictionary<string, int> lids = new Dictionary<string, int>(), balls = new Dictionary<string, int>(), shine = new Dictionary<string, int>(), spare = new Dictionary<string, int>(), still = new Dictionary<string, int>(), floating = new Dictionary<string, int>();

        [SetUp] public void SetUp() { a = new TestAvatar(blink: true); Build(); }
        [TearDown] public void TearDown() => a.Dispose();

        static float Side(string label) => label == "L" ? -1f : 1f;
        Vector3 Bone(string label) => a.root.transform.TransformPoint(new Vector3(Side(label) * 0.03f, 1.55f, 0.05f));

        /// <param name="hollow">how deep the balls go in at the iris, in shares of their radius</param>
        /// <param name="shapes">the balls have the blendshapes in <see cref="Shapes"/></param>
        /// <param name="lens">a bigger highlight stands off the balls</param>
        void Build(bool open = true, bool ownMesh = false, bool joined = false, float hollow = 0f, bool highlights = true, bool shapes = false, bool lens = false)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var w = new List<int>();
            var skinTris = new List<int>(); var ballTris = new List<int>();
            var moves = new Dictionary<int, Vector3>();
            var changes = Shapes.ToDictionary(s => s.Key, _ => new Dictionary<int, Vector3>());

            foreach (var label in new[] { "L", "R" })
            {
                float side = Side(label);
                Vector3 at = new Vector3(side * 0.03f, 1.55f, 0.05f);
                int Add(Vector3 p, Vector2 t, int bone) { v.Add(at + new Vector3(p.x * side, p.y, p.z) * R); uv.Add(t); w.Add(bone); return v.Count - 1; }
                void Face(List<int> into, int x, int y, int z) => into.AddRange(side > 0f ? new[] { x, y, z } : new[] { x, z, y });

                lids[label] = v.Count;
                for (int r = 0; r < Rings.Length; r++)
                    for (int i = 0; i < Corners; i++)
                    {
                        float turn = i * 2f * Mathf.PI / Corners;
                        float x = Mathf.Cos(turn) * Rings[r].x, y = Mathf.Sin(turn) * Rings[r].y;
                        int n = Add(new Vector3(x, y, Mathf.Sqrt(Rings[r].z * Rings[r].z - x * x - y * y)), new Vector2(0.02f, 0.02f), 0);
                        if (y > 0.01f && r < 5) moves[n] = new Vector3(0f, -y * (r == 2 || r == 3 ? 1.8f : 0.4f), 0f) * R;
                        if (r == 0) continue;
                        int before = lids[label] + (r - 1) * Corners, now = lids[label] + r * Corners, next = (i + 1) % Corners;
                        Face(skinTris, before + i, now + i, now + next);
                        Face(skinTris, before + i, now + next, before + next);
                    }
                if (!open)
                {
                    int hub = Add(new Vector3(0f, 0f, 0.4f), Vector2.zero, 0);
                    for (int i = 0; i < Corners; i++) Face(skinTris, hub, lids[label] + i, lids[label] + (i + 1) % Corners);
                }

                int eye = side < 0f ? 1 : 2;
                balls[label] = v.Count;
                for (int r = 0; r <= BallRings; r++)
                    for (int i = 0; i < Corners; i++)
                    {
                        float down = Mathf.Max(0.01f, r * Mathf.PI / 2f / BallRings), turn = i * 2f * Mathf.PI / Corners;
                        var p = new Vector3(Mathf.Cos(turn) * Mathf.Sin(down), Mathf.Sin(turn) * Mathf.Sin(down), Mathf.Cos(down));
                        if (hollow > 0f)
                        {
                            if (r < HollowRings) p.z = Rim - hollow * (1f - Mathf.Pow(Mathf.Sin(down) / Mathf.Sin(HollowRings * Mathf.PI / 2f / BallRings), 2f));
                            p = Quaternion.FromToRotation(Vector3.forward, IrisWay) * p;
                        }
                        int own = Add(p, new Vector2(0.5f + p.x * 0.5f, 0.5f + p.y * 0.5f), eye);
                        foreach (var shape in Shapes)
                        {
                            Vector3 move = shape.Value(p, r) - p;
                            changes[shape.Key][own] = new Vector3(move.x * side, move.y, move.z) * R;
                        }
                        if (r == 0) continue;
                        int before = balls[label] + (r - 1) * Corners, now = balls[label] + r * Corners, next = (i + 1) % Corners;
                        Face(ballTris, before + i, now + i, now + next);
                        Face(ballTris, before + i, now + next, before + next);
                    }

                // A highlight in front of the ball, and a picture the creator keeps inside the head.
                int Sheet(float z, float half, int bone, float y = 0f)
                {
                    int first = Add(new Vector3(-half, y - half, z), Vector2.zero, bone);
                    Add(new Vector3(half, y - half, z), Vector2.zero, bone); Add(new Vector3(half, y + half, z), Vector2.zero, bone); Add(new Vector3(-half, y + half, z), Vector2.zero, bone);
                    Face(ballTris, first, first + 1, first + 2); Face(ballTris, first, first + 2, first + 3);
                    return first;
                }
                if (!highlights) continue;
                shine[label] = Sheet(1.03f, 0.08f, eye);
                spare[label] = Sheet(0.3f, 0.3f, eye);
                still[label] = Sheet(1.005f, 0.06f, 0);
                if (lens) floating[label] = Sheet(1.12f, 0.2f, eye);
            }
            int Inner(string label) => balls[label] + BallRings * Corners + Corners / 2;
            if (joined) ballTris.AddRange(new[] { Inner("L"), Inner("R"), Inner("R") + 1 });

            var mesh = a.source;
            void Fill(Mesh m, params List<int>[] parts)
            {
                var binds = a.source.bindposes;
                m.Clear();
                m.SetVertices(v); m.SetUVs(0, uv);
                m.subMeshCount = parts.Length;
                for (int s = 0; s < parts.Length; s++) m.SetTriangles(parts[s], s);
                m.boneWeights = w.Select(b => new BoneWeight { boneIndex0 = b, weight0 = 1f }).ToArray();
                m.bindposes = binds;
                m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            }
            if (skin == null) skin = a.face;
            if (ball == null) ball = a.Keep(new Material(Shader.Find("Standard")) { name = "TestBall", mainTexture = Picture() });
            void Reshape(Mesh m)
            {
                foreach (var shape in changes)
                {
                    var d = new Vector3[v.Count];
                    foreach (var move in shape.Value) d[move.Key] = move.Value;
                    m.AddBlendShapeFrame(shape.Key, 100f, d, null, null);
                }
            }
            if (ownMesh)
            {
                var other = a.Keep(new Mesh { name = "TestBalls" });
                Fill(other, ballTris);
                if (shapes) Reshape(other);
                Fill(mesh, skinTris);
                var go = new GameObject("Eyeballs");
                go.transform.SetParent(a.root.transform, false);
                var r = go.AddComponent<SkinnedMeshRenderer>();
                r.bones = a.body.bones; r.rootBone = a.body.rootBone; r.sharedMesh = other; r.sharedMaterials = new[] { ball };
                a.body.sharedMaterials = new[] { skin };
            }
            else
            {
                Fill(mesh, skinTris, ballTris);
                a.body.sharedMaterials = new[] { skin, ball };
            }
            mesh.AddBlendShapeFrame("Brows", 100f, new Vector3[v.Count], null, null);   // the descriptor blinks with the second shape
            var lid = new Vector3[v.Count];
            foreach (var move in moves) lid[move.Key] = move.Value;
            mesh.AddBlendShapeFrame("Blink", 100f, lid, null, null);
            if (shapes && !ownMesh) Reshape(mesh);
            a.body.sharedMesh = null;
            a.body.sharedMesh = mesh;
        }

        // What the shapes do to a point of the ball, in its radii from the bone: the first five do one thing to all of the iris
        // and what is next to it, the others push its middle out, or what is round it.
        static readonly Dictionary<string, System.Func<Vector3, int, Vector3>> Shapes = new Dictionary<string, System.Func<Vector3, int, Vector3>>
        {
            ["Big eyes"] = (p, ring) => p * 1.2f,
            ["Small iris"] = (p, ring) => ring > IrisRings ? p : Vector3.Lerp(IrisWay * Vector3.Dot(p, IrisWay), p, 0.5f),
            ["Shut"] = (p, ring) => new Vector3(p.x, p.y * 0.15f - 0.3f, p.z),
            ["Look aside"] = (p, ring) => ring > IrisRings ? p : Quaternion.Euler(4f, 12f, 0f) * p,
            ["No iris"] = (p, ring) => ring > IrisRings ? p : Vector3.forward * 0.2f,
            ["Bulge"] = (p, ring) => ring > 0 ? p : p + IrisWay * 0.22f,
            ["Ridge"] = (p, ring) => ring != IrisRings ? p : p + IrisWay * 0.3f,
            ["Squeeze"] = (p, ring) => ring > IrisRings ? p : ring == IrisRings ? p + IrisWay * 0.6f : Vector3.Lerp(IrisWay * Vector3.Dot(p, IrisWay), p, 0.4f),   // in front of the eye only half way
        };
        const int IrisRings = 3;           // so many rings of the ball reach past the edge of the iris

        const int HollowRings = 2;
        static readonly float Rim = Mathf.Cos(HollowRings * Mathf.PI / 2f / BallRings);   // how far from the bone the hollow's edge lies
        static readonly Vector3 IrisWay = new Vector3(IrisOut, IrisUp, Mathf.Sqrt(1f - IrisOut * IrisOut - IrisUp * IrisUp));

        /// <summary>White with a dark edged iris that is as light as the white inside, on the outer side of the middle.</summary>
        Texture2D Picture(bool lightBelow = false, bool soft = false, float half = IrisHalf)
        {
            const int N = 256;
            var t = a.Keep(new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "TestBall" });
            var c = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var p = new Vector2((x + 0.5f) / N * 2f - 1f - IrisOut, (y + 0.5f) / N * 2f - 1f - IrisUp);
                    float r = p.magnitude / half;
                    if (lightBelow && r <= 1f && p.y < -0.3f * IrisHalf) { c[y * N + x] = new Color32(180, 172, 176, 255); continue; }   // nearly the white in a shadow
                    if (soft && r > 0.7f && r < 1.15f) { c[y * N + x] = Color32.Lerp(new Color32(20, 30, 60, 255), new Color32(240, 232, 232, 255), (r - 0.85f) / 0.3f); continue; }
                    c[y * N + x] = r > 1f ? new Color32(240, 232, 232, 255) : r > 0.85f ? new Color32(20, 30, 60, 255) : r > 0.4f ? new Color32(235, 230, 235, 255) : new Color32(0, 0, 0, 255);
                }
            t.SetPixels32(c);
            t.Apply();
            return t;
        }

        EyeInstallerCore.Options Socket() { var o = a.Options(); o.matchIris = true; o.socket = true; return o; }
        Result Install(EyeInstallerCore.Options o = null) => EyeInstallerCore.Install(a.root, a.Detect(), o ?? Socket());
        Transform Eye(string label) => a.Marker.createdEyes.Find(c => c.label == label).go.transform;
        int Old => a.source.vertexCount;
        static IEnumerable<int> Span(int first, int count) => Enumerable.Range(first, count);
        const int BallSize = (BallRings + 1) * Corners;
        int[] White(Mesh mesh) { var t = mesh.GetTriangles(1); return t.Where((_, k) => t[k - k % 3] >= Old).ToArray(); }   // the triangles of both sockets

        [Test]
        public void WithoutTheOptionNothingIsBuilt()
        {
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), new EyeInstallerCore.Options { material = a.eye, matchIris = true });
            Assert.IsTrue(preview.eyeballs);
            Assert.IsFalse(preview.matched);
            Assert.IsFalse(preview.fitting, "a round ball is no place for a flat eye");
            CollectionAssert.IsEmpty(preview.sockets);
            preview.Restore();
        }

        [Test]
        public void TheLidEdgeIsFoundWhereTheOpeningIsSmallest()
        {
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Socket());
            Assert.IsTrue(preview.matched);
            Assert.IsTrue(preview.eyeballs);
            Assert.AreEqual(2, preview.sockets.Count);
            foreach (var s in preview.sockets)
            {
                Assert.AreEqual(LidEdge, s.ring);
                Assert.AreEqual(NearRings, s.rings);
                Assert.AreEqual(Corners, s.edge.Length);
                Assert.AreEqual(ball, s.white);
            }
            preview.Restore();
            Assert.AreEqual(a.source, a.body.sharedMesh);
            Assert.IsNull(a.root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("DocMe_")));
        }

        // The openings of two real avatars, in mm2.
        [TestCase(new[] { 894f, 783f, 282f, 355f, 504f }, 2)]
        [TestCase(new[] { 990f, 1319f, 451f, 432f, 568f }, 2, Description = "a thick lid")]
        public void TheWhiteStartsAtTheInnermostNarrowRing(float[] opening, int edge) => Assert.AreEqual(edge, EyeSocket.Edge(opening.ToList()));

        [TestCase(1f)]
        [TestCase(0.05f)]
        [TestCase(30f)]
        public void TheEyeStandsWhereTheIrisWasPainted(float scale)
        {
            a.root.transform.localScale = Vector3.one * scale;
            a.root.transform.rotation = Quaternion.Euler(0f, 70f, 0f);
            Assert.AreEqual(Result.Installed, Install());
            Assert.IsTrue(a.Marker.matched);
            foreach (var label in new[] { "L", "R" })
            {
                var eye = Eye(label);
                Vector3 to = a.root.transform.InverseTransformPoint(eye.position) - new Vector3(Side(label) * 0.03f, 1.55f, 0.05f);
                float front = Mathf.Sqrt(1f - IrisOut * IrisOut - IrisUp * IrisUp), half = IrisHalf * R;
                Assert.Less(Vector3.Angle(new Vector3(Side(label) * IrisOut, IrisUp, front), to), 1.5f, label);
                Assert.AreEqual(Mathf.Sqrt(0.955f * 0.955f * R * R - half * half), to.magnitude, 0.0006f, "its rim stays inside the ball");
                Assert.AreEqual(half, a.Marker.eyeRadius / scale, 0.0004f);
                Vector3 looks = a.root.transform.InverseTransformDirection(eye.TransformDirection(eye.GetComponent<MeshFilter>().sharedMesh.normals[0]));
                Assert.Less(Vector3.Angle(to, looks), 1.5f, "square to the line from the bone");
            }
        }

        [Test]
        public void TheBallGoesAndTheCreatorsHiddenPictureStays()
        {
            var before = a.Posed(Span(0, Old));
            Install();
            var now = a.Posed(Span(0, Old));
            // Folded to one point behind the socket's floor.
            bool Gone(int first, int count) => Span(first, count).All(i => (now[i] - now[first]).magnitude < 1e-5f && now[i].z < 0.05f + 0.6f * R);
            foreach (var label in new[] { "L", "R" })
            {
                Assert.IsTrue(Gone(balls[label], BallSize), "the ball folds into the head");
                Assert.IsTrue(Gone(shine[label], 4), "the highlight on it too");
                Assert.IsTrue(Gone(still[label], 4), "also one that hangs on the head");
                Assert.IsTrue(Span(spare[label], 4).All(i => (now[i] - before[i]).magnitude < 1e-5f), "a picture behind the floor stays");
                Assert.IsTrue(Span(lids[label], Rings.Length * Corners).All(i => (now[i] - before[i]).magnitude < 1e-5f), "the skin stays");
            }
        }

        [TestCase(0f)]
        [TestCase(100f)]
        public void TheSocketFollowsTheLids(float blink)
        {
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Socket());
            var sockets = preview.sockets.ToList();
            preview.Restore();
            Install();
            var mesh = a.body.sharedMesh;
            Assert.AreEqual(Old + sockets.Sum(s => s.points.Length), mesh.vertexCount);
            CollectionAssert.AreEqual(a.source.vertices, mesh.vertices.Take(Old), "every old vertex keeps its number and place");
            Assert.AreEqual(2, mesh.subMeshCount, "the white is the ball's own material");
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials);

            int shape = mesh.GetBlendShapeIndex("Blink");
            a.body.SetBlendShapeWeight(shape, blink);
            var moves = new Vector3[Old];
            a.source.GetBlendShapeFrameVertices(1, 0, moves, null, null);
            var now = a.Posed(Span(Old, mesh.vertexCount - Old));
            int at = 0;
            foreach (var s in sockets)
            {
                Vector3 rim = s.rim.Select(i => moves[i]).Middle() * (blink / 100f);
                for (int i = 0; i < s.points.Length; i++, at++)
                {
                    Vector3 move = s.follows[i] < 0 ? rim : moves[s.follows[i]] * (blink / 100f);
                    Assert.Less(Vector3.Distance(s.points[i] + move, now[at]), 1e-5f);
                }
            }
            Assert.IsTrue(mesh.boneWeights.Skip(Old).All(b => b.boneIndex0 == 0), "it hangs on the head");
        }

        [Test]
        public void TheWhiteFacesTheViewerAndIsWhite()
        {
            Install();
            var mesh = a.body.sharedMesh;
            var v = mesh.vertices; var uv = mesh.uv;
            var t = White(mesh);
            Assert.IsTrue(t.All(i => ((Texture2D)ball.mainTexture).GetPixelBilinear(uv[i].x, uv[i].y).b > 0.9f));

            // Neighbours run along their shared side in opposite directions when they face the same way.
            var sides = new HashSet<(int, int)>();
            for (int k = 0; k < t.Length; k++) Assert.IsTrue(sides.Add((t[k], t[k - k % 3 + (k + 1) % 3])), "one of two neighbours is turned over");

            var hubs = t.GroupBy(i => i).Where(g => g.Count() == Corners).Select(g => g.Key).ToList();
            Assert.AreEqual(2, hubs.Count, "the middle of each floor");
            for (int k = 0; k < t.Length; k += 3)
                if (hubs.Contains(t[k])) Assert.Greater(Vector3.Cross(v[t[k + 1]] - v[t[k]], v[t[k + 2]] - v[t[k]]).z, 0f);
        }

        [Test]
        public void TheEyeStaysInTheSocketWhereverItLooks()
        {
            Install();
            var look = EyeLook.Usual;
            foreach (var label in new[] { "L", "R" })
            {
                float side = Side(label);
                Vector3 bone = Bone(label);
                Vector3 In(Vector3 p) { p -= bone; return new Vector3(p.x * side, p.y, p.z) / R; }
                var eye = Eye(label);
                var disc = Enumerable.Range(0, 24).Select(i => In(eye.TransformPoint(new Vector3(Mathf.Cos(i * Mathf.PI / 12f), Mathf.Sin(i * Mathf.PI / 12f), 0f) * 0.25f))).ToList();
                var socket = a.Posed(Span(Old, a.body.sharedMesh.vertexCount - Old)).Where(p => p.x * side > 0f).Select(In).ToList();
                float deepest = socket.Min(p => p.z);
                foreach (float x in new[] { -look.inward, 0f, look.outward })
                    foreach (float y in new[] { -look.down, 0f, look.up })
                        foreach (var p in disc.Select(q => EyeSocket.Turned(q, x, y)))
                        {
                            Assert.Less(p.magnitude, 1.001f, "behind the lids, which slide over the ball");
                            Assert.Greater(p.z, deepest);
                        }
            }
        }

        [Test]
        public void ABiggerEyeSitsDeeper()
        {
            Install();
            float own = (Eye("L").position - Bone("L")).magnitude;
            EyeInstallerCore.Revert(a.root);
            var big = Socket();
            big.widthFactor = big.heightFactor = EyeInstallerCore.OwnSize * 1.3f;
            Install(big);
            Assert.Less((Eye("L").position - Bone("L")).magnitude, own - 0.0005f);
        }

        [Test]
        public void TheCreatorCanChooseTheRing()
        {
            var o = Socket();
            o.socketRing = 5;
            Install(o);
            Assert.AreEqual(5, a.Marker.recipe.socketRing);
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), new EyeInstallerCore.Options { material = a.eye });
            preview.Restore();
            EyeInstallerCore.Revert(a.root);
            preview = EyeInstallerCore.Preview(a.root, a.Detect(), EyeInstallerCore.FromRecipe(new DocMeEyeRecipe { version = 1, material = a.eye, matchIris = true, socket = true, socketRing = 99 }));
            Assert.AreEqual(NearRings, preview.sockets[0].ring, "the last one there is");
            preview.Restore();
        }

        [Test]
        public void SkinWithoutAnOpenEdgeGetsNoSocket()
        {
            Build(open: false);
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Socket());
            Assert.IsTrue(preview.eyeballs);
            Assert.IsFalse(preview.matched);
            CollectionAssert.IsEmpty(preview.sockets);
            preview.Restore();
        }

        [Test]
        public void AnIrisThatIsLightBelowIsMeasuredWhole()
        {
            Assert.AreEqual(Result.Installed, Install());
            Vector3 at = Eye("L").position;
            float radius = a.Marker.eyeRadius;
            EyeInstallerCore.Revert(a.root);
            ball.mainTexture = Picture(lightBelow: true);
            Assert.AreEqual(Result.Installed, Install());
            Assert.AreEqual(radius, a.Marker.eyeRadius, radius * 0.03f);
            Assert.Less(Vector3.Distance(at, Eye("L").position), radius * 0.05f);
        }

        [Test]
        public void EyeballsThatAreJoinedGetASocketEach()
        {
            Build(joined: true);
            var plans = EyeInstallerCore.Preview(a.root, a.Detect(), Socket());
            Assert.IsTrue(plans.matched);
            CollectionAssert.AreEqual(new[] { LidEdge, LidEdge }, plans.sockets.Select(s => s.ring));
            plans.Restore();

            Assert.AreEqual(Result.Installed, Install());
            var posed = a.Posed(Span(0, Old));
            foreach (var label in new[] { "L", "R" })
            {
                var ballNow = Span(balls[label], BallSize).Select(i => posed[i]).ToList();
                Assert.Less(ballNow.Max(p => Vector3.Distance(p, ballNow[0])), 1e-4f, label + ": the ball is folded away");
                Assert.AreEqual(Bone(label).x, Eye(label).position.x, R * 0.3f, label);
            }
        }

        [Test]
        public void EyeballsOnAMeshOfTheirOwn()
        {
            Build(ownMesh: true);
            var balls = a.root.transform.Find("Eyeballs").GetComponent<SkinnedMeshRenderer>();
            var mesh = balls.sharedMesh;
            Assert.AreEqual(Result.Installed, Install());
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials, "the skin gets the ball's material for the white");
            Assert.AreEqual(2, a.body.sharedMesh.subMeshCount);
            Assert.AreNotEqual(mesh, balls.sharedMesh);

            var view = new OriginalsView();
            view.Show(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { skin }, a.body.sharedMaterials);
            view.End();
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials);
            Assert.Greater(a.body.sharedMesh.vertexCount, Old);

            EyeInstallerCore.Revert(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            Assert.AreEqual(mesh, balls.sharedMesh);
            CollectionAssert.AreEqual(new[] { skin }, a.body.sharedMaterials);
        }

        [Test]
        public void TheWhiteDrawsNoOutline()
        {
            ball.shader = a.OutlineShader();
            AssetDatabase.CreateAsset(ball, TestAvatar.Folder + "/TestBall.mat");
            ball.SetFloat("_OutlineWidth", 0.04f);
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Socket());
            var shown = preview.socketObjects[0].GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(0f, shown.GetFloat("_OutlineWidth"));
            preview.Restore();
            Assert.IsTrue(shown == null);

            ball.SetFloat("_OutlineWidth", 0f);
            Assert.AreEqual(Result.Installed, Install());
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials, "a width of 0 draws nothing");

            ball.SetFloat("_OutlineWidth", 0.04f);
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Apply(a.root, a.Detect, Socket(), out _));
            var white = a.Marker.recipe.socketWhite;
            CollectionAssert.AreEqual(new[] { skin, ball, white }, a.body.sharedMaterials);
            Assert.AreEqual(ball, white.parent);
            Assert.AreEqual(0f, white.GetFloat("_OutlineWidth"));
            Assert.AreEqual(0.04f, ball.GetFloat("_OutlineWidth"), "the avatar's own material stays as it is");

            int files = a.NewMaterialFiles().Count;
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Apply(a.root, a.Detect, EyeInstallerCore.FromRecipe(a.Marker.recipe), out _));
            Assert.AreEqual(white, a.Marker.recipe.socketWhite);
            Assert.AreEqual(files, a.NewMaterialFiles().Count);
            EyeInstallerCore.Revert(a.root);
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EyesThatReactToTheBlinkJoinTheSameMesh(bool ownMesh)
        {
            if (ownMesh) Build(ownMesh: true);
            var o = Socket();
            o.reactToBlink = true;
            Assert.AreEqual(Result.Installed, Install(o));
            CollectionAssert.IsEmpty(a.Marker.createdEyes);
            CollectionAssert.AreEqual(new[] { skin, ball, a.eye }, a.body.sharedMaterials);
            Assert.AreEqual(3, a.body.sharedMesh.subMeshCount);
            Assert.AreEqual(1, a.Marker.hiddenRenderers.Count(h => h.renderer == a.body));
            EyeInstallerCore.Revert(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(ownMesh ? new[] { skin } : new[] { skin, ball }, a.body.sharedMaterials);
        }

        [Test]
        public void ReusingTheAvatarsEyeStillGetsAFlatOne()
        {
            var o = Socket();
            o.deformWithFace = true; o.hideOriginal = false;
            Assert.AreEqual(Result.Installed, Install(o));
            Assert.AreEqual(2, a.Marker.createdEyes.Count);
            Assert.IsTrue(a.Marker.recipe.deformWithFace, "the setting itself is kept");
        }

        [Test]
        public void FineTuningLeavesTheEyeInItsSocket()
        {
            Install();
            Vector3 at = Eye("L").position;
            EyeInstallerCore.Refit(a.root, Socket());
            Assert.Less(Vector3.Distance(at, Eye("L").position), 1e-5f);
        }

        [Test]
        public void TheOriginalsViewShowsTheBalls()
        {
            Install();
            var installed = a.body.sharedMesh;
            var view = new OriginalsView();
            view.Show(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            view.End();
            Assert.AreEqual(installed, a.body.sharedMesh);
            Assert.AreEqual(100f, a.Weight("DocMe_HideEyes"));
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials);
        }

        [Test]
        public void AnotherInstallAndRevertComeCleanlyOff()
        {
            Install();
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Apply(a.root, a.Detect, Socket(), out _));
            Assert.AreEqual(1, a.Marker.hiddenRenderers.Count);
            EyeInstallerCore.Revert(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials);
        }

        // ---- eyeballs with a hollow for the iris, which stay

        EyeInstallerCore.Options Match() { var o = a.Options(); o.matchIris = true; return o; }
        SkinnedMeshRenderer Balls => a.root.transform.Find("Eyeballs").GetComponent<SkinnedMeshRenderer>();

        [Test]
        public void AFlatEyeRestsOnAHollowBall([Values(0.05f, 1f, 30f)] float scale, [Values(0.12f, 0.35f)] float hollow)
        {
            Build(hollow: hollow);
            a.root.transform.localScale = Vector3.one * scale;
            a.root.transform.rotation = Quaternion.Euler(0f, 70f, 0f);
            Assert.AreEqual(Result.Installed, Install(Match()));
            Assert.IsTrue(a.Marker.matched);
            Assert.IsTrue(a.Marker.eyeballs);
            Assert.AreEqual(IrisHalf * R, a.Marker.eyeRadius / scale, 0.0004f);
            foreach (var label in new[] { "L", "R" })
            {
                var eye = Eye(label);
                Vector3 to = a.root.transform.InverseTransformPoint(eye.position) - new Vector3(Side(label) * 0.03f, 1.55f, 0.05f);
                var way = new Vector3(Side(label) * IrisWay.x, IrisWay.y, IrisWay.z);
                Assert.Less(Vector3.Angle(way, to), 1.5f, label);
                float above = (Vector3.Dot(to, way) - Rim * R) * scale, gap = 0.0003f * EyeAvatarDetector.Scale(a.root);
                Assert.Greater(above, 0.99f * gap, "in front of the ball's edge");
                Assert.Less(above, gap + 0.02f * R * scale, "and right on it");
                Vector3 looks = a.root.transform.InverseTransformDirection(eye.TransformDirection(eye.GetComponent<MeshFilter>().sharedMesh.normals[0]));
                Assert.Less(Vector3.Angle(way, looks), 1.5f, "square to the hollow");
            }
        }

        [TestCase(0.12f, false)]
        [TestCase(0.35f, false)]
        [TestCase(0.12f, true)]
        [TestCase(0.12f, false, "soft")]
        [TestCase(0.12f, false, "bumps")]
        [TestCase(0.12f, false, "cut")]
        [TestCase(0.2f, false, "small iris")]
        public void TheBallStaysAndNothingOfItsIrisShows(float hollow, bool joined, string special = "")
        {
            Build(hollow: hollow, joined: joined);
            if (special == "soft" || special == "bumps") ball.mainTexture = Picture(soft: true);
            if (special == "bumps") Move(Bumps);
            if (special == "cut") Cut();
            const float Small = 0.29f;   // the ball comes up again round it
            if (special == "small iris") ball.mainTexture = Picture(soft: true, half: Small);
            var before = a.Posed(Span(0, Old));
            Assert.AreEqual(Result.Installed, Install(Match()));
            var mesh = a.body.sharedMesh;
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials);
            Assert.AreEqual(2, mesh.subMeshCount);
            var now = a.Posed(Span(0, mesh.vertexCount)).ToArray();
            foreach (var label in new[] { "L", "R" })
            {
                Assert.IsTrue(Span(balls[label], BallSize).Concat(Span(spare[label], 4)).Concat(Span(lids[label], Rings.Length * Corners)).All(i => (now[i] - before[i]).magnitude < 1e-5f), "the ball stays");
                foreach (int first in new[] { shine[label], still[label] })
                    Assert.IsTrue(Span(first, 4).All(i => (now[i] - now[first]).magnitude < 1e-5f && now[i].z < 0.05f + 0.6f * R), "the highlights would stand in the new eye");
            }

            // The colour of the front-most surface all over the ball, as a viewer in front sees it.
            var t = mesh.GetTriangles(1);
            var uv = mesh.uv;
            var picture = (Texture2D)ball.mainTexture;
            foreach (var label in new[] { "L", "R" })
                for (float y = -0.9f; y <= 0.9f; y += 0.03f)
                    for (float x = -0.9f; x <= 0.9f; x += 0.03f)
                    {
                        if (x * x + y * y > 0.8f) continue;
                        Vector2 p = (Vector2)Bone(label) + new Vector2(x * Side(label), y) * R;
                        float front = float.MinValue, under = float.MinValue;
                        Vector2 place = Vector2.zero;
                        for (int k = 0; k < t.Length; k += 3)
                        {
                            Vector3 o = now[t[k]], b = now[t[k + 1]] - o, c = now[t[k + 2]] - o;
                            double area = (double)b.x * c.y - (double)b.y * c.x;
                            if (area == 0.0) continue;
                            float s = (float)(((double)(p.x - o.x) * c.y - (double)(p.y - o.y) * c.x) / area), q = (float)(((double)b.x * (p.y - o.y) - (double)b.y * (p.x - o.x)) / area);
                            if (s < 0f || q < 0f || s + q > 1f) continue;
                            if (t[k] < Old) under = Mathf.Max(under, o.z + s * b.z + q * c.z);
                            if (o.z + s * b.z + q * c.z <= front) continue;
                            front = o.z + s * b.z + q * c.z;
                            place = uv[t[k]] + (uv[t[k + 1]] - uv[t[k]]) * s + (uv[t[k + 2]] - uv[t[k]]) * q;
                        }
                        Color seen = picture.GetPixelBilinear(place.x, place.y);
                        Assert.Less(Mathf.Abs(seen.r - 240f / 255f) + Mathf.Abs(seen.b - 232f / 255f), 0.02f, label + " " + x + " " + y);
                        if (new Vector2(x - IrisOut, y - IrisUp).magnitude < 0.95f * (special == "small iris" ? Small : IrisHalf)) Assert.Greater(front - under, 0.003f * R, "far enough in front of the paint not to flicker");
                    }

            var added = White(mesh);
            var sides = new HashSet<(int, int)>();
            for (int k = 0; k < added.Length; k++) Assert.IsTrue(sides.Add((added[k], added[k - k % 3 + (k + 1) % 3])), "one of two neighbours is turned over");
            var normals = mesh.normals;
            for (int k = 0; k < added.Length; k += 3)
                Assert.Greater(Vector3.Dot(Vector3.Cross(now[added[k + 1]] - now[added[k]], now[added[k + 2]] - now[added[k]]), normals[added[k]]), 0f, "it faces the way its light comes from");
        }

        // Between the places the cover is measured at.
        static readonly System.Func<int, Vector3> Bumps = n => n / Corners == IrisRings && n % 3 == 0 ? IrisWay * 0.06f : Vector3.zero;

        /// <summary>Moves points of the balls, given by their number in the ball, in its radii from the bone.</summary>
        void Move(System.Func<int, Vector3> by, string only = null)
        {
            var v = a.source.vertices;
            foreach (var label in new[] { "L", "R" })
                for (int n = 0; n < BallSize && (only == null || only == label); n++)
                {
                    Vector3 move = by(n) * R;
                    v[balls[label] + n] += new Vector3(move.x * Side(label), move.y, move.z);
                }
            a.source.vertices = v;
            a.source.RecalculateNormals();
        }

        /// <summary>Puts one half of each ball somewhere else in the picture, where it looks the same.</summary>
        void Cut()
        {
            var m = a.source;
            var v = m.vertices.ToList(); var normals = m.normals.ToList(); var uv = m.uv.ToList(); var weights = m.boneWeights.ToList();
            int[] skinTris = m.GetTriangles(0), t = m.GetTriangles(1);
            var other = new Dictionary<int, int>();
            bool Left(int i) => new[] { "L", "R" }.Any(label => i >= balls[label] && i < balls[label] + BallSize && (i - balls[label]) % Corners >= Corners / 4 && (i - balls[label]) % Corners <= Corners * 3 / 4);
            for (int k = 0; k < t.Length; k += 3)
            {
                if (!Left(t[k]) || !Left(t[k + 1]) || !Left(t[k + 2])) continue;
                for (int j = k; j < k + 3; j++)
                {
                    if (!other.TryGetValue(t[j], out int copy))
                    {
                        copy = other[t[j]] = v.Count;
                        v.Add(v[t[j]]); normals.Add(normals[t[j]]); uv.Add(uv[t[j]] + Vector2.up); weights.Add(weights[t[j]]);
                    }
                    t[j] = copy;
                }
            }
            var binds = m.bindposes;
            m.Clear();
            m.SetVertices(v); m.SetNormals(normals); m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(skinTris, 0); m.SetTriangles(t, 1);
            m.boneWeights = weights.ToArray(); m.bindposes = binds;
            m.RecalculateTangents(); m.RecalculateBounds();
            a.body.sharedMesh = null;
            a.body.sharedMesh = m;
        }

        [Test]
        public void TheLightRunsOnFromTheCoverToTheBall()
        {
            Build(hollow: 0.12f);
            Install(Match());
            var mesh = a.body.sharedMesh;
            var place = mesh.vertices;
            var normals = mesh.normals;
            int[] added = White(mesh);
            int each = (mesh.vertexCount - Old) / 2;
            foreach (int first in new[] { Old, Old + each })
            {
                foreach (int i in Span(first + each - 32, 32))   // the last ring lies on the ball
                {
                    int near = Span(balls["L"], BallSize).Concat(Span(balls["R"], BallSize)).OrderBy(n => (place[n] - place[i]).sqrMagnitude).First();
                    Assert.Less(Vector3.Angle(normals[near], normals[i]), 13f);
                    Assert.Greater(Vector3.Angle(normals[first], normals[i]), 15f);
                }
            }
            Assert.IsTrue(added.Contains(Old) && added.Contains(mesh.vertexCount - 1));
        }

        [Test]
        public void AHighlightThatStandsOffTheBallGoesToo()
        {
            Build(hollow: 0.12f, lens: true);
            Assert.AreEqual(Result.Installed, Install(Match()));
            Assert.IsTrue(a.Marker.matched);
            foreach (var label in new[] { "L", "R" })
            {
                var now = a.Posed(Span(floating[label], 4)).ToArray();
                Assert.IsTrue(now.All(p => (p - now[0]).magnitude < 1e-5f && p.z < 0.05f + 0.6f * R), label);
            }
        }

        [Test]
        public void ABallThatDoesNotTurnIsNoPlaceForAFlatEye()
        {
            Build(hollow: 0.12f);
            var weights = a.source.boneWeights;
            foreach (var label in new[] { "L", "R" }) foreach (int i in Span(balls[label], BallSize)) weights[i].boneIndex0 = 0;
            a.source.boneWeights = weights;
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            Assert.IsTrue(preview.eyeballs);
            Assert.IsFalse(preview.fitting || preview.matched, "the eye would turn out of its hollow");
            preview.Restore();
        }

        [Test]
        public void UnevenBallsStillGetAPair()
        {
            Build(hollow: 0.12f);
            Move(n => n == HollowRings * Corners + 5 ? IrisWay * 0.012f : Vector3.zero, "L");
            Assert.AreEqual(Result.Installed, Install(Match()));
            Assert.IsTrue(a.Marker.matched);
            Vector3 l = a.root.transform.InverseTransformPoint(Eye("L").position), r = a.root.transform.InverseTransformPoint(Eye("R").position);
            Assert.Less(Vector3.Distance(new Vector3(-l.x, l.y, l.z), r), 1e-5f);
            foreach (var label in new[] { "L", "R" })
            {
                Vector3 way = new Vector3(Side(label) * IrisWay.x, IrisWay.y, IrisWay.z);
                float highest = a.Posed(Span(balls[label], BallSize)).Where(p => Vector3.ProjectOnPlane(p - Bone(label), way).magnitude < IrisHalf * R).Max(p => Vector3.Dot(p - Bone(label), way));
                Assert.Greater(Vector3.Dot(Eye(label).position - Bone(label), way), highest);
            }
        }

        /// <summary>The picture of an eye that is part of a mesh: its middle, and from there to the right and the upper edge.</summary>
        (Vector3 middle, Vector3 right, Vector3 up) Sheet(SkinnedMeshRenderer on, string label)
        {
            var mesh = on.sharedMesh;
            var uv = mesh.uv;
            var all = a.Posed(Span(0, mesh.vertexCount), on).ToArray();
            var t = mesh.GetTriangles(mesh.subMeshCount - 1);
            int first = Enumerable.Range(0, t.Length / 3).Select(k => k * 3).First(k => all[t[k]].x * Side(label) > 0f);
            Vector3 o = all[t[first]], b = all[t[first + 1]] - o, c = all[t[first + 2]] - o;
            Vector2 p = uv[t[first]], q = uv[t[first + 1]] - p, s = uv[t[first + 2]] - p;
            float area = q.x * s.y - q.y * s.x;
            Vector3 u = (b * s.y - c * q.y) / area, v = (c * q.x - b * s.x) / area;   // one step in the picture
            return (o + u * (0.5f - p.x) + v * (0.5f - p.y), u * 0.5f, v * 0.5f);
        }

        void Set(SkinnedMeshRenderer on, string shape, float weight) => on.SetBlendShapeWeight(on.sharedMesh.GetBlendShapeIndex(shape), weight);

        /// <summary>How far the nearest vertex of the ball and its cover lies behind the eye.</summary>
        float Behind(SkinnedMeshRenderer on, string label)
        {
            var (middle, right, up) = Sheet(on, label);
            Vector3 out_ = Vector3.Cross(right, up);
            if (out_.magnitude < 0.02f * R * R) return float.MaxValue;
            out_ *= Mathf.Sign(out_.z) / out_.magnitude;
            var mesh = on.sharedMesh;
            var eye = new HashSet<int>(mesh.GetTriangles(mesh.subMeshCount - 1));
            float nearest = float.MaxValue;
            var cover = Span(Old, mesh.vertexCount - Old).Where(i => !eye.Contains(i));
            foreach (var p in a.Posed(Span(balls[label], BallSize).Concat(cover), on))
            {
                Vector3 to = p - middle;
                if (to.x * Side(label) < -0.03f) continue;   // the other eye's
                // Its place in the picture, which is a bit bigger than the eye that is drawn in it.
                double rr = Vector3.Dot(right, right), ru = Vector3.Dot(right, up), uu = Vector3.Dot(up, up), tr = Vector3.Dot(to, right), tu = Vector3.Dot(to, up), area = rr * uu - ru * ru;
                var at = new Vector2((float)((tr * uu - tu * ru) / area), (float)((tu * rr - tr * ru) / area));
                if (at.magnitude < 0.99f / EyeInstallerCore.OwnSize) nearest = Mathf.Min(nearest, -Vector3.Dot(to, out_));
            }
            return nearest;
        }

        [Test]
        public void TheEyeDoesWhatTheShapesDoToTheIris([Values("Big eyes", "Small iris", "Shut", "Look aside", "No iris")] string shape, [Values(false, true)] bool ownMesh)
        {
            Build(hollow: 0.12f, shapes: true, ownMesh: ownMesh);
            Assert.AreEqual(Result.Installed, Install(Match()));
            CollectionAssert.IsEmpty(a.Marker.createdEyes, "only a part of the ball's mesh can follow its shapes");
            var on = ownMesh ? Balls : a.body;
            Assert.AreEqual(a.eye, on.sharedMaterials.Last());
            foreach (var label in new[] { "L", "R" })
            {
                float side = Side(label);
                Vector3 Changed(Vector3 p)
                {
                    p = (p - Bone(label)) / R;
                    p = Shapes[shape](new Vector3(p.x * side, p.y, p.z), 0);
                    return Bone(label) + new Vector3(p.x * side, p.y, p.z) * R;
                }
                var before = Sheet(on, label);
                foreach (float weight in new[] { 100f, 50f })
                {
                    Set(on, shape, weight);
                    var now = Sheet(on, label);
                    Set(on, shape, 0f);
                    foreach (var way in new[] { Vector2.zero, Vector2.right, Vector2.left, Vector2.up, Vector2.down })
                    {
                        Vector3 At((Vector3 middle, Vector3 right, Vector3 up) s) => s.middle + (s.right * way.x + s.up * way.y) * 0.5f;
                        Assert.Less(Vector3.Distance(At(now), Vector3.Lerp(At(before), Changed(At(before)), weight / 100f)), (shape == "No iris" ? 0.06f : 0.02f) * R, label + " " + weight + " " + way);
                    }
                }
            }
            EyeInstallerCore.Revert(a.root);
            CollectionAssert.AreEqual(ownMesh ? new[] { ball } : new[] { skin, ball }, on.sharedMaterials);
        }

        [TestCase(0.75f, 0f, false)]
        [TestCase(1f, 40f, false)]
        [TestCase(1.25f, 0f, false)]
        [TestCase(1.25f, 40f, false)]
        [TestCase(1f, 0f, true)]
        [TestCase(1.25f, 0f, true)]
        public void NoShapeBringsTheBallThroughTheEye(float size, float already, bool bumps)
        {
            Build(hollow: 0.12f, shapes: true);
            if (bumps) Move(Bumps);
            Set(a.body, "Big eyes", already);
            var o = Match();
            o.widthFactor = o.heightFactor = EyeInstallerCore.OwnSize * size;
            Assert.AreEqual(Result.Installed, Install(o));
            float gap = 0.0003f;
            foreach (var label in new[] { "L", "R" })
            {
                Assert.AreEqual(gap, Behind(a.body, label), 0.02f * R, label);
                foreach (var one in Shapes.Keys)
                    foreach (var two in Shapes.Keys)
                        foreach (float weight in new[] { 25f, 50f, 75f, 100f })
                        {
                            if (one == "No iris" || two == "No iris") continue;   // there is no iris to be in front of
                            if (one != two && new[] { one, two }.Any(s => s == "Ridge" || s == "Squeeze")) continue;   // they bend the ball so far that only one at a time works out
                            Set(a.body, one, weight); Set(a.body, two, weight);
                            float behind = Behind(a.body, label);
                            Set(a.body, one, 0f); Set(a.body, two, 0f);
                            Set(a.body, "Big eyes", already);
                            Assert.Greater(behind, one == two ? 0.5f * gap : 0f, label + " " + one + " " + two + " " + weight);
                        }
            }
        }

        [Test]
        public void ShapesThatAreOnDuringTheInstallCanGoOff()
        {
            Build(hollow: 0.12f, shapes: true);
            Install(Match());
            var rest = Sheet(a.body, "L");
            EyeInstallerCore.Revert(a.root);
            foreach (var shape in new[] { "Big eyes", "Small iris", "Look aside" })
            {
                Set(a.body, shape, 40f);
                Assert.AreEqual(Result.Installed, Install(Match()), shape);
                var on = Sheet(a.body, "L");
                Set(a.body, shape, 0f);
                var off = Sheet(a.body, "L");
                Assert.Greater(Vector3.Distance(on.middle + on.right, off.middle + off.right), 0.05f * R, shape);
                Assert.Less(Vector3.Distance(off.middle, rest.middle), 0.03f * R, shape);
                Assert.Less(Vector3.Distance(off.right, rest.right), 0.06f * R, shape);
                Assert.Less(Vector3.Distance(off.up, rest.up), 0.06f * R, shape);
                EyeInstallerCore.Revert(a.root);
            }
        }

        [Test]
        public void EyesThatFollowTheBallCanReactToTheBlink([Values(false, true)] bool ownMesh)
        {
            Build(hollow: 0.12f, shapes: true, ownMesh: ownMesh);
            var o = Match();
            o.reactToBlink = true;
            Assert.AreEqual(ownMesh ? Result.InstalledNoBlink : Result.Installed, Install(o), "the mesh that moves the ball comes first");
            var mesh = (ownMesh ? Balls : a.body).sharedMesh;
            var uv = new List<Vector4>();
            mesh.GetUVs(3, uv);
            foreach (int i in mesh.GetTriangles(mesh.subMeshCount - 1)) Assert.AreEqual(ownMesh ? 0f : 1f, uv[i].z);
            if (ownMesh) Assert.AreEqual(a.source, a.body.sharedMesh);
        }

        [Test]
        public void TheCoverMovesWithTheBall()
        {
            Build(hollow: 0.12f, shapes: true);
            Install(Match());
            var mesh = a.body.sharedMesh;
            int count = mesh.vertexCount;
            var before = a.Posed(Span(0, count)).ToArray();
            var bone = a.body.bones[1];
            Vector3 at = bone.position;
            var turn = Quaternion.Euler(6f, 11f, 0f);
            bone.rotation = turn * bone.rotation;
            var now = a.Posed(Span(0, count)).ToArray();
            for (int i = Old; i < count; i++)
                Assert.Less(Vector3.Distance(now[i], before[i].x < 0f ? at + turn * (before[i] - at) : before[i]), 1e-5f);

            // A shape that swells the ball takes the cover along, and the eye.
            bone.rotation = Quaternion.Inverse(turn) * bone.rotation;
            a.body.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Big eyes"), 100f);
            now = a.Posed(Span(0, count)).ToArray();
            for (int i = Old; i < count; i++)
                Assert.Less(Vector3.Distance(now[i], before[i] + (before[i] - Bone(before[i].x < 0f ? "L" : "R")) * 0.2f), 0.0001f);
        }

        [Test]
        public void TheCoverKeepsWhatTheBallsMaterialReads()
        {
            Build(hollow: 0.12f);
            ball.shader = a.OutlineShader();
            ball.SetFloat("_OutlineWidth", 0.04f);
            a.source.colors32 = Span(0, Old).Select(i => new Color32((byte)(i % 251), (byte)(i / 251), 7, 255)).ToArray();
            a.source.SetUVs(1, Span(0, Old).Select(i => new Vector2(i, 1f)).ToList());

            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            var follows = preview.sockets.SelectMany(s => s.follows).ToArray();
            Assert.AreEqual(ball, preview.socketObjects[0].GetComponent<MeshRenderer>().sharedMaterial);
            Assert.AreEqual(a.body.bones[1], preview.socketObjects[0].transform.parent, "it turns with the eye");
            preview.Restore();
            Assert.IsNull(a.root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("DocMe_")));

            Assert.AreEqual(Result.Installed, Install(Match()));
            var mesh = a.body.sharedMesh;
            CollectionAssert.AreEqual(new[] { skin, ball }, a.body.sharedMaterials, "no variant without the outline");
            Assert.IsNull(a.Marker.recipe.socketWhite);
            Assert.AreEqual(Old + follows.Length, mesh.vertexCount);
            CollectionAssert.AreEqual(follows.Select(i => a.source.colors32[i]), mesh.colors32.Skip(Old));
            CollectionAssert.AreEqual(follows.Select(i => new Vector2(i, 1f)), mesh.uv2.Skip(Old));
        }

        [Test]
        public void OnlyOneMaterialOnTheBallCanBeCovered()
        {
            Build(hollow: 0.12f);
            var t = a.source.GetTriangles(1);
            a.source.subMeshCount = 3;
            a.source.SetTriangles(t.Take(180).ToArray(), 1);
            a.source.SetTriangles(t.Skip(180).ToArray(), 2);
            a.body.sharedMaterials = new[] { skin, ball, a.Keep(new Material(ball)) };
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            Assert.IsTrue(preview.eyeballs);
            Assert.IsFalse(preview.fitting || preview.matched, "its picture says nothing about the other part");
            preview.Restore();
        }

        [Test]
        public void AClickOnAPaintedEyeballChangesNothing([Values] bool both, [Values("ball", "highlight", "still highlight")] string on)
        {
            Build(hollow: 0.12f);
            Install(Match());
            Vector3 left = Eye("L").position, right = Eye("R").position;
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Apply(a.root, () =>
            {
                var eyes = a.Detect();
                foreach (var d in eyes)
                    if (both || d.label == "L")
                    {
                        d.seeds = new List<IslandPick> { new IslandPick { renderer = a.body, vertex = on == "ball" ? balls[d.label] + 2 * Corners : on == "highlight" ? shine[d.label] : still[d.label] } };
                        d.centerWorld += new Vector3(0f, 1.6f, -0.5f) * R;   // measured so far off that the ball does not count as near
                    }
                return eyes;
            }, Match(), out _));
            Assert.IsTrue(a.Marker.matched);
            Assert.Less(Vector3.Distance(left, Eye("L").position), 1e-5f);
            Assert.Less(Vector3.Distance(right, Eye("R").position), 1e-5f);
        }

        [Test]
        public void ATickedSocketStillReplacesAHollowBall()
        {
            Build(hollow: 0.12f);
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Socket());
            Assert.IsTrue(preview.matched && preview.fitting);
            Assert.IsTrue(preview.sockets.TrueForAll(s => !s.cover && s.ring == LidEdge));
            preview.Restore();
            Assert.AreEqual(Result.Installed, Install());
            var now = a.Posed(Span(balls["L"], BallSize));
            Assert.Less(now.Max(p => Vector3.Distance(p, now[0])), 1e-4f, "the ball is folded away");
            Assert.IsFalse(a.Marker.hiddenRenderers[0].cover);
        }

        [Test]
        public void AnInstallFromBeforeItExistedIsRebuiltAsItWas()
        {
            Build(hollow: 0.12f);
            var old = EyeInstallerCore.FromRecipe(new DocMeEyeRecipe { version = 1, material = a.eye, matchIris = true });
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), old);
            Assert.IsFalse(preview.matched);
            CollectionAssert.IsEmpty(preview.sockets);
            preview.Restore();

            Install(Match());
            Vector3 at = Eye("L").position;
            int count = a.body.sharedMesh.vertexCount;
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Apply(a.root, a.Detect, EyeInstallerCore.FromRecipe(a.Marker.recipe), out _));
            Assert.Less(Vector3.Distance(at, Eye("L").position), 1e-6f);
            Assert.AreEqual(count, a.body.sharedMesh.vertexCount, "one cover per eye, not two");
        }

        [Test]
        public void HollowBallsOnAMeshOfTheirOwn()
        {
            Build(ownMesh: true, hollow: 0.12f);
            var mesh = Balls.sharedMesh;
            Assert.AreEqual(Result.Installed, Install(Match()));
            Assert.AreEqual(a.source, a.body.sharedMesh, "the skin has nothing to do with it");
            Assert.Greater(Balls.sharedMesh.vertexCount, mesh.vertexCount);
            CollectionAssert.AreEqual(new[] { ball }, Balls.sharedMaterials);
            Assert.IsTrue(a.Marker.hiddenRenderers.Single().cover);
            EyeInstallerCore.Revert(a.root);
            Assert.AreEqual(mesh, Balls.sharedMesh);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EyesOnHollowBallsCanReactToTheBlink(bool ownMesh)
        {
            Build(ownMesh: ownMesh, hollow: 0.12f);
            var o = Match();
            o.reactToBlink = true;
            Assert.AreEqual(Result.Installed, Install(o));
            CollectionAssert.IsEmpty(a.Marker.createdEyes);
            CollectionAssert.AreEqual(ownMesh ? new[] { skin, a.eye } : new[] { skin, ball, a.eye }, a.body.sharedMaterials);
            EyeInstallerCore.Revert(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(ownMesh ? new[] { skin } : new[] { skin, ball }, a.body.sharedMaterials);
        }

        [Test]
        public void AHollowBallWithoutHighlightsCountsAsFound()
        {
            Build(hollow: 0.12f, highlights: false);
            Assert.AreEqual(Result.Installed, Install(Match()), "nothing was hidden, but the old iris is covered");
            var view = new OriginalsView();
            view.Show(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            view.End();
            Assert.Greater(a.body.sharedMesh.vertexCount, Old);
            EyeInstallerCore.Revert(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
        }

        [Test]
        public void TheOldEyeStaysInSightWhenTheCreatorWantsThat()
        {
            Build(hollow: 0.12f);
            Install(Match());
            Vector3 at = Eye("L").position;
            EyeInstallerCore.Revert(a.root);
            var o = Match();
            o.hideOriginal = false;
            Assert.AreEqual(Result.Installed, Install(o));
            Assert.AreEqual(a.source, a.body.sharedMesh, "no cover");
            Assert.Less(Vector3.Distance(at, Eye("L").position), 1e-6f);
        }

        [Test]
        public void ReuseAndFineTuningOnAHollowBall()
        {
            Build(hollow: 0.12f);
            var o = Match();
            o.deformWithFace = true;
            Assert.AreEqual(Result.Installed, Install(o));
            Assert.AreEqual(2, a.Marker.createdEyes.Count);
            Assert.IsTrue(a.Marker.recipe.deformWithFace, "the setting itself is kept");
            Vector3 at = Eye("L").position;
            EyeInstallerCore.Refit(a.root, EyeInstallerCore.FromRecipe(a.Marker.recipe));
            Assert.Less(Vector3.Distance(at, Eye("L").position), 1e-5f);
        }

        [TestCase(0.7f)]
        [TestCase(1.3f)]
        public void AnotherSizeOnAHollowBallStaysInFrontOfTheCover(float size)
        {
            Build(hollow: 0.12f);
            var o = Match();
            o.widthFactor = o.heightFactor = EyeInstallerCore.OwnSize * size;
            Assert.AreEqual(Result.Installed, Install(o));
            foreach (var label in new[] { "L", "R" })
            {
                var eye = Eye(label);
                Vector3 way = new Vector3(Side(label) * IrisWay.x, IrisWay.y, IrisWay.z);
                float highest = a.Posed(Span(Old, a.body.sharedMesh.vertexCount - Old)).Where(p => p.x * Side(label) > 0f).Max(p => Vector3.Dot(p - Bone(label), way));
                Assert.Greater(Vector3.Dot(eye.position - Bone(label), way), highest + 0.0001f);
            }
        }
    }
}
