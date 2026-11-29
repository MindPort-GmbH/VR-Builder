using System.IO;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Commits the layout of the active preview to the live chapter.
    /// </summary>
    [GraphToolbarElement("VRBuilder/ApplyLayout", typeof(ChapterPreviewGraph))]
    internal sealed class ApplyLayoutToolbar : EditorToolbarButton, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public ApplyLayoutToolbar()
        {
            text = "Apply Layout";
            tooltip = "Apply node positions to the current VR Builder process.";
            clicked += ApplyLayout;
        }

        private void ApplyLayout()
        {
            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            IChapter chapter = graph?.GetActiveChapter();
            if (chapter == null)
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", "Open this chapter with the experimental Process Editor to apply its layout.", "OK");
                return;
            }

            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    EditorUtility.DisplayDialog("VR Builder Process Editor", "The process file changed on disk. Resolve the external change before applying its layout.", "OK");
                    return;
                }
            }
            catch (IOException)
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", "The process file is currently unavailable. Try again when it can be read.", "OK");
                return;
            }

            IRevertableCommand command = ChapterLayoutEditing.CreateCommand(graph, chapter, out string message);
            if (command == null)
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", message, "OK");
                return;
            }

            RevertableChangesHandler.Do(command);
            containerWindow.Repaint();
        }
    }
}
