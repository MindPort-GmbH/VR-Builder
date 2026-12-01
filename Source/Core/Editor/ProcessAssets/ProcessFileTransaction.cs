using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// Stages a process save and rolls back completed file replacements if another file fails.
    /// </summary>
    internal static class ProcessFileTransaction
    {
        internal static void Write(IReadOnlyDictionary<string, byte[]> files, IEnumerable<string> obsolete,
            Func<string, bool> makeEditable, Action validate = null)
        {
            var changes = new List<FileChange>();
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                byte[] original = File.Exists(file.Key) ? File.ReadAllBytes(file.Key) : null;
                if (original == null || !original.SequenceEqual(file.Value))
                {
                    changes.Add(new FileChange(file.Key, original, file.Value));
                }
            }

            foreach (string path in obsolete)
            {
                if (File.Exists(path))
                {
                    changes.Add(new FileChange(path, File.ReadAllBytes(path), null));
                }
            }

            bool succeeded = false;
            try
            {
                foreach (FileChange change in changes)
                {
                    if (!makeEditable(change.FilePath))
                    {
                        throw new IOException($"Could not make the process file editable: {change.FilePath}");
                    }

                    change.Stage();
                }

                validate?.Invoke();
                foreach (FileChange change in changes)
                {
                    change.Apply();
                }

                succeeded = true;
            }
            catch (Exception failure)
            {
                var errors = new List<Exception> { failure };
                for (int index = changes.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        changes[index].Rollback();
                    }
                    catch (Exception rollbackFailure)
                    {
                        errors.Add(rollbackFailure);
                    }
                }

                if (errors.Count > 1)
                {
                    throw new AggregateException("The process save failed and some original files could not be restored. Their backups remain next to the process files.", errors);
                }

                throw;
            }
            finally
            {
                foreach (FileChange change in changes)
                {
                    change.CleanUp(succeeded);
                }
            }
        }

        private sealed class FileChange
        {
            internal readonly string FilePath;
            private readonly string staged;
            private readonly string backup;
            private readonly byte[] original;
            private readonly byte[] replacement;
            private bool applied;

            internal FileChange(string path, byte[] original, byte[] replacement)
            {
                FilePath = path;
                this.original = original;
                this.replacement = replacement;
                string directory = Path.GetDirectoryName(path);
                string temporaryName = $".vrbuilder-{Guid.NewGuid():N}";
                staged = Path.Combine(directory, temporaryName + ".tmp");
                backup = Path.Combine(directory, temporaryName + ".backup");
            }

            internal void Stage()
            {
                if (replacement != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllBytes(staged, replacement);
                }
            }

            internal void Apply()
            {
                bool exists = File.Exists(FilePath);
                if (exists != (original != null) || (exists && !File.ReadAllBytes(FilePath).SequenceEqual(original)))
                {
                    throw new IOException($"The process file changed while preparing the save: {FilePath}");
                }

                if (replacement == null)
                {
                    File.Move(FilePath, backup);
                }
                else if (exists)
                {
                    File.Replace(staged, FilePath, backup);
                }
                else
                {
                    File.Move(staged, FilePath);
                }

                applied = true;
            }

            internal void Rollback()
            {
                if (File.Exists(backup))
                {
                    if (File.Exists(FilePath))
                    {
                        File.Replace(backup, FilePath, staged);
                    }
                    else
                    {
                        File.Move(backup, FilePath);
                    }
                }
                else if (applied && original == null)
                {
                    File.Delete(FilePath);
                }
            }

            internal void CleanUp(bool succeeded)
            {
                DeleteTemporary(staged);
                if (succeeded)
                {
                    DeleteTemporary(backup);
                }
            }

            private static void DeleteTemporary(string path)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException)
                {
                    UnityEngine.Debug.LogWarning($"Could not remove process save file '{path}': {failure.Message}");
                }
            }
        }
    }
}
