// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// <see cref="IPefFileSystem"/> backed by the files of the current Unity project.
    /// Contract paths are project-relative with forward slashes; both slash kinds are accepted.
    /// Bytes are written and read unchanged, so callers own the UTF-8 encoding.
    /// </summary>
    public sealed class PefFileSystem : IPefFileSystem
    {
        private const int WriteAttempts = 5;
        private const int WriteRetryDelayMilliseconds = 25;
        private const int SharingViolationHResult = unchecked((int)0x80070020);
        private const int LockViolationHResult = unchecked((int)0x80070021);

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

            // Unity can hold a read handle on a process file while saving a prefab. Share reads and
            // retry a transient lock so that save is not lost to a momentary sharing violation.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (FileStream stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                    {
                        stream.Write(data, 0, data.Length);
                    }

                    return;
                }
                catch (IOException exception) when (attempt < WriteAttempts - 1 && IsTransientLock(exception))
                {
                    Thread.Sleep(WriteRetryDelayMilliseconds);
                }
            }
        }

        private static bool IsTransientLock(IOException exception)
        {
            if (exception.HResult == SharingViolationHResult || exception.HResult == LockViolationHResult)
            {
                return true;
            }

            string message = exception.Message;
            return message != null
                && (message.IndexOf("sharing violation", StringComparison.OrdinalIgnoreCase) >= 0
                    || message.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0);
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
