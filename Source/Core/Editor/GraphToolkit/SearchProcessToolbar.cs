using Unity.GraphToolkit.Editor;
using UnityEditor.Toolbars;
using VRBuilder.Core.Editor.UI.GraphView;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens the process-wide Step search.
    /// </summary>
    [GraphToolbarElement("VRBuilder/SearchProcess", typeof(ChapterPreviewGraph), 400)]
    internal sealed class SearchProcessToolbar : EditorToolbarButton
    {
        public SearchProcessToolbar()
        {
            text = "Search Process…";
            tooltip = "Search for a Step in the current process.";
            clicked += ProcessStepSearchProvider.Show;
        }
    }
}
