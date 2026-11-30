// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// The kind of a process file offered for import (plan 7.5).
    /// </summary>
    public enum PefImportKind
    {
        /// <summary>A JSON process file.</summary>
        Json,

        /// <summary>A V5 YAML process root.</summary>
        PefRoot,

        /// <summary>Neither a JSON process file nor a V5 YAML process root.</summary>
        Unsupported
    }

    /// <summary>
    /// Pure naming rules for the files that belong to a V5 process: which file stands for the process, which names belong to it,
    /// and which files an importer copies. No file system access is performed here; callers supply existence checks.
    /// </summary>
    public static class PefProcessFileNames
    {
        private const string RootSuffix = ".mech.yaml";
        private const string JsonSuffix = ".json";
        private const string LayoutSuffix = ".layout.yaml";
        private const string UserSuffix = ".user.yaml";
        private const string PartsKey = "parts";

        private static readonly string[] OwnFileSegments = { ".mech", ".layout", ".user" };
        private static readonly char[] PathSeparators = { '/', '\\' };

        /// <summary>
        /// Returns the file name a scene should store for <paramref name="name"/>. A YAML root wins whenever it exists (or neither
        /// file exists); a JSON-only process keeps its JSON name so existing scenes keep resolving.
        /// </summary>
        public static string StoredFileName(string name, bool rootExists, bool jsonExists)
        {
            return rootExists || jsonExists == false ? name + RootSuffix : name + JsonSuffix;
        }

        /// <summary>
        /// True when <paramref name="fileName"/> is the YAML root or the JSON file of the process in <paramref name="directoryName"/>.
        /// Layout, user and backup files, other processes and different casing do not name the process.
        /// </summary>
        public static bool IsPefProcessFile(string fileName, string directoryName)
        {
            string file = FileNameOf(fileName);
            string directory = FileNameOf(directoryName);

            if (file.Length == 0 || directory.Length == 0)
            {
                return false;
            }

            if (file.EndsWith(RootSuffix, StringComparison.Ordinal))
            {
                return string.Equals(RootProcessName(file), directory, StringComparison.Ordinal);
            }

            if (file.EndsWith(JsonSuffix, StringComparison.Ordinal))
            {
                return string.Equals(file.Substring(0, file.Length - JsonSuffix.Length), directory, StringComparison.Ordinal);
            }

            return false;
        }

        /// <summary>
        /// Classifies a file offered for import. Only a named <c>.json</c> file and a named <c>.mech.yaml</c> root are accepted.
        /// </summary>
        public static PefImportKind ClassifyImport(string path)
        {
            string file = FileNameOf(path);

            if (file.Length > JsonSuffix.Length && file.EndsWith(JsonSuffix, StringComparison.Ordinal))
            {
                return PefImportKind.Json;
            }

            if (file.Length > RootSuffix.Length && file.EndsWith(RootSuffix, StringComparison.Ordinal))
            {
                return PefImportKind.PefRoot;
            }

            return PefImportKind.Unsupported;
        }

        /// <summary>
        /// Removes only the root suffix from a plain file name; a layout or user name is kept as it is.
        /// </summary>
        public static string RootProcessName(string fileName)
        {
            string file = FileNameOf(fileName);
            return file.Length > RootSuffix.Length && file.EndsWith(RootSuffix, StringComparison.Ordinal)
                ? file.Substring(0, file.Length - RootSuffix.Length)
                : file;
        }

        /// <summary>
        /// Returns the process name a stored path stands for. The own-file segments <c>.mech</c>, <c>.layout</c> and
        /// <c>.user</c> are collapsed so a stored path to one of the process's own files names the process itself.
        /// </summary>
        public static string ProcessNameOf(string storedPath)
        {
            string file = FileNameOf(storedPath);
            int point = file.LastIndexOf('.');
            string name = point > 0 ? file.Substring(0, point) : file;
            return CollapseOwnFileSegment(name);
        }

        /// <summary>
        /// True when the stored path stands for the process with <paramref name="name"/>.
        /// </summary>
        public static bool NamesProcess(string storedPath, string name)
        {
            return string.Equals(ProcessNameOf(storedPath), name, StringComparison.Ordinal);
        }

        /// <summary>
        /// True when the process directory holds a YAML root or a JSON file for <paramref name="name"/>.
        /// </summary>
        public static bool ProcessExists(string directory, string name, Func<string, bool> exists)
        {
            return exists(Combine(directory, name + RootSuffix)) || exists(Combine(directory, name + JsonSuffix));
        }

        /// <summary>
        /// Returns the file name a scene should store for <paramref name="name"/> in <paramref name="directory"/>:
        /// JSON when that is the only file there, the YAML root otherwise.
        /// </summary>
        public static string StoredFileNameIn(string directory, string name, Func<string, bool> exists)
        {
            bool rootExists = exists(Combine(directory, name + RootSuffix));
            bool jsonExists = exists(Combine(directory, name + JsonSuffix));
            return StoredFileName(name, rootExists, jsonExists);
        }

        /// <summary>
        /// The file names an importer copies for a sample process, in order: the root, its layout file when present, then the
        /// decoded <c>parts</c> of the root. Returns null with <paramref name="error"/> set when a part is unsafe or missing.
        /// </summary>
        public static List<string> SampleCopyFileNames(string rootFileName, byte[] rootBytes, Func<string, bool> exists, out string error)
        {
            if (TryReadPartNames(rootBytes, out List<string> parts, out error) == false)
            {
                return null;
            }

            var copied = new List<string> { rootFileName };

            string layoutName = RootProcessName(rootFileName) + LayoutSuffix;
            if (exists(layoutName))
            {
                copied.Add(layoutName);
            }

            foreach (string part in parts)
            {
                string refusal = PartRefusal(part, rootFileName);
                if (refusal != null)
                {
                    error = refusal;
                    return null;
                }

                if (exists(part) == false)
                {
                    error = $"The part file '{part}' is missing.";
                    return null;
                }

                copied.Add(part);
            }

            return copied;
        }

        /// <summary>
        /// Reads the <c>parts</c> list of a V5 root with the spec-compliant pef YAML reader. Quoted names are decoded and
        /// scalars of another kind are refused. An absent key gives an empty list; <paramref name="error"/> is null on success.
        /// </summary>
        public static bool TryReadPartNames(byte[] rootBytes, out List<string> parts, out string error)
        {
            parts = null;
            error = null;

            if (rootBytes == null)
            {
                error = "The root file has no bytes.";
                return false;
            }

            PefNode root;
            try
            {
                root = PefYamlReader.Read(rootBytes);
            }
            catch (PefSyntaxException exception)
            {
                error = exception.Message;
                return false;
            }

            if (root == null || root.Kind != PefNodeKind.Mapping)
            {
                error = "The root does not hold a mapping.";
                return false;
            }

            parts = new List<string>();
            if (root.TryGet(PartsKey, out PefNode list) == false)
            {
                return true;
            }

            if (list.Kind != PefNodeKind.Sequence)
            {
                parts = null;
                error = "The 'parts' entry is not a list.";
                return false;
            }

            for (int i = 0; i < list.Items.Count; i++)
            {
                PefNode item = list.Items[i];
                if (item.Kind != PefNodeKind.Text)
                {
                    parts = null;
                    error = $"The part at index {i} is not a file name.";
                    return false;
                }

                parts.Add(item.AsText);
            }

            return true;
        }

        private static string PartRefusal(string part, string rootFileName)
        {
            if (string.IsNullOrEmpty(part))
            {
                return "A part file name is empty.";
            }

            if (part.IndexOfAny(PathSeparators) >= 0)
            {
                return $"The part file '{part}' is not a plain file name.";
            }

            if (string.Equals(part, rootFileName, StringComparison.OrdinalIgnoreCase))
            {
                return $"The part file '{part}' is the root file.";
            }

            if (part.EndsWith(UserSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return $"The part file '{part}' is a user file.";
            }

            if (IsBackupName(part))
            {
                return $"The part file '{part}' is a backup file.";
            }

            return null;
        }

        private static bool IsBackupName(string fileName)
        {
            int point = fileName.LastIndexOf('.');
            if (point < 0 || point == fileName.Length - 1)
            {
                return false;
            }

            string segment = fileName.Substring(point + 1);
            if (segment.Length <= 3 || segment.StartsWith("bak", StringComparison.OrdinalIgnoreCase) == false)
            {
                return false;
            }

            for (int i = 3; i < segment.Length; i++)
            {
                if (char.IsDigit(segment[i]) == false)
                {
                    return false;
                }
            }

            return true;
        }

        private static string CollapseOwnFileSegment(string name)
        {
            foreach (string segment in OwnFileSegments)
            {
                if (name.Length > segment.Length && name.EndsWith(segment, StringComparison.Ordinal))
                {
                    return name.Substring(0, name.Length - segment.Length);
                }
            }

            return name;
        }

        private static string Combine(string directory, string fileName)
        {
            return (directory ?? string.Empty).TrimEnd(PathSeparators) + "/" + fileName;
        }

        private static string FileNameOf(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            return path.Substring(path.LastIndexOfAny(PathSeparators) + 1);
        }
    }
}
