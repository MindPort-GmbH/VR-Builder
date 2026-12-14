using UnityEditor;

namespace VRBuilder.Core.Editor
{
    internal static class ProcessEditorMode
    {
        internal const string PreferenceKey = "VRBuilder.ProcessEditor.UseGraphToolkit";

        internal static IGraphToolkitProcessView GraphToolkit { get; set; }

        internal static bool UseGraphToolkit => GraphToolkit != null && EditorPrefs.GetBool(PreferenceKey, false);
    }

    // The version-gated assembly supplies the native Unity window through this contract.
    internal interface IGraphToolkitProcessView
    {
        bool IsOpen { get; }
        bool Open(IChapter chapter);
        bool ConfirmLeavingChapter(IChapter chapter);
        void RefreshStep(IChapter chapter, IStep step);
        void RememberSelection(IChapter chapter, IStep step);
        bool Close();
    }
}
