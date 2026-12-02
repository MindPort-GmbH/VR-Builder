// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Entities.Factories;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>A native process and its PEF editor store, shared by authoring tool adapters.</summary>
    public sealed class ProcessAuthoringDocument
    {
        private readonly IPefFileSystem files;
        private readonly AuthoringFileTransaction stagedFiles;
        private readonly PefProcessStore store;
        private readonly ProcessSerializerV5 serializer;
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
            if (document.files.Exists(document.Directory + "/" + name + ".mech.yaml"))
            {
                throw new IOException("A process with this name already exists. Open it or choose another name.");
            }

            document.Process = EntityFactory.CreateProcess(name);
            document.savedName = name;
            ProcessAuthoringOperations.InitializeOwnership(document.Process);
            document.knownFiles = document.Snapshot();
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
        /// Saves explicitly. External file changes refuse the save; failed writes restore previous bytes.
        /// Model Undo affects the in-memory process and can be persisted with a subsequent Save.
        /// </summary>
        public void Save()
        {
            RequireEditMode();
            diagnostics.Clear();
            RequireUnchangedFiles();
            string name = Process.Data.Name;
            bool renamed = !string.Equals(name, savedName, StringComparison.Ordinal);
            if (renamed && new[] { ".mech.yaml", ".layout.yaml", ".user.yaml" }.Any(suffix => knownFiles.ContainsKey(name + suffix)))
            {
                throw new IOException("Renaming would overwrite an existing process file. Choose an unused process name.");
            }

            stagedFiles.Begin(knownFiles.ToDictionary(item => Directory.TrimEnd('/') + "/" + item.Key, item => item.Value, StringComparer.Ordinal));
            PefFormRecord previousForm = serializer.FormRecordOf(Process)?.Clone();

            try
            {
                if (!store.Save(Directory, Process))
                {
                    throw new InvalidOperationException("The process was not saved. " + string.Join(" ", diagnostics));
                }

                if (renamed)
                {
                    foreach (string suffix in new[] { ".mech.yaml", ".layout.yaml", ".user.yaml" })
                    {
                        stagedFiles.Delete(Directory.TrimEnd('/') + "/" + savedName + suffix);
                    }
                }

                Dictionary<string, byte[]> committed = stagedFiles.Commit();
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
