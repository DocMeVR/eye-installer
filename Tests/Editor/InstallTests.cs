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
            Assert.AreEqual(mesh, a.body.sharedMesh);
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
            Assert.AreEqual(mesh, a.body.sharedMesh);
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
            Assert.AreEqual(mesh, a.body.sharedMesh);
            CollectionAssert.AreEqual(eyes, Eyes());
            Assert.IsTrue(eyes.All(e => e != null));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnInstallSaysWhenOneOfTheOldEyesWasNotFound(bool deform)
        {
            var eyes = a.Detect();
            eyes[1].centerWorld += Vector3.up * 0.5f;
            Assert.AreEqual(Result.InstalledOneEye, EyeInstallerCore.Install(a.root, eyes, a.Options(deform)));
            Assert.IsNotNull(a.Marker);
        }

        [Test]
        public void OneEyeAloneIsReportedToo()
            => Assert.AreEqual(Result.InstalledOneEye, EyeInstallerCore.Install(a.root, a.Detect().Take(1).ToList(), a.Options()));

        [TestCase(true)]
        [TestCase(false)]
        public void InFrontOfTheLidsPutsTheEyeOnTheFaceSurface(bool behindLids)
        {
            foreach (float x in new[] { -0.03f, 0.03f }) a.AddPart(new Vector3(x, 1.555f, 0.078f), 0.002f, 2, 0);
            var opt = a.Options(); opt.inSocket = behindLids;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            foreach (var eye in Eyes())
                if (behindLids) Assert.Less(eye.transform.position.z, 0.077f);
                else Assert.AreEqual(0.078f, eye.transform.position.z, 1e-4f);
        }

        [Test]
        public void ARebuildLeavesAnOlderInstallAtItsDepth()
        {
            Assert.IsTrue(EyeInstallerCore.FromRecipe(new DocMeEyeRecipe { inSocket = false }).inSocket, "version 1.7.0 used the iris depth anyway");
            Assert.IsFalse(EyeInstallerCore.FromRecipe(new DocMeEyeRecipe { inSocket = false, hideOriginal = false }).inSocket);
            Assert.IsFalse(EyeInstallerCore.FromRecipe(new DocMeEyeRecipe { inSocket = false, version = DocMeEyeRecipe.Current }).inSocket);
            a.Install();
            Assert.AreEqual(DocMeEyeRecipe.Current, a.Marker.recipe.version);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FineTuningWithoutAChangeLeavesTheEyesInPlace(bool delete)
        {
            var opt = a.Options(); opt.deleteOriginal = delete;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            HideMole();
            var mesh = a.body.sharedMesh;
            var before = Eyes().Select(e => e.transform.position).ToList();

            EyeInstallerCore.Refit(a.root, EyeInstallerCore.FromRecipe(a.Marker.recipe));

            for (int i = 0; i < 2; i++) Assert.Less(Vector3.Distance(before[i], Eyes()[i].transform.position), 1e-5f);
            Assert.AreEqual(mesh, a.body.sharedMesh);
            Assert.AreEqual(100f, a.Weight("DocMe_HideIslands"));
            Assert.AreEqual(delete ? -1f : 100f, a.Weight("DocMe_HideEyes"));
        }

        [Test]
        public void UndoTakesAFineTuneStepBack()
        {
            a.Install();
            var before = Eyes()[0].transform.position;
            var opt = EyeInstallerCore.FromRecipe(a.Marker.recipe);
            opt.depthOffset = 0.005f;
            Undo.IncrementCurrentGroup();
            EyeInstallerCore.Refit(a.root, opt);
            Assert.AreEqual(0.005f, Eyes()[0].transform.position.z - before.z, 1e-5f);
            Assert.AreEqual(0.005f, a.Marker.recipe.depthOffset);

            Undo.PerformUndo();
            Assert.Less(Vector3.Distance(before, Eyes()[0].transform.position), 1e-5f);
            Assert.AreEqual(0f, a.Marker.recipe.depthOffset);
            Assert.AreEqual(0f, a.Marker.forwardOffset);
        }

        [Test]
        public void TwoClicksOnOneEyeMakeOneNewEye()
        {
            int highlight = a.AddPart(new Vector3(-0.034f, 1.554f, 0.0725f), 0.003f, 2, 1);
            var clicks = new Dictionary<string, List<IslandPick>>
            {
                ["L"] = new List<IslandPick> { Click(TestFace.LeftEye), Click(highlight) },
                ["R"] = new List<IslandPick> { Click(TestFace.RightEye) },
            };
            var eyes = a.Detect();
            EyeInstallerCore.AddPicks(a.root, eyes, clicks, null);

            Assert.AreEqual(Result.Installed, EyeInstallerCore.Install(a.root, eyes, a.Options(true)));

            var mesh = a.body.sharedMesh;
            var drawn = new HashSet<int>(mesh.GetTriangles(mesh.subMeshCount - 1));
            Assert.AreEqual(2 * TestFace.EyeSize, drawn.Count);
            Assert.IsFalse(drawn.Contains(highlight));
            Assert.AreEqual(100f, a.Weight("DocMe_HideEyes"), "the highlight is hidden");
        }

        IslandPick Click(int vertex) => new IslandPick { renderer = a.body, vertex = vertex, point = a.Posed(new[] { vertex })[0] };

        [Test]
        public void AClickedEyeWithoutABoneGetsInstalled()
        {
            var bone = a.root.GetComponentsInChildren<Transform>().First(t => t.name == "Eye_R");
            bone.name = "Glance";
            Assert.AreEqual(1, a.Detect().Count);
            var clicks = new Dictionary<string, List<IslandPick>> { ["R"] = new List<IslandPick> { Click(TestFace.RightEye + 4) } };

            Assert.AreEqual(Result.Installed, Apply(a.Options(), () =>
            {
                var eyes = a.Detect();
                Assert.AreEqual(0, EyeInstallerCore.AddPicks(a.root, eyes, clicks, null));
                return eyes;
            }));

            var placed = a.Marker.createdEyes;
            CollectionAssert.AreEqual(new[] { "L", "R" }, placed.Select(e => e.label));
            Assert.AreSame(bone, placed[1].go.transform.parent);
            Vector3 left = placed[0].go.transform.position, right = placed[1].go.transform.position;
            Assert.Less(Vector3.Distance(new Vector3(-left.x, left.y, left.z), right), 1e-5f);

            EyeInstallerCore.Refit(a.root, EyeInstallerCore.FromRecipe(a.Marker.recipe));
            Assert.Less(Vector3.Distance(right, placed[1].go.transform.position), 1e-5f);

            EyeReapplyHandler.Rebuild(a.root, out bool ok);
            Assert.IsTrue(ok);
            Assert.AreEqual(2, a.Marker.createdEyes.Count);
        }

        // What Unity's own BakeMesh gives when it clamps blendshapes and when it does not.
        [TestCase(140f, true, 1f)]
        [TestCase(140f, false, 1.8f)]
        [TestCase(-20f, true, 0f)]
        [TestCase(-20f, false, -0.4f)]
        public void AShapePastItsEndsCountsTheWayUnityBlendsIt(float weight, bool clamp, float share)
        {
            foreach (float at in new[] { 50f, 100f }) a.source.AddBlendShapeFrame("Smile", at, new Vector3[a.source.vertexCount], null, null);
            var frames = EyeMeshReshader.ActiveFrames(a.source, a.source.GetBlendShapeIndex("Smile"), weight, clamp);
            Assert.AreEqual(share, frames.Sum(f => f.share), 1e-5f);
            Assert.LessOrEqual(frames.Count, 1);
        }

        [TestCase(25f, 0, 2)]
        [TestCase(75f, 0, 2)]
        [TestCase(100f, 0, 2)]
        [TestCase(140f, 0, 2)]
        [TestCase(-20f, 0, 2)]
        [TestCase(140f, 0, 1)]
        [TestCase(-20f, 0, 1)]
        [TestCase(75f, 3, 2)]
        public void AReusedEyeStandsWhereTheOldOneStoodWithABlendshapeOn(float weight, int even, int frames)
        {
            var eye = Enumerable.Range(TestFace.LeftEye, TestFace.EyeSize).ToArray();
            var at = a.source.vertices;
            void Frame(float at100, Vector3 move)
            {
                var moves = new Vector3[at.Length]; var turns = new Vector3[at.Length];
                foreach (int i in eye) { moves[i] = move + Vector3.forward * (at[i].x + 0.03f) * at100 * 0.005f; turns[i] = Vector3.right * 0.2f; }
                a.source.AddBlendShapeFrame("Smile", at100, moves, turns, null);
            }
            if (frames == 2) Frame(50f, new Vector3(0f, 0.004f, 0f));
            Frame(100f, new Vector3(0.002f, 0.003f, 0f));
            a.body.SetBlendShapeWeight(0, weight);
            var before = a.Posed(eye);
            var opt = a.Options(true); opt.widthFactor = opt.heightFactor = 1f; opt.evenEyeShapes = even;

            Assert.AreEqual(Result.Installed, EyeInstallerCore.Install(a.root, a.Detect(), opt));

            var after = a.Posed(eye);
            Assert.Less(Vector3.Distance(before.Middle(), after.Middle()), 1e-5f);
            for (int i = 0; i < eye.Length; i++)
            {
                Assert.AreEqual(after[0].z, after[i].z, 1e-5f, "flat");
                Assert.AreEqual(before[i].x, after[i].x, 1e-5f);
                Assert.AreEqual(before[i].y, after[i].y, 1e-5f);
            }
            var baked = a.Keep(new Mesh());
            a.body.BakeMesh(baked);
            foreach (int i in eye) Assert.Greater(baked.normals[i].normalized.z, 0.999f, "faces forward");
        }

        [Test]
        public void MoreMaterialsThanSubmeshesStayOnTheFace()
        {
            var outline = a.Keep(new Material(a.face) { name = "Outline" });
            a.body.sharedMaterials = new[] { a.face, outline };

            a.Install(deform: true);

            var mesh = a.body.sharedMesh;
            CollectionAssert.AreEqual(new[] { a.face, outline, a.eye }, a.body.sharedMaterials);
            Assert.AreEqual(3, mesh.subMeshCount);
            CollectionAssert.AreEqual(mesh.GetTriangles(0), mesh.GetTriangles(1), "Unity drew the outline on the last submesh");
            Assert.AreEqual(2 * TestFace.EyeSize, mesh.GetTriangles(2).Distinct().Count());

            EyeInstallerCore.Revert(a.root);
            CollectionAssert.AreEqual(new[] { a.face, outline }, a.body.sharedMaterials);
        }

        [Test]
        public void ANewSkinMaterialSurvivesRemoveAndApply()
        {
            var tan = a.Keep(new Material(a.face) { name = "Tan" });
            a.Install(deform: true);
            a.body.sharedMaterials = new[] { tan, a.eye };

            Apply(a.Options(true));
            CollectionAssert.AreEqual(new[] { tan, a.eye }, a.body.sharedMaterials);

            EyeInstallerCore.Revert(a.root);
            CollectionAssert.AreEqual(new[] { tan }, a.body.sharedMaterials);
        }

        [Test]
        public void ASmallAvatarOnlyLosesItsOldEyes()
        {
            a.root.transform.localScale = Vector3.one * 0.1f;
            Assert.AreEqual(Result.Installed, a.Install());

            var mesh = a.body.sharedMesh;
            var moves = new Vector3[mesh.vertexCount];
            mesh.GetBlendShapeFrameVertices(mesh.GetBlendShapeIndex("DocMe_HideEyes"), 0, moves, null, null);
            for (int i = 0; i < moves.Length; i++)
                Assert.AreEqual(i >= TestFace.LeftEye && i < TestFace.LeftEye + 2 * TestFace.EyeSize, moves[i] != Vector3.zero, "vertex " + i);
        }

        [Test]
        public void ACustomMeshWithoutReadAccessFacesForward()
        {
            var custom = EyeQuadFactory.Create("CustomEye");
            custom.vertices = custom.vertices.Select(v => new Vector3(v.x, 0f, v.y)).ToArray();   // lies flat, as from Blender
            custom.normals = Enumerable.Repeat(Vector3.up, 4).ToArray();
            custom.RecalculateBounds();
            string path = TestAvatar.Folder + "/CustomEye.asset";
            AssetDatabase.CreateAsset(custom, path);
            using (var so = new SerializedObject(custom)) { so.FindProperty("m_IsReadable").boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
            Assert.IsFalse(custom.isReadable);
            var opt = a.Options(); opt.eyeMesh = custom;

            Assert.AreEqual(Result.Installed, EyeInstallerCore.Install(a.root, a.Detect(), opt));

            foreach (var eye in Eyes())
            {
                var mesh = eye.GetComponent<MeshFilter>().sharedMesh;
                Assert.IsTrue(mesh.isReadable);
                CollectionAssert.AreEqual(new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) }, mesh.uv);
                EyeInstallerCore.MeshFrame(mesh, out var front, out _);
                Assert.Greater((eye.transform.rotation * front).z, 0.999f);
            }
        }

        [Test]
        public void AFailedFreshInstallLeavesTheAvatarAsItWas()
        {
            Assert.AreEqual(Result.NoEyeSurface, EyeInstallerCore.Install(a.root, OffTheFace(a.Detect()), a.Options(true)));

            Assert.IsNull(a.Marker);
            Assert.AreEqual(a.source, a.body.sharedMesh);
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
            Assert.AreEqual(a.source, a.body.sharedMesh);
            Assert.AreEqual(0, a.NewMeshFiles().Count);
        }

        [Test]
        public void RemoveKeepsTheMeshFileForUndo()
        {
            a.Install();
            var mesh = a.body.sharedMesh;

            EyeInstallerCore.Revert(a.root);

            Assert.IsNull(a.Marker);
            Assert.AreEqual(a.source, a.body.sharedMesh);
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
            Assert.AreEqual(mesh, a.body.sharedMesh);
            Assert.IsTrue(TestAvatar.OnDisk(a.body.sharedMesh), "with its mesh");
            Assert.IsTrue(Eyes().All(e => e != null));

            Undo.PerformRedo();
            Assert.IsNull(a.Marker, "redo removes it again");
            Assert.AreEqual(a.source, a.body.sharedMesh);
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
            Assert.AreEqual(a.source, a.body.sharedMesh);
            CollectionAssert.AreEqual(new[] { a.face }, a.body.sharedMaterials);

            Undo.PerformRedo();
            Assert.IsNotNull(a.Marker);
            Assert.AreEqual(mesh, a.body.sharedMesh);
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
            Assert.AreEqual(old, a.body.sharedMesh);
            Assert.IsTrue(TestAvatar.OnDisk(old));
            Assert.AreEqual(1.3f, a.Marker.widthFactor);

            Undo.PerformRedo();
            Assert.AreEqual(applied, a.body.sharedMesh);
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
            Assert.AreEqual(old, a.body.sharedMesh);
            Assert.AreEqual(old, a.root.GetComponent<DocMeIslandHide>().entries[0].modifiedMesh);

            Undo.PerformRedo();
            Assert.AreEqual(applied, a.body.sharedMesh);
            Assert.AreEqual(applied, a.root.GetComponent<DocMeIslandHide>().entries[0].modifiedMesh);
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
            Assert.AreEqual(a.source, a.body.sharedMesh);

            Undo.PerformUndo();
            Assert.IsNotNull(a.Marker);
            Assert.IsNotNull(a.root.GetComponent<DocMeIslandHide>());
            Assert.AreEqual(mesh, a.body.sharedMesh);

            Undo.PerformRedo();
            Assert.IsNull(a.Marker);
            Assert.IsNull(a.root.GetComponent<DocMeIslandHide>());
            Assert.AreEqual(a.source, a.body.sharedMesh);
        }

        [Test]
        public void RemovingFromOneCopyKeepsTheOtherCopysMeshes()
        {
            a.Install();
            var copy = a.Keep(Object.Instantiate(a.root));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, a.scene);
            var copyMesh = copy.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
            Assert.AreEqual(a.body.sharedMesh, copyMesh, "copies share the generated mesh");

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
            Assert.AreEqual(hide.entries[0].modifiedMesh, a.body.sharedMesh);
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
            Assert.AreEqual(mesh, a.body.sharedMesh);
        }

        [Test]
        public void AHideWithNothingUsableKeepsTheEarlierHiddenParts()
        {
            Assert.IsTrue(HideMole());
            var mesh = a.body.sharedMesh;

            Assert.IsFalse(HideIslandsCore.Apply(a.root, new List<IslandPick>(), false, true, out _, out _, out _));

            Assert.IsNotNull(a.root.GetComponent<DocMeIslandHide>());
            Assert.AreEqual(mesh, a.body.sharedMesh);
        }
    }
}
