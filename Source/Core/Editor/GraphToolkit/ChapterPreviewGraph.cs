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

        internal bool Displays(IChapter chapter) => chapter != null && chapterId == chapter.Id.ToString("N");

        internal void Rebuild(IChapter chapter)
        {
            chapterId = chapter.Id.ToString("N");
            foreach (INode node in GetNodes().ToArray())
            {
                RemoveNode(node);
            }

            ChapterStartNode start = new ChapterStartNode();
            AddNode(start);
            start.Position = chapter.ChapterMetadata.EntryNodePosition;

            Dictionary<IStep, ChapterStepNode> nodes = new Dictionary<IStep, ChapterStepNode>();
            foreach (IStep step in chapter.Data.Steps)
            {
                ChapterStepNode node = new ChapterStepNode(step);
                AddNode(node);
                node.Position = step.StepMetadata.Position;
                nodes.Add(step, node);
            }

            if (chapter.Data.FirstStep != null && nodes.TryGetValue(chapter.Data.FirstStep, out ChapterStepNode firstNode))
            {
                Connect(start.GetOutputPort(0), firstNode.GetInputPort(0));
            }

            foreach (KeyValuePair<IStep, ChapterStepNode> entry in nodes)
            {
                IList<ITransition> transitions = entry.Key.Data.Transitions.Data.Transitions;
                for (int index = 0; index < transitions.Count; index++)
                {
                    IStep target = transitions[index].Data.TargetStepReference.Entity;
                    if (target != null && nodes.TryGetValue(target, out ChapterStepNode targetNode))
                    {
                        Connect(entry.Value.GetOutputPortByName(ChapterStepNode.TransitionPort(index)), targetNode.GetInputPort(0));
                    }
                }
            }
        }
    }
}
