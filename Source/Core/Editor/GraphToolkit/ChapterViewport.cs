using System;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Preserves native canvas navigation within the editor session when GTK creates a new window per chapter.
    /// </summary>
    internal sealed class ChapterViewport
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Access Native = Application.unityVersion == "6000.6.11f1" ? Access.TryCreate() : null;

        private readonly EditorWindow window;
        private readonly Guid chapterId;
        private object view;

        private ChapterViewport(EditorWindow window, Guid chapterId)
        {
            this.window = window;
            this.chapterId = chapterId;
        }

        internal static ChapterViewport Attach(EditorWindow window, Guid chapterId)
        {
            if (Native == null)
            {
                return null;
            }

            ChapterViewport viewport = new ChapterViewport(window, chapterId);
            // Unity frames the canvas during its initial layout. Restore after that pass.
            window.rootVisualElement.schedule.Execute(viewport.Initialize).ExecuteLater(100);
            return viewport;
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
        }

        private void OnDetach(DetachFromPanelEvent evt)
        {
            Capture();
            view = null;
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
        // optional viewport integration isolated from loading and editing process data.
        private sealed class Access
        {
            internal PropertyInfo View;
            internal PropertyInfo Pan;
            internal PropertyInfo Zoom;
            internal ConstructorInfo Reframe;
            internal MethodInfo Dispatch;
            internal object DefaultDiagnostics;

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
                MethodInfo dispatch = view?.PropertyType.GetMethod("Dispatch", Instance);
                ParameterInfo[] dispatchParameters = dispatch?.GetParameters();
                if (pan?.PropertyType != typeof(Vector2) || zoom?.PropertyType != typeof(float) || reframe == null ||
                    dispatchParameters?.Length != 2 || !dispatchParameters[0].ParameterType.IsAssignableFrom(command) ||
                    !dispatchParameters[1].ParameterType.IsEnum)
                {
                    return null;
                }

                return new Access
                {
                    View = view,
                    Pan = pan,
                    Zoom = zoom,
                    Reframe = reframe,
                    Dispatch = dispatch,
                    DefaultDiagnostics = Activator.CreateInstance(dispatchParameters[1].ParameterType)
                };
            }
        }
    }
}
