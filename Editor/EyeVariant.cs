using System.IO;
using DocMe.HideIslands;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>An avatar's own variant of an eye material: it holds the shape of that avatar's iris and follows the
    /// creator's material in everything else.</summary>
    static class EyeVariant
    {
        const string Folder = "Materials";

        /// <summary>The variant of an earlier install when it still belongs to the material, else a new one on disk.</summary>
        public static Material For(Material material, Material earlier, string avatar)
        {
            if (earlier != null && earlier.parent == material && AssetDatabase.Contains(earlier))
            {
                Undo.RecordObject(earlier, "Install DocMe Eyes");
                return earlier;
            }
            if (!AssetDatabase.IsValidFolder(SourceModel.GenRoot)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(SourceModel.GenRoot));
            string folder = SourceModel.GenRoot + "/" + Folder;
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(SourceModel.GenRoot, Folder);

            string name = material.name + " " + avatar;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var variant = new Material(material) { parent = material, name = name };
            AssetDatabase.CreateAsset(variant, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".mat"));
            return variant;
        }
    }
}
