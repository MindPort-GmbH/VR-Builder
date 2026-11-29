using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;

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
            clicked += () => ProcessGraphCommands.Apply(containerWindow, ChapterLayoutEditing.CreateCommand);
        }
    }
}
