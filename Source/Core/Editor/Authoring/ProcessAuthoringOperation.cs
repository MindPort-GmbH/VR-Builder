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
            : this(description, apply, undo, null)
        {
        }

        /// <summary>
        /// Creates a model operation that refreshes the graph containing the affected entity after commit.
        /// Supply the containing chapter for edits that detach or replace the affected entity.
        /// </summary>
        public ProcessAuthoringOperation(string description, Action apply, Action undo, IEntity graphScope)
        {
            Description = description ?? throw new ArgumentNullException(nameof(description));
            this.apply = apply ?? throw new ArgumentNullException(nameof(apply));
            this.undo = undo ?? throw new ArgumentNullException(nameof(undo));
            GraphScope = graphScope;
        }

        /// <summary>The operation's readable description.</summary>
        public string Description { get; }

        internal bool IsSceneOperation { get; private set; }

        internal IEntity GraphScope { get; }

        /// <summary>
        /// Creates a scene operation whose callback records every mutation through Unity Undo.
        /// Unity restores those objects during Undo, Redo and transaction rollback.
        /// </summary>
        public static ProcessAuthoringOperation Scene(string description, Action apply)
        {
            return new ProcessAuthoringOperation(description, apply, () => { }) { IsSceneOperation = true };
        }

        /// <summary>Annotates apply failures with this operation's zero-based batch index.</summary>
        public ProcessAuthoringOperation AtIndex(int index)
        {
            void ApplyWithIndex()
            {
                try
                {
                    Apply();
                }
                catch (Exception exception)
                {
                    throw new ProcessAuthoringBatchException(index, exception);
                }
            }

            return IsSceneOperation ? Scene(Description, ApplyWithIndex) :
                new ProcessAuthoringOperation(Description, ApplyWithIndex, Undo, GraphScope);
        }

        internal void Apply() => apply();
        internal void Undo() => undo();
    }

    /// <summary>Identifies the operation that failed while preparing or applying a batch.</summary>
    public sealed class ProcessAuthoringBatchException : Exception
    {
        public ProcessAuthoringBatchException(int index, Exception inner)
            : base($"Operation {index}: {inner.Message}", inner)
        {
            Index = index;
        }

        public int Index { get; }
    }
}
