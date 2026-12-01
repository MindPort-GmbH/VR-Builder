using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Bridges native canvas state to the VR Builder editor on the verified Graph Toolkit version.
    /// </summary>
    internal sealed class ChapterViewport
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Access Native = Access.TryCreate();

        private readonly EditorWindow window;
        private readonly Guid chapterId;
        private readonly Action<ChapterPreviewGraph, Guid?> selectionChanged;
        private object view;
        private object selectedModel;
        private Guid? requestedStep;
        private bool hasSelectionRequest;
        private bool observedSelection;
        private int selectionAttempts;
        private IVisualElementScheduledItem selectionUpdate;
        private IVisualElementScheduledItem initialization;

        private ChapterViewport(EditorWindow window, Guid chapterId, Action<ChapterPreviewGraph, Guid?> selectionChanged)
        {
            this.window = window;
            this.chapterId = chapterId;
            this.selectionChanged = selectionChanged;
        }

        internal static ChapterViewport Attach(EditorWindow window, Guid chapterId, Action<ChapterPreviewGraph, Guid?> selectionChanged)
        {
            if (Native == null)
            {
                return null;
            }

            ChapterViewport viewport = new ChapterViewport(window, chapterId, selectionChanged);
            // Unity frames the canvas during its initial layout. Restore after that pass.
            viewport.initialization = window.rootVisualElement.schedule.Execute(viewport.Initialize);
            viewport.initialization.ExecuteLater(100);
            return viewport;
        }

        internal static void UpdateGraph(IEnumerable<EditorWindow> windows, Action edit)
        {
            object[] states = windows.Select(GetGraphState).Where(state => state != null).Distinct().ToArray();
            object model = states.Length > 0 ? Native.StateGraphModel?.GetValue(states[0]) : null;
            if (model == null || Native.MarkUpdated == null)
            {
                edit();
                return;
            }

            // Graph Toolkit records model changes inside this scope. The canvas observes its state updater.
            using IDisposable changes = Native.GraphChangeScope.GetValue(model) as IDisposable;
            edit();
            if (changes == null)
            {
                return;
            }

            object description = Native.ChangeDescription.GetValue(changes);
            foreach (object state in states)
            {
                using IDisposable update = Native.StateUpdateScope.GetValue(state) as IDisposable;
                if (update != null)
                {
                    Native.MarkUpdated.Invoke(update, new[] { description });
                }
            }
        }

        internal static float GetZoom(EditorWindow window)
        {
            object graphView = Native?.View.GetValue(window);
            return graphView != null && Native.Zoom.GetValue(graphView) is float zoom ? zoom : 1f;
        }

        private static object GetGraphState(EditorWindow window)
        {
            object graphView = Native?.View.GetValue(window);
            object viewModel = graphView != null ? Native.ViewModel?.GetValue(graphView) : null;
            return viewModel != null ? Native.GraphState?.GetValue(viewModel) : null;
        }

        internal static ChapterStepNode[] SelectedSteps(EditorWindow window)
        {
            object graphView = Native?.View.GetValue(window);
            object selection = graphView != null ? Native.ViewSelection?.GetValue(graphView) : null;
            if (selection == null || Native.UserNode == null || Native.GetSelection?.Invoke(selection, null) is not IEnumerable items)
            {

                return Array.Empty<ChapterStepNode>();
            }

            return items.Cast<object>()
                .Where(model => Native.UserNode.DeclaringType.IsInstanceOfType(model))
                .Select(model => Native.UserNode.GetValue(model)).OfType<ChapterStepNode>().ToArray();
        }

        internal static void SelectSteps(EditorWindow window, IEnumerable<ChapterStepNode> nodes)
        {
            object graphView = Native?.View.GetValue(window);
            object viewModel = graphView != null ? Native.ViewModel?.GetValue(graphView) : null;
            object selection = viewModel != null ? Native.SelectionState?.GetValue(viewModel) : null;
            if (selection == null || Native.SetSelection == null)
            {

                return;
            }

            object[] items = nodes.Select(node => Native.NodeModel.GetValue(node)).OfType<object>().ToArray();
            Array models = Array.CreateInstance(Native.ElementModel, items.Length);
            for (int index = 0; index < items.Length; index++)
            {
                models.SetValue(items[index], index);
            }
            // Selection follows the model command without adding a separate native Undo operation.
            using IDisposable update = Native.SelectionUpdate?.GetValue(selection) as IDisposable;

            if (update != null)
            {
                Native.ClearSelection.Invoke(update, null);
                Native.SetSelection.Invoke(update, new object[] { models, true, false });
            }
        }

        private string Key => "VRBuilder.GraphToolkit.Viewport." + chapterId.ToString("N");

        private void Initialize()
        {
            if (window == null || ((IGraphWindow)window).Graph is not ChapterPreviewGraph graph || graph.ChapterId != chapterId)
            {
                return;
            }

            view = Native.View.GetValue(window);
            if (view == null)
            {
                return;
            }

            Vector3 state = SessionState.GetVector3(Key, Vector3.zero);
            if (state.z > 0f)
            {
                object command = Native.Reframe.Invoke(new object[] { new Vector3(state.x, state.y), new Vector3(state.z, state.z, 1f), null });
                Native.Dispatch.Invoke(view, new[] { command, Native.DefaultDiagnostics });
            }

            window.rootVisualElement.RegisterCallback<DetachFromPanelEvent>(OnDetach);
            if (Native.Select != null)
            {
                selectionUpdate = window.rootVisualElement.schedule.Execute(UpdateSelection).Every(50);
            }
        }

        private void OnDetach(DetachFromPanelEvent evt)
        {
            Capture();
            Detach();
        }

        internal void Detach()
        {
            initialization?.Pause();
            selectionUpdate?.Pause();
            if (window != null)
            {
                window.rootVisualElement.UnregisterCallback<DetachFromPanelEvent>(OnDetach);
            }
            view = null;
        }

        internal void SelectStep(Guid? stepId)
        {
            requestedStep = stepId;
            hasSelectionRequest = true;
            selectionAttempts = 2;
        }

        private void UpdateSelection()
        {
            if (view is not VisualElement element || element.panel == null ||
                window == null || ((IGraphWindow)window).Graph is not ChapterPreviewGraph graph ||
                graph.ChapterId != chapterId || graph.GetActiveChapter() == null ||
                element.panel.GetCapturingElement(PointerId.mousePointerId) != null)
            {
                return;
            }

            object selection = Native.ViewSelection.GetValue(view);
            IList items = selection == null ? null : Native.GetSelection.Invoke(selection, null) as IList;
            object selected = items?.Count == 1 ? items[0] : null;
            if (hasSelectionRequest)
            {
                ChapterStepNode node = requestedStep is Guid stepId ? graph.FindStepNode(stepId) : null;
                object model = node != null ? Native.NodeModel.GetValue(node) : null;
                bool matches = model == null ? (items?.Count ?? 0) == 0 : ReferenceEquals(model, selected);
                if (!matches && selectionAttempts-- > 0)
                {
                    // GTK can still be loading its selection state when the window first opens.
                    Array models = Array.CreateInstance(Native.ElementModel, model == null ? 0 : 1);
                    if (model != null)
                    {
                        models.SetValue(model, 0);
                    }
                    object command = Native.Select.Invoke(new object[] { Native.ReplaceSelection, false, models });
                    Native.Dispatch.Invoke(view, new[] { command, Native.DefaultDiagnostics });
                    return;
                }

                hasSelectionRequest = false;
                if (matches)
                {
                    selectedModel = model;
                    observedSelection = true;
                    return;
                }
            }

            if (observedSelection && ReferenceEquals(selected, selectedModel))
            {
                return;
            }

            selectedModel = selected;
            observedSelection = true;
            if (selected != null && Native.UserNode.DeclaringType.IsInstanceOfType(selected) &&
                Native.UserNode.GetValue(selected) is ChapterStepNode stepNode &&
                Guid.TryParseExact(stepNode.StepId, "N", out Guid selectedStep))
            {
                selectionChanged(graph, selectedStep);
            }
            else
            {
                selectionChanged(graph, null);
            }
        }

        internal void Capture()
        {
            if (view != null)
            {
                Vector2 pan = (Vector2)Native.Pan.GetValue(view);
                float zoom = (float)Native.Zoom.GetValue(view);
                SessionState.SetVector3(Key, new Vector3(pan.x, pan.y, zoom));
            }
        }

        // IGraphWindow in Unity 6.6.11 exposes only Graph. These signature checks keep the
        // optional native view integration isolated from loading and editing process data.
        private sealed class Access
        {
            internal PropertyInfo View;
            internal PropertyInfo ViewModel;
            internal PropertyInfo GraphState;
            internal PropertyInfo StateGraphModel;
            internal PropertyInfo GraphChangeScope;
            internal PropertyInfo ChangeDescription;
            internal PropertyInfo StateUpdateScope;
            internal MethodInfo MarkUpdated;
            internal PropertyInfo Pan;
            internal PropertyInfo Zoom;
            internal ConstructorInfo Reframe;
            internal MethodInfo Dispatch;
            internal object DefaultDiagnostics;
            internal PropertyInfo ViewSelection;
            internal MethodInfo GetSelection;
            internal PropertyInfo NodeModel;
            internal PropertyInfo UserNode;
            internal Type ElementModel;
            internal ConstructorInfo Select;
            internal object ReplaceSelection;
            internal PropertyInfo SelectionState;
            internal PropertyInfo SelectionUpdate;
            internal MethodInfo ClearSelection;
            internal MethodInfo SetSelection;

            internal static Access TryCreate()
            {
                Assembly toolkit = typeof(IGraphWindow).Assembly;
                Type window = toolkit.GetType("Unity.GraphToolkit.Editor.GraphViewEditorWindow");
                Type command = toolkit.GetType("Unity.GraphToolkit.Editor.ReframeGraphViewCommand");
                PropertyInfo view = window?.GetProperty("GraphView", Instance);
                PropertyInfo pan = view?.PropertyType.GetProperty("Pan", Instance);
                PropertyInfo zoom = view?.PropertyType.GetProperty("Zoom", Instance);
                ConstructorInfo reframe = command?.GetConstructors(Instance).FirstOrDefault(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 3 && parameters[0].ParameterType == typeof(Vector3) &&
                        parameters[1].ParameterType == typeof(Vector3) && !parameters[2].ParameterType.IsValueType;
                });
                MethodInfo dispatch = view?.PropertyType.GetMethods(Instance).FirstOrDefault(method =>
                {
                    ParameterInfo[] parameters = method.GetParameters();
                    return method.Name == "Dispatch" && command != null && parameters.Length == 2 &&
                        parameters[0].ParameterType.IsAssignableFrom(command) && parameters[1].ParameterType.IsEnum;
                });
                ParameterInfo[] dispatchParameters = dispatch?.GetParameters();
                if (pan?.PropertyType != typeof(Vector2) || zoom?.PropertyType != typeof(float) || reframe == null ||
                    dispatchParameters == null)
                {
                    return null;
                }

                Access access = new Access
                {
                    View = view,
                    Pan = pan,
                    Zoom = zoom,
                    Reframe = reframe,
                    Dispatch = dispatch,
                    DefaultDiagnostics = Activator.CreateInstance(dispatchParameters[1].ParameterType)
                };

                access.ViewModel = view.PropertyType.GetProperty("GraphViewModel", Instance);
                access.GraphState = access.ViewModel?.PropertyType.GetProperty("GraphModelState", Instance);
                access.StateGraphModel = access.GraphState?.PropertyType.GetProperty("GraphModel", Instance);
                access.GraphChangeScope = access.StateGraphModel?.PropertyType.GetProperty("ChangeDescriptionScope", Instance);
                access.ChangeDescription = access.GraphChangeScope?.PropertyType.GetProperty("ChangeDescription", Instance);
                access.StateUpdateScope = access.GraphState?.PropertyType.GetProperty("UpdateScope", Instance);
                if (access.ChangeDescription != null)
                {
                    access.MarkUpdated = access.StateUpdateScope?.PropertyType.GetMethod("MarkUpdated", Instance, null,
                        new[] { access.ChangeDescription.PropertyType }, null);
                }

                access.ViewSelection = view.PropertyType.GetProperty("ViewSelection", Instance);
                access.GetSelection = access.ViewSelection?.PropertyType.GetMethod("GetSelection", Instance);
                access.NodeModel = typeof(INode).GetProperty("NodeModel", Instance);
                access.UserNode = toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.IUserNodeModelImp")?.GetProperty("Node", Instance);
                access.ElementModel = toolkit.GetType("Unity.GraphToolkit.Editor.GraphElementModel");
                access.SelectionState = access.ViewModel?.PropertyType.GetProperty("SelectionState", Instance);
                access.SelectionUpdate = access.SelectionState?.PropertyType.GetProperty("UpdateScope", Instance);
                access.ClearSelection = access.SelectionUpdate?.PropertyType.GetMethod("ClearSelection", Instance);
                if (access.ElementModel != null && access.ClearSelection != null && access.NodeModel != null)
                {
                    access.SetSelection = access.SelectionUpdate.PropertyType.GetMethod("SelectElements", Instance, null,
                        new[] { typeof(IEnumerable<>).MakeGenericType(access.ElementModel), typeof(bool), typeof(bool) }, null);
                }
                Type selectCommand = toolkit.GetType("Unity.GraphToolkit.Editor.SelectElementsCommand");
                Type mode = selectCommand?.GetNestedType("SelectionMode", BindingFlags.Public | BindingFlags.NonPublic);
                if (access.GetSelection != null && access.NodeModel != null && access.UserNode != null &&
                    access.ElementModel != null && mode?.IsEnum == true && Enum.IsDefined(mode, "Replace") &&
                    dispatchParameters[0].ParameterType.IsAssignableFrom(selectCommand))
                {
                    access.ReplaceSelection = Enum.Parse(mode, "Replace");
                    access.Select = selectCommand.GetConstructor(Instance, null,
                        new[] { mode, typeof(bool), access.ElementModel.MakeArrayType() }, null);
                }

                return access;
            }
        }
    }
}
