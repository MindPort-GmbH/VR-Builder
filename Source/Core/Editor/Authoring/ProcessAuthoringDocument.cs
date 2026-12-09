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
    /// <summary>
    /// A native process and its editor store, shared by authoring tool adapters.
    /// VR Builder saves processes in the Process Exchange Format (PEF), a YAML-based file format.
    /// </summary>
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
        private readonly bool projectCheckout;
        private Dictionary<string, byte[]> knownFiles;
        private IProcess process;
        private bool allowBackupPrompt;
        private bool backupFailedOnLoad;
        private bool loadedNameMismatch;
        private string savedName;
        private IReadOnlyDictionary<string, byte[]> savedMechanics;
        private string savedLayoutRevision;

        private ProcessAuthoringDocument(string directory, IPefFileSystem files, bool projectCheckout)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Supply a process folder.", nameof(directory));
            }

            Directory = (projectCheckout ? Path.GetFullPath(directory) : directory).Replace('\\', '/').TrimEnd('/');
            this.files = files;
            this.projectCheckout = projectCheckout;
            stagedFiles = new AuthoringFileTransaction(files);
            serializer = projectCheckout ? ProcessAssetManager.EditingSerializer :
                new ProcessSerializerV5(null, null) { ResourceLocator = new PefAssetResourceLocator() };
            store = new PefProcessStore(serializer, stagedFiles,
                (title, message) => allowBackupPrompt && EditorUtility.DisplayDialog(title, message, "Yes", "No"),
                diagnostics.Add, diagnostics.Add);
        }

        /// <summary>The native process. Objects and identifiers remain stable across edits and Undo.</summary>
        public IProcess Process
        {
            get
            {
                RequireCurrentCheckout();
                return process;
            }
        }

        /// <summary>The process folder passed to the PEF file system.</summary>
        public string Directory { get; private set; }

        /// <summary>Whether this checkout has been closed or replaced.</summary>
        public bool IsCurrent { get; private set; } = true;

        internal string SavedName => savedName;
        internal bool KeepInEditor { get; set; }
        private int authoringUsers;

        /// <summary>Diagnostics from the most recent load or save.</summary>
        public IReadOnlyList<string> Diagnostics => diagnostics.AsReadOnly();

        /// <summary>An opaque revision of this checkout's live graph layout.</summary>
        public string LayoutRevision => checkoutId.ToString("N") + "." + ProcessAuthoringModel.LayoutRevision(Process);

        /// <summary>Whether the process mechanics or shared canvas layout differ from the last load or successful save.</summary>
        public bool HasUnsavedChanges
        {
            get
            {
                try
                {
                    if (savedMechanics == null || LayoutRevision != savedLayoutRevision)
                    {
                        return true;
                    }

                    var current = CaptureMechanics();
                    return current.Count != savedMechanics.Count ||
                        current.Any(file => !savedMechanics.TryGetValue(file.Key, out byte[] saved) || !file.Value.SequenceEqual(saved));
                }
                catch (Exception)
                {
                    // Computing status must not turn a successful edit into a reported failure.
                    return true;
                }
            }
        }

        internal Vector2? SavedPosition(Guid stepId) => store.SavedPosition(Process, stepId);

        /// <summary>Creates a process in memory. Call Save explicitly to persist it.</summary>
        /// <param name="directory">The process folder.</param>
        /// <param name="name">The name of the new process.</param>
        /// <param name="files">The file system to use, or null for the Unity project file system.</param>
        /// <returns>The new process checkout.</returns>
        public static ProcessAuthoringDocument Create(string directory, string name, IPefFileSystem files = null)
        {
            RequireEditMode();
            string refusal = PefProcessFileNames.ProcessNameRefusal(name);
            if (refusal != null)
            {
                throw new ArgumentException(refusal, nameof(name));
            }

            bool projectCheckout = (files == null || files is PefFileSystem) && ProcessAssetManager.IsProjectCheckoutPath(directory, name);
            if (projectCheckout && ProcessAssetManager.FindEditingCheckout(directory) != null)
            {
                throw new IOException("This process already has an open checkout.");
            }

            var document = new ProcessAuthoringDocument(directory, files ?? new PefFileSystem(), projectCheckout);
            document.knownFiles = document.Snapshot();
            if (ProcessFileSuffixes.Any(suffix => document.knownFiles.ContainsKey(name + suffix)) ||
                ProcessPathsAndMetadata().Any(suffix => document.files.Exists(document.Directory + "/" + name + suffix)) ||
                document.files.ListFileNames(document.Directory).Any(file => IsRootBackupOrMetadata(name, file)))
            {
                throw new IOException("A process file with this name already exists. Open the existing process or choose another name.");
            }

            document.process = EntityFactory.CreateProcess(name);
            document.savedName = name;
            ProcessAuthoringOperations.InitializeOwnership(document.Process);
            if (projectCheckout)
            {
                ProcessAssetManager.RegisterEditingCheckout(document);
            }

            document.authoringUsers++;
            return document;
        }

        /// <summary>Loads the root, parts, layout and user files through the existing PEF editor store.</summary>
        /// <param name="directory">The process folder.</param>
        /// <param name="name">The name of the process to load.</param>
        /// <param name="files">The file system to use, or null for the Unity project file system.</param>
        /// <returns>The loaded process checkout.</returns>
        public static ProcessAuthoringDocument Open(string directory, string name, IPefFileSystem files = null)
        {
            RequireEditMode();
            bool projectCheckout = (files == null || files is PefFileSystem) && ProcessAssetManager.IsProjectCheckoutPath(directory, name);
            ProcessAuthoringDocument document = projectCheckout ? ProcessAssetManager.FindEditingCheckout(directory) : null;
            if (document == null)
            {
                document = new ProcessAuthoringDocument(directory, files ?? new PefFileSystem(), projectCheckout);
                document.Load(name, allowFallback: false);
                if (document.process == null)
                {
                    throw new InvalidOperationException("The process could not be loaded. " + string.Join(" ", document.diagnostics));
                }
            }

            if (document.loadedNameMismatch || !string.Equals(document.savedName, name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The loaded process name differs from its mechanics filename. Resolve the filename/name mismatch before authoring.");
            }

            if (projectCheckout)
            {
                ProcessAssetManager.RegisterEditingCheckout(document);
            }

            document.authoringUsers++;
            return document;
        }

        internal static ProcessAuthoringDocument TryOpenForEditing(string directory, string name)
        {
            var document = new ProcessAuthoringDocument(directory, new PefFileSystem(), projectCheckout: true);
            document.Load(name, allowFallback: true);
            return document.process == null ? null : document;
        }

        private void Load(string name, bool allowFallback)
        {
            knownFiles = Snapshot();
            PefLoadOutcome loaded = store.TryLoad(Directory, name);
            RequireUnchangedFiles();
            backupFailedOnLoad = loaded.BackupFailed;
            try
            {
                stagedFiles.Commit();
            }
            catch (Exception exception) when (allowFallback &&
                (exception is IOException || exception is UnauthorizedAccessException || exception is AggregateException))
            {
                diagnostics.Add(exception.Message);
                backupFailedOnLoad = true;
            }

            process = loaded.Process;
            if (process == null && allowFallback)
            {
                process = ProcessAssetManager.LoadEditingFallback(name, Directory);
            }

            if (process != null)
            {
                if (backupFailedOnLoad)
                {
                    store.AdoptFallback(Directory, process, backupFailed: true);
                }

                savedName = name;
                loadedNameMismatch = !string.Equals(process.Data.Name, name, StringComparison.Ordinal);
                if (loadedNameMismatch)
                {
                    diagnostics.Add("The loaded process name differs from its mechanics filename. Resolve the filename/name mismatch before saving.");
                }

                ProcessAuthoringOperations.InitializeOwnership(process);
                RecordSavedState();
            }
        }

        /// <summary>Releases an authoring checkout when the Process Editor does not own it.</summary>
        public void Close()
        {
            if (authoringUsers > 0)
            {
                authoringUsers--;
            }

            ReleaseIfUnused();
        }

        internal void ReleaseIfUnused()
        {
            if (!KeepInEditor && authoringUsers == 0)
            {
                Invalidate();
                if (projectCheckout)
                {
                    ProcessAssetManager.ReleaseEditingCheckout(this);
                }
            }
        }

        /// <summary>Raised after this checkout becomes unavailable to its authoring sessions.</summary>
        public event Action<ProcessAuthoringDocument> Invalidated;

        internal void Invalidate()
        {
            if (!IsCurrent)
            {
                return;
            }

            IsCurrent = false;
            Invalidated?.Invoke(this);
        }

        private void RequireCurrentCheckout()
        {
            if (!IsCurrent)
            {
                throw new InvalidOperationException("This process checkout has been closed or replaced. Open the process again.");
            }
        }

        /// <summary>Executes a reversible individual operation or atomic batch on this process.</summary>
        /// <param name="name">The name used for the Undo action.</param>
        /// <param name="operations">The operations to execute as one batch.</param>
        public void Apply(string name, params ProcessAuthoringOperation[] operations)
        {
            RequireCurrentCheckout();
            ProcessAuthoringTransaction.Execute(name, operations);
        }

        /// <summary>Applies an AI batch to the process displayed in the Process Editor.</summary>
        /// <param name="name">The name used for the Undo action; a default is used when empty.</param>
        /// <param name="createOperations">Creates the operations after the displayed checkout is verified.</param>
        public void ApplyFromAuthoringSession(string name, Func<ProcessAuthoringOperation[]> createOperations)
        {
            RequireEditMode();
            RequireDisplayedCheckout();
            ProcessAuthoringOperation[] operations = createOperations();
            RequireDisplayedCheckout();
            string processName = Process.Data.Name;
            string undoName = string.IsNullOrWhiteSpace(name) ? "Author VR Builder process" : name;
            ProcessAuthoringTransaction.Execute($"{undoName} · {processName}", operations, this);
        }

        private void RequireDisplayedCheckout()
        {
            RequireCurrentCheckout();
            if (!GlobalEditorHandler.IsProcessDisplayed(Process))
            {
                throw new InvalidOperationException($"Process '{Process.Data.Name}' is not displayed in the Process Editor. Ask which scene to open, then display this process and retry the batch.");
            }
        }

        /// <summary>
        /// Saves explicitly. External file changes refuse the save; failed writes roll back file contents and renames.
        /// Model Undo affects the in-memory process and can be persisted with a subsequent Save.
        /// </summary>
        public void Save()
        {
            RequireEditMode();
            RequireCurrentCheckout();
            if (projectCheckout)
            {
                ProcessAssetManager.SaveEditingCheckout(this, editor: false, overwrite: false);
            }
            else
            {
                SaveContents(editor: false, overwrite: false);
            }
        }

        internal void SaveContents(bool editor, bool overwrite)
        {
            RequireCurrentCheckout();
            diagnostics.Clear();
            if (!overwrite)
            {
                RequireUnchangedFiles();
            }

            Dictionary<string, byte[]> baseline = overwrite ? Snapshot() : knownFiles;
            string name = Process.Data.Name;
            bool renamed = !string.Equals(name, savedName, StringComparison.Ordinal);
            stagedFiles.Begin(baseline.ToDictionary(item => Directory + "/" + item.Key, item => item.Value, StringComparer.Ordinal));
            PefFormRecord previousForm = serializer.FormRecordOf(Process)?.Clone();
            allowBackupPrompt = editor;

            try
            {
                if (renamed)
                {
                    StageRename(name, baseline);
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
                allowBackupPrompt = false;
                stagedFiles.Discard();
            }

            RecordSavedState();
        }

        private void RecordSavedState()
        {
            try
            {
                savedLayoutRevision = LayoutRevision;
                savedMechanics = CaptureMechanics();
            }
            catch (Exception)
            {
                savedMechanics = null;
            }
        }

        private IReadOnlyDictionary<string, byte[]> CaptureMechanics()
        {
            // Compare mechanics without serialization callbacks or changing the checkout's form record.
            PefMappingExport export = PefProcessMapper.ToDocument(Process, ProcessSerializerV5.GetDefaultRegistry(),
                serializer.ResourceLocator, serializer.FormRecordOf(Process)?.Clone());
            return PefProcessWriter.Write(export.Document, export.Form, Process.Data.Name + MechanicsFileSuffix).Files;
        }

        internal void RebaseDirectory(string directory)
        {
            Directory = directory;
            if (backupFailedOnLoad)
            {
                store.AdoptFallback(Directory, Process, backupFailed: true);
            }
        }

        internal Dictionary<string, byte[]> SavedFileDigests() => knownFiles
            .Where(item => !PefProcessFileNames.IsBackupFileName(item.Key))
            .ToDictionary(item => Directory + "/" + item.Key, item => PefExternalChange.DigestOf(item.Key, _ => item.Value));

        private void StageRename(string name, Dictionary<string, byte[]> baseline)
        {
            string refusal = PefProcessFileNames.ProcessNameRefusal(name);
            if (refusal != null)
            {
                throw new InvalidOperationException(refusal);
            }

            // Use the saved YAML names even if one disappears while planning, so commit checks its expected bytes.
            var otherFiles = files.ListFileNames(Directory)
                .Where(file => !file.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)).ToArray();
            IEnumerable<string> fileNames = baseline.ContainsKey(savedName + MechanicsFileSuffix)
                ? baseline.Keys.Concat(otherFiles)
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

        internal void RequireUnchangedFiles()
        {
            Dictionary<string, byte[]> current = Snapshot();
            if (current.Count != knownFiles.Count || current.Any(item => !knownFiles.TryGetValue(item.Key, out byte[] expected)
                || !AuthoringFileTransaction.Equal(item.Value, expected)))
            {
                throw new IOException("Process files changed outside this authoring document. Reopen the process before saving.");
            }
        }

        internal void RequireMatchingLoadName()
        {
            if (loadedNameMismatch)
            {
                throw new InvalidOperationException("The loaded process name differs from its mechanics filename. Resolve the filename/name mismatch before saving.");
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
