using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Attaches the Chapters overlay and navigation buttons to the generated chapter window.
    /// </summary>
    internal sealed class ChapterNavigationView
    {
        private const string LinksName = "vrbuilder-child-chapter-links";
        private const string BreadcrumbsName = "vrbuilder-chapter-breadcrumbs";
        private const string ChaptersToggleName = "vrbuilder-chapters-toggle";
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Assembly Toolkit = typeof(IGraphWindow).Assembly;
        // GTK has no public API for adding controls to its node views.
        private static readonly PropertyInfo NativeNodeModel = Toolkit.GetType("Unity.GraphToolkit.Editor.NodeView")
            ?.GetProperty("NodeModel", Instance);
        private static readonly PropertyInfo NativeUserNode = Toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.IUserNodeModelImp")
            ?.GetProperty("Node", Instance);

        private readonly EditorWindow window;
        private readonly Dictionary<Guid, IStep> steps = new Dictionary<Guid, IStep>();

        private ChapterNavigationView(EditorWindow window)
        {
            this.window = window;
        }

        internal static void Attach(EditorWindow window, SaveData chaptersLayout = null)
        {
            VisualElement root = window.rootVisualElement;
            root.schedule.Execute(() =>
            {
                if (window == null || (window as IGraphWindow)?.Graph is not ChapterPreviewGraph ||
                    window.overlayCanvas.overlays.OfType<ChaptersOverlay>().Any())
                {
                    return;
                }

                ChaptersOverlay chapters = new ChaptersOverlay();
                window.overlayCanvas.Add(chapters);
                if (chaptersLayout != null)
                {
                    // Unity hides the root during restore. Start hidden so restoring a visible panel
                    // goes through the display setter and shows the root again.
                    chapters.displayed = false;
                    window.overlayCanvas.RestoreOverlay(chapters, chaptersLayout);
                }
                root.schedule.Execute(() => RefreshWindowControls(window, chapters)).Every(150);
                if (NativeNodeModel != null && NativeUserNode != null)
                {
                    ChapterNavigationView navigation = new ChapterNavigationView(window);
                    // GTK can recreate or cull node elements as the graph is edited or panned.
                    root.schedule.Execute(navigation.UpdateNodeLinks).Every(250);
                }
            });
        }

        private static void RefreshWindowControls(EditorWindow window, ChaptersOverlay chapters)
        {
            if (window == null || (window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph)
            {
                return;
            }

            // Unity may recreate this internal control when the overlay is rebuilt.
            var assetManagement = window.overlayCanvas.overlays.FirstOrDefault(overlay => overlay.displayName == "Asset Management");
            VisualElement nativeSave = assetManagement?.rootVisualElement.Query<VisualElement>()
                .Where(element => element.GetType().Name == "SaveButton").First();
            if (nativeSave != null && nativeSave.style.display != DisplayStyle.None)
            {
                nativeSave.style.display = DisplayStyle.None;
            }
            RefreshChaptersToggle(window, chapters);
            RefreshBreadcrumbs(window, graph);
            RefreshInspectorDescription(window);
        }

        private static void RefreshChaptersToggle(EditorWindow window, ChaptersOverlay chapters)
        {
            if (!window.TryGetOverlay("gtf-panel-toggles-toolbar", out Overlay panels) ||
                panels.rootVisualElement.Q<OverlayToolbar>() is not OverlayToolbar toolbar ||
                toolbar.Q(ChaptersToggleName) != null)
            {
                return;
            }

            EditorToolbarToggle toggle = new EditorToolbarToggle("Chapters") { name = ChaptersToggleName, tooltip = "Chapters" };
            toggle.RegisterValueChangedCallback(evt => chapters.displayed = evt.newValue);
            toggle.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                chapters.displayedChanged += toggle.SetValueWithoutNotify;
                toggle.SetValueWithoutNotify(chapters.displayed);
            });
            toggle.RegisterCallback<DetachFromPanelEvent>(_ => chapters.displayedChanged -= toggle.SetValueWithoutNotify);
            toolbar.Add(toggle);
        }

        private static void RefreshBreadcrumbs(EditorWindow window, ChapterPreviewGraph graph)
        {
            if (graph.GetActiveChapter() is not IChapter chapter ||
                !window.TryGetOverlay("gtf-breadcrumbs", out Overlay navigation))
            {
                return;
            }

            ToolbarBreadcrumbs breadcrumbs = navigation.rootVisualElement.Q<ToolbarBreadcrumbs>(BreadcrumbsName);
            if (breadcrumbs == null)
            {
                // Unity supplies the original breadcrumb from the generated graph asset name.
                ToolbarBreadcrumbs native = navigation.rootVisualElement.Q<ToolbarBreadcrumbs>();
                if (native == null)
                {
                    return;
                }

                breadcrumbs = new ToolbarBreadcrumbs { name = BreadcrumbsName };
                VisualElement parent = native.parent;
                parent.Insert(parent.IndexOf(native), breadcrumbs);
                native.RemoveFromHierarchy();
            }

            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            IChapter[] route = ChapterNavigationToolbar.ResolveChapterRoute(process, chapter.Id) ?? new[] { chapter };
            var path = route.Select(item => (item.Id, Label: string.IsNullOrEmpty(item.Data.Name) ? "Unnamed chapter" : item.Data.Name))
                .ToArray();
            if (breadcrumbs.userData is ValueTuple<IProcess, (Guid, string)[]> previous &&
                ReferenceEquals(process, previous.Item1) && path.SequenceEqual(previous.Item2))
            {
                return;
            }

            breadcrumbs.Clear();
            breadcrumbs.userData = (process, path);
            foreach ((Guid id, string label) in path)
            {
                breadcrumbs.PushItem(label, () =>
                {
                    if (id != graph.GetActiveChapter()?.Id)
                    {
                        ChapterNavigationToolbar.RequestChapter(graph, process, id);
                    }
                });
            }
        }

        private static void RefreshInspectorDescription(EditorWindow window)
        {
            const string fieldName = "vr-builder-step-description";
            if (window == null || !window.TryGetOverlay("gtf-inspector", out var inspector) ||
                !inspector.displayed || inspector.collapsed)
            {
                return;
            }

            IChapter chapter = ((window as IGraphWindow)?.Graph as ChapterPreviewGraph)?.GetActiveChapter();
            IStep step = GlobalEditorHandler.GetCurrentStep();
            VisualElement root = inspector.rootVisualElement;
            TextField field = root.Q<TextField>(fieldName);
            TextField nameField = root.Query<TextField>().Where(candidate => candidate.label == "Step name").First();
            Label nameLabel = root.Query<Label>().Where(label => label.text == "Step name").First();
            VisualElement nameRow = nameField ?? (VisualElement)nameLabel?.GetFirstAncestorOfType<TextField>();
            if (nameRow != null)
            {
                nameRow = nameRow.GetFirstAncestorOfType<PropertyField>() ?? nameRow;
            }
            else if (nameLabel != null)
            {
                nameRow = nameLabel.GetFirstAncestorOfType<PropertyField>() ?? nameLabel.parent;
            }

            ScrollView inspectorContent = root.Q<ScrollView>(className: "model-inspector-view__container");
            VisualElement content = nameRow?.parent ?? inspectorContent?.contentContainer;
            if (chapter == null || step == null || !chapter.Data.Steps.Contains(step) || content == null)
            {
                field?.RemoveFromHierarchy();
                return;
            }

            if (field == null)
            {
                field = new TextField("Step description") { name = fieldName, isDelayed = true, multiline = true };
                field.style.whiteSpace = WhiteSpace.Normal;
                field.RegisterValueChangedCallback(evt =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode || field.userData is not IStep editedStep ||
                        GlobalEditorHandler.GetCurrentStep() != editedStep ||
                        GlobalEditorHandler.GetCurrentChapter() is not IChapter editedChapter ||
                        !editedChapter.Data.Steps.Contains(editedStep))
                    {
                        return;
                    }

                    string previous = editedStep.Data.Description;
                    string description = evt.newValue;
                    if (description != (previous ?? string.Empty))
                    {
                        RevertableChangesHandler.Do(new ProcessCommand(
                            () => SetDescription(description),
                            () => SetDescription(previous)));
                    }

                    void SetDescription(string value)
                    {
                        editedStep.Data.Description = value;
                        if (GlobalEditorHandler.GetCurrentStep() == editedStep)
                        {
                            GlobalEditorHandler.CurrentStepModified(editedStep);
                        }
                        else if (GlobalEditorHandler.GetCurrentChapter() == editedChapter)
                        {
                            ProcessEditorMode.GraphToolkit.RefreshStep(editedChapter, editedStep);
                        }
                    }
                });
            }
            int position = nameRow == null ? content.childCount : content.IndexOf(nameRow) + 1;
            if (field.parent != content || (nameRow != null && content.IndexOf(field) != position))
            {
                field.RemoveFromHierarchy();
                content.Insert(nameRow == null ? content.childCount : content.IndexOf(nameRow) + 1, field);
            }
            field.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
            string currentDescription = step.Data.Description ?? string.Empty;
            if (field.userData != step || field.value != currentDescription)
            {
                field.SetValueWithoutNotify(currentDescription);
                field.userData = step;
            }
        }

        private void UpdateNodeLinks()
        {
            if (window == null || (window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph ||
                graph.GetActiveChapter() is not IChapter chapter)
            {
                return;
            }

            steps.Clear();
            foreach (IStep step in chapter.Data.Steps)
            {
                if (step != null)
                {
                    steps.TryAdd(step.Id, step);
                }
            }

            window.rootVisualElement.Query<VisualElement>(className: "ge-node").ForEach(nodeView =>
            {
                if (!NativeNodeModel.DeclaringType.IsInstanceOfType(nodeView))
                {
                    return;
                }

                object model = NativeNodeModel.GetValue(nodeView);
                if (model != null && NativeUserNode.DeclaringType.IsInstanceOfType(model) &&
                    NativeUserNode.GetValue(model) is ChapterStepNode node && Guid.TryParseExact(node.StepId, "N", out Guid stepId) &&
                    steps.TryGetValue(stepId, out IStep step))
                {
                    UpdateButtons(nodeView, step);
                }
            });
        }

        private void UpdateButtons(VisualElement nodeView, IStep step)
        {
            VisualElement links = nodeView.Q(LinksName);
            var destinations = GetDestinations(step).ToArray();
            if (destinations.Length == 0)
            {
                links?.RemoveFromHierarchy();
                return;
            }

            if (links?.userData is ValueTuple<Guid, string, bool>[] previous && previous.SequenceEqual(destinations))
            {
                return;
            }

            if (links == null)
            {
                links = new VisualElement { name = LinksName };
                nodeView.Add(links);
            }

            links.Clear();
            links.userData = destinations;
            foreach ((Guid id, string label, bool isGroup) in destinations)
            {
                Button button = new Button(() => ChapterNavigationToolbar.RequestChapter(
                    (window as IGraphWindow)?.Graph as ChapterPreviewGraph, GlobalEditorHandler.GetCurrentProcess(), id))
                {
                    name = isGroup ? "vrbuilder-open-group" : "vrbuilder-open-parallel-path",
                    text = label,
                    userData = id
                };
                // The node drag and selection handlers listen for mouse events on ancestors.
                button.RegisterCallback<MouseDownEvent>(evt => evt.StopPropagation());
                button.RegisterCallback<MouseUpEvent>(evt => evt.StopPropagation());
                links.Add(button);
            }
        }

        private static IEnumerable<(Guid Id, string Label, bool IsGroup)> GetDestinations(IStep step)
        {
            foreach (IBehavior behavior in step.Data.Behaviors.Data.Behaviors)
            {
                if (behavior is ExecuteChapterBehavior group && group.Data.Chapter is IChapter groupChapter)
                {
                    yield return (groupChapter.Id, $"Open Group · {groupChapter.Data.Name}", true);
                }
                else if (behavior is ExecuteChaptersBehavior parallel)
                {
                    foreach (SubChapter path in parallel.Data.SubChapters)
                    {
                        if (path?.Chapter is IChapter pathChapter)
                        {
                            string label = pathChapter.Data.Name + (path.IsOptional ? " (Optional)" : string.Empty);
                            yield return (pathChapter.Id, label, false);
                        }
                    }
                }
            }
        }
    }
}
