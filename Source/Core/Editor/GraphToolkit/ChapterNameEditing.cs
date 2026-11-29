using System.Collections.Generic;
using System.Linq;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Applies Step name edits from the graph inspector to the original Steps.
    /// </summary>
    internal static class ChapterNameEditing
    {
        internal static IRevertableCommand CreateCommand(ChapterPreviewGraph graph, IChapter chapter, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out _, out Dictionary<IStep, ChapterStepNode> nodes, out message))
            {
                return null;
            }

            var changes = new List<(IStep step, string before, string after)>();
            foreach (KeyValuePair<IStep, ChapterStepNode> pair in nodes)
            {
                IStep step = pair.Key;
                ChapterStepNode node = pair.Value;
                if (node.SourceName != step.Data.Name)
                {
                    message = "A Step name changed outside this graph. Reopen the active chapter.";
                    return null;
                }

                string name = node.DraftName;
                if ((name ?? string.Empty) != (step.Data.Name ?? string.Empty))
                {
                    changes.Add((step, step.Data.Name, name));
                }
            }

            if (changes.Count == 0)
            {
                message = "There are no Step name changes to apply.";
                return null;
            }

            return new ProcessCommand(() => ApplyNames(false), () => ApplyNames(true));

            void ApplyNames(bool undo)
            {
                ILookup<string, ChapterStepNode> previews = graph.Displays(chapter)
                    ? graph.GetNodes().OfType<ChapterStepNode>().ToLookup(node => node.StepId)
                    : null;
                foreach (var change in changes)
                {
                    string name = undo ? change.before : change.after;
                    change.step.Data.SetName(name);
                    if (previews == null)
                    {
                        continue;
                    }

                    foreach (ChapterStepNode node in previews[change.step.Id.ToString("N")])
                    {
                        node.RebaseSourceName(name);
                    }
                }
            }
        }
    }
}
