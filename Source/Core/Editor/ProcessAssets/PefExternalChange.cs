// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// Decides whether a file system watcher event for a V5 process file was caused by an external edit.
    /// Pure helpers: the caller supplies the read delegate, so no I/O happens here.
    /// </summary>
    public static class PefExternalChange
    {
        /// <summary>
        /// Returns a stable SHA-256 digest of the bytes read from <paramref name="path"/>.
        /// A missing file (the read delegate returns null) produces a fixed missing-file digest.
        /// </summary>
        public static byte[] DigestOf(string path, Func<string, byte[]> read)
        {
            if (read == null)
            {
                throw new ArgumentNullException(nameof(read));
            }

            byte[] bytes = read(path);

            if (bytes == null)
            {
                return Encoding.UTF8.GetBytes("<missing>");
            }

            using (SHA256 sha256 = SHA256.Create())
            {
                return sha256.ComputeHash(bytes);
            }
        }

        /// <summary>
        /// Returns true when the watcher event for <paramref name="fileName"/> at <paramref name="watcherPath"/> was not caused by our own save.
        /// Backup and non-YAML files never raise.
        /// </summary>
        public static bool IsExternal(string fileName, string watcherPath, IReadOnlyDictionary<string, byte[]> savedDigests, Func<string, byte[]> read)
        {
            if (IsIgnored(fileName))
            {
                return false;
            }

            string normalizedPath = Normalize(watcherPath);

            if (TryGetRecordedDigest(savedDigests, normalizedPath, out byte[] recordedDigest) == false)
            {
                return true;
            }

            return BytesEqual(DigestOf(watcherPath, read), recordedDigest) == false;
        }

        private static bool IsIgnored(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return true;
            }

            if (fileName.IndexOf(".bak", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return fileName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) == false
                && fileName.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) == false;
        }

        private static string Normalize(string path)
        {
            return path == null ? string.Empty : path.Replace('\\', '/');
        }

        private static bool TryGetRecordedDigest(IReadOnlyDictionary<string, byte[]> savedDigests, string normalizedPath, out byte[] recordedDigest)
        {
            recordedDigest = null;

            if (savedDigests == null)
            {
                return false;
            }

            if (savedDigests.TryGetValue(normalizedPath, out recordedDigest))
            {
                return true;
            }

            foreach (KeyValuePair<string, byte[]> entry in savedDigests)
            {
                if (string.Equals(Normalize(entry.Key), normalizedPath, StringComparison.OrdinalIgnoreCase))
                {
                    recordedDigest = entry.Value;
                    return true;
                }
            }

            return false;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
