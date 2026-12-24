using System.Collections.Generic;
using System.Linq;
using DocMe.HideIslands;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Result = DocMe.EyeInstaller.EyeInstallerCore.InstallResult;

namespace DocMe.EyeInstaller.Tests
{
    public class InstallTests
    {
        [TestCase("M_CyberCatEye", "DocMe/CyberCatEye", true)]
        [TestCase("M_CyberCatEye 1", "DocMe/CyberCatEye", false)]
        [TestCase("M_CyberCatEye", "Standard", false)]
        [TestCase("M_CyberCatEye", "DocMe/BasicAnimeEye", false)]
        [TestCase("M_SomeNewEye", "DocMe/SomeNewEye", true)]
        [TestCase("M_SomeHat", "DocMe/SomeHat", false)]
        [TestCase("CyberCatEye", "DocMe/CyberCatEye", false)]
        public void DefaultRequiresTheMatchingMaterialAndShader(string material, string shader, bool expected)
            => Assert.AreEqual(expected, EyeInstallerWindow.IsStockEye(material, shader));

        TestAvatar a;

        [SetUp] public void SetUp() => a = new TestAvatar();
        [TearDown] public void TearDown() => a.Dispose();

        Result Apply(EyeInstallerCore.Options opt, System.Func<List<EyeData>> detect = null)
            => EyeInstallerCore.Apply(a.root, detect ?? a.Detect, opt, out _);

        // Eyes whose centre sits half a metre above the face, so no eye surface is found there.
        static List<EyeData> OffTheFace(List<EyeData> eyes)
        {
            foreach (var d in eyes) d.centerWorld += Vector3.up * 0.5f;
            return eyes;
        }

        List<GameObject> Eyes() => a.Marker.createdEyes.Select(e => e.go).ToList();

        bool HideMole()
        {
            var pick = new IslandPick { renderer = a.body, vertex = a.moleVertex, point = a.body.transform.position };
            return HideIslandsCore.Apply(a.root, new List<IslandPick> { pick }, false, true, out _, out _, out _);
        }

        [Test]
        public void AFreshSocketInstallPlacesTwoEyesAndHidesTheOriginals()
        {
            Assert.AreEqual(Result.Installed, a.Install());
            Assert.AreEqual(2, a.Marker.createdEyes.Count);
            Assert.AreNotSame(a.source, a.body.sharedMesh, "the original eyes are hidden on a copy of the face mesh");
            Assert.IsTrue(TestAvatar.OnDisk(a.body.sharedMesh));
            Assert.IsTrue(TestAvatar.Watched(a.body.sharedMesh));
        }

        [Test]
        public void AFreshDeformInstallReshadesTheEyesOnTheFace()
        {
            Assert.AreEqual(Result.Installed, a.Install(deform: true));
            Assert.IsTrue(a.Marker.hiddenRenderers.Exists(h => h.reshaded));
            Assert.IsTrue(TestAvatar.OnDisk(a.body.sharedMesh));
            Assert.Contains(a.eye, a.body.sharedMaterials);
        }

        [Test]
        public void ApplyingChangesReplacesTheInstallAndKeepsTheOldMeshFile()
        {
            a.Install();
            var old = a.body.sharedMesh;
            var opt = a.Options(); opt.widthFactor = 1.6f;

            Assert.AreEqual(Result.Installed, Apply(opt));

            Assert.AreNotSame(old, a.body.sharedMesh);
            Assert.AreEqual(1.6f, a.Marker.widthFactor);
            Assert.IsTrue(TestAvatar.OnDisk(old), "Undo can still bring the old install back");
            Assert.IsTrue(TestAvatar.Watched(old), "the old file is deleted at the next editor start if nothing uses it");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AFailedApplyKeepsTheWorkingInstall(bool deform)
        {
            a.Install(deform);
            var mesh = a.body.sharedMesh;
            var materials = a.body.sharedMaterials;
            var eyes = Eyes();
            int files = a.NewMeshFiles().Count;

            Assert.AreEqual(Result.NoEyes, Apply(a.Options(deform), () => new List<EyeData>()));

            Assert.IsNotNull(a.Marker, "the install is still there");
            Assert.AreSame(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(materials, a.body.sharedMaterials);
            CollectionAssert.AreEqual(eyes, Eyes());
            Assert.IsTrue(eyes.All(e => e != null), "the placed eyes still exist");
            Assert.AreEqual(files, a.NewMeshFiles().Count, "no new file is left behind");
        }

        [Test]
        public void ADeformApplyThatFindsNoEyeSurfaceKeepsTheWorkingInstall()
        {
            a.Install(deform: true);
            var mesh = a.body.sharedMesh;
            int files = a.NewMeshFiles().Count;

            var result = Apply(a.Options(true), () => OffTheFace(a.Detect()));

            Assert.AreEqual(Result.NoEyeSurface, result);
            Assert.AreSame(mesh, a.body.sharedMesh);
            Assert.IsTrue(a.Marker.hiddenRenderers.Exists(h => h.reshaded));
            Assert.AreEqual(files, a.NewMeshFiles().Count);
        }

        [Test]
        public void AnErrorDuringApplyKeepsTheWorkingInstall()
        {
            a.Install();
            var mesh = a.body.sharedMesh;
            var eyes = Eyes();

            Result result;
            bool logs = Debug.unityLogger.logEnabled;
            Debug.unityLogger.logEnabled = false; // the error is expected, so it stays out of the Console
            try { result = Apply(a.Options(), () => throw new System.InvalidOperationException("test failure")); }
            finally { Debug.unityLogger.logEnabled = logs; }

            Assert.AreEqual(Result.Error, result);
            Assert.AreSame(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(eyes, Eyes());
            Assert.IsTrue(eyes.All(e => e != null));
        }

        [Test]
        public void AFailedFreshInstallLeavesTheAvatarAsItWas()
        {
            Assert.AreEqual(Result.NoEyeSurface, EyeInstallerCore.Install(a.root, OffTheFace(a.Detect()), a.Options(true)));

            Assert.IsNull(a.Marker);
            Assert.AreSame(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);
            Assert.AreEqual(0, a.NewMeshFiles().Count);
        }

        [Test]
        public void NoMaterialOrNoEyesChangesNothing()
        {
            var opt = a.Options(); opt.material = null;
            Assert.AreEqual(Result.NoMaterial, EyeInstallerCore.Install(a.root, a.Detect(), opt));
            Assert.AreEqual(Result.NoEyes, EyeInstallerCore.Install(a.root, new List<EyeData>(), a.Options()));
            Assert.IsNull(a.Marker);
            Assert.AreSame(a.source, a.body.sharedMesh);
            Assert.AreEqual(0, a.NewMeshFiles().Count);
        }

        [Test]
        public void RemoveKeepsTheMeshFileForUndo()
        {
            a.Install();
            var mesh = a.body.sharedMesh;

            EyeInstallerCore.Revert(a.root);

            Assert.IsNull(a.Marker);
            Assert.AreSame(a.source, a.body.sharedMesh);
            Assert.IsTrue(TestAvatar.OnDisk(mesh));
            Assert.IsTrue(TestAvatar.Watched(mesh));
        }

        [Test]
        public void UndoAndRedoOfRemoveWork()
        {
            a.Install();
            var mesh = a.body.sharedMesh;
            Undo.IncrementCurrentGroup();
            EyeInstallerCore.Revert(a.root);

            Undo.PerformUndo();
            Assert.IsNotNull(a.Marker, "undo brings the install back");
            Assert.AreSame(mesh, a.body.sharedMesh);
            Assert.IsTrue(TestAvatar.OnDisk(a.body.sharedMesh), "with its mesh");
            Assert.IsTrue(Eyes().All(e => e != null));

            Undo.PerformRedo();
            Assert.IsNull(a.Marker, "redo removes it again");
            Assert.AreSame(a.source, a.body.sharedMesh);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UndoAndRedoOfAFreshInstallWork(bool deform)
        {
            Undo.IncrementCurrentGroup();
            a.Install(deform);
            var mesh = a.body.sharedMesh;
            var materials = a.body.sharedMaterials;
            int eyes = a.Marker.createdEyes.Count;

            Undo.PerformUndo();
            Assert.IsNull(a.Marker);
            Assert.AreSame(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);

            Undo.PerformRedo();
            Assert.IsNotNull(a.Marker);
            Assert.AreSame(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(materials, a.body.sharedMaterials);
            Assert.AreEqual(eyes, Eyes().Count(e => e != null && e.transform.parent != null));
        }

        [Test]
        public void UndoOfApplyChangesBringsBackTheOldInstall()
        {
            a.Install();
            var old = a.body.sharedMesh;
            Undo.IncrementCurrentGroup();
            var opt = a.Options(); opt.widthFactor = 1.6f;
            Apply(opt);
            var applied = a.body.sharedMesh;

            Undo.PerformUndo();
            Assert.AreSame(old, a.body.sharedMesh);
            Assert.IsTrue(TestAvatar.OnDisk(old));
            Assert.AreEqual(1.3f, a.Marker.widthFactor);

            Undo.PerformRedo();
            Assert.AreSame(applied, a.body.sharedMesh);
            Assert.IsTrue(TestAvatar.OnDisk(applied));
        }

        [Test]
        public void UndoAndRedoOfApplyChangesKeepHiddenParts()
        {
            a.Install();
            HideMole();
            var old = a.body.sharedMesh;
            Undo.IncrementCurrentGroup();
            var opt = a.Options(); opt.widthFactor = 1.6f;
            Apply(opt);
            var applied = a.body.sharedMesh;

            Undo.PerformUndo();
            Assert.AreSame(old, a.body.sharedMesh);
            Assert.AreSame(old, a.root.GetComponent<DocMeIslandHide>().entries[0].modifiedMesh);

            Undo.PerformRedo();
            Assert.AreSame(applied, a.body.sharedMesh);
            Assert.AreSame(applied, a.root.GetComponent<DocMeIslandHide>().entries[0].modifiedMesh);
            Assert.AreEqual(1.6f, a.Marker.widthFactor);
        }

        [Test]
        public void RemovingEyesAndHiddenPartsIsOneUndoStep()
        {
            a.Install();
            HideMole();
            var mesh = a.body.sharedMesh;
            Undo.IncrementCurrentGroup();
            SafeEdit.Run("Remove DocMe Eyes", () => { HideIslandsCore.Revert(a.root); EyeInstallerCore.Revert(a.root); return true; }, out _);
            Assert.AreSame(a.source, a.body.sharedMesh);

            Undo.PerformUndo();
            Assert.IsNotNull(a.Marker);
            Assert.IsNotNull(a.root.GetComponent<DocMeIslandHide>());
            Assert.AreSame(mesh, a.body.sharedMesh);

            Undo.PerformRedo();
            Assert.IsNull(a.Marker);
            Assert.IsNull(a.root.GetComponent<DocMeIslandHide>());
            Assert.AreSame(a.source, a.body.sharedMesh);
        }

        [Test]
        public void RemovingFromOneCopyKeepsTheOtherCopysMeshes()
        {
            a.Install();
            var copy = a.Keep(Object.Instantiate(a.root));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, a.scene);
            var copyMesh = copy.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
            Assert.AreSame(a.body.sharedMesh, copyMesh, "copies share the generated mesh");

            EyeInstallerCore.Revert(a.root);

            Assert.IsTrue(TestAvatar.OnDisk(copyMesh));
            Assert.IsNotNull(copy.GetComponent<DocMeEyeInstall>());
        }

        [Test]
        public void AMissingGeneratedMeshIsFoundAndRebuilt()
        {
            a.Install();
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(a.body.sharedMesh));
            var handler = new EyeReapplyHandler();
            Assert.IsTrue(handler.HasMissingMesh(a.root));

            EyeReapplyHandler.Rebuild(a.root, out bool ok);

            Assert.IsTrue(ok);
            Assert.IsFalse(handler.HasMissingMesh(a.root));
            Assert.IsTrue(TestAvatar.OnDisk(a.body.sharedMesh));
            Assert.AreEqual(2, a.Marker.createdEyes.Count);
        }

        [Test]
        public void ApplyingChangesKeepsHiddenParts()
        {
            a.Install();
            Assert.IsTrue(HideMole());

            var opt = a.Options(); opt.widthFactor = 1.6f;
            Assert.AreEqual(Result.Installed, Apply(opt));

            var hide = a.root.GetComponent<DocMeIslandHide>();
            Assert.IsNotNull(hide, "the hidden part is hidden again");
            Assert.AreEqual(1, hide.picks.Count);
            Assert.AreSame(hide.entries[0].modifiedMesh, a.body.sharedMesh);
        }

        [Test]
        public void AFailedApplyKeepsHiddenParts()
        {
            a.Install();
            Assert.IsTrue(HideMole());
            var mesh = a.body.sharedMesh;

            Assert.AreEqual(Result.NoEyes, Apply(a.Options(), () => new List<EyeData>()));

            var hide = a.root.GetComponent<DocMeIslandHide>();
            Assert.IsNotNull(hide);
            Assert.AreEqual(1, hide.picks.Count);
            Assert.AreSame(mesh, a.body.sharedMesh);
        }

        [Test]
        public void AHideWithNothingUsableKeepsTheEarlierHiddenParts()
        {
            Assert.IsTrue(HideMole());
            var mesh = a.body.sharedMesh;

            Assert.IsFalse(HideIslandsCore.Apply(a.root, new List<IslandPick>(), false, true, out _, out _, out _));

            Assert.IsNotNull(a.root.GetComponent<DocMeIslandHide>());
            Assert.AreSame(mesh, a.body.sharedMesh);
        }
    }
}
