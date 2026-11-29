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
    /// Navigates the active process by chapter identity, including the chapters of composite Steps.
    /// </summary>
    [GraphToolbarElement("VRBuilder/NavigateChapter", typeof(ChapterPreviewGraph), 200)]
    internal sealed class ChapterNavigationToolbar : EditorToolbarDropdown, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public ChapterNavigationToolbar()
        {
            text = "Chapter";
            tooltip = "Open another chapter of the loaded VR Builder process.";
            clicked += ShowChapters;
        }

        private void ShowChapters()
        {
            GenericMenu menu = new GenericMenu();
            ChapterPreviewGraph graph = (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph;
            IChapter current = graph?.GetActiveChapter();
            if (current == null)
            {
                menu.AddDisabledItem(new GUIContent("Open the chapter in the experimental Process Editor"));
                menu.ShowAsContext();
                return;
            }

            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            menu.AddItem(new GUIContent("Reload Chapter from Process"), false, () =>
            {
                if (graph.GetActiveChapter() == current)
                {
                    ChapterPreview.Reload(graph, current);
                }
            });
            menu.AddSeparator(string.Empty);
            int index = 0;
            foreach (IChapter[] route in ProcessStepSearch.EnumerateChapterRoutes(process))
            {
                IChapter chapter = route.Last();
                Guid chapterId = chapter.Id;
                string path = string.Join(" › ", route.Select(part => (part.Data.Name ?? string.Empty).Replace('/', '∕')));
                menu.AddItem(new GUIContent($"{++index}. {path}"), chapter == current, () =>
                {
                    if (GlobalEditorHandler.GetCurrentProcess() == process && graph.GetActiveChapter() != null)
                    {
                        IChapter liveChapter = ResolveChapter(process, chapterId);
                        if (liveChapter != null)
                        {
                            GlobalEditorHandler.RequestNewChapter(liveChapter);
                        }
                    }
                });
            }

            menu.ShowAsContext();
        }

        internal static IChapter ResolveChapter(IProcess process, Guid id)
        {
            return ProcessStepSearch.EnumerateChapterRoutes(process).Select(route => route.Last())
                .FirstOrDefault(chapter => chapter.Id == id);
        }
    }
}
