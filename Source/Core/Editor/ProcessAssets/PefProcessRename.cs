// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// Plans and applies the rename of the V5-owned files of one process directory (plan 7.5, item 3):
    /// the mechanics root with its numbered backups, the layout and the user file, each with its <c>.meta</c> file when present.
    /// Parts and their backups, the JSON file and the manifest keep their names (plan W51c).
    /// All I/O goes through <see cref="IPefFileSystem"/>; no Unity API is used here.
    /// </summary>
    public sealed class PefProcessRename
    {
        private const string RootSuffix = ".mech.yaml";
        private const string LayoutSuffix = ".layout.yaml";
        private const string UserSuffix = ".user.yaml";
        private const string MetaSuffix = ".meta";
        private const string BackupPrefix = ".bak";

        private static readonly char[] PathSeparators = { '/', '\\' };

        /// <summary>
        /// Returns the moves for the V5-owned files of <paramref name="fileNames"/> when the process is renamed from
        /// <paramref name="oldName"/> to <paramref name="newName"/>. Input and result are plain names of one directory;
        /// no file is touched. Part files, part backups, JSON and the manifest are never included.
        /// </summary>
        public static IReadOnlyList<PefFileMove> PlanOwnFiles(IEnumerable<string> fileNames, string oldName, string newName)
        {
            if (fileNames == null) throw new ArgumentNullException(nameof(fileNames));
            if (string.IsNullOrEmpty(oldName)) throw new ArgumentException("The old process name is empty.", nameof(oldName));
            if (string.IsNullOrEmpty(newName)) throw new ArgumentException("The new process name is empty.", nameof(newName));

            var moves = new List<PefFileMove>();
            if (string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                return moves;
            }

            var existing = new HashSet<string>(
                fileNames.Where(name => !string.IsNullOrEmpty(name) && name.IndexOfAny(PathSeparators) < 0),
                StringComparer.Ordinal);

            string root = oldName + RootSuffix;
            var owned = new List<string>();

            AddOwned(existing, owned, moves, root, oldName, newName);
            foreach (string backup in existing.Where(name => IsBackupOf(name, root)).OrderBy(name => name, StringComparer.Ordinal))
            {
                AddOwned(existing, owned, moves, backup, oldName, newName);
            }

            AddOwned(existing, owned, moves, oldName + LayoutSuffix, oldName, newName);
            AddOwned(existing, owned, moves, oldName + UserSuffix, oldName, newName);

            // A Unity .meta file travels with the file it describes.
            foreach (string name in owned.ToList())
            {
                AddOwned(existing, owned, moves, name + MetaSuffix, oldName, newName);
            }

            return moves;
        }

        /// <summary>
        /// Applies <paramref name="moves"/> inside <paramref name="directory"/> in plan order. On the first I/O failure,
        /// every already-applied move is undone in reverse order and the failure (plus any rollback failure) is reported.
        /// Moves with an unchanged name are skipped; non-I/O exceptions are not caught.
        /// </summary>
        public static PefRenameResult ApplyInDirectory(IPefFileSystem files, string directory, IReadOnlyList<PefFileMove> moves)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            if (moves == null) throw new ArgumentNullException(nameof(moves));

            var applied = new List<PefFileMove>();
            foreach (PefFileMove move in moves)
            {
                if (move == null || string.IsNullOrEmpty(move.From) || string.IsNullOrEmpty(move.To)
                    || string.Equals(move.From, move.To, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    files.Move(PathOf(directory, move.From), PathOf(directory, move.To));
                }
                catch (Exception exception) when (IsIoFailure(exception))
                {
                    string message = $"{move.From} could not be moved to {move.To}: {exception.Message}";
                    foreach (string problem in RollBack(files, directory, applied))
                    {
                        message += " " + problem;
                    }

                    return new PefRenameResult(false, message);
                }

                applied.Add(move);
            }

            return new PefRenameResult(true, $"Renamed {applied.Count} V5 process file(s) in '{directory}'.");
        }

        private static void AddOwned(HashSet<string> existing, List<string> owned, List<PefFileMove> moves,
            string name, string oldName, string newName)
        {
            if (!existing.Contains(name))
            {
                return;
            }

            owned.Add(name);
            moves.Add(new PefFileMove(name, newName + name.Substring(oldName.Length)));
        }

        private static bool IsBackupOf(string fileName, string ownedName)
        {
            string prefix = ownedName + BackupPrefix;
            if (fileName.Length <= prefix.Length || !fileName.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            for (int i = prefix.Length; i < fileName.Length; i++)
            {
                if (!char.IsDigit(fileName[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static List<string> RollBack(IPefFileSystem files, string directory, List<PefFileMove> applied)
        {
            var problems = new List<string>();
            for (int i = applied.Count - 1; i >= 0; i--)
            {
                PefFileMove move = applied[i];
                try
                {
                    files.Move(PathOf(directory, move.To), PathOf(directory, move.From));
                }
                catch (Exception exception) when (IsIoFailure(exception))
                {
                    problems.Add($"{move.To} could not be moved back to {move.From}: {exception.Message}");
                }
            }

            return problems;
        }

        private static bool IsIoFailure(Exception exception)
        {
            return exception is IOException || exception is UnauthorizedAccessException;
        }

        private static string PathOf(string directory, string fileName)
        {
            return directory.TrimEnd(PathSeparators) + "/" + fileName;
        }
    }

    /// <summary>
    /// Outcome of applying a process rename: whether all moves (and any needed rollback) succeeded, and a human-readable report.
    /// </summary>
    public sealed class PefRenameResult
    {
        /// <summary>
        /// Creates a result with <paramref name="message"/> as its report.
        /// </summary>
        public PefRenameResult(bool succeeded, string message)
        {
            Succeeded = succeeded;
            Message = message ?? string.Empty;
        }

        /// <summary>
        /// True when every planned move was applied.
        /// </summary>
        public bool Succeeded { get; }

        /// <summary>
        /// Names the failing file on failure, and any file that could not be moved back.
        /// </summary>
        public string Message { get; }
    }
}
