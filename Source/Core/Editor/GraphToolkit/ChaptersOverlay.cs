using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Editor.UI.Windows;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// A dockable, collapsible navigator beside Graph Toolkit's built-in panels.
    /// </summary>
    [Overlay(defaultDisplay = true, defaultDockZone = DockZone.LeftColumn)]
    internal sealed class ChaptersOverlay : Overlay
    {
        internal ChaptersOverlay()
        {
            displayName = "Chapters";
            defaultSize = new Vector2(210, 240);
            minSize = new Vector2(140, 100);
            maxSize = Vector2.positiveInfinity;
        }

        public override VisualElement CreatePanelContent()
        {
            VisualElement panel = new VisualElement();
            panel.style.flexGrow = 1;
            Button manage = new Button { name = "vrbuilder-manage-process" };
            manage.clicked += () => ShowManagementMenu(manage, ActiveRoot()?.Id ?? Guid.Empty);
            panel.Add(manage);
            ChaptersTree tree = new ChaptersTree(id => ChapterNavigationToolbar.RequestChapter(
                (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph, GlobalEditorHandler.GetCurrentProcess(), id),
                id => ChapterNavigationView.InspectTreeEntry(id), ShowChapterMenu);
            panel.Add(tree);
            Foldout overview = new Foldout { text = "Connection overview", value = false, name = "vrbuilder-connection-overview" };
            Label overviewText = new Label();
            overviewText.style.whiteSpace = WhiteSpace.Normal;
            ScrollView connections = new ScrollView();
            connections.style.maxHeight = 120;
            connections.Add(overviewText);
            overview.Add(connections);
            panel.Add(overview);
            Refresh();
            panel.schedule.Execute(Refresh).Every(250);
            return panel;

            void Refresh()
            {
                IChapter active = ((containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph)?.GetActiveChapter();
                IProcess process = active == null ? null : GlobalEditorHandler.GetCurrentProcess();
                tree.Refresh(process, active);
                manage.text = (process?.Data.Name ?? "Process") + " ▾";
                manage.tooltip = "Manage process and chapters";
                manage.SetEnabled(process != null && !EditorApplication.isPlayingOrWillChangePlaymode);
                int index = process?.Data.Chapters.IndexOf(ActiveRoot()) ?? -1;
                overview.style.display = index >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (overview.value && index >= 0)
                {
                    overviewText.text = FormatConnections("Incoming", ProcessMenuView.GetIncomingConnections(process, index), "Previous Chapter") +
                        "\n" + FormatConnections("Outgoing", ProcessMenuView.GetOutgoingConnections(process, index), "Next Chapter");
                }

                string FormatConnections(string heading, IDictionary<Guid, int> counts, string implicitName)
                {
                    return heading + (counts.Count == 0 ? "\nNone" : "\n" + string.Join("\n", counts.Select(pair =>
                        (process.Data.Chapters.FirstOrDefault(chapter => chapter.Id == pair.Key)?.Data.Name ?? implicitName) + $" ({pair.Value})")));
                }
            }
        }

        private IChapter ActiveRoot()
        {
            IChapter chapter = ((containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph)?.GetActiveChapter();
            return chapter == null ? null :
                ChapterNavigationToolbar.ResolveChapterRoute(GlobalEditorHandler.GetCurrentProcess(), chapter.Id)?.FirstOrDefault();
        }

        private void ShowChapterMenu(VisualElement anchor, Guid id)
        {
            if (GlobalEditorHandler.GetCurrentProcess()?.Data.Chapters.Any(chapter => chapter.Id == id) == true)
            {
                ShowManagementMenu(anchor, id);
            }
        }

        private void ShowManagementMenu(VisualElement anchor, Guid chapterId)
        {
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (process == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Rename Process…"), false, () =>
            {
                if (((containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph)?.GetActiveChapter() is IChapter active &&
                    GlobalEditorHandler.GetCurrentProcess() == process &&
                    ProcessGraphCommands.Save((ChapterPreviewGraph)((IGraphWindow)containerWindow).Graph, active, onlyIfModified: true))
                {
                    Rect rect = anchor.worldBound;
                    rect.position += containerWindow.position.position + new Vector2(0, rect.height);
                    rect.width = Mathf.Max(180, rect.width);
                    RenameProcessPopup.Open(process, rect, Vector2.zero, containerWindow);
                }
            });
            menu.AddItem(new GUIContent("Add Chapter"), false, () =>
                ProcessGraphCommands.Apply(containerWindow, ChapterManagement.CreateAddCommand));
            IChapter chapter = process.Data.Chapters.FirstOrDefault(item => item.Id == chapterId);
            if (chapter != null)
            {
                int index = process.Data.Chapters.IndexOf(chapter);
                menu.AddSeparator(string.Empty);
                menu.AddItem(new GUIContent("Duplicate Chapter"), false, () =>
                    ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter active, out string message) =>
                        ChapterManagement.CreateDuplicateCommand(graph, active, chapter, out message)));
                AddMove("Move Chapter Up", -1, index > 0);
                AddMove("Move Chapter Down", 1, index + 1 < process.Data.Chapters.Count);
                if (process.Data.Chapters.Count <= 1)
                {
                    menu.AddDisabledItem(new GUIContent("Delete Chapter…"));
                }
                else
                {
                    menu.AddItem(new GUIContent("Delete Chapter…"), false, () => ConfirmDelete(process, chapter));
                }
            }
            menu.ShowAsContext();

            void AddMove(string label, int direction, bool enabled)
            {
                GUIContent item = new GUIContent(label);
                if (enabled)
                {
                    menu.AddItem(item, false, () =>
                        ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter active, out string message) =>
                            ChapterManagement.CreateMoveCommand(chapter, direction, out message)));
                }
                else
                {
                    menu.AddDisabledItem(item);
                }
            }
        }

        private void ConfirmDelete(IProcess process, IChapter chapter)
        {
            string[] affected = ChapterManagement.GetAffectedEndChapters(process, chapter).ToArray();
            if (affected.Length == 0)
            {
                if (EditorUtility.DisplayDialog("Delete Chapter", $"Delete “{chapter.Data.Name}” and its Steps?", "Delete", "Cancel"))
                {
                    Delete(null);
                }
                return;
            }

            if (!EditorUtility.DisplayDialog("Choose a Replacement Chapter",
                "The following End Chapter nodes will be retargeted:\n\n" + string.Join("\n", affected), "Choose Replacement", "Cancel"))
            {
                return;
            }
            var replacements = new GenericMenu();
            for (int index = 0; index < process.Data.Chapters.Count; index++)
            {
                IChapter replacement = process.Data.Chapters[index];
                if (replacement != chapter)
                {
                    replacements.AddItem(new GUIContent($"{index + 1}. {(replacement.Data.Name ?? string.Empty).Replace('/', '∕')}"),
                        false, () => Delete(replacement));
                }
            }
            replacements.ShowAsContext();

            void Delete(IChapter replacement)
            {
                ProcessGraphCommands.Apply(containerWindow, (ChapterPreviewGraph graph, IChapter active, out string message) =>
                    ChapterManagement.CreateDeleteCommand(graph, active, chapter, replacement, out message));
            }
        }
    }

    /// <summary>
    /// Shows the live chapter hierarchy and selects the chapter only after navigation succeeds.
    /// </summary>
    internal sealed class ChaptersTree : TreeView
    {
        private readonly Action<Guid> requestChapter;
        private readonly Action<Guid> inspect;
        private (Guid Id, string Name, int Depth)[] chapters = Array.Empty<(Guid, string, int)>();
        private readonly HashSet<Guid> steps = new HashSet<Guid>();
        private object validationReport;
        private Guid inspectedStep;
        private int activeRow = -1;

        internal ChaptersTree(Action<Guid> requestChapter, Action<Guid> inspect = null, Action<VisualElement, Guid> manage = null)
        {
            this.requestChapter = requestChapter;
            this.inspect = inspect;
            name = "vrbuilder-chapters-tree";
            style.flexGrow = 1;
            fixedItemHeight = 20;
            makeItem = () =>
            {
                Label label = new Label();
                label.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button == 1 && label.userData is Guid menuId)
                    {
                        manage?.Invoke(label, menuId);
                    }
                    if (evt.button == 0 && activeRow >= 0 && label.userData is Guid id && chapters[activeRow].Id == id)
                    {
                        inspect?.Invoke(id);
                    }
                });
                return label;
            };
            bindItem = (element, index) =>
            {
                var row = GetItemDataForIndex<(Guid Id, string Name, int Depth)>(index);
                ((Label)element).text = row.Name;
                element.userData = row.Id;
                IProcess process = GlobalEditorHandler.GetCurrentProcess();
                IChapter chapter = row.Depth == 0 ? process?.Data.Chapters.FirstOrDefault(item => item.Id == row.Id) : null;
                var validation = EditorConfigurator.Instance.Validation;
                if (chapter != null && validation.IsAllowedToValidate() && validation.LastReport != null &&
                    validation.LastReport.GetEntriesFor(validation.ContextResolver.FindContext(chapter.Data, process)).Count > 0)
                {
                    ((Label)element).text = "⚠ " + row.Name;
                    element.tooltip = "This chapter has process validation findings.";
                }
                else
                {
                    element.tooltip = string.Empty;
                }
            };
            selectionChanged += NavigateSelected;
        }

        internal void Refresh(IProcess process, IChapter active)
        {
            var current = new List<(Guid Id, string Name, int Depth)>();
            steps.Clear();
            if (process != null)
            {
                var ancestors = new HashSet<IChapter>();
                foreach (IChapter chapter in process.Data.Chapters)
                {
                    AddChapter(chapter, string.Empty, 0, ancestors, current);
                }
            }
            int selected = current.FindIndex(chapter => chapter.Id == active?.Id);
            bool changed = !chapters.SequenceEqual(current);
            if (changed)
            {
                chapters = current.ToArray();
                int index = 0;
                SetRootItems(BuildTree(0, ref index));
                ExpandAll();
            }
            object report = process == null ? null : EditorConfigurator.Instance.Validation.LastReport;
            if (!ReferenceEquals(report, validationReport))
            {
                validationReport = report;
                RefreshItems();
            }

            if (changed || activeRow != selected)
            {
                activeRow = selected;
                SelectActiveRow();
                if (activeRow >= 0)
                {
                    ScrollToItemById(activeRow);
                }
            }
        }

        private void AddChapter(IChapter chapter, string suffix, int depth, HashSet<IChapter> ancestors,
            List<(Guid Id, string Name, int Depth)> rows, string groupName = null)
        {
            if (chapter == null || !ancestors.Add(chapter))
            {
                return;
            }

            string name = string.IsNullOrEmpty(chapter.Data.Name) ? "Unnamed chapter" : chapter.Data.Name;
            if (!string.IsNullOrEmpty(groupName))
            {
                name = groupName;
            }
            rows.Add((chapter.Id, name + suffix, depth));
            foreach (IStep step in chapter.Data.Steps.Where(step => step != null))
            {
                foreach (IBehavior behavior in step.Data.Behaviors.Data.Behaviors)
                {
                    if (behavior is ExecuteChapterBehavior group)
                    {
                        AddChapter(group.Data.Chapter, " · Step Group", depth + 1, ancestors, rows, step.Data.Name);
                    }
                    else if (behavior is ExecuteChaptersBehavior parallel)
                    {
                        steps.Add(step.Id);
                        rows.Add((step.Id, $"{step.Data.Name} · Parallel Execution", depth + 1));
                        foreach (SubChapter path in parallel.Data.SubChapters)
                        {
                            AddChapter(path?.Chapter, path?.IsOptional == true ? " (Optional)" : string.Empty,
                                depth + 2, ancestors, rows);
                        }
                    }
                }
            }
            ancestors.Remove(chapter);
        }

        private List<TreeViewItemData<(Guid Id, string Name, int Depth)>> BuildTree(int depth, ref int index)
        {
            var children = new List<TreeViewItemData<(Guid Id, string Name, int Depth)>>();
            while (index < chapters.Length && chapters[index].Depth == depth)
            {
                int row = index++;
                var descendants = index < chapters.Length && chapters[index].Depth == depth + 1
                    ? BuildTree(depth + 1, ref index)
                    : null;
                children.Add(new TreeViewItemData<(Guid Id, string Name, int Depth)>(row, chapters[row], descendants));
            }
            return children;
        }

        private void NavigateSelected(IEnumerable<object> _)
        {
            int target = selectedIndex < 0 ? -1 : GetIdForIndex(selectedIndex);
            if (target == activeRow)
            {
                if (target >= 0)
                {
                    inspectedStep = Guid.Empty;
                    inspect?.Invoke(chapters[target].Id);
                }
                return;
            }

            if (target >= 0 && target < chapters.Length && steps.Contains(chapters[target].Id))
            {
                inspectedStep = chapters[target].Id;
                inspect?.Invoke(inspectedStep);
                return;
            }

            // Keep the confirmed row selected during the save prompt and after a cancellation.
            inspectedStep = Guid.Empty;
            SelectActiveRow();
            if (target >= 0 && target < chapters.Length && chapters[target].Id != Guid.Empty)
            {
                Guid id = chapters[target].Id;
                requestChapter(id);
                if (GlobalEditorHandler.GetCurrentChapter()?.Id == id)
                {
                    inspect?.Invoke(id);
                }
            }
        }

        private void SelectActiveRow()
        {
            int row = inspectedStep != Guid.Empty ? Array.FindIndex(chapters, item => item.Id == inspectedStep) : activeRow;
            SetSelectionByIdWithoutNotify(row < 0 ? Array.Empty<int>() : new[] { row });
        }
    }
}
