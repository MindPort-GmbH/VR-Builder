using System;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.Settings;
using VRBuilder.Core.Settings;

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
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8);
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Label("Editor Interface", EditorStyles.boldLabel);
                    DrawEditorInterface();
                    GUILayout.Space(4);
                    GUILayout.Label("Automatic Setup", EditorStyles.boldLabel);
                    DrawAutomaticSetup();
                }
            }
        }

        private static void DrawEditorInterface()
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

        private static void DrawAutomaticSetup()
        {
            AdvancedSettings config = AdvancedSettings.Instance;
            EditorGUI.BeginChangeCheck();

            config.AutoAddProcessSceneObject = GUILayout.Toggle(
                config.AutoAddProcessSceneObject,
                "Automatically add Process Scene Object components to objects dragged into the Step Inspector",
                BuilderEditorStyles.Toggle);
            config.AutoAddProperties = GUILayout.Toggle(
                config.AutoAddProperties,
                "Automatically add missing required properties in the Step Inspector",
                BuilderEditorStyles.Toggle);

            if (EditorGUI.EndChangeCheck())
            {
                config.Save();
            }
        }
    }
}
