using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Applies Step names from the native graph inspector.
    /// </summary>
    [GraphToolbarElement("VRBuilder/ApplyStepNames", typeof(ChapterPreviewGraph))]
    internal sealed class ApplyStepNamesToolbar : EditorToolbarButton, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public ApplyStepNamesToolbar()
        {
            text = "Apply Step Names";
            tooltip = "Apply Step names entered in the Graph Toolkit inspector.";
            clicked += () => ProcessGraphCommands.Apply(containerWindow, ChapterNameEditing.CreateCommand);
        }
    }
}
