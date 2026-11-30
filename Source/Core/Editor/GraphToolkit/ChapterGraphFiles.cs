using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>Keeps chapter graph assets and their Unity GUIDs as chapter names change.</summary>
    internal static class ChapterGraphFiles
    {
        internal const string Folder = "Assets/MindPort/VR Builder/GraphToolkit Intermediate Files";
        internal const string LegacyFolder = "Assets/VRBuilderGraphToolkitCache";
        private const string Extension = "." + ChapterPreviewGraph.Extension;

        internal static string FindPath(Guid chapterId)
        {
            return Paths(Folder).Concat(Paths(LegacyFolder)).FirstOrDefault(path =>
                GraphDatabase.LoadGraph<ChapterPreviewGraph>(path)?.ChapterId == chapterId);
        }

        internal static string ResolvePath(IChapter chapter)
        {
            EnsureFolder();
            string current = FindPath(chapter.Id);
            string target = AvailablePath(chapter.Data.Name, current);
            Move(current, target);
            return target;
        }

        internal static void Rename(Guid chapterId, string name)
        {
            string current = FindPath(chapterId);
            if (current != null)
            {
                EnsureFolder();
                Move(current, AvailablePath(name, current));
            }
        }

        internal static void MigrateLegacyGraphs(IEnumerable<IChapter> chapters)
        {
            string[] legacy = Paths(LegacyFolder).ToArray();
            if (legacy.Length == 0)
            {
                return;
            }

            EnsureFolder();
            var names = chapters.GroupBy(chapter => chapter.Id).ToDictionary(group => group.Key, group => group.First().Data.Name);
            foreach (string current in legacy)
            {
                string stem = Path.GetFileNameWithoutExtension(current);
                string name = Guid.TryParseExact(stem, "N", out Guid id) && names.TryGetValue(id, out string chapterName)
                    ? chapterName : stem;
                try
                {
                    // Legacy files from other processes keep their old name until their chapter is opened.
                    Move(current, AvailablePath(name, current));
                }
                catch (IOException exception)
                {
                    UnityEngine.Debug.LogWarning(exception.Message);
                }
            }

            if (Directory.Exists(LegacyFolder) && !Directory.EnumerateFileSystemEntries(LegacyFolder).Any())
            {
                AssetDatabase.DeleteAsset(LegacyFolder);
            }
        }

        private static IEnumerable<string> Paths(string folder)
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, $"*{Extension}").Select(path => $"{folder}/{Path.GetFileName(path)}")
                    .OrderBy(path => path, StringComparer.Ordinal)
                : Enumerable.Empty<string>();
        }

        private static void EnsureFolder()
        {
            string parent = "Assets";
            foreach (string part in Folder.Split('/').Skip(1))
            {
                string folder = $"{parent}/{part}";
                if (!AssetDatabase.IsValidFolder(folder))
                {
                    AssetDatabase.CreateFolder(parent, part);
                    if (!AssetDatabase.IsValidFolder(folder))
                    {
                        throw new IOException($"Could not create the Graph Toolkit folder '{folder}'.");
                    }
                }
                parent = folder;
            }
        }

        private static string AvailablePath(string name, string current)
        {
            string stem = FileStem(name);
            var occupied = Directory.EnumerateFileSystemEntries(Folder)
                .Select(path => $"{Folder}/{Path.GetFileName(path)}")
                .Where(path => path != current && path != current + ".meta")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            string target = $"{Folder}/{stem}{Extension}";
            for (int suffix = 1; occupied.Contains(target) || occupied.Contains(target + ".meta"); suffix++)
            {
                target = $"{Folder}/{stem}.{suffix.ToString(CultureInfo.InvariantCulture)}{Extension}";
            }
            return target;
        }

        private static string FileStem(string name)
        {
            const string invalid = "<>:\"/\\|?*";
            string stem = string.Concat((name ?? string.Empty).Select(character =>
                char.IsControl(character) || invalid.Contains(character) ? '_' : character)).Trim().TrimEnd('.', ' ');
            if (stem.Length == 0)
            {
                return "Chapter";
            }

            string device = stem.Split('.')[0].TrimEnd();
            if (stem[0] == '.' || Regex.IsMatch(device, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                stem = "_" + stem;
            }

            // Leave room for the extension, collision suffix and Unity's .meta suffix.
            const int maxStemBytes = 220;
            if (Encoding.UTF8.GetByteCount(stem) > maxStemBytes)
            {
                Span<byte> buffer = stackalloc byte[maxStemBytes];
                Encoding.UTF8.GetEncoder().Convert(stem.AsSpan(), buffer, true, out int length, out _, out _);
                stem = stem[..length].TrimEnd('.', ' ');
            }
            return stem;
        }

        private static void Move(string current, string target)
        {
            if (current == null || current == target)
            {
                return;
            }

            if (!string.Equals(current, target, StringComparison.OrdinalIgnoreCase))
            {
                MoveAsset(current, target);
                return;
            }

            // Some filesystems reject a direct case-only move.
            string temporary = AvailablePath(Guid.NewGuid().ToString("N"), current);
            MoveAsset(current, temporary);
            try
            {
                MoveAsset(temporary, target);
            }
            catch (IOException exception)
            {
                string restoreError = AssetDatabase.MoveAsset(temporary, current);
                if (!string.IsNullOrEmpty(restoreError))
                {
                    throw new IOException($"Could not restore '{current}'. The graph remains at '{temporary}': {restoreError}", exception);
                }
                throw;
            }
        }

        private static void MoveAsset(string source, string destination)
        {
            string error = AssetDatabase.MoveAsset(source, destination);
            if (!string.IsNullOrEmpty(error))
            {
                throw new IOException($"Could not move graph '{source}' to '{destination}': {error}");
            }
        }
    }
}
