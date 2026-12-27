using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using DocMe.HideIslands;
using HideL = DocMe.HideIslands.L;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>Guided installer: 1 Avatar, 2 Eyes, 3 Look, 4 Done. Hiding leftover parts lives on the
    /// Done page. Advanced settings stay behind folds so the first screen shows one thing to do.</summary>
    public class EyeInstallerWindow : EditorWindow
    {
        const string PK = "DocMe.EyeInstaller.";
        const string HideKey = "HIDE";

        enum Page { Avatar, Eyes, Look, Done }
        Page page = Page.Avatar;

        GameObject avatar;
        Material material;
        Mesh eyeMesh;                    // null => generated quad
        SkinnedMeshRenderer eyeRenderer; // null => auto (hide on every active body mesh)
        bool hideOriginal = true;
        bool inSocket = true;
        bool deformWithFace = true;
        bool flattenEye = true;
        bool deleteOriginal = false;
        bool sinkIntoHead = true;
        bool dropBackFaces = true;
        int evenEyeShapes = 0;
        bool reactToBlink = false;
        bool matchIris = true;
        float roundness = 0f;
        bool socket = false;             // an eye socket in place of painted eyeballs
        int socketRing = 0;              // the lid edge the creator chose, 0 = found
        double edgeShownUntil;           // the Scene view draws the lid edge until then
        System.Action unmatched;         // puts size, place and angle back to what they were before the tick
        bool lockAspect = true;
        float widthFactor = 1.3f;
        float heightFactor = 1.3f;
        float depthOffset = 0f;
        float verticalOffset = 0f;
        float horizontalOffset = 0f;
        float rollOffset = 0f;
        float rollRightOffset = 0f;
        int rollMode = EyeInstallerCore.RollMirror;
        float angleOut = 0f;
        float angleUp = 0f;
        Vector2 pupil;
        readonly EyeFinder eyesInProject = new EyeFinder();
        bool showEyes;

        readonly HidePickSession hides = new HidePickSession();
        bool advancedEyes, advancedLook, advancedDone, showDetails, showPresets;

        DocMeEyePreset preset;
        bool previewOn = true;                       // Look page: show the result in the Scene view before installing
        EyeInstallerCore.EyePreview preview;         // live result, nothing saved
        bool previewDirty;
        double previewStamp;
        bool previewSwapped;                         // an existing install is parked while previewing
        readonly List<GameObject> parkedEyes = new List<GameObject>();
        readonly OriginalsView originals = new OriginalsView();
        readonly IslandPreview previews = new IslandPreview();
        bool showOriginal = false;
        string pickMode;                 // "L" / "R" / HideKey while clicking in the Scene view, else null
        readonly Dictionary<string, List<IslandPick>> seeds = new Dictionary<string, List<IslandPick>>();
        // The eye picks the installed avatar was built with. They only resolve on the uncovered original mesh, so they are
        // turned into seeds when an install or a preview runs, for every eye the creator has not clicked again.
        readonly List<DocMePick> savedPicks = new List<DocMePick>();

        List<EyeData> detected;
        string detectLog = "";
        string log = "";
        Vector2 scroll;

        [MenuItem("Tools/DocMe/Eye Shader Installer")]
        static void Open()
        {
            var w = GetWindow<EyeInstallerWindow>("DocMe Eyes");
            w.minSize = new Vector2(380, 420);
            if (w.position.height < 560 || w.position.width < 400)
                w.position = new Rect(w.position.x, w.position.y, Mathf.Max(w.position.width, 440), 620);
        }

        void OnEnable()
        {
            LoadSettings();
            if (material == null) material = FindDefaultMaterial();
            if (avatar == null) avatar = StartAvatar();
            previewOn = EditorPrefs.GetBool(PK + "preview", true);
            SceneView.duringSceneGui += OnSceneGUI;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorApplication.update += OnUpdate;
            EditorApplication.projectChanged += OnProjectChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            AssemblyReloadEvents.beforeAssemblyReload += EndPreview;
            EditorApplication.playModeStateChanged += OnPlayMode;
            if (avatar != null) OnAvatarSet();
        }

        void OnProjectChanged() => eyesInProject.Forget();
        void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path) => EndTemporaryViews();
        void OnPlayMode(PlayModeStateChange change) { if (change == PlayModeStateChange.ExitingEditMode) EndTemporaryViews(); }

        void OnDisable()
        {
            EndPreview();
            SaveSettings();
            SceneView.duringSceneGui -= OnSceneGUI;
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.update -= OnUpdate;
            EditorApplication.projectChanged -= OnProjectChanged;
            eyesInProject.Stop();
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
            AssemblyReloadEvents.beforeAssemblyReload -= EndPreview;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            previews.Clear();
            pickMode = null;
            showOriginal = false;
            originals.End();
        }

        // Where the boxed controls of the guide pictures are drawn, in screen points. Only the docs capture sets it.
        static System.Action<string, Rect> controlRects;

        void Mark(string name)
        {
            if (controlRects != null && Event.current.type == EventType.Repaint) Report(name, GUILayoutUtility.GetLastRect());
        }

        void MarkField(string name)
        {
            if (controlRects == null || Event.current.type != EventType.Repaint) return;
            var r = GUILayoutUtility.GetLastRect();
            r.xMin += EditorGUIUtility.labelWidth;
            Report(name, r);
        }

        void MarkText(string name, GUIStyle style, string text)
        {
            if (controlRects == null || Event.current.type != EventType.Repaint) return;
            var r = GUILayoutUtility.GetLastRect();
            r.width = Mathf.Min(r.width, style.CalcSize(new GUIContent(text)).x);
            Report(name, r);
        }

        void MarkHere(string name)
        {
            if (controlRects == null) return;
            var r = GUILayoutUtility.GetRect(0f, 0f);
            if (Event.current.type == EventType.Repaint) Report(name, r);
        }

        static void Report(string name, Rect r)
        {
            Vector2 a = GUIUtility.GUIToScreenPoint(r.min), b = GUIUtility.GUIToScreenPoint(r.max);
            controlRects(name, Rect.MinMaxRect(a.x, a.y, b.x, b.y));
        }

        // Warnings from the last action, shown on the page (the Details fold keeps the full report).
        readonly List<DocMeHelp.Notice> notices = new List<DocMeHelp.Notice>();

        void TakeNotices() { notices.Clear(); notices.AddRange(DocMeHelp.TakeNoted()); }

        void Notify(string key, string text)
        {
            notices.Clear();
            if (!string.IsNullOrEmpty(text)) notices.Add(new DocMeHelp.Notice { key = key, text = text });
        }

        void DrawNotices()
        {
            if (notices.Count == 0) return;
            foreach (var n in notices) DocMeHelp.Line(n.text.Trim(), _warn, n.key);
            EditorGUILayout.Space(6);
        }

        internal void OnUndoRedo()
        {
            previews.Clear();
            if (originals.Outdated) { EndTemporaryViews(); MarkPreviewDirty(); }
            if (hides.Count != hides.Picks.Count) hides.Reload();
            if (page == Page.Done) ReadFit();
            Repaint();
        }

        /// <summary>The sliders of the Done page follow the placed eyes, which Undo moves back.</summary>
        void ReadFit()
        {
            var marker = Installed();
            if (marker == null || marker.appliedAt == 0 || ReusesEye()) return;
            var r = marker.recipe;
            widthFactor = r.widthFactor; heightFactor = r.heightFactor;
            if (!Mathf.Approximately(widthFactor, heightFactor)) lockAspect = false;
            depthOffset = r.depthOffset; verticalOffset = r.verticalOffset; horizontalOffset = r.horizontalOffset;
            SaveSettings();
        }

        // The outcome of the last Apply or Rebuild when it needs the creator's attention. Cleared on a page change.
        string banner, bannerKey;
        MessageType bannerType;

        void Banner(string text, MessageType type, string key = null) { banner = text; bannerType = type; bannerKey = key; }

        void DrawBanner()
        {
            if (string.IsNullOrEmpty(banner)) return;
            DocMeHelp.Box(banner, bannerType, bannerKey);
            EditorGUILayout.Space(6);
        }

        /// <summary>Ends the live preview and the original-eyes view in every open installer window. The VRChat SDK
        /// calls this before it copies the avatar for an upload, which saves nothing and enters no Play mode.</summary>
        public static void EndTemporaryViewsEverywhere()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<EyeInstallerWindow>()) w.EndTemporaryViews();
        }

        /// <summary>The same before a prefab or scene is written. A prefab that is open saves itself after every change, so
        /// there the live preview comes back.</summary>
        internal static void EndTemporaryViewsForSaving()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<EyeInstallerWindow>())
            {
                bool again = w.preview != null && w.avatar != null && UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(w.avatar) != null;
                w.EndTemporaryViews();
                if (again) w.MarkPreviewDirty();
            }
        }

        /// <summary>The same for the windows that show one avatar, before a rebuild of its eyes. A live preview starts over
        /// afterwards.</summary>
        internal static void EndTemporaryViewsEverywhere(GameObject avatar)
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<EyeInstallerWindow>())
                if (w.avatar == avatar) { w.EndTemporaryViews(); w.MarkPreviewDirty(); }
        }

        internal void EndTemporaryViews()
        {
            showOriginal = false;
            EndPreview();
            originals.End();
            Repaint();
        }


        void SaveSettings()
        {
            EditorPrefs.SetString(PK + "material", AssetGuid(material));
            EditorPrefs.SetString(PK + "eyeMesh", AssetGuid(eyeMesh));
            EditorPrefs.SetString(PK + "avatar", avatar != null ? GlobalObjectId.GetGlobalObjectIdSlow(avatar).ToString() : "");
            EditorPrefs.SetBool(PK + "hideOriginal", hideOriginal);
            EditorPrefs.SetBool(PK + "inSocket", inSocket);
            EditorPrefs.SetBool(PK + "reuseEye", deformWithFace);   // "deformWithFace" up to 1.13.0, when flat was the default
            EditorPrefs.SetBool(PK + "flattenEye", flattenEye);
            EditorPrefs.SetBool(PK + "deleteOriginal", deleteOriginal);
            EditorPrefs.SetBool(PK + "sinkIntoHead", sinkIntoHead);
            EditorPrefs.SetBool(PK + "dropBackFaces", dropBackFaces);
            EditorPrefs.SetInt(PK + "evenEyeShapes", evenEyeShapes);
            EditorPrefs.SetBool(PK + "reactToBlink", reactToBlink);
            EditorPrefs.SetBool(PK + "matchIris", matchIris);
            EditorPrefs.SetFloat(PK + "roundness", roundness);
            EditorPrefs.SetBool(PK + "socket", socket);
            EditorPrefs.SetInt(PK + "socketRing", socketRing);
            EditorPrefs.SetBool(PK + "lockAspect", lockAspect);
            EditorPrefs.SetBool(PK + "preview", previewOn);
            EditorPrefs.SetBool("DocMe.IslandHide.delete", hides.deleteGeometry);
            EditorPrefs.SetBool("DocMe.IslandHide.sink", hides.sinkIntoHead);
            EditorPrefs.SetFloat(PK + "widthFactor", widthFactor);
            EditorPrefs.SetFloat(PK + "heightFactor", heightFactor);
            EditorPrefs.SetFloat(PK + "depthOffset", depthOffset);
            EditorPrefs.SetFloat(PK + "verticalOffset", verticalOffset);
            EditorPrefs.SetFloat(PK + "horizontalOffset", horizontalOffset);
            EditorPrefs.SetFloat(PK + "rollOffset", rollOffset);
            EditorPrefs.SetFloat(PK + "rollRightOffset", rollRightOffset);
            EditorPrefs.SetInt(PK + "rollMode", rollMode);
            EditorPrefs.SetFloat(PK + "angleOut", angleOut);
            EditorPrefs.SetFloat(PK + "angleUp", angleUp);
            EditorPrefs.SetFloat(PK + "pupilIn", pupil.x);
            EditorPrefs.SetFloat(PK + "pupilUp", pupil.y);
        }

        void LoadSettings()
        {
            var m = LoadAsset<Material>(PK + "material"); if (m != null) material = m;
            eyeMesh          = LoadAsset<Mesh>(PK + "eyeMesh");
            hideOriginal     = EditorPrefs.GetBool(PK + "hideOriginal", hideOriginal);
            inSocket         = EditorPrefs.GetBool(PK + "inSocket", inSocket);
            deformWithFace   = EditorPrefs.GetBool(PK + "reuseEye", deformWithFace);
            flattenEye       = EditorPrefs.GetBool(PK + "flattenEye", flattenEye);
            deleteOriginal   = EditorPrefs.GetBool(PK + "deleteOriginal", deleteOriginal);
            sinkIntoHead     = EditorPrefs.GetBool(PK + "sinkIntoHead", sinkIntoHead);
            dropBackFaces    = EditorPrefs.GetBool(PK + "dropBackFaces", dropBackFaces);
            evenEyeShapes    = EditorPrefs.GetInt(PK + "evenEyeShapes", evenEyeShapes);
            reactToBlink     = EditorPrefs.GetBool(PK + "reactToBlink", reactToBlink);
            lockAspect       = EditorPrefs.GetBool(PK + "lockAspect", lockAspect);
            hides.deleteGeometry = EditorPrefs.GetBool("DocMe.IslandHide.delete", hides.deleteGeometry);
            hides.sinkIntoHead   = EditorPrefs.GetBool("DocMe.IslandHide.sink", hides.sinkIntoHead);
            widthFactor      = EditorPrefs.GetFloat(PK + "widthFactor", widthFactor);
            heightFactor     = EditorPrefs.GetFloat(PK + "heightFactor", heightFactor);
            depthOffset      = EditorPrefs.GetFloat(PK + "depthOffset", depthOffset);
            verticalOffset   = EditorPrefs.GetFloat(PK + "verticalOffset", verticalOffset);
            horizontalOffset = EditorPrefs.GetFloat(PK + "horizontalOffset", horizontalOffset);
            rollOffset       = EditorPrefs.GetFloat(PK + "rollOffset", rollOffset);
            rollRightOffset  = EditorPrefs.GetFloat(PK + "rollRightOffset", rollRightOffset);
            rollMode         = EditorPrefs.GetInt(PK + "rollMode", rollMode);
            EyeInstallerCore.SplitSameRoll(ref rollMode, rollOffset, ref rollRightOffset);
            angleOut         = EditorPrefs.GetFloat(PK + "angleOut", angleOut);
            angleUp          = EditorPrefs.GetFloat(PK + "angleUp", angleUp);
            roundness        = EditorPrefs.GetFloat(PK + "roundness", roundness);
            socket           = EditorPrefs.GetBool(PK + "socket", socket);
            socketRing       = EditorPrefs.GetInt(PK + "socketRing", socketRing);
            pupil            = new Vector2(EditorPrefs.GetFloat(PK + "pupilIn", 0f), EditorPrefs.GetFloat(PK + "pupilUp", 0f));
            if (EditorPrefs.HasKey(PK + "matchIris")) matchIris = EditorPrefs.GetBool(PK + "matchIris");
            else
            {
                PlainFit();   // the last numbers were made for eyes that were not matched
                EditorPrefs.DeleteKey(PK + "loadedInstall");   // an installed avatar brings its own back
            }
        }

        void PlainFit()
        {
            widthFactor = heightFactor = EyeInstallerCore.OwnSize; lockAspect = true;
            depthOffset = verticalOffset = horizontalOffset = rollOffset = rollRightOffset = angleOut = angleUp = 0f;
            rollMode = EyeInstallerCore.RollMirror;
        }

        /// <summary>Size, place and angle come on top of the matched iris, so they start from nothing with the tick and come
        /// back without it.</summary>
        internal void MatchIris(bool on)
        {
            if (matchIris == on) return;
            matchIris = on;
            if (on)
            {
                float w = widthFactor, h = heightFactor, depth = depthOffset, up = verticalOffset, apart = horizontalOffset;
                float roll = rollOffset, rollR = rollRightOffset, turn = angleOut, tilt = angleUp;
                int mode = rollMode;
                bool same = lockAspect;
                unmatched = () =>
                {
                    widthFactor = w; heightFactor = h; depthOffset = depth; verticalOffset = up; horizontalOffset = apart;
                    rollOffset = roll; rollRightOffset = rollR; angleOut = turn; angleUp = tilt; rollMode = mode; lockAspect = same;
                };
                PlainFit();
            }
            else unmatched?.Invoke();
        }

        internal static System.Func<GameObject> StartAvatar = () => LoadSavedAvatar() ?? AvatarFromSelection();

        static GameObject LoadSavedAvatar()
        {
            string id = EditorPrefs.GetString(PK + "avatar", "");
            if (string.IsNullOrEmpty(id) || !GlobalObjectId.TryParse(id, out var gid)) return null;
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) as GameObject;
        }

        /// <summary>The avatar root above whatever the user has selected in the Hierarchy.</summary>
        static GameObject AvatarFromSelection()
        {
            var t = Selection.activeTransform;
            if (t == null) return null;
            for (var p = t; p != null; p = p.parent)
            {
                var anim = p.GetComponent<Animator>();
                if (anim != null && anim.avatar != null && anim.avatar.isHuman) return p.gameObject;
            }
            return null;
        }

        // A saved choice wins. On first use, offer the single installed eye and leave
        // the field empty when several products are available.
        internal static Material FindDefaultMaterial()
        {
            Material result = null;
            foreach (string guid in AssetDatabase.FindAssets("t:Material Eye"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!HasStockEyeName(System.IO.Path.GetFileNameWithoutExtension(path))) continue;
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null || m.shader == null || !IsStockEye(m.name, m.shader.name)) continue;
                if (result != null) return null;
                result = m;
            }
            return result;
        }

        static bool HasStockEyeName(string materialName)
            => materialName.StartsWith("M_", System.StringComparison.Ordinal) && materialName.EndsWith("Eye", System.StringComparison.Ordinal);

        // Every DocMe eye ships as M_<name>Eye with the shader DocMe/<name>Eye.
        internal static bool IsStockEye(string materialName, string shaderName)
            => HasStockEyeName(materialName) && shaderName == "DocMe/" + materialName.Substring(2);

        static string AssetGuid(Object o)
        {
            string p = o != null ? AssetDatabase.GetAssetPath(o) : null;
            return string.IsNullOrEmpty(p) ? "" : AssetDatabase.AssetPathToGUID(p);
        }

        static T LoadAsset<T>(string key) where T : Object
        {
            string g = EditorPrefs.GetString(key, "");
            if (string.IsNullOrEmpty(g)) return null;
            string p = AssetDatabase.GUIDToAssetPath(g);
            return string.IsNullOrEmpty(p) ? null : AssetDatabase.LoadAssetAtPath<T>(p);
        }


        static GUIContent GC(string key, string tipKey = null) => new GUIContent(L.Text(key), L.Tip(tipKey ?? key + ".tip"));
        static GUIContent HGC(string key, string tipKey = null) => new GUIContent(HideL.Text(key), HideL.Tip(tipKey ?? key + ".tip"));

        GUIStyle _title, _big, _hint, _ok, _warn, _sel, _box, _choice;
        void EnsureStyles()
        {
            if (_box != null) return;
            _title  = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            _big    = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, wordWrap = true };
            _hint   = new GUIStyle(EditorStyles.label) { wordWrap = true };
            _hint.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.75f, 0.75f, 0.75f) : new Color(0.3f, 0.3f, 0.3f);
            _ok     = new GUIStyle(EditorStyles.label) { wordWrap = true, fontStyle = FontStyle.Bold };
            _ok.normal.textColor = new Color(0.35f, 0.75f, 0.4f);
            _warn   = new GUIStyle(EditorStyles.label) { wordWrap = true, fontStyle = FontStyle.Bold };
            _warn.normal.textColor = new Color(0.95f, 0.65f, 0.25f);
            _sel    = new GUIStyle(EditorStyles.label) { wordWrap = true, fontStyle = FontStyle.Bold };
            _sel.normal.textColor = new Color(1f, 0.55f, 0.5f);
            _box    = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(12, 12, 10, 10) };
            _choice = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(10, 10, 8, 8) };
        }

        void OnGUI()
        {
            EnsureStyles();
            DrawHeader();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space(6);
            DrawBanner();
            DrawNotices();
            switch (page)
            {
                case Page.Avatar: DrawAvatarPage(); break;
                case Page.Eyes:   DrawEyesPage(); break;
                case Page.Look:   DrawLookPage(); break;
                case Page.Done:   DrawDonePage(); break;
            }
            EditorGUILayout.Space(6);
            MarkHere("pageEnd");
            EditorGUILayout.EndScrollView();

            DrawFooter();
        }

        void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(L.Text("window.title"), _title);
                GUILayout.FlexibleSpace();
                if (DocMeLanguage.DrawPicker(L.Table.Languages())) Repaint();
            }

            // Step strip. Finished steps can be clicked; later ones wait until the step before is done.
            string[] names = { L.Text("step.avatar"), L.Text("step.eyes"), L.Text("step.look"), L.Text("step.done") };
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < names.Length; i++)
                {
                    var p = (Page)i;
                    bool reachable = CanReach(p);
                    bool current = page == p;
                    GUI.backgroundColor = current ? new Color(0.55f, 0.85f, 0.55f) : Color.white;
                    using (new EditorGUI.DisabledScope(!reachable))
                        if (GUILayout.Toggle(current, names[i], EditorStyles.miniButton, GUILayout.Height(22)) && !current) GoTo(p);
                    GUI.backgroundColor = Color.white;
                }
            }
        }

        bool CanReach(Page p)
        {
            switch (p)
            {
                case Page.Avatar: return true;
                case Page.Eyes:   return avatar != null;
                case Page.Look:   return avatar != null && ((detected != null && detected.Count > 0) || Clicked("L") || Clicked("R"));
                case Page.Done:   return HasInstall();
            }
            return false;
        }

        void GoTo(Page p)
        {
            if (pickMode != null) { pickMode = null; SceneView.RepaintAll(); }
            if (page == Page.Look && p != Page.Look) EndPreview();
            if (p == Page.Look) MarkPreviewDirty();
            page = p;
            notices.Clear();
            banner = null;
            scroll = Vector2.zero;
            GUIUtility.keyboardControl = 0;
        }

        void DrawFooter()
        {
            MarkHere("footerTop");
            EditorGUILayout.Space(2);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(page == Page.Avatar))
                    if (GUILayout.Button(L.Text("nav.back"), GUILayout.Height(26), GUILayout.Width(90)))
                        GoTo(page == Page.Done ? Page.Look : (Page)((int)page - 1));

                GUILayout.FlexibleSpace();

                switch (page)
                {
                    case Page.Avatar:
                        using (new EditorGUI.DisabledScope(!CanReach(Page.Eyes)))
                        {
                            bool next = GUILayout.Button(L.Text("nav.next"), GUILayout.Height(26), GUILayout.Width(110));
                            Mark("next");
                            if (next) GoTo(Page.Eyes);
                        }
                        break;
                    case Page.Eyes:
                        using (new EditorGUI.DisabledScope(!CanReach(Page.Look)))
                        {
                            bool looksRight = GUILayout.Button(L.Text("nav.looksRight"), GUILayout.Height(26), GUILayout.Width(150));
                            Mark("looks-right");
                            if (looksRight) GoTo(Page.Look);
                        }
                        break;
                    case Page.Look:
                        GUI.backgroundColor = new Color(0.55f, 0.85f, 0.55f);
                        using (new EditorGUI.DisabledScope(material == null))
                        {
                            bool installed = HasInstall();
                            bool apply = GUILayout.Button(installed ? L.Text("nav.applyChanges") : L.Text("nav.install"), GUILayout.Height(28), GUILayout.Width(150));
                            Mark(installed ? "apply" : "install");
                            if (apply) Install();
                        }
                        GUI.backgroundColor = Color.white;
                        break;
                    case Page.Done:
                        if (GUILayout.Button(L.Text("nav.anotherAvatar"), GUILayout.Height(26), GUILayout.Width(130)))
                        {
                            ChangeAvatar(null);
                            GoTo(Page.Avatar);
                        }
                        break;
                }
            }

            showDetails = EditorGUILayout.Foldout(showDetails, L.Text("details"), true);
            if (showDetails)
            {
                string text = string.IsNullOrEmpty(log) ? detectLog : log;
                EditorGUILayout.TextArea(string.IsNullOrEmpty(text) ? L.Text("details.empty") : text, GUILayout.MinHeight(60), GUILayout.MaxHeight(140));
            }
        }


        void DrawAvatarPage()
        {
            GUILayout.Label(L.Text("avatar.title"), _big);
            GUILayout.Label(L.Text("avatar.intro"), _hint);
            EditorGUILayout.Space(6);

            using (new EditorGUILayout.VerticalScope(_box))
            {
                EditorGUI.BeginChangeCheck();
                var picked = (GameObject)EditorGUILayout.ObjectField(GC("avatar.field"), avatar, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck()) ChangeAvatar(picked);

                if (avatar == null)
                {
                    var fromSel = AvatarFromSelection();
                    if (fromSel != null && GUILayout.Button(L.Text("avatar.useSelected", fromSel.name), GUILayout.Height(24)))
                        ChangeAvatar(fromSel);
                }
                else
                {
                    EditorGUILayout.Space(4);
                    DrawDetectionStatus();
                    if (HasInstall())
                        GUILayout.Label(L.Text("avatar.hasEyes"), _hint);
                }
            }
        }

        internal void ChangeAvatar(GameObject next)
        {
            EndTemporaryViews();   // they belong to the avatar before
            if (next != avatar)
            {
                eyeRenderer = null;
                roundness = 0f; socket = false; socketRing = 0;   // chosen for one avatar's eyes
                EditorPrefs.DeleteKey(PK + "loadedInstall");   // coming back to an avatar loads its own settings again
            }
            avatar = next;
            OnAvatarSet();
        }

        void OnAvatarSet()
        {
            EndPreview();
            detected = null; seeds.Clear(); savedPicks.Clear(); previews.Clear(); pickMode = null; log = "";
            notices.Clear(); DocMeHelp.TakeNoted();
            banner = null;
            hides.avatar = avatar; hides.Forget();
            SaveSettings();
            if (avatar == null) return;
            detected = EyeAvatarDetector.Detect(avatar, out detectLog);
            if (!HasInstall()) MatchIris(EditorPrefs.GetBool(PK + "matchChoice", true));
            else { LoadFromInstall(); if (hides.Count > 0) hides.Reload(); page = Page.Done; }
            SceneView.RepaintAll();
        }

        /// <summary>Takes the settings and eye picks the avatar was installed with, so Apply changes rebuilds this avatar's
        /// own eyes and not the settings last used on another avatar. Settings load once per install: OnEnable runs this
        /// again after every script reload, and slider changes not applied yet must survive that.</summary>
        void LoadFromInstall()
        {
            savedPicks.Clear();
            var marker = Installed();
            var r = marker != null && marker.appliedAt != 0 ? marker.recipe : null;
            if (r == null) return;
            if (r.picks != null) savedPicks.AddRange(r.picks);
            var pinned = r.eyeRenderers != null && r.eyeRenderers.Count == 1 ? r.eyeRenderers[0] : null;
            if (eyeRenderer == null) eyeRenderer = pinned;   // the one choice the settings do not store

            string key = UnityEditor.GlobalObjectId.GetGlobalObjectIdSlow(marker) + ":" + marker.appliedAt;
            if (EditorPrefs.GetString(PK + "loadedInstall", "") == key) return;
            EditorPrefs.SetString(PK + "loadedInstall", key);

            if (r.material != null) material = r.material; else if (r.variant != null) material = r.variant;
            eyeMesh = r.eyeMesh; inSocket = EyeInstallerCore.FromRecipe(r).inSocket;
            hideOriginal = r.hideOriginal; deformWithFace = r.deformWithFace; flattenEye = r.flattenEye;
            dropBackFaces = r.dropBackFaces; sinkIntoHead = r.sinkIntoHead; deleteOriginal = r.deleteOriginal;
            widthFactor = r.widthFactor; heightFactor = r.heightFactor;
            if (!Mathf.Approximately(widthFactor, heightFactor)) lockAspect = false;
            depthOffset = r.depthOffset; verticalOffset = r.verticalOffset; horizontalOffset = r.horizontalOffset;
            rollOffset = r.rollOffset; rollRightOffset = r.rollRightOffset; angleOut = r.angleOut; angleUp = r.angleUp;
            rollMode = r.rollMode;
            EyeInstallerCore.SplitSameRoll(ref rollMode, rollOffset, ref rollRightOffset);
            evenEyeShapes = r.evenEyeShapes; reactToBlink = r.reactToBlink; matchIris = r.matchIris; roundness = r.roundness; socket = r.socket; socketRing = r.socketRing;
            pupil = EyeMaterial.PupilOf(r.variant, r.material);
            eyeRenderer = pinned;
            SaveSettings();
        }

        internal bool Clicked(string label) => seeds.TryGetValue(label, out var list) && list.Count > 0;

        void DrawDetectionStatus()
        {
            var l = detected?.Find(d => d.label == "L"); var r = detected?.Find(d => d.label == "R");
            bool okL = Clicked("L") || (l != null && (l.HasIsland || l.HasSeed)), okR = Clicked("R") || (r != null && (r.HasIsland || r.HasSeed));
            if (l == null && r == null && !okL && !okR)
            {
                DocMeHelp.Line(L.Text("eyes.noBones"), _warn, "eyes.noBones");
                return;
            }
            var on = Clicked("L") ? seeds["L"][0].renderer : l?.renderer;
            if (on == null) on = Clicked("R") ? seeds["R"][0].renderer : r?.renderer;
            string mesh = on != null ? on.name : "?";
            if (okL && okR) GUILayout.Label(L.Text("eyes.foundBoth", mesh), _ok);
            else if (okL || okR) DocMeHelp.Line(L.Text(okL ? "eyes.foundOnlyLeft" : "eyes.foundOnlyRight"), _warn, okL ? "eyes.foundOnlyLeft" : "eyes.foundOnlyRight");
            else DocMeHelp.Line(L.Text("eyes.noSurface"), _warn, "eyes.noSurface");
        }


        void DrawEyesPage()
        {
            GUILayout.Label(L.Text("eyes.title"), _big);
            GUILayout.Label(L.Text("eyes.about"), _hint);
            EditorGUILayout.Space(6);

            using (new EditorGUILayout.VerticalScope(_box))
            {
                DrawDetectionStatus();
                EditorGUILayout.Space(6);
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawPickButton("L");
                    DrawPickButton("R");
                }
                if (pickMode == "L" || pickMode == "R")
                    GUILayout.Label(L.Text("eyes.pickHelp"), _hint);
                bool anyPicks = false; foreach (var kv in seeds) anyPicks |= kv.Value.Count > 0;
                if (anyPicks)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(pickMode == null || !seeds.TryGetValue(pickMode, out var l) || l.Count == 0))
                            if (GUILayout.Button(GC("eyes.undoClick"))) RemoveLastPoint();
                        if (GUILayout.Button(GC("eyes.useAuto"))) { seeds.Clear(); savedPicks.Clear(); previews.Clear(); pickMode = null; SceneView.RepaintAll(); }
                    }
            }

            advancedEyes = EditorGUILayout.Foldout(advancedEyes, L.Text("advanced"), true);
            if (advancedEyes)
            {
                EditorGUI.indentLevel++;
                EditorGUI.BeginChangeCheck();
                eyeRenderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(
                    GC("eyes.mesh"),
                    eyeRenderer, typeof(SkinnedMeshRenderer), true);
                if (EditorGUI.EndChangeCheck()) SaveSettings();
                EditorGUI.indentLevel--;
            }
        }

        void DrawPickButton(string label)
        {
            bool active = pickMode == label;
            int count = seeds.TryGetValue(label, out var l) ? l.Count : 0;
            GUI.backgroundColor = active ? new Color(0.6f, 0.8f, 1f) : (count > 0 ? new Color(0.6f, 0.9f, 0.6f) : Color.white);
            bool left = label == "L";
            string text = active ? L.Text(left ? "eyes.pick.left.active" : "eyes.pick.right.active", count)
                        : count > 0 ? L.Text(left ? "eyes.pick.left.picked" : "eyes.pick.right.picked", count)
                        : L.Text(left ? "eyes.pick.left.fix" : "eyes.pick.right.fix");
            if (GUILayout.Button(text, GUILayout.Height(26)))
            {
                pickMode = active ? null : label;
                SceneView.RepaintAll();
            }
            GUI.backgroundColor = Color.white;
        }

        void RemoveLastPoint()
        {
            if (pickMode == HideKey) { UndoLastHide(); return; }
            if (pickMode != null && seeds.TryGetValue(pickMode, out var list) && list.Count > 0)
            {
                list.RemoveAt(list.Count - 1);
                SceneView.RepaintAll();
            }
        }


        void DrawLookPage()
        {
            GUILayout.Label(L.Text("look.title"), _big);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                previewOn = EditorGUILayout.ToggleLeft(GC("look.preview"), previewOn, GUILayout.Width(200));
                if (EditorGUI.EndChangeCheck()) { SaveSettings(); if (previewOn) MarkPreviewDirty(); else EndPreview(); }
                GUILayout.FlexibleSpace();
                GUILayout.Label(!previewOn ? "" : previewDirty ? L.Text("look.preview.updating") : preview != null && !preview.IsEmpty ? L.Text("look.preview.shown") : "", _hint);
            }
            EditorGUILayout.Space(4);

            using (new EditorGUILayout.VerticalScope(_box))
            {
                EditorGUI.BeginChangeCheck();
                material = (Material)EditorGUILayout.ObjectField(GC("look.material"),
                    material, typeof(Material), false);
                MarkField("target");
                if (material == null) DocMeHelp.Line(L.Text("look.material.missing"), _warn, "look.material.missing");
                else if (OwnCopy() is Material own) EditorGUILayout.ObjectField(GC("look.material.own"), own, typeof(Material), false);   // to open it, it takes no other one
                DrawEyesInProject();

                EditorGUILayout.Space(6);
                GUILayout.Label(L.Text("look.build"), EditorStyles.boldLabel);
                DrawModeChoice(true,
                    L.Text("look.mode.reuse"),
                    L.Text("look.mode.reuse.about"));
                DrawModeChoice(false,
                    L.Text("look.mode.flat"),
                    L.Text("look.mode.flat.about"));

                EditorGUILayout.Space(6);
                DrawMatchChoice();
                DrawSize();
                DrawPupil();
                if (EditorGUI.EndChangeCheck()) { SaveSettings(); MarkPreviewDirty(); }
                DrawBlinkChoice();
            }

            advancedLook = EditorGUILayout.Foldout(advancedLook, L.Text("advanced"), true);
            if (advancedLook)
            {
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = Mathf.Max(labelWidth, AdvancedLabelWidth());
                EditorGUI.indentLevel++;
                EditorGUI.BeginChangeCheck();
                lockAspect = EditorGUILayout.ToggleLeft(GC("look.sameSize"), lockAspect);
                depthOffset      = EditorGUILayout.Slider(GC("look.depth"), depthOffset, -0.02f, 0.02f);
                verticalOffset   = EditorGUILayout.Slider(GC("look.upDown"), verticalOffset, -0.02f, 0.02f);
                horizontalOffset = EditorGUILayout.Slider(GC("look.apart"), horizontalOffset, -0.02f, 0.02f);
                angleOut = EditorGUILayout.Slider(GC("look.angleOut"), angleOut, -30f, 30f);
                angleUp = EditorGUILayout.Slider(GC("look.tilt"), angleUp, -30f, 30f);
                bool mirror = rollMode != EyeInstallerCore.RollIndependent;
                rollOffset = EditorGUILayout.Slider(GC(mirror ? "look.roll" : "look.roll.left", "look.roll.tip"), rollOffset, -180f, 180f);
                bool mirrorNow = EditorGUILayout.ToggleLeft(GC("look.mirrorRoll"), mirror);
                if (mirrorNow != mirror) rollMode = mirrorNow ? EyeInstallerCore.RollMirror : EyeInstallerCore.RollIndependent;
                if (!mirrorNow) rollRightOffset = EditorGUILayout.Slider(GC("look.roll.right", "look.roll.tip"), rollRightOffset, -180f, 180f);
                EditorGUILayout.Space(4);

                if (!deformWithFace)
                {
                    eyeMesh = (Mesh)EditorGUILayout.ObjectField(GC("look.customMesh"), eyeMesh, typeof(Mesh), false);
                    inSocket = EditorGUILayout.ToggleLeft(GC("look.behindLids"), inSocket);
                    hideOriginal = EditorGUILayout.ToggleLeft(GC("look.hideOriginal"), hideOriginal);
                    using (new EditorGUI.DisabledScope(!hideOriginal))
                    {
                        deleteOriginal = EditorGUILayout.ToggleLeft(GC("look.deleteOriginal"), deleteOriginal);
                        using (new EditorGUI.DisabledScope(deleteOriginal))
                            sinkIntoHead = EditorGUILayout.ToggleLeft(GC("look.foldIntoHead"), sinkIntoHead);
                    }
                }
                else
                {
                    flattenEye = EditorGUILayout.ToggleLeft(GC("look.flatten"), flattenEye);
                    using (new EditorGUI.DisabledScope(!flattenEye))
                        dropBackFaces = EditorGUILayout.ToggleLeft(GC("look.dropBack"), dropBackFaces);
                    evenEyeShapes = EditorGUILayout.Popup(GC("look.shapes"),
                        evenEyeShapes, new[] { L.Text("look.shapes.authored"), L.Text("look.shapes.mean"), L.Text("look.shapes.max"), L.Text("look.shapes.move") });
                    MarkField("move");
                    if (evenEyeShapes != 0 && previewOn)
                        GUILayout.Label(L.Text("look.shapes.previewNote"), _hint);
                }
                if (EditorGUI.EndChangeCheck()) { SaveSettings(); MarkPreviewDirty(); }
                EditorGUI.indentLevel--;
                EditorGUIUtility.labelWidth = labelWidth;
            }

            showPresets = EditorGUILayout.Foldout(showPresets, L.Text("presets"), true);
            if (showPresets) { EditorGUI.indentLevel++; DrawPresetBar(); EditorGUI.indentLevel--; }
        }

        /// <summary>Room for the longest label in front of a field in the Advanced block, indent included, in the current
        /// language ("Blendshapes and the eye" was cut off at the default column).</summary>
        static float AdvancedLabelWidth()
        {
            float widest = 0f;
            foreach (var key in new[] { "look.depth", "look.upDown", "look.apart", "look.angleOut", "look.tilt", "look.roll",
                                        "look.roll.left", "look.roll.right", "look.customMesh", "look.shapes" })
                widest = Mathf.Max(widest, EditorStyles.label.CalcSize(new GUIContent(L.Text(key))).x);
            return widest + 15f + 8f;
        }

        void DrawEyesInProject()
        {
            bool open = material == null || showEyes, changed = GUI.changed;
            bool now = EditorGUILayout.Foldout(open, GC("look.eyes"), true);
            GUI.changed = changed;   // opening the list is no change of the look
            if (material != null) showEyes = now;
            if (!open) return;
            if (Event.current.type == EventType.Layout) eyesInProject.Look();
            if (eyesInProject.Looking) GUILayout.Label(L.Text("look.eyes.looking"), _hint);
            else if (eyesInProject.Found.Count == 0) GUILayout.Label(L.Text("look.eyes.none"), _hint);
            foreach (var eye in eyesInProject.Found)
            {
                if (eye == null) continue;
                var row = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect(false, 36f));
                GUI.backgroundColor = eye == material ? new Color(0.72f, 0.9f, 0.72f) : Color.white;
                string path = AssetDatabase.GetAssetPath(eye);
                if (GUI.Button(row, new GUIContent("", path))) { material = eye; GUI.changed = true; }
                GUI.backgroundColor = Color.white;
                var picture = eye.HasProperty("_MainTex") ? eye.GetTexture("_MainTex") : null;
                if (picture != null) GUI.DrawTexture(new Rect(row.x + 4f, row.y + 2f, 32f, 32f), picture, ScaleMode.ScaleToFit, true);
                var text = new Rect(row.x + 42f, row.y + 2f, row.width - 46f, 16f);
                GUI.Label(text, eye.name);
                GUI.Label(new Rect(text.x, text.y + 15f, text.width, 16f), System.IO.Path.GetDirectoryName(path).Replace('\\', '/'), EditorStyles.miniLabel);
            }
        }

        void DrawMatchChoice()
        {
            bool match = EditorGUILayout.ToggleLeft(GC("look.matchIris"), matchIris);
            if (match != matchIris) { MatchIris(match); EditorPrefs.SetBool(PK + "matchChoice", match); }
            Mark("match");
            if (!matchIris) return;
            bool built = preview != null && !previewDirty && !preview.IsEmpty;
            if (HasEyeballs()) DrawSocketChoice(built);
            else if (built && preview.tooBig) DocMeHelp.Line(L.Text("look.tooBig"), _warn, "look.tooBig");
            else if (built && !preview.matched) GUILayout.Label(L.Text("look.matchIris.none"), _hint);
            else if (EyeMaterial.TakesShape(material)) DrawRoundness();
            else if (material != null) GUILayout.Label(L.Text("look.matchIris.round"), _hint);
        }

        bool HasEyeballs() => preview != null ? preview.eyeballs : socket || (Installed() != null && Installed().eyeballs);

        void DrawSocketChoice(bool built)
        {
            bool fits = preview != null ? preview.fitting : !socket && Installed().matched;
            if (fits) GUILayout.Label(L.Text(socket ? "look.socket.unneeded" : "look.matchIris.fits"), _hint);
            else if (!socket) DocMeHelp.Line(L.Text("look.matchIris.eyeballs"), _warn, "look.matchIris.eyeballs");
            bool on = EditorGUILayout.ToggleLeft(GC("look.socket"), socket);
            if (on != socket) { socket = on; ShowEdge(); }
            if (!socket)
            {
                if (fits && EyeMaterial.TakesShape(material)) DrawRoundness();
                return;
            }
            if (built && !preview.matched) { DocMeHelp.Line(L.Text("look.socket.none"), _warn, "look.socket.none"); return; }

            var found = preview != null && preview.sockets.Count > 0 ? preview.sockets[0] : null;
            if (found != null)
                using (new EditorGUILayout.HorizontalScope())
                {
                    int now = socketRing > 0 ? socketRing : found.ring, ring = EditorGUILayout.IntSlider(GC("look.socket.edge"), now, 1, found.rings);
                    if (ring != now) { socketRing = ring; ShowEdge(); }
                    using (new EditorGUI.DisabledScope(socketRing == 0))
                        if (GUILayout.Button(GC("look.socket.auto"), GUILayout.Width(48))) { socketRing = 0; ShowEdge(); }
                }
            if (EyeMaterial.TakesShape(material)) DrawRoundness();
        }

        void DrawRoundness() => roundness = EditorGUILayout.Slider(GC("look.roundness"), roundness, 0f, 1f);

        void ShowEdge() => edgeShownUntil = EditorApplication.timeSinceStartup + 6.0;

        // A matched eye reads 1 at the size of the avatar's own iris.
        void DrawSize()
        {
            float unit = matchIris ? EyeInstallerCore.OwnSize : 1f;
            float Slider(GUIContent label, float value) => EditorGUILayout.Slider(label, value / unit, 0.3f, matchIris ? 2f : 3f) * unit;
            if (lockAspect) widthFactor = heightFactor = Slider(GC("look.size"), widthFactor);
            else
            {
                widthFactor = Slider(GC("look.width"), widthFactor);
                heightFactor = Slider(GC("look.height"), heightFactor);
            }
        }

        void DrawPupil()
        {
            if (!EyeMaterial.TakesPupil(material)) return;
            pupil.x = EditorGUILayout.Slider(GC("look.pupilIn"), pupil.x, -0.3f, 0.3f);
            pupil.y = EditorGUILayout.Slider(GC("look.pupilUp"), pupil.y, -0.3f, 0.3f);
        }

        void DrawBlinkChoice()
        {
            if (!EyeBlink.Supports(material)) return;
            EditorGUILayout.Space(4);
            EditorGUI.BeginChangeCheck();
            reactToBlink = EditorGUILayout.ToggleLeft(GC("look.reactToBlink"), reactToBlink);
            if (EditorGUI.EndChangeCheck()) SaveSettings();
            if (reactToBlink && !EyeBlink.TryFind(avatar, out _, out _)) DocMeHelp.Line(L.Text("look.reactToBlink.none"), _warn, "look.reactToBlink.none");
        }

        void DrawModeChoice(bool deform, string title, string body)
        {
            bool on = deformWithFace == deform;
            GUI.backgroundColor = on ? new Color(0.72f, 0.9f, 0.72f) : Color.white;
            using (new EditorGUILayout.VerticalScope(_choice))
            {
                GUI.backgroundColor = Color.white;
                bool now = EditorGUILayout.ToggleLeft(title, on, EditorStyles.boldLabel);
                GUILayout.Label(body, _hint);
                if (now && !on) { deformWithFace = deform; SaveSettings(); MarkPreviewDirty(); }
            }
            GUI.backgroundColor = Color.white;
        }


        void DrawDonePage()
        {
            if (!HasInstall()) { GoTo(Page.Avatar); return; }

            GUILayout.Label(L.Text("done.installed"), _ok);
            MarkText("installed", _ok, L.Text("done.installed"));
            GUILayout.Label(L.Text("done.about"), _hint);

            bool missing = DocMeReapply.HasMissingMesh(avatar);
            if (missing || DocMeReapply.IsStale(avatar))
            {
                if (missing)
                    DocMeHelp.Box(L.Text("done.meshMissing"), MessageType.Error, "done.meshMissing");
                else
                    DocMeHelp.Box(L.Text("done.modelChanged"), MessageType.Warning, "done.modelChanged");
                if (GUILayout.Button(missing ? L.Text("done.rebuild") : L.Text("done.reapply"), GUILayout.Height(24)))
                {
                    DocMeHelp.TakeNoted();
                    log = EyeReapplyHandler.Rebuild(avatar, out bool rebuilt);
                    if (rebuilt) TakeNotices();
                    else { DocMeHelp.TakeNoted(); notices.Clear(); }
                    Banner(rebuilt ? null : log, MessageType.Error, "reapply.failed");
                    seeds.Clear(); previews.Clear();
                    LoadFromInstall();
                    hides.Reload();
                }
            }

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.VerticalScope(_box))
            {
                GUILayout.Label(L.Text("done.hide.title"), EditorStyles.boldLabel);
                GUILayout.Label(L.Text("done.hide.about"), _hint);
                bool hiding = pickMode == HideKey;
                int hidden = HiddenCount(), selected = SelectedCount();
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUI.backgroundColor = hiding ? new Color(0.6f, 0.8f, 1f) : Color.white;
                    if (GUILayout.Button(HGC(hiding ? "hide.selecting" : "hide.select", "hide.select.tip"), GUILayout.Height(26)))
                    { pickMode = hiding ? null : HideKey; SceneView.RepaintAll(); }
                    GUI.backgroundColor = selected > 0 ? new Color(0.6f, 0.9f, 0.65f) : Color.white;
                    using (new EditorGUI.DisabledScope(selected == 0))
                    {
                        bool hide = GUILayout.Button(new GUIContent(selected == 0 ? HideL.Text("hide.button.none") : HideL.Count(selected, "hide.button", selected), HideL.Tip("hide.button.tip")), GUILayout.Height(26), GUILayout.Width(160));
                        Mark("hide");
                        if (hide) HideSelected();
                    }
                    GUI.backgroundColor = Color.white;
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(hidden == 0 && selected == 0))
                        if (GUILayout.Button(HGC("hide.undo"), GUILayout.Width(100), GUILayout.Height(22)))
                            UndoLastHide();
                    // An install from an older version has hidden parts but no saved picks.
                    using (new EditorGUI.DisabledScope(avatar.GetComponent<DocMeIslandHide>() == null))
                        if (GUILayout.Button(HGC("hide.showAll"), GUILayout.Width(90), GUILayout.Height(22)))
                            ClearHides();
                    GUILayout.FlexibleSpace();
                }
                if (selected > 0) GUILayout.Label(HideL.Count(selected, "hide.selected", selected), _sel);
                if (hidden > 0) GUILayout.Label(HideL.Count(hidden, "hide.hidden", hidden), _ok);
            }

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(_box))
            {
                GUILayout.Label(L.Text("done.fineTune"), EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                DrawSize();
                depthOffset      = EditorGUILayout.Slider(GC("look.depth"), depthOffset, -0.02f, 0.02f);
                verticalOffset   = EditorGUILayout.Slider(GC("look.upDown"), verticalOffset, -0.02f, 0.02f);
                horizontalOffset = EditorGUILayout.Slider(GC("look.apart"), horizontalOffset, -0.02f, 0.02f);
                bool changed = EditorGUI.EndChangeCheck();
                if (changed) SaveSettings();
                bool reuses = ReusesEye();   // the Look page may already show the other way to build
                if (changed && !reuses) UpdateFit();
                if (reuses)
                {
                    GUILayout.Label(L.Text("done.reusedNote"), _hint);
                    if (GUILayout.Button(GC("done.apply"), GUILayout.Height(24))) ApplyToReused();
                }

                EditorGUI.BeginChangeCheck();
                bool show = EditorGUILayout.ToggleLeft(GC("done.showOriginal"), showOriginal);
                if (EditorGUI.EndChangeCheck()) ShowOriginals(show);
            }

            advancedDone = EditorGUILayout.Foldout(advancedDone, L.Text("advanced"), true);
            if (advancedDone)
            {
                EditorGUI.indentLevel++;
                EditorGUI.BeginChangeCheck();
                hides.deleteGeometry = EditorGUILayout.ToggleLeft(HGC("hide.delete"), hides.deleteGeometry);
                using (new EditorGUI.DisabledScope(hides.deleteGeometry))
                    hides.sinkIntoHead = EditorGUILayout.ToggleLeft(HGC("hide.fold"), hides.sinkIntoHead);
                if (EditorGUI.EndChangeCheck()) { SaveSettings(); if (hides.Count > 0) Busy(HideL.Text("hide.busy.updating"), hides.Reapply); }

                DocMeReapply.AutoEnabled = EditorGUILayout.ToggleLeft(HGC("hide.autoRebuild"), DocMeReapply.AutoEnabled);

                EditorGUILayout.Space(6);
                GUI.backgroundColor = new Color(0.92f, 0.55f, 0.55f);
                if (GUILayout.Button(GC("done.remove"), GUILayout.Height(24)))
                {
                    EndTemporaryViews();
                    SafeEdit.Run("Remove DocMe Eyes", () => { HideIslandsCore.Revert(avatar); EyeInstallerCore.Revert(avatar); return true; }, out var error);
                    if (error != null) Debug.LogException(error);
                    hides.Forget(); previews.Clear(); pickMode = null; savedPicks.Clear();
                    log = L.Text("done.removed");
                    GoTo(Page.Look);
                }
                GUI.backgroundColor = Color.white;
                EditorGUI.indentLevel--;
            }
        }

        internal void ShowOriginals(bool on)
        {
            showOriginal = on;
            if (on) originals.Show(avatar); else originals.End();
            SceneView.RepaintAll();
        }

        int HiddenCount() => hides.Count;
        int SelectedCount() => hides.PendingCount;

        /// <summary>Runs a rebuild behind a progress bar: every rebuild writes the whole mesh asset.</summary>
        void Busy(string text, System.Action work)
        {
            EndTemporaryViews();   // the hide tool builds on the mesh it finds
            EditorUtility.DisplayProgressBar(L.Text("window.title"), text, 0.4f);
            try { work(); }
            finally { EditorUtility.ClearProgressBar(); previews.Clear(); Repaint(); SceneView.RepaintAll(); }
        }

        void UndoLastHide()
        {
            if (hides.PendingCount > 0) hides.UndoLast();
            else Busy(HideL.Text("hide.busy.updating"), hides.UndoLast);
        }

        void ClearHides() => Busy(HideL.Text("hide.busy.showAll"), hides.Clear);

        void HideSelected()
        {
            int n = hides.PendingCount;
            if (n == 0) return;
            int done = 0;
            Busy(HideL.Count(n, "hide.busy.hiding", n), () => done = hides.HideSelected());
            log = done == n ? "" : HideL.Text("hide.notHidden", n - done);
            Notify(null, log);
        }

        void AddHide(IslandPick seed)
        {
            switch (hides.Select(seed))
            {
                case HidePickSession.SelectResult.Selected:
                case HidePickSession.SelectResult.Deselected: log = ""; notices.Clear(); break;
                case HidePickSession.SelectResult.Protected: log = L.Text("done.hide.isEye"); Notify("hide.protected", log); break;
                case HidePickSession.SelectResult.TooBig: log = HideL.Text("hide.tooBig"); Notify("hide.tooBig", log); break;
                default: log = HideL.Text("hide.unreadable"); Notify("hide.unreadable", log); break;
            }
        }


        internal void Install()
        {
            if (avatar == null) return;
            EndTemporaryViews();
            DocMeHelp.TakeNoted();
            if (pickMode != null) { pickMode = null; SceneView.RepaintAll(); }

            var result = EyeInstallerCore.Apply(avatar, () =>
            {
                detected = EyeAvatarDetector.Detect(avatar, out detectLog);
                EyeInstallerCore.AddPicks(avatar, detected, seeds, savedPicks);
                return detected;
            }, BuildOptions(), out string hideReport);
            SaveSettings();
            previews.Clear();
            hides.Reload();
            SceneView.RepaintAll();

            string message = EyeInstallerCore.Message(result, out string key);
            if (!EyeInstallerCore.Succeeded(result))
            {
                DocMeHelp.TakeNoted();
                notices.Clear();
                log = message;
                Banner(log, MessageType.Error);
                return;
            }
            LoadFromInstall();
            log = DescribeInstall();
            if (!string.IsNullOrEmpty(hideReport)) log += "\n" + hideReport;
            GoTo(Page.Done);
            TakeNotices();
            if (message != null) Banner(message, MessageType.Warning, key);
        }


        void MarkPreviewDirty()
        {
            if (!previewOn || page != Page.Look) return;
            previewDirty = true;
            previewStamp = EditorApplication.timeSinceStartup;
            Repaint();
        }

        // Rebuilds a little after the last change, so a slider drag does not rebuild on every frame.
        void OnUpdate()
        {
            if (eyesInProject.Update()) Repaint();
            if (!previewDirty || page != Page.Look) return;
            if (EditorApplication.timeSinceStartup - previewStamp < 0.2) return;
            previewDirty = false;
            RefreshPreview();
            Repaint();
        }

        void RefreshPreview()
        {
            EndPreview();
            if (!previewOn || avatar == null || material == null) return;

            EditorUtility.DisplayProgressBar("DocMe Eyes", L.Text("look.preview.building"), 0.4f);
            try
            {
                // An existing install is parked (originals shown, placed eyes off) so the preview builds from the real mesh.
                var marker = Installed();
                if (marker != null)
                {
                    originals.Show(avatar);
                    foreach (var c in marker.createdEyes)
                        if (c.go != null && c.go.activeSelf) { c.go.SetActive(false); parkedEyes.Add(c.go); }
                    previewSwapped = true;
                }

                var eyes = EyeAvatarDetector.Detect(avatar, out _);
                EyeInstallerCore.AddPicks(avatar, eyes, seeds, savedPicks);
                preview = EyeInstallerCore.Preview(avatar, eyes, BuildOptions());
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                SceneView.RepaintAll();
            }
        }

        void EndPreview()
        {
            previewDirty = false;
            if (preview != null) { preview.Restore(); preview = null; }
            if (previewSwapped)
            {
                foreach (var go in parkedEyes) if (go != null) go.SetActive(true);
                parkedEyes.Clear();
                if (!showOriginal) originals.End();
                previewSwapped = false;
            }
            SceneView.RepaintAll();
        }

        internal EyeInstallerCore.Options BuildOptions() => new EyeInstallerCore.Options
        {
            material = OwnCopy() != null && Installed().recipe.material != null ? Installed().recipe.material : material,
            copyMaterial = true,
            eyeMesh = eyeMesh,
            hideOriginal = hideOriginal,
            deleteOriginal = deleteOriginal,
            sinkIntoHead = sinkIntoHead,
            inSocket = inSocket,
            deformWithFace = deformWithFace,
            flattenEye = flattenEye,
            dropBackFaces = dropBackFaces,
            evenEyeShapes = evenEyeShapes,
            reactToBlink = reactToBlink && EyeBlink.Supports(material),
            matchIris = matchIris,
            roundness = roundness,
            socket = socket,
            socketRing = socketRing,
            variant = OwnCopy(),
            variantMatched = OwnCopy() != null && EyeInstallerCore.WasShaped(Installed().recipe),
            variantStencil = OwnCopy() != null && EyeInstallerCore.WasMarked(Installed().recipe),
            socketWhite = Installed() != null ? Installed().recipe.socketWhite : null,
            widthFactor = widthFactor,
            heightFactor = heightFactor,
            depthOffset = depthOffset,
            verticalOffset = verticalOffset,
            horizontalOffset = horizontalOffset,
            rollOffset = rollOffset,
            rollRightOffset = rollRightOffset,
            rollMode = rollMode,
            angleOut = angleOut,
            angleUp = angleUp,
            pupil = pupil,
            eyeRenderers = eyeRenderer != null && avatar != null && eyeRenderer.transform.IsChildOf(avatar.transform)
                ? new List<SkinnedMeshRenderer> { eyeRenderer } : null,
        };

        /// <summary>The avatar's own copy of the chosen material. The creator may also have chosen the copy itself.</summary>
        Material OwnCopy()
        {
            var recipe = HasInstall() ? Installed().recipe : null;
            return recipe != null && recipe.variant != null && (material == recipe.material || material == recipe.variant) ? recipe.variant : null;
        }

        DocMeEyeInstall Installed() => avatar != null ? avatar.GetComponent<DocMeEyeInstall>() : null;
        bool HasInstall() => Installed() != null;
        bool ReusesEye() => HasInstall() && Installed().hiddenRenderers.Exists(h => h.reshaded);

        string DescribeInstall()
        {
            var sb = new System.Text.StringBuilder();
            if (detected != null)
                foreach (var d in detected)
                {
                    string src = d.HasSeed ? L.Count(d.seeds.Count, "report.clicks", d.seeds.Count) : L.Text("report.auto");
                    sb.AppendLine($"[{d.label}] {src}");
                    if (d.HasSeed)
                        foreach (var s in d.seeds)
                            if (s.renderer == null || !s.renderer.transform.IsChildOf(avatar.transform))
                            {
                                string other = s.renderer ? s.renderer.transform.root.name : L.Text("report.deletedObject");
                                sb.AppendLine("  " + L.Text("report.clickElsewhere", other));
                                DocMeHelp.Note("report.clickElsewhere", d.label == "L"
                                    ? L.Text("notice.clickElsewhere.left", other) : L.Text("notice.clickElsewhere.right", other));
                            }
                }

            var marker = Installed();
            if (marker == null) return sb.Append(DocMeHelp.Note("report.nothing", L.Text("report.nothing"))).ToString();

            foreach (var h in marker.hiddenRenderers)
            {
                if (h.renderer == null) continue;
                string where = h.renderer.transform.IsChildOf(avatar.transform)
                    ? AnimationUtility.CalculateTransformPath(h.renderer.transform, avatar.transform)
                    : "⚠ " + h.renderer.transform.root.name + "/" + h.renderer.name;
                // Submeshes between the avatar's own ones and the eye are copies for extra materials.
                int own = h.originalMesh ? h.originalMesh.subMeshCount : 0;
                int eyeTris = h.reshaded && h.modifiedMesh ? Triangles(h.modifiedMesh, h.modifiedMesh.subMeshCount - 1, 1) : 0;
                int before = h.originalMesh ? Triangles(h.originalMesh, 0, own) : 0;
                int after = h.modifiedMesh ? Triangles(h.modifiedMesh, 0, own) + eyeTris : 0;
                if (h.socket) sb.AppendLine(L.Text(h.cover ? "report.covered" : "report.socket", where));
                if (h.joined || !h.socket) sb.AppendLine(h.joined ? L.Text("report.joined", where)
                    : h.reshaded ? L.Text("report.reshaded", where, eyeTris, before - after)
                    : L.Text("report.hidden", where, before - after));
                if (!h.renderer.gameObject.activeInHierarchy)
                {
                    sb.AppendLine("  " + L.Text("report.meshHidden"));
                    DocMeHelp.Note("report.meshHidden", L.Text("notice.meshHidden", h.renderer.name));
                }
            }
            if (marker.recipe.matchIris) sb.AppendLine(L.Text(marker.matched ? "report.matched" : !marker.eyeballs ? "look.matchIris.none" : marker.recipe.socket ? "look.socket.none" : "look.matchIris.eyeballs"));
            if (marker.createdEyes.Count > 0)
                sb.AppendLine(L.Count(marker.createdEyes.Count, "report.placed", marker.createdEyes.Count));
            return sb.ToString().TrimEnd();
        }

        static int Triangles(Mesh mesh, int first, int count)
        {
            long corners = 0;
            for (int s = first; s < first + count && s < mesh.subMeshCount; s++) corners += mesh.GetIndexCount(s);
            return (int)(corners / 3);
        }

        /// <summary>The installed look with the size and place from the Done page. Look page changes that were not applied
        /// yet stay out.</summary>
        internal void UpdateFit()
        {
            var marker = Installed();
            if (marker == null) return;
            var opt = marker.appliedAt != 0 ? EyeInstallerCore.FromRecipe(marker.recipe) : BuildOptions();
            opt.widthFactor = widthFactor; opt.heightFactor = heightFactor;
            opt.depthOffset = depthOffset; opt.verticalOffset = verticalOffset; opt.horizontalOffset = horizontalOffset;
            EyeInstallerCore.Refit(avatar, opt);
        }

        /// <summary>An eye that is part of the face mesh is built again for a new size, the same way as before.</summary>
        internal void ApplyToReused()
        {
            var marker = Installed();
            deformWithFace = marker.appliedAt == 0 || marker.recipe.deformWithFace;
            if (marker.appliedAt != 0) { reactToBlink = marker.recipe.reactToBlink; matchIris = marker.recipe.matchIris; roundness = marker.recipe.roundness; socket = marker.recipe.socket; socketRing = marker.recipe.socketRing; }
            Install();
        }


        void DrawPresetBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                preset = (DocMeEyePreset)EditorGUILayout.ObjectField(GC("preset.field"),
                    preset, typeof(DocMeEyePreset), false);
                if (EditorGUI.EndChangeCheck() && preset != null) LoadPreset(preset);
                using (new EditorGUI.DisabledScope(preset == null))
                    if (GUILayout.Button(GC("preset.save"), GUILayout.Width(56))) StoreInto(preset);
                if (GUILayout.Button(GC("preset.new"), GUILayout.Width(56))) SaveAsNewPreset();
            }
        }

        internal void LoadPreset(DocMeEyePreset p)
        {
            material = p.material; eyeMesh = p.eyeMesh;
            hideOriginal = p.hideOriginal; inSocket = p.inSocket;
            deformWithFace = p.deformWithFace; flattenEye = p.flattenEye; reactToBlink = p.reactToBlink;
            matchIris = p.matchIris; roundness = p.roundness; socket = p.socket; socketRing = p.socketRing;
            deleteOriginal = p.deleteOriginal; sinkIntoHead = p.sinkIntoHead;
            dropBackFaces = p.dropBackFaces; evenEyeShapes = p.evenEyeShapes;
            lockAspect = p.lockAspect;
            widthFactor = p.widthFactor; heightFactor = p.heightFactor;
            depthOffset = p.depthOffset; verticalOffset = p.verticalOffset;
            horizontalOffset = p.horizontalOffset; rollOffset = p.rollOffset;
            rollRightOffset = p.rollRightOffset; angleOut = p.angleOut; angleUp = p.angleUp; pupil = p.pupil;
            rollMode = p.rollMode;
            EyeInstallerCore.SplitSameRoll(ref rollMode, rollOffset, ref rollRightOffset);
            SaveSettings();
            MarkPreviewDirty();
            log = L.Text("preset.loaded", p.name);
        }

        void StoreInto(DocMeEyePreset p)
        {
            p.material = material; p.eyeMesh = eyeMesh;
            p.hideOriginal = hideOriginal; p.inSocket = inSocket;
            p.deformWithFace = deformWithFace; p.flattenEye = flattenEye; p.reactToBlink = reactToBlink;
            p.matchIris = matchIris; p.roundness = roundness; p.socket = socket; p.socketRing = socketRing;
            p.deleteOriginal = deleteOriginal; p.sinkIntoHead = sinkIntoHead;
            p.dropBackFaces = dropBackFaces; p.evenEyeShapes = evenEyeShapes;
            p.lockAspect = lockAspect;
            p.widthFactor = widthFactor; p.heightFactor = heightFactor;
            p.depthOffset = depthOffset; p.verticalOffset = verticalOffset;
            p.horizontalOffset = horizontalOffset; p.rollOffset = rollOffset;
            p.rollRightOffset = rollRightOffset; p.rollMode = rollMode; p.angleOut = angleOut; p.angleUp = angleUp; p.pupil = pupil;
            EditorUtility.SetDirty(p);
            AssetDatabase.SaveAssetIfDirty(p);
            log = L.Text("preset.saved", p.name);
        }

        void SaveAsNewPreset()
        {
            string suggested = avatar != null ? avatar.name : "DocMe Eye Preset";
            string path = EditorUtility.SaveFilePanelInProject(L.Text("preset.dialog.title"), suggested, "asset",
                L.Text("preset.dialog.message"));
            if (string.IsNullOrEmpty(path)) return;
            var p = ScriptableObject.CreateInstance<DocMeEyePreset>();
            AssetDatabase.CreateAsset(p, path);
            StoreInto(p);
            preset = p;
            EditorGUIUtility.PingObject(p);
        }


        void OnSceneGUI(SceneView sv)
        {
            if (avatar == null) return;

            // On the Eyes page: tint what will be used as the eye. Picks replace auto detection per eye.
            if (page == Page.Eyes && Event.current.type == EventType.Repaint)
            {
                for (int i = 0; i < 2; i++)
                {
                    string key = i == 0 ? "L" : "R";
                    Color c = i == 0 ? new Color(0.3f, 0.85f, 1f) : new Color(1f, 0.65f, 0.25f);
                    if (seeds.TryGetValue(key, out var list) && list.Count > 0)
                        foreach (var seed in list) previews.Draw(previews.Get(seed.renderer, seed.vertex), c, pickMode == key);
                    else if (detected != null)
                    {
                        var d = detected.Find(x => x.label == key);
                        if (d != null && d.HasIsland) previews.Draw(previews.GetFromVerts(d.renderer, d.island, i), c, pickMode == key);
                    }
                }
            }

            if (page == Page.Eyes)
                foreach (var kv in seeds)
                {
                    Handles.color = kv.Key == "L" ? new Color(0.3f, 0.85f, 1f) : new Color(1f, 0.65f, 0.25f);
                    foreach (var seed in kv.Value)
                        Handles.SphereHandleCap(0, seed.point, Quaternion.identity, HandleUtility.GetHandleSize(seed.point) * 0.05f, EventType.Repaint);
                }

            if (page == Page.Look && preview != null && preview.sockets.Exists(s => !s.cover) && EditorApplication.timeSinceStartup < edgeShownUntil)
            {
                Handles.color = new Color(1f, 0.85f, 0.2f);
                foreach (var s in preview.sockets) Handles.DrawAAPolyLine(4f, s.edge.Append(s.edge[0]).ToArray());
                sv.Repaint();   // the line goes away by itself
            }

            if (page == Page.Done && Event.current.type == EventType.Repaint)
            {
                var sel = new Color(1f, 0.35f, 0.35f);
                foreach (var p in hides.Pending) previews.Draw(previews.Get(p.renderer, p.vertex), sel, pickMode == HideKey);
                if (pickMode == HideKey)
                {
                    Handles.color = new Color(0.55f, 0.55f, 0.55f);
                    foreach (var p in hides.Picks)
                        Handles.SphereHandleCap(0, p.point, Quaternion.identity, HandleUtility.GetHandleSize(p.point) * 0.04f, EventType.Repaint);
                }
            }

            if (pickMode == null) return;
            sv.Repaint();

            Handles.BeginGUI();
            string overlay;
            if (pickMode == HideKey)
                overlay = HideL.Text("hide.overlay", SelectedCount(), HiddenCount());
            else
            {
                int picked = seeds.TryGetValue(pickMode, out var cur) ? cur.Count : 0;
                overlay = L.Text(pickMode == "L" ? "overlay.pick.left" : "overlay.pick.right", picked);
            }
            GUI.Label(new Rect(8, 8, 620, 22), overlay);
            Handles.EndGUI();

            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { pickMode = null; e.Use(); Repaint(); return; }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Z && (e.control || e.command)) { RemoveLastPoint(); e.Use(); Repaint(); return; }
            if (e.type == EventType.KeyDown && pickMode == HideKey && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) { HideSelected(); e.Use(); Repaint(); return; }

            if (e.type == EventType.MouseDown && e.button == 0)
            {
                DocMeHelp.TakeNoted();
                if (MeshPickUtil.Raycast(avatar, e.mousePosition, out var r, out int vert, out Vector3 pt, out string why))
                {
                    var seed = new IslandPick { renderer = r, vertex = vert, point = pt };
                    if (pickMode == HideKey) AddHide(seed);
                    else { AddClick(pickMode, seed); notices.Clear(); }
                }
                else { log = why; TakeNotices(); }
                e.Use(); Repaint(); SceneView.RepaintAll();
            }
        }

        internal void AddClick(string label, IslandPick click)
        {
            bool face = MeshIslands.SelectIslandFromSeed(click.renderer, click.vertex, Vector3.zero, Vector3.forward, out _, out _).Count == 0;
            Banner(face ? L.Text("eyes.pick.face") : null, MessageType.Warning, "eyes.pick.face");
            if (face) return;
            if (!seeds.TryGetValue(label, out var list)) seeds[label] = list = new List<IslandPick>();
            list.Add(click);
        }
    }

    /// <summary>No scene or prefab is written while a preview is on an avatar. Its meshes are never saved, so the file would
    /// hold an avatar without a face.</summary>
    class PreviewSaveGuard : AssetModificationProcessor
    {
        static string[] OnWillSaveAssets(string[] paths)
        {
            if (paths.Any(p => p.EndsWith(".prefab") || p.EndsWith(".unity"))) EyeInstallerWindow.EndTemporaryViewsForSaving();
            return paths;
        }
    }
}
