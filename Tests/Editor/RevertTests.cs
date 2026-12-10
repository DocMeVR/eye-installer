using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DocMe.EyeInstaller.Tests
{
    public class RevertTests
    {
        Scene scene;
        GameObject avatar;
        Mesh mesh;
        Material material;

        [SetUp]
        public void Make()
        {
            scene = EditorSceneManager.NewPreviewScene();
            avatar = new GameObject("RevertTestAvatar");
            SceneManager.MoveGameObjectToScene(avatar, scene);
            var body = new GameObject("Body");
            body.transform.SetParent(avatar.transform);
            mesh = new Mesh { name = "RevertTestMesh" };
            material = new Material(Shader.Find("Standard")) { name = "RevertTestFace" };
            var smr = body.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.sharedMaterials = new[] { material };
        }

        [TearDown]
        public void Remove()
        {
            if (avatar != null) Undo.ClearUndo(avatar);
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(material);
        }

        [Test]
        public void ASocketInstallRevertedAfterAReloadKeepsTheFaceMaterials()
        {
            var smr = avatar.GetComponentInChildren<SkinnedMeshRenderer>();
            var marker = avatar.AddComponent<DocMeEyeInstall>();
            // What the serializer gives back after a reload for the null array a socket install stores.
            marker.hiddenRenderers.Add(new DocMeEyeInstall.HiddenRenderer
            {
                renderer = smr, originalMesh = mesh, originalMaterials = new Material[0], modifiedMaterials = new Material[0],
            });
            Undo.ClearUndo(marker);

            EyeInstallerCore.Revert(avatar);

            Assert.IsNull(avatar.GetComponent<DocMeEyeInstall>(), "the install is gone");
            CollectionAssert.AreEqual(new[] { material }, smr.sharedMaterials);
        }

        [Test]
        public void AReshadedInstallRevertGivesBackTheOriginalMaterials()
        {
            var smr = avatar.GetComponentInChildren<SkinnedMeshRenderer>();
            var eye = new Material(Shader.Find("Standard")) { name = "RevertTestEye" };
            try
            {
                smr.sharedMaterials = new[] { material, eye };
                var marker = avatar.AddComponent<DocMeEyeInstall>();
                marker.hiddenRenderers.Add(new DocMeEyeInstall.HiddenRenderer
                {
                    renderer = smr, originalMesh = mesh, reshaded = true,
                    originalMaterials = new[] { material }, modifiedMaterials = new[] { material, eye },
                });
                Undo.ClearUndo(marker);

                EyeInstallerCore.Revert(avatar);

                CollectionAssert.AreEqual(new[] { material }, smr.sharedMaterials);
            }
            finally { Object.DestroyImmediate(eye); }
        }
    }
}
