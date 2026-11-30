// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// <see cref="IPefFileSystem"/> backed by the files of the current Unity project.
    /// Contract paths are project-relative with forward slashes; both slash kinds are accepted.
    /// Bytes are written and read unchanged, so callers own the UTF-8 encoding.
    /// </summary>
    public sealed class PefFileSystem : IPefFileSystem
    {
        private static readonly string ProjectRoot = Directory.GetParent(Application.dataPath).FullName;

        /// <inheritdoc />
        public byte[] ReadOrNull(string path)
        {
            string fullPath = FullPath(path);

            try
            {
                return File.ReadAllBytes(fullPath);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        /// <inheritdoc />
        public void Write(string path, byte[] data)
        {
            string fullPath = FullPath(path);
            EnsureParentDirectory(fullPath);
            File.WriteAllBytes(fullPath, data);
        }

        /// <inheritdoc />
        public bool CreateNew(string path, byte[] data)
        {
            string fullPath = FullPath(path);

            if (File.Exists(fullPath) || Directory.Exists(fullPath))
            {
                return false;
            }

            EnsureParentDirectory(fullPath);

            using (FileStream stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(data, 0, data.Length);
            }

            return true;
        }

        /// <inheritdoc />
        public IEnumerable<string> ListFileNames(string directory)
        {
            string fullPath = FullPath(directory);

            if (Directory.Exists(fullPath) == false)
            {
                return Enumerable.Empty<string>();
            }

            return Directory.GetFiles(fullPath)
                .Select(file => Path.GetFileName(file))
                .ToList();
        }

        /// <inheritdoc />
        public void Delete(string path)
        {
            File.Delete(FullPath(path));
        }

        /// <inheritdoc />
        public bool Exists(string path)
        {
            return File.Exists(FullPath(path));
        }

        /// <inheritdoc />
        public void Move(string source, string target)
        {
            string sourcePath = FullPath(source);
            string targetPath = FullPath(target);

            if (File.Exists(sourcePath) == false)
            {
                throw new FileNotFoundException($"Source file not found: {source}", sourcePath);
            }

            if (File.Exists(targetPath) || Directory.Exists(targetPath))
            {
                throw new IOException($"Target already exists: {target}");
            }

            EnsureParentDirectory(targetPath);
            File.Move(sourcePath, targetPath);
        }

        private static string FullPath(string path)
        {
            string normalized = path
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            return Path.GetFullPath(Path.Combine(ProjectRoot, normalized));
        }

        private static void EnsureParentDirectory(string fullPath)
        {
            string parent = Path.GetDirectoryName(fullPath);

            if (string.IsNullOrEmpty(parent) == false && Directory.Exists(parent) == false)
            {
                Directory.CreateDirectory(parent);
            }
        }
    }
}
