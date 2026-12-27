using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using DocMe.HideIslands;
using UnityEditor;
using UnityEngine;
using Result = DocMe.EyeInstaller.EyeInstallerCore.InstallResult;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>The material an avatar wears: its place, what is kept of it, and when it is drawn.</summary>
    public class MaterialTests
    {
        TestAvatar a;

        [SetUp]
        public void SetUp()
        {
            a = new TestAvatar();
            a.eye.shader = a.EyeShader();
            a.eye.renderQueue = 2450;
        }

        [TearDown] public void TearDown() => a.Dispose();

        EyeInstallerCore.Options Copy(bool deform = true) { var o = a.Options(deform); o.copyMaterial = true; return o; }
        Result Apply(EyeInstallerCore.Options o) => EyeInstallerCore.Apply(a.root, a.Detect, o, out _);
        EyeInstallerCore.Options Again() => EyeInstallerCore.FromRecipe(a.Marker.recipe);
        Material Worn => a.Marker.recipe.variant;
        static string PathOf(Object o) => AssetDatabase.GetAssetPath(o);
        static List<string> Files() => Directory.GetFiles(TestAvatar.Folder, "*.mat", SearchOption.AllDirectories).Select(p => p.Replace('\\', '/')).OrderBy(p => p).ToList();

        // ---- drawn before what veils the eyes

        /// <summary>A sheet over both eyes, as the soft shadow of the lids is on some avatars.</summary>
        Renderer Veil(int queue, float blend = 10f, float depth = 1f, float z = 0.08f, bool skinned = false, float x = 0f)
        {
            var mesh = a.Keep(new Mesh { name = "TestVeil" });
            mesh.vertices = new[] { new Vector3(x - 0.05f, 1.5f, z), new Vector3(x + 0.05f, 1.5f, z), new Vector3(x - 0.05f, 1.6f, z), new Vector3(x + 0.05f, 1.6f, z), new Vector3(x - 0.03f, 1.55f, z), new Vector3(x + 0.03f, 1.55f, z) };
            mesh.triangles = new[] { 0, 1, 4, 1, 5, 4, 4, 5, 2, 5, 3, 2 };
            var material = a.Keep(new Material(a.VeilShader()) { renderQueue = queue });
            material.SetFloat("_DstBlend", blend);
            material.SetFloat("_ZWrite", depth);
            var go = new GameObject("Veil");
            go.transform.SetParent(a.root.transform, false);
            Renderer r;
            if (skinned) { var s = go.AddComponent<SkinnedMeshRenderer>(); s.sharedMesh = mesh; r = s; }
            else { go.AddComponent<MeshFilter>().sharedMesh = mesh; r = go.AddComponent<MeshRenderer>(); }
            r.sharedMaterial = material;
            return r;
        }

        [Test]
        public void EyesAreDrawnBeforeWhatVeilsThem([Values] bool deform, [Values] bool skinned, [Values(2450, 2300)] int queue)
        {
            Veil(queue, skinned: skinned);
            Assert.AreEqual(Result.Installed, Apply(a.Options(deform)));
            Assert.AreEqual(queue - 1, Worn.renderQueue);
            var drawn = deform ? a.body.sharedMaterials.Last() : a.Marker.createdEyes[0].go.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(Worn, drawn);
            Assert.AreEqual(2450, a.eye.renderQueue, "the creator's material");
        }

        [Test]
        public void ThePreviewIsDrawnThereToo()
        {
            Veil(2450);
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Copy());
            Assert.AreEqual(2449, a.body.sharedMaterials.Last().renderQueue);
            preview.Restore();
        }

        [Test]
        public void OfSeveralVeilsTheFirstCounts()
        {
            Veil(2450); Veil(2100); Veil(2449);
            Apply(a.Options());
            Assert.AreEqual(2099, Worn.renderQueue);
        }

        [Test]
        public void AVeilThatIsSwitchedOffStillCounts()
        {
            Veil(2450).gameObject.SetActive(false);
            Apply(a.Options());
            Assert.AreEqual(2449, Worn.renderQueue);
        }

        [Test]
        public void AnEyeThatWaitsForAMarkOfTheHairKeepsItsPlace()
        {
            Veil(2450);
            a.eye.SetFloat("_TE_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Equal);
            Apply(Copy());
            Assert.AreEqual(2450, Worn.renderQueue);

            a.eye.SetFloat("_TE_StencilComp", 8f);
            Assert.IsFalse(EyeMaterial.WaitsForMark(a.eye));
            var old = Marked(5f, a.ReadingShader());
            old.renderQueue = 2450;
            old.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
            EyeInstallerCore.Revert(a.root);
            Painted(old);
            Apply(Copy());
            Assert.AreEqual((float)UnityEngine.Rendering.CompareFunction.NotEqual, Worn.GetFloat("_TE_StencilComp"));
            Assert.AreEqual(2450, Worn.renderQueue, "the old eye waited for it too");
        }

        [TestCase("after the eyes")]
        [TestCase("solid")]
        [TestCase("without depth")]
        [TestCase("behind the eyes")]
        [TestCase("beside the face")]
        public void NothingElseMovesTheEyes(string what)
        {
            Veil(what == "after the eyes" ? 2460 : 2450, what == "solid" ? 0f : 10f, what == "without depth" ? 0f : 1f,
                 what == "behind the eyes" ? -0.1f : 0.08f, x: what == "beside the face" ? 0.3f : 0f);
            Apply(a.Options());
            Assert.IsNull(Worn, "the creator's material will do");
            Assert.AreEqual(a.eye, a.Marker.createdEyes[0].go.GetComponent<MeshRenderer>().sharedMaterial);
        }

        // ---- the stencil settings of the old eye

        Material Marked(float mark, Shader shader = null)
        {
            var m = a.Keep(new Material(shader != null ? shader : a.StencilShader()) { renderQueue = 2461 });
            m.SetFloat("_StencilRef", mark);
            m.SetFloat("_StencilPass", 2f);
            return m;
        }

        /// <summary>The mole and the eyes get a material of their own.</summary>
        void Painted(Material eyes, Material mole = null)
        {
            var t = a.source.triangles;
            int[] Of(int from, int to) => t.Where((_, i) => t[i - i % 3] >= from && t[i - i % 3] < to).ToArray();
            var parts = new[] { Of(0, a.eyeVertex), Of(a.moleVertex, a.source.vertexCount), Of(a.eyeVertex, a.moleVertex) };
            a.source.subMeshCount = parts.Length;
            for (int s = 0; s < parts.Length; s++) a.source.SetTriangles(parts[s], s);
            a.body.sharedMaterials = new[] { a.face, mole != null ? mole : a.face, eyes };
        }

        [Test]
        public void TheNewEyeShowsThroughTheHairWhereTheOldOneDid([Values] bool deform)
        {
            Painted(Marked(5f));
            a.eye.SetFloat("_TE_StencilRef", 1f);
            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Copy(deform));
            var shown = deform ? a.body.sharedMaterials.Last() : preview.eyes[0].GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual((5f, 2461), (shown.GetFloat("_TE_StencilRef"), shown.renderQueue));
            preview.Restore();

            Assert.AreEqual(Result.Installed, Apply(Copy(deform)));
            Assert.AreEqual((5f, 2f, 2461), (Worn.GetFloat("_TE_StencilRef"), Worn.GetFloat("_TE_StencilPass"), Worn.renderQueue));
            Assert.AreEqual((1f, 2450), (a.eye.GetFloat("_TE_StencilRef"), a.eye.renderQueue), "the creator's material");
            Assert.IsTrue(a.Marker.recipe.variantStencil);
            Assert.IsFalse(a.Marker.recipe.variantMatched);
        }

        [Test]
        public void WhenTheOldEyeHasNoneAnyMoreTheCopyLosesThem()
        {
            var old = Marked(5f);
            Painted(old);
            a.eye.SetFloat("_TE_StencilRef", 1f);
            Apply(Copy());
            Worn.SetColor("_Color", Color.green);
            Worn.SetFloat("_TE_EyeWidth", 0.7f);
            old.SetFloat("_StencilPass", 0f);
            Apply(Again());
            Assert.AreEqual((1f, 0f, 2450), (Worn.GetFloat("_TE_StencilRef"), Worn.GetFloat("_TE_StencilPass"), Worn.renderQueue));
            Assert.AreEqual((Color.green, 0.7f), (Worn.GetColor("_Color"), Worn.GetFloat("_TE_EyeWidth")), "what was changed on it");
            Assert.IsFalse(a.Marker.recipe.variantStencil);

            Worn.SetFloat("_TE_StencilRef", 3f);
            Apply(Again());
            Assert.AreEqual(3f, Worn.GetFloat("_TE_StencilRef"), "set by hand");
        }

        [Test]
        public void TheBiggestPartOfTheOldEyeDecides()
        {
            Painted(Marked(5f), Marked(9f));
            Assert.AreEqual(Result.Installed, EyeInstallerCore.Apply(a.root, () =>
            {
                var eyes = a.Detect();
                foreach (var d in eyes)
                    d.seeds = new List<IslandPick> { new IslandPick { renderer = a.body, vertex = a.moleVertex }, new IslandPick { renderer = a.body, vertex = a.eyeVertex + (d.label == "L" ? 0 : 9) } };
                return eyes;
            }, Copy(), out _));
            Assert.AreEqual(5f, Worn.GetFloat("_TE_StencilRef"));
        }

        [Test]
        public void TheIrisDecidesBeforeBiggerPartsRoundIt()
        {
            const int corners = 32;
            int first = a.source.vertexCount;
            foreach (float side in new[] { -1f, 1f })
            {
                var v = new List<Vector3> { Vector3.zero };
                var t = new List<int>();
                for (int i = 0; i < corners; i++)
                {
                    v.Add(Quaternion.Euler(0f, 0f, i * 360f / corners) * Vector3.right * 0.009f);
                    t.AddRange(new[] { 0, 1 + i, 1 + (i + 1) % corners });
                }
                a.AddPart(v.Select(p => p + new Vector3(side * 0.03f, 1.55f, 0.0735f)).ToList(), t, side < 0f ? 1 : 2);
            }
            var all = a.source.triangles;
            int[] Of(int from, int to) => all.Where((_, i) => all[i - i % 3] >= from && all[i - i % 3] < to).ToArray();
            var parts = new[] { Of(0, a.eyeVertex), Of(a.eyeVertex, first), Of(first, int.MaxValue) };
            a.source.subMeshCount = parts.Length;
            for (int s = 0; s < parts.Length; s++) a.source.SetTriangles(parts[s], s);
            a.body.sharedMaterials = new[] { a.face, Marked(9f), Marked(5f) };

            Assert.AreEqual(Result.Installed, Apply(Copy()));
            Assert.AreEqual(5f, Worn.GetFloat("_TE_StencilRef"));
            Assert.IsFalse(a.Marker.matched);
        }

        [Test]
        public void NothingToTakeOverChangesNothing()
        {
            Painted(a.face, Marked(9f));
            Apply(Copy());
            Assert.AreEqual((0f, 2450), (Worn.GetFloat("_TE_StencilRef"), Worn.renderQueue), "only the mole has one");
            EyeInstallerCore.Revert(a.root);

            Painted(Marked(5f));
            Apply(a.Options());
            Assert.IsNull(Worn, "an install from before the copies");

            a.eye.shader = a.VeilShader();
            a.eye.renderQueue = 2450;
            Apply(Copy());
            Assert.AreEqual(2450, Worn.renderQueue, "an eye without such settings");
        }

        // ---- the avatar's copy

        [Test]
        public void TheCopyLiesNextToTheHeadsFirstMaterial()
        {
            Assert.AreEqual(Result.Installed, Apply(Copy()));
            Assert.AreEqual(TestAvatar.Folder + "/TestEye " + a.root.name + ".mat", PathOf(Worn));
            Assert.IsNull(Worn.parent, "a copy, no variant");
            Assert.AreEqual(Worn, a.body.sharedMaterials.Last());
            Assert.AreEqual(a.eye, a.Marker.recipe.material);
            Assert.IsTrue(EyeVariant.IsCopy(PathOf(Worn)));
            Assert.IsFalse(EyeVariant.IsCopy(PathOf(a.eye)));
            StringAssert.Contains("DocMeEyeCopy", File.ReadAllText(PathOf(Worn) + ".meta"), "known as a copy after a restart too");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AHeadWithoutAMaterialFileGetsAFolderNextToItsModel(bool unsaved)
        {
            a.body.sharedMaterials = new[] { unsaved ? a.Keep(new Material(a.face)) : null };
            Apply(Copy(deform: false));
            Assert.AreEqual(TestAvatar.Folder + "/EyeShader/TestEye " + a.root.name + ".mat", PathOf(Worn));
        }

        [Test]
        public void TheHeadIsTheMeshTheAvatarSpeaksWith()
        {
            a.Dispose();
            a = new TestAvatar(blink: true);
            AssetDatabase.CreateFolder(TestAvatar.Folder, "Hood");
            var hood = new Material(a.face);
            AssetDatabase.CreateAsset(hood, TestAvatar.Folder + "/Hood/Hood.mat");
            var other = new GameObject("Hood").AddComponent<SkinnedMeshRenderer>();
            other.transform.SetParent(a.root.transform, false);
            other.bones = a.body.bones;
            other.sharedMesh = a.source;
            other.sharedMaterials = new[] { hood };
            Assert.AreEqual(a.body, EyeBlink.Head(a.root), "the one it blinks with");
            using (var so = new SerializedObject(a.root.GetComponents<MonoBehaviour>().First(c => c.GetType().Name == "VRCAvatarDescriptor")))
            {
                so.FindProperty("VisemeSkinnedMesh").objectReferenceValue = other;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            Apply(Copy());
            Assert.AreEqual(TestAvatar.Folder + "/Hood", Path.GetDirectoryName(PathOf(Worn)).Replace('\\', '/'));
        }

        [Test]
        public void AnotherInstallKeepsTheCopyAndWhatWasChangedOnIt()
        {
            Apply(Copy());
            var copy = Worn;
            copy.SetColor("_Color", Color.green);
            copy.SetFloat("_TE_EyeWidth", 0.7f);
            var files = Files();

            Apply(Again());
            Assert.AreEqual(copy, Worn);
            Assert.AreEqual(Color.green, copy.GetColor("_Color"));
            Assert.AreEqual(0.7f, copy.GetFloat("_TE_EyeWidth"));
            CollectionAssert.AreEqual(files, Files());

            var preview = EyeInstallerCore.Preview(a.root, a.Detect(), Again());
            Assert.AreEqual(Color.green, a.body.sharedMaterials.Last().GetColor("_Color"), "the preview shows it too");
            preview.Restore();
        }

        [Test]
        public void ACopyLosesTheIrissShapeAgainButNothingElse()
        {
            Apply(Copy());
            var iris = new IrisMatch { width = 0.8f, painted = a.face };
            EyeMaterial.Match(Worn, iris);
            Worn.SetColor("_Color", Color.green);
            var plain = Again();
            plain.variantMatched = true;
            Apply(plain);
            Assert.AreEqual(a.eye.GetFloat("_TE_EyeWidth"), Worn.GetFloat("_TE_EyeWidth"));
            Assert.AreEqual(Color.green, Worn.GetColor("_Color"));
            Assert.IsFalse(a.Marker.recipe.variantMatched);
        }

        [Test]
        public void AnInstallFromBeforeKeepsItsMaterial()
        {
            Apply(a.Options());
            Assert.IsNull(Worn);
            Assert.AreEqual(a.eye, a.Marker.createdEyes[0].go.GetComponent<MeshRenderer>().sharedMaterial);
            Assert.IsFalse(EyeInstallerCore.FromRecipe(new DocMeEyeRecipe()).copyMaterial);

            var variant = FromBefore(copy: false);
            variant.SetFloat("_TE_EyeWidth", 0.8f);
            variant.SetColor("_Color", Color.green);
            var old = Again();
            old.copyMaterial = true;
            Apply(old);
            Assert.AreEqual(variant, Worn);
            Assert.AreEqual(a.eye, variant.parent, "still follows the creator's material");
            Assert.AreEqual(a.eye.GetFloat("_TE_EyeWidth"), variant.GetFloat("_TE_EyeWidth"));
            Assert.AreEqual(Color.green, variant.GetColor("_Color"));
        }

        /// <summary>An avatar as 1.13.0 left it: a variant in place of a copy, and no note of what was set on it.</summary>
        Material FromBefore(bool copy)
        {
            Apply(copy ? Copy() : a.Options());
            var variant = new Material(a.eye) { parent = a.eye };
            AssetDatabase.CreateAsset(variant, TestAvatar.Folder + "/Old.mat");
            var r = a.Marker.recipe;
            (r.version, r.copyMaterial, r.variant, r.variantMatched, r.variantStencil) = (1, false, variant, false, false);
            return variant;
        }

        [Test]
        public void WhatIsSetByHandOnAVariantFromBeforeStays([Values] bool copy)
        {
            var variant = FromBefore(copy);
            variant.SetFloat("_TE_StencilRef", 7f);
            variant.SetFloat("_TE_EyeWidth", 0.8f);
            EyeInstallerCore.Options Next() { var o = Again(); o.copyMaterial = copy; o.pupil = new Vector2(0.05f, 0f); return o; }
            Apply(Next());
            Assert.AreEqual(variant, Worn);
            Assert.AreEqual((a.eye.GetFloat("_TE_StencilRef"), a.eye.GetFloat("_TE_EyeWidth")), (variant.GetFloat("_TE_StencilRef"), variant.GetFloat("_TE_EyeWidth")), "may be from the old install");

            for (int i = 0; i < 2; i++)
            {
                variant.SetFloat("_TE_StencilRef", 3f);
                variant.SetFloat("_TE_EyeWidth", 0.7f);
                variant.renderQueue = 2470;
                Apply(Next());
                Assert.AreEqual((3f, 0.7f, 2470), (variant.GetFloat("_TE_StencilRef"), variant.GetFloat("_TE_EyeWidth"), variant.renderQueue), "set by hand");
                Assert.AreEqual(a.eye, variant.parent);
            }
        }

        [Test]
        public void WithoutTheCreatorsMaterialTheCopyTakesItsPlace()
        {
            Apply(Copy());
            var copy = Worn;
            a.Marker.recipe.material = null;
            Assert.AreEqual(Result.Installed, Apply(Again()));
            Assert.AreEqual(copy, a.Marker.recipe.material);
            Assert.AreNotEqual(copy, Worn);
        }

        [Test]
        public void WhatCannotBeInstalledLeavesNoCopy()
        {
            a.Dispose();
            a = new TestAvatar(eyesOnFace: false);
            a.body.enabled = false;
            var files = Files();
            var o = Copy();
            Assert.AreEqual(Result.NoEyeSurface, EyeInstallerCore.Apply(a.root, () => a.Detect().ConvertAll(d => { d.renderer = null; d.island.Clear(); return d; }), o, out _));
            CollectionAssert.AreEqual(files, Files());
            CollectionAssert.IsEmpty(a.NewMaterialFiles(), "without a head it would lie there");
        }

        [Test]
        public void ThePreviewMakesNoCopy()
        {
            var files = Files();
            EyeInstallerCore.Preview(a.root, a.Detect(), Copy()).Restore();
            CollectionAssert.AreEqual(files, Files());
        }
    }
}
