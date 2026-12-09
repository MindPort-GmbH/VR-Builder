// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.UI.GraphView.Windows;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Applies an Edit Mode authoring request atomically with one Unity Undo entry.</summary>
    [InitializeOnLoad]
    public static class ProcessAuthoringTransaction
    {
        private sealed class TransactionState : ScriptableObject
        {
            public bool Applied;
        }

        private sealed class Entry
        {
            public TransactionState State;
            public ProcessAuthoringOperation[] Operations;
            public bool Applied;
            public ProcessAuthoringDocument Document;
        }

        private static readonly List<Entry> entries = new List<Entry>();
        private static bool executing;

        static ProcessAuthoringTransaction()
        {
            Undo.undoRedoPerformed += HandleUndoRedo;
        }

        /// <summary>
        /// Applies one operation or a batch. A failure compensates attempted model operations and
        /// reverts scene records in this request, then rethrows with the failing operation's description.
        /// </summary>
        /// <param name="name">The Unity Undo entry name.</param>
        /// <param name="operations">The operations to apply in order.</param>
        public static void Execute(string name, IEnumerable<ProcessAuthoringOperation> operations)
        {
            Execute(name, operations, null);
        }

        internal static void Execute(string name, IEnumerable<ProcessAuthoringOperation> operations, ProcessAuthoringDocument document)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Process authoring requires Edit Mode. Stop Play Mode before editing.");
            }

            if (executing)
            {
                throw new InvalidOperationException("Nested authoring transactions are not supported. Submit one combined batch.");
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Supply a name for the authoring request.", nameof(name));
            }

            ProcessAuthoringOperation[] requested;
            executing = true;
            try
            {
                requested = operations?.ToArray() ?? throw new ArgumentNullException(nameof(operations));
            }
            finally
            {
                executing = false;
            }
            if (requested.Length == 0 || requested.Any(operation => operation == null))
            {
                throw new ArgumentException("Supply at least one operation, with no null entries.", nameof(operations));
            }

            executing = true;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(name);
            TransactionState state = ScriptableObject.CreateInstance<TransactionState>();
            state.hideFlags = HideFlags.HideAndDontSave;
            state.name = name;
            int attempted = -1;

            try
            {
                for (int index = 0; index < requested.Length; index++)
                {
                    attempted = index;
                    requested[index].Apply();
                }

                // Scene creation can flush Unity's recording. Record the model marker after those records.
                Undo.RegisterCompleteObjectUndo(state, name);
                state.Applied = true;
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                entries.Add(new Entry { State = state, Operations = requested, Applied = true, Document = document });
            }
            catch (Exception failure)
            {
                var failures = new List<Exception> { failure };
                for (int index = attempted; index >= 0; index--)
                {
                    if (requested[index].IsSceneOperation)
                    {
                        continue;
                    }

                    try
                    {
                        requested[index].Undo();
                    }
                    catch (Exception rollbackFailure)
                    {
                        failures.Add(rollbackFailure);
                    }
                }

                try
                {
                    Undo.FlushUndoRecordObjects();
                    Undo.RevertAllDownToGroup(group);
                }
                catch (Exception rollbackFailure)
                {
                    failures.Add(rollbackFailure);
                }

                UnityEngine.Object.DestroyImmediate(state);
                string description = attempted < 0 ? name : requested[attempted].Description;
                if (failures.Count > 1)
                {
                    throw new AggregateException("Authoring failed and rollback was incomplete for '" + description + "'. Inspect the reported errors before continuing.", failures);
                }

                throw new InvalidOperationException("Authoring failed for '" + description + "'. The request was rolled back. " + failure.Message, failure);
            }
            finally
            {
                Undo.IncrementCurrentGroup();
                executing = false;
            }

            RefreshGraphs(requested);
        }

        private static void HandleUndoRedo()
        {
            if (executing)
            {
                return;
            }

            // Unity restores scene objects first. Replay only model deltas after that restoration.
            var replayed = new List<ProcessAuthoringOperation>();
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                Entry entry = entries[index];
                if (entry.State != null && entry.Applied && !entry.State.Applied)
                {
                    if (Replay(entry, false))
                    {
                        replayed.AddRange(entry.Operations);
                    }
                }
            }

            foreach (Entry entry in entries)
            {
                if (entry.State != null && !entry.Applied && entry.State.Applied)
                {
                    if (Replay(entry, true))
                    {
                        replayed.AddRange(entry.Operations);
                    }
                }
            }

            RefreshGraphs(replayed);
        }

        private static void RefreshGraphs(IEnumerable<ProcessAuthoringOperation> operations)
        {
            IEntity[] scopes = operations.Select(operation => operation.GraphScope).Where(scope => scope != null).Distinct().ToArray();
            if (scopes.Length == 0)
            {
                return;
            }

            try
            {
                ProcessGraphViewWindow.RefreshAuthoringStructure(scopes);
            }
            catch (Exception exception)
            {
                // A view error cannot roll back an edit that has already committed.
                UnityEngine.Debug.LogException(exception);
            }
        }

        private static bool Replay(Entry entry, bool apply)
        {
            string action = apply ? "Redo" : "Undo";
            if (entry.Document != null && !entry.Document.IsCurrent)
            {
                // Unity has already replayed the scene records. The discarded process instance is no longer editable.
                entry.Applied = apply;
                UnityEngine.Debug.Log($"VR Builder {action}: {entry.State.name}. The process checkout is closed, so its process changes were skipped.");
                return false;
            }

            executing = true;
            try
            {
                IEnumerable<ProcessAuthoringOperation> operations = apply
                    ? entry.Operations : entry.Operations.Reverse();
                foreach (ProcessAuthoringOperation operation in operations.Where(operation => !operation.IsSceneOperation))
                {
                    if (apply)
                    {
                        operation.Apply();
                    }
                    else
                    {
                        operation.Undo();
                    }
                }

                entry.Applied = apply;
                if (entry.Document != null && !GlobalEditorHandler.IsProcessDisplayed(entry.Document.Process))
                {
                    UnityEngine.Debug.Log($"VR Builder {action}: {entry.State.name}");
                }

                return true;
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogError("Process authoring Undo/Redo failed. Inspect the process before saving. " + exception);
                return false;
            }
            finally
            {
                executing = false;
            }
        }
    }
}
