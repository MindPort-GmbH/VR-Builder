using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// A generated snapshot of a chapter for the experimental process editor.
    /// </summary>
    [Graph(Extension)]
    [Serializable]
    internal sealed class ChapterPreviewGraph : Graph
    {
        internal const string Extension = "vrbchapterpreview";
        [SerializeField] private string chapterId;

        internal bool ModelOnlyEdits { get; set; }

        internal Guid ChapterId => Guid.TryParseExact(chapterId, "N", out Guid parsed) ? parsed : Guid.Empty;

        public override void OnEnable()
        {
            ChapterCanvasMenu.DisableNativeNodeLibrary(this);
        }

        internal bool Displays(IChapter chapter) => chapter != null && chapterId == chapter.Id.ToString("N");

        internal IChapter GetActiveChapter()
        {
            IChapter chapter = GlobalEditorHandler.GetCurrentChapter();
            return ProcessEditorMode.UseGraphToolkit && Displays(chapter) ? chapter : null;
        }

        internal ChapterStepNode AddStepNode(IStep step)
        {
            ChapterStepNode node = new ChapterStepNode(step);
            AddNode(node);
            node.SetSourcePosition(step.StepMetadata.Position);
            return node;
        }

        internal ChapterStepNode FindStepNode(Guid id)
        {
            string key = id.ToString("N");
            return GetNodes().OfType<ChapterStepNode>().FirstOrDefault(node => node.StepId == key);
        }

        internal bool HasUnappliedChanges(IChapter chapter)
        {
            if (!TryBindOriginalNodes(chapter, out ChapterStartNode entry, out Dictionary<IStep, ChapterStepNode> steps, out _) ||
                entry.Position != entry.SourcePosition)
            {
                return true;
            }

            Dictionary<Hash128, Guid> inputs = steps.ToDictionary(pair => pair.Value.GetInputPort(0).ID, pair => pair.Key.Id);
            HashSet<Guid> stepIds = inputs.Values.ToHashSet();
            if (TargetChanged(entry.GetOutputPort(0), entry.SourceTargetId))
            {
                return true;
            }

            foreach (ChapterStepNode node in steps.Values)
            {
                if (node.Position != node.SourcePosition || (node.DraftName ?? string.Empty) != (node.SourceName ?? string.Empty) ||
                    node.OutputPortCount != node.SourceTransitionCount)
                {
                    return true;
                }

                for (int index = 0; index < node.OutputPortCount; index++)
                {
                    if (TargetChanged(node.GetOutputPort(index), node.GetSourceTarget(index)))
                    {
                        return true;
                    }
                }
            }

            return false;

            bool TargetChanged(IPort output, Guid sourceTarget)
            {
                IPort input = output.FirstConnectedPort;
                // Cross-chapter and unresolved targets have no wire in the chapter view.
                return input == null ? stepIds.Contains(sourceTarget) :
                    !inputs.TryGetValue(input.ID, out Guid target) || target != sourceTarget;
            }
        }

        internal bool TryBindOriginalNodes(IChapter chapter, out ChapterStartNode entry, out Dictionary<IStep, ChapterStepNode> steps, out string message)
        {
            steps = new Dictionary<IStep, ChapterStepNode>();
            ChapterStartNode[] entries = GetNodes().OfType<ChapterStartNode>().ToArray();
            entry = entries.Length == 1 ? entries[0] : null;
            if (!Displays(chapter) || entry == null)
            {
                message = "Reopen the active chapter in the Process Editor before applying changes.";
                return false;
            }

            Dictionary<string, ChapterStepNode> nodes = new Dictionary<string, ChapterStepNode>();
            foreach (ChapterStepNode node in GetNodes().OfType<ChapterStepNode>())
            {
                if (string.IsNullOrEmpty(node.StepId) || !nodes.TryAdd(node.StepId, node))
                {
                    message = "The graph contains new or duplicated Steps. Restore the original nodes before applying changes.";
                    return false;
                }
            }

            if (nodes.Count != chapter.Data.Steps.Count)
            {
                message = "The graph is missing Steps. Restore the original nodes before applying changes.";
                return false;
            }

            foreach (IStep step in chapter.Data.Steps)
            {
                if (!nodes.Remove(step.Id.ToString("N"), out ChapterStepNode node))
                {
                    message = "The chapter Steps changed outside this graph. Reopen the chapter in the Process Editor.";
                    return false;
                }

                steps.Add(step, node);
            }

            message = null;
            return true;
        }

        internal void Rebuild(IChapter chapter)
        {
            chapterId = chapter.Id.ToString("N");
            foreach (INode node in GetNodes().ToArray())
            {
                if (node is ChapterLayoutNode chapterNode)
                {
                    ChapterCanvasMenu.SetDeletable(chapterNode, true);
                }
                RemoveNode(node);
            }

            ChapterStartNode start = new ChapterStartNode();
            AddNode(start);
            start.SetSourcePosition(chapter.ChapterMetadata.EntryNodePosition);
            start.SetSourceTarget(chapter.Data.FirstStep?.Id ?? Guid.Empty);

            Dictionary<IStep, ChapterStepNode> nodes = new Dictionary<IStep, ChapterStepNode>();
            foreach (IStep step in chapter.Data.Steps)
            {
                nodes.Add(step, AddStepNode(step));
            }

            if (chapter.Data.FirstStep != null && nodes.TryGetValue(chapter.Data.FirstStep, out ChapterStepNode firstNode))
            {
                Connect(start.GetOutputPort(0), firstNode.GetInputPort(0));
            }

            Dictionary<Guid, ChapterStepNode> nodesById = nodes.ToDictionary(pair => pair.Key.Id, pair => pair.Value);
            foreach (KeyValuePair<IStep, ChapterStepNode> entry in nodes)
            {
                IList<ITransition> transitions = entry.Key.Data.Transitions.Data.Transitions;
                for (int index = 0; index < transitions.Count; index++)
                {
                    if (nodesById.TryGetValue(transitions[index].Data.TargetStepReference.Id, out ChapterStepNode targetNode))
                    {
                        Connect(entry.Value.GetOutputPort(index), targetNode.GetInputPort(0));
                    }
                }
            }
        }
    }
}
