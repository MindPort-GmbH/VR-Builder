using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine.UIElements;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Saves the process through the same persistence path used by the classic editor.
    /// </summary>
    [GraphToolbarElement("VRBuilder/SaveProcess", typeof(ChapterPreviewGraph))]
    internal sealed class SaveProcessToolbar : EditorToolbarButton, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public SaveProcessToolbar()
        {
            text = "Save Process";
            tooltip = "Apply canvas changes and save the VR Builder process file.";
            clicked += SaveProcess;
            RegisterCallback<AttachToPanelEvent>(OnAttachToPanel);
        }

        private void OnAttachToPanel(AttachToPanelEvent evt)
        {
            // Wait until Unity adds the overlay's native and VR Builder controls.
            schedule.Execute(HideNativeSaveButton);
        }

        private void HideNativeSaveButton()
        {
            if (containerWindow is not IGraphWindow { Graph: ChapterPreviewGraph })
            {
                return;
            }

            // shortcut: Unity's internal SaveButton type can change, recheck the toolbar after a Unity upgrade.
            VisualElement nativeSave = containerWindow.rootVisualElement.Query<VisualElement>()
                .Where(element => element.GetType().FullName == "Unity.GraphToolkit.Editor.SaveButton").First();
            if (nativeSave != null)
            {
                nativeSave.style.display = DisplayStyle.None;
            }
        }

        private void SaveProcess()
        {
            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            ProcessGraphCommands.Save(graph, graph?.GetActiveChapter());
        }
    }
}
