using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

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
        private static readonly PropertyInfo ContentContainer = GraphView?.GetProperty("ContentViewContainer", Instance);
        private static readonly FieldInfo Implementation = typeof(Graph).GetField("m_Implementation", Instance);
        private static readonly FieldInfo SupportedNodes = Implementation?.FieldType.GetField("m_SupportedNodes", Instance);
        private static readonly FieldInfo SupportedTypes = Implementation?.FieldType.GetField("m_SupportedTypes", Instance);
        private static readonly PropertyInfo NodeModel = typeof(INode).GetProperty("NodeModel", Instance);
        private static readonly Type Capabilities = Toolkit.GetType("Unity.GraphToolkit.Editor.Capabilities");
        private static readonly MethodInfo SetCapability = NodeModel?.PropertyType.GetMethod("SetCapability", Instance);
        private static readonly object Copiable = Capabilities?.GetField("Copiable")?.GetValue(null);
        private static readonly object Deletable = Capabilities?.GetField("Deletable")?.GetValue(null);

        internal static void Attach(EditorWindow window)
        {
            window.rootVisualElement.RegisterCallback<ContextualMenuPopulateEvent, EditorWindow>(Populate, window);
        }

        private static void Populate(ContextualMenuPopulateEvent evt, EditorWindow window)
        {
            if ((window as IGraphWindow)?.Graph is not ChapterPreviewGraph graph || graph.GetActiveChapter() == null ||
                evt.target is not VisualElement target || GraphView?.IsInstanceOfType(target) != true ||
                ContentContainer?.GetValue(target) is not VisualElement content)
            {
                return;
            }

            Vector2 position = content.WorldToLocal(evt.mousePosition);
            var items = evt.menu.MenuItems();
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
                evt.menu.InsertAction(index++, "Add " + type.Value, _ => Create(type.Key));
            }

            void Create(string stepType)
            {
                ProcessGraphCommands.Apply(window, (ChapterPreviewGraph activeGraph, IChapter chapter, out string message) =>
                    ChapterStepEditing.CreateAddCommand(activeGraph, chapter, stepType, position, out message));
            }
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

        internal static void SetStartDeletable(ChapterStartNode node, bool enabled) => SetNodeCapability(node, Deletable, enabled);

        private static void SetNodeCapability(ChapterLayoutNode node, object capability, bool enabled)
        {
            if (capability != null && NodeModel?.GetValue(node) is object model)
            {
                SetCapability?.Invoke(model, new[] { capability, (object)enabled });
            }
        }
    }
}
