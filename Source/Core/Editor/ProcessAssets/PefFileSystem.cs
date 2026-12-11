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
        private const int UnableToRemoveReplacedHResult = unchecked((int)0x80070497);
        private const int UnableToMoveReplacementHResult = unchecked((int)0x80070498);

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

            // The bytes go to a temp file first and then replace the target, so a failed or interrupted write
            // never leaves a truncated process file behind.
            try
            {
                RetryOnTransientLock(() => ReplaceFile(fullPath, data));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                // The target could not be replaced, for example because another handle lacks delete sharing. Write it in
                // place as the save did before, so the save does not fail. The temp file was already removed.
                RetryOnTransientLock(() => WriteInPlace(fullPath, data));
            }
        }

        private static void WriteInPlace(string fullPath, byte[] data)
        {
            using (FileStream stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                stream.Write(data, 0, data.Length);
            }
        }

        /// <summary>
        /// Writes <paramref name="data"/> to a temp file beside <paramref name="fullPath"/>, then moves it over the target.
        /// The temp file is removed when the replace does not happen.
        /// </summary>
        private static void ReplaceFile(string fullPath, byte[] data)
        {
            string temp = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            bool replaced = false;

            try
            {
                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }

                if (File.Exists(fullPath))
                {
                    File.Replace(temp, fullPath, null);
                }
                else
                {
                    File.Move(temp, fullPath);
                }

                replaced = true;
            }
            finally
            {
                if (replaced == false)
                {
                    TryDelete(temp);
                }
            }
        }

        /// <summary>
        /// Runs <paramref name="action"/>, retrying a transient lock a few times. Unity can hold a handle on a process file while
        /// saving a prefab, so a momentary sharing violation must not lose the save.
        /// </summary>
        private static void RetryOnTransientLock(Action action)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (IOException exception) when (attempt < WriteAttempts - 1 && IsTransientLock(exception))
                {
                    Thread.Sleep(WriteRetryDelayMilliseconds);
                }
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // The temp file is left behind only when the file system refuses the delete; the target is untouched.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above.
            }
        }

        private static bool IsTransientLock(IOException exception)
        {
            if (exception.HResult == SharingViolationHResult || exception.HResult == LockViolationHResult
                || exception.HResult == UnableToRemoveReplacedHResult || exception.HResult == UnableToMoveReplacementHResult)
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

            RetryOnTransientLock(() =>
            {
                using (FileStream stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write(data, 0, data.Length);
                }
            });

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

            // On a case-insensitive file system a case-only rename (Foo.yaml -> foo.yaml) names the source itself, so the
            // existence check below would refuse it. Move through a temp name instead.
            if (IsCaseOnlyRename(sourcePath, targetPath))
            {
                MoveCaseOnly(sourcePath, targetPath);
                return;
            }

            if (File.Exists(targetPath) || Directory.Exists(targetPath))
            {
                throw new IOException($"Target already exists: {target}");
            }

            EnsureParentDirectory(targetPath);
            RetryOnTransientLock(() => File.Move(sourcePath, targetPath));
        }

        /// <summary>
        /// True when the target differs from the source only in letter case and no other file in the folder carries the target
        /// name exactly, so the two paths can only be the same file on a case-insensitive file system.
        /// </summary>
        private static bool IsCaseOnlyRename(string sourcePath, string targetPath)
        {
            if (string.Equals(sourcePath, targetPath, StringComparison.Ordinal)
                || string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase) == false)
            {
                return false;
            }

            string targetName = Path.GetFileName(targetPath);
            string folder = Path.GetDirectoryName(targetPath);
            return Directory.GetFiles(folder)
                .Any(file => string.Equals(Path.GetFileName(file), targetName, StringComparison.Ordinal)) == false;
        }

        private static void MoveCaseOnly(string sourcePath, string targetPath)
        {
            string temp = sourcePath + ".case-" + Guid.NewGuid().ToString("N");

            RetryOnTransientLock(() => File.Move(sourcePath, temp));
            try
            {
                RetryOnTransientLock(() => File.Move(temp, targetPath));
            }
            catch (Exception)
            {
                RetryOnTransientLock(() => File.Move(temp, sourcePath));
                throw;
            }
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
