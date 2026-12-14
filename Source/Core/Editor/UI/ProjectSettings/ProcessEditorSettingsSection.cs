using System;
using UnityEngine;
using VRBuilder.Core.Editor.Settings;

namespace VRBuilder.Core.Editor.UI.ProjectSettings
{
    /// <summary>
    /// Project settings for the Process Editor.
    /// </summary>
    public class ProcessEditorSettingsSection : IProjectSettingsSection
    {
        public string Title => "Process Editor";

        public Type TargetPageProvider => typeof(BuilderPageProvider);

        public int Priority => 950;

        public void OnGUI(string searchContext)
        {
            BuilderProjectSettings projectSettings = BuilderProjectSettings.Load();
            projectSettings.ShowNodeDescriptions = GUILayout.Toggle(
                projectSettings.ShowNodeDescriptions,
                "Show node descriptions in the Process Editor",
                BuilderEditorStyles.Toggle);
        }
    }
}
