using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DocMe.HideIslands;
using DocMe.HideIslands.Tests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>The window's own logic, on a window that is never shown.</summary>
    public class WindowTests
    {
        const string E = "DocMe.EyeInstaller.", H = "DocMe.IslandHide.";
        static readonly string[] Strings = { E + "material", E + "eyeMesh", E + "avatar", E + "loadedInstall" };
        static readonly string[] Ints = { E + "evenEyeShapes", E + "rollMode", E + "socketRing" };
        static readonly string[] Floats = { E + "widthFactor", E + "heightFactor", E + "depthOffset", E + "verticalOffset", E + "horizontalOffset",
                                            E + "rollOffset", E + "rollRightOffset", E + "angleOut", E + "angleUp",
                                            E + "pupilIn", E + "pupilUp", E + "roundness" };
        static readonly string[] Bools = { E + "hideOriginal", E + "inSocket", E + "reuseEye", E + "flattenEye", E + "deleteOriginal", E + "sinkIntoHead",
                                           E + "dropBackFaces", E + "reactToBlink", E + "matchIris", E + "matchChoice", E + "socket", E + "lockAspect", E + "preview", H + "delete", H + "sink" };

        readonly List<System.Action> restore = new List<System.Action>();
        TestAvatar a;
        EyeInstallerWindow window;
        System.Func<GameObject> start;

        void Keep(string key, System.Func<System.Action> read) => restore.Add(EditorPrefs.HasKey(key) ? read() : () => EditorPrefs.DeleteKey(key));

        [SetUp]
        public void SetUp()
        {
            restore.Clear();
            foreach (var k in Strings) Keep(k, () => { var v = EditorPrefs.GetString(k); return () => EditorPrefs.SetString(k, v); });
            foreach (var k in Ints) Keep(k, () => { var v = EditorPrefs.GetInt(k); return () => EditorPrefs.SetInt(k, v); });
            foreach (var k in Floats) Keep(k, () => { var v = EditorPrefs.GetFloat(k); return () => EditorPrefs.SetFloat(k, v); });
            foreach (var k in Bools) Keep(k, () => { var v = EditorPrefs.GetBool(k); return () => EditorPrefs.SetBool(k, v); });
            foreach (var k in Strings.Concat(Ints).Concat(Floats).Concat(Bools)) EditorPrefs.DeleteKey(k);
            start = EyeInstallerWindow.StartAvatar;
            a = new TestAvatar();
            window = Open(null);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(window);
            EyeInstallerWindow.StartAvatar = start;
            a.Dispose();
            foreach (var r in restore) r();
        }

        static EyeInstallerWindow Open(GameObject avatar)
        {
            EyeInstallerWindow.StartAvatar = () => avatar;
            return ScriptableObject.CreateInstance<EyeInstallerWindow>();
        }

        DocMeEyePreset Preset(System.Action<DocMeEyePreset> change = null)
        {
            var p = a.Keep(ScriptableObject.CreateInstance<DocMeEyePreset>());
            p.material = a.eye;
            change?.Invoke(p);
            return p;
        }

        GameObject OtherAvatar()
        {
            var other = new GameObject("Other");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(other, a.scene);
            return other;
        }

        [Test]
        public void TheseTestsPutEverySettingBack()
        {
            string source = File.ReadAllText(KeyUse.EditorFolder(L.Table) + "/EyeInstallerWindow.cs");
            var used = Regex.Matches(source, "PK \\+ \"(\\w+)\"").Cast<Match>().Select(m => E + m.Groups[1].Value)
                .Concat(Regex.Matches(source, "\"(DocMe\\.IslandHide\\.\\w+)\"").Cast<Match>().Select(m => m.Groups[1].Value));
            CollectionAssert.IsSubsetOf(used.Distinct(), Strings.Concat(Ints).Concat(Floats).Concat(Bools));
        }

        [Test]
        public void ChangingTheAvatarHidesTheOldEyesAgain()
        {
            a.Install();
            window.ChangeAvatar(a.root);
            window.ShowOriginals(true);
            Assert.AreEqual(0f, a.Weight("DocMe_HideEyes"));

            window.ChangeAvatar(OtherAvatar());

            Assert.AreEqual(100f, a.Weight("DocMe_HideEyes"));
        }

        [Test]
        public void EveryInstalledAvatarBringsItsOwnSettings()
        {
            var opt = a.Options(); opt.widthFactor = 1.6f; opt.eyeRenderers = new List<SkinnedMeshRenderer> { a.body };
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            window.ChangeAvatar(a.root);
            Assert.AreEqual(1.6f, window.BuildOptions().widthFactor);
            CollectionAssert.AreEqual(new[] { a.body }, window.BuildOptions().eyeRenderers);

            window.ChangeAvatar(OtherAvatar());
            Assert.IsNull(window.BuildOptions().eyeRenderers, "the mesh of the other avatar");
            window.LoadPreset(Preset(p => p.widthFactor = 2f));

            window.ChangeAvatar(a.root);
            Assert.AreEqual(1.6f, window.BuildOptions().widthFactor);
        }

        [Test]
        public void ANewWindowReusesTheEyeAndGivesTheAvatarACopy()
        {
            var o = window.BuildOptions();
            Assert.IsTrue(o.deformWithFace);
            Assert.IsTrue(o.copyMaterial);
            Assert.IsTrue(a.Keep(ScriptableObject.CreateInstance<DocMeEyePreset>()).deformWithFace);
        }

        [Test]
        public void TheCopyIsUsedAgainForItsOwnMaterialOnly()
        {
            var opt = a.Options(deform: true); opt.copyMaterial = true;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            var copy = a.Marker.recipe.variant;
            window.ChangeAvatar(a.root);
            Assert.AreEqual(a.eye, window.BuildOptions().material);
            Assert.AreEqual(copy, window.BuildOptions().variant);

            window.LoadPreset(Preset(p => p.material = copy));
            Assert.AreEqual(a.eye, window.BuildOptions().material, "the creator chose the copy itself");
            Assert.AreEqual(copy, window.BuildOptions().variant);

            window.LoadPreset(Preset(p => p.material = a.face));
            Assert.AreEqual(a.face, window.BuildOptions().material);
            Assert.IsNull(window.BuildOptions().variant);

            a.Marker.recipe.material = null;   // deleted from the project
            a.Marker.appliedAt++;
            window.ChangeAvatar(OtherAvatar());
            window.ChangeAvatar(a.root);
            Assert.AreEqual(copy, window.BuildOptions().material);
        }

        [Test]
        public void OnlyWhatAnInstallDidNotNoteCountsAsSetByIt()
        {
            var opt = a.Options(deform: true); opt.copyMaterial = true;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            window.ChangeAvatar(a.root);
            (bool, bool) Set() => (window.BuildOptions().variantMatched, window.BuildOptions().variantStencil);
            var r = a.Marker.recipe;
            Assert.AreEqual((false, false), Set());
            r.variantStencil = true;
            Assert.AreEqual((false, true), Set());

            r.variantStencil = false;
            r.variant.parent = a.eye;
            Assert.AreEqual((false, false), Set(), "installed again by a later version");
            r.version = 1;
            Assert.AreEqual((false, false), Set(), "by 1.14.0");
            r.copyMaterial = false;
            Assert.AreEqual((true, true), Set(), "from 1.13.0");
        }

        [Test]
        public void AReopenedWindowStillKnowsTheEyeMesh()
        {
            var opt = a.Options(); opt.eyeRenderers = new List<SkinnedMeshRenderer> { a.body };
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            window.ChangeAvatar(a.root);
            Object.DestroyImmediate(window);

            window = Open(a.root);

            CollectionAssert.AreEqual(new[] { a.body }, window.BuildOptions().eyeRenderers);
        }

        [Test]
        public void FineTuningKeepsTheInstalledLookAndUndoMovesTheSlidersBack()
        {
            a.Install();
            window.ChangeAvatar(a.root);
            var eye = a.Marker.createdEyes[0].go.transform;
            var turn = eye.rotation;
            window.LoadPreset(Preset(p => { p.depthOffset = 0.005f; p.rollOffset = 30f; }));   // the roll was never applied
            Undo.IncrementCurrentGroup();

            window.UpdateFit();
            Assert.AreEqual(0.005f, a.Marker.recipe.depthOffset);
            Assert.AreEqual(0f, a.Marker.recipe.rollOffset);
            Assert.Less(Quaternion.Angle(turn, eye.rotation), 0.01f);

            Undo.PerformUndo();
            Assert.AreEqual(0f, window.BuildOptions().depthOffset);
        }

        [Test]
        public void ANewSizeForAReusedEyeKeepsReusingIt()
        {
            a.Install(deform: true);
            window.ChangeAvatar(a.root);
            window.LoadPreset(Preset(p => p.widthFactor = 1.6f));   // builds a flat eye

            window.ApplyToReused();

            Assert.IsTrue(a.Marker.hiddenRenderers[0].reshaded);
            Assert.AreEqual(1.6f, a.Marker.widthFactor);
        }

        [Test]
        public void ANewSizeForEyesInTheFaceMeshKeepsThemThere()
        {
            a.Dispose();
            a = new TestAvatar(blink: true);
            a.eye.SetOverrideTag(EyeBlink.ShaderTag, "1");
            var opt = a.Options(); opt.reactToBlink = true;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            window.ChangeAvatar(a.root);
            window.LoadPreset(Preset(p => p.widthFactor = 1.6f));   // the tick is off in it

            window.ApplyToReused();

            Assert.IsTrue(a.Marker.hiddenRenderers[0].joined);
            Assert.AreEqual(1.6f, a.Marker.widthFactor);
        }

        [Test]
        public void AFailedApplyHidesTheOldEyesAgain()
        {
            a.Install();
            window.ChangeAvatar(a.root);
            window.LoadPreset(Preset(p => p.material = null));
            window.ShowOriginals(true);

            window.Install();

            Assert.IsNotNull(a.Marker);
            Assert.AreEqual(100f, a.Weight("DocMe_HideEyes"));
        }

        [Test]
        public void ARebuildEndsTheViewFirst()
        {
            a.Install(deform: true);
            window.ChangeAvatar(a.root);
            window.ShowOriginals(true);

            EyeReapplyHandler.Rebuild(a.root, out bool ok);
            Assert.IsTrue(ok);
            window.EndTemporaryViews();

            Assert.AreEqual(a.Marker.hiddenRenderers[0].modifiedMesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { a.face, a.eye }, a.body.sharedMaterials);
        }

        [Test]
        public void PresetsHoldEverySettingOfTheLook()
        {
            a.eye.SetOverrideTag(EyeBlink.ShaderTag, "1");
            window.LoadPreset(Preset(p =>
            {
                p.deleteOriginal = true; p.sinkIntoHead = false; p.dropBackFaces = false; p.evenEyeShapes = 2; p.reactToBlink = true; p.matchIris = true; p.roundness = 0.4f; p.socket = true; p.socketRing = 3;
                p.rollMode = EyeInstallerCore.RollSame; p.rollOffset = 15f; p.pupil = new Vector2(0.1f, -0.05f);
            }));

            var opt = window.BuildOptions();
            Assert.IsTrue(opt.deleteOriginal);
            Assert.IsFalse(opt.sinkIntoHead);
            Assert.IsFalse(opt.dropBackFaces);
            Assert.AreEqual(2, opt.evenEyeShapes);
            Assert.IsTrue(opt.reactToBlink);
            Assert.IsTrue(opt.matchIris);
            Assert.AreEqual(0.4f, opt.roundness);
            Assert.IsTrue(opt.socket);
            Assert.AreEqual(3, opt.socketRing);
            Assert.AreEqual(new Vector2(0.1f, -0.05f), opt.pupil);
            Assert.AreEqual(15f, EyeInstallerCore.RollFor(new EyeData { label = "L" }, opt));
            Assert.AreEqual(15f, EyeInstallerCore.RollFor(new EyeData { label = "R" }, opt), "older versions rolled both the same way");

            window.LoadPreset(Preset());
            opt = window.BuildOptions();
            Assert.IsFalse(opt.deleteOriginal || opt.reactToBlink || opt.matchIris);
            Assert.IsTrue(opt.sinkIntoHead && opt.dropBackFaces);
            Assert.AreEqual(Vector2.zero, opt.pupil);
            Assert.AreEqual(0f, opt.roundness);
            Assert.IsFalse(opt.socket);
            Assert.AreEqual(0, opt.socketRing);
            Assert.AreEqual(EyeInstallerCore.RollMirror, opt.rollMode);
        }

        [Test]
        public void TheRoundnessAndTheSocketStayWithTheirAvatar()
        {
            var options = a.Options();
            options.matchIris = true; options.roundness = 0.7f; options.socket = true; options.socketRing = 4;
            EyeInstallerCore.Install(a.root, a.Detect(), options);
            void Has(float roundness, bool socket, int ring)
            {
                var now = window.BuildOptions();
                Assert.AreEqual(roundness, now.roundness);
                Assert.AreEqual(socket, now.socket);
                Assert.AreEqual(ring, now.socketRing);
            }
            window.ChangeAvatar(a.root);
            Has(0.7f, true, 4);
            window.ChangeAvatar(null);
            Has(0f, false, 0);
            window.ChangeAvatar(a.root);
            Has(0.7f, true, 4);
        }

        [Test]
        public void TheTickStartsFromTheIrisAndGivesTheOldNumbersBack()
        {
            window.LoadPreset(Preset(p => { p.widthFactor = p.heightFactor = 1.9f; p.angleOut = 12f; p.verticalOffset = 0.001f; }));
            window.MatchIris(true);
            var opt = window.BuildOptions();
            Assert.IsTrue(opt.matchIris);
            Assert.AreEqual(EyeInstallerCore.OwnSize, opt.widthFactor);
            Assert.AreEqual(0f, opt.angleOut);
            Assert.AreEqual(0f, opt.verticalOffset);

            window.MatchIris(false);
            opt = window.BuildOptions();
            Assert.AreEqual(1.9f, opt.widthFactor);
            Assert.AreEqual(12f, opt.angleOut);
        }

        [Test]
        public void ANewAvatarStartsWithTheTickAndAnOlderInstallWithout()
        {
            EditorPrefs.DeleteKey(E + "matchChoice");
            a.Install();
            window.ChangeAvatar(a.root);
            Assert.IsFalse(window.BuildOptions().matchIris);
            EyeInstallerCore.Revert(a.root);
            window.ChangeAvatar(null);
            window.ChangeAvatar(a.root);
            Assert.IsTrue(window.BuildOptions().matchIris);
        }

        [Test]
        public void AClickOnTheFaceIsNoEye()
        {
            int face = a.AddPart(new Vector3(0f, 1.3f, 0.07f), 0.1f, 46, 0);
            window.ChangeAvatar(a.root);

            window.AddClick("L", new IslandPick { renderer = a.body, vertex = face });
            Assert.IsFalse(window.Clicked("L"));

            window.AddClick("L", new IslandPick { renderer = a.body, vertex = TestFace.LeftEye });
            Assert.IsTrue(window.Clicked("L"));
        }

        // What the Look page does a moment after a change.
        void ShowPreview()
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(EyeInstallerWindow);
            type.GetField("page", F).SetValue(window, System.Enum.Parse(type.GetNestedType("Page", BindingFlags.NonPublic), "Look"));
            type.GetMethod("RefreshPreview", F).Invoke(window, null);
        }

        static Mesh FaceOf(string prefab) => AssetDatabase.LoadAssetAtPath<GameObject>(prefab).GetComponentInChildren<SkinnedMeshRenderer>(true).sharedMesh;

        [TestCase(false)]
        [TestCase(true)]
        public void APrefabWrittenDuringThePreviewKeepsItsFace(bool installed)
        {
            if (installed) a.Install();
            var face = a.body.sharedMesh;
            window.ChangeAvatar(a.root);
            window.LoadPreset(Preset());
            ShowPreview();
            Assert.AreNotEqual(face, a.body.sharedMesh, "the preview is on");

            string path = TestAvatar.Folder + "/Avatar.prefab";
            PrefabUtility.SaveAsPrefabAsset(a.root, path);

            Assert.AreEqual(face, FaceOf(path));
            Assert.AreEqual(face, a.body.sharedMesh);
        }

        [Test]
        public void AnOpenPrefabSavesItsFaceAndThePreviewComesBack()
        {
            if (!Application.isBatchMode) Assert.Ignore("opens a prefab, so it runs in the background Unity only");
            string path = TestAvatar.Folder + "/Avatar.prefab";
            PrefabUtility.SaveAsPrefabAsset(a.root, path);
            var stage = PrefabStageUtility.OpenPrefab(path);
            try
            {
                window.ChangeAvatar(stage.prefabContentsRoot);
                window.LoadPreset(Preset());
                ShowPreview();
                var body = stage.prefabContentsRoot.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.AreNotEqual(a.source, body.sharedMesh, "the preview is on");
                Assert.IsFalse(stage.scene.isDirty, "a preview is no change to save");

                stage.prefabContentsRoot.transform.Find("Head").localScale = Vector3.one * 1.1f;
                EditorSceneManager.MarkSceneDirty(stage.scene);
                typeof(PrefabStage).GetMethod("SavePrefab", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage, null);

                Assert.AreEqual(a.source, FaceOf(path));
                Assert.AreEqual(a.source, body.sharedMesh);
                Assert.AreEqual(true, typeof(EyeInstallerWindow).GetField("previewDirty", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window));
            }
            finally { StageUtility.GoToMainStage(); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ACopyOfAnInstalledAvatarStaysInstalled(bool deform)
        {
            a.Install(deform);
            var installed = a.body.sharedMesh;
            var materials = a.body.sharedMaterials;
            window.ChangeAvatar(a.root);
            foreach (bool preview in new[] { true, false })
            {
                if (preview) ShowPreview(); else window.ShowOriginals(true);
                Assert.AreNotEqual((installed, 100f), (a.body.sharedMesh, a.Weight("DocMe_HideEyes")), "a view is on");
                var copy = Object.Instantiate(a.root, a.root.transform.parent);
                try
                {
                    window.EndTemporaryViews();

                    var body = copy.GetComponentInChildren<SkinnedMeshRenderer>();
                    Assert.AreEqual(installed, body.sharedMesh);
                    CollectionAssert.AreEqual(materials, body.sharedMaterials);
                    if (!deform) Assert.AreEqual(100f, body.GetBlendShapeWeight(installed.GetBlendShapeIndex("DocMe_HideEyes")));
                    var eyes = copy.GetComponentsInChildren<MeshFilter>(true);
                    Assert.AreEqual(a.Marker.createdEyes.Count, eyes.Length);
                    Assert.IsTrue(eyes.All(e => e.sharedMesh != null && e.gameObject.activeSelf));
                    Assert.AreEqual(installed, a.body.sharedMesh);
                }
                finally { Object.DestroyImmediate(copy); }
            }
        }
    }
}
