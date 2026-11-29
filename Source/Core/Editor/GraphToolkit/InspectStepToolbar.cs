using System;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using VRBuilder.Core.Editor.UI.GraphView;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Selects a live step from the generated graph using its process identity.
    /// </summary>
    [GraphToolbarElement("VRBuilder/InspectStep", typeof(ChapterPreviewGraph))]
    internal sealed class InspectStepToolbar : EditorToolbarDropdown, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public InspectStepToolbar()
        {
            text = "Inspect Step";
            tooltip = "Open a step in the configured VR Builder Step Inspector.";
            clicked += ShowSteps;
        }

        private void ShowSteps()
        {
            GenericMenu menu = new GenericMenu();
            if (!ProcessEditorMode.UseGraphToolkit)
            {
                menu.AddDisabledItem(new GUIContent("Enable the Graph Toolkit Process Editor in Project Settings"));
                menu.ShowAsContext();
                return;
            }

            IChapter chapter = GlobalEditorHandler.GetCurrentChapter();
            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            if (graph == null || !graph.Displays(chapter))
            {
                menu.AddDisabledItem(new GUIContent("Open a chapter in the Graph Toolkit Process Editor"));
                menu.ShowAsContext();
                return;
            }

            menu.AddItem(new GUIContent("Search Process…"), false, ProcessStepSearchProvider.Show);
            if (chapter.Data.Steps.Count > 0)
            {
                menu.AddSeparator(string.Empty);
            }

            for (int index = 0; index < chapter.Data.Steps.Count; index++)
            {
                IStep step = chapter.Data.Steps[index];
                Guid stepId = step.Id;
                string name = (step.Data.Name ?? string.Empty).Replace('/', '∕');
                menu.AddItem(new GUIContent($"{index + 1}. {name}"), GlobalEditorHandler.GetCurrentStep() == step,
                    () => SelectStep(graph, stepId));
            }

            menu.ShowAsContext();
        }

        internal static void SelectStep(ChapterPreviewGraph graph, Guid stepId)
        {
            IChapter chapter = GlobalEditorHandler.GetCurrentChapter();
            if (!ProcessEditorMode.UseGraphToolkit || !graph.Displays(chapter))
            {
                return;
            }

            IStep step = chapter.Data.Steps.FirstOrDefault(candidate => candidate.Id == stepId);
            if (step != null)
            {
                GlobalEditorHandler.ChangeCurrentStep(step);
            }
        }
    }
}
