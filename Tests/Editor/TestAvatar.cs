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
    /// the generated mesh folder, the watch list and the session list as they were before the test.</summary>
    sealed class TestAvatar : System.IDisposable
    {
        public const string Folder = "Assets/ZzDocMeEyeInstallerTest";

        public readonly Scene scene;
        public readonly GameObject root;
        public readonly SkinnedMeshRenderer body;
        public readonly Mesh source;
        public readonly Material face, eye;
        public readonly int moleVertex;

        readonly HashSet<string> meshesBefore;
        readonly string watchBefore, sessionBefore;
        readonly List<Object> extra = new List<Object>();

        public TestAvatar()
        {
            meshesBefore = new HashSet<string>(GeneratedMeshes.MeshFiles(GeneratedMeshes.Folders));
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
            var bones = new[] { head, eyeL, eyeR };

            var v = new List<Vector3>(); var uv = new List<Vector2>(); var w = new List<BoneWeight>(); var t = new List<int>();
            Grid(v, uv, w, t, new Vector3(0f, 1.55f, 0.07f), 0.1f, 6, 0);
            Grid(v, uv, w, t, new Vector3(-0.03f, 1.55f, 0.072f), 0.01f, 3, 1);
            Grid(v, uv, w, t, new Vector3(0.03f, 1.55f, 0.072f), 0.01f, 3, 2);
            moleVertex = v.Count;
            Grid(v, uv, w, t, new Vector3(0f, 1.48f, 0.072f), 0.004f, 2, 0);

            source = new Mesh { name = "TestFace" };
            source.SetVertices(v); source.SetUVs(0, uv); source.SetTriangles(t, 0);
            source.boneWeights = w.ToArray();
            source.bindposes = bones.Select(b => b.worldToLocalMatrix * bodyGo.transform.localToWorldMatrix).ToArray();
            source.RecalculateNormals(); source.RecalculateTangents(); source.RecalculateBounds();
            AssetDatabase.CreateAsset(source, Folder + "/TestFace.asset");

            face = new Material(Shader.Find("Standard")) { name = "TestSkin" };
            eye = new Material(Shader.Find("Standard")) { name = "TestEye" };
            AssetDatabase.CreateAsset(face, Folder + "/TestSkin.mat");
            AssetDatabase.CreateAsset(eye, Folder + "/TestEye.mat");

            body.bones = bones;
            body.rootBone = head;
            body.sharedMesh = source;
            body.sharedMaterials = new[] { face };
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
                    t.AddRange(new[] { a, c, b, b, c, d });
                }
        }

        public EyeInstallerCore.Options Options(bool deform = false) => new EyeInstallerCore.Options { material = eye, deformWithFace = deform };

        public List<EyeData> Detect() => EyeAvatarDetector.Detect(root, out _);

        public EyeInstallerCore.InstallResult Install(bool deform = false) => EyeInstallerCore.Install(root, Detect(), Options(deform));

        public DocMeEyeInstall Marker => root.GetComponent<DocMeEyeInstall>();

        public List<string> NewMeshFiles() => GeneratedMeshes.MeshFiles(GeneratedMeshes.Folders).Where(p => !meshesBefore.Contains(p)).ToList();

        public static bool OnDisk(Object o) => o != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(o)) && File.Exists(AssetDatabase.GetAssetPath(o));

        public static bool Watched(Object o) => GeneratedMeshes.ReadWatch().Contains(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(o)));

        public T Keep<T>(T o) where T : Object { extra.Add(o); return o; }

        public void Dispose()
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) Undo.ClearUndo(t.gameObject);
            foreach (var o in extra) if (o is GameObject g) foreach (var t in g.GetComponentsInChildren<Transform>(true)) Undo.ClearUndo(t.gameObject);
            EditorSceneManager.ClosePreviewScene(scene);
            foreach (var o in extra) if (o != null && !(o is GameObject)) Object.DestroyImmediate(o, true);
            foreach (var p in NewMeshFiles()) AssetDatabase.DeleteAsset(p);
            AssetDatabase.DeleteAsset(Folder);
            if (watchBefore != null) File.WriteAllText(GeneratedMeshes.WatchFile, watchBefore);
            else if (File.Exists(GeneratedMeshes.WatchFile)) File.Delete(GeneratedMeshes.WatchFile);
            SessionState.SetString(GeneratedMeshes.SessionKey, sessionBefore);
        }
    }
}
