using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using DocMe.HideIslands;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>
    /// Install / revert (no UI, so it can later run from an NDMF pass). Two modes: hide the
    /// original eyes and place a quad (collapse mode), or re-shader the original geometry in place
    /// (deform-with-face). Meshes are always instanced before editing, so revert is exact.
    /// </summary>
    public static class EyeInstallerCore
    {
        public const string GenDir = SourceModel.GenDir;
        public const int RollSame = 0, RollMirror = 1, RollIndependent = 2;
        const string HideShape = "DocMe_HideEyes";
        /// <summary>The size setting at which a matched eye is exactly as big as the avatar's own.</summary>
        internal const float OwnSize = 1.3f;
        const float IrisGap = 0.0003f;     // in front of the avatar's iris, in metres on a person-sized avatar
        internal const string MeshSuffix = "_DocMeEyes";

        public class Options
        {
            public Material material;
            public Mesh eyeMesh;               // null => generated quad
            public bool hideOriginal = true;   // collapse the original iris so only ours shows
            public bool inSocket = true;       // place at iris depth (behind lids) vs at face front
            // Reuse the original eye geometry (re-shader it in place) instead of collapse + quad,
            // so the new eye keeps the avatar's blendshape deformation (blink squish, etc.).
            public bool deformWithFace = false;
            public bool flattenEye = true;     // (deform mode) project the eye verts onto a plane
            // (deform + flatten) drop the rear half of a domed eye, which would otherwise land on
            // top of the front half once flattened. Off for eyes that are already a flat sheet.
            public bool dropBackFaces = true;
            public float widthFactor = 1.3f;   // horizontal size relative to the detected iris
            public float heightFactor = 1.3f;  // vertical size relative to the detected iris
            public float footprintScale = 0.95f; // iris-footprint radius for the hide selection
            public float depthOffset = 0f;     // extra forward nudge (metres)
            public float verticalOffset = 0f;
            public float horizontalOffset = 0f; // apart (+) / toward face centre (−), metres
            public float rollOffset = 0f;      // roll of the left eye around its view axis (degrees)
            public float rollRightOffset = 0f; // roll of the right eye when rollMode is RollIndependent
            public int rollMode = RollMirror;  // RollSame: both the same way (older installs), RollMirror, RollIndependent
            public float angleOut = 0f;        // turn each eye toward its own outer side (degrees)
            public float angleUp = 0f;         // tilt both eyes up (+) or down (-) (degrees)
            // Which mesh the eyes live in. Null = auto (every active body mesh). Set this to pin
            // the hide to a specific renderer when auto picks the wrong / too many meshes.
            public List<SkinnedMeshRenderer> eyeRenderers;
            // Sink hidden geometry to the head bone instead of just collapsing it at the surface,
            // so nothing can peek through. Off = collapse in place (just below the surface).
            public bool sinkIntoHead = true;
            // Delete the original eye triangles instead of collapsing them. Immune to other
            // (additive) blendshapes shifting the collapsed geometry back into view.
            public bool deleteOriginal = false;
            // (deform mode) rewrite blendshapes so they move the new eye as one flat sheet:
            // 0 = leave as authored, 1 = fit scale over all verts (mean), 2 = widest extent (max).
            public int evenEyeShapes = 0;
            // The eye's shader hears when the avatar shuts its eyes. Only the mesh that blinks can tell it, so placed
            // eyes become part of the face mesh then.
            public bool reactToBlink = false;
            // The eye takes size, shape, place and angle of the avatar's own iris; the settings above come on top. Without
            // an iris to match, the eye is placed as before.
            public bool matchIris = false;
            public float roundness;            // 0 = the iris's own shape, 1 = a circle
            // For an iris painted on an eyeball: the ball goes, and a white socket behind the lids takes its place.
            public bool socket = false;
            public int socketRing = 0;         // the ring of skin that is the edge of the lids, 1 = the innermost; 0 = found
            // An eyeball a flat eye fits on, as one with a hollow for the iris, stays without a socket. Only the iris
            // painted on it is covered in white.
            public bool coverPaint = true;
            // Moves the pupil from where the material has it: x toward the nose, y up, in shares of half the eye's height.
            public Vector2 pupil;
            // The avatar gets a copy of the material next to the materials of its head. Off, it wears the material itself
            // unless something has to be set on it.
            public bool copyMaterial = false;
            // The avatar's own material from an earlier install, used again with what was changed on it.
            public Material variant;
            public bool variantMatched;        // and it has the shape of the iris
            public bool variantStencil;        // and the old eye's stencil settings
            public Material socketWhite;       // the same for the white of the sockets

            internal Options Copy() => (Options)MemberwiseClone();
        }

        public enum InstallResult { Installed, InstalledOriginalsVisible, InstalledOneEye, InstalledNoBlink, NoEyes, NoEyeSurface, NoMaterial, Error }

        public static bool Succeeded(InstallResult r)
            => r == InstallResult.Installed || r == InstallResult.InstalledOriginalsVisible
            || r == InstallResult.InstalledOneEye || r == InstallResult.InstalledNoBlink;

        /// <summary>What to tell the creator about a result, or null when there is nothing to say.</summary>
        public static string Message(InstallResult r) => Message(r, out _);

        internal static string Message(InstallResult r, out string key)
        {
            key = null;
            switch (r)
            {
                case InstallResult.InstalledOriginalsVisible: return L.Text(key = "apply.originalsVisible");
                case InstallResult.InstalledOneEye: return L.Text(key = "apply.oneEye");
                case InstallResult.InstalledNoBlink: return L.Text(key = "apply.noBlink");
                case InstallResult.NoEyes: return L.Text(key = "apply.failed.noEyes");
                case InstallResult.NoEyeSurface: return L.Text(key = "apply.failed.noSurface");
                case InstallResult.NoMaterial: return L.Text(key = "apply.failed.noMaterial");
                case InstallResult.Error: return L.Text(key = "apply.failed.error");
                default: return null;
            }
        }

        /// <summary>Installs eyes on an avatar that has none. When nothing usable comes out, the avatar is left as it was.</summary>
        public static InstallResult Install(GameObject avatar, List<EyeData> eyes, Options opt)
        {
            if (avatar == null || eyes == null || opt == null) return InstallResult.NoEyes;
            var result = InstallResult.Error;
            SafeEdit.Run("Install DocMe Eyes", () => Succeeded(result = InstallNow(avatar, eyes, opt)), out var error);
            if (error != null) { Debug.LogException(error); result = InstallResult.Error; }
            return result;
        }

        /// <summary>Installs or replaces the eyes and puts the avatar's hidden parts back on top. When the new install
        /// cannot be made, the avatar keeps its earlier eyes and hidden parts. <paramref name="detect"/> runs after the
        /// old install came off, so it sees the avatar's own meshes.</summary>
        public static InstallResult Apply(GameObject avatar, System.Func<List<EyeData>> detect, Options opt, out string hideReport)
        {
            hideReport = null;
            if (avatar == null || detect == null || opt == null) return InstallResult.NoEyes;
            if (opt.material == null) return InstallResult.NoMaterial;

            var hide = avatar.GetComponent<DocMeIslandHide>();
            var keepHides = hide != null ? new List<DocMePick>(hide.picks) : null;
            bool keepDelete = hide != null && hide.deleteGeometry, keepSink = hide == null || hide.sinkIntoHead;

            var result = InstallResult.Error;
            string report = null;
            SafeEdit.Run("Apply DocMe Eyes", () =>
            {
                HideIslandsCore.Revert(avatar);
                Revert(avatar);
                result = InstallNow(avatar, detect(), opt);
                if (!Succeeded(result)) return false;
                if (keepHides != null && keepHides.Count > 0) report = HideIslandsCore.Reapply(avatar, keepHides, keepDelete, keepSink);
                return true;
            }, out var error);
            if (error != null) { Debug.LogException(error); result = InstallResult.Error; }
            hideReport = report;
            return result;
        }

        static InstallResult InstallNow(GameObject avatar, List<EyeData> eyes, Options opt)
        {
            if (opt.material == null) return InstallResult.NoMaterial;
            if (eyes == null || !eyes.Exists(d => d.bone != null)) return InstallResult.NoEyes;
            var sink = new Sink();
            var result = InstallResult.Error;
            try { result = InstallInternal(avatar, eyes, opt, sink); }
            finally { if (!Succeeded(result) && sink.made != null) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(sink.made)); }
            if (!Succeeded(result)) return result;

            // Record how to run this install again (after the model is reimported).
            var marker = avatar.GetComponent<DocMeEyeInstall>();
            marker.recipe = ToRecipe(avatar, eyes, opt);
            marker.recipe.variant = sink.variant;
            marker.recipe.variantMatched = sink.shaped;
            marker.recipe.variantStencil = sink.stencil;
            marker.recipe.socketWhite = sink.white;
            marker.appliedAt = System.DateTime.UtcNow.Ticks;
            var paths = new List<string>();
            foreach (var h in marker.hiddenRenderers)
            {
                SourceModel.Root(avatar, h.originalMesh, out h.sourcePath, out h.sourceMeshName);
                paths.Add(h.sourcePath);
            }
            marker.sourceHash = SourceModel.Hash(paths);
            EditorUtility.SetDirty(marker);
            return result;
        }

        static DocMeEyeRecipe ToRecipe(GameObject avatar, List<EyeData> eyes, Options o)
        {
            var r = new DocMeEyeRecipe
            {
                version = DocMeEyeRecipe.Current, material = o.material, eyeMesh = o.eyeMesh,
                hideOriginal = o.hideOriginal, inSocket = o.inSocket, deformWithFace = o.deformWithFace,
                flattenEye = o.flattenEye, dropBackFaces = o.dropBackFaces, sinkIntoHead = o.sinkIntoHead,
                deleteOriginal = o.deleteOriginal, widthFactor = o.widthFactor, heightFactor = o.heightFactor,
                footprintScale = o.footprintScale, depthOffset = o.depthOffset, verticalOffset = o.verticalOffset,
                horizontalOffset = o.horizontalOffset, rollOffset = o.rollOffset, evenEyeShapes = o.evenEyeShapes,
                rollRightOffset = o.rollRightOffset, rollMode = o.rollMode, angleOut = o.angleOut, angleUp = o.angleUp,
                reactToBlink = o.reactToBlink, matchIris = o.matchIris, roundness = o.roundness,
                socket = o.socket, socketRing = o.socketRing, coverPaint = o.coverPaint, copyMaterial = o.copyMaterial,
            };
            if (o.eyeRenderers != null) r.eyeRenderers.AddRange(o.eyeRenderers);
            foreach (var d in eyes)
                foreach (var seed in d.seeds) r.picks.Add(SourceModel.ToPick(avatar, d.label, seed));
            return r;
        }

        /// <summary>Whether an earlier install gave the avatar's own material the shape of the iris.</summary>
        internal static bool WasShaped(DocMeEyeRecipe r) => r.variantMatched || Unnoted(r);

        /// <summary>And the old eye's stencil settings.</summary>
        internal static bool WasMarked(DocMeEyeRecipe r) => r.variantStencil || Unnoted(r);

        // Up to 1.13.0 the avatar got a variant, and what was set on it was not noted. 1.14.0 noted it on installs with a copy.
        static bool Unnoted(DocMeEyeRecipe r) => r.version < 2 && !r.copyMaterial && r.variant != null && r.variant.parent != null;

        public static Options FromRecipe(DocMeEyeRecipe r) => new Options
        {
            material = r.material != null ? r.material : r.variant, eyeMesh = r.eyeMesh, hideOriginal = r.hideOriginal, deformWithFace = r.deformWithFace,
            // Version 0 put the eye at the iris depth even with this off, so a rebuild leaves it there.
            inSocket = r.inSocket || (r.version == 0 && r.hideOriginal),
            flattenEye = r.flattenEye, dropBackFaces = r.dropBackFaces, sinkIntoHead = r.sinkIntoHead,
            deleteOriginal = r.deleteOriginal, widthFactor = r.widthFactor, heightFactor = r.heightFactor,
            footprintScale = r.footprintScale, depthOffset = r.depthOffset, verticalOffset = r.verticalOffset,
            horizontalOffset = r.horizontalOffset, rollOffset = r.rollOffset, evenEyeShapes = r.evenEyeShapes,
            rollRightOffset = r.rollRightOffset, rollMode = r.rollMode, angleOut = r.angleOut, angleUp = r.angleUp,
            reactToBlink = r.reactToBlink, matchIris = r.matchIris, roundness = r.roundness, socket = r.socket, socketRing = r.socketRing, copyMaterial = r.copyMaterial, variant = r.variant, variantMatched = WasShaped(r), variantStencil = WasMarked(r), pupil = EyeMaterial.PupilOf(r.variant, r.material),
            socketWhite = r.socketWhite, coverPaint = r.coverPaint,
            eyeRenderers = r.eyeRenderers != null && r.eyeRenderers.Count > 0 ? new List<SkinnedMeshRenderer>(r.eyeRenderers) : null,
        };

        /// <summary>Older installs rolled both eyes the same way. The window only knows mirrored and separate angles, so
        /// that becomes separate angles with one value.</summary>
        internal static void SplitSameRoll(ref int mode, float roll, ref float rightRoll)
        {
            if (mode != RollSame) return;
            if (Mathf.Abs(roll) < 1e-4f) { mode = RollMirror; return; }
            mode = RollIndependent;
            rightRoll = roll;
        }

        /// <summary>Gives every eye its clicks: the creator's own ones, or the saved ones of the install for an eye without
        /// any. A clicked eye that has no bone joins the list. Returns how many saved picks hit nothing any more.</summary>
        internal static int AddPicks(GameObject avatar, List<EyeData> eyes, Dictionary<string, List<IslandPick>> clicks, List<DocMePick> saved)
        {
            var cache = new SourceModel.BakeCache();
            int lost = 0;
            foreach (var label in new[] { "L", "R" })
            {
                var seeds = new List<IslandPick>();
                if (clicks != null && clicks.TryGetValue(label, out var own)) seeds.AddRange(own);
                if (seeds.Count == 0 && saved != null)
                    foreach (var p in saved)
                    {
                        if (p.label != label) continue;
                        if (SourceModel.TryResolve(avatar, p, cache, out var seed)) seeds.Add(seed); else lost++;
                    }
                if (seeds.Count == 0) continue;

                var d = eyes.Find(e => e.label == label);
                if (d == null)
                {
                    d = EyeAvatarDetector.FromClicks(avatar, label, seeds, eyes.Count > 0 ? eyes[0] : null);
                    if (d == null) { lost += seeds.Count; continue; }
                    eyes.Insert(label == "L" ? 0 : eyes.Count, d);
                    EyeAvatarDetector.UnifyEyeSize(eyes);
                    EyeAvatarDetector.SymmetrizeCenters(avatar, eyes);
                }
                d.seeds = seeds;
            }
            return lost;
        }

        static InstallResult InstallInternal(GameObject avatar, List<EyeData> eyes, Options opt, Sink sink)
        {
            SafeEdit.Record(avatar, "Install DocMe Eyes");

            var marker = avatar.GetComponent<DocMeEyeInstall>();
            if (marker == null) marker = Undo.AddComponent<DocMeEyeInstall>(avatar);
            marker.avatar = avatar;
            marker.widthFactor = opt.widthFactor;
            marker.heightFactor = opt.heightFactor;
            marker.forwardOffset = opt.depthOffset;
            marker.verticalOffset = opt.verticalOffset;

            sink.marker = marker;
            opt = Run(avatar, eyes, opt, sink);
            EditorUtility.SetDirty(avatar);

            // Only the files of this install. The creator's other unsaved changes are theirs to save.
            foreach (var h in marker.hiddenRenderers) SaveFile(h.modifiedMesh);
            foreach (var c in marker.createdEyes) if (c.go != null) SaveFile(c.go.GetComponent<MeshFilter>().sharedMesh);
            SaveFile(sink.variant);
            SaveFile(sink.white);

            bool one = sink.found.Count < 2;
            if (opt.deformWithFace)
            {
                if (!marker.hiddenRenderers.Exists(h => h.reshaded)) return InstallResult.NoEyeSurface;
            }
            else
            {
                int placed = eyes.FindAll(d => d.bone != null).Count;
                if (placed == 0) return InstallResult.NoEyes;
                if (opt.hideOriginal && sink.found.Count == 0) return InstallResult.InstalledOriginalsVisible;
                one = placed < 2 || (opt.hideOriginal && one);
            }
            if (one) return InstallResult.InstalledOneEye;
            return opt.reactToBlink && !sink.reacts ? InstallResult.InstalledNoBlink : InstallResult.Installed;
        }

        static void SaveFile(Object asset) { if (asset != null) AssetDatabase.SaveAssetIfDirty(asset); }

        /// <summary>Moves and sizes the placed eyes without building them again.</summary>
        public static void Refit(GameObject avatar, Options opt)
        {
            var marker = avatar != null ? avatar.GetComponent<DocMeEyeInstall>() : null;
            if (marker == null || opt == null) return;

            var eyes = DetectUnderInstall(avatar, marker);
            if (marker.eyeRadius > 0f) foreach (var d in eyes) if (d.iris == null) d.radiusWorld = marker.eyeRadius;

            const string undo = "Fine-tune DocMe Eyes";
            Undo.RecordObject(marker, undo);
            marker.widthFactor = marker.recipe.widthFactor = opt.widthFactor;
            marker.heightFactor = marker.recipe.heightFactor = opt.heightFactor;
            marker.forwardOffset = marker.recipe.depthOffset = opt.depthOffset;
            marker.verticalOffset = marker.recipe.verticalOffset = opt.verticalOffset;
            marker.recipe.horizontalOffset = opt.horizontalOffset;

            foreach (var c in marker.createdEyes)
            {
                var d = c.go != null ? eyes.Find(e => e.label == c.label) : null;
                if (d == null) continue;
                Undo.RecordObject(c.go.transform, undo);
                ApplyFit(c.go.transform, d, opt, c.depth);
                if (marker.appliedAt == 0) RefreshGazeBias(c.go, d, opt);   // no recipe, so the angle may be new
            }
            EditorUtility.SetDirty(avatar);
        }

        /// <summary>Finds the eyes on the avatar's own meshes, the way the install saw them. On the installed mesh the old
        /// eyes are folded into the head or gone, and the centre would be off.</summary>
        static List<EyeData> DetectUnderInstall(GameObject avatar, DocMeEyeInstall marker)
        {
            var worn = new List<(SkinnedMeshRenderer renderer, Mesh mesh, float[] weights)>();
            void Uncover(SkinnedMeshRenderer r, Mesh own)
            {
                if (r == null || r.sharedMesh == null || own == null) return;
                if (!worn.Exists(w => w.renderer == r))
                {
                    var weights = new float[r.sharedMesh.blendShapeCount];
                    for (int i = 0; i < weights.Length; i++) weights[i] = r.GetBlendShapeWeight(i);
                    worn.Add((r, r.sharedMesh, weights));
                }
                r.sharedMesh = own;
            }

            var hide = avatar.GetComponent<DocMeIslandHide>();
            try
            {
                if (hide != null) foreach (var e in hide.entries) Uncover(e.renderer, e.originalMesh);
                foreach (var h in marker.hiddenRenderers) Uncover(h.renderer, h.originalMesh);
                var eyes = EyeAvatarDetector.Detect(avatar, out _);
                bool match = marker.recipe.matchIris;
                if (match || marker.createdEyes.Exists(c => !eyes.Exists(d => d.label == c.label))) AddPicks(avatar, eyes, null, marker.recipe.picks);
                return (match ? MatchIris(avatar, eyes, FromRecipe(marker.recipe), out _) : null) ?? eyes;
            }
            finally
            {
                foreach (var (r, mesh, weights) in worn)
                {
                    r.sharedMesh = mesh;
                    for (int i = 0; i < weights.Length; i++)
                        if (r.GetBlendShapeWeight(i) != weights[i]) r.SetBlendShapeWeight(i, weights[i]);
                }
            }
        }

        /// <summary>Same result as Install, but nothing is saved or recorded: meshes stay in memory and the
        /// placed eyes are DontSave objects. Call Restore() on the result to put the avatar back.</summary>
        public static EyePreview Preview(GameObject avatar, List<EyeData> eyes, Options opt)
        {
            var preview = new EyePreview();
            if (avatar == null || eyes == null) return preview;
            try { Run(avatar, eyes, opt, new Sink { preview = preview }); }
            catch { preview.Restore(); throw; }
            return preview;
        }

        /// <summary>The eyes on the avatar's own irises, or null when there are none to match.</summary>
        static List<EyeData> MatchIris(GameObject avatar, List<EyeData> eyes, Options opt, out IrisMatch.Eyeballs eyeballs)
        {
            float size = Mathf.Clamp(Mathf.Max(opt.widthFactor, opt.heightFactor) / OwnSize, 0.5f, 1.6f);
            var matched = IrisMatch.Find(avatar, eyes, opt.eyeRenderers, out eyeballs, opt.socket ? opt.socketRing : (int?)null, size, opt.coverPaint);
            if (matched == null) return null;
            foreach (var d in matched)
            {
                if (EyeMaterial.TakesShape(opt.material)) Round(d, opt.roundness);
                d.iris.picture = EyeMaterial.Picture(opt.material, d.iris.width);
            }
            return matched;
        }

        /// <summary>Takes the eye from the iris's own shape (0) to a circle (1) that stays inside the iris.</summary>
        static void Round(EyeData eye, float by)
        {
            float own = eye.iris.width, width = Mathf.Lerp(own, 1f, by);
            if (own < 1f) eye.radiusWorld *= own / width;
            eye.iris.width = width;
            eye.iris.taper *= 1f - Mathf.Clamp01(by);
        }

        public class EyePreview
        {
            public readonly List<DocMeEyeInstall.HiddenRenderer> hidden = new List<DocMeEyeInstall.HiddenRenderer>();
            public readonly List<GameObject> eyes = new List<GameObject>();
            public readonly List<Mesh> meshes = new List<Mesh>();
            public bool matched;               // the eyes stand on the avatar's own irises
            public bool eyeballs;              // the irises are painted on eyeballs
            internal bool fitting;             // and a flat eye fits on them without a socket
            public bool tooBig;                // the eyes touch, so they were measured on a wrong part
            internal readonly List<SocketPlan> sockets = new List<SocketPlan>();
            internal readonly List<GameObject> socketObjects = new List<GameObject>();
            internal Material variant, white;
            public bool IsEmpty => hidden.Count == 0 && eyes.Count == 0;

            internal void Add(SocketPlan socket, string label)
            {
                var go = socket.Show(label, out var mesh);
                go.hideFlags = mesh.hideFlags = HideFlags.HideAndDontSave;
                sockets.Add(socket); socketObjects.Add(go); meshes.Add(mesh);
            }

            public void Restore()
            {
                TakeOffCopies();
                foreach (var h in hidden)
                {
                    if (h.renderer != null) TakeOff(h.renderer, h);
                    if (h.modifiedMesh != null) Object.DestroyImmediate(h.modifiedMesh);
                }
                foreach (var go in eyes.Concat(socketObjects)) if (go != null) Object.DestroyImmediate(go);
                foreach (var m in meshes) if (m != null) Object.DestroyImmediate(m);
                if (variant != null) Object.DestroyImmediate(variant);
                if (white != null) Object.DestroyImmediate(white);
                hidden.Clear(); eyes.Clear(); meshes.Clear(); sockets.Clear(); socketObjects.Clear();
            }

            static void TakeOff(SkinnedMeshRenderer r, DocMeEyeInstall.HiddenRenderer h)
            {
                SetShape(r, h.blendShapeName, 0f);
                if (h.originalMesh != null) r.sharedMesh = h.originalMesh;
                if (HasMaterials(h.originalMaterials)) r.sharedMaterials = h.originalMaterials;
            }

            /// <summary>An avatar duplicated during the preview wears it too, and would lose its face with these meshes.</summary>
            void TakeOffCopies()
            {
                if (IsEmpty) return;
                foreach (var r in Loaded<SkinnedMeshRenderer>())
                {
                    var h = r.sharedMesh != null ? hidden.Find(x => x.modifiedMesh == r.sharedMesh && x.renderer != r) : null;
                    if (h != null) TakeOff(r, h);
                }
                foreach (var f in Loaded<MeshFilter>())
                    if (f != null && f.sharedMesh != null && meshes.Contains(f.sharedMesh) && !eyes.Contains(f.gameObject) && !socketObjects.Contains(f.gameObject))
                        Object.DestroyImmediate(f.gameObject);
            }

            static IEnumerable<T> Loaded<T>() where T : Component => Resources.FindObjectsOfTypeAll<T>().Where(c => !EditorUtility.IsPersistent(c));
        }

        // Where results go: onto the avatar's marker as saved assets, or into an in-memory preview.
        class Sink
        {
            public DocMeEyeInstall marker;
            public EyePreview preview;
            public readonly HashSet<string> found = new HashSet<string>();   // eyes whose own geometry was hidden or reused
            public bool IsPreview => marker == null;

            public SkinnedMeshRenderer face;   // the mesh that blinks, when the eyes are to react to it
            public int[] blinkShapes;
            public readonly HashSet<SkinnedMeshRenderer> joins = new HashSet<SkinnedMeshRenderer>();   // the meshes that get the new eyes
            public bool reacts;
            public Material variant, white;
            public Material made;              // the copy, when this install made it
            public bool shaped, stencil;

            /// <summary>The material the new eyes wear. The creator's own one is never written, the avatar gets a copy.</summary>
            public Material Worn(GameObject avatar, List<EyeData> eyes, Options opt, IrisMatch iris)
            {
                var old = iris != null ? iris.painted : opt.copyMaterial ? OldEye(avatar, eyes, opt) : null;
                shaped = iris != null && EyeMaterial.TakesShape(opt.material);
                stencil = EyeMaterial.TakesStencil(opt.material, old);
                bool moved = opt.pupil != Vector2.zero && EyeMaterial.TakesPupil(opt.material);
                var earlier = opt.variant != null && opt.variant != opt.material && AssetDatabase.Contains(opt.variant) ? opt.variant : null;
                bool unshape = earlier != null && !shaped && opt.variantMatched;
                bool unmark = earlier != null && !stencil && opt.variantStencil;

                var place = stencil ? old : earlier != null && !unmark ? earlier : opt.material;
                int slot = place.renderQueue, before = EyeMaterial.WaitsForMark(place) ? slot : BeforeVeils(avatar, eyes, slot);
                if (!shaped && !stencil && !moved && !opt.copyMaterial && before == slot) return opt.material;

                if (IsPreview) preview.variant = variant = new Material(earlier != null ? earlier : opt.material) { hideFlags = HideFlags.HideAndDontSave };
                else if (earlier != null) { Undo.RecordObject(earlier, "Install DocMe Eyes"); variant = earlier; }
                else variant = made = EyeVariant.Copy(opt.material, avatar, EyeBlink.Head(avatar) ?? iris?.renderer ?? eyes.Find(d => d.renderer != null)?.renderer);
                if (shaped) EyeMaterial.Match(variant, iris);
                else if (unshape) EyeMaterial.Unmatch(variant, opt.material);
                if (stencil) EyeMaterial.TakeStencil(variant, old);
                else if (unmark) EyeMaterial.DropStencil(variant, opt.material);
                EyeMaterial.MovePupil(variant, opt.material, opt.pupil);
                if (variant.renderQueue > before) variant.renderQueue = before;
                if (!IsPreview) EditorUtility.SetDirty(variant);
                return variant;
            }

            /// <summary>The material of the white in the sockets: the eyeball's own. An outline would draw a line along the
            /// lids there, so then the avatar gets a variant without it.</summary>
            public Material White(Options opt, Material own)
            {
                if (!EyeMaterial.HasOutline(own)) return own;
                if (IsPreview) preview.white = white = new Material(own) { hideFlags = HideFlags.HideAndDontSave };
                else white = EyeVariant.For(own, opt.socketWhite, marker.gameObject.name);
                EyeMaterial.DropOutline(white);
                if (!IsPreview) EditorUtility.SetDirty(white);
                return white;
            }

            public void Commit(Mesh work)
            {
                if (IsPreview) { work.hideFlags = HideFlags.HideAndDontSave; return; }
                GeneratedMeshes.SaveNew(work);
            }
            public void Hidden(DocMeEyeInstall.HiddenRenderer h) { if (IsPreview) preview.hidden.Add(h); else marker.hiddenRenderers.Add(h); }
            public void Eye(GameObject go, string label, float depth)
            {
                if (IsPreview) { go.hideFlags = HideFlags.HideAndDontSave; preview.eyes.Add(go); }
                else marker.createdEyes.Add(new DocMeEyeInstall.CreatedEye { go = go, label = label, depth = depth });
            }
            public void EyeRadius(float r) { if (!IsPreview) marker.eyeRadius = r; }
        }

        /// <summary>Returns the options it ran with: a socket decides some of them.</summary>
        static Options Run(GameObject avatar, List<EyeData> eyes, Options opt, Sink sink)
        {
            // The live preview shows where the eye lands; it does not blink.
            if (opt.reactToBlink && !sink.IsPreview) EyeBlink.TryFind(avatar, out sink.face, out sink.blinkShapes);

            IrisMatch iris = null;
            if (opt.matchIris && opt.material != null)
            {
                var matched = MatchIris(avatar, eyes, opt, out var eyeballs);
                if (matched != null) { eyes = matched; iris = eyes[0].iris; }
                bool painted = eyeballs != IrisMatch.Eyeballs.None;
                if (sink.IsPreview) { sink.preview.matched = matched != null; sink.preview.eyeballs = painted; sink.preview.fitting = eyeballs == IrisMatch.Eyeballs.Fitting; }
                else { sink.marker.matched = matched != null; sink.marker.eyeballs = painted; }
            }
            if (opt.material != null)
            {
                var worn = sink.Worn(avatar, eyes, opt, iris);
                opt = opt.Copy();
                opt.material = worn;
            }

            if (iris != null && iris.socket != null)
            {
                // An iris painted on an eyeball is no surface to reuse, so the eye is always a flat one.
                opt = opt.Copy();
                opt.deformWithFace = false;
                if (!iris.socket.cover)
                {
                    opt.hideOriginal = opt.inSocket = true;
                    var white = sink.White(opt, iris.socket.white);
                    foreach (var d in eyes) d.iris.socket.white = white;
                }
                if (sink.IsPreview && opt.hideOriginal) foreach (var d in eyes) sink.preview.Add(d.iris.socket, d.label);
            }

            // Deform-with-face: re-shader the original geometry in place; no collapse, no quad.
            if (opt.deformWithFace) { ReshadeInPlace(avatar, eyes, opt, sink); return opt; }

            // An expression that moves the eyeball has to move the eye on it, which only the ball's own mesh can do.
            bool rides = false;
            if (!sink.IsPreview && iris != null && iris.socket != null && iris.socket.cover)
                foreach (var d in eyes) rides |= d.iris.socket.Ride();
            SkinnedMeshRenderer Home(EyeData d) => rides ? d.iris.socket.skin : sink.face;
            foreach (var d in eyes) if (Home(d) != null) sink.joins.Add(Home(d));

            var placeDepth = new Dictionary<EyeData, float>();
            if (opt.hideOriginal)
            {
                HideOriginalEyes(avatar, eyes, opt, sink, placeDepth);
                EyeAvatarDetector.UnifyEyeSize(eyes); // a clicked iris may refine the radius; keep both equal
            }

            // The iris depth is unknown when no iris was hidden.
            foreach (var d in eyes)
                if (!opt.inSocket) placeDepth[d] = d.frontDepthWorld;
                else if (!placeDepth.ContainsKey(d)) placeDepth[d] = d.frontDepthWorld * 0.5f;
            if (opt.inSocket)
                foreach (var d in eyes) if (d.iris != null) placeDepth[d] = IrisGap * EyeAvatarDetector.Scale(avatar);

            // Both eyes share one depth so they sit at the same plane (mirror symmetry).
            if (placeDepth.Count > 0)
            {
                float sum = 0f; foreach (var v in placeDepth.Values) sum += v;
                float avg = sum / placeDepth.Count;
                foreach (var d in new List<EyeData>(placeDepth.Keys)) placeDepth[d] = avg;
            }

            if (sink.IsPreview) sink.preview.tooBig = IrisMatch.TooBig(avatar, eyes);

            // Remember the (unified) eye radius so Update Fit re-fits to the same size.
            if (eyes.Count > 0) sink.EyeRadius(eyes[0].radiusWorld);

            var joined = new HashSet<EyeData>();
            foreach (var face in sink.joins)
            {
                var own = eyes.FindAll(d => Home(d) == face);
                if (JoinEyes(face, own, opt, sink, placeDepth)) { joined.UnionWith(own); continue; }
                var kept = sink.marker.hiddenRenderers.Find(h => h.renderer == face);
                if (kept != null) sink.Commit(kept.modifiedMesh);   // CollapseRenderer left it to JoinEyes
            }

            foreach (var d in eyes)
            {
                if (d.bone == null || joined.Contains(d)) continue;
                var placed = CreateEyeMesh(d, opt);
                sink.Commit(placed);
                if (sink.IsPreview) sink.preview.meshes.Add(placed);
                CreateEyeObject(d, placed, opt, sink, placeDepth[d]);
            }
            return opt;
        }

        /// <summary>The last drawing slot before everything that veils the eyes, as a soft shadow of the lids does. Drawn after
        /// a veil, the eyes behind it are missing, and in one slot with it the distance of the camera decides which comes
        /// first.</summary>
        static int BeforeVeils(GameObject avatar, List<EyeData> eyes, int slot)
        {
            float least = 0.01f * EyeAvatarDetector.Scale(avatar);
            bool OverAnEye(Vector3 p) => eyes.Exists(d =>
            {
                Vector3 v = p - d.centerWorld, ahead = d.forwardWorld.normalized;
                float out_ = Vector3.Dot(v, ahead), r = Mathf.Max(d.radiusWorld, least);
                return out_ > -r && (v - ahead * out_).sqrMagnitude < 9f * r * r;   // wide, for eyes seen from the side
            });

            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                if (!System.Array.Exists(materials, m => EyeMaterial.Veils(m) && m.renderQueue <= slot)) continue;
                var skinned = renderer as SkinnedMeshRenderer;
                var filter = skinned == null ? renderer.GetComponent<MeshFilter>() : null;
                var mesh = skinned != null ? skinned.sharedMesh : filter != null ? filter.sharedMesh : null;
                if (mesh == null || !mesh.isReadable) continue;

                Vector3[] world;
                if (skinned != null) { world = MeshBake.BakeWorldVertices(skinned, out var baked); Object.DestroyImmediate(baked); }
                else world = System.Array.ConvertAll(mesh.vertices, renderer.transform.TransformPoint);
                for (int s = 0; s < mesh.subMeshCount && s < materials.Length; s++)
                    if (EyeMaterial.Veils(materials[s]) && materials[s].renderQueue <= slot && System.Array.Exists(mesh.GetIndices(s), i => OverAnEye(world[i])))
                        slot = materials[s].renderQueue - 1;
            }
            return slot;
        }

        /// <summary>What draws the iris, or the biggest part of the eyes that are replaced when no iris is found. Null when
        /// nothing on the avatar uses a stencil.</summary>
        static Material OldEye(GameObject avatar, List<EyeData> eyes, Options opt)
        {
            if (!avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r => r.sharedMaterials.Any(EyeMaterial.UsesStencil))) return null;
            var irises = opt.matchIris ? null : IrisMatch.Find(avatar, eyes, opt.eyeRenderers, out _);
            if (irises != null) return irises[0].iris.painted;

            var drawn = new Dictionary<Material, float>();
            var looked = eyes.ConvertAll(d => d.Copy());   // looking changes their size
            foreach (var part in GatherSelections(avatar, looked, opt, new Dictionary<EyeData, float>(), new Dictionary<EyeData, int>()))
            {
                var own = new HashSet<int>(part.Value.SelectMany(p => p.verts));
                var mesh = part.Key.sharedMesh;
                var materials = part.Key.sharedMaterials;
                var world = MeshBake.BakeWorldVertices(part.Key, out var baked);
                Object.DestroyImmediate(baked);
                for (int s = 0; s < mesh.subMeshCount && s < materials.Length; s++)
                {
                    if (materials[s] == null || mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    var t = mesh.GetTriangles(s);
                    drawn.TryGetValue(materials[s], out float area);
                    for (int i = 0; i + 2 < t.Length; i += 3)
                        if (own.Contains(t[i])) area += Vector3.Cross(world[t[i + 1]] - world[t[i]], world[t[i + 2]] - world[t[i]]).magnitude;
                    drawn[materials[s]] = area;
                }
            }
            return drawn.OrderByDescending(d => d.Value).Select(d => d.Key).FirstOrDefault();
        }

        /// <summary>One mesh per eye, since each carries its own gaze bias. A custom mesh is copied, never edited.</summary>
        static Mesh CreateEyeMesh(EyeData d, Options opt)
        {
            var mesh = opt.eyeMesh != null ? EyeQuadFactory.Copy(opt.eyeMesh) : EyeQuadFactory.Create();
            mesh.name = (opt.eyeMesh != null ? opt.eyeMesh.name : "DocMe_EyeQuad") + "_" + d.label;
            WriteGazeBias(mesh, d, opt);
            return mesh;
        }

        /// <summary>Makes the placed eyes part of a mesh that blinks or moves their eyeballs, in the spot where their eye
        /// objects would stand. False when that mesh cannot take them; nothing is changed then.</summary>
        static bool JoinEyes(SkinnedMeshRenderer face, List<EyeData> eyes, Options opt, Sink sink, Dictionary<EyeData, float> placeDepth)
        {
            EyeRide RideOf(EyeData d) => d.iris != null && d.iris.socket != null && d.iris.socket.skin == face ? d.iris.socket.ride : null;
            var blink = face == sink.face ? EyeBlink.Read(face, sink.blinkShapes, eyes) : null;
            if (blink == null && !eyes.Exists(d => RideOf(d) != null)) return false;

            Mesh work;
            Transform[] bones;
            var placed = new List<EyeFaceMesh.Placed>();
            var stand = EditorUtility.CreateGameObjectWithHideFlags("DocMe_Eye", HideFlags.HideAndDontSave, typeof(MeshFilter));
            try
            {
                foreach (var d in eyes)
                {
                    if (d.bone == null) continue;
                    var p = new EyeFaceMesh.Placed { eye = d, mesh = CreateEyeMesh(d, opt), ride = RideOf(d) };
                    placed.Add(p);
                    stand.GetComponent<MeshFilter>().sharedMesh = p.mesh;
                    ApplyFit(stand.transform, d, opt, placeDepth[d]);
                    p.toWorld = stand.transform.localToWorldMatrix;
                }
                work = EyeFaceMesh.Add(face, placed, blink, EyeMaterial.TakesPupil(opt.material), out bones);
            }
            finally
            {
                Object.DestroyImmediate(stand);
                foreach (var p in placed) Object.DestroyImmediate(p.mesh);
            }
            if (work == null) return false;
            sink.Commit(work);

            var h = sink.marker.hiddenRenderers.Find(x => x.renderer == face);
            Mesh replaced = h?.modifiedMesh;   // the copy with the old eyes hidden, never saved
            if (h == null) sink.marker.hiddenRenderers.Add(h = new DocMeEyeInstall.HiddenRenderer { renderer = face, originalMesh = face.sharedMesh });
            h.reshaded = h.joined = true;
            h.modifiedMesh = work;
            var now = face.sharedMaterials;
            if (!HasMaterials(h.originalMaterials)) h.originalMaterials = now;   // a socket may have added one already
            h.modifiedMaterials = new Material[work.subMeshCount];
            now.CopyTo(h.modifiedMaterials, 0);
            h.modifiedMaterials[work.subMeshCount - 1] = opt.material;
            var rig = face.bones;
            if (!rig.SequenceEqual(bones)) { h.originalBones = rig; h.modifiedBones = bones; }

            face.sharedMesh = work;
            SetBones(face, h.modifiedBones);
            face.sharedMaterials = h.modifiedMaterials;
            SetShape(face, h.blendShapeName, 100f);
            if (replaced != null) Object.DestroyImmediate(replaced);
            sink.reacts |= blink != null;
            return true;
        }

        /// <summary>Bones saved with an install. The list is empty when the install did not have to change them.</summary>
        internal static void SetBones(SkinnedMeshRenderer r, Transform[] saved)
        {
            if (saved != null && saved.Length > 0) r.bones = saved;
        }

        /// <summary>Select the eye verts on each body mesh (from clicks, or auto by footprint),
        /// shared by the collapse and reshade paths. Also refines each eye's radius and the per-eye
        /// iris depth (depthSum/depthCnt → average).</summary>
        static Dictionary<SkinnedMeshRenderer, List<(EyeData eye, List<int> verts)>> GatherSelections(
            GameObject avatar, List<EyeData> eyes, Options opt,
            Dictionary<EyeData, float> depthSum, Dictionary<EyeData, int> depthCnt)
        {
            var perRenderer = new Dictionary<SkinnedMeshRenderer, List<(EyeData eye, List<int> verts)>>();
            void Add(SkinnedMeshRenderer r, EyeData d, List<int> verts)
            {
                if (!perRenderer.TryGetValue(r, out var list)) perRenderer[r] = list = new List<(EyeData, List<int>)>();
                list.Add((d, verts));
            }

            // User-pinned renderers, or auto = every active body mesh.
            IEnumerable<SkinnedMeshRenderer> autoRenderers =
                (opt.eyeRenderers != null && opt.eyeRenderers.Count > 0)
                    ? opt.eyeRenderers
                    : avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            // The smallest iris to look for: 10 mm on a person-sized avatar, less on a small one.
            float scale = EyeAvatarDetector.Scale(avatar), smallest = 0.010f * scale;
            if (eyes.Count == 2) smallest = Mathf.Min(smallest, Vector3.Distance(eyes[0].centerWorld, eyes[1].centerWorld) * 0.25f);

            foreach (var d in eyes)
            {
                if (d.iris != null)
                    foreach (var (smr, verts) in d.iris.parts) Add(smr, d, verts);
                else if (d.HasSeed)
                {
                    // Precise: flood every clicked island. Size from the biggest (the iris).
                    float irisRadius = 0f; int biggest = -1;
                    foreach (var seed in d.seeds)
                    {
                        var smr = seed.renderer;
                        if (smr == null || smr.sharedMesh == null || !smr.sharedMesh.isReadable) continue;
                        var verts = MeshIslands.SelectIslandFromSeed(smr, seed.vertex, d.centerWorld, d.forwardWorld, out float r, out float depth);
                        if (verts.Count == 0) continue;
                        Add(smr, d, verts);
                        depthSum[d] = (depthSum.TryGetValue(d, out var s) ? s : 0f) + depth * verts.Count;
                        depthCnt[d] = (depthCnt.TryGetValue(d, out var c) ? c : 0) + verts.Count;
                        if (verts.Count > biggest) { biggest = verts.Count; irisRadius = r; }
                    }
                    if (irisRadius > 1e-5f) d.radiusWorld = irisRadius;
                }
                else
                {
                    // Auto: small fully-contained islands in the iris footprint, on every body mesh.
                    float footprint = Mathf.Max(d.radiusWorld * opt.footprintScale, smallest);
                    foreach (var smr in autoRenderers)
                    {
                        // activeSelf, not activeInHierarchy: respects a mesh the user disabled, but
                        // still installs when the whole avatar is just toggled off in the scene.
                        if (smr == null || !smr.gameObject.activeSelf) continue;
                        var mesh = smr.sharedMesh;
                        if (mesh == null || !mesh.isReadable) continue;

                        var verts = EyeIslands.SelectEyeVerts(smr, d.centerWorld, d.forwardWorld, footprint, out float irisDepth, scale);
                        if (verts.Count == 0) continue;
                        Add(smr, d, verts);
                        depthSum[d] = (depthSum.TryGetValue(d, out var s) ? s : 0f) + irisDepth * verts.Count;
                        depthCnt[d] = (depthCnt.TryGetValue(d, out var c) ? c : 0) + verts.Count;
                    }
                }
            }
            return perRenderer;
        }

        static void HideOriginalEyes(GameObject avatar, List<EyeData> eyes, Options opt,
                                     Sink sink, Dictionary<EyeData, float> placeDepth)
        {
            var depthSum = new Dictionary<EyeData, float>();
            var depthCnt = new Dictionary<EyeData, int>();
            var perRenderer = GatherSelections(avatar, eyes, opt, depthSum, depthCnt);
            var head = EyeAvatarDetector.HumanBone(avatar, HumanBodyBones.Head);

            // The eyeballs can be a mesh of their own, while a socket goes into the skin and a cover onto the ball.
            var sockets = sink.IsPreview ? new List<SocketPlan>() : eyes.Where(d => d.iris != null && d.iris.socket != null).Select(d => d.iris.socket).ToList();
            foreach (var s in sockets) if (!perRenderer.ContainsKey(s.skin)) perRenderer[s.skin] = new List<(EyeData, List<int>)>();

            foreach (var kv in perRenderer)
                CollapseRenderer(kv.Key, kv.Value, sink, opt, head, sockets.FindAll(s => s.skin == kv.Key));
            foreach (var d in eyes) if (d.iris != null && d.iris.socket != null) sink.found.Add(d.label);   // a cover hides the iris without taking a part away

            foreach (var d in eyes)
                if (depthCnt.TryGetValue(d, out var c) && c > 0)
                    placeDepth[d] = depthSum[d] / c;
        }

        static void ReshadeInPlace(GameObject avatar, List<EyeData> eyes, Options opt, Sink sink)
        {
            var perRenderer = GatherSelections(avatar, eyes, opt, new Dictionary<EyeData, float>(), new Dictionary<EyeData, int>());
            EyeAvatarDetector.UnifyEyeSize(eyes); // keep both eyes the same UV scale
            if (eyes.Count > 0) sink.EyeRadius(eyes[0].radiusWorld);

            if (perRenderer.Count == 0) return;
            var head = EyeAvatarDetector.HumanBone(avatar, HumanBodyBones.Head);

            foreach (var kv in perRenderer)
            {
                var smr = kv.Key;
                var src = smr.sharedMesh;

                // Each click on an eye is its own selection.
                var parts = new Dictionary<EyeData, HashSet<int>>();
                foreach (var (eye, verts) in kv.Value)
                {
                    if (!parts.TryGetValue(eye, out var all)) parts[eye] = all = new HashSet<int>();
                    all.UnionWith(verts);
                }

                // Largest island per eye is the canvas; smaller overlay pieces (highlights) get hidden
                // rather than flattened on top of it.
                var canvas = new List<(EyeData eye, List<int> verts)>();
                var canvasVerts = new HashSet<int>();
                var extras = new List<List<int>>();
                foreach (var part in parts)
                {
                    var own = part.Key.iris;
                    if (own != null)
                    {
                        if (own.renderer == smr) { canvas.Add((part.Key, own.iris)); canvasVerts.UnionWith(own.iris); sink.found.Add(part.Key.label); }
                        extras.AddRange(own.parts.Where(p => p.renderer == smr && !p.verts.SequenceEqual(own.iris)).Select(p => p.verts));
                        continue;
                    }
                    var islands = MeshIslands.SplitIslands(smr, new List<int>(part.Value));
                    if (islands.Count == 0) continue;
                    canvas.Add((part.Key, islands[0]));
                    sink.found.Add(part.Key.label);
                    canvasVerts.UnionWith(islands[0]);
                    for (int i = 1; i < islands.Count; i++) extras.Add(islands[i]);
                }
                extras.RemoveAll(isl => isl.Exists(canvasVerts.Contains));
                if (canvas.Count == 0) { CollapseRenderer(smr, kv.Value, sink, opt, head); continue; }

                // Evening rewrites every blendshape on the mesh (seconds on a face with hundreds of shapes);
                // the preview only has to show where the eye lands.
                int even = sink.IsPreview ? 0 : opt.evenEyeShapes;
                var blink = smr == sink.face ? EyeBlink.Read(smr, sink.blinkShapes, eyes) : null;
                var work = EyeMeshReshader.Reshade(smr, canvas, opt, even, blink, out Material[] origMats);
                sink.reacts |= blink != null;

                string hideShape = null;
                if (extras.Count > 0 && opt.hideOriginal)
                {
                    if (opt.deleteOriginal)
                        MeshIslands.RemoveIslandTriangles(work, extras);
                    else
                    {
                        Vector3? sinkPos = null;
                        if (opt.sinkIntoHead && MeshIslands.TryGetBoneBindPosition(smr, head, out var hp)) sinkPos = hp;
                        string free = FreeShapeName(work);
                        if (MeshIslands.AddHideShape(work, extras, free, default, 2f, sinkPos)) hideShape = free;
                    }
                }

                sink.Commit(work);

                // Put the procedural material on the new (last) iris submesh. Unity allows a mesh to
                // have fewer materials than submeshes, so size the array to the submesh count and
                // fill any gap with the last original material before slotting ours in.
                int irisSub = work.subMeshCount - 1;
                var newMats = new Material[work.subMeshCount];
                for (int i = 0; i < newMats.Length; i++)
                    newMats[i] = i < origMats.Length ? origMats[i]
                               : origMats.Length > 0 ? origMats[origMats.Length - 1] : null;
                newMats[irisSub] = opt.material;

                sink.Hidden(new DocMeEyeInstall.HiddenRenderer
                {
                    renderer = smr, originalMesh = src, modifiedMesh = work, reshaded = true,
                    blendShapeName = hideShape,
                    originalMaterials = origMats, modifiedMaterials = newMats,
                });

                smr.sharedMesh = work;
                smr.sharedMaterials = newMats;
                SetShape(smr, hideShape, 100f);
            }
        }

        // The preview of an installed avatar builds on a mesh that already has the shape.
        static string FreeShapeName(Mesh mesh)
        {
            string name = HideShape;
            for (int i = 2; mesh.GetBlendShapeIndex(name) >= 0; i++) name = HideShape + "_" + i;
            return name;
        }

        internal static void SetShape(SkinnedMeshRenderer r, string shape, float weight)
        {
            int i = r.sharedMesh != null && !string.IsNullOrEmpty(shape) ? r.sharedMesh.GetBlendShapeIndex(shape) : -1;
            if (i >= 0) r.SetBlendShapeWeight(i, weight);
        }

        static void CollapseRenderer(SkinnedMeshRenderer smr, List<(EyeData eye, List<int> verts)> selections,
                                     Sink sink, Options opt, Transform head, List<SocketPlan> sockets = null)
        {
            var src = smr.sharedMesh;
            bool socket = sockets != null && sockets.Count > 0;
            var work = Object.Instantiate(src); // deep-copies blendshapes, weights, bindposes
            work.name = src.name + MeshSuffix;

            var islands = new List<List<int>>();
            foreach (var (eye, idx) in selections) islands.Add(idx);

            bool ok;
            string hideShape = null;
            if (opt.deleteOriginal)
            {
                ok = MeshIslands.RemoveIslandTriangles(work, islands);
            }
            else
            {
                Vector3? sinkPos = null;
                if (opt.sinkIntoHead && MeshIslands.TryGetBoneBindPosition(smr, head, out var hp)) sinkPos = hp;
                hideShape = FreeShapeName(work);
                ok = MeshIslands.AddHideShape(work, islands, hideShape, default, 2f, sinkPos);
            }
            if (!ok) hideShape = null;
            if (!ok && !socket) { Object.DestroyImmediate(work); return; }

            Material[] own = smr.sharedMaterials, worn = null;
            if (socket)
            {
                var bare = work;
                work = SocketPlan.Add(smr, bare, sockets, out worn);
                Object.DestroyImmediate(bare);
            }

            if (!sink.joins.Contains(smr)) sink.Commit(work);   // the others still get their new eyes, see JoinEyes
            sink.Hidden(new DocMeEyeInstall.HiddenRenderer
            {
                renderer = smr,
                originalMesh = src,
                modifiedMesh = work,
                blendShapeName = hideShape,
                socket = socket,
                cover = socket && sockets[0].cover,
                originalMaterials = worn != null ? own : null,
                modifiedMaterials = worn,
            });
            foreach (var (eye, _) in selections) sink.found.Add(eye.label);

            smr.sharedMesh = work;
            if (worn != null) smr.sharedMaterials = worn;
            SetShape(smr, hideShape, 100f);
        }


        static void CreateEyeObject(EyeData d, Mesh mesh, Options opt, Sink sink, float depth)
        {
            var go = new GameObject($"DocMe_Eye_{d.label}");
            go.transform.SetParent(d.bone, false); // child of the eye bone -> tracks the eye

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = opt.material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;

            ApplyFit(go.transform, d, opt, depth);
            // Registered once it is finished: Redo rebuilds the object as it was here, and before the parent was set
            // it came back at the scene root without its mesh.
            if (!sink.IsPreview) Undo.RegisterCreatedObjectUndo(go, "Create DocMe Eye");
            sink.Eye(go, d.label, depth);
        }

        /// <summary>Position/orient/scale a placed eye. 'depth' is the forward distance from the
        /// eye centre to where the disc sits (iris depth for in-socket; face front for cover).
        /// Scale is bounds-aware: whatever mesh is on the object (the generated quad OR a custom
        /// mesh) is scaled so its in-plane extent matches the detected iris: so any mesh fits.</summary>
        public static void ApplyFit(Transform t, EyeData d, Options opt, float depth)
        {
            // Mesh bounds: the smallest axis is the flat one (the eye's view axis); the other two
            // are in-plane. Works for the generated quad (flat in Z) or any custom flat mesh.
            Vector3 bs = Vector3.one;
            var mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) bs = mf.sharedMesh.bounds.size;

            int flat = FlatAxis(bs);

            // Turn the mesh's front toward the viewer and its picture upright, angle and roll included.
            EyeFrame(d, opt, out Vector3 fwd, out Vector3 up, out _);
            t.rotation = FitRotation(mf != null ? mf.sharedMesh : null, fwd, up);

            t.position = d.centerWorld
                       + d.forwardWorld * (depth + opt.depthOffset)
                       + d.upWorld * opt.verticalOffset
                       + d.outwardWorld * opt.horizontalOffset;

            // Width vs height: of the two in-plane mesh axes, the one that ends up more vertical
            // (after orientation) carries height, the other width: so the sliders always mean the
            // same thing regardless of how the mesh was authored.
            int a1 = (flat + 1) % 3, a2 = (flat + 2) % 3;
            float vert1 = Mathf.Abs(Vector3.Dot(t.rotation * Axis(a1), up));
            float vert2 = Mathf.Abs(Vector3.Dot(t.rotation * Axis(a2), up));
            int hAxis = vert1 >= vert2 ? a1 : a2;  // height
            int wAxis = vert1 >= vert2 ? a2 : a1;  // width

            float parentScale = t.parent != null ? Mathf.Abs(t.parent.lossyScale.x) : 1f;
            float extW = Mathf.Max(bs[wAxis], 1e-4f);
            float extH = Mathf.Max(bs[hAxis], 1e-4f);
            float size = d.radiusWorld * 2f * (d.iris != null ? d.iris.picture / OwnSize : 1f);
            float sW = Mathf.Max(size * opt.widthFactor,  1e-4f) / extW / Mathf.Max(parentScale, 1e-6f);
            float sH = Mathf.Max(size * opt.heightFactor, 1e-4f) / extH / Mathf.Max(parentScale, 1e-6f);

            var ls = Vector3.one;
            ls[wAxis] = sW; ls[hAxis] = sH; ls[flat] = (sW + sH) * 0.5f;
            t.localScale = ls;
        }

        static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        // The mesh's thinnest axis is its view axis: a quad is flat in Z, a custom eye mesh in whatever it was built with.
        static int FlatAxis(Vector3 bs) => (bs.x <= bs.y && bs.x <= bs.z) ? 0 : (bs.y <= bs.x && bs.y <= bs.z) ? 1 : 2;
        static Quaternion FitRotation(Mesh mesh, Vector3 fwd, Vector3 up)
        {
            MeshFrame(mesh, out Vector3 front, out Vector3 meshUp);
            return Quaternion.LookRotation(fwd, up) * Quaternion.Inverse(Quaternion.LookRotation(front, meshUp));
        }

        /// <summary>Which way an eye mesh faces and which way its picture's up runs, in mesh space. Front comes from the
        /// triangle winding, the side Cull Back draws, so a mesh is never placed with its back to the viewer (Unity's
        /// own Quad faces -Z, the old generated quad +Z). Up follows the UV's v direction, so the picture stands upright
        /// and its u runs to the viewer's right. Bounds axes are the fallback for meshes without usable data.</summary>
        public static void MeshFrame(Mesh mesh, out Vector3 front, out Vector3 up)
        {
            front = Vector3.forward; up = Vector3.up;
            if (mesh == null) return;
            int flat = FlatAxis(mesh.bounds.size);
            front = Axis(flat);
            up = flat == 1 ? Vector3.forward : Vector3.up;
            if (!mesh.isReadable) return;

            var v = mesh.vertices; var tris = mesh.triangles; var uv = mesh.uv;
            bool hasUv = uv != null && uv.Length == v.Length;
            Vector3 f = Vector3.zero, vDir = Vector3.zero;
            for (int k = 0; k + 2 < tris.Length; k += 3)
            {
                Vector3 e1 = v[tris[k + 1]] - v[tris[k]], e2 = v[tris[k + 2]] - v[tris[k]];
                f += Vector3.Cross(e1, e2);
                if (!hasUv) continue;
                Vector2 d1 = uv[tris[k + 1]] - uv[tris[k]], d2 = uv[tris[k + 2]] - uv[tris[k]];
                float det = d1.x * d2.y - d2.x * d1.y;
                if (Mathf.Abs(det) < 1e-12f) continue;
                Vector3 dPdv = (e2 * d1.x - e1 * d2.x) / det;
                float len = dPdv.magnitude;
                if (len > 1e-20f) vDir += dPdv / len * Vector3.Cross(e1, e2).magnitude;
            }
            if (f.sqrMagnitude > 1e-30f) front = f / f.magnitude;
            Vector3 u = Vector3.ProjectOnPlane(vDir.sqrMagnitude > 1e-30f ? vDir : up, front);
            if (u.sqrMagnitude < 1e-12f) u = Vector3.ProjectOnPlane(Axis((flat + 2) % 3), front);
            if (u.sqrMagnitude > 1e-12f) up = u / u.magnitude;
        }

        /// <summary>Stores, per vertex in UV3, where the avatar's forward axis points in the eye surface's tangent
        /// space, the way the parallax shaders measure view directions (xy over z). The shader subtracts it, so an
        /// eye the installer turned outward still looks straight ahead and its parallax is measured from the avatar's
        /// forward. Zero when the eye is not angled. The last value is the <see cref="Side"/>.</summary>
        public static void WriteGazeBias(Mesh mesh, EyeData d, Options opt)
        {
            if (mesh == null) return;
            int n = mesh.vertexCount;
            var normals = mesh.normals;
            var tangents = mesh.tangents;
            bool hasN = normals != null && normals.Length == n, hasT = tangents != null && tangents.Length == n;
            MeshFrame(mesh, out Vector3 meshFront, out _);
            EyeFrame(d, opt, out Vector3 fwd, out Vector3 up, out _);
            var toMesh = Quaternion.Inverse(FitRotation(mesh, fwd, up));
            Vector3 fLocal = toMesh * d.forwardWorld.normalized, across = Vector3.zero;

            var uv3 = new List<Vector4>(n);
            for (int i = 0; i < n; i++)
            {
                Vector3 N = (hasN ? normals[i] : meshFront).normalized;
                Vector4 t4 = hasT ? tangents[i] : new Vector4(1f, 0f, 0f, -1f);
                Vector3 T = new Vector3(t4.x, t4.y, t4.z);
                if (T.sqrMagnitude < 1e-8f) T = Vector3.Cross(N, Vector3.up);
                if (T.sqrMagnitude < 1e-8f) T = Vector3.right;
                T.Normalize();
                Vector3 B = (Vector3.Cross(N, T) * (t4.w < 0f ? -1f : 1f)).normalized;   // the shaders' bitangent
                uv3.Add(GazeBias(fLocal, T, B, N));
                across += T;
            }
            float side = Side(across, toMesh * d.outwardWorld);
            for (int i = 0; i < n; i++) uv3[i] = new Vector4(uv3[i].x, uv3[i].y, 0f, side);
            mesh.SetUVs(3, uv3);
        }

        /// <summary>Tells the shader where the nose is, so one pupil setting is mirrored on the two eyes: 2 when the
        /// picture runs toward it, -2 when it runs away. Not 1, which a graphics card fills in for a mesh without it.</summary>
        internal static float Side(Vector3 across, Vector3 outward) => Vector3.Dot(across, outward) < 0f ? 2f : -2f;

        /// <summary>Tangent-space direction (xy over z) of the axis <paramref name="f"/> in the frame T, B, N.</summary>
        public static Vector2 GazeBias(Vector3 f, Vector3 T, Vector3 B, Vector3 N)
        {
            float z = Vector3.Dot(f, N);
            if (Mathf.Abs(z) < 0.2f) z = z < 0f ? -0.2f : 0.2f;   // nothing sensible past about 80 degrees
            return new Vector2(Vector3.Dot(f, T) / z, Vector3.Dot(f, B) / z);
        }

        /// <summary>Rewrites the gaze bias on a placed eye after its angle changed.</summary>
        public static void RefreshGazeBias(GameObject eye, EyeData d, Options opt)
        {
            var mf = eye != null ? eye.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null || !SourceModel.IsGenerated(AssetDatabase.GetAssetPath(mf.sharedMesh))) return;
            WriteGazeBias(mf.sharedMesh, d, opt);
            EditorUtility.SetDirty(mf.sharedMesh);
        }

        /// <summary>The eye's view axis and in-plane axes after the angle and roll settings, as a viewer in front of
        /// the avatar sees them: <paramref name="fwd"/> points at that viewer, <paramref name="right"/> is the
        /// viewer's right (the avatar's left), so a picture laid out along it reads like the shader preview. Each eye
        /// turns toward its own outer side, so the pair stays mirror symmetric; in mirror mode the right eye rolls the
        /// other way. Both build modes place the eye in this frame, and the parallax shader works in the surface's own
        /// tangent space, so an angled eye behaves exactly like a straight one.</summary>
        public static void EyeFrame(EyeData d, Options opt, out Vector3 fwd, out Vector3 up, out Vector3 right)
        {
            fwd = d.forwardWorld.normalized;
            Vector3 upRef = Vector3.ProjectOnPlane(Vector3.up, fwd).normalized;
            if (upRef.sqrMagnitude < 1e-4f) upRef = Vector3.up;
            Vector3 outward = Vector3.ProjectOnPlane(d.outwardWorld, fwd).normalized;
            if (outward.sqrMagnitude < 1e-4f) outward = Vector3.Cross(upRef, fwd).normalized;

            float turnOut = opt.angleOut + (d.iris != null ? d.iris.turnOut : 0f), turnUp = opt.angleUp + (d.iris != null ? d.iris.turnUp : 0f);
            if (Mathf.Abs(turnOut) > 1e-4f)
            {
                float a = turnOut * Mathf.Deg2Rad;
                fwd = (fwd * Mathf.Cos(a) + outward * Mathf.Sin(a)).normalized;
            }
            if (Mathf.Abs(turnUp) > 1e-4f)
            {
                float b = turnUp * Mathf.Deg2Rad;
                fwd = (fwd * Mathf.Cos(b) + upRef * Mathf.Sin(b)).normalized;
            }
            up = Vector3.ProjectOnPlane(Vector3.up, fwd).normalized;
            if (up.sqrMagnitude < 1e-4f) up = upRef;
            right = Vector3.Cross(fwd, up).normalized;

            float roll = RollFor(d, opt);
            if (Mathf.Abs(roll) > 1e-4f)
            {
                var q = Quaternion.AngleAxis(roll, fwd);
                right = q * right; up = q * up;
            }
        }

        public static float RollFor(EyeData d, Options opt)
        {
            if (d.label != "R") return opt.rollOffset;
            switch (opt.rollMode)
            {
                case RollMirror: return -opt.rollOffset;
                case RollIndependent: return opt.rollRightOffset;
                default: return opt.rollOffset;
            }
        }


        /// <summary>A socket install stores no materials, and after a reload Unity gives that back as an empty array,
        /// not null. Writing it would leave the renderer with no materials.</summary>
        internal static bool HasMaterials(Material[] m) => m != null && m.Length > 0;

        /// <summary>The materials for the original mesh of a reshaded renderer, with every swap the creator made since the
        /// install.</summary>
        internal static Material[] OriginalMaterials(DocMeEyeInstall.HiddenRenderer h)
        {
            var result = (Material[])h.originalMaterials.Clone();
            if (h.renderer.sharedMesh != h.originalMesh) CopySwaps(h.modifiedMaterials, h.renderer.sharedMaterials, result);
            return result;
        }

        /// <summary>Puts every material that differs between two lists of one length into a third. The last of the lists is
        /// the new eye and stays out.</summary>
        internal static void CopySwaps(Material[] before, Material[] after, Material[] into)
        {
            if (!HasMaterials(before) || before.Length != after.Length) return;
            for (int i = 0; i < into.Length && i < after.Length - 1; i++)
                if (after[i] != before[i]) into[i] = after[i];
        }

        /// <summary>Takes the eyes off. The meshes they used stay on disk, so Undo can bring the install back; a later
        /// editor session deletes the ones nothing uses.</summary>
        public static void Revert(GameObject avatar)
        {
            var marker = avatar != null ? avatar.GetComponent<DocMeEyeInstall>() : null;
            if (marker == null) return;

            SafeEdit.Record(avatar, "Revert DocMe Eyes");

            foreach (var c in marker.createdEyes)
            {
                if (c.go == null) continue;
                var mf = c.go.GetComponent<MeshFilter>();
                if (mf != null) GeneratedMeshes.Retire(mf.sharedMesh);
                Undo.DestroyObjectImmediate(c.go);
            }

            foreach (var h in marker.hiddenRenderers)
            {
                if (h.renderer != null)
                {
                    // The renderer keeps weights past the end of its mesh, and a later version of the model may have a shape there.
                    SetShape(h.renderer, h.blendShapeName, 0f);
                    var materials = HasMaterials(h.originalMaterials) ? OriginalMaterials(h) : null;   // reshade mode appended one
                    var restore = h.originalMesh != null ? h.originalMesh : SourceModel.Resolve(h.sourcePath, h.sourceMeshName, h.renderer.name);
                    if (restore != null) h.renderer.sharedMesh = restore;
                    SetBones(h.renderer, h.originalBones);
                    if (materials != null) h.renderer.sharedMaterials = materials;
                }

                GeneratedMeshes.Retire(h.modifiedMesh);
            }

            Undo.DestroyObjectImmediate(marker);
            EditorUtility.SetDirty(avatar);
        }

    }
}
