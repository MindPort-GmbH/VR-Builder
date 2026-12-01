using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.Settings;
using VRBuilder.Core.Editor.UI.GraphView;
using VRBuilder.Core.Editor.UI.GraphView.Nodes;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Attaches the Chapters overlay and navigation buttons to the generated chapter window.
    /// </summary>
    internal sealed class ChapterNavigationView
    {
        private const string LinksName = "vrbuilder-child-chapter-links";
        private const string DescriptionName = "vrbuilder-node-description";
        private const float DescriptionZoomThreshold = 0.75f;
        private const string DestinationName = "vrbuilder-chapter-destination";
        private const string BreadcrumbsName = "vrbuilder-chapter-breadcrumbs";
        private const string ChaptersToggleName = "vrbuilder-chapters-toggle";
        private const string ChaptersVisibleKey = "VRBuilder.GraphToolkit.ChaptersVisible";
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Assembly Toolkit = typeof(IGraphWindow).Assembly;
        private static readonly Type NativeGraphView = Toolkit.GetType("Unity.GraphToolkit.Editor.GraphView");
        private static readonly Type NativeInspectorView = Toolkit.GetType("Unity.GraphToolkit.Editor.ModelInspectorView");
        private static readonly FieldInfo NativeInspectorTitle = NativeInspectorView?.GetField("m_Title", Instance);
        private static readonly FieldInfo NativeInspectorTitleField = NativeInspectorView?.GetField("m_TitleField", Instance);
        // GTK has no public API for adding controls to its node views.
        private static readonly PropertyInfo NativeNodeModel = Toolkit.GetType("Unity.GraphToolkit.Editor.NodeView")
            ?.GetProperty("NodeModel", Instance);
        private static readonly PropertyInfo NativeUserNode = Toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.IUserNodeModelImp")
            ?.GetProperty("Node", Instance);

        private readonly EditorWindow window;
        private readonly BuilderProjectSettings projectSettings = BuilderProjectSettings.Load();
        private readonly Dictionary<Guid, IStep> steps = new Dictionary<Guid, IStep>();
        private static Guid inspectedTreeEntry;
        private static IProcess inspectedProcess;

        private ChapterNavigationView(EditorWindow window)
        {
            this.window = window;
        }

        internal static void Attach(EditorWindow window)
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
                chapters.displayed = SessionState.GetBool(ChaptersVisibleKey, true);

                if (chapters.displayed && chapters.rootVisualElement.style.display.value == DisplayStyle.None)
                {
                    // The native layout restore can leave the root hidden with displayed already true.
                    chapters.displayed = false;
                    chapters.displayed = true;
                }

                chapters.displayedChanged += visible => SessionState.SetBool(ChaptersVisibleKey, visible);
                root.RegisterCallback<PointerDownEvent>(evt =>
                {
                    for (VisualElement element = evt.target as VisualElement; element != null; element = element.parent)
                    {
                        if (NativeGraphView?.IsInstanceOfType(element) == true)
                        {
                            inspectedTreeEntry = Guid.Empty;
                            RefreshTreeInspector(window, (window as IGraphWindow)?.Graph as ChapterPreviewGraph);
                            break;
                        }
                    }
                }, TrickleDown.TrickleDown);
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
            RefreshWindowTitle(window, graph);
            RefreshBreadcrumbs(window, graph);
            RefreshInspectorDescription(window);
            RefreshTreeInspector(window, graph);
            RefreshInspectorTitles(window);
        }

        private static void RefreshInspectorTitles(EditorWindow window)
        {
            if (!window.TryGetOverlay("gtf-inspector", out Overlay inspector) || !inspector.displayed || inspector.collapsed)
            {
                return;
            }

            VisualElement root = inspector.rootVisualElement;
            bool hide = root.Q<TextField>("vrbuilder-tree-entry-name") != null ||
                root.Q<TextField>("vr-builder-step-description") != null;
            VisualElement nativeView = root.Query<VisualElement>().Where(element =>
                NativeInspectorView?.IsInstanceOfType(element) == true).First();
            if (nativeView != null)
            {
                SetTitleVisibility(NativeInspectorTitle?.GetValue(nativeView) as VisualElement);
                SetTitleVisibility(NativeInspectorTitleField?.GetValue(nativeView) as VisualElement);
            }

            void SetTitleVisibility(VisualElement title)
            {
                const string hiddenClass = "vrbuilder-hidden-inspector-title";
                if (title == null || title.ClassListContains(hiddenClass) == hide)
                {
                    return;
                }

                title.EnableInClassList(hiddenClass, hide);
                title.style.display = hide ? new StyleEnum<DisplayStyle>(DisplayStyle.None) : StyleKeyword.Null;
            }
        }

        internal static void InspectTreeEntry(Guid id)
        {
            inspectedProcess = GlobalEditorHandler.GetCurrentProcess();
            inspectedTreeEntry = id;
            EditorWindow window = ChapterPreview.PreviewWindows().FirstOrDefault(candidate =>
                (candidate as IGraphWindow)?.Graph is ChapterPreviewGraph graph && graph.GetActiveChapter() != null);
            if (window != null && window.TryGetOverlay("gtf-inspector", out Overlay inspector))
            {
                ChapterViewport.SelectSteps(window, Array.Empty<ChapterStepNode>());
                inspector.displayed = true;
                inspector.collapsed = false;
                RefreshTreeInspector(window, (window as IGraphWindow)?.Graph as ChapterPreviewGraph);
            }
        }

        private static void RefreshTreeInspector(EditorWindow window, ChapterPreviewGraph graph)
        {
            if (!window.TryGetOverlay("gtf-inspector", out Overlay inspector))
            {
                return;
            }

            const string fieldName = "vrbuilder-tree-entry-name";
            VisualElement root = inspector.rootVisualElement;
            TextField field = root.Q<TextField>(fieldName);
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (inspectedTreeEntry == Guid.Empty || process == null || inspectedProcess != process ||
                graph?.GetActiveChapter() == null || !inspector.displayed || inspector.collapsed)
            {
                field?.RemoveFromHierarchy();
                return;
            }

            IChapter chapter = ChapterNavigationToolbar.ResolveChapter(process, inspectedTreeEntry);
            IChapter owner = chapter == null ? ProcessStepSearch.EnumerateChapterRoutes(process).Select(route => route[^1])
                .FirstOrDefault(candidate => candidate.Data.Steps.Any(step => step.Id == inspectedTreeEntry)) : null;
            IStep step = owner?.Data.Steps.FirstOrDefault(candidate => candidate.Id == inspectedTreeEntry);
            if (chapter == null && step == null)
            {
                field?.RemoveFromHierarchy();
                return;
            }
            VisualElement nativeView = root.Query<VisualElement>().Where(element =>
                NativeInspectorView?.IsInstanceOfType(element) == true).First();
            if (nativeView?.parent == null)
            {
                return;
            }

            string value = (chapter != null ? chapter.Data.Name : step.Data.Name) ?? string.Empty;
            if (field == null)
            {
                field = new TextField { name = fieldName, isDelayed = true };
                field.style.flexShrink = 0;
                field.RegisterValueChangedCallback(evt =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode ||
                        (window as IGraphWindow)?.Graph is not ChapterPreviewGraph activeGraph ||
                        activeGraph.GetActiveChapter() == null ||
                        GlobalEditorHandler.GetCurrentProcess() is not IProcess activeProcess ||
                        activeProcess != inspectedProcess)
                    {
                        return;
                    }

                    if (field.userData is IChapter editedChapter)
                    {
                        ChapterNameEditing.RenameChapter(activeGraph, activeProcess, editedChapter, evt.newValue);
                    }
                    else if (field.userData is ValueTuple<IChapter, IStep> editedStep)
                    {
                        ChapterNameEditing.RenameStep(activeGraph, editedStep.Item1, editedStep.Item2, evt.newValue);
                    }
                });
            }
            if (field.parent != nativeView.parent)
            {
                field.RemoveFromHierarchy();
                nativeView.parent.Insert(nativeView.parent.IndexOf(nativeView), field);
            }
            field.label = chapter != null ? "Chapter name" : "Step name";
            field.userData = chapter != null ? (object)chapter : (owner, step);
            if (field.value != value)
            {
                field.SetValueWithoutNotify(value);
            }
            field.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
        }

        private static void RefreshWindowTitle(EditorWindow window, ChapterPreviewGraph graph)
        {
            if (graph.GetActiveChapter() is not IChapter chapter)
            {
                return;
            }

            string title = string.IsNullOrEmpty(chapter.Data.Name) ? "Unnamed chapter" : chapter.Data.Name;
            GUIContent previous = window.titleContent;
            if (previous.text != title)
            {
                window.titleContent = new GUIContent(title, previous.image, previous.tooltip);
            }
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

        internal static void RefreshInspectorDescription(EditorWindow window)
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
            TextField nameField = root.Query<TextField>().Where(candidate =>
                candidate.label == "Step name" && candidate.name != "vrbuilder-tree-entry-name").First();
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

            VisualElement content = nameRow?.parent;
            if (chapter == null || step == null || !chapter.Data.Steps.Contains(step) || content == null)
            {
                field?.RemoveFromHierarchy();
                return;
            }

            if (field == null)
            {
                field = new TextField("Step description")
                {
                    name = fieldName,
                    isDelayed = true,
                    multiline = true,
                    verticalScrollerVisibility = ScrollerVisibility.Auto
                };
                field.style.height = 72;
                field.style.flexShrink = 0;
                field.style.whiteSpace = WhiteSpace.Normal;
                field.RegisterValueChangedCallback(evt =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode || field.userData is not IStep editedStep ||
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
            if (field.parent != content || content.IndexOf(field) != content.IndexOf(nameRow) + 1)
            {
                field.RemoveFromHierarchy();
                content.Insert(content.IndexOf(nameRow) + 1, field);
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

            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            bool showDescriptions = projectSettings.ShowNodeDescriptions;
            bool showPreview = showDescriptions && ChapterViewport.GetZoom(window) >= DescriptionZoomThreshold;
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
                    UpdateNodeDescription(nodeView, chapter, step, showDescriptions, showPreview);
                    UpdateButtons(nodeView, step);
                    UpdateChapterDestination(nodeView, process, step);
                }
            });
        }

        private static void UpdateNodeDescription(VisualElement nodeView, IChapter chapter, IStep step,
            bool showDescriptions, bool showPreview)
        {
            Label label = nodeView.Q<Label>(DescriptionName);
            if (label == null)
            {
                if (!showPreview || string.IsNullOrWhiteSpace(step.Data.Description))
                {
                    return;
                }

                label = new Label { name = DescriptionName, enableRichText = false, pickingMode = PickingMode.Position };
                label.style.whiteSpace = WhiteSpace.Normal;
                // Keep description text out of the node's intrinsic width calculation.
                label.style.position = Position.Absolute;
                label.style.left = 0;
                label.style.right = 0;
                label.style.top = 0;
                label.style.paddingLeft = 4;
                label.style.paddingRight = 4;
                VisualElement row = new VisualElement();
                row.style.borderTopWidth = 1;
                row.style.borderTopColor = new Color(0f, 0f, 0f, 0.35f);
                row.style.minHeight = 17;
                row.style.flexShrink = 0;
                row.Add(label);
                VisualElement title = nodeView.Q(className: "ge-node-title-part") ?? nodeView.Q("title-container");
                while (title != null && title.parent != nodeView)
                {
                    title = title.parent;
                }
                nodeView.Insert(title == null ? Math.Min(1, nodeView.childCount) : nodeView.IndexOf(title) + 1, row);
                label.RegisterCallback<GeometryChangedEvent>(evt =>
                {
                    if (evt.oldRect.width != evt.newRect.width)
                    {
                        StepGraphNode.UpdateDescriptionPreview(label, label.tooltip);
                    }
                    row.style.height = evt.newRect.height + 1;
                });
                label.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button == 0 && evt.clickCount == 2 && !EditorApplication.isPlayingOrWillChangePlaymode)
                    {
                        EditNodeDescription(label, chapter, step);
                        evt.StopImmediatePropagation();
                    }
                }, TrickleDown.TrickleDown);
            }

            TextField editor = nodeView.Q<TextField>(DescriptionName + "-editor");
            if (editor != null)
            {
                editor.style.display = showDescriptions ? DisplayStyle.Flex : DisplayStyle.None;
            }
            bool visible = showPreview && editor == null && !string.IsNullOrWhiteSpace(step.Data.Description);
            label.parent.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (label.tooltip != step.Data.Description)
            {
                label.tooltip = step.Data.Description;
                StepGraphNode.UpdateDescriptionPreview(label, step.Data.Description);
            }
        }

        private static void EditNodeDescription(Label label, IChapter chapter, IStep step)
        {
            VisualElement row = label.parent;
            VisualElement parent = row.parent;
            TextField editor = new TextField { name = DescriptionName + "-editor", multiline = true, value = step.Data.Description };
            editor.style.width = label.layout.width;
            editor.style.whiteSpace = WhiteSpace.Normal;
            parent.Insert(parent.IndexOf(row) + 1, editor);
            row.style.display = DisplayStyle.None;

            editor.RegisterCallback<FocusOutEvent>(_ => Finish(true));
            editor.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Escape || (evt.keyCode == KeyCode.Return && (evt.ctrlKey || evt.commandKey)))
                {
                    Finish(evt.keyCode != KeyCode.Escape);
                    evt.StopImmediatePropagation();
                }
            }, TrickleDown.TrickleDown);
            editor.Focus();
            editor.SelectAll();

            void Finish(bool save)
            {
                if (editor.parent == null)
                {
                    return;
                }
                string previous = step.Data.Description;
                string value = editor.value;
                editor.RemoveFromHierarchy();
                if (save && value != (previous ?? string.Empty) && !EditorApplication.isPlayingOrWillChangePlaymode &&
                    GlobalEditorHandler.GetCurrentChapter() == chapter && chapter.Data.Steps.Contains(step))
                {
                    RevertableChangesHandler.Do(new ProcessCommand(() => SetDescription(value), () => SetDescription(previous)));
                }
            }

            void SetDescription(string value)
            {
                step.Data.Description = value;
                if (GlobalEditorHandler.GetCurrentStep() == step)
                {
                    GlobalEditorHandler.CurrentStepModified(step);
                }
                else if (GlobalEditorHandler.GetCurrentChapter() == chapter)
                {
                    ProcessEditorMode.GraphToolkit.RefreshStep(chapter, step);
                }
            }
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

            if (links?.userData is ValueTuple<Guid, string, bool, bool>[] previous && previous.SequenceEqual(destinations))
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
            foreach ((Guid id, string label, bool isGroup, bool isOptional) in destinations)
            {
                Button button = new Button(() => ChapterNavigationToolbar.RequestChapter(
                    (window as IGraphWindow)?.Graph as ChapterPreviewGraph, GlobalEditorHandler.GetCurrentProcess(), id))
                {
                    name = isGroup ? "vrbuilder-open-group" : "vrbuilder-open-parallel-path",
                    text = label,
                    userData = id
                };
                StopNodeDrag(button);
                if (isGroup)
                {
                    links.Add(button);
                    continue;
                }

                VisualElement row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                button.style.flexGrow = 1;
                row.Add(button);

                Toggle optional = new Toggle("Optional") { name = "vrbuilder-parallel-path-optional", userData = id };
                optional.SetValueWithoutNotify(isOptional);
                optional.RegisterValueChangedCallback(evt =>
                {
                    optional.SetValueWithoutNotify(evt.previousValue);
                    ProcessGraphCommands.Apply(window, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                        ChapterSpecialStepEditing.ToggleParallelPath(graph, chapter, step.Id, id, out message));
                    UpdateButtons(nodeView, step);
                });
                StopNodeDrag(optional);
                row.Add(optional);
                links.Add(row);
            }
        }

        private void UpdateChapterDestination(VisualElement nodeView, IProcess process, IStep step)
        {
            GoToChapterBehavior behavior = step.StepMetadata.StepType == "endChapter"
                ? step.Data.Behaviors.Data.Behaviors.OfType<GoToChapterBehavior>().FirstOrDefault()
                : null;
            PopupField<Guid> destination = nodeView.Q<PopupField<Guid>>(DestinationName);
            if (behavior == null || process == null)
            {
                destination?.RemoveFromHierarchy();
                return;
            }

            Guid target = behavior.Data.ChapterReference.Id;
            var choices = new List<(Guid Id, string Label)> { (Guid.Empty, "Default Chapter Order") };
            choices.AddRange(process.Data.Chapters.Select((chapter, index) =>
                (chapter.Id, $"{index + 1}. {(chapter.Data.Name ?? string.Empty).Replace('/', '∕')}")));
            if (!choices.Exists(choice => choice.Id == target))
            {
                choices.Add((target, "Missing chapter"));
            }

            if (destination?.userData is List<(Guid, string)> previous && previous.SequenceEqual(choices))
            {
                if (destination.value != target)
                {
                    destination.SetValueWithoutNotify(target);
                }
                return;
            }

            destination?.RemoveFromHierarchy();
            string Format(Guid id) => choices.Find(choice => choice.Id == id).Label;
            destination = new PopupField<Guid>("Chapter Destination", choices.Select(choice => choice.Id).ToList(),
                target, Format, Format) { name = DestinationName, userData = choices };
            destination.labelElement.style.minWidth = 0;
            destination.RegisterValueChangedCallback(evt =>
                ProcessGraphCommands.Apply(window, (ChapterPreviewGraph graph, IChapter chapter, out string message) =>
                    ChapterSpecialStepEditing.SetChapterTarget(graph, process, chapter, step.Id, evt.newValue, out message)));
            StopNodeDrag(destination);
            nodeView.Add(destination);
        }

        private static void StopNodeDrag(VisualElement control)
        {
            // The node drag and selection handlers listen for mouse events on ancestors.
            control.RegisterCallback<MouseDownEvent>(evt => evt.StopPropagation());
            control.RegisterCallback<MouseUpEvent>(evt => evt.StopPropagation());
        }

        private static IEnumerable<(Guid Id, string Label, bool IsGroup, bool IsOptional)> GetDestinations(IStep step)
        {
            foreach (IBehavior behavior in step.Data.Behaviors.Data.Behaviors)
            {
                if (behavior is ExecuteChapterBehavior group && group.Data.Chapter is IChapter groupChapter)
                {
                    yield return (groupChapter.Id, $"Open Group · {groupChapter.Data.Name}", true, false);
                }
                else if (behavior is ExecuteChaptersBehavior parallel)
                {
                    foreach (SubChapter path in parallel.Data.SubChapters)
                    {
                        if (path?.Chapter is IChapter pathChapter)
                        {
                            yield return (pathChapter.Id, pathChapter.Data.Name, false, path.IsOptional);
                        }
                    }
                }
            }
        }
    }
}
