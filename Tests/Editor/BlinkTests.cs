using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Result = DocMe.EyeInstaller.EyeInstallerCore.InstallResult;

namespace DocMe.EyeInstaller.Tests
{
    public class BlinkTests
    {
        TestAvatar a;

        [TearDown] public void TearDown() => a.Dispose();

        EyeInstallerCore.Options React(bool deform) { var o = a.Options(deform); o.reactToBlink = true; return o; }
        Result Install(bool deform) => EyeInstallerCore.Install(a.root, a.Detect(), React(deform));

        // What the eye shaders read on the drawn mesh: how far each eye's lid is shut (x the left eye, y the right).
        Vector2 Lids(params SkinnedMeshRenderer[] drawn)
        {
            var read = new Dictionary<bool, List<float>> { [true] = new List<float>(), [false] = new List<float>() };
            foreach (var r in drawn.Length > 0 ? drawn : new[] { a.body })
            {
                var baked = new Mesh();
                r.BakeMesh(baked);
                var marks = new List<Vector4>();
                r.sharedMesh.GetUVs(3, marks);
                Vector3[] v = baked.vertices, n = baked.normals;
                var t = baked.tangents;
                for (int i = 0; i < marks.Count; i++)
                {
                    if (marks[i].z < 0.5f) continue;
                    Vector3 tangent = ((Vector3)t[i]) / ((Vector3)t[i]).magnitude;
                    float along = Vector3.Dot(n[i], tangent);
                    read[r.transform.TransformPoint(v[i]).x < 0f].Add(along / (n[i] - tangent * along).magnitude);
                }
                Object.DestroyImmediate(baked);
            }
            foreach (var side in read.Values)
            {
                Assert.IsNotEmpty(side);
                Assert.Less(side.Max() - side.Min(), 0.01f, "one value for the whole eye");
            }
            return new Vector2(read[true].Average(), read[false].Average());
        }

        void Set(string shape, float weight) => a.body.SetBlendShapeWeight(a.body.sharedMesh.GetBlendShapeIndex(shape), weight);

        void AssertLids(float left, float right, string message)
        {
            var lids = Lids();
            Assert.AreEqual(left, lids.x, 0.02f, message + ", left eye");
            Assert.AreEqual(right, lids.y, 0.02f, message + ", right eye");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EveryShapeThatClosesAnEyeReachesThatEye(bool deform)
        {
            a = new TestAvatar(blink: true);
            Assert.AreEqual(Result.Installed, Install(deform));

            AssertLids(0f, 0f, "open");
            foreach (var (shape, left, right) in new[] { ("Blink", 1f, 1f), ("Left only", 0.9f, 0f), ("Squint", 0f, 0f), ("Wide", 0f, 0f), ("Brows", 0f, 0f) })
            {
                Set(shape, 100f);
                AssertLids(left, right, shape);
                Set(shape, 0f);
            }
            Set("Blink", 50f);
            AssertLids(0.5f, 0.5f, "half way");
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void WithFaceTrackingEachEyeShutsWithItsOwnShape(bool formula, bool deform)
        {
            a = new TestAvatar(blink: true);
            if (!a.BlinkWithFaceTracking(formula)) Assert.Ignore("the avatars SDK has no face tracking");
            Assert.IsTrue(EyeBlink.TryFind(a.root, out var face, out var shapes));
            Assert.AreEqual(a.body, face);
            CollectionAssert.AreEqual(new[] { "Left only", "Right only" }, shapes.Select(a.source.GetBlendShapeName));

            Assert.AreEqual(Result.Installed, Install(deform));
            foreach (var (shape, left, right) in new[] { ("Left only", 1f, 0f), ("Right only", 0f, 1f), ("Blink", 1f, 1f), ("Squint", 0f, 0f) })
            {
                Set(shape, 100f);
                AssertLids(left, right, shape);
                Set(shape, 0f);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AFaceThatRestsHalfShutCountsAsOpen(bool deform)
        {
            a = new TestAvatar(blink: true);
            Set("Blink", 40f);
            Install(deform);
            AssertLids(0f, 0f, "at rest");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheFaceItselfStaysAsItWas(bool deform)
        {
            a = new TestAvatar(blink: true);
            Install(deform);
            Mesh was = a.source, now = a.body.sharedMesh;
            int skin = a.eyeVertex;   // the face sheet comes first
            Vector3[] v0 = new Vector3[was.vertexCount], n0 = new Vector3[was.vertexCount], t0 = new Vector3[was.vertexCount];
            Vector3[] v1 = new Vector3[now.vertexCount], n1 = new Vector3[now.vertexCount], t1 = new Vector3[now.vertexCount];
            for (int s = 0; s < was.blendShapeCount; s++)
            {
                Assert.AreEqual(was.GetBlendShapeName(s), now.GetBlendShapeName(s), "VRChat finds the blink by its number");
                was.GetBlendShapeFrameVertices(s, 0, v0, n0, t0);
                now.GetBlendShapeFrameVertices(s, 0, v1, n1, t1);
                CollectionAssert.AreEqual(v0.Take(skin), v1.Take(skin));
                CollectionAssert.AreEqual(n0.Take(skin), n1.Take(skin));
            }
            CollectionAssert.AreEqual(was.vertices.Take(skin), now.vertices.Take(skin));
            CollectionAssert.AreEqual(was.normals.Take(skin), now.normals.Take(skin));
            CollectionAssert.AreEqual(was.boneWeights.Take(skin), now.boneWeights.Take(skin));
            Assert.AreEqual(a.eye, a.body.sharedMaterials.Last());
            Assert.AreEqual(now.subMeshCount, a.body.sharedMaterials.Length);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FlatEyesStandWhereTheirObjectsWould(bool eyesOnFace)
        {
            a = new TestAvatar(blink: true, eyesOnFace: eyesOnFace);
            var opt = a.Options();
            opt.angleOut = 12f; opt.rollOffset = 20f;
            var without = EyeInstallerCore.Install(a.root, a.Detect(), opt);
            Assert.AreEqual(2, a.Marker.createdEyes.Count);
            Turn();
            var objects = a.Marker.createdEyes.SelectMany(e => e.go.GetComponent<MeshFilter>().sharedMesh.vertices.Select(v => e.go.transform.TransformPoint(v))).ToList();
            var facing = a.Marker.createdEyes.SelectMany(e => e.go.GetComponent<MeshFilter>().sharedMesh.normals.Select(v => e.go.transform.TransformDirection(v))).ToList();
            Turn(back: true);
            EyeInstallerCore.Revert(a.root);

            opt.reactToBlink = true;
            Assert.AreEqual(without, EyeInstallerCore.Install(a.root, a.Detect(), opt));
            Assert.AreEqual(0, a.Marker.createdEyes.Count);
            Turn();
            var world = HideIslands.MeshBake.BakeWorldVertices(a.body, out var baked);
            var normals = baked.normals;
            Object.DestroyImmediate(baked);
            int first = world.Length - objects.Count;
            for (int i = 0; i < objects.Count; i++)
            {
                Assert.Less((world[first + i] - objects[i]).magnitude, 1e-5f);
                Assert.Greater(Vector3.Dot(a.body.transform.TransformDirection(normals[first + i]), facing[i]), 0.9999f);
            }
        }

        // The avatar looks aside with a turned head, so a wrong bone or bind pose shows.
        void Turn(bool back = false)
        {
            foreach (var bone in a.root.GetComponentsInChildren<Transform>())
                if (bone.name == "Head") bone.localRotation = back ? Quaternion.identity : Quaternion.Euler(10f, 25f, 0f);
                else if (bone.name.StartsWith("Eye_")) bone.localRotation = back ? Quaternion.identity : Quaternion.Euler(-8f, 15f, 0f);
        }

        [TestCase(false, true)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        public void UndoRedoAndRemoveBringBackTheWholeFace(bool deform, bool eyesOnFace)
        {
            a = new TestAvatar(blink: true, eyesOnFace: eyesOnFace);
            var bones = a.body.bones;
            Undo.IncrementCurrentGroup();
            Install(deform);
            var mesh = a.body.sharedMesh;
            var rig = a.body.bones;
            Assert.AreEqual(mesh.bindposes.Length, rig.Length);

            void IsOriginal(string when)
            {
                Assert.IsNull(a.Marker);
                Assert.AreEqual(a.source, a.body.sharedMesh, when);
                CollectionAssert.AreEqual(bones, a.body.bones);
                CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);
            }

            Undo.PerformUndo();
            IsOriginal("after undo");
            Undo.PerformRedo();
            Assert.AreEqual(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(rig, a.body.bones);
            Assert.AreEqual(a.eye, a.body.sharedMaterials.Last());
            AssertLids(0f, 0f, "after redo");

            EyeInstallerCore.Revert(a.root);
            IsOriginal("after Remove");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AFailedApplyKeepsTheEyes(bool deform)
        {
            a = new TestAvatar(blink: true);
            Install(deform);
            var mesh = a.body.sharedMesh;
            int files = a.NewMeshFiles().Count;

            Assert.AreEqual(Result.NoEyes, EyeInstallerCore.Apply(a.root, () => new List<EyeData>(), React(deform), out _));

            Assert.AreEqual(mesh, a.body.sharedMesh);
            Assert.AreEqual(a.eye, a.body.sharedMaterials.Last());
            Assert.AreEqual(files, a.NewMeshFiles().Count);
        }

        [Test]
        public void ARebuildFromTheSavedSettingsReactsAgain()
        {
            a = new TestAvatar(blink: true);
            Install(false);
            Assert.AreEqual(1, a.NewMeshFiles().Count, "only the finished face is saved");
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(a.body.sharedMesh));

            EyeReapplyHandler.Rebuild(a.root, out bool ok);

            Assert.IsTrue(ok);
            Set("Blink", 100f);
            AssertLids(1f, 1f, "after the rebuild");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheOriginalEyesShowOnTheirOwnMeshAndBones(bool eyesOnFace)
        {
            a = new TestAvatar(blink: true, eyesOnFace: eyesOnFace);
            var bones = a.body.bones;
            var eyes = a.Detect();
            var clicks = new[] { ("L", TestFace.LeftEye), ("R", TestFace.RightEye) }.ToDictionary(c => c.Item1,
                c => new List<HideIslands.IslandPick> { new HideIslands.IslandPick { renderer = a.body, vertex = c.Item2 } });
            EyeInstallerCore.AddPicks(a.root, eyes, clicks, null);
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Install(a.root, eyes, React(false)));
            var mesh = a.body.sharedMesh;
            var rig = a.body.bones;
            Assert.AreEqual(eyesOnFace ? 3 : 1, bones.Length);
            Assert.AreEqual(3, rig.Length);
            var view = new OriginalsView();

            view.Show(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(bones, a.body.bones);
            CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);

            view.End();
            Assert.AreEqual(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(rig, a.body.bones);
            CollectionAssert.AreEqual(new[] { a.face, a.eye }, a.body.sharedMaterials);
            Assert.AreEqual(100f, a.Weight("DocMe_HideEyes"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OneEyeIsReportedWithBlinkingToo(bool deform)
        {
            a = new TestAvatar(blink: true);
            Assert.AreEqual(Result.InstalledOneEye, EyeInstallerCore.Install(a.root, a.Detect().Take(1).ToList(), React(deform)));
        }

        [TestCase(0)]
        [TestCase(3)]
        public void AReusedEyeThatReactsStaysInPlaceWithShapesOn(int even)
        {
            a = new TestAvatar(blink: true);
            var eyes = Enumerable.Range(TestFace.LeftEye, 2 * TestFace.EyeSize).ToArray();
            var moves = new Vector3[a.source.vertexCount];
            foreach (int i in eyes) moves[i] = new Vector3(0.001f, 0.004f, 0f);
            a.source.AddBlendShapeFrame("Smile", 100f, moves, null, null);
            Set("Smile", 60f);
            Set("Blink", 40f);
            var before = a.Posed(eyes);
            var opt = React(true); opt.widthFactor = opt.heightFactor = 1f; opt.evenEyeShapes = even;

            Assert.AreEqual(Result.Installed, EyeInstallerCore.Install(a.root, a.Detect(), opt));

            var after = a.Posed(eyes);
            for (int i = 0; i < eyes.Length; i++) Assert.Less(Vector2.Distance(before[i], after[i]), 1e-5f);
            AssertLids(0f, 0f, "at rest");
            Set("Blink", 100f);
            AssertLids(0.6f, 0.6f, "from the rest on");
        }

        [Test]
        public void ANewSkinMaterialSurvivesRemove()
        {
            a = new TestAvatar(blink: true);
            Install(false);
            var tan = a.Keep(new Material(a.face) { name = "Tan" });
            a.body.sharedMaterials = new[] { tan, a.eye };
            EyeInstallerCore.Revert(a.root);
            CollectionAssert.AreEqual(new[] { tan }, a.body.sharedMaterials);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WithoutABlinkShapeTheEyesGoInAsUsual(bool deform)
        {
            a = new TestAvatar();
            Assert.AreEqual(Result.InstalledNoBlink, Install(deform));
            Assert.AreEqual(deform ? 0 : 2, a.Marker.createdEyes.Count);
            Assert.IsTrue(TestAvatar.OnDisk(a.body.sharedMesh));
        }
    }
}
