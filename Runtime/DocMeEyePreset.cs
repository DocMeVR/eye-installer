using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>Saved installer settings, reusable across avatars that share a base.
    /// Scene references (avatar, eye renderer) and Scene-view picks are intentionally not stored.</summary>
    [CreateAssetMenu(fileName = "DocMe Eye Preset", menuName = "DocMe/Eye Installer Preset")]
    public class DocMeEyePreset : ScriptableObject
    {
        public Material material;
        public Mesh eyeMesh;

        public bool hideOriginal = true;
        public bool inSocket = true;
        public bool deformWithFace = false;
        public bool flattenEye = true;
        public bool reactToBlink = false;
        public bool matchIris = false;   // off for presets saved before it existed
        public float roundness = 0f;     // 0 = the iris's own shape, 1 = a circle
        public bool socket = false;      // an eye socket in place of painted eyeballs
        public int socketRing = 0;       // 0 = the edge of the lids is found
        public bool deleteOriginal = false;
        public bool sinkIntoHead = true;
        public bool dropBackFaces = true;
        public int evenEyeShapes = 0;

        public bool lockAspect = true;
        public float widthFactor = 1.3f;
        public float heightFactor = 1.3f;
        public float depthOffset = 0f;
        public float verticalOffset = 0f;
        public float horizontalOffset = 0f;
        public float rollOffset = 0f;
        public float rollRightOffset = 0f;
        public int rollMode = 1;   // 1 = mirrored, 2 = independent
        public float angleOut = 0f;
        public float angleUp = 0f;
        public Vector2 pupil;            // x toward the nose, y up, on top of what the material has
    }
}
