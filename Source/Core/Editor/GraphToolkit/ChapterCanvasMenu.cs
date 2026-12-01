using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using VRBuilder.Core.Behaviors;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Adds model-backed creation commands to Unity's chapter canvas menu.
    /// </summary>
    internal static class ChapterCanvasMenu
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Assembly Toolkit = typeof(IGraphWindow).Assembly;
        private static readonly Type GraphView = Toolkit.GetType("Unity.GraphToolkit.Editor.GraphView");
        private static readonly Type CommandMenuNames = Toolkit.GetType("Unity.GraphToolkit.InternalBridge.CommandMenuItemNames");
        private static readonly Type NodeView = Toolkit.GetType("Unity.GraphToolkit.Editor.NodeView");
        private static readonly PropertyInfo ViewModel = NodeView?.GetProperty("NodeModel", Instance);
        private static readonly MethodInfo ActivateRename = NodeView?.GetMethod("ActivateRename", Instance);
        private static readonly PropertyInfo UserNode =
            Toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.IUserNodeModelImp")?.GetProperty("Node", Instance);
        private static readonly PropertyInfo ContentContainer = GraphView?.GetProperty("ContentViewContainer", Instance);
        private static readonly FieldInfo Implementation = typeof(Graph).GetField("m_Implementation", Instance);
        private static readonly FieldInfo SupportedNodes = Implementation?.FieldType.GetField("m_SupportedNodes", Instance);
        private static readonly FieldInfo SupportedTypes = Implementation?.FieldType.GetField("m_SupportedTypes", Instance);
        private static readonly PropertyInfo NodeModel = typeof(INode).GetProperty("NodeModel", Instance);
        private static readonly Type Capabilities = Toolkit.GetType("Unity.GraphToolkit.Editor.Capabilities");
        private static readonly MethodInfo SetCapability = NodeModel?.PropertyType.GetMethod("SetCapability", Instance);
        private static readonly object Copiable = Capabilities?.GetField("Copiable")?.GetValue(null);
        private static readonly object Deletable = Capabilities?.GetField("Deletable")?.GetValue(null);
        private static readonly object Renamable = Capabilities?.GetField("Renamable")?.GetValue(null);
        private static IStep[] clipboard = Array.Empty<IStep>();
        private static string clipboardToken;

        private static bool CanPaste => clipboard.Length != 0 && EditorGUIUtility.systemCopyBuffer == clipboardToken;

        internal static void Attach(EditorWindow window)
        {
            VisualElement root = window.rootVisualElement;
            root.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button == 0 && IsReadOnlyCanvas(evt.target))
                {
                    evt.StopImmediatePropagation();
                }
            }, TrickleDown.TrickleDown);
            root.RegisterCallback<ContextualMenuPopulateEvent>(evt =>
            {
                if (IsReadOnlyCanvas(evt.target))
                {
                    evt.menu.MenuItems().Clear();
                    evt.StopImmediatePropagation();
                }
            }, TrickleDown.TrickleDown);
            root.RegisterCallback<ContextualMenuPopulateEvent, EditorWindow>(Populate, window);
            root.RegisterCallback<ValidateCommandEvent, EditorWindow>(Validate, window, TrickleDown.TrickleDown);
            root.RegisterCallback<ExecuteCommandEvent, EditorWindow>(Execute, window, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent, EditorWindow>(OnKeyDown, window, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent, EditorWindow>(BeginInlineRename, window, TrickleDown.TrickleDown);
            root.RegisterCallback<ChangeEvent<string>, EditorWindow>(FinishInlineRename, window, TrickleDown.TrickleDown);
        }

        private static void Populate(ContextualMenuPopulateEvent evt, EditorWindow window)
        {
            if ((window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph || graph.GetActiveChapter() == null ||
                evt.target is not VisualElement target)
            {
                return;
            }

            VisualElement canvas = FindAncestor(target, GraphView);
            if (canvas == null || ContentContainer?.GetValue(canvas) is not VisualElement content)
            {
                return;
            }

            var items = evt.menu.MenuItems();
            ChapterStepNode[] selection = ChapterViewport.SelectedSteps(window);
            ChapterStepNode clicked = NodeAt(target);
            if (clicked != null && !selection.Contains(clicked))
            {
                selection = new[] { clicked };
            }

            IStep parallelStep = clicked == null ? null : graph.GetActiveChapter().Data.Steps
                .FirstOrDefault(step => step.Id.ToString("N") == clicked.StepId);
            if (parallelStep?.StepMetadata.StepType == "parallelExecution" &&
                parallelStep.Data.Behaviors.Data.Behaviors.OfType<ExecuteChaptersBehavior>().Any())
            {
                evt.menu.AppendAction("Add Parallel Path", _ =>
                    ProcessGraphCommands.Apply(window, (ChapterPreviewGraph activeGraph, IChapter chapter, out string message) =>
                        ChapterSpecialStepEditing.AddParallelPath(activeGraph, chapter, parallelStep.Id, out message)));
            }

            if (selection.Length != 0)
            {
                Vector2 groupPosition = content.WorldToLocal(evt.mousePosition);
                evt.menu.AppendAction("Make Group", _ =>
                    ProcessGraphCommands.Apply(window, (ChapterPreviewGraph activeGraph, IChapter chapter, out string message) =>
                        ChapterStepEditing.CreateGroupCommand(activeGraph, chapter,
                            selection.Select(node => Guid.ParseExact(node.StepId, "N")), groupPosition, out message)));
                InsertSelectionAction("Cut");
                InsertSelectionAction("Copy");
                InsertSelectionAction("Duplicate");
                InsertSelectionAction("Delete");
                items.RemoveAll(item => item is DropdownMenuAction action &&
                    (action.name == L10n.Tr("Delete and reconnect") || action.name == L10n.Tr("Rename")));
            }
            if (CanPaste)
            {
                InsertSelectionAction("Paste");
            }

            if (canvas != target)
            {
                return;
            }

            Vector2 position = content.WorldToLocal(evt.mousePosition);
            string nativeName = L10n.Tr("Add Node");
            int index = items.FindIndex(item => item is DropdownMenuAction action &&
                (action.name == nativeName || action.name.StartsWith(nativeName + " ", StringComparison.Ordinal)));
            if (index >= 0)
            {
                items.RemoveAt(index);
            }
            else
            {
                index = 0;
            }

            evt.menu.InsertAction(index++, "Add Step", _ => Create("default"));
            foreach (var type in StepPresentations.CreatableSpecialTypes())
            {
                evt.menu.InsertAction(index++, "Add Special Step/" + type.Value, _ => Create(type.Key));
            }

            void Create(string stepType)
            {
                ProcessGraphCommands.Apply(window, (ChapterPreviewGraph activeGraph, IChapter chapter, out string message) =>
                    ChapterStepEditing.CreateAddCommand(activeGraph, chapter, stepType, position, out message));
            }

            void InsertSelectionAction(string actionName)
            {
                string label = L10n.Tr(actionName);
                string nativeLabel = CommandMenuNames?.GetProperty(actionName,
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as string;
                bool Matches(DropdownMenuItem item) => item is DropdownMenuAction action &&
                    (action.name == nativeLabel || action.name == label ||
                        action.name.StartsWith(label + "\t", StringComparison.Ordinal));
                int itemIndex = items.FindIndex(Matches);
                string displayLabel = label;
                if (itemIndex >= 0)
                {
                    displayLabel = ((DropdownMenuAction)items[itemIndex]).name;
                    items.RemoveAll(Matches);
                }
                else
                {
                    itemIndex = items.Count;
                }
                evt.menu.InsertAction(itemIndex, displayLabel, _ => EditSelection(window, actionName, selection));
            }
        }

        private static void Validate(ValidateCommandEvent evt, EditorWindow window)
        {
            if (CanEditSelection(window, evt.target, evt.commandName, out _))
            {
                evt.StopImmediatePropagation();
            }
        }

        private static void Execute(ExecuteCommandEvent evt, EditorWindow window)
        {
            if (IsReadOnlyCanvas(evt.target) || IsReadOnlyCanvas(window.rootVisualElement.focusController?.focusedElement))
            {
                evt.StopImmediatePropagation();
                return;
            }

            if (CanEditSelection(window, evt.target, evt.commandName, out ChapterStepNode[] selection))
            {
                evt.StopImmediatePropagation();
                EditSelection(window, evt.commandName, selection);
            }
        }

        private static void OnKeyDown(KeyDownEvent evt, EditorWindow window)
        {
            if (IsReadOnlyCanvas(evt.target))
            {
                evt.StopImmediatePropagation();
                return;
            }

            if (evt.keyCode == KeyCode.Delete && CanEditSelection(window, evt.target, "Delete", out ChapterStepNode[] selection))
            {
                evt.StopImmediatePropagation();
                EditSelection(window, "Delete", selection);
            }
        }

        private static bool CanEditSelection(EditorWindow window, IEventHandler target, string command, out ChapterStepNode[] selection)
        {
            selection = Array.Empty<ChapterStepNode>();
            if (command is not ("Cut" or "Copy" or "Paste" or "Duplicate" or "Delete" or "SoftDelete") ||
                (window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph || graph.GetActiveChapter() == null ||
                target != window.rootVisualElement && FindAncestor(target as VisualElement, GraphView) == null)
            {
                return false;
            }

            if (window.rootVisualElement.focusController?.focusedElement is VisualElement focused)
            {
                for (VisualElement element = focused; element != null; element = element.parent)
                {
                    if (element is TextField)
                    {
                        return false;
                    }
                }
            }

            selection = ChapterViewport.SelectedSteps(window);
            return command == "Paste" ? CanPaste : selection.Length != 0;
        }

        private static void EditSelection(EditorWindow window, string command, ChapterStepNode[] selection)
        {
            if ((window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph || graph.GetActiveChapter() is not IChapter chapter)
            {
                return;
            }

            if (command is "Copy" or "Cut" or "Duplicate")
            {
                IStep[] snapshot;
                try
                {
                    snapshot = ChapterStepEditing.CopySelection(chapter, selection);
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogException(exception);
                    return;
                }
                if (snapshot.Length == 0)
                {
                    return;
                }

                if (command == "Duplicate")
                {
                    Paste(snapshot);
                    return;
                }

                clipboard = snapshot;
                clipboardToken = "VR Builder Graph Toolkit Steps " + Guid.NewGuid().ToString("N");
                EditorGUIUtility.systemCopyBuffer = clipboardToken;
            }
            if (command == "Paste" && CanPaste)
            {
                Paste(clipboard);
            }
            else if (command is "Cut" or "Delete" or "SoftDelete")
            {
                Guid[] stepIds = selection.Select(node => Guid.ParseExact(node.StepId, "N")).ToArray();
                ProcessGraphCommands.Apply(window, (ChapterPreviewGraph current, IChapter source, out string message) =>
                    ChapterStepEditing.CreateDeleteCommand(current, GlobalEditorHandler.GetCurrentProcess(), source, stepIds, out message));
            }

            void Paste(IStep[] steps)
            {
                int startIndex = chapter.Data.Steps.Count;
                ProcessGraphCommands.Apply(window, (ChapterPreviewGraph current, IChapter source, out string message) =>
                    ChapterStepEditing.CreateCopyCommand(current, source, steps, new Vector2(32f, 32f), out message));
                if (chapter.Data.Steps.Count > startIndex)
                {
                    ChapterViewport.SelectSteps(window, chapter.Data.Steps.Skip(startIndex)
                        .Select(step => graph.FindStepNode(step.Id)).OfType<ChapterStepNode>());
                }
            }
        }

        private static VisualElement FindAncestor(VisualElement element, Type type)
        {
            while (element != null && type?.IsInstanceOfType(element) != true)
            {
                element = element.parent;
            }
            return element;
        }

        private static bool IsReadOnlyCanvas(IEventHandler target)
        {
            return EditorApplication.isPlayingOrWillChangePlaymode &&
                FindAncestor(target as VisualElement, GraphView) != null;
        }

        private static ChapterStepNode NodeAt(VisualElement element)
        {
            VisualElement node = FindAncestor(element, NodeView);
            object model = node != null ? ViewModel?.GetValue(node) : null;
            return model != null && UserNode?.DeclaringType.IsInstanceOfType(model) == true
                ? UserNode.GetValue(model) as ChapterStepNode
                : null;
        }

        private static void BeginInlineRename(PointerDownEvent evt, EditorWindow window)
        {
            if (evt.button == 0 && evt.clickCount == 2 && evt.target is VisualElement target &&
                (window as IGraphWindow)?.Graph is ChapterPreviewGraph graph && graph.GetActiveChapter() != null &&
                IsTitle(target) && NodeAt(target) != null)
            {
                evt.StopImmediatePropagation();
                ActivateRename?.Invoke(FindAncestor(target, NodeView), null);
            }
        }

        private static void FinishInlineRename(ChangeEvent<string> evt, EditorWindow window)
        {
            if (evt.target is not TextField target || target.parent?.GetType().Name != "EditableLabel" || !IsTitle(target) ||
                NodeAt(target) is not ChapterStepNode node ||
                (window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph || graph.GetActiveChapter() is not IChapter chapter)
            {
                return;
            }

            IStep step = chapter.Data.Steps.FirstOrDefault(candidate => candidate.Id.ToString("N") == node.StepId);
            if (step != null)
            {
                evt.StopImmediatePropagation();
                ChapterNameEditing.RenameStep(graph, chapter, step, evt.newValue);
            }
        }

        private static bool IsTitle(VisualElement target)
        {
            for (VisualElement element = target; element != null && !NodeView.IsInstanceOfType(element); element = element.parent)
            {
                if (element.ClassListContains("ge-editable-title-part"))
                {
                    return true;
                }
            }
            return false;
        }

        internal static void DisableNativeNodeLibrary(ChapterPreviewGraph graph)
        {
            object implementation = Implementation?.GetValue(graph);
            if (implementation == null)
            {
                return;
            }

            // GTK's public graph option also disables AddNode for our projected node types.
            // The item library uses these per-graph caches, while AddNode checks graph compatibility separately.
            SupportedNodes?.SetValue(implementation, Array.Empty<Type>());
            SupportedTypes?.SetValue(implementation, new List<Type>());
        }

        internal static void DisableNativeCopy(ChapterLayoutNode node) => SetNodeCapability(node, Copiable, false);

        internal static void SetDeletable(ChapterLayoutNode node, bool enabled) => SetNodeCapability(node, Deletable, enabled);

        internal static void EnableRename(ChapterStepNode node) => SetNodeCapability(node, Renamable, true);

        private static void SetNodeCapability(ChapterLayoutNode node, object capability, bool enabled)
        {
            if (capability != null && NodeModel?.GetValue(node) is object model)
            {
                SetCapability?.Invoke(model, new[] { capability, (object)enabled });
            }
        }
    }
}
