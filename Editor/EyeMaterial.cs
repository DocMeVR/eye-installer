using UnityEngine;
using UnityEngine.Rendering;

namespace DocMe.EyeInstaller
{
    /// <summary>What an eye material lets the installer set. Found by how its properties end (_CC_EyeWidth, _CA_EyeWidth),
    /// so every eye that follows the pattern works and none is listed by name.</summary>
    public static class EyeMaterial
    {
        /// <summary>The first property with this ending, or null.</summary>
        public static string Property(Material material, string ending) => Property(material != null ? material.shader : null, ending);

        internal static string Property(Shader shader, string ending)
        {
            if (shader == null) return null;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                var type = shader.GetPropertyType(i);
                if (type != ShaderPropertyType.Float && type != ShaderPropertyType.Range) continue;
                string name = shader.GetPropertyName(i);
                if (name.EndsWith(ending, System.StringComparison.Ordinal)) return name;
            }
            return null;
        }

        /// <summary>The shader can draw an oval iris with a round pupil in it.</summary>
        public static bool TakesShape(Material material) => Property(material, "_EyeWidth") != null && Property(material, "_EyeEgg") != null;

        /// <summary>The shader lets the pupil sit off the middle: x toward the nose, y up, in shares of half the height.</summary>
        public static bool TakesPupil(Material material) => Property(material, "_PupilX") != null && Property(material, "_PupilY") != null;

        /// <summary>How far an avatar's own material moves the pupil from where the creator's one has it.</summary>
        internal static Vector2 PupilOf(Material own, Material from)
        {
            if (!TakesPupil(own) || !TakesPupil(from) || own.shader != from.shader) return Vector2.zero;
            float By(string ending) => own.GetFloat(Property(own, ending)) - from.GetFloat(Property(from, ending));
            return new Vector2(By("_PupilX"), By("_PupilY"));
        }

        /// <summary>Moves the pupil away from where <paramref name="from"/> has it.</summary>
        internal static void MovePupil(Material material, Material from, Vector2 by)
        {
            if (!TakesPupil(material) || material.shader != from.shader) return;
            void Move(string ending, float add)
            {
                string name = Property(material, ending);
                if (add == 0f && material.parent == from) material.RevertPropertyOverride(name);
                else material.SetFloat(name, from.GetFloat(name) + add);
            }
            Move("_PupilX", by.x);
            Move("_PupilY", by.y);
        }

        // These eyes end at half the picture; the rest of it is empty. Other eye shaders fill it.
        static bool HasMargin(Material material) => TakesShape(material) || Property(material, "_EyeSize") != null;

        /// <summary>How wide the eye's picture has to be for an iris of height 1. A shader that only draws round eyes gets
        /// the size between the iris's width and height.</summary>
        internal static float Picture(Material material, float width)
        {
            if (TakesShape(material)) return 2f;
            return HasMargin(material) ? 1f + Mathf.Min(width, 1f) : EyeInstallerCore.OwnSize;
        }

        /// <summary>How far a reused iris is widened, so its edge does not cut into the drawn one.</summary>
        internal static float Rim(Material material) => HasMargin(material) ? 1.04f : EyeInstallerCore.OwnSize;

        /// <summary>Whether <see cref="TakeStencil"/> has anything to set on it.</summary>
        internal static bool TakesStencil(Material material, Material old) => UsesStencil(old) && Property(material, "_StencilRef") != null;

        /// <summary>Whether it is only drawn where another part of the avatar left a mark, so it has to come after that part.</summary>
        internal static bool WaitsForMark(Material material) =>
            Compares(material, Property(material, "_StencilComp") ?? Property(material, "_StencilCompareFunction"));

        static bool Compares(Material material, string property)
        {
            var comp = (CompareFunction)(int)(property != null && material.HasFloat(property) ? material.GetFloat(property) : 0f);
            return comp != CompareFunction.Always && comp != CompareFunction.Disabled;
        }

        /// <summary>Lets through what was drawn before it, but still fills the depth, so nothing drawn after it shows behind
        /// it. The names are those of lilToon, Poiyomi, MToon and Standard.</summary>
        internal static bool Veils(Material material) => material != null && material.renderQueue >= (int)RenderQueue.Geometry
            && material.HasFloat("_DstBlend") && material.GetFloat("_DstBlend") != (float)BlendMode.Zero && material.HasFloat("_ZWrite") && material.GetFloat("_ZWrite") != 0f;

        /// <summary>Gives the material the iris's shape.</summary>
        internal static void Match(Material material, IrisMatch iris)
        {
            Set(material, "_EyeWidth", iris.width);
            Set(material, "_EyeEgg", iris.taper);
        }

        /// <summary>Lets the material show through the hair where the old eye did.</summary>
        internal static void TakeStencil(Material material, Material old)
        {
            material.renderQueue = old.renderQueue;
            foreach (var names in Stencil)
                foreach (var name in names)
                    if (old.HasFloat(name)) { Set(material, names[0], old.GetFloat(name)); break; }
        }

        // lilToon, MToon, UTS and Poiyomi, in this order of names.
        static readonly string[] OutlineWidths = { "_OutlineWidth", "_Outline_Width", "_LineWidth" };

        /// <summary>The shader draws a dark line round everything that wears the material.</summary>
        internal static bool HasOutline(Material material)
        {
            if (material == null) return false;
            bool drawn = false;
            for (int i = 0; i < material.passCount; i++) drawn |= material.GetPassName(i).IndexOf("outline", System.StringComparison.OrdinalIgnoreCase) >= 0;
            return drawn && System.Array.Exists(OutlineWidths, w => material.HasFloat(w) && material.GetFloat(w) > 0f);
        }

        internal static void DropOutline(Material material)
        {
            foreach (var name in OutlineWidths) Set(material, name, 0f);
            Set(material, "_OutlineColorMask", 0f);
            Set(material, "_OutlineZWrite", 0f);
        }

        /// <summary>Takes back what <see cref="Match"/> set on an avatar's own material.</summary>
        internal static void Unmatch(Material own, Material from)
        {
            Back(own, from, "_EyeWidth");
            Back(own, from, "_EyeEgg");
        }

        /// <summary>Takes back what <see cref="TakeStencil"/> set on it.</summary>
        internal static void DropStencil(Material own, Material from)
        {
            foreach (var names in Stencil) Back(own, from, names[0]);
            own.renderQueue = from.renderQueue;
        }

        static void Back(Material own, Material from, string ending)
        {
            string name = Property(own, ending);
            if (name == null) return;
            if (own.parent == from) own.RevertPropertyOverride(name);
            else if (from.HasFloat(name)) own.SetFloat(name, from.GetFloat(name));
        }

        // The eye shaders' ending first (lilToon's names too), then Poiyomi's.
        static readonly string[][] Stencil =
        {
            new[] { "_StencilRef" }, new[] { "_StencilReadMask" }, new[] { "_StencilWriteMask" },
            new[] { "_StencilComp", "_StencilCompareFunction" }, new[] { "_StencilPass", "_StencilPassOp" },
            new[] { "_StencilFail", "_StencilFailOp" }, new[] { "_StencilZFail", "_StencilZFailOp" },
        };

        internal static bool UsesStencil(Material own)
        {
            if (own == null) return false;
            float Get(params string[] names) { foreach (var n in names) if (own.HasFloat(n)) return own.GetFloat(n); return 0f; }
            return Compares(own, own.HasFloat("_StencilComp") ? "_StencilComp" : "_StencilCompareFunction") || Get("_StencilPass", "_StencilPassOp") != 0f;
        }

        static void Set(Material material, string ending, float value)
        {
            string name = Property(material, ending);
            if (name != null) material.SetFloat(name, value);
        }
    }
}
