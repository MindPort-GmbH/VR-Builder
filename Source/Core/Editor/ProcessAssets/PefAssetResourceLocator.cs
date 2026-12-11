// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// The editor's <see cref="IPefAssetLocator"/>. Translates a Resources key into the project file that holds it and back, using the
    /// AssetDatabase. When several files share a key, the ordinally first project path wins and every other path is reported once.
    /// </summary>
    public sealed class PefAssetResourceLocator : IPefAssetLocator
    {
        private readonly Action<string> report;
        private readonly List<string> notes = new List<string>();
        private readonly ReadOnlyCollection<string> readOnlyNotes;
        private readonly HashSet<string> notedKeys = new HashSet<string>(StringComparer.Ordinal);

        private Dictionary<string, List<string>> pathsByKey;

        /// <summary>
        /// Creates a locator that keeps its notes in <see cref="Notes"/>.
        /// </summary>
        public PefAssetResourceLocator() : this(null)
        {
        }

        /// <summary>
        /// Creates a locator that keeps its notes in <see cref="Notes"/> and also sends each one to <paramref name="report"/>.
        /// </summary>
        /// <param name="report">Called once for each note, in the same order as <see cref="Notes"/>. May be null.</param>
        public PefAssetResourceLocator(Action<string> report)
        {
            this.report = report;
            readOnlyNotes = notes.AsReadOnly();
        }

        /// <summary>
        /// The notes collected so far, in the order they were emitted and reported.
        /// </summary>
        public IReadOnlyList<string> Notes => readOnlyNotes;

        /// <inheritdoc/>
        public bool TryLocate(string resourcesKey, out string mime, out string projectPath)
        {
            mime = null;
            projectPath = null;

            if (string.IsNullOrEmpty(resourcesKey))
            {
                return false;
            }

            EnsurePaths();

            if (!pathsByKey.TryGetValue(resourcesKey, out List<string> paths) || paths.Count == 0)
            {
                return false;
            }

            projectPath = paths[0];
            mime = PefResourceValues.MimeOf(projectPath);

            if (paths.Count > 1 && notedKeys.Add(resourcesKey))
            {
                foreach (string otherPath in paths.Skip(1))
                {
                    string note = "The resource '" + resourcesKey + "' has more than one project file; using '" +
                                  projectPath + "' and ignoring '" + otherPath + "'.";
                    notes.Add(note);
                    report?.Invoke(note);
                }
            }

            return true;
        }

        /// <inheritdoc/>
        public bool TryResolveKey(string projectPath, out string resourcesKey)
        {
            return PefResourceValues.TryKeyFromPath(projectPath, out resourcesKey);
        }

        /// <inheritdoc/>
        public bool TryLocateAsset(UnityEngine.Object asset, out string mime, out string projectPath)
        {
            mime = null;
            projectPath = null;

            if (asset == null)
            {
                return false;
            }

            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path) || AssetDatabase.LoadMainAssetAtPath(path) != asset)
            {
                return false;
            }

            projectPath = path;
            mime = PefResourceValues.MimeOf(path);
            return true;
        }

        /// <inheritdoc/>
        public UnityEngine.Object TryLoadAsset(string projectPath, Type declaredType)
        {
            if (string.IsNullOrEmpty(projectPath))
            {
                return null;
            }

            Type type = declaredType ?? typeof(UnityEngine.Object);
            if (!typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                return null;
            }

            return AssetDatabase.LoadAssetAtPath(projectPath, type);
        }

        /// <summary>
        /// Builds the key-to-paths index once. Paths are sorted ordinal so every locator picks the same file for a duplicate key.
        /// </summary>
        private void EnsurePaths()
        {
            if (pathsByKey != null)
            {
                return;
            }

            var byKey = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !PefResourceValues.TryKeyFromPath(path, out string key))
                {
                    continue;
                }

                if (!byKey.TryGetValue(key, out List<string> paths))
                {
                    paths = new List<string>();
                    byKey.Add(key, paths);
                }

                paths.Add(path);
            }

            foreach (List<string> paths in byKey.Values)
            {
                paths.Sort(StringComparer.Ordinal);
            }

            pathsByKey = byKey;
        }
    }
}
