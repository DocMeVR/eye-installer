using System.Collections.Generic;
using System.IO;
using System.Linq;
using DocMe.HideIslands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DocMe.EyeInstaller.Tests
{
    /// <summary>A small avatar in a preview scene: a face sheet on the head, one small eye sheet on each eye bone
    /// (named the way the detector's name search finds them) and a small mole on the face for hide tests. Also keeps
    /// the generated mesh folder, the watch list and the session list as they were before the test. With blink it has
    /// eyelids and an avatar descriptor that blinks with them; without eyesOnFace the face mesh lacks the eye bones.</summary>
    sealed class TestAvatar : System.IDisposable
    {
        public const string Folder = "Assets/ZzDocMeEyeInstallerTest";

        public readonly Scene scene;
        public readonly GameObject root;
        public readonly SkinnedMeshRenderer body;
        public readonly Mesh source;
        public readonly Material face, eye;
        public readonly int eyeVertex, moleVertex;

        readonly HashSet<string> meshesBefore, materialsBefore;
        readonly string watchBefore, sessionBefore;
        readonly List<Object> extra = new List<Object>();

        public TestAvatar(bool blink = false, bool eyesOnFace = true)
        {
            meshesBefore = new HashSet<string>(GeneratedMeshes.MeshFiles(GeneratedMeshes.Folders));
            materialsBefore = new HashSet<string>(MaterialFiles());
            watchBefore = File.Exists(GeneratedMeshes.WatchFile) ? File.ReadAllText(GeneratedMeshes.WatchFile) : null;
            sessionBefore = SessionState.GetString(GeneratedMeshes.SessionKey, "");
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));

            scene = EditorSceneManager.NewPreviewScene();
            root = new GameObject("DocMeTestAvatar");
            SceneManager.MoveGameObjectToScene(root, scene);
            var head = Child(root.transform, "Head", new Vector3(0f, 1.55f, 0f));
            var eyeL = Child(head, "Eye_L", new Vector3(-0.03f, 1.55f, 0.05f));
            var eyeR = Child(head, "Eye_R", new Vector3(0.03f, 1.55f, 0.05f));
            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(root.transform, false);
            body = bodyGo.AddComponent<SkinnedMeshRenderer>();
            var bones = eyesOnFace ? new[] { head, eyeL, eyeR } : new[] { head };

            var v = new List<Vector3>(); var uv = new List<Vector2>(); var w = new List<BoneWeight>(); var t = new List<int>();
            Grid(v, uv, w, t, new Vector3(0f, 1.55f, 0.07f), 0.1f, 6, 0);
            eyeVertex = v.Count;
            Grid(v, uv, w, t, new Vector3(-0.03f, 1.55f, 0.072f), 0.01f, 3, eyesOnFace ? 1 : 0);
            Grid(v, uv, w, t, new Vector3(0.03f, 1.55f, 0.072f), 0.01f, 3, eyesOnFace ? 2 : 0);
            moleVertex = v.Count;
            Grid(v, uv, w, t, new Vector3(0f, 1.48f, 0.072f), 0.004f, 2, 0);

            source = new Mesh { name = "TestFace" };
            source.SetVertices(v); source.SetUVs(0, uv); source.SetTriangles(t, 0);
            source.boneWeights = w.ToArray();
            source.bindposes = bones.Select(b => b.worldToLocalMatrix * bodyGo.transform.localToWorldMatrix).ToArray();
            source.RecalculateNormals(); source.RecalculateTangents(); source.RecalculateBounds();
            if (blink) AddLids();
            AssetDatabase.CreateAsset(source, Folder + "/TestFace.asset");

            face = new Material(Shader.Find("Standard")) { name = "TestSkin" };
            eye = new Material(Shader.Find("Standard")) { name = "TestEye" };
            AssetDatabase.CreateAsset(face, Folder + "/TestSkin.mat");
            AssetDatabase.CreateAsset(eye, Folder + "/TestEye.mat");

            body.bones = bones;
            body.rootBone = head;
            body.sharedMesh = source;
            body.sharedMaterials = new[] { face };
            if (blink) BlinkWith(source.GetBlendShapeIndex("Blink"));
        }

        // The row of face vertices just above the eyes is the upper lid, the row above it the brows.
        void AddLids()
        {
            // The left eye lies at -x. Real blinks turn the iris a little as well.
            void Shape(string name, float row, float move, int side = 0, float turn = 0f)
            {
                Vector3[] deltas = new Vector3[source.vertexCount], normals = new Vector3[source.vertexCount];
                var at = source.vertices;
                for (int i = 0; i < eyeVertex; i++)
                    if (Mathf.Abs(at[i].y - row) < 0.01f && at[i].x * side >= 0f) deltas[i] = Vector3.up * move;
                for (int i = eyeVertex; i < moleVertex; i++) normals[i] = new Vector3(turn, turn, 0f);
                source.AddBlendShapeFrame(name, 100f, deltas, normals, null);
            }
            Shape("Brows", 1.61f, 0.02f);
            Shape("Blink", 1.57f, -0.02f, turn: 0.3f);
            Shape("Left only", 1.57f, -0.018f, side: -1);
            Shape("Squint", 1.57f, -0.01f);
            Shape("Wide", 1.57f, 0.01f);
            Shape("Right only", 1.57f, -0.018f, side: 1);
        }

        // By name, as the installer reads it: the tests compile without the avatars SDK too.
        void BlinkWith(int shape)
        {
            var type = TypeCache.GetTypesDerivedFrom<MonoBehaviour>().First(x => x.Name == "VRCAvatarDescriptor");
            using (var so = new SerializedObject(root.AddComponent(type)))
            {
                var look = so.FindProperty("customEyeLookSettings");
                var eyelids = look.FindPropertyRelative("eyelidType");
                eyelids.enumValueIndex = System.Array.IndexOf(eyelids.enumNames, "Blendshapes");
                look.FindPropertyRelative("eyelidsSkinnedMesh").objectReferenceValue = body;
                var shapes = look.FindPropertyRelative("eyelidsBlendshapes");
                shapes.arraySize = 3;
                for (int i = 0; i < 3; i++) shapes.GetArrayElementAtIndex(i).intValue = i == 0 ? shape : -1;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        /// <summary>Blinks through VRChat's own face tracking from now on: a shape per eye, mapped to its key or behind a
        /// formula next to others that read the key too. False when the avatars SDK is too old for it.</summary>
        public bool BlinkWithFaceTracking(bool formula)
        {
            var descriptor = root.GetComponents<MonoBehaviour>().First(c => c.GetType().Name == "VRCAvatarDescriptor");
            var keys = descriptor.GetType().GetNestedType("FaceTrackingKey");
            if (keys == null) return false;
            using (var so = new SerializedObject(descriptor))
            {
                var eyelids = so.FindProperty("customEyeLookSettings.eyelidType");
                eyelids.enumValueIndex = System.Array.IndexOf(eyelids.enumNames, "FaceTracking");
                so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh").objectReferenceValue = null;
                so.FindProperty("enableFaceTracking").boolValue = true;
                var meshes = so.FindProperty("faceTrackingMeshes");
                meshes.arraySize = 1;
                meshes.GetArrayElementAtIndex(0).objectReferenceValue = body;
                var sets = so.FindProperty("faceTrackingBlendshapesSetList");
                sets.arraySize = formula ? 0 : 1;
                var formulas = so.FindProperty("faceTrackingParameterBehaviors");
                formulas.arraySize = 0;
                foreach (var side in new[] { "Left", "Right" })
                {
                    string key = "EyeClosed" + side;
                    if (!formula)
                    {
                        var names = sets.GetArrayElementAtIndex(0).FindPropertyRelative("faceTrackingBlendshapeNames");
                        int k = System.Convert.ToInt32(System.Enum.Parse(keys, key));
                        if (names.arraySize < 100) names.arraySize = 100;
                        names.GetArrayElementAtIndex(k).stringValue = side + " only";
                        continue;
                    }
                    foreach (var shape in new[] { "Squint", side + " only", "Wide" })
                    {
                        formulas.arraySize++;
                        var f = formulas.GetArrayElementAtIndex(formulas.arraySize - 1);
                        var target = f.FindPropertyRelative("targetMode");
                        target.enumValueIndex = System.Array.IndexOf(target.enumNames, "ApplyToBlendshape");
                        f.FindPropertyRelative("targetBlendshapeName").stringValue = shape;
                        f.FindPropertyRelative("customExpression").stringValue = shape == "Wide" ? "" : "min(" + key + "*1.1,1)";
                        var inputs = f.FindPropertyRelative("inputTrackingKeyNames");
                        inputs.arraySize = shape == "Wide" ? 1 : 0;
                        if (shape == "Wide") inputs.GetArrayElementAtIndex(0).stringValue = key;
                    }
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return true;
        }

        static Transform Child(Transform parent, string name, Vector3 world)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = world;
            return go.transform;
        }

        // A square sheet facing +Z (the avatar's front), n by n vertices, all weighted to one bone.
        static void Grid(List<Vector3> v, List<Vector2> uv, List<BoneWeight> w, List<int> t, Vector3 center, float half, int n, int bone)
        {
            int start = v.Count;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (n - 1f), s = y / (n - 1f);
                    v.Add(center + new Vector3((u * 2f - 1f) * half, (s * 2f - 1f) * half, 0f));
                    uv.Add(new Vector2(u, s));
                    w.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1f });
                }
            for (int y = 0; y < n - 1; y++)
                for (int x = 0; x < n - 1; x++)
                {
                    int a = start + y * n + x, b = a + 1, c = a + n, d = c + 1;
                    t.AddRange(new[] { a, b, c, b, d, c });
                }
        }

        public EyeInstallerCore.Options Options(bool deform = false) => new EyeInstallerCore.Options { material = eye, deformWithFace = deform };

        public List<EyeData> Detect() => EyeAvatarDetector.Detect(root, out _);

        public EyeInstallerCore.InstallResult Install(bool deform = false) => EyeInstallerCore.Install(root, Detect(), Options(deform));

        public DocMeEyeInstall Marker => root.GetComponent<DocMeEyeInstall>();

        public List<string> NewMeshFiles() => GeneratedMeshes.MeshFiles(GeneratedMeshes.Folders).Where(p => !meshesBefore.Contains(p)).ToList();

        const string Materials = SourceModel.GenRoot + "/Materials";
        static IEnumerable<string> MaterialFiles() => Directory.Exists(Materials) ? Directory.GetFiles(Materials, "*.mat").Select(p => p.Replace('\\', '/')) : new string[0];
        public List<string> NewMaterialFiles() => MaterialFiles().Where(p => !materialsBefore.Contains(p)).ToList();

        /// <summary>A shader with the settings the installer looks for on an eye.</summary>
        public Shader EyeShader() => WriteShader("TestEye", "_TE_GazeBias _TE_EyeSize _TE_EyeWidth _TE_EyeEgg _TE_PupilX _TE_PupilY _TE_StencilRef _TE_StencilReadMask _TE_StencilWriteMask _TE_StencilComp _TE_StencilPass _TE_StencilFail _TE_StencilZFail");
        /// <summary>One with a name the search for eyes in the project looks at.</summary>
        public Shader ListedEyeShader() => WriteShader("TestListedEye", "_TE_GazeBias", "DocMe/Hidden Test/");
        public Shader StencilShader() => WriteShader("TestIris", "_StencilRef _StencilPass");

        public Shader ReadingShader() => WriteShader("TestReading", "_StencilRef _StencilComp _StencilPass");
        public Shader VeilShader() => WriteShader("TestVeil", "_DstBlend _ZWrite");

        /// <summary>Draws an outline in a pass of its own, as toon shaders do.</summary>
        public Shader OutlineShader() => WriteShader("TestOutline", "_OutlineWidth _OutlineZWrite", pass: "Pass { Name \"FORWARD_OUTLINE\" Cull Front ZWrite [_OutlineZWrite] Color (0,0,0,1) }", picture: "_MainTex (\"Picture\", 2D) = \"white\" {}\n");

        static Shader WriteShader(string name, string floats, string menu = "Hidden/DocMe/", string pass = "", string picture = "")
        {
            string path = Folder + "/" + name + ".shader";
            if (!File.Exists(path))
            {
                File.WriteAllText(path, "Shader \"" + menu + name + "\" { Properties { _Color (\"Color\", Color) = (1,1,1,1)\n" + picture
                    + string.Join("\n", floats.Split(' ').Select(f => f + " (\"" + f + "\", Float) = " + (f.EndsWith("StencilComp") ? "8" : "0")))
                    + "\n} SubShader { Pass { Color [_Color] } " + pass + " } }");
                AssetDatabase.ImportAsset(path);
            }
            return AssetDatabase.LoadAssetAtPath<Shader>(path);
        }

        public static bool OnDisk(Object o) => o != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(o)) && File.Exists(AssetDatabase.GetAssetPath(o));

        public static bool Watched(Object o) => GeneratedMeshes.ReadWatch().Contains(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(o)));

        public T Keep<T>(T o) where T : Object { extra.Add(o); return o; }

        public void Dispose()
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) Undo.ClearUndo(t.gameObject);
            foreach (var o in extra) if (o is GameObject g) foreach (var t in g.GetComponentsInChildren<Transform>(true)) Undo.ClearUndo(t.gameObject);
            EditorSceneManager.ClosePreviewScene(scene);
            foreach (var o in extra) if (o != null && !(o is GameObject)) Object.DestroyImmediate(o, true);
            foreach (var p in NewMeshFiles().Concat(NewMaterialFiles())) AssetDatabase.DeleteAsset(p);
            if (materialsBefore.Count == 0 && AssetDatabase.IsValidFolder(Materials) && Directory.GetFileSystemEntries(Materials).Length == 0) AssetDatabase.DeleteAsset(Materials);
            AssetDatabase.DeleteAsset(Folder);
            if (watchBefore != null) File.WriteAllText(GeneratedMeshes.WatchFile, watchBefore);
            else if (File.Exists(GeneratedMeshes.WatchFile)) File.Delete(GeneratedMeshes.WatchFile);
            SessionState.SetString(GeneratedMeshes.SessionKey, sessionBefore);
        }
    }
}
