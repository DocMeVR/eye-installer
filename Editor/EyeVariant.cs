using System;
using System.IO;
using DocMe.HideIslands;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>The materials an install makes for one avatar.</summary>
    static class EyeVariant
    {
        const string Folder = "Materials", NextToMesh = "EyeShader", Label = "DocMeEyeCopy";

        /// <summary>A copy of an eye material for one avatar, next to the first material of its head. A head without one gets it
        /// in a folder next to its model.</summary>
        public static Material Copy(Material material, GameObject avatar, SkinnedMeshRenderer head)
        {
            var copy = new Material(material) { name = Name(material, avatar.name) };
            string path = AssetDatabase.GenerateUniqueAssetPath(Home(avatar, head) + "/" + copy.name + ".mat");
            AssetDatabase.CreateAsset(copy, path);
            AssetDatabase.SetLabels(copy, new[] { Label });
            AssetDatabase.WriteImportSettingsIfDirty(path);
            return copy;
        }

        /// <summary>Whether the material at this path is such a copy.</summary>
        public static bool IsCopy(string path) => Array.IndexOf(AssetDatabase.GetLabels(new GUID(AssetDatabase.AssetPathToGUID(path))), Label) >= 0;

        /// <summary>The variant of an earlier install when it still belongs to the material, else a new one on disk. It follows
        /// the material in everything that is not set on it.</summary>
        public static Material For(Material material, Material earlier, string avatar)
        {
            if (earlier != null && earlier.parent == material && AssetDatabase.Contains(earlier))
            {
                Undo.RecordObject(earlier, "Install DocMe Eyes");
                return earlier;
            }
            var variant = new Material(material) { parent = material, name = Name(material, avatar) };
            AssetDatabase.CreateAsset(variant, AssetDatabase.GenerateUniqueAssetPath(Generated() + "/" + variant.name + ".mat"));
            return variant;
        }

        static string Name(Material material, string avatar)
        {
            string name = material.name.EndsWith(" " + avatar, StringComparison.Ordinal) ? material.name : material.name + " " + avatar;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        static string Home(GameObject avatar, SkinnedMeshRenderer head)
        {
            if (head == null) return Generated();
            foreach (var m in head.sharedMaterials)
            {
                string path = m != null ? AssetDatabase.GetAssetPath(m) : "";
                if (IsCreators(path) && path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return FolderOf(path);
            }
            SourceModel.Root(avatar, head.sharedMesh, out string model, out _);
            return IsCreators(model) ? Ensure(FolderOf(model), NextToMesh) : Generated();
        }

        // Packages are replaced as a whole with every update.
        static bool IsCreators(string path) => !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal) && !SourceModel.IsGenerated(path);

        static string FolderOf(string path) => path.Substring(0, path.LastIndexOf('/'));

        static string Generated() => Ensure(Ensure("Assets", Path.GetFileName(SourceModel.GenRoot)), Folder);

        static string Ensure(string parent, string folder)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + folder)) AssetDatabase.CreateFolder(parent, folder);
            return parent + "/" + folder;
        }
    }
}
