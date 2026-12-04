// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// The result of a load: the process (null when the root did not load), whether a YAML root was there, and whether a
    /// required backup could not be written (which blocks the next save until the author confirms it).
    /// </summary>
    public sealed class PefLoadOutcome
    {
        internal PefLoadOutcome(IProcess process, bool rootExists, bool backupFailed)
        {
            Process = process;
            RootExists = rootExists;
            BackupFailed = backupFailed;
        }

        /// <summary>The loaded process, or null.</summary>
        public IProcess Process { get; }

        /// <summary>True when a mechanics root was present, even when it could not be read.</summary>
        public bool RootExists { get; }

        /// <summary>True when a backup that was needed could not be made.</summary>
        public bool BackupFailed { get; }
    }

    /// <summary>
    /// The editor's store of a V5 process: loads the mechanics root and its parts with diagnostics and numbered backups,
    /// joins the layout and user files to the runtime positions, and writes all files of a process back.
    /// All I/O goes through <see cref="IPefFileSystem"/>; the JSON fallback belongs to the caller.
    /// </summary>
    public sealed class PefProcessStore
    {
        private const string RootSuffix = ".mech.yaml";
        private const string LayoutSuffix = ".layout.yaml";
        private const string UserSuffix = ".user.yaml";
        internal const float GridSize = 200f;

        private readonly IProcessSerializer serializer;
        private readonly IPefFileSystem files;
        private readonly Func<string, string, bool> confirmSave;
        private readonly Action<string> warn;
        private readonly Action<string> error;

        private readonly ConditionalWeakTable<IProcess, ProcessState> states = new ConditionalWeakTable<IProcess, ProcessState>();
        // Backup flags are kept per process folder: one store serves every process, so loading or saving one process
        // must not reset or block another.
        private readonly Dictionary<string, BackupFlags> backupFlags = new Dictionary<string, BackupFlags>(StringComparer.Ordinal);

        /// <summary>
        /// Creates a store. <paramref name="confirmSave"/> is asked only when a backup failed and the author wants to save anyway.
        /// </summary>
        public PefProcessStore(IProcessSerializer serializer, IPefFileSystem files, Func<string, string, bool> confirmSave, Action<string> warn, Action<string> error)
        {
            this.serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            this.files = files ?? throw new ArgumentNullException(nameof(files));
            this.confirmSave = confirmSave ?? ((title, message) => false);
            this.warn = warn ?? (_ => { });
            this.error = error ?? (_ => { });
        }

        /// <summary>
        /// Loads <c>name.mech.yaml</c> and its parts leniently, then the layout and user files. JSON is never read here.
        /// <paramref name="readUser"/> false skips the user file, for example when a process is imported and the source's
        /// positions must not carry over.
        /// </summary>
        public PefLoadOutcome TryLoad(string directory, string processName, bool writeBackups = true, bool readUser = true)
        {
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            if (processName == null) throw new ArgumentNullException(nameof(processName));

            ResetBackupFlags(directory);

            string rootName = processName + RootSuffix;
            string layoutName = processName + LayoutSuffix;
            string userName = processName + UserSuffix;
            string rootPath = Combine(directory, rootName);

            List<string> folderNames = ListNames(directory);
            byte[] rootBytes;
            try
            {
                rootBytes = files.ReadOrNull(rootPath);
            }
            catch (Exception exception)
            {
                error(rootName + " cannot be read: " + exception.Message);
                if (writeBackups)
                {
                    MarkBackupFailed(directory);
                }

                return new PefLoadOutcome(null, true, BackupFailed(directory));
            }

            if (rootBytes == null)
            {
                return new PefLoadOutcome(null, false, false);
            }

            ProcessSerializerV5 pef = serializer as ProcessSerializerV5;
            if (pef == null)
            {
                error(rootName + " cannot be read: the serializer does not support the pef format.");
                return new PefLoadOutcome(null, true, false);
            }

            var partBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var unreadableParts = new HashSet<string>(StringComparer.Ordinal);
            Func<string, byte[]> loadPart = partName =>
            {
                try
                {
                    byte[] bytes = files.ReadOrNull(Combine(directory, partName));
                    partBytes[partName] = bytes;
                    return bytes;
                }
                catch (Exception exception)
                {
                    unreadableParts.Add(partName);
                    partBytes[partName] = null;
                    error(partName + " cannot be read: " + exception.Message);
                    return null;
                }
            };

            PefEditorRead editorRead;
            try
            {
                // The serializer instance owns the form record and builds the shared registry on demand.
                editorRead = pef.ReadForEditor(rootName, rootBytes, loadPart, pef.ResourceLocator);
            }
            catch (Exception exception)
            {
                error(rootName + " cannot be read: " + exception.Message);
                if (writeBackups)
                {
                    TryBackup(directory, rootName, rootBytes, folderNames);
                }

                return new PefLoadOutcome(null, true, BackupFailed(directory));
            }

            PefReadResult read = editorRead.Read;
            Report(read.Diagnostics.Select(diagnostic => diagnostic.ToString()), read.Diagnostics.All(diagnostic => diagnostic.IsError));
            foreach (PefMessage message in editorRead.Messages)
            {
                Report(new[] { message.ToString() }, message.Code == "Failure");
            }

            if (writeBackups)
            {
                MakeBackups(directory, rootName, rootBytes, read, partBytes, unreadableParts, folderNames);
            }

            IProcess process = editorRead.Process;
            if (process == null)
            {
                return new PefLoadOutcome(null, true, BackupFailed(directory));
            }

            PefLayoutReadResult layout = ReadLayout(directory, layoutName, read);
            PefUserReadResult user = readUser ? ReadUser(directory, userName, read) : PefUserFile.Read(null, userName, read);
            foreach (PefDiagnostic diagnostic in layout.Diagnostics)
            {
                Report(new[] { diagnostic.ToString() }, diagnostic.IsError);
            }

            foreach (PefMessage message in user.Messages)
            {
                Report(new[] { message.ToString() }, false);
            }

            ApplyPositions(process, layout);
            ApplyViews(process, user.State);

            ProcessState state = GetOrCreate(process);
            state.SavedPositions = layout.Positions;
            state.Positions = CapturePositions(process);
            state.UserState = user.State;

            return new PefLoadOutcome(process, true, BackupFailed(directory));
        }

        /// <summary>
        /// Carries a failed backup from a JSON fallback into this store, so the fallback's save is refused until confirmed.
        /// </summary>
        public void AdoptFallback(string directory, IProcess process, bool backupFailed)
        {
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            if (process == null) throw new ArgumentNullException(nameof(process));
            if (backupFailed)
            {
                MarkBackupFailed(directory);
            }

            GetOrCreate(process);
        }

        /// <summary>
        /// Forgets the backup state of the process folder <paramref name="directory"/>, for example after the folder was deleted.
        /// </summary>
        public void Forget(string directory)
        {
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            backupFlags.Remove(KeyOf(directory));
        }

        /// <summary>
        /// Writes the layout and user files, the parts and finally the root. A failed layout write or a non-finite step position
        /// refuses the whole save before the root is touched. Empty parts are deleted after the root has been written.
        /// </summary>
        public bool Save(string directory, IProcess process) => Save(directory, process, null);

        internal bool Save(string directory, IProcess process, Action commitStagedFiles)
        {
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            if (process == null) throw new ArgumentNullException(nameof(process));

            ProcessSerializerV5 pef = serializer as ProcessSerializerV5;
            if (pef == null)
            {
                error("The process was not saved: the serializer does not support the pef format.");
                return false;
            }

            string name = ProcessNameOf(process, directory);
            string rootName = name + RootSuffix;

            string nameRefusal = PefProcessFileNames.ProcessNameRefusal(name);
            if (nameRefusal != null)
            {
                error("The process was not saved: " + nameRefusal);
                return false;
            }

            if (!PositionsAreFinite(process))
            {
                error("The process was not saved because a step has a position that is not a finite number.");
                return false;
            }

            if (BackupFailed(directory) && !BackupConfirmed(directory))
            {
                bool allowed = confirmSave("Save without a backup", "A backup of a mechanics file could not be written. Save anyway?");
                if (!allowed)
                {
                    error("The process was not saved because saving without a backup was not confirmed.");
                    return false;
                }

                MarkBackupConfirmed(directory);
            }

            List<PefPart> previouslyListed = pef.FormRecordOf(process)?.Parts.ToList() ?? new List<PefPart>();

            PefEditorWrite written;
            try
            {
                written = pef.WriteForEditor(process, rootName, pef.ResourceLocator);
            }
            catch (Exception exception)
            {
                error(rootName + " was not saved: " + exception.Message);
                return false;
            }

            foreach (PefMessage message in written.Messages)
            {
                warn(message.ToString());
            }

            ProcessState state = GetOrCreate(process);
            // Layout, user, parts, then the root last: a root that is not written keeps the old process loadable.
            var writes = new List<KeyValuePair<string, byte[]>>();
            Dictionary<Guid, PefUserPoint> sharedPositions;
            var positions = CapturePositions(process);
            bool positionsEdited = positions.Any(pair => state.Positions.TryGetValue(pair.Key, out var previous) &&
                !previous.Equals(pair.Value));
            try
            {
                sharedPositions = positions.ToDictionary(pair => pair.Key, pair => new PefUserPoint(
                    PefFloatText.ToDouble(pair.Value.x), PefFloatText.ToDouble(pair.Value.y)));
                byte[] layoutBytes = PefLayoutFile.Write(written.Document, written.Form, sharedPositions);
                writes.Add(new KeyValuePair<string, byte[]>(name + LayoutSuffix, layoutBytes));
            }
            catch (Exception exception)
            {
                error(name + LayoutSuffix + " was not written: " + exception.Message);
                return false;
            }

            PefUserState userState = CaptureViews(process, state.UserState, out bool viewsEdited);
            if (!positionsEdited || viewsEdited)
            {
                try
                {
                    byte[] userBytes = PefUserFile.Write(userState);
                    writes.Add(new KeyValuePair<string, byte[]>(name + UserSuffix, userBytes));
                }
                catch (Exception exception)
                {
                    error(name + UserSuffix + " was not written: " + exception.Message);
                    return false;
                }
            }

            var writtenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> pair in written.Written.Files)
            {
                if (string.Equals(pair.Key, rootName, StringComparison.Ordinal))
                {
                    continue;
                }

                writtenNames.Add(pair.Key);
                writes.Add(pair);
            }

            writes.Add(new KeyValuePair<string, byte[]>(rootName, written.Written.Files[rootName]));

            if (!WriteAllOrRestore(directory, writes))
            {
                return false;
            }

            var keptParts = new HashSet<string>(written.Written.Parts.Select(part => part.FileName), StringComparer.Ordinal);
            foreach (PefPart part in previouslyListed.Concat(written.Written.Parts))
            {
                if (part.MayBeRemovedWhenEmpty && !keptParts.Contains(part.FileName) && !writtenNames.Contains(part.FileName))
                {
                    try
                    {
                        files.Delete(Combine(directory, part.FileName));
                    }
                    catch (Exception exception)
                    {
                        // The root is already saved and no longer lists this part, so the save stands; the file is only left behind.
                        warn(part.FileName + " was not deleted and is left on disk: " + exception.Message);
                    }
                }
            }

            commitStagedFiles?.Invoke();
            state.SavedPositions = sharedPositions;
            state.UserState = userState;
            state.Positions = positions;
            return true;
        }

        /// <summary>
        /// Writes <paramref name="writes"/> in order. When one write fails, the files already written are put back: their previous
        /// bytes are restored, or new files are deleted. Returns false after reporting the failure.
        /// </summary>
        private bool WriteAllOrRestore(string directory, List<KeyValuePair<string, byte[]>> writes)
        {
            var previous = new List<byte[]>(writes.Count);
            foreach (KeyValuePair<string, byte[]> write in writes)
            {
                try
                {
                    previous.Add(files.ReadOrNull(Combine(directory, write.Key)));
                }
                catch (Exception exception)
                {
                    error(write.Key + " was not written: " + exception.Message);
                    return false;
                }
            }

            for (int index = 0; index < writes.Count; index++)
            {
                try
                {
                    files.Write(Combine(directory, writes[index].Key), writes[index].Value);
                }
                catch (Exception exception)
                {
                    error(writes[index].Key + " was not written: " + exception.Message);
                    RestorePrevious(directory, writes, previous, index);
                    return false;
                }
            }

            return true;
        }

        private void RestorePrevious(string directory, List<KeyValuePair<string, byte[]>> writes, List<byte[]> previous, int failedIndex)
        {
            // The failed file itself is not touched: a write that threw did not change it.
            for (int index = failedIndex - 1; index >= 0; index--)
            {
                string path = Combine(directory, writes[index].Key);
                try
                {
                    if (previous[index] == null)
                    {
                        files.Delete(path);
                    }
                    else
                    {
                        files.Write(path, previous[index]);
                    }
                }
                catch (Exception exception)
                {
                    error(writes[index].Key + " could not be restored after a failed save: " + exception.Message);
                }
            }
        }

        #region Reading

        private PefLayoutReadResult ReadLayout(string directory, string fileName, PefReadResult read)
        {
            try
            {
                return PefLayoutFile.Read(files.ReadOrNull(Combine(directory, fileName)), fileName, read);
            }
            catch (Exception exception)
            {
                return PefLayoutFile.Unreadable(fileName, exception.Message);
            }
        }

        private PefUserReadResult ReadUser(string directory, string fileName, PefReadResult read)
        {
            try
            {
                return PefUserFile.Read(files.ReadOrNull(Combine(directory, fileName)), fileName, read);
            }
            catch (Exception exception)
            {
                return PefUserFile.Unreadable(fileName, exception.Message);
            }
        }

        private void ApplyPositions(IProcess process, PefLayoutReadResult layout)
        {
            foreach (IChapter chapter in PefProcessMapper.Shared.Walk(process).OfType<IChapter>())
            {
                IStep first = LayoutOriginStep(chapter);
                if (first == null)
                {
                    continue;
                }

                Vector2 origin = new Vector2(GridSize, 0);
                if (TryPosition(first.Id, out Vector2 sharedOrigin))
                {
                    origin = sharedOrigin;
                }

                var occupied = new HashSet<Vector2> { Vector2.zero, origin };
                SetPosition(first, origin);
                var unplaced = new List<IStep>();
                foreach (IStep step in chapter.Data.Steps.Where(candidate => candidate != null && candidate != first))
                {
                    Vector2 position;
                    if (TryPosition(step.Id, out position))
                    {
                        SetPosition(step, position);
                        occupied.Add(position);
                    }
                    else if (layout.Cells.TryGetValue(step.Id, out PefLayoutCell cell))
                    {
                        position = origin + new Vector2(cell.X * GridSize, -cell.Y * GridSize);
                        SetPosition(step, position);
                        occupied.Add(position);
                    }
                    else
                    {
                        unplaced.Add(step);
                    }
                }

                int column = 0;
                foreach (IStep step in unplaced)
                {
                    Vector2 position;
                    do
                    {
                        float offset = GridSize * ++column;
                        float x = origin.x + offset;
                        position = new Vector2(x == origin.x ? offset : x, origin.y);
                    }
                    while (!occupied.Add(position));

                    SetPosition(step, position);
                }
            }

            bool TryPosition(Guid id, out Vector2 position)
            {
                position = default;
                if (!layout.Positions.TryGetValue(id, out PefUserPoint point))
                {
                    return false;
                }

                position = new Vector2((float)point.X, (float)point.Y);
                if (IsFinite(position))
                {
                    return true;
                }

                warn("The shared position of step " + id.ToString("D") + " is outside the canvas; it is ignored.");
                return false;
            }
        }

        private static void ApplyViews(IProcess process, PefUserState state)
        {
            foreach (IChapter chapter in PefProcessMapper.Shared.Walk(process).OfType<IChapter>())
            {
                if (chapter.ChapterMetadata == null || !state.Chapters.TryGetValue(chapter.Id, out var view))
                {
                    continue;
                }

                var pan = view.Pan.HasValue ? new Vector2((float)view.Pan.Value.X, (float)view.Pan.Value.Y) : Vector2.zero;
                float zoom = (float)(view.Zoom ?? 1);
                if ((view.Pan.HasValue || view.Zoom.HasValue) && IsFinite(pan) && zoom > 0 && !float.IsInfinity(zoom))
                {
                    chapter.ChapterMetadata.ViewTransform = new ViewTransform(pan, new Vector3(zoom, zoom, 1));
                }
            }
        }

        private static PefUserState CaptureViews(IProcess process, PefUserState previous, out bool changed)
        {
            var state = new PefUserState();
            changed = false;
            foreach (var pair in previous.Steps)
            {
                state.Steps.Add(pair.Key, pair.Value);
            }
            foreach (var pair in previous.Chapters)
            {
                state.Chapters.Add(pair.Key, pair.Value);
            }
            foreach (IChapter chapter in PefProcessMapper.Shared.Walk(process).OfType<IChapter>())
            {
                ViewTransform transform = chapter.ChapterMetadata?.ViewTransform;
                if (transform == null)
                {
                    continue;
                }

                previous.Chapters.TryGetValue(chapter.Id, out var view);
                var pan = new PefUserPoint(transform.Position.x, transform.Position.y);
                double zoom = transform.Scale.x;
                if (view == null || !Nullable.Equals(view.Pan, pan) || view.Zoom != zoom)
                {
                    state.Chapters[chapter.Id] = new PefUserChapterView { Pan = pan, Zoom = zoom, EntryPos = view?.EntryPos };
                    changed = true;
                }
            }

            return state;
        }

        private static void SetPosition(IStep step, Vector2 position)
        {
            if (step.StepMetadata == null)
            {
                step.StepMetadata = new StepMetadata();
            }

            step.StepMetadata.Position = position;
        }

        private static Vector2 PositionOf(IStep step)
        {
            return step.StepMetadata == null ? Vector2.zero : step.StepMetadata.Position;
        }

        internal static IStep LayoutOriginStep(IChapter chapter) => LayoutOriginStep(chapter, chapter.Data.Steps);

        private static IStep LayoutOriginStep(IChapter chapter, IEnumerable<IStep> steps)
        {
            IStep first = chapter.Data.FirstStep;
            return (first == null ? null : steps.FirstOrDefault(step => step?.Id == first.Id))
                ?? steps.FirstOrDefault(step => step != null);
        }

        private static bool IsFinite(Vector2 position) =>
            !float.IsNaN(position.x) && !float.IsNaN(position.y) &&
            !float.IsInfinity(position.x) && !float.IsInfinity(position.y);

        private static bool PositionsAreFinite(IProcess process) =>
            PefProcessMapper.Shared.Walk(process).OfType<IChapter>()
                .SelectMany(chapter => chapter.Data.Steps).Where(step => step != null)
                .All(step => IsFinite(PositionOf(step)));

        private static Dictionary<Guid, Vector2> CapturePositions(IProcess process) =>
            PefProcessMapper.Shared.Walk(process).OfType<IChapter>()
                .SelectMany(chapter => chapter.Data.Steps).Where(step => step != null)
                .ToDictionary(step => step.Id, PositionOf);

        #endregion

        #region Backups

        private void MakeBackups(string directory, string rootName, byte[] rootBytes, PefReadResult read,
            Dictionary<string, byte[]> partBytes, HashSet<string> unreadableParts, List<string> folderNames)
        {
            bool rootDamaged = read.Document == null || editorHasRootProblem(read, rootName);
            if (rootDamaged)
            {
                TryBackup(directory, rootName, rootBytes, folderNames);
            }

            var listed = new List<string>();
            if (read.FormRecord != null)
            {
                listed.AddRange(read.FormRecord.Parts.Select(part => part.FileName));
            }
            else if (PefProcessFileNames.TryReadPartNames(rootBytes, out List<string> names, out _))
            {
                listed.AddRange(names);
            }

            foreach (string partName in listed.Distinct(StringComparer.Ordinal))
            {
                if (string.Equals(partName, rootName, StringComparison.Ordinal) || partName.IndexOfAny(new[] { '/', '\\' }) >= 0)
                {
                    continue;
                }

                bool damaged = read.LossyFiles.Contains(partName, StringComparer.Ordinal)
                    || read.Diagnostics.Any(diagnostic => Mentions(diagnostic.FileName, diagnostic.Message, partName))
                    || read.FormRecord != null && read.FormRecord.Parts.Any(part =>
                        string.Equals(part.FileName, partName, StringComparison.Ordinal) && part.Status != PefPartStatus.Loaded);

                byte[] bytes = partBytes.TryGetValue(partName, out byte[] loaded) ? loaded : ReadSafe(directory, partName);
                if (unreadableParts.Contains(partName))
                {
                    error(partName + " could not be backed up because it cannot be read.");
                    MarkBackupFailed(directory);
                }
                else if (damaged && bytes != null)
                {
                    TryBackup(directory, partName, bytes, folderNames);
                }
            }
        }

        private static bool editorHasRootProblem(PefReadResult read, string rootName)
        {
            return read.LossyFiles.Contains(rootName, StringComparer.Ordinal)
                || read.Diagnostics.Any(diagnostic =>
                    string.Equals(diagnostic.FileName, rootName, StringComparison.Ordinal)
                    && diagnostic.Kind != PefDiagnosticKind.PartUnreadable
                    && diagnostic.Kind != PefDiagnosticKind.DuplicatePart);
        }

        private static bool Mentions(string fileName, string message, string partName)
        {
            return string.Equals(fileName, partName, StringComparison.Ordinal)
                || (message != null && message.IndexOf(partName, StringComparison.Ordinal) >= 0);
        }

        private byte[] ReadSafe(string directory, string fileName)
        {
            try
            {
                return files.ReadOrNull(Combine(directory, fileName));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void TryBackup(string directory, string fileName, byte[] bytes, List<string> folderNames)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                PefBackupDecision decision = PefBackup.Decide(fileName, folderNames, newest =>
                {
                    byte[] newestBytes = ReadSafe(directory, newest);
                    return newestBytes != null && newestBytes.SequenceEqual(bytes);
                });

                if (decision.Action != PefBackupAction.Copy)
                {
                    return;
                }

                bool created;
                try
                {
                    created = files.CreateNew(Combine(directory, decision.NewName), bytes);
                }
                catch (Exception exception)
                {
                    error(fileName + " could not be backed up: " + exception.Message);
                    MarkBackupFailed(directory);
                    return;
                }

                if (created)
                {
                    folderNames.Add(decision.NewName);
                    warn("A backup of " + fileName + " was written as " + decision.NewName + ".");
                    return;
                }

                folderNames = ListNames(directory);
            }

            error(fileName + " could not be backed up: no free backup name was found.");
            MarkBackupFailed(directory);
        }

        private List<string> ListNames(string directory)
        {
            try
            {
                return files.ListFileNames(directory).ToList();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        #endregion

        #region Writing

        private static string KeyOf(string directory)
        {
            return directory.Replace('\\', '/').TrimEnd('/');
        }

        private bool BackupFailed(string directory)
        {
            return backupFlags.TryGetValue(KeyOf(directory), out BackupFlags flags) && flags.Failed;
        }

        private bool BackupConfirmed(string directory)
        {
            return backupFlags.TryGetValue(KeyOf(directory), out BackupFlags flags) && flags.Confirmed;
        }

        private void MarkBackupFailed(string directory)
        {
            FlagsOf(directory).Failed = true;
        }

        private void MarkBackupConfirmed(string directory)
        {
            FlagsOf(directory).Confirmed = true;
        }

        private void ResetBackupFlags(string directory)
        {
            backupFlags.Remove(KeyOf(directory));
        }

        private BackupFlags FlagsOf(string directory)
        {
            string key = KeyOf(directory);
            if (!backupFlags.TryGetValue(key, out BackupFlags flags))
            {
                flags = new BackupFlags();
                backupFlags[key] = flags;
            }

            return flags;
        }

        #endregion

        #region Helpers

        private void Report(IEnumerable<string> messages, bool asError)
        {
            foreach (string message in messages)
            {
                if (asError)
                {
                    error(message);
                }
                else
                {
                    warn(message);
                }
            }
        }

        private ProcessState GetOrCreate(IProcess process)
        {
            if (!states.TryGetValue(process, out ProcessState state))
            {
                state = new ProcessState();
                states.Add(process, state);
            }

            return state;
        }

        internal Vector2? SavedPosition(IProcess process, Guid stepId)
        {
            if (states.TryGetValue(process, out ProcessState state) &&
                state.SavedPositions.TryGetValue(stepId, out PefUserPoint saved))
            {
                var position = new Vector2((float)saved.X, (float)saved.Y);
                return IsFinite(position) ? (Vector2?)position : null;
            }

            return null;
        }

        private static string ProcessNameOf(IProcess process, string directory)
        {
            string name = process.Data == null ? null : process.Data.Name;
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }

            if (string.IsNullOrEmpty(directory))
            {
                return "process";
            }

            string[] parts = directory.TrimEnd('/', '\\').Split('/', '\\');
            return parts.Length == 0 ? "process" : parts[parts.Length - 1];
        }

        private static string Combine(string directory, string fileName)
        {
            return (directory ?? string.Empty).TrimEnd('/', '\\') + "/" + fileName;
        }

        private sealed class BackupFlags
        {
            public bool Failed { get; set; }

            public bool Confirmed { get; set; }
        }

        private sealed class ProcessState
        {
            public IReadOnlyDictionary<Guid, PefUserPoint> SavedPositions { get; set; } =
                new Dictionary<Guid, PefUserPoint>();

            public Dictionary<Guid, Vector2> Positions { get; set; } = new Dictionary<Guid, Vector2>();

            public PefUserState UserState { get; set; } = new PefUserState();
        }

        #endregion
    }
}
