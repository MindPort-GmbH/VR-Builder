// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System.Collections.Generic;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// Minimal file operations used by the pef editor store and rename logic.
    /// Paths are relative to the Unity project root and use forward slashes,
    /// for example <c>Proc/Gym/Gym.mech.yaml</c>; <c>directory</c> is <c>Proc/Gym</c>.
    /// Implementations expose only data operations, no Unity API.
    /// </summary>
    public interface IPefFileSystem
    {
        /// <summary>
        /// Returns the bytes at <paramref name="path"/>, or null when no file is there.
        /// Any other I/O failure is thrown to the caller.
        /// </summary>
        byte[] ReadOrNull(string path);

        /// <summary>
        /// Writes <paramref name="data"/> to <paramref name="path"/>, replacing an existing file.
        /// </summary>
        void Write(string path, byte[] data);

        /// <summary>
        /// Writes <paramref name="data"/> only if <paramref name="path"/> does not exist yet.
        /// Returns false when the file already exists (nothing is overwritten); I/O failures are thrown.
        /// </summary>
        bool CreateNew(string path, byte[] data);

        /// <summary>
        /// Returns the plain file names directly inside <paramref name="directory"/>.
        /// Subdirectory names and nested files are not included.
        /// </summary>
        IEnumerable<string> ListFileNames(string directory);

        /// <summary>
        /// Deletes the file at <paramref name="path"/> if it exists.
        /// </summary>
        void Delete(string path);

        /// <summary>
        /// Returns true when a file exists at <paramref name="path"/>.
        /// </summary>
        bool Exists(string path);

        /// <summary>
        /// Moves the file at <paramref name="source"/> to <paramref name="target"/>.
        /// Throws when the source is missing or the target already exists.
        /// </summary>
        void Move(string source, string target);
    }
}
