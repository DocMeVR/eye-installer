using System.Collections.Generic;
using DocMe.HideIslands;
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
            shown.Clear();
            avatar = null;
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
