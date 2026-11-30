using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.UI.GraphView;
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

        internal static IRevertableCommand CreateDeleteCommand(ChapterPreviewGraph graph, IProcess process, IChapter chapter, Guid stepId, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out _, out _, out message))
            {
                return null;
            }

            IStep step = chapter.Data.Steps.FirstOrDefault(candidate => candidate.Id == stepId);
            if (step == null)
            {
                message = "This Step is no longer in the active chapter.";
                return null;
            }

            string stepType = step.StepMetadata.StepType;
            bool knownType = string.IsNullOrEmpty(stepType) || stepType == "default" ||
                StepPresentations.CreatableSpecialTypes().Any(option => option.Key == stepType);
            bool hasPopulatedChapter = step.Data.Behaviors.Data.Behaviors.OfType<ExecuteChapterBehavior>()
                .Any(behavior => behavior.Data.Chapter?.Data.Steps.Count > 0) ||
                step.Data.Behaviors.Data.Behaviors.OfType<ExecuteChaptersBehavior>()
                    .SelectMany(behavior => behavior.Data.SubChapters).Any(path => path.Chapter?.Data.Steps.Count > 0);
            if (!knownType || hasPopulatedChapter)
            {
                message = "Use the classic Process Editor to remove unsupported Steps or Steps with populated sub-chapters.";
                return null;
            }

            IEnumerable<IChapter> otherChapters = ProcessStepSearch.EnumerateChapterRoutes(process)
                .Select(route => route.Last()).Distinct().Where(other => other != chapter);
            if (otherChapters.Any(other => other.Data.FirstStep?.Id == stepId || other.Data.Steps.Any(candidate => PointsTo(candidate, stepId))))
            {
                message = "A Step or chapter outside this graph refers to this Step. Resolve that reference before deleting it.";
                return null;
            }

            var incoming = chapter.Data.Steps.Where(candidate => candidate != step)
                .SelectMany(candidate => candidate.Data.Transitions.Data.Transitions
                    .Where(transition => transition.Data.TargetStepReference.Id == stepId)
                    .Select(transition => (source: candidate, transition, target: transition.Data.TargetStepReference.Entity)))
                .ToArray();
            int index = chapter.Data.Steps.IndexOf(step);
            IStep previousEntry = chapter.Data.FirstStep;
            bool wasEntry = previousEntry?.Id == stepId;
            bool wasSelected = chapter.ChapterMetadata.LastSelectedStep == step;
            return new ProcessCommand(DeleteStep, RestoreStep);

            void DeleteStep()
            {
                ClearSelection(chapter, step);
                if (wasEntry)
                {
                    chapter.Data.FirstStep = null;
                }

                foreach (var connection in incoming)
                {
                    connection.transition.Data.TargetStepReference.Set(Guid.Empty);
                }

                chapter.Data.Steps.Remove(step);
                ChapterPreview.UpdateGraph(graph, () =>
                {
                    RemoveNode(graph, chapter, step);
                    SynchronizePreview(false);
                });
            }

            void RestoreStep()
            {
                chapter.Data.Steps.Insert(index, step);
                if (wasEntry)
                {
                    chapter.Data.FirstStep = previousEntry;
                }

                if (wasSelected && chapter.ChapterMetadata.LastSelectedStep == null)
                {
                    chapter.ChapterMetadata.LastSelectedStep = step;
                }

                foreach (var connection in incoming)
                {
                    if (connection.target != null)
                    {
                        connection.transition.Data.TargetStepReference.Set(connection.target);
                    }
                    else
                    {
                        connection.transition.Data.TargetStepReference.Set(stepId);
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

                ChapterStepNode node = restore ? graph.AddStepNode(step) : null;
                Guid targetId = restore ? stepId : Guid.Empty;
                if (wasEntry)
                {
                    ChapterStartNode entry = graph.GetNodes().OfType<ChapterStartNode>().FirstOrDefault();
                    if (entry != null)
                    {
                        entry.SetSourceTarget(targetId);
                        ConnectIfAvailable(graph, entry.GetOutputPort(0), node);
                    }
                }

                foreach (var connection in incoming)
                {
                    ChapterStepNode source = graph.FindStepNode(connection.source.Id);
                    IList<ITransition> transitions = connection.source.Data.Transitions.Data.Transitions;
                    int port = transitions.IndexOf(connection.transition);
                    if (source != null && port >= 0 && source.MatchesTransitions(transitions))
                    {
                        source.SetSourceTarget(port, targetId);
                        ConnectIfAvailable(graph, source.GetOutputPort(port), node);
                    }
                }

                if (node == null)
                {
                    return;
                }

                IList<ITransition> outgoing = step.Data.Transitions.Data.Transitions;
                for (int port = 0; port < outgoing.Count; port++)
                {
                    ChapterStepNode target = graph.FindStepNode(outgoing[port].Data.TargetStepReference.Id);
                    ConnectIfAvailable(graph, node.GetOutputPort(port), target);
                }
            }
        }

        private static bool PointsTo(IStep step, Guid id)
        {
            return step.Data.Transitions.Data.Transitions.Any(transition => transition.Data.TargetStepReference.Id == id);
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
