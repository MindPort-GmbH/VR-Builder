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
        private const double CellSpacing = 300.0;

        private readonly IProcessSerializer serializer;
        private readonly IPefFileSystem files;
        private readonly Func<string, string, bool> confirmSave;
        private readonly Action<string> warn;
        private readonly Action<string> error;

        private readonly ConditionalWeakTable<IProcess, ProcessState> states = new ConditionalWeakTable<IProcess, ProcessState>();
        private bool backupFailed;
        private bool backupConfirmed;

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
        /// </summary>
        public PefLoadOutcome TryLoad(string directory, string processName, bool writeBackups = true)
        {
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            if (processName == null) throw new ArgumentNullException(nameof(processName));

            backupFailed = false;
            backupConfirmed = false;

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
                    backupFailed = true;
                }

                return new PefLoadOutcome(null, true, backupFailed);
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

                return new PefLoadOutcome(null, true, backupFailed);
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
                return new PefLoadOutcome(null, true, backupFailed);
            }

            PefLayoutReadResult layout = ReadLayout(directory, layoutName, read);
            PefUserReadResult user = ReadUser(directory, userName, read);
            foreach (PefDiagnostic diagnostic in layout.Diagnostics)
            {
                Report(new[] { diagnostic.ToString() }, diagnostic.IsError);
            }

            foreach (PefMessage message in user.Messages)
            {
                Report(new[] { message.ToString() }, false);
            }

            PefFormRecord form = read.FormRecord ?? pef.FormRecordOf(process);
            Dictionary<Guid, PefLayoutCell> cells = new Dictionary<Guid, PefLayoutCell>(layout.Cells);
            ApplyPositions(process, read, form, layout.Cells, user.State, cells);

            ProcessState state = GetOrCreate(process);
            state.Cells = cells;
            state.UserState = user.State;

            return new PefLoadOutcome(process, true, backupFailed);
        }

        /// <summary>
        /// Carries a failed backup from a JSON fallback into this store, so the fallback's save is refused until confirmed.
        /// </summary>
        public void AdoptFallback(IProcess process, bool backupFailed)
        {
            if (process == null) throw new ArgumentNullException(nameof(process));
            if (backupFailed)
            {
                this.backupFailed = true;
                backupConfirmed = false;
            }

            GetOrCreate(process);
        }

        /// <summary>
        /// Writes the layout and user files, the parts and finally the root. A failed layout write or a non-finite step position
        /// refuses the whole save before the root is touched. Empty parts are deleted after the root has been written.
        /// </summary>
        public bool Save(string directory, IProcess process)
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

            if (!PositionsAreFinite(process))
            {
                error("The process was not saved because a step has a position that is not a finite number.");
                return false;
            }

            if (backupFailed && !backupConfirmed)
            {
                bool allowed = confirmSave("Save without a backup", "A backup of a mechanics file could not be written. Save anyway?");
                if (!allowed)
                {
                    error("The process was not saved because saving without a backup was not confirmed.");
                    return false;
                }

                backupConfirmed = true;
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
            Dictionary<Guid, PefLayoutCell> cells = new Dictionary<Guid, PefLayoutCell>(state.Cells);
            if (cells.Count == 0)
            {
                cells = CellsFromProcess(process, written.Form, cells);
            }

            byte[] layoutBytes;
            try
            {
                layoutBytes = PefLayoutFile.Write(written.Document, written.Form, cells);
            }
            catch (Exception exception)
            {
                error(name + LayoutSuffix + " was not written: " + exception.Message);
                return false;
            }

            if (!TryWrite(directory, name + LayoutSuffix, layoutBytes))
            {
                return false;
            }

            byte[] userBytes;
            try
            {
                userBytes = PefUserFile.Write(state.UserState);
            }
            catch (Exception exception)
            {
                error(name + UserSuffix + " was not written: " + exception.Message);
                return false;
            }

            if (!TryWrite(directory, name + UserSuffix, userBytes))
            {
                return false;
            }

            var writtenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> pair in written.Written.Files)
            {
                if (string.Equals(pair.Key, rootName, StringComparison.Ordinal))
                {
                    continue;
                }

                writtenNames.Add(pair.Key);
                if (!TryWrite(directory, pair.Key, pair.Value))
                {
                    return false;
                }
            }

            if (!TryWrite(directory, rootName, written.Written.Files[rootName]))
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
                        error(part.FileName + " was not deleted: " + exception.Message);
                        return false;
                    }
                }
            }

            return true;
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

        private void ApplyPositions(IProcess process, PefReadResult read, PefFormRecord form,
            IReadOnlyDictionary<Guid, PefLayoutCell> layoutCells, PefUserState userState, Dictionary<Guid, PefLayoutCell> cells)
        {
            Dictionary<Guid, PefLayoutChapter> chapters = PefLayoutScope.Of(read.Document)
                .ToDictionary(chapter => chapter.Chapter, chapter => chapter);

            foreach (IChapter runtimeChapter in process.Data.Chapters.Where(chapter => chapter != null))
            {
                List<IStep> steps = runtimeChapter?.Data?.Steps?.Where(step => step != null).ToList() ?? new List<IStep>();
                if (steps.Count == 0)
                {
                    continue;
                }

                Guid start = Guid.Empty;
                if (chapters.TryGetValue(runtimeChapter.Id, out PefLayoutChapter placed) && placed.Start.HasValue)
                {
                    start = placed.Start.Value;
                }
                else
                {
                    start = StartStepOf(runtimeChapter, steps);
                }

                var stepIds = new HashSet<Guid>(steps.Select(step => step.Id));
                var needsCellPosition = new HashSet<Guid>();
                Vector2 origin = UserOrigin(start, userState);

                foreach (IStep step in steps)
                {
                    Guid guid = step.Id;
                    if (layoutCells.TryGetValue(guid, out PefLayoutCell cell))
                    {
                        SetPosition(step, new Vector2(
                            origin.x + (float)(cell.X * CellSpacing),
                            origin.y - (float)(cell.Y * CellSpacing)));
                    }
                    else if (userState.Steps.TryGetValue(guid, out PefUserPoint point))
                    {
                        if (Usable(point, origin))
                        {
                            SetPosition(step, new Vector2((float)point.X, (float)point.Y));
                        }
                        else
                        {
                            warn("The position of step " + guid.ToString("D") + " is outside the canvas; it is ignored.");
                        }
                    }

                    if (!layoutCells.ContainsKey(guid) && !NeedsUserPosition(guid, userState, origin))
                    {
                        needsCellPosition.Add(guid);
                    }
                }

                var positions = new List<PefLayoutPosition>();
                var fixedCells = new List<KeyValuePair<Guid, PefLayoutCell>>();
                foreach (IStep step in steps)
                {
                    Guid guid = step.Id;
                    if (guid == start)
                    {
                        positions.Add(new PefLayoutPosition(guid, KeyOf(form, guid), PositionOf(step).x, PositionOf(step).y));
                    }
                    else if (layoutCells.TryGetValue(guid, out PefLayoutCell cell))
                    {
                        fixedCells.Add(new KeyValuePair<Guid, PefLayoutCell>(guid, cell));
                    }
                    else
                    {
                        Vector2 position = PositionOf(step);
                        positions.Add(new PefLayoutPosition(guid, KeyOf(form, guid), position.x, position.y));
                    }
                }

                if (!positions.Any(position => position.Step == start))
                {
                    continue;
                }

                try
                {
                    foreach (KeyValuePair<Guid, PefLayoutCell> pair in PefLayoutCells.FromPositions(positions, start, CellSpacing, fixedCells))
                    {
                        cells[pair.Key] = pair.Value;
                        if (needsCellPosition.Contains(pair.Key))
                        {
                            IStep arranged = steps.FirstOrDefault(step => step.Id == pair.Key);
                            if (arranged != null)
                            {
                                SetPosition(arranged, new Vector2(
                                    origin.x + (float)(pair.Value.X * CellSpacing),
                                    origin.y - (float)(pair.Value.Y * CellSpacing)));
                            }
                        }
                    }
                }
                catch (Exception exception)
                {
                    warn(LayoutNameOf(process, form) + " could not be laid out: " + exception.Message);
                }

                // Keep every hand-written cell, including steps that no longer have a runtime counterpart.
                foreach (KeyValuePair<Guid, PefLayoutCell> pair in layoutCells.Where(pair => stepIds.Contains(pair.Key)))
                {
                    cells[pair.Key] = pair.Value;
                }
            }
        }

        private static Vector2 UserOrigin(Guid start, PefUserState userState)
        {
            if (userState.Steps.TryGetValue(start, out PefUserPoint point) && Usable(point, Vector2.zero))
            {
                return new Vector2((float)point.X, (float)point.Y);
            }

            if (userState.Steps.ContainsKey(start))
            {
                // Reported with the other steps below when the start step is visited.
                return Vector2.zero;
            }

            return Vector2.zero;
        }

        private static bool NeedsUserPosition(Guid guid, PefUserState userState, Vector2 origin)
        {
            return userState.Steps.TryGetValue(guid, out PefUserPoint point) && Usable(point, origin);
        }

        private static bool Usable(PefUserPoint point, Vector2 origin)
        {
            if (double.IsNaN(point.X) || double.IsNaN(point.Y) || double.IsInfinity(point.X) || double.IsInfinity(point.Y))
            {
                return false;
            }

            float x = (float)point.X;
            float y = (float)point.Y;
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y))
            {
                return false;
            }

            double limit = PefLayoutCells.MaxCellOffset * CellSpacing;
            return Math.Abs(point.X) <= limit && Math.Abs(point.Y) <= limit
                && Math.Abs(point.X - origin.x) <= limit && Math.Abs(point.Y - origin.y) <= limit;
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

        private static string KeyOf(PefFormRecord form, Guid guid)
        {
            return PefLayoutKeys.KeyOf(form, guid, out _);
        }

        private static Guid StartStepOf(IChapter chapter, List<IStep> steps)
        {
            IStep firstStep = chapter.Data?.FirstStep;
            if (firstStep != null && steps.Any(step => step.Id == firstStep.Id))
            {
                return firstStep.Id;
            }

            return steps[0].Id;
        }

        private static string LayoutNameOf(IProcess process, PefFormRecord form)
        {
            return ProcessNameOf(process, string.Empty) + LayoutSuffix;
        }

        private static bool PositionsAreFinite(IProcess process)
        {
            foreach (IChapter chapter in process.Data.Chapters.Where(chapter => chapter != null))
            {
                foreach (IStep step in chapter?.Data?.Steps?.Where(step => step != null) ?? Enumerable.Empty<IStep>())
                {
                    Vector2 position = PositionOf(step);
                    if (float.IsNaN(position.x) || float.IsNaN(position.y) || float.IsInfinity(position.x) || float.IsInfinity(position.y))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private Dictionary<Guid, PefLayoutCell> CellsFromProcess(IProcess process, PefFormRecord form, Dictionary<Guid, PefLayoutCell> cells)
        {
            foreach (IChapter chapter in process.Data.Chapters.Where(item => item != null))
            {
                List<IStep> steps = chapter?.Data?.Steps?.Where(step => step != null).ToList() ?? new List<IStep>();
                if (steps.Count == 0)
                {
                    continue;
                }

                Guid start = StartStepOf(chapter, steps);
                var positions = steps.Select(step => new PefLayoutPosition(
                    step.Id, KeyOf(form, step.Id), PositionOf(step).x, PositionOf(step).y)).ToList();
                try
                {
                    foreach (KeyValuePair<Guid, PefLayoutCell> pair in PefLayoutCells.FromPositions(positions, start, CellSpacing))
                    {
                        cells[pair.Key] = pair.Value;
                    }
                }
                catch (Exception exception)
                {
                    warn(LayoutNameOf(process, form) + " could not be laid out: " + exception.Message);
                }
            }

            return cells;
        }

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
                    backupFailed = true;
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
                    backupFailed = true;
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
            backupFailed = true;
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

        private bool TryWrite(string directory, string fileName, byte[] bytes)
        {
            try
            {
                files.Write(Combine(directory, fileName), bytes);
                return true;
            }
            catch (Exception exception)
            {
                error(fileName + " was not written: " + exception.Message);
                return false;
            }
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

        private sealed class ProcessState
        {
            public Dictionary<Guid, PefLayoutCell> Cells { get; set; } = new Dictionary<Guid, PefLayoutCell>();

            public PefUserState UserState { get; set; } = new PefUserState();
        }

        #endregion
    }
}
