using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;

using VRBuilder.Core.Editor.ProcessAssets;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Saves the process through the same persistence path used by the classic editor.
    /// </summary>
    [GraphToolbarElement("VRBuilder/SaveProcess", typeof(ChapterPreviewGraph))]
    internal sealed class SaveProcessToolbar : EditorToolbarButton, IAccessContainerWindow
    {
        private const string DialogTitle = "VR Builder Process Editor";

        public EditorWindow containerWindow { get; set; }

        public SaveProcessToolbar()
        {
            text = "Save Process";
            tooltip = "Save applied changes to the VR Builder process file.";
            clicked += SaveProcess;
        }

        private void SaveProcess()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog(DialogTitle, "Exit Play Mode before saving the process.", "OK");
                return;
            }

            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (graph?.GetActiveChapter() == null || process == null)
            {
                EditorUtility.DisplayDialog(DialogTitle, "Open this chapter with the experimental Process Editor to save its process.", "OK");
                return;
            }

            ProcessFileChangePrompt.SaveInteractively(process);
        }
    }
}
