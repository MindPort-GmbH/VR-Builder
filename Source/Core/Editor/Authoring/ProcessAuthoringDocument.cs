// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Entities.Factories;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>A native process and its PEF editor store, shared by authoring tool adapters.</summary>
    public sealed class ProcessAuthoringDocument
    {
        private const string MechanicsFileSuffix = ".mech.yaml";
        private static readonly string[] ProcessFileSuffixes = { MechanicsFileSuffix, ".layout.yaml", ".user.yaml" };

        private readonly IPefFileSystem files;
        private readonly AuthoringFileTransaction stagedFiles;
        private readonly PefProcessStore store;
        private readonly ProcessSerializerV5 serializer;
        private readonly Guid checkoutId = Guid.NewGuid();
        private readonly List<string> diagnostics = new List<string>();
        private Dictionary<string, byte[]> knownFiles;
        private string savedName;

        private ProcessAuthoringDocument(string directory, IPefFileSystem files)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Supply a process folder.", nameof(directory));
            }

            Directory = directory.Replace('\\', '/').TrimEnd('/');
            this.files = files;
            stagedFiles = new AuthoringFileTransaction(files);
            serializer = new ProcessSerializerV5(null, null) { ResourceLocator = new PefAssetResourceLocator() };
            store = new PefProcessStore(serializer, stagedFiles, (title, message) => false, diagnostics.Add, diagnostics.Add);
        }

        /// <summary>The native process. Objects and identifiers remain stable across edits and Undo.</summary>
        public IProcess Process { get; private set; }

        /// <summary>The process folder passed to the PEF file system.</summary>
        public string Directory { get; }

        /// <summary>Diagnostics from the most recent load or save.</summary>
        public IReadOnlyList<string> Diagnostics => diagnostics.AsReadOnly();

        /// <summary>An opaque revision of this checkout's live graph layout.</summary>
        public string LayoutRevision => checkoutId.ToString("N") + "." + ProcessAuthoringModel.LayoutRevision(Process);

        internal Vector2Int? SavedCell(Guid stepId) => store.SavedCell(Process, stepId);

        /// <summary>Creates a process in memory. Call Save explicitly to persist it.</summary>
        public static ProcessAuthoringDocument Create(string directory, string name, IPefFileSystem files = null)
        {
            RequireEditMode();
            string refusal = PefProcessFileNames.ProcessNameRefusal(name);
            if (refusal != null)
            {
                throw new ArgumentException(refusal, nameof(name));
            }

            var document = new ProcessAuthoringDocument(directory, files ?? new PefFileSystem());
            document.knownFiles = document.Snapshot();
            if (ProcessFileSuffixes.Any(suffix => document.knownFiles.ContainsKey(name + suffix)) ||
                ProcessPathsAndMetadata().Any(suffix => document.files.Exists(document.Directory + "/" + name + suffix)) ||
                document.files.ListFileNames(document.Directory).Any(file => IsRootBackupOrMetadata(name, file)))
            {
                throw new IOException("A process file with this name already exists. Open the existing process or choose another name.");
            }

            document.Process = EntityFactory.CreateProcess(name);
            document.savedName = name;
            ProcessAuthoringOperations.InitializeOwnership(document.Process);
            return document;
        }

        /// <summary>Loads the root, parts, layout and user files through the existing PEF editor store.</summary>
        public static ProcessAuthoringDocument Open(string directory, string name, IPefFileSystem files = null)
        {
            RequireEditMode();
            var document = new ProcessAuthoringDocument(directory, files ?? new PefFileSystem());
            document.knownFiles = document.Snapshot();
            PefLoadOutcome loaded = document.store.TryLoad(document.Directory, name);
            document.RequireUnchangedFiles();
            document.stagedFiles.Commit();
            document.Process = loaded.Process ?? throw new InvalidOperationException("The process could not be loaded. " + string.Join(" ", document.diagnostics));
            if (!string.Equals(document.Process.Data.Name, name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The loaded process name differs from its mechanics filename. Resolve the filename/name mismatch before authoring.");
            }

            document.savedName = name;
            ProcessAuthoringOperations.InitializeOwnership(document.Process);
            return document;
        }

        /// <summary>Executes a reversible individual operation or atomic batch on this process.</summary>
        public void Apply(string name, params ProcessAuthoringOperation[] operations)
        {
            ProcessAuthoringTransaction.Execute(name, operations);
        }

        /// <summary>
        /// Saves explicitly. External file changes refuse the save; failed writes roll back file contents and renames.
        /// Model Undo affects the in-memory process and can be persisted with a subsequent Save.
        /// </summary>
        public void Save()
        {
            RequireEditMode();
            diagnostics.Clear();
            RequireUnchangedFiles();
            string name = Process.Data.Name;
            bool renamed = !string.Equals(name, savedName, StringComparison.Ordinal);
            stagedFiles.Begin(knownFiles.ToDictionary(item => Directory.TrimEnd('/') + "/" + item.Key, item => item.Value, StringComparer.Ordinal));
            PefFormRecord previousForm = serializer.FormRecordOf(Process)?.Clone();

            try
            {
                if (renamed)
                {
                    StageRename(name);
                }

                Dictionary<string, byte[]> committed = null;
                if (!store.Save(Directory, Process, () => committed = stagedFiles.Commit()))
                {
                    throw new InvalidOperationException("The process was not saved. " + string.Join(" ", diagnostics));
                }

                serializer.FormRecordOf(Process)?.PreserveMissingRecords(previousForm);
                savedName = name;
                knownFiles = committed.Where(item => item.Key.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(item => Path.GetFileName(item.Key), item => item.Value, StringComparer.Ordinal);
            }
            catch
            {
                serializer.RestoreFormRecord(Process, previousForm);
                throw;
            }
            finally
            {
                stagedFiles.Discard();
            }
        }

        private void StageRename(string name)
        {
            string refusal = PefProcessFileNames.ProcessNameRefusal(name);
            if (refusal != null)
            {
                throw new InvalidOperationException(refusal);
            }

            // Use the saved YAML names even if one disappears while planning, so commit checks its expected bytes.
            var otherFiles = files.ListFileNames(Directory)
                .Where(file => !file.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)).ToArray();
            IEnumerable<string> fileNames = knownFiles.ContainsKey(savedName + MechanicsFileSuffix)
                ? knownFiles.Keys.Concat(otherFiles)
                : Enumerable.Empty<string>();
            IReadOnlyList<PefFileMove> moves = PefProcessRename.PlanOwnFiles(fileNames, savedName, name);
            var moveSources = new HashSet<string>(moves.Select(move => move.From), StringComparer.Ordinal);
            var moveTargets = new HashSet<string>(moves.Select(move => move.To), StringComparer.Ordinal);
            foreach (string backup in otherFiles.Where(file => IsRootBackupOrMetadata(name, file) && !moveSources.Contains(file)))
            {
                stagedFiles.RequireRenameTargetAvailable(Directory + "/" + backup);
            }

            foreach (string suffix in ProcessPathsAndMetadata())
            {
                string target = name + suffix;
                if (!moveTargets.Contains(target))
                {
                    stagedFiles.RequireRenameTargetAvailable(Directory + "/" + target);
                }
            }

            foreach (PefFileMove move in moves)
            {
                stagedFiles.Move(Directory + "/" + move.From, Directory + "/" + move.To);
            }
        }

        private static IEnumerable<string> ProcessPathsAndMetadata() =>
            ProcessFileSuffixes.SelectMany(suffix => new[] { suffix, suffix + ".meta" });

        private static bool IsRootBackupOrMetadata(string name, string file)
        {
            const string metadataSuffix = ".meta";
            string backup = file.EndsWith(metadataSuffix, StringComparison.OrdinalIgnoreCase)
                ? file.Substring(0, file.Length - metadataSuffix.Length)
                : file;
            return PefBackup.IsBackupOf(name + MechanicsFileSuffix, backup, out _);
        }

        private Dictionary<string, byte[]> Snapshot()
        {
            return files.ListFileNames(Directory).Where(name => name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(name => name, name => files.ReadOrNull(Directory.TrimEnd('/') + "/" + name), StringComparer.Ordinal);
        }

        private void RequireUnchangedFiles()
        {
            Dictionary<string, byte[]> current = Snapshot();
            if (current.Count != knownFiles.Count || current.Any(item => !knownFiles.TryGetValue(item.Key, out byte[] expected)
                || !AuthoringFileTransaction.Equal(item.Value, expected)))
            {
                throw new IOException("Process files changed outside this authoring document. Reopen the process before saving.");
            }
        }

        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Process authoring requires Edit Mode. Stop Play Mode before editing.");
            }
        }
    }
}
