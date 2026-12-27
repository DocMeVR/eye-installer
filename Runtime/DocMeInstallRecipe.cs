using System.Collections.Generic;
using DocMe.HideIslands;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>Everything needed to run the eye install again from scratch.</summary>
    [System.Serializable]
    public class DocMeEyeRecipe
    {
        public const int Current = 2;
        public int version;   // 0 = installed by 1.7.0 or older, 1 = by 1.14.0 or older

        public Material material;
        public Mesh eyeMesh;
        public bool hideOriginal = true, inSocket = true, deformWithFace, flattenEye = true;
        public bool dropBackFaces = true, sinkIntoHead = true, deleteOriginal;
        public float widthFactor = 1.3f, heightFactor = 1.3f, footprintScale = 0.95f;
        public float depthOffset, verticalOffset, horizontalOffset, rollOffset;
        public float rollRightOffset, angleOut, angleUp;
        public int rollMode;   // 0 = both eyes roll the same way (older installs), 1 = mirrored, 2 = independent
        public int evenEyeShapes;
        public bool reactToBlink;
        public bool matchIris;      // off for installs made before it existed
        public float roundness;
        public bool socket;         // an eye socket in place of an eyeball
        public int socketRing;      // 0 = the edge of the lids is found
        public bool coverPaint;     // off for installs made before it existed
        public bool copyMaterial;   // off for installs made before it existed
        public Material variant;    // the avatar's own copy of the material; up to 1.13.0 a variant of it
        public bool variantMatched; // the copy has the iris's shape
        public bool variantStencil; // and the old eye's stencil settings
        public Material socketWhite;   // the same for the eyeball's material, without its outline
        public List<SkinnedMeshRenderer> eyeRenderers = new List<SkinnedMeshRenderer>();
        public List<DocMePick> picks = new List<DocMePick>();
    }
}
