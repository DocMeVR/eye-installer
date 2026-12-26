using System.Collections.Generic;
using System.Linq;
using DocMe.HideIslands;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Result = DocMe.EyeInstaller.EyeInstallerCore.InstallResult;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>Finding an iris by its shape, on made-up mesh pieces. Axes: x away from the nose, y up, z out of the face.</summary>
    public class EyeIrisTests
    {
        const float Apart = 0.06f;

        /// <summary>The oval the eye shaders draw, as a fan round its middle.</summary>
        static IrisPiece Disc(Vector3 at, float half, float width = 1f, float taper = 0f, float turn = 0f, float up = 0f, int corners = 32, bool back = false)
        {
            var points = new List<Vector3> { Vector3.zero };
            for (int i = 0; i < corners; i++)
            {
                float a = i * 2f * Mathf.PI / corners, y = Mathf.Sin(a);
                points.Add(new Vector3(Mathf.Cos(a) * width * (1f + taper * y), y, 0f) * half);
            }
            var rotation = Quaternion.Euler(-up, turn, 0f);
            var triangles = new List<int>();
            for (int i = 0; i < corners; i++) triangles.AddRange(new[] { 0, 1 + (i + 1) % corners, 1 + i });
            float facing = (rotation * Vector3.forward).z * (back ? -1f : 1f);
            return new IrisPiece
            {
                points = points.Select(p => at + rotation * p).ToArray(), vertices = Enumerable.Range(0, points.Count).ToArray(),
                triangles = triangles.ToArray(), facing = points.Select(_ => facing).ToArray(),
            };
        }

        static IrisPiece Square(Vector3 at, float half) => new IrisPiece
        {
            points = Enumerable.Range(0, 25).Select(i => at + new Vector3(i % 5 - 2, i / 5 - 2, 0f) * (half / 2f)).ToArray(), vertices = Enumerable.Range(0, 25).ToArray(),
            triangles = Enumerable.Range(0, 16).SelectMany(i => { int p = i / 4 * 5 + i % 4; return new[] { p, p + 5, p + 1, p + 1, p + 5, p + 6 }; }).ToArray(),
            facing = Enumerable.Repeat(1f, 25).ToArray(),
        };

        [TestCase(1f, 0f)]
        [TestCase(0.8f, 0f)]
        [TestCase(0.9f, 0.1f)]
        [TestCase(0.8f, -0.05f)]
        public void AnOvalIsMeasuredTheWayTheShadersDrawIt(float width, float taper)
        {
            var fit = EyeIris.Find(new[] { Disc(new Vector3(0.002f, 0.001f, 0.02f), 0.014f, width, taper) }, Vector3.zero, Apart);
            Assert.IsNotNull(fit);
            Assert.AreEqual(0.014f, fit.halfHeight, 0.0002f);
            Assert.AreEqual(width, fit.width, 0.015f);
            Assert.AreEqual(taper, fit.taper, 0.02f);
            Assert.Less(Vector3.Distance(new Vector3(0.002f, 0.001f, 0.02f), fit.centre), 0.0002f);
        }

        [TestCase(0.01f)]
        [TestCase(1f)]
        [TestCase(30f)]
        public void TheSizeOfTheAvatarDoesNotMatter(float scale)
        {
            var fit = EyeIris.Find(new[] { Disc(new Vector3(0f, 0f, 0.02f) * scale, 0.014f * scale, 0.85f, 0.05f, 12f, -8f) }, Vector3.zero, Apart * scale);
            Assert.IsNotNull(fit);
            Assert.AreEqual(0.014f, fit.halfHeight / scale, 0.0002f);
            Assert.AreEqual(0.85f, fit.width, 0.015f);
        }

        [Test]
        public void ATurnedIrisKeepsItsSizeAndGivesItsAngle()
        {
            var fit = EyeIris.Find(new[] { Disc(new Vector3(0f, 0f, 0.02f), 0.014f, 0.9f, 0f, 14f, -9f) }, Vector3.zero, Apart);
            Assert.AreEqual(0.9f, fit.width, 0.015f);
            Assert.Less(Vector3.Angle(Quaternion.Euler(9f, 14f, 0f) * Vector3.forward, fit.normal), 0.5f);
        }

        [Test]
        public void TheFrontMostIrisWinsOverASpareInTheHead()
        {
            var iris = Disc(new Vector3(0f, 0f, 0.02f), 0.014f);
            var spare = Disc(new Vector3(0f, 0f, 0.01f), 0.016f);
            Assert.AreSame(iris, EyeIris.Find(new[] { spare, iris }, Vector3.zero, Apart).piece);
        }

        [Test]
        public void AnIrisBehindAPaintedEyeballIsRefused()
        {
            var spare = Disc(new Vector3(0f, 0f, 0.01f), 0.012f);
            Assert.IsNotNull(EyeIris.Find(new[] { spare }, Vector3.zero, Apart));
            Assert.IsNull(EyeIris.Find(new[] { spare, Square(new Vector3(0f, 0f, 0.02f), 0.02f) }, Vector3.zero, Apart));
        }

        [Test]
        public void WhatIsNoIrisIsLeftAlone()
        {
            Assert.IsNull(EyeIris.Find(new[] { Square(new Vector3(0f, 0f, 0.02f), 0.014f) }, Vector3.zero, Apart), "a square");
            Assert.IsNull(EyeIris.Find(new[] { Disc(new Vector3(0f, 0f, 0.02f), 0.014f, back: true) }, Vector3.zero, Apart), "seen from behind");
            Assert.IsNull(EyeIris.Find(new[] { Disc(new Vector3(0f, 0f, 0.02f), 0.003f) }, Vector3.zero, Apart), "a highlight");
            Assert.IsNull(EyeIris.Find(new[] { Disc(new Vector3(0f, 0.04f, 0.02f), 0.014f) }, Vector3.zero, Apart), "too far from the eye");
        }

        /// <summary>A half ball that bulges out of the face, or a hollow one (the inside of a socket).</summary>
        static IrisPiece Ball(Vector3 at, float radius, float flat = 1f, bool hollow = false)
        {
            const int rings = 6, corners = 16;
            var points = new List<Vector3> { Vector3.forward };
            for (int r = 1; r <= rings; r++)
                for (int i = 0; i < corners; i++)
                {
                    float down = r * Mathf.PI / 2f / rings, a = i * 2f * Mathf.PI / corners;
                    points.Add(new Vector3(Mathf.Cos(a) * Mathf.Sin(down), Mathf.Sin(a) * Mathf.Sin(down), Mathf.Cos(down)));
                }
            int At(int ring, int i) => ring == 0 ? 0 : 1 + (ring - 1) * corners + i % corners;
            var triangles = new List<int>();
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < corners; i++)
                {
                    if (r > 0) triangles.AddRange(new[] { At(r, i), At(r, i + 1), At(r + 1, i) });
                    triangles.AddRange(new[] { At(r, i + 1), At(r + 1, i + 1), At(r + 1, i) });
                }
            float way = hollow ? -1f : 1f;
            return new IrisPiece
            {
                points = points.Select(p => at + new Vector3(p.x, p.y, p.z * flat * way) * radius).ToArray(), vertices = Enumerable.Range(0, points.Count).ToArray(),
                triangles = triangles.ToArray(), facing = points.Select(p => p.z).ToArray(),
            };
        }

        [TestCase(0.05f)]
        [TestCase(1f)]
        [TestCase(30f)]
        public void AnEyeballIsKnownByItsForm(float scale)
        {
            float apart = Apart * scale;
            Vector3 bone = new Vector3(0f, 0.001f, -0.002f) * scale;
            Assert.IsTrue(EyeIris.IsBall(Ball(bone, 0.02f * scale), apart));
            Assert.IsFalse(EyeIris.IsBall(Ball(bone, 0.02f * scale, hollow: true), apart), "the inside of a socket");
            Assert.IsFalse(EyeIris.IsBall(Ball(bone, 0.02f * scale, flat: 0.3f), apart), "a curved lens");
            Assert.IsFalse(EyeIris.IsBall(Ball(bone, 0.004f * scale), apart), "a pearl");
            Assert.IsFalse(EyeIris.IsBall(Disc(bone, 0.02f * scale), apart), "a flat iris");
            Assert.IsFalse(EyeIris.IsBall(Square(bone, 0.02f * scale), apart), "a flat sheet");
        }

        [TestCase(0.1f)]
        [TestCase(0.35f)]
        [TestCase(0.6f)]
        public void AnEyeballWithAHollowForTheIrisIsStillABall(float deep)
        {
            var ball = Ball(Vector3.zero, 0.02f);
            for (int i = 0; i < ball.points.Length; i++)
            {
                Vector3 p = ball.points[i] / 0.02f;
                float share = ((Vector2)p).magnitude / 0.6f;
                if (share < 1f) ball.points[i] = new Vector3(p.x, p.y, 0.8f - deep * (1f - share * share)) * 0.02f;
            }
            Assert.IsTrue(EyeIris.IsBall(ball, Apart));
            Assert.IsNull(EyeIris.Find(new[] { ball }, Vector3.zero, Apart), "the ball itself is no iris");
        }

        [TestCase(0.1f)]
        [TestCase(0.4f)]
        public void AnIrisThatGoesInLikeABowlIsNoBall(float deep)
        {
            var bowl = Ball(Vector3.zero, 0.014f, flat: deep, hollow: true);
            for (int i = 0; i < bowl.facing.Length; i++) bowl.facing[i] = 1f;
            Assert.IsFalse(EyeIris.IsBall(bowl, Apart));
            Assert.IsNotNull(EyeIris.Find(new[] { bowl }, Vector3.zero, Apart));
        }

        // Measured on real avatars, in iris heights: the iris's angles and width, then the piece's place and size.
        [TestCase(true, 12.5f, -9.0f, 0.76f, -0.042f, -0.071f, -0.036f, 0.208f, 0.316f, TestName = "The new eye replaces a pupil")]
        [TestCase(true, 10.1f, -8.0f, 0.87f, -0.082f, -0.021f, -0.077f, 0.262f, 0.342f, TestName = "The new eye replaces a pupil deep in the iris")]
        [TestCase(true, 13.9f, -8.9f, 0.87f, 0.015f, 0.061f, 0.101f, 0.053f, 0.046f, TestName = "The new eye replaces a highlight in front of the pupil")]
        [TestCase(true, 16.0f, -10.5f, 0.99f, -0.136f, 0.227f, 0.150f, 0.194f, 0.208f, TestName = "The new eye replaces a big highlight toward the nose")]
        [TestCase(true, 16.0f, -10.5f, 0.99f, -0.163f, -0.384f, 0.014f, 0.043f, 0.069f, TestName = "The new eye replaces a small highlight at the bottom")]
        [TestCase(true, 12.5f, -9.0f, 0.76f, -0.297f, -0.258f, 0.045f, 0.067f, 0.050f, TestName = "The new eye replaces a small highlight on the edge")]
        [TestCase(true, 13.1f, -13.2f, 0.91f, 0.349f, -0.168f, -0.080f, 0.173f, 0.113f, TestName = "The new eye replaces a highlight away from the nose")]
        [TestCase(true, 6.7f, -7.1f, 0.98f, 0.456f, -0.046f, 0.006f, 0.137f, 0.082f, TestName = "The new eye replaces a highlight over the edge")]
        [TestCase(false, 10.1f, -8.0f, 0.87f, 0.200f, 0.231f, 0.085f, 0.284f, 0.196f, TestName = "The new eye keeps a lash over the iris")]
        [TestCase(false, 10.1f, -8.0f, 0.87f, 0.198f, 0.237f, 0.074f, 0.309f, 0.215f, TestName = "The new eye keeps a lash's white outline")]
        [TestCase(false, 14.2f, -8.3f, 0.94f, 0.266f, -0.397f, 0.051f, 0.299f, 0.147f, TestName = "The new eye keeps a wide lower lash")]
        [TestCase(false, 13.1f, -13.2f, 0.91f, 0.040f, -0.481f, 0.060f, 0.052f, 0.123f, TestName = "The new eye keeps a thin lower lash")]
        [TestCase(false, 16.0f, -10.5f, 0.99f, 0.105f, -0.521f, 0.055f, 0.095f, 0.081f, TestName = "The new eye keeps a short lower lash")]
        [TestCase(false, 12.3f, -8.9f, 0.76f, 0.123f, -0.489f, -0.038f, 0.078f, 0.064f, TestName = "The new eye keeps a lash flat on the iris's edge")]
        public void WhatLiesOnTheIrisGoesAndLashesStay(bool goes, float turn, float up, float width, float x, float y, float z, float wide, float tall)
        {
            var iris = new IrisFit { normal = Quaternion.Euler(-up, turn, 0f) * Vector3.forward, halfHeight = 0.014f, width = width };
            var corners = from i in new[] { -0.5f, 0.5f } from j in new[] { -0.5f, 0.5f } select new Vector3(x + i * wide, y + j * tall, z) * 0.028f;
            Assert.AreEqual(goes, EyeIris.Replaces(new IrisPiece { points = corners.ToArray() }, iris));
        }

        [Test]
        public void AClickDecides()
        {
            var iris = Disc(new Vector3(0f, 0f, 0.02f), 0.014f);
            var clicked = Disc(new Vector3(0f, 0.04f, 0.01f), 0.01f);
            Assert.AreSame(clicked, EyeIris.Find(new[] { iris, clicked }, Vector3.zero, Apart, new[] { clicked }).piece);
        }
    }

    /// <summary>"Match the avatar's iris" on an avatar with oval irises.</summary>
    public class MatchIrisTests
    {
        const float Half = 0.012f, Width = 0.8f, Taper = 0.06f, Depth = 0.0735f;

        TestAvatar a;
        int left, right;

        [SetUp]
        public void SetUp()
        {
            a = new TestAvatar();
            left = Iris(-1f); right = Iris(1f);
            a.eye.shader = a.EyeShader();
            a.eye.SetFloat("_TE_EyeWidth", 1f);
        }

        [TearDown] public void TearDown() => a.Dispose();

        int Iris(float side, float turn = 0f)
        {
            const int corners = 32;
            var v = new List<Vector3> { Vector3.zero };
            for (int i = 0; i < corners; i++)
            {
                float t = i * 2f * Mathf.PI / corners, y = Mathf.Sin(t);
                v.Add(new Vector3(Mathf.Cos(t) * Width * (1f + Taper * y), y, 0f) * Half);
            }
            var triangles = new List<int>();
            for (int i = 0; i < corners; i++) triangles.AddRange(new[] { 0, 1 + i, 1 + (i + 1) % corners });
            var turned = Quaternion.Euler(0f, turn * side, 0f);
            return a.AddPart(v.Select(p => new Vector3(side * 0.03f, 1.55f, Depth) + turned * p).ToList(), triangles, side < 0f ? 1 : 2);
        }

        EyeInstallerCore.Options Match(bool deform = false) { var o = a.Options(deform); o.matchIris = true; return o; }
        Result Install(bool deform = false) => EyeInstallerCore.Install(a.root, a.Detect(), Match(deform));
        Transform Eye(string label) => a.Marker.createdEyes.Find(c => c.label == label).go.transform;

        [Test]
        public void ThePlacedEyesTakeSizeShapeAndPlace()
        {
            Assert.AreEqual(Result.Installed, Install());
            Assert.IsTrue(a.Marker.matched);
            foreach (var label in new[] { "L", "R" })
            {
                var eye = Eye(label);
                float side = label == "L" ? -1f : 1f;
                Assert.AreEqual(4f * Half, eye.lossyScale.x, 0.0006f, "the shaders draw the outline at half the picture");
                Assert.AreEqual(4f * Half, eye.lossyScale.y, 0.0006f);
                Assert.Less(Vector3.Distance(new Vector3(side * 0.03f, 1.55f, Depth), eye.position), 0.0006f);
                var worn = eye.GetComponent<MeshRenderer>().sharedMaterial;
                Assert.AreEqual(Width, worn.GetFloat("_TE_EyeWidth"), 0.015f);
                Assert.AreEqual(Taper, worn.GetFloat("_TE_EyeEgg"), 0.02f);
            }
            var now = a.Posed(Enumerable.Range(left, 33).Concat(Enumerable.Range(right, 33)));
            Assert.IsTrue(now.All(p => p.z < Depth - 0.01f), "the old irises are folded into the head");
        }

        [Test]
        public void AClickOnAnotherPartIsTakenAtItsWord()
        {
            var shine = new Dictionary<string, int>();
            foreach (float side in new[] { -1f, 1f })
            {
                const int around = 24, rings = 10;
                var v = new List<Vector3>();
                var t = new List<int>();
                for (int r = 0; r <= rings; r++)
                    for (int i = 0; i < around; i++)
                        v.Add(new Vector3(side * 0.03f, 1.55f, 0.05f) + Quaternion.Euler(0f, 0f, i * 360f / around) * Quaternion.Euler(0f, 1f + 89f * r / rings, 0f) * Vector3.forward * 0.02f);
                for (int i = 0; i < rings * around; i++)
                {
                    int next = i % around == around - 1 ? i + 1 - around : i + 1;
                    t.AddRange(new[] { i, i + around, next + around, i, next + around, next });
                }
                a.AddPart(v, t, side < 0f ? 1 : 2);
                var at = new Vector3(side * 0.028f, 1.555f, Depth + 0.001f);
                shine[side < 0f ? "L" : "R"] = a.AddPart(new List<Vector3> { at, at + Vector3.right * 0.002f, at + new Vector3(0.002f, 0.002f, 0f), at + Vector3.up * 0.002f }, new List<int> { 0, 1, 2, 0, 2, 3 }, side < 0f ? 1 : 2);
            }
            Install();
            Assert.IsTrue(a.Marker.matched, "the ball behind the iris does not matter");
            EyeInstallerCore.Apply(a.root, () => a.Detect().ConvertAll(d => { d.seeds = new List<IslandPick> { new IslandPick { renderer = a.body, vertex = shine[d.label] } }; return d; }), Match(), out _);
            Assert.IsFalse(a.Marker.matched, "the creator said that this is the eye");
        }

        [TestCase(0.05f)]
        [TestCase(0.25f)]
        [TestCase(5f)]
        public void AScaledAvatarHasAnIrisToo(float scale)
        {
            a.root.transform.localScale = Vector3.one * scale;
            Assert.AreEqual(Result.Installed, Install());
            Assert.IsTrue(a.Marker.matched);
            Assert.AreEqual(4f * Half, Eye("L").lossyScale.y / scale, 0.0006f);
            Assert.AreEqual(Width, Eye("L").GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_TE_EyeWidth"), 0.015f);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheEyeGoesFromTheIrissShapeToACircleInsideIt(bool deform)
        {
            foreach (float round in new[] { 0f, 0.5f, 1f })
            {
                var options = Match(deform);
                options.roundness = round;
                EyeInstallerCore.Apply(a.root, a.Detect, options, out _);
                Assert.IsTrue(a.Marker.matched);
                Assert.AreEqual(round, EyeInstallerCore.FromRecipe(a.Marker.recipe).roundness);

                float width = Mathf.Lerp(Width, 1f, round), half = Half * Width / width;   // as wide as the iris all along
                var worn = deform ? a.body.sharedMaterials.Last() : Eye("L").GetComponent<MeshRenderer>().sharedMaterial;
                Assert.AreEqual(width, worn.GetFloat("_TE_EyeWidth"), 0.015f);
                Assert.AreEqual(Taper * (1f - round), worn.GetFloat("_TE_EyeEgg"), 0.02f);
                if (!deform) Assert.AreEqual(4f * half, Eye("L").lossyScale.y, 0.0008f);
                else Assert.AreEqual(0.5f + 0.25f * 1.04f * Half / half, Enumerable.Range(left, 33).Max(i => a.body.sharedMesh.uv[i].y), 0.006f, "drawn smaller on the same surface");
            }
        }

        [Test]
        public void AnEyeThatIsAlwaysRoundIgnoresTheRoundness()
        {
            a.eye.shader = a.StencilShader();
            Install();
            Vector3 size = Eye("L").lossyScale;
            var options = Match();
            options.roundness = 1f;
            EyeInstallerCore.Apply(a.root, a.Detect, options, out _);
            Assert.Less(Vector3.Distance(size, Eye("L").lossyScale), 1e-6f);
        }

        [Test]
        public void ATurnedIrisTurnsTheEye()
        {
            a.Dispose(); a = new TestAvatar();
            Iris(-1f, 12f); Iris(1f, 12f);
            a.eye.shader = a.EyeShader();
            Install();
            foreach (var side in new[] { -1f, 1f })
                Assert.Less(Vector3.Angle(Quaternion.Euler(0f, 12f * side, 0f) * Vector3.forward, -Eye(side < 0f ? "L" : "R").forward), 0.6f);
        }

        [Test]
        public void TheCreatorsMaterialStaysAsItIsAndTheAvatarHasACopy()
        {
            Install();
            var worn = Eye("L").GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreNotSame(a.eye, worn);
            Assert.AreEqual(1f, a.eye.GetFloat("_TE_EyeWidth"));
            Assert.AreEqual(a.eye, a.Marker.recipe.material);
            Assert.AreEqual(worn, a.Marker.recipe.variant);
            Assert.IsTrue(TestAvatar.OnDisk(worn));

            a.eye.SetColor("_Color", Color.red);
            Assert.AreNotEqual(Color.red, worn.GetColor("_Color"));
            Assert.AreEqual(Width, worn.GetFloat("_TE_EyeWidth"), 0.015f);
        }

        [Test]
        public void ARebuildKeepsWhatWasChangedOnTheAvatarsMaterial()
        {
            Install();
            var worn = a.Marker.recipe.variant;
            worn.SetColor("_Color", Color.green);
            EyeReapplyHandler.Rebuild(a.root, out bool ok);
            Assert.IsTrue(ok);
            Assert.AreEqual(worn, Eye("R").GetComponent<MeshRenderer>().sharedMaterial);
            Assert.AreEqual(Color.green, worn.GetColor("_Color"));
        }

        [Test]
        public void AReusedIrisIsDrawnToItsOwnEdge()
        {
            Assert.AreEqual(Result.Installed, Install(deform: true));
            var mesh = a.body.sharedMesh;
            var uv = mesh.uv;
            var drawn = new HashSet<int>(mesh.GetTriangles(mesh.subMeshCount - 1));
            CollectionAssert.IsSubsetOf(Enumerable.Range(left, 33), drawn);
            Assert.AreEqual(66, drawn.Count, "only the two irises");
            Assert.AreEqual(0.5f + 0.25f * 1.04f, Enumerable.Range(left, 33).Max(i => uv[i].y), 0.004f);
            Assert.AreEqual(0.5f - 0.25f * 1.04f, Enumerable.Range(left, 33).Min(i => uv[i].y), 0.004f);
            Assert.AreEqual(1.04f * Half, a.Posed(Enumerable.Range(left, 33)).Max(p => p.y) - 1.55f, 0.0002f);
            Assert.AreEqual(Width, a.body.sharedMaterials.Last().GetFloat("_TE_EyeWidth"), 0.015f);
        }

        [Test]
        public void FineTuningWithoutAChangeLeavesTheEyesInPlace()
        {
            Install();
            Vector3 at = Eye("L").position, size = Eye("L").localScale;
            EyeInstallerCore.Refit(a.root, EyeInstallerCore.FromRecipe(a.Marker.recipe));
            Assert.Less(Vector3.Distance(at, Eye("L").position), 1e-5f);
            Assert.Less(Vector3.Distance(size, Eye("L").localScale), 1e-5f);

            var round = Match();
            round.roundness = 1f;
            EyeInstallerCore.Apply(a.root, a.Detect, round, out _);
            size = Eye("L").localScale;
            EyeInstallerCore.Refit(a.root, EyeInstallerCore.FromRecipe(a.Marker.recipe));
            Assert.Less(Vector3.Distance(size, Eye("L").localScale), 1e-5f);
        }

        [Test]
        public void WithoutAnIrisTheEyeIsPlacedAsBefore()
        {
            a.Dispose(); a = new TestAvatar();   // square eyes
            a.Install();
            Vector3 at = Eye("L").position, size = Eye("L").localScale;
            EyeInstallerCore.Apply(a.root, a.Detect, Match(), out _);
            Assert.IsFalse(a.Marker.matched);
            Assert.IsFalse(a.Marker.eyeballs);
            Assert.AreEqual(a.eye, Eye("L").GetComponent<MeshRenderer>().sharedMaterial);
            Assert.Less(Vector3.Distance(at, Eye("L").position), 1e-6f);
            Assert.Less(Vector3.Distance(size, Eye("L").localScale), 1e-6f);
        }

        [Test]
        public void EyesThatTouchAreReported()
        {
            a.Dispose(); a = new TestAvatar();
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            Assert.IsFalse(preview.tooBig);
            preview.Restore();

            // Spare irises parked in the head above and below the eye, so their middle is the eye's own.
            foreach (float side in new[] { -1f, 1f })
                foreach (float up in new[] { -0.05f, 0.05f }) a.AddPart(new Vector3(side * 0.03f, 1.55f + up, 0.02f), 0.005f, 3, side < 0f ? 1 : 2);
            preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            Assert.IsFalse(preview.matched);
            Assert.IsFalse(preview.eyeballs);
            Assert.IsTrue(preview.tooBig);
            preview.Restore();
        }

        [Test]
        public void PaintedEyeballsAreReported()
        {
            a.Dispose(); a = new TestAvatar();
            foreach (float side in new[] { -1f, 1f })
            {
                const int corners = 16, rings = 5;
                var v = new List<Vector3>(); var t = new List<int>();
                for (int r = 0; r <= rings; r++)
                    for (int i = 0; i < corners; i++)
                    {
                        float down = Mathf.Max(0.02f, r * Mathf.PI / 2f / rings), turn = i * 2f * Mathf.PI / corners;
                        v.Add(new Vector3(side * 0.03f, 1.55f, 0.06f) + new Vector3(Mathf.Cos(turn) * Mathf.Sin(down), Mathf.Sin(turn) * Mathf.Sin(down), Mathf.Cos(down)) * 0.018f);
                        if (r == rings) continue;
                        int p = r * corners + i, q = r * corners + (i + 1) % corners;
                        t.AddRange(new[] { p, p + corners, q, q, p + corners, q + corners });
                    }
                a.AddPart(v, t, side < 0f ? 1 : 2);
            }
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            Assert.IsFalse(preview.matched);
            Assert.IsTrue(preview.eyeballs);
            preview.Restore();
            Install();
            Assert.IsTrue(a.Marker.eyeballs);
        }

        [Test]
        public void ThePreviewLeavesNothingBehind()
        {
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Match());
            Assert.IsTrue(preview.matched);
            var worn = preview.eyes[0].GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(Width, worn.GetFloat("_TE_EyeWidth"), 0.015f);
            preview.Restore();
            Assert.IsTrue(worn == null);
            Assert.IsTrue(a.eye != null);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.IsEmpty(a.NewMaterialFiles());
        }

        [Test]
        public void AnIrisThatShowsThroughTheHairKeepsDoingSo()
        {
            a.face.shader = a.EyeShader();
            a.face.renderQueue = 2450;
            a.face.SetFloat("_TE_StencilRef", 7f);
            Assert.IsFalse(EyeMaterial.TakesStencil(a.face, a.Keep(new Material(Shader.Find("Standard")))));
            Assert.IsFalse(EyeMaterial.TakesStencil(a.face, null));

            var hairy = a.Keep(new Material(a.StencilShader()) { renderQueue = 2461 });
            hairy.SetFloat("_StencilRef", 5f); hairy.SetFloat("_StencilPass", 2f);
            Assert.IsTrue(EyeMaterial.TakesStencil(a.face, hairy));
            EyeMaterial.TakeStencil(a.eye, hairy);
            Assert.AreEqual(2461, a.eye.renderQueue);
            Assert.AreEqual(5f, a.eye.GetFloat("_TE_StencilRef"));
            Assert.AreEqual(2f, a.eye.GetFloat("_TE_StencilPass"));
        }

        [Test]
        public void InstallsAndPresetsFromBeforeStayRound()
        {
            Assert.IsFalse(EyeInstallerCore.FromRecipe(new DocMeEyeRecipe()).matchIris);
            Assert.IsFalse(a.Keep(ScriptableObject.CreateInstance<DocMeEyePreset>()).matchIris);
        }
    }
}
