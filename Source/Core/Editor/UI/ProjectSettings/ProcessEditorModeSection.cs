using System;
using UnityEditor;
using UnityEngine;

namespace VRBuilder.Core.Editor.UI.ProjectSettings
{
    /// <summary>
    /// Exposes the process editor preference independently of the Step Inspector preference.
    /// </summary>
    internal sealed class ProcessEditorModeSection : IProjectSettingsSection
    {
        public string Title => "Process Editor";
        public Type TargetPageProvider => typeof(BuilderPageProvider);
        public int Priority => 910;

        public void OnGUI(string searchContext)
        {
            bool supported = ProcessEditorMode.GraphToolkit != null;
            using (new EditorGUI.DisabledScope(!supported))
            {
                bool current = ProcessEditorMode.UseGraphToolkit;
                bool requested = GUILayout.Toggle(current, "Use Graph Toolkit Process Editor (experimental)", BuilderEditorStyles.Toggle);
                if (requested != current)
                {
                    GlobalEditorHandler.TrySetProcessEditorMode(requested);
                }
            }

            if (!supported)
            {
                EditorGUILayout.HelpBox("The Graph Toolkit Process Editor requires Unity 6.6 or a newer editor.", MessageType.Info);
            }
        }
    }
}
