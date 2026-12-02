// Copyright (c) 2026 MindPort GmbH

using System;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>A reversible process edit, or a scene edit recorded through Unity Undo.</summary>
    public sealed class ProcessAuthoringOperation
    {
        private readonly Action apply;
        private readonly Action undo;

        /// <summary>
        /// Creates a model operation. Undo must compensate even when apply fails partway.
        /// Both callbacks must retain the original native objects and their identifiers.
        /// </summary>
        public ProcessAuthoringOperation(string description, Action apply, Action undo)
        {
            Description = description ?? throw new ArgumentNullException(nameof(description));
            this.apply = apply ?? throw new ArgumentNullException(nameof(apply));
            this.undo = undo ?? throw new ArgumentNullException(nameof(undo));
        }

        /// <summary>The operation's readable description.</summary>
        public string Description { get; }

        internal bool IsSceneOperation { get; private set; }

        /// <summary>
        /// Creates a scene operation whose callback records every mutation through Unity Undo.
        /// Unity restores those objects during Undo, Redo and transaction rollback.
        /// </summary>
        public static ProcessAuthoringOperation Scene(string description, Action apply)
        {
            return new ProcessAuthoringOperation(description, apply, () => { }) { IsSceneOperation = true };
        }

        internal void Apply() => apply();
        internal void Undo() => undo();
    }
}
