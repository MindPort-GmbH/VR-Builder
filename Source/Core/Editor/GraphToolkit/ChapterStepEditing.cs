using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Editor.UndoRedo;
using VRBuilder.Core.Entities.Factories;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Implements explicit standard Step creation and removal for the process editor.
    /// </summary>
    internal static class ChapterStepEditing
    {
        internal static IRevertableCommand CreateAddCommand(ChapterPreviewGraph graph, IChapter chapter, out string message)
        {
            return CreateAddCommand(graph, chapter, "default", out message);
        }

        internal static IRevertableCommand CreateAddCommand(ChapterPreviewGraph graph, IChapter chapter, string stepType, out string message)
        {
            return CreateAddCommand(graph, chapter, stepType, null, out message);
        }

        internal static IRevertableCommand CreateAddCommand(ChapterPreviewGraph graph, IChapter chapter, string stepType,
            Vector2? position, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out ChapterStartNode entry, out Dictionary<IStep, ChapterStepNode> nodes, out message))
            {
                return null;
            }

            string name = stepType == "default" ? "Step"
                : StepPresentations.CreatableSpecialTypes().FirstOrDefault(option => option.Key == stepType).Value;
            if (name == null)
            {
                message = "This Step type cannot be created in Graph Toolkit.";
                return null;
            }

            float right = nodes.Values.Aggregate(entry.Position.x, (x, node) => Mathf.Max(x, node.Position.x));
            IStep step = EntityFactory.CreateStep(name, position ?? new Vector2(right + 260f, entry.Position.y), stepType);
            IList<ITransition> transitions = step.Data.Transitions.Data.Transitions;
            if (transitions.Count == 0)
            {
                transitions.Add(EntityFactory.CreateTransition());
            }

            return new ProcessCommand(() =>
            {
                chapter.Data.Steps.Add(step);
                if (graph.Displays(chapter))
                {
                    ChapterPreview.UpdateGraph(graph, () => graph.AddStepNode(step));
                }
            }, () =>
            {
                ClearSelection(chapter, step);
                chapter.Data.Steps.Remove(step);
                ChapterPreview.UpdateGraph(graph, () => RemoveNode(graph, chapter, step));
            });
        }

        internal static IRevertableCommand CreateCopyCommand(ChapterPreviewGraph graph, IChapter chapter,
            IReadOnlyList<IStep> copiedSteps, Vector2 offset, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out _, out _, out message))
            {
                return null;
            }

            IStep[] steps = CloneSteps(copiedSteps);
            if (steps.Length == 0)
            {
                return null;
            }

            foreach (IStep step in steps)
            {
                step.StepMetadata.Position += offset;
            }

            return new ProcessCommand(() =>
            {
                foreach (IStep step in steps)
                {
                    chapter.Data.Steps.Add(step);
                }
                ChapterPreview.UpdateGraph(graph, () =>
                {
                    if (graph.Displays(chapter))
                    {
                        AddNodes(graph, steps);
                    }
                });
            }, () =>
            {
                foreach (IStep step in steps)
                {
                    ClearSelection(chapter, step);
                    chapter.Data.Steps.Remove(step);
                }
                ChapterPreview.UpdateGraph(graph, () =>
                {
                    foreach (IStep step in steps)
                    {
                        RemoveNode(graph, chapter, step);
                    }
                });
            });
        }

        internal static IStep[] CloneSteps(IReadOnlyList<IStep> selection)
        {
            if (selection.Count == 0)
            {
                return Array.Empty<IStep>();
            }

            IProcess clipboard = EntityFactory.CreateProcess("Clipboard Process");
            clipboard.Data.FirstChapter.Data.Steps = selection.ToList();
            Dictionary<Guid, IStep> originals = StepsInOwnedChapters(clipboard.Data.FirstChapter).ToDictionary(step => step.Id);
            var targets = originals.Values
                .SelectMany(step => step.Data.Transitions.Data.Transitions)
                .Select(transition => transition.Data.TargetStepReference)
                .Select(reference => (reference, id: reference.Id, entity: reference.Entity)).ToArray();
            IChapter copy;
            try
            {
                // Serialize only links owned by the selection. Object-backed internal links also
                // avoid the serializer's legacy TargetStep field dropping an ID-only reference.
                foreach (var target in targets)
                {
                    originals.TryGetValue(target.id, out IStep retained);
                    target.reference.Set(retained);
                }
                copy = EditorConfigurator.Instance.EntityCloner.Clone(clipboard).Data.FirstChapter;
            }
            finally
            {
                foreach (var target in targets)
                {
                    if (target.entity != null)
                    {
                        target.reference.Set(target.entity);
                    }
                    else
                    {
                        target.reference.Set(target.id);
                    }
                }
            }

            return copy.Data.Steps.ToArray();
        }

        internal static IStep[] CopySelection(IChapter chapter, IEnumerable<ChapterStepNode> selection)
        {
            var selected = chapter.Data.Steps.Join(selection, step => step.Id.ToString("N"), node => node.StepId,
                (step, node) => (step, node)).ToArray();
            IStep[] snapshot = CloneSteps(selected.Select(item => item.step).ToArray());
            var inputs = selected.Select((item, index) => (port: item.node.GetInputPort(0), step: snapshot[index]))
                .ToDictionary(item => item.port.ID, item => item.step);
            for (int index = 0; index < selected.Length; index++)
            {
                ChapterStepNode node = selected[index].node;
                IStep step = snapshot[index];
                step.Data.SetName(node.DraftName);
                step.StepMetadata.Position = node.Position;
                IList<ITransition> transitions = step.Data.Transitions.Data.Transitions;
                for (int port = 0; port < Math.Min(transitions.Count, node.OutputPortCount); port++)
                {
                    IPort target = node.GetOutputPort(port).FirstConnectedPort;
                    if (target != null && inputs.TryGetValue(target.ID, out IStep copiedTarget))
                    {
                        transitions[port].Data.TargetStepReference.Set(copiedTarget);
                    }
                    else if (target != null || chapter.Data.Steps.Any(candidate => candidate.Id == node.GetSourceTarget(port)))
                    {
                        transitions[port].Data.TargetStepReference.Set(Guid.Empty);
                    }
                }
            }
            return snapshot;
        }

        internal static IRevertableCommand CreateDeleteCommand(ChapterPreviewGraph graph, IProcess process, IChapter chapter,
            Guid stepId, out string message) => CreateDeleteCommand(graph, process, chapter, new[] { stepId }, out message);

        internal static IRevertableCommand CreateDeleteCommand(ChapterPreviewGraph graph, IProcess process, IChapter chapter,
            IEnumerable<Guid> stepIds, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out _, out _, out message))
            {
                return null;
            }

            HashSet<Guid> selected = stepIds.ToHashSet();
            var removed = chapter.Data.Steps.Select((step, index) => (step, index))
                .Where(entry => selected.Contains(entry.step.Id)).ToArray();
            if (removed.Length == 0)
            {
                return null;
            }

            // Shared chapters can still be reached from another Step or a process root.
            IEnumerable<IChapter> roots = process.Data.Chapters.Append(chapter);
            IChapter[] chapters = GetOwnedChapters(roots, new HashSet<Guid>()).ToArray();
            HashSet<IChapter> retained = GetOwnedChapters(roots, selected).ToHashSet();
            HashSet<Guid> removedIds = chapters.Where(owner => !retained.Contains(owner))
                .SelectMany(owner => owner.Data.Steps).Select(step => step.Id).Concat(selected).ToHashSet();

            var entries = retained.Where(owner => owner.Data.FirstStep != null && removedIds.Contains(owner.Data.FirstStep.Id))
                .Select(owner => (owner, target: owner.Data.FirstStep)).ToArray();
            var incoming = retained.SelectMany(owner => owner.Data.Steps)
                .Where(step => !removedIds.Contains(step.Id))
                .SelectMany(step => step.Data.Transitions.Data.Transitions
                    .Where(transition => removedIds.Contains(transition.Data.TargetStepReference.Id))
                    .Select(transition => (step, transition, id: transition.Data.TargetStepReference.Id,
                        target: transition.Data.TargetStepReference.Entity)))
                .ToArray();
            IStep selection = chapter.ChapterMetadata.LastSelectedStep;
            return new ProcessCommand(Delete, Restore);

            void Delete()
            {
                foreach (var item in removed)
                {
                    ClearSelection(chapter, item.step);
                    chapter.Data.Steps.Remove(item.step);
                }

                foreach (var entry in entries)
                {
                    entry.owner.Data.FirstStep = null;
                }
                foreach (var connection in incoming)
                {
                    connection.transition.Data.TargetStepReference.Set(Guid.Empty);
                }

                ChapterPreview.UpdateGraph(graph, () =>
                {
                    foreach (var item in removed)
                    {
                        RemoveNode(graph, chapter, item.step);
                    }
                    SynchronizePreview(false);
                });
            }

            void Restore()
            {
                foreach (var item in removed)
                {
                    chapter.Data.Steps.Insert(item.index, item.step);
                }
                if (selection != null && selected.Contains(selection.Id) && chapter.ChapterMetadata.LastSelectedStep == null)
                {
                    chapter.ChapterMetadata.LastSelectedStep = selection;
                }

                foreach (var entry in entries)
                {
                    entry.owner.Data.FirstStep = entry.target;
                }
                foreach (var connection in incoming)
                {
                    var reference = connection.transition.Data.TargetStepReference;
                    if (connection.target != null)
                    {
                        reference.Set(connection.target);
                    }
                    else
                    {
                        reference.Set(connection.id);
                    }
                }

                ChapterPreview.UpdateGraph(graph, () => SynchronizePreview(true));
            }

            void SynchronizePreview(bool restore)
            {
                if (!graph.Displays(chapter))
                {
                    return;
                }

                if (restore)
                {
                    AddNodes(graph, removed.Select(item => item.step));
                }

                foreach (var item in entries.Where(item => item.owner == chapter))
                {
                    ChapterStartNode entry = graph.GetNodes().OfType<ChapterStartNode>().First();
                    entry.SetSourceTarget(restore ? item.target.Id : Guid.Empty);
                    ConnectIfAvailable(graph, entry.GetOutputPort(0), graph.FindStepNode(entry.SourceTargetId));
                }
                foreach (var connection in incoming)
                {
                    ChapterStepNode source = graph.FindStepNode(connection.step.Id);
                    IList<ITransition> transitions = connection.step.Data.Transitions.Data.Transitions;
                    int port = transitions.IndexOf(connection.transition);
                    if (source != null && port >= 0 && source.MatchesTransitions(transitions))
                    {
                        Guid target = restore ? connection.id : Guid.Empty;
                        source.SetSourceTarget(port, target);
                        ConnectIfAvailable(graph, source.GetOutputPort(port), graph.FindStepNode(target));
                    }
                }
            }
        }

        private static IEnumerable<IStep> StepsInOwnedChapters(IChapter chapter) =>
            GetOwnedChapters(new[] { chapter }, new HashSet<Guid>()).SelectMany(owner => owner.Data.Steps);

        private static IEnumerable<IChapter> GetOwnedChapters(IEnumerable<IChapter> roots, HashSet<Guid> excluded)
        {
            HashSet<IChapter> visited = new HashSet<IChapter>();
            Stack<IChapter> pending = new Stack<IChapter>(roots);
            while (pending.TryPop(out IChapter chapter))
            {
                if (chapter == null || !visited.Add(chapter))
                {
                    continue;
                }

                yield return chapter;
                foreach (IStep step in chapter.Data.Steps.Where(step => !excluded.Contains(step.Id)))
                {
                    var behaviors = step.Data.Behaviors.Data.Behaviors;
                    foreach (ExecuteChapterBehavior group in behaviors.OfType<ExecuteChapterBehavior>())
                    {
                        pending.Push(group.Data.Chapter);
                    }
                    foreach (ExecuteChaptersBehavior parallel in behaviors.OfType<ExecuteChaptersBehavior>())
                    {
                        foreach (SubChapter path in parallel.Data.SubChapters)
                        {
                            pending.Push(path?.Chapter);
                        }
                    }
                }
            }
        }

        private static void AddNodes(ChapterPreviewGraph graph, IEnumerable<IStep> steps)
        {
            var nodes = steps.ToDictionary(step => step, graph.AddStepNode);
            foreach (var item in nodes)
            {
                IList<ITransition> transitions = item.Key.Data.Transitions.Data.Transitions;
                for (int port = 0; port < transitions.Count; port++)
                {
                    ChapterStepNode target = graph.FindStepNode(transitions[port].Data.TargetStepReference.Id);
                    ConnectIfAvailable(graph, item.Value.GetOutputPort(port), target);
                }
            }
        }

        private static void ClearSelection(IChapter chapter, IStep step)
        {
            if (chapter.ChapterMetadata.LastSelectedStep == step)
            {
                chapter.ChapterMetadata.LastSelectedStep = null;
            }

            if (GlobalEditorHandler.GetCurrentChapter() == chapter && GlobalEditorHandler.GetCurrentStep() == step)
            {
                GlobalEditorHandler.ChangeCurrentStep(null);
            }
        }

        private static void RemoveNode(ChapterPreviewGraph graph, IChapter chapter, IStep step)
        {
            ChapterStepNode node = graph.Displays(chapter) ? graph.FindStepNode(step.Id) : null;
            if (node != null)
            {
                ChapterCanvasMenu.SetDeletable(node, true);
                graph.RemoveNode(node);
            }
        }

        private static void ConnectIfAvailable(ChapterPreviewGraph graph, IPort output, ChapterStepNode target)
        {
            if (target != null && !output.IsConnected)
            {
                graph.Connect(output, target.GetInputPort(0));
            }
        }
    }
}
