using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>Moving the pupil, on eyes whose shader has the two settings for it.</summary>
    public class PupilTests
    {
        TestAvatar a;

        [TearDown] public void TearDown() => a.Dispose();

        void Avatar(bool blink = false, bool pupil = true)
        {
            a = new TestAvatar(blink);
            a.eye.shader = pupil ? a.EyeShader() : a.StencilShader();
        }

        /// <summary>Compares the mark on the corners of an eye with where its picture really runs.</summary>
        static void AssertMarked(IEnumerable<int> corners, Vector3[] at, Vector2[] picture, List<Vector4> marks, string eye)
        {
            var all = corners.Distinct().ToList();
            float middle = all.Average(i => at[i].x), across = all.Sum(i => (at[i].x - middle) * (picture[i].x - 0.5f));
            float expected = across * -middle > 0f ? 2f : -2f;
            foreach (int i in all) Assert.AreEqual(expected, marks[i].w, eye);
        }

        static List<Vector4> Marks(Mesh mesh)
        {
            var marks = new List<Vector4>();
            mesh.GetUVs(3, marks);
            return marks;
        }

        [Test]
        public void PlacedEyesSayWhereTheNoseIs()
        {
            Avatar();
            a.Install();
            var sides = new List<float>();
            foreach (var eye in a.Marker.createdEyes)
            {
                var mesh = eye.go.GetComponent<MeshFilter>().sharedMesh;
                var at = mesh.vertices.Select(v => eye.go.transform.TransformPoint(v)).ToArray();
                AssertMarked(mesh.triangles, at, mesh.uv, Marks(mesh), eye.label);
                sides.Add(Marks(mesh)[0].w);
            }
            Assert.AreEqual(2, sides.Count);
            Assert.AreEqual(0f, sides.Sum(), "the two eyes are mirrored");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EyesInTheFaceMeshSayWhereTheNoseIs(bool joined)
        {
            Avatar(blink: joined);
            var options = a.Options(deform: !joined);
            options.reactToBlink = joined;
            EyeInstallerCore.Install(a.root, a.Detect(), options);
            var mesh = a.body.sharedMesh;
            var corners = mesh.GetTriangles(mesh.subMeshCount - 1);
            var at = a.Posed(Enumerable.Range(0, mesh.vertexCount)).ToArray();
            var marks = Marks(mesh);
            AssertMarked(corners.Where(i => at[i].x < 0f), at, mesh.uv, marks, "L");
            AssertMarked(corners.Where(i => at[i].x > 0f), at, mesh.uv, marks, "R");
            Assert.AreEqual(joined ? 1f : 0f, marks[corners[0]].z, "the blink mark");
            Assert.AreEqual(0f, marks[0].w, "the face is not marked");
        }

        [TestCase(false, 2)]
        [TestCase(true, 3)]
        public void AFaceMeshPaysForTheMarkOnlyWhenItIsUsed(bool joined, int values)
        {
            Avatar(blink: joined, pupil: false);
            var options = a.Options(deform: !joined);
            options.reactToBlink = joined;
            EyeInstallerCore.Install(a.root, a.Detect(), options);
            Assert.AreEqual(values, a.body.sharedMesh.GetVertexAttributeDimension(VertexAttribute.TexCoord3));
        }

        [Test]
        public void TheSettingComesOnTopOfTheMaterialAndGoesAgain()
        {
            Avatar();
            a.eye.SetFloat("_TE_PupilX", 0.02f);
            var options = a.Options();
            options.pupil = new Vector2(0.1f, -0.05f);
            EyeInstallerCore.Install(a.root, a.Detect(), options);
            Material Worn() => a.Marker.createdEyes[0].go.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(0.12f, Worn().GetFloat("_TE_PupilX"), 1e-5f);
            Assert.AreEqual(-0.05f, Worn().GetFloat("_TE_PupilY"), 1e-5f);
            Assert.AreEqual(0.02f, a.eye.GetFloat("_TE_PupilX"), "the creator's material stays as it is");

            var again = EyeInstallerCore.FromRecipe(a.Marker.recipe);
            Assert.AreEqual(0.1f, again.pupil.x, 1e-5f);
            Assert.AreEqual(-0.05f, again.pupil.y, 1e-5f);
            again.pupil = Vector2.zero;
            EyeInstallerCore.Apply(a.root, a.Detect, again, out _);
            Assert.AreEqual(a.eye, Worn());
        }

        [Test]
        public void WithoutTheTickAMovedPupilKeepsNothingOfTheIris()
        {
            Avatar();
            a.eye.SetFloat("_TE_EyeWidth", 1f);
            var worn = a.Keep(new Material(a.eye) { parent = a.eye });
            EyeMaterial.Match(worn, new IrisMatch { width = 0.8f, taper = 0.1f });
            EyeMaterial.MovePupil(worn, a.eye, new Vector2(0.1f, 0f));
            Assert.AreEqual(0.8f, worn.GetFloat("_TE_EyeWidth"));
            EyeMaterial.Unmatch(worn);
            Assert.AreEqual(1f, worn.GetFloat("_TE_EyeWidth"));
            Assert.AreEqual(0f, worn.GetFloat("_TE_EyeEgg"));
            Assert.AreEqual(0.1f, worn.GetFloat("_TE_PupilX"), 1e-5f);

            EyeMaterial.MovePupil(worn, a.eye, Vector2.zero);
            a.eye.SetFloat("_TE_PupilX", 0.07f);
            Assert.AreEqual(0.07f, worn.GetFloat("_TE_PupilX"), 1e-5f, "it follows the creator's material again");
        }
    }
}
