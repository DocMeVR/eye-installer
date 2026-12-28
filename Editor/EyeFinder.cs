using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DocMe.HideIslands;
using UnityEditor;
using UnityEngine;

namespace DocMe.EyeInstaller
{
    /// <summary>
    /// Looks for the DocMe eye materials in the project, the creator's own copies included. Other threads read which shader
    /// each material file names, so a project with thousands of materials does not hold up the editor.
    /// </summary>
    sealed class EyeFinder
    {
        const int Threads = 6, SliceMs = 8;

        static readonly ConcurrentDictionary<string, (long written, string shader)> read = new ConcurrentDictionary<string, (long, string)>();

        readonly string[] within;                               // folders to look in, empty for the whole project
        readonly List<Material> found = new List<Material>();
        List<Material> before;                                  // the last full list, shown until a new search is through
        Search search;
        bool stale = true;

        public EyeFinder(params string[] within) => this.within = within;

        public IReadOnlyList<Material> Found => before ?? found;
        public bool Looking => search != null;

        /// <summary>Only eyes made for this installer have a setting for the angle it gives them, whatever they are called.</summary>
        internal static bool IsEye(Shader shader) => EyeMaterial.Property(shader, "_GazeBias") != null;

        /// <summary>The project changed: the next <see cref="Look"/> searches again.</summary>
        public void Forget() => stale = true;

        /// <summary>Starts a search when one is due.</summary>
        public void Look()
        {
            if (!stale) return;
            stale = false;
            if (search == null && found.Count > 0) before = found.ToList();
            Stop();
            found.Clear();
            var shaders = new List<string>();
            foreach (var info in ShaderUtil.GetAllShaderInfo())
            {
                if (!info.name.StartsWith("DocMe/", StringComparison.Ordinal)) continue;
                var shader = Shader.Find(info.name);
                if (IsEye(shader)) shaders.Add(AssetDatabase.GetAssetPath(shader));
            }
            if (shaders.Count > 0) search = new Search(shaders, within);
            else before = null;
        }

        public void Stop()
        {
            search?.Stop();
            search = null;
        }

        /// <summary>Takes in what the other threads found. Returns whether the list or its state changed.</summary>
        public bool Update()
        {
            if (search == null) return false;
            bool through = search.Take(SliceMs, path =>
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || !IsEye(material.shader)) return;
                int at = found.FindIndex(m => m != null && EditorUtility.NaturalCompare(m.name, material.name) > 0);
                found.Insert(at < 0 ? found.Count : at, material);
            }, out bool changed);
            if (!through) return changed && before == null;
            search = null;
            before = null;
            return true;
        }

        /// <summary>The asset id of the shader a material file names, "" when it names none, null when it is no text file.</summary>
        internal static string ShaderIn(string file)
        {
            const int Head = 2048;                              // the shader stands in the first lines
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var bytes = new byte[Head];
                string text = Encoding.UTF8.GetString(bytes, 0, stream.Read(bytes, 0, Head));
                if (!text.StartsWith("%YAML", StringComparison.Ordinal)) return null;
                string id = Id(text);
                if (id != null) return id;
                stream.Position = 0;
                return Id(new StreamReader(stream).ReadToEnd()) ?? "";
            }
        }

        // Null when the text ends before the line does.
        static string Id(string text)
        {
            int line = text.IndexOf("\n  m_Shader:", StringComparison.Ordinal), end = line < 0 ? -1 : text.IndexOf('}', line);
            if (end < 0) return null;
            int id = text.IndexOf("guid: ", line, end - line, StringComparison.Ordinal);
            return id < 0 || id + 38 > end ? "" : text.Substring(id + 6, 32);
        }

        sealed class Search
        {
            readonly List<(string path, string file)> files;
            readonly HashSet<string> shaders, ids;              // paths and asset ids
            readonly ConcurrentQueue<string> eyes = new ConcurrentQueue<string>(), binary = new ConcurrentQueue<string>();
            readonly Task work;
            int next = -1;
            volatile bool stopped;

            public Search(List<string> shaders, string[] within)
            {
                this.shaders = new HashSet<string>(shaders);
                ids = new HashSet<string>(shaders.Select(AssetDatabase.AssetPathToGUID));
                // Most eyes lie next to their shader, so those folders come first.
                var near = shaders.Select(s => s.Substring(0, s.LastIndexOf('/') + 1)).ToList();
                string filter = "t:Material";
                files = (within.Length > 0 ? AssetDatabase.FindAssets(filter, within) : AssetDatabase.FindAssets(filter))
                    .Select(AssetDatabase.GUIDToAssetPath).Where(Listed).Distinct()
                    .OrderByDescending(p => near.Any(n => p.StartsWith(n, StringComparison.Ordinal)))
                    .Select(p => (p, Path.GetFullPath(FileUtil.GetPhysicalPath(p)))).ToList();
                work = Task.WhenAll(Enumerable.Range(0, Threads).Select(_ => Task.Run(Work)));
            }

            public void Stop() => stopped = true;

            void Work()
            {
                for (int i; !stopped && (i = Interlocked.Increment(ref next)) < files.Count;)
                {
                    var (path, file) = files[i];
                    try
                    {
                        long written = File.GetLastWriteTimeUtc(file).Ticks;
                        if (!read.TryGetValue(file, out var known) || known.written != written) read[file] = known = (written, ShaderIn(file));
                        if (known.shader == null) binary.Enqueue(path);
                        else if (ids.Contains(known.shader)) eyes.Enqueue(path);
                    }
                    catch (IOException)
                    {
                        // Deleted or locked meanwhile, so it is not searched.
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Not searched either.
                    }
                }
            }

            /// <summary>Hands over the eyes found so far, for about the given time. Returns whether that was the last of them.</summary>
            public bool Take(int milliseconds, Action<string> eye, out bool changed)
            {
                bool through = work.IsCompleted;                // asked first, so nothing found in between is left behind
                var watch = System.Diagnostics.Stopwatch.StartNew();
                changed = false;
                while (watch.ElapsedMilliseconds < milliseconds)
                {
                    if (eyes.TryDequeue(out string path)) { if (!EyeVariant.IsCopy(path)) { eye(path); changed = true; } }
                    // A project that saves its assets as binary: only Unity can say what they use.
                    else if (!binary.TryDequeue(out path)) return through;
                    else if (AssetDatabase.GetDependencies(path, false).Any(shaders.Contains)) eyes.Enqueue(path);
                }
                return false;
            }

            // What the installer makes belongs to one avatar each.
            static bool Listed(string path) => path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) && !path.StartsWith(SourceModel.GenRoot + "/", StringComparison.Ordinal);
        }
    }
}
