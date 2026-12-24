using System.Collections.Generic;
using DocMe.HideIslands;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>Shows the avatar's own eyes while an install stays on it. Nothing is recorded or saved: End puts every
    /// renderer back, so it has to run before anything changes or saves the avatar.</summary>
    internal sealed class OriginalsView
    {
        struct Shown
        {
            public SkinnedMeshRenderer renderer;
            public Mesh mesh;                             // null when only the folding shape was switched off
            public Material[] materials, worn;            // on the original mesh and on the installed one
        }

        readonly List<Shown> shown = new List<Shown>();
        readonly HashSet<DocMeEyeInstall> others = new HashSet<DocMeEyeInstall>();   // installs that were there before the view
        GameObject avatar;
        long appliedAt;

        /// <summary>The install came off or was replaced under the view, by an undo for example.</summary>
        public bool Outdated => !ReferenceEquals(avatar, null) && (Marker == null || Marker.appliedAt != appliedAt);

        DocMeEyeInstall Marker => avatar != null ? avatar.GetComponent<DocMeEyeInstall>() : null;

        public void Show(GameObject of)
        {
            if (!ReferenceEquals(avatar, null) || of == null) return;
            avatar = of;
            var marker = Marker;
            if (marker == null) { avatar = null; return; }
            appliedAt = marker.appliedAt;
            others.UnionWith(Resources.FindObjectsOfTypeAll<DocMeEyeInstall>());

            foreach (var h in marker.hiddenRenderers)
            {
                if (h.renderer == null) continue;
                if (!h.reshaded && !h.socket && !string.IsNullOrEmpty(h.blendShapeName))
                {
                    EyeInstallerCore.SetShape(h.renderer, h.blendShapeName, 0f);   // keeps hidden parts hidden
                    shown.Add(new Shown { renderer = h.renderer });
                    continue;
                }
                if (h.originalMesh == null) continue;
                var s = new Shown { renderer = h.renderer, mesh = h.originalMesh };
                if (EyeInstallerCore.HasMaterials(h.originalMaterials))
                {
                    s.worn = h.renderer.sharedMesh == h.originalMesh ? (Material[])h.modifiedMaterials.Clone() : h.renderer.sharedMaterials;
                    h.renderer.sharedMaterials = EyeInstallerCore.OriginalMaterials(h);
                    s.materials = h.renderer.sharedMaterials;
                }
                h.renderer.sharedMesh = h.originalMesh;
                EyeInstallerCore.SetBones(h.renderer, h.originalBones);
                shown.Add(s);
            }
        }

        public void End()
        {
            var marker = Marker;
            if (marker != null)
                foreach (var s in shown)
                {
                    var h = s.renderer != null ? marker.hiddenRenderers.Find(x => x.renderer == s.renderer) : null;
                    if (h != null) PutBack(h, s, avatar.GetComponent<DocMeIslandHide>());
                }
            if (marker != null) PutBackCopies(marker);
            shown.Clear();
            others.Clear();
            avatar = null;
        }

        /// <summary>An avatar duplicated under the view shows its own eyes too, while its install says otherwise.</summary>
        void PutBackCopies(DocMeEyeInstall marker)
        {
            foreach (var copy in Resources.FindObjectsOfTypeAll<DocMeEyeInstall>())
            {
                if (copy == marker || copy.appliedAt != appliedAt || others.Contains(copy) || EditorUtility.IsPersistent(copy)) continue;
                for (int i = 0; i < copy.hiddenRenderers.Count && i < marker.hiddenRenderers.Count; i++)
                {
                    DocMeEyeInstall.HiddenRenderer h = copy.hiddenRenderers[i], own = marker.hiddenRenderers[i];
                    if (h.renderer == null || own.renderer == null || !shown.Exists(s => s.renderer == own.renderer)) continue;
                    var state = shown.Find(s => s.renderer == own.renderer);
                    state.renderer = h.renderer;
                    if (state.materials != null) { state.materials = h.renderer.sharedMaterials; state.worn = own.renderer.sharedMaterials; }
                    PutBack(h, state, copy.GetComponent<DocMeIslandHide>());
                }
                for (int i = 0; i < copy.createdEyes.Count && i < marker.createdEyes.Count; i++)
                    if (copy.createdEyes[i].go != null && marker.createdEyes[i].go != null) copy.createdEyes[i].go.SetActive(marker.createdEyes[i].go.activeSelf);
            }
        }

        static void PutBack(DocMeEyeInstall.HiddenRenderer h, Shown s, DocMeIslandHide hide)
        {
            var r = h.renderer;
            if (s.mesh != null)
            {
                if (r.sharedMesh != s.mesh) return;   // an undo already did
                // Hidden parts sit on top of the installed mesh.
                var part = hide != null ? hide.entries.Find(e => e.renderer == r && e.modifiedMesh != null) : null;
                var top = part != null ? part.modifiedMesh : h.modifiedMesh;
                if (top == null) return;
                r.sharedMesh = top;
                EyeInstallerCore.SetBones(r, h.modifiedBones);
                if (s.materials != null)
                {
                    var now = r.sharedMaterials;
                    for (int i = 0; i < now.Length && i < s.materials.Length && i < s.worn.Length - 1; i++)
                        if (now[i] != s.materials[i]) s.worn[i] = now[i];
                    r.sharedMaterials = s.worn;
                }
                if (part != null) EyeInstallerCore.SetShape(r, part.blendShapeName, 100f);
            }
            EyeInstallerCore.SetShape(r, h.blendShapeName, 100f);
        }
    }
}
