using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using VRBuilder.Core.Behaviors;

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
            ChaptersTree tree = new ChaptersTree(id => ChapterNavigationToolbar.RequestChapter(
                (containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph, GlobalEditorHandler.GetCurrentProcess(), id),
                id => ChapterNavigationView.InspectTreeEntry(id));
            Refresh();
            tree.schedule.Execute(Refresh).Every(500);
            return tree;

            void Refresh()
            {
                IChapter active = ((containerWindow as IGraphWindow)?.Graph as ChapterPreviewGraph)?.GetActiveChapter();
                tree.Refresh(active == null ? null : GlobalEditorHandler.GetCurrentProcess(), active);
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
        private Guid inspectedStep;
        private int activeRow = -1;

        internal ChaptersTree(Action<Guid> requestChapter, Action<Guid> inspect = null)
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
