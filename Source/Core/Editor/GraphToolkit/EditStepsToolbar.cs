using System;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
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
            tooltip = "Add or remove Steps in the current chapter.";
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
            for (int index = 0; index < chapter.Data.Steps.Count; index++)
            {
                IStep step = chapter.Data.Steps[index];
                string name = (step.Data.Name ?? string.Empty).Replace('/', '∕');
                menu.AddItem(new GUIContent($"Delete Step/{index + 1}. {name}"), false, () => DeleteStep(step.Id, name));
            }

            menu.ShowAsContext();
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
