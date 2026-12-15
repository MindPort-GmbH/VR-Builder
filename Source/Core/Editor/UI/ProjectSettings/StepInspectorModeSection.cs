using System;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.Settings;

namespace VRBuilder.Core.Editor.UI.ProjectSettings
{
    /// <summary>
    /// Process authoring settings for the Process Editor and Step Inspector.
    /// </summary>
    public class StepInspectorModeSection : IProjectSettingsSection
    {
        public string Title => "Process Authoring";

        public Type TargetPageProvider => typeof(BuilderPageProvider);

        public int Priority => 900;

        public void OnGUI(string searchContext)
        {
            BuilderProjectSettings projectSettings = BuilderProjectSettings.Load();
            projectSettings.ShowNodeDescriptions = GUILayout.Toggle(
                projectSettings.ShowNodeDescriptions,
                "Show node descriptions in the Process Editor",
                BuilderEditorStyles.Toggle);

            EditorGUI.BeginChangeCheck();

            bool useUITK = GUILayout.Toggle(
                StepInspectorModeState.UseUITK,
                "Use UI Toolkit Step Inspector (experimental)",
                BuilderEditorStyles.Toggle);

            if (EditorGUI.EndChangeCheck())
            {
                StepInspectorModeState.UseUITK = useUITK;
                GlobalEditorHandler.ApplyStepInspectorMode();
            }
        }
    }
}
