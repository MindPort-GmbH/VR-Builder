using System;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.UI.GraphView;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Exposes explicit commands for creating and deleting original chapter Steps.
    /// </summary>
    [GraphToolbarElement("VRBuilder/EditSteps", typeof(ChapterPreviewGraph), 300)]
    internal sealed class EditStepsToolbar : EditorToolbarDropdown, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public EditStepsToolbar()
        {
            text = "Steps";
            tooltip = "Search the process or edit Steps in the current chapter.";
            clicked += ShowStepsMenu;
        }

        private void ShowStepsMenu()
        {
            GenericMenu menu = new GenericMenu();
            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            IChapter chapter = graph?.GetActiveChapter();
            if (chapter == null)
            {
                menu.AddDisabledItem(new GUIContent("Open the chapter in the experimental Process Editor"));
                menu.ShowAsContext();
                return;
            }

            menu.AddItem(new GUIContent("Search Process…"), false, ProcessStepSearchProvider.Show);
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Add Step"), false,
                () => ProcessGraphCommands.Apply(containerWindow, ChapterStepEditing.CreateAddCommand));
            foreach (var type in StepPresentations.CreatableSpecialTypes())
            {
                menu.AddItem(new GUIContent("Add Special Step/" + type.Value), false, () => AddSpecialStep(type.Key));
            }
            for (int index = 0; index < chapter.Data.Steps.Count; index++)
            {
                IStep step = chapter.Data.Steps[index];
                string name = (step.Data.Name ?? string.Empty).Replace('/', '∕');
                menu.AddItem(new GUIContent($"Delete Step/{index + 1}. {name}"), false, () => DeleteStep(step.Id, name));
            }

            IStep selected = GlobalEditorHandler.GetCurrentStep();
            if (selected != null && chapter.Data.Steps.Contains(selected))
            {
                AddConfigurationItems(menu, selected);
            }

            menu.ShowAsContext();
        }

        private void AddConfigurationItems(GenericMenu menu, IStep step)
        {
            if (step.StepMetadata.StepType == "endChapter")
            {
                Guid currentTarget = step.Data.Behaviors.Data.Behaviors.OfType<GoToChapterBehavior>()
                    .FirstOrDefault()?.Data.ChapterReference.Id ?? Guid.Empty;
                menu.AddItem(new GUIContent("Chapter Destination/Default Chapter Order"), currentTarget == Guid.Empty,
                    () => SetChapterTarget(step.Id, Guid.Empty));
                var chapters = GlobalEditorHandler.GetCurrentProcess().Data.Chapters;
                for (int index = 0; index < chapters.Count; index++)
                {
                    IChapter candidate = chapters[index];
                    string label = (candidate.Data.Name ?? string.Empty).Replace('/', '∕');
                    menu.AddItem(new GUIContent($"Chapter Destination/{index + 1}. {label}"), currentTarget == candidate.Id,
                        () => SetChapterTarget(step.Id, candidate.Id));
                }
            }
            else if (step.StepMetadata.StepType == "parallelExecution")
            {
                ExecuteChaptersBehavior behavior = step.Data.Behaviors.Data.Behaviors.OfType<ExecuteChaptersBehavior>().FirstOrDefault();
                if (behavior == null)
                {
                    return;
                }

                menu.AddItem(new GUIContent("Add Parallel Path"), false, () =>
                    ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                        ChapterSpecialStepEditing.AddParallelPath(graph, chapter, step.Id, out message)));
                for (int index = 0; index < behavior.Data.SubChapters.Count; index++)
                {
                    SubChapter path = behavior.Data.SubChapters[index];
                    string label = (path.Chapter.Data.Name ?? string.Empty).Replace('/', '∕');
                    menu.AddItem(new GUIContent($"Optional Paths/{index + 1}. {label}"), path.IsOptional, () =>
                        ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                            ChapterSpecialStepEditing.ToggleParallelPath(graph, chapter, step.Id, path.Chapter.Id, out message)));
                }
            }
        }

        private void SetChapterTarget(Guid stepId, Guid chapterId)
        {
            ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                ChapterSpecialStepEditing.SetChapterTarget(graph, GlobalEditorHandler.GetCurrentProcess(), chapter, stepId, chapterId, out message));
        }

        private void AddSpecialStep(string stepType)
        {
            ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                ChapterStepEditing.CreateAddCommand(graph, chapter, stepType, out message));
        }

        private void DeleteStep(Guid id, string name)
        {
            ProcessGraphCommands.Apply(containerWindow, CreateCommand, ConfirmDelete);

            IRevertableCommand CreateCommand(ChapterPreviewGraph graph, IChapter chapter, out string message)
            {
                return ChapterStepEditing.CreateDeleteCommand(graph, GlobalEditorHandler.GetCurrentProcess(), chapter, id, out message);
            }

            bool ConfirmDelete()
            {
                return EditorUtility.DisplayDialog("Delete Step",
                    $"Delete “{name}” and disconnect its incoming transitions? You can undo this change before saving.",
                    "Delete Step", "Cancel");
            }
        }
    }
}
