using System;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Settings;

namespace VRBuilder.Core.Editor.UI.ProjectSettings
{
    /// <summary>
    /// Advanced Inspector settings for process scene objects.
    /// </summary>
    public class AdvancedSettingsSection : IProjectSettingsSection
    {
        public string Title => "Advanced";

        public Type TargetPageProvider => typeof(BuilderPageProvider);

        public int Priority => 1000;

        public void OnGUI(string searchContext)
        {
            AdvancedSettings config = AdvancedSettings.Instance;

            EditorGUI.BeginChangeCheck();

            config.ShowExpertInfo = GUILayout.Toggle(
                config.ShowExpertInfo,
                "Show object IDs in the Inspector of Process Scene Objects",
                BuilderEditorStyles.Toggle);

            if (EditorGUI.EndChangeCheck())
            {
                config.Save();
            }
        }
    }
}
