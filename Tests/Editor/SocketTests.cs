using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Result = DocMe.EyeInstaller.EyeInstallerCore.InstallResult;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>An eye socket for an avatar whose irises are painted on eyeballs. Its lids fold inward round the balls.</summary>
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
        readonly Dictionary<string, int> lids = new Dictionary<string, int>(), balls = new Dictionary<string, int>(), shine = new Dictionary<string, int>(), spare = new Dictionary<string, int>(), still = new Dictionary<string, int>();

        [SetUp] public void SetUp() { a = new TestAvatar(blink: true); Build(); }
        [TearDown] public void TearDown() => a.Dispose();

        static float Side(string label) => label == "L" ? -1f : 1f;
        Vector3 Bone(string label) => a.root.transform.TransformPoint(new Vector3(Side(label) * 0.03f, 1.55f, 0.05f));

        void Build(bool open = true, bool ownMesh = false, bool joined = false)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var w = new List<int>();
            var skinTris = new List<int>(); var ballTris = new List<int>();
            var moves = new Dictionary<int, Vector3>();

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
                        Add(p, new Vector2(0.5f + p.x * 0.5f, 0.5f + p.y * 0.5f), eye);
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
                shine[label] = Sheet(1.03f, 0.08f, eye);
                spare[label] = Sheet(0.3f, 0.3f, eye);
                still[label] = Sheet(1.005f, 0.06f, 0);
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
            if (ownMesh)
            {
                var other = a.Keep(new Mesh { name = "TestBalls" });
                Fill(other, ballTris);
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
            a.body.sharedMesh = null;
            a.body.sharedMesh = mesh;
        }

        /// <summary>White with a dark edged iris that is as light as the white inside, on the outer side of the middle.</summary>
        Texture2D Picture(bool lightBelow = false)
        {
            const int N = 256;
            var t = a.Keep(new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "TestBall" });
            var c = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var p = new Vector2((x + 0.5f) / N * 2f - 1f - IrisOut, (y + 0.5f) / N * 2f - 1f - IrisUp);
                    float r = p.magnitude / IrisHalf;
                    if (lightBelow && r <= 1f && p.y < -0.3f * IrisHalf) { c[y * N + x] = new Color32(180, 172, 176, 255); continue; }   // nearly the white in a shadow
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
    }
}
