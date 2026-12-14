using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Applies Step name edits from the graph inspector to the original Steps.
    /// </summary>
    internal static class ChapterNameEditing
    {
        internal static void RenameStep(ChapterPreviewGraph graph, IChapter owner, IStep step, string name)
        {
            IChapter group = step.Data.Behaviors.Data.Behaviors.OfType<ExecuteChapterBehavior>().FirstOrDefault()?.Data.Chapter;
            Rename(graph, owner, group, step, name);
        }

        internal static void RenameChapter(ChapterPreviewGraph graph, IProcess process, IChapter chapter, string name)
        {
            IChapter[] route = ChapterNavigationToolbar.ResolveChapterRoute(process, chapter.Id);
            IChapter parent = route is { Length: > 1 } ? route[^2] : null;
            IStep group = parent?.Data.Steps.FirstOrDefault(step => step.Data.Behaviors.Data.Behaviors
                .OfType<ExecuteChapterBehavior>().Any(behavior => behavior.Data.Chapter == chapter));
            Rename(graph, parent, chapter, group, name);
        }

        private static void Rename(ChapterPreviewGraph graph, IChapter owner, IChapter chapter, IStep step, string name)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || string.IsNullOrWhiteSpace(name) ||
                (chapter == null || chapter.Data.Name == name) && (step == null || step.Data.Name == name))
            {
                return;
            }

            string previousChapter = chapter?.Data.Name;
            string previousStep = step?.Data.Name;
            string processName = GlobalEditorHandler.GetCurrentProcess()?.Data.Name;
            try
            {
                if (chapter != null && processName != null)
                {
                    ChapterPreview.RenameGraphAsset(processName, chapter, name);
                }
            }
            catch (IOException exception)
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", exception.Message, "OK");
                return;
            }

            RevertableChangesHandler.Do(new ProcessCommand(() => SetName(name, name), () => SetName(previousChapter, previousStep)));

            void SetName(string chapterName, string stepName)
            {
                if (chapter != null && chapter.Data.Name != chapterName)
                {
                    if (processName != null)
                    {
                        ChapterPreview.RenameGraphAsset(processName, chapter, chapterName);
                    }
                    chapter.Data.SetName(chapterName);
                }
                if (step != null)
                {
                    step.Data.SetName(stepName);
                    if (graph.Displays(owner))
                    {
                        ChapterPreview.UpdateGraph(graph, () => graph.FindStepNode(step.Id)?.SetEditedName(stepName));
                    }
                    if (GlobalEditorHandler.GetCurrentStep() == step)
                    {
                        GlobalEditorHandler.CurrentStepModified(step);
                    }
                }
            }
        }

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
                message = null;
                return null;
            }

            return new ProcessCommand(() => ApplyNames(false), () => ApplyNames(true));

            void ApplyNames(bool undo)
            {
                ILookup<string, ChapterStepNode> previews = !graph.ModelOnlyEdits && graph.Displays(chapter)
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
