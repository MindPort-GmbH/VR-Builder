using System.IO;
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

            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    int decision = EditorUtility.DisplayDialogComplex(
                        "External process file change",
                        "The process changed on disk. Reloading discards unsaved process edits. Saving the loaded process overwrites the changed files.",
                        "Reload from Disk", "Cancel", "Overwrite on Disk");
                    if (decision == 0)
                    {
                        GlobalEditorHandler.SetCurrentProcess(process.Data.Name);
                    }

                    if (decision != 2)
                    {
                        return;
                    }
                }

                if (!ProcessAssetManager.TrySave(process))
                {
                    EditorUtility.DisplayDialog(DialogTitle, "The process could not be saved. Check the Console and try saving again.", "OK");
                }
            }
            catch (IOException)
            {
                EditorUtility.DisplayDialog(DialogTitle, "The process file is currently unavailable. Try saving again when it can be read.", "OK");
            }
        }
    }
}
