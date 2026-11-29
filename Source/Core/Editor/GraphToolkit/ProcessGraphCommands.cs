using System;
using System.IO;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    internal static class ProcessGraphCommands
    {
        internal delegate IRevertableCommand CreateCommand(ChapterPreviewGraph graph, IChapter chapter, out string message);

        internal static void Apply(EditorWindow window, CreateCommand create, Func<bool> confirm = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ShowMessage("Exit Play Mode before editing the process.");
                return;
            }

            ChapterPreviewGraph graph = (window as IGraphWindow)?.Graph as ChapterPreviewGraph;
            IChapter chapter = graph?.GetActiveChapter();
            if (chapter == null)
            {
                ShowMessage("Open this chapter with the experimental Process Editor to apply changes.");
                return;
            }

            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    ShowMessage("The process file changed on disk. Resolve the external change before applying changes.");
                    return;
                }
            }
            catch (IOException)
            {
                ShowMessage("The process file is currently unavailable. Try again when it can be read.");
                return;
            }

            IRevertableCommand command = create(graph, chapter, out string message);
            if (command == null)
            {
                ShowMessage(message);
                return;
            }

            if (confirm != null && !confirm())
            {
                return;
            }

            RevertableChangesHandler.Do(command);
            window.Repaint();
        }

        private static void ShowMessage(string message)
        {
            EditorUtility.DisplayDialog("VR Builder Process Editor", message, "OK");
        }
    }
}
