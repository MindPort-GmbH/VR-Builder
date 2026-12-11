// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Stages a PEF store save and compensates file moves and writes when committing fails.</summary>
    internal sealed class AuthoringFileTransaction : IPefFileSystem
    {
        private sealed class FileConflictException : IOException
        {
            internal FileConflictException(string message) : base(message) { }
        }

        private readonly IPefFileSystem files;
        private readonly List<(string Source, string Target)> moves = new List<(string Source, string Target)>();
        private readonly Dictionary<string, byte[]> moved = new Dictionary<string, byte[]>(StringComparer.Ordinal);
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
            if (moved.TryGetValue(path, out value)) return value;
            return baseline != null ? Expected(path) : files.ReadOrNull(path);
        }
        public bool Exists(string path) => ReadOrNull(path) != null;

        public void Write(string path, byte[] data)
        {
            if (!original.ContainsKey(path))
            {
                original.Add(path, ReadOrNull(path));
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
            byte[] data = baseline != null && baseline.TryGetValue(source, out byte[] expected) ? expected : files.ReadOrNull(source);
            if (data == null)
            {
                throw new IOException("The process file disappeared during rename: " + source + ". Reload before retrying.");
            }

            RequireRenameTargetAvailable(target, source);
            moves.Add((source, target));
            moved.Add(source, null);
            moved.Add(target, data);
        }

        internal void RequireRenameTargetAvailable(string target, string source = null)
        {
            if (!files.Exists(target))
            {
                return;
            }

            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            {
                var names = files.ListFileNames(Path.GetDirectoryName(target).Replace('\\', '/')).ToList();
                if (names.Contains(Path.GetFileName(source), StringComparer.Ordinal) &&
                    !names.Contains(Path.GetFileName(target), StringComparer.Ordinal))
                {
                    return;
                }
            }

            throw new IOException("Renaming would overwrite an existing process file: " + target + ". Choose an unused process name.");
        }

        public IEnumerable<string> ListFileNames(string directory)
        {
            return files.ListFileNames(directory).Concat(moved.Keys.Concat(pending.Keys)
                .Where(path => string.Equals(Path.GetDirectoryName(path)?.Replace('\\', '/'), directory.TrimEnd('/'), StringComparison.Ordinal))
                .Select(Path.GetFileName)).Distinct(StringComparer.Ordinal)
                .Where(name => Exists(directory.TrimEnd('/') + "/" + name));
        }

        internal Dictionary<string, byte[]> Commit()
        {
            var committed = baseline == null
                ? new Dictionary<string, byte[]>(original, StringComparer.Ordinal)
                : baseline.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> item in moved.Concat(pending))
            {
                if (item.Value == null) committed.Remove(item.Key);
                else committed[item.Key] = item.Value;
            }

            var rollback = new List<Action>();
            try
            {
                foreach ((string source, string target) in moves)
                {
                    byte[] data = moved[target];
                    RequireFileContents(source, data);
                    RequireRenameTargetAvailable(target, source);
                    files.Move(source, target);
                    rollback.Add(() =>
                    {
                        RequireRollbackContents(target, data);
                        RequireRenameTargetAvailable(source, target);
                        files.Move(target, source);
                    });
                }

                foreach (KeyValuePair<string, byte[]> item in pending)
                {
                    byte[] previous = original[item.Key];
                    RequireFileContents(item.Key, previous);
                    bool completed = false;
                    rollback.Add(() =>
                    {
                        if (completed) RequireRollbackContents(item.Key, item.Value);
                        Store(item.Key, previous);
                    });
                    Store(item.Key, item.Value);
                    completed = true;
                }

                return committed;
            }
            catch (Exception failure)
            {
                var failures = new List<Exception> { failure };
                foreach (Action restore in rollback.AsEnumerable().Reverse())
                {
                    try
                    {
                        restore();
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
            moved.Clear();
            moves.Clear();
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

        private void RequireFileContents(string path, byte[] expected)
        {
            if (!Equal(files.ReadOrNull(path), expected))
            {
                throw new FileConflictException("The process file changed during save: " + path + ". Reload before retrying.");
            }
        }

        private void RequireRollbackContents(string path, byte[] expected)
        {
            if (!Equal(files.ReadOrNull(path), expected))
            {
                throw new IOException("Rollback preserved an external edit to " + path + ". Reload the process before continuing.");
            }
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
