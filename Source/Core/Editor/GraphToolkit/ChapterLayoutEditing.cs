using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Applies only positions for the original chapter nodes as a single process command.
    /// </summary>
    internal static class ChapterLayoutEditing
    {
        internal static IRevertableCommand CreateCommand(ChapterPreviewGraph graph, IChapter chapter, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out ChapterStartNode entry, out Dictionary<IStep, ChapterStepNode> steps, out message))
            {
                return null;
            }
            Vector2 previousEntry = chapter.ChapterMetadata.EntryNodePosition;
            if (entry.SourcePosition != previousEntry || !IsFinite(entry.Position))
            {
                message = "The start node position changed outside this preview or is invalid. Reopen the chapter preview.";
                return null;
            }

            Vector2 nextEntry = entry.Position;
            var moves = new List<(string id, StepMetadata step, Vector2 before, Vector2 after)>();
            foreach (KeyValuePair<IStep, ChapterStepNode> pair in steps)
            {
                StepMetadata metadata = pair.Key.StepMetadata;
                ChapterStepNode node = pair.Value;
                if (node.SourcePosition != metadata.Position || !IsFinite(node.Position))
                {
                    message = "A Step position changed outside this preview or is invalid. Reopen the chapter preview.";
                    return null;
                }

                if (node.Position != metadata.Position)
                {
                    moves.Add((node.StepId, metadata, metadata.Position, node.Position));
                }
            }

            if (moves.Count == 0 && previousEntry == nextEntry)
            {
                message = "There are no layout changes to apply.";
                return null;
            }

            message = null;
            return new ProcessCommand(() => SetPositions(false), () => SetPositions(true));

            void SetPositions(bool undo)
            {
                bool sameProjection = graph.Displays(chapter);
                ILookup<string, ChapterStepNode> projectedSteps = sameProjection
                    ? graph.GetNodes().OfType<ChapterStepNode>().ToLookup(node => node.StepId)
                    : null;
                if (previousEntry != nextEntry)
                {
                    Vector2 position = undo ? previousEntry : nextEntry;
                    chapter.ChapterMetadata.EntryNodePosition = position;
                    if (sameProjection)
                    {
                        foreach (ChapterStartNode node in graph.GetNodes().OfType<ChapterStartNode>())
                        {
                            node.RebaseSourcePosition(position);
                        }
                    }
                }

                foreach (var move in moves)
                {
                    Vector2 position = undo ? move.before : move.after;
                    move.step.Position = position;
                    if (projectedSteps != null)
                    {
                        foreach (ChapterStepNode node in projectedSteps[move.id])
                        {
                            node.RebaseSourcePosition(position);
                        }
                    }
                }
            }
        }

        private static bool IsFinite(Vector2 position)
        {
            return !(float.IsNaN(position.x) || float.IsInfinity(position.x) ||
                float.IsNaN(position.y) || float.IsInfinity(position.y));
        }
    }
}
