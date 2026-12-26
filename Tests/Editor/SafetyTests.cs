using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>What an install must never do to the creator's avatar and files.</summary>
    public class SafetyTests
    {
        TestAvatar a;

        [SetUp] public void SetUp() => a = new TestAvatar(blink: true);
        [TearDown] public void TearDown() => a.Dispose();

        static string Hash(string path) => System.Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(File.ReadAllBytes(path)));
        static Dictionary<string, string> Files() => Directory.GetFiles(TestAvatar.Folder, "*", SearchOption.AllDirectories).ToDictionary(p => p, Hash);
        // A renderer whose shapes were set once lists zeros instead of nothing.
        List<string> Avatar() => a.root.GetComponentsInChildren<Component>(true)
            .Select(c => c.name + " " + c.GetType().Name + " " + Regex.Replace(EditorJsonUtility.ToJson(c), "(\"m_BlendShapeWeights\":\\[)[0.,]*\\]", "$1]")).ToList();

        [Test]
        public void AnInstallAndItsRemovalLeaveEverythingAsItWas([Values] bool deform, [Values] bool delete, [Values] bool blink)
        {
            AssetDatabase.SaveAssets();
            var files = Files();
            var avatar = Avatar();
            var mesh = EditorJsonUtility.ToJson(a.source);

            var opt = a.Options(deform); opt.deleteOriginal = delete; opt.reactToBlink = blink;
            Assert.IsTrue(EyeInstallerCore.Succeeded(EyeInstallerCore.Install(a.root, a.Detect(), opt)));
            CollectionAssert.AreEquivalent(files, Files(), "the creator's files after the install");
            Assert.AreEqual(mesh, EditorJsonUtility.ToJson(a.source));
            CollectionAssert.AreNotEqual(avatar, Avatar());

            EyeInstallerCore.Revert(a.root);
            CollectionAssert.AreEqual(avatar, Avatar());
            CollectionAssert.AreEquivalent(files, Files(), "the creator's files after the removal");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AShapeTheModelGainsStaysOff(bool blink)
        {
            var opt = a.Options(); opt.reactToBlink = blink;
            EyeInstallerCore.Install(a.root, a.Detect(), opt);
            var move = new Vector3[a.source.vertexCount];
            move[0] = Vector3.up;
            a.source.AddBlendShapeFrame("New", 100f, move, null, null);

            EyeReapplyHandler.Rebuild(a.root, out bool ok);

            Assert.IsTrue(ok);
            Assert.AreEqual(0f, a.Weight("New"));
        }

        [Test]
        public void OnlyTheFilesOfTheInstallAreSaved()
        {
            AssetDatabase.SaveAssets();
            string path = AssetDatabase.GetAssetPath(a.face), before = File.ReadAllText(path);
            a.face.color = Color.red;
            EditorUtility.SetDirty(a.face);
            a.eye.shader = a.EyeShader();
            var opt = a.Options(); opt.pupil = new Vector2(0.1f, 0f);

            EyeInstallerCore.Install(a.root, a.Detect(), opt);

            Assert.AreEqual(before, File.ReadAllText(path), "an unsaved change of the creator's was written");
            string copy = AssetDatabase.GetAssetPath(a.Marker.recipe.variant);
            var own = a.NewMeshFiles().Append(copy).ToList();
            Assert.AreEqual(4, own.Count);
            foreach (var p in own) Assert.IsFalse(AssetDatabase.LoadAllAssetsAtPath(p).Any(EditorUtility.IsDirty), p + " is not saved");
            StringAssert.Contains("_TE_PupilX: 0.1", File.ReadAllText(copy));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ACopyMadeDuringThePreviewKeepsItsFace(bool deform)
        {
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), a.Options(deform));
            var copy = Object.Instantiate(a.root, a.root.transform.parent);
            try
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, a.scene);
                var body = copy.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.AreNotEqual(a.source, body.sharedMesh, "the copy wears the preview");

                preview.Restore();

                Assert.AreEqual(a.source, body.sharedMesh);
                CollectionAssert.AreEqual(new[] { a.face }, body.sharedMaterials);
                CollectionAssert.IsEmpty(copy.GetComponentsInChildren<MeshFilter>(true), "eyes of the preview");
                Assert.AreEqual(a.source, a.body.sharedMesh);
            }
            finally { preview.Restore(); Object.DestroyImmediate(copy); }
        }
    }
}
