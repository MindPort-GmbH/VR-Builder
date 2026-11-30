using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;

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
        }

        private void SaveProcess()
        {
            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            ProcessGraphCommands.Save(graph, graph?.GetActiveChapter());
        }
    }
}
