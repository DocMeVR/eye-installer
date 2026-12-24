using System.Collections.Generic;
using System.Linq;
using DocMe.HideIslands;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller.Tests
{
    public class OriginalsViewTests
    {
        TestAvatar a;
        OriginalsView view;

        [SetUp] public void SetUp() { a = new TestAvatar(); view = new OriginalsView(); }
        [TearDown] public void TearDown() => a.Dispose();

        void Install(bool deform = false, bool delete = false)
        {
            var opt = a.Options(deform); opt.deleteOriginal = delete;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            var mole = new IslandPick { renderer = a.body, vertex = a.moleVertex, point = a.Posed(new[] { a.moleVertex })[0] };
            Assert.IsTrue(HideIslandsCore.Apply(a.root, new List<IslandPick> { mole }, false, true, out _, out _, out _));
        }

        [Test]
        public void FoldedEyesUnfoldAndHiddenPartsStayHidden()
        {
            Install();
            view.Show(a.root);
            Assert.AreEqual(0f, a.Weight("DocMe_HideEyes"));
            Assert.AreEqual(100f, a.Weight("DocMe_HideIslands"));
            view.End();
            Assert.AreEqual(100f, a.Weight("DocMe_HideEyes"));
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void DeletedAndReusedEyesComeBackOnTheOriginalMesh(bool deform, bool delete)
        {
            Install(deform, delete);
            var mesh = a.body.sharedMesh;
            var materials = a.body.sharedMaterials;

            view.Show(a.root);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);

            view.End();
            Assert.AreEqual(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(materials, a.body.sharedMaterials);
            Assert.AreEqual(100f, a.Weight("DocMe_HideIslands"));
        }

        [Test]
        public void MaterialsTheCreatorSwappedStay()
        {
            Install(deform: true);
            var tan = a.Keep(new Material(a.face) { name = "Tan" });
            var pale = a.Keep(new Material(a.face) { name = "Pale" });
            a.body.sharedMaterials = new[] { tan, a.eye };

            view.Show(a.root);
            CollectionAssert.AreEqual(new[] { tan }, a.body.sharedMaterials);
            view.End();
            CollectionAssert.AreEqual(new[] { tan, a.eye }, a.body.sharedMaterials);

            view.Show(a.root);
            a.body.sharedMaterials = new[] { pale };
            view.End();
            CollectionAssert.AreEqual(new[] { pale, a.eye }, a.body.sharedMaterials);
            CollectionAssert.AreEqual(new[] { a.face, a.eye }, a.Marker.hiddenRenderers[0].modifiedMaterials, "the record keeps the installed look");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void APreviewOnAnInstalledAvatarHidesTheOldEyes(bool delete)
        {
            Install(delete: delete);
            var mesh = a.body.sharedMesh;
            view.Show(a.root);
            var old = Enumerable.Range(TestFace.LeftEye, TestFace.EyeSize).ToArray();
            var size = Size(a.Posed(old));
            Assert.Greater(size, 0.01f);

            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), a.Options());
            Assert.Less(Size(a.Posed(old)), 1e-4f, "folded to a point in the preview");
            Assert.AreEqual(2, preview.eyes.Count);

            preview.Restore();
            view.End();
            Assert.AreEqual(mesh, a.body.sharedMesh);
            Assert.AreEqual(100f, a.Weight("DocMe_HideIslands"));
            Assert.AreEqual(delete ? -1f : 100f, a.Weight("DocMe_HideEyes"));
        }

        static float Size(Vector3[] points) => points.Max(p => Vector3.Distance(p, points.Middle()));

        [Test]
        public void AnUndoneInstallStaysUndone()
        {
            Undo.IncrementCurrentGroup();
            a.Install(deform: true);
            view.Show(a.root);
            Assert.IsFalse(view.Outdated);

            Undo.PerformUndo();
            Assert.IsTrue(view.Outdated);
            view.End();
            Assert.IsFalse(view.Outdated);
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);
        }
    }
}
