using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using VRBuilder.Core.Behaviors;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Exposes commands for creating Steps and adding paths to Parallel Execution Steps.
    /// </summary>
    [GraphToolbarElement("VRBuilder/EditSteps", typeof(ChapterPreviewGraph), 300)]
    internal sealed class EditStepsToolbar : EditorToolbarDropdown, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public EditStepsToolbar()
        {
            text = "Steps";
            tooltip = "Add Steps or parallel paths to the current chapter.";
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

            menu.AddItem(new GUIContent("Add Step"), false,
                () => ProcessGraphCommands.Apply(containerWindow, ChapterStepEditing.CreateAddCommand));
            foreach (var type in StepPresentations.CreatableSpecialTypes())
            {
                menu.AddItem(new GUIContent("Add Special Step/" + type.Value), false, () => AddSpecialStep(type.Key));
            }

            IStep selected = GlobalEditorHandler.GetCurrentStep();
            if (selected?.StepMetadata.StepType == "parallelExecution" && chapter.Data.Steps.Contains(selected) &&
                selected.Data.Behaviors.Data.Behaviors.OfType<ExecuteChaptersBehavior>().Any())
            {
                menu.AddItem(new GUIContent("Add Parallel Path"), false, () =>
                    ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph preview, IChapter activeChapter, out string message) =>
                        ChapterSpecialStepEditing.AddParallelPath(preview, activeChapter, selected.Id, out message)));
            }

            menu.ShowAsContext();
        }

        private void AddSpecialStep(string stepType)
        {
            ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                ChapterStepEditing.CreateAddCommand(graph, chapter, stepType, out message));
        }
    }
}
