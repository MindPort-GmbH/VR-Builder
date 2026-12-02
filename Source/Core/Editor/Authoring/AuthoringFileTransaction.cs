// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Stages a PEF store save and compensates file writes when committing fails.</summary>
    internal sealed class AuthoringFileTransaction : IPefFileSystem
    {
        private sealed class FileConflictException : IOException
        {
            internal FileConflictException(string message) : base(message) { }
        }

        private readonly IPefFileSystem files;
        private readonly Dictionary<string, byte[]> original = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> pending = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private IReadOnlyDictionary<string, byte[]> baseline;

        internal AuthoringFileTransaction(IPefFileSystem files)
        {
            this.files = files ?? throw new ArgumentNullException(nameof(files));
        }

        public byte[] ReadOrNull(string path)
        {
            if (pending.TryGetValue(path, out byte[] value)) return value;
            return baseline != null ? Expected(path) : files.ReadOrNull(path);
        }
        public bool Exists(string path) => ReadOrNull(path) != null;

        public void Write(string path, byte[] data)
        {
            if (!original.ContainsKey(path))
            {
                original.Add(path, baseline != null ? Expected(path) : files.ReadOrNull(path));
            }

            pending[path] = data;
        }

        public void Delete(string path) => Write(path, null);

        public bool CreateNew(string path, byte[] data)
        {
            if (Exists(path))
            {
                return false;
            }

            Write(path, data);
            return true;
        }

        public void Move(string source, string target)
        {
            byte[] data = ReadOrNull(source) ?? throw new FileNotFoundException(source);
            if (!CreateNew(target, data))
            {
                throw new IOException("The destination already exists: " + target);
            }

            Delete(source);
        }

        public IEnumerable<string> ListFileNames(string directory)
        {
            return files.ListFileNames(directory).Concat(pending.Keys
                .Where(path => string.Equals(Path.GetDirectoryName(path)?.Replace('\\', '/'), directory.TrimEnd('/'), StringComparison.Ordinal))
                .Select(Path.GetFileName)).Distinct(StringComparer.Ordinal)
                .Where(name => Exists(directory.TrimEnd('/') + "/" + name));
        }

        internal Dictionary<string, byte[]> Commit()
        {
            var committed = baseline == null
                ? new Dictionary<string, byte[]>(original, StringComparer.Ordinal)
                : baseline.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> item in pending)
            {
                if (item.Value == null) committed.Remove(item.Key);
                else committed[item.Key] = item.Value;
            }

            var attempted = new List<string>();
            var completed = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (KeyValuePair<string, byte[]> item in pending)
                {
                    if (!Equal(files.ReadOrNull(item.Key), original[item.Key]))
                    {
                        throw new FileConflictException("The process file changed during save: " + item.Key + ". Reload before retrying.");
                    }

                    attempted.Add(item.Key);
                    Store(item.Key, item.Value);
                    completed.Add(item.Key);
                }

                return committed;
            }
            catch (Exception failure)
            {
                var failures = new List<Exception> { failure };
                foreach (string path in attempted.AsEnumerable().Reverse())
                {
                    try
                    {
                        if (completed.Contains(path) && !Equal(files.ReadOrNull(path), pending[path]))
                        {
                            throw new IOException("Rollback preserved an external edit to " + path + ". Reload the process before continuing.");
                        }

                        Store(path, original[path]);
                    }
                    catch (Exception restoreFailure)
                    {
                        failures.Add(restoreFailure);
                    }
                }

                if (failure is FileConflictException && failures.Count == 1)
                {
                    throw new IOException(failure.Message, failure);
                }

                throw new AggregateException("Saving the process failed. " + (failures.Count == 1
                    ? "The previous file contents were restored." : "Some files could not be restored; inspect the reported paths before continuing."), failures);
            }
            finally
            {
                Discard();
            }
        }

        internal void Discard()
        {
            original.Clear();
            pending.Clear();
            baseline = null;
        }

        internal void Begin(IReadOnlyDictionary<string, byte[]> expectedFiles)
        {
            Discard();
            baseline = expectedFiles;
        }

        private byte[] Expected(string path) => baseline.TryGetValue(path, out byte[] value) ? value : null;

        internal static bool Equal(byte[] first, byte[] second)
        {
            return ReferenceEquals(first, second) || first != null && second != null && first.SequenceEqual(second);
        }

        private void Store(string path, byte[] data)
        {
            if (data == null)
            {
                files.Delete(path);
            }
            else
            {
                files.Write(path, data);
            }
        }
    }
}
