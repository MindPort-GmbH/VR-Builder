using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using VRBuilder.Core.Editor.UI.GraphView;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Navigates between the top-level chapters of the active process.
    /// </summary>
    [GraphToolbarElement("VRBuilder/NavigateChapter", typeof(ChapterPreviewGraph), 200)]
    internal sealed class ChapterNavigationToolbar : EditorToolbarDropdown, IAccessContainerWindow
    {
        public EditorWindow containerWindow { get; set; }

        public ChapterNavigationToolbar()
        {
            text = "Chapter";
            tooltip = "Open a top-level chapter of the loaded VR Builder process.";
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
            foreach ((Guid id, string label) in TopLevelChoices(process))
            {
                menu.AddItem(new GUIContent(label), id == current.Id, () => RequestChapter(graph, process, id));
            }

            menu.ShowAsContext();
        }

        internal static IEnumerable<(Guid Id, string Label)> TopLevelChoices(IProcess process)
        {
            return process.Data.Chapters.Where(chapter => chapter != null).Select((chapter, index) =>
                (chapter.Id, $"{index + 1}. {(chapter.Data.Name ?? string.Empty).Replace('/', '∕')}"));
        }

        internal static void RequestChapter(ChapterPreviewGraph graph, IProcess process, Guid chapterId)
        {
            if (graph?.GetActiveChapter() == null || GlobalEditorHandler.GetCurrentProcess() != process)
            {
                return;
            }

            IChapter chapter = ResolveChapter(process, chapterId);
            if (chapter != null)
            {
                GlobalEditorHandler.RequestNewChapter(chapter);
            }
        }

        internal static IChapter ResolveChapter(IProcess process, Guid id)
        {
            return ResolveChapterRoute(process, id)?.Last();
        }

        internal static IChapter[] ResolveChapterRoute(IProcess process, Guid id)
        {
            return ProcessStepSearch.EnumerateChapterRoutes(process).FirstOrDefault(route => route[^1].Id == id);
        }
    }
}
