using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Commits the entry and standard Step wiring of the active Graph Toolkit chapter to the process.
    /// </summary>
    [GraphToolbarElement("VRBuilder/ApplyConnections", typeof(ChapterPreviewGraph))]
    internal sealed class ApplyConnectionsToolbar : EditorToolbarButton, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public ApplyConnectionsToolbar()
        {
            text = "Apply Connections";
            tooltip = "Apply the chapter entry and existing standard Step connections to the process.";
            clicked += () => ProcessGraphCommands.Apply(containerWindow, ChapterConnectionEditing.CreateCommand);
        }
    }
}
