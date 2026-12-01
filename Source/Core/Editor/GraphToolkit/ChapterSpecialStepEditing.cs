using System;
using System.Linq;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.UI.GraphView.Nodes;
using VRBuilder.Core.Editor.UndoRedo;
using VRBuilder.Core.Entities.Factories;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Edits the model data behind End Chapter and Parallel Execution Steps.
    /// </summary>
    internal static class ChapterSpecialStepEditing
    {
        internal static IRevertableCommand SetChapterTarget(ChapterPreviewGraph graph, IProcess process, IChapter chapter,
            Guid stepId, Guid chapterId, out string message)
        {
            GoToChapterBehavior behavior = GetBehavior<GoToChapterBehavior>(graph, chapter, stepId, "endChapter", out message);
            if (behavior == null)
            {
                return null;
            }

            IChapter target = process.Data.Chapters.FirstOrDefault(candidate => candidate.Id == chapterId);
            if (chapterId != Guid.Empty && target == null)
            {
                message = "Choose a chapter from the current process.";
                return null;
            }

            var reference = behavior.Data.ChapterReference;
            Guid previousId = reference.Id;
            IChapter previousChapter = reference.Entity;
            if (previousId == chapterId)
            {
                message = "This is already the chapter destination.";
                return null;
            }

            return new ProcessCommand(() => reference.Set(target), () =>
            {
                if (previousChapter != null)
                {
                    reference.Set(previousChapter);
                }
                else
                {
                    reference.Set(previousId);
                }
            });
        }

        internal static IRevertableCommand AddParallelPath(ChapterPreviewGraph graph, IChapter chapter, Guid stepId, out string message)
        {
            ExecuteChaptersBehavior behavior = GetBehavior<ExecuteChaptersBehavior>(graph, chapter, stepId, "parallelExecution", out message);
            if (behavior == null)
            {
                return null;
            }

            int suffix = behavior.Data.SubChapters.Count + 1;
            string name;
            do
            {
                name = $"{ParallelExecutionNode.DefaultThreadName} {suffix++}";
            } while (behavior.Data.SubChapters.Any(path => path.Chapter.Data.Name == name));

            SubChapter path = new SubChapter(EntityFactory.CreateChapter(name));
            return new ProcessCommand(() => behavior.Data.SubChapters.Add(path), () =>
            {
                if (GlobalEditorHandler.GetCurrentChapter() == path.Chapter)
                {
                    GlobalEditorHandler.RequestNewChapter(chapter);
                }

                behavior.Data.SubChapters.Remove(path);
            });
        }

        internal static IRevertableCommand ToggleParallelPath(ChapterPreviewGraph graph, IChapter chapter, Guid stepId,
            Guid pathId, out string message)
        {
            ExecuteChaptersBehavior behavior = GetBehavior<ExecuteChaptersBehavior>(graph, chapter, stepId, "parallelExecution", out message);
            if (behavior == null)
            {
                return null;
            }

            SubChapter path = behavior.Data.SubChapters.FirstOrDefault(candidate => candidate.Chapter.Id == pathId);
            if (path == null)
            {
                message = "This path is no longer part of the Parallel Execution Step.";
                return null;
            }

            bool wasOptional = path.IsOptional;
            return new ProcessCommand(() => path.IsOptional = !wasOptional, () => path.IsOptional = wasOptional);
        }

        private static T GetBehavior<T>(ChapterPreviewGraph graph, IChapter chapter, Guid stepId, string stepType, out string message) where T : class, IBehavior
        {
            if (!graph.TryBindOriginalNodes(chapter, out _, out _, out message))
            {
                return null;
            }

            IStep step = chapter.Data.Steps.FirstOrDefault(candidate => candidate.Id == stepId && candidate.StepMetadata.StepType == stepType);
            T[] behaviors = step?.Data.Behaviors.Data.Behaviors.OfType<T>().Take(2).ToArray();
            if (behaviors == null || behaviors.Length != 1)
            {
                message = "This Step needs its expected behavior before it can be configured here.";
                return null;
            }

            return behaviors[0];
        }
    }
}
