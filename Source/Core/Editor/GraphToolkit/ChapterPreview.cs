using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using VRBuilder.Core.Editor.UI.GraphView;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens the Graph Toolkit asset for a chapter without writing back to the source process.
    /// </summary>
    internal sealed class ChapterPreview : IGraphToolkitProcessView
    {
        internal const string CacheFolder = ChapterGraphFiles.Folder;
        private const string WindowBoundsKey = "VRBuilder.GraphToolkit.ProcessEditor.WindowBounds";
        private const string FloatingWindowKey = WindowBoundsKey + ".floating";
        private const BindingFlags InternalInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly Assembly Toolkit = typeof(IGraphWindow).Assembly;
        private static readonly Type ToolkitWindow = Toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.GraphViewEditorWindowImp");
        private static readonly PropertyInfo GraphTool = ToolkitWindow?.GetProperty("GraphTool", InternalInstance);
        private static readonly FieldInfo GraphModel = typeof(Graph).GetField("m_Implementation", InternalInstance);
        private static readonly Type LoadCommand = Toolkit.GetType("Unity.GraphToolkit.Editor.LoadGraphCommand");
        private static readonly Type LoadStrategy = LoadCommand?.GetNestedType("LoadStrategies", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Type Diagnostics = Toolkit.GetType("Unity.GraphToolkit.CSO.Diagnostics");
        private static readonly MethodInfo CreateFloatingWindow = typeof(EditorWindow).GetMethod("CreateNewWindowForEditorWindow",
            BindingFlags.Static | BindingFlags.NonPublic, null,
            new[] { typeof(EditorWindow), typeof(bool), typeof(bool), typeof(bool) }, null);
        private IChapter sourceChapter;
        private ChapterViewport viewport;
        private bool updatingFromNativeSelection;

        [InitializeOnLoadMethod]
        private static void Register()
        {
            ChapterPreview editor = new ChapterPreview();
            ProcessEditorMode.GraphToolkit = editor;
            EditorApplication.delayCall += editor.RestoreOpenChapter;
        }

        private void RestoreOpenChapter()
        {
            if (!ProcessEditorMode.UseGraphToolkit)
            {
                return;
            }

            EditorWindow window = PreviewWindows().FirstOrDefault();
            if (window == null)
            {
                return;
            }

            var graph = (ChapterPreviewGraph)((IGraphWindow)window).Graph;
            IChapter chapter = ChapterNavigationToolbar.ResolveChapter(GlobalEditorHandler.GetCurrentProcess(), graph.ChapterId);
            if (chapter != null)
            {
                MigrateLegacyGraphs();
                sourceChapter = chapter;
                viewport = ChapterViewport.Attach(window, chapter.Id, OnNativeStepSelected);
                ChapterNavigationView.Attach(window);
                ChapterCanvasMenu.Attach(window);
                TrackWindowBounds(window);
                IStep step = RestoreSelection(chapter);
                GlobalEditorHandler.RestoreGraphToolkitChapter(chapter, step);
                viewport?.SelectStep(step?.Id);
            }
        }

        void IGraphToolkitProcessView.RememberSelection(IChapter chapter, IStep step)
        {
            SessionState.SetString(SelectionKey(chapter), step?.Id.ToString("N") ?? string.Empty);
            if (sourceChapter == chapter && !updatingFromNativeSelection)
            {
                viewport?.SelectStep(step?.Id);
            }
        }

        private void OnNativeStepSelected(ChapterPreviewGraph graph, Guid stepId)
        {
            IChapter chapter = graph.GetActiveChapter();
            if (chapter == null || chapter != sourceChapter)
            {
                return;
            }

            IStep step = chapter.Data.Steps.FirstOrDefault(candidate => candidate.Id == stepId);
            if (step == null || step == GlobalEditorHandler.GetCurrentStep())
            {
                return;
            }

            updatingFromNativeSelection = true;
            try
            {
                GlobalEditorHandler.ChangeCurrentStep(step);
            }
            finally
            {
                updatingFromNativeSelection = false;
            }
        }

        private static IStep RestoreSelection(IChapter chapter)
        {
            string stored = SessionState.GetString(SelectionKey(chapter), "-");
            if (stored == "-")
            {
                return chapter.ChapterMetadata.LastSelectedStep;
            }

            return Guid.TryParseExact(stored, "N", out Guid id)
                ? chapter.Data.Steps.FirstOrDefault(step => step.Id == id)
                : null;
        }

        private static string SelectionKey(IChapter chapter) => "VRBuilder.GraphToolkit.SelectedStep." + chapter.Id.ToString("N");

        bool IGraphToolkitProcessView.IsOpen => PreviewWindows().Any();

        bool IGraphToolkitProcessView.ConfirmLeavingChapter(IChapter chapter)
        {
            ChapterPreviewGraph graph = PreviewWindows().OfType<IGraphWindow>().Select(window => window.Graph)
                .OfType<ChapterPreviewGraph>().FirstOrDefault(candidate => candidate.Displays(chapter));
            return SaveBeforeLeavingChapter(graph, chapter,
                (preview, source) => ProcessGraphCommands.Save(preview, source, onlyIfModified: true));
        }

        internal static bool SaveBeforeLeavingChapter(ChapterPreviewGraph graph, IChapter chapter, Func<ChapterPreviewGraph, IChapter, bool> save) =>
            graph == null || EditorApplication.isPlayingOrWillChangePlaymode || save(graph, chapter);

        bool IGraphToolkitProcessView.Open(IChapter chapter)
        {
            try
            {
                EditorWindow[] previousWindows = PreviewWindows().ToArray();
                foreach (EditorWindow window in previousWindows)
                {
                    if (sourceChapter == chapter && ((IGraphWindow)window).Graph is ChapterPreviewGraph graph && graph.Displays(chapter))
                    {
                        window.Focus();
                        return true;
                    }
                }

                EditorWindow previous = previousWindows.FirstOrDefault(window =>
                    ((ChapterPreviewGraph)((IGraphWindow)window).Graph).Displays(sourceChapter));
                ChaptersOverlay chapters = previous?.overlayCanvas.overlays.OfType<ChaptersOverlay>().FirstOrDefault();
                SaveData chaptersLayout = chapters == null ? null : new SaveData(chapters);
                RememberWindowBounds(previous);
                viewport?.Capture();
                if (!Open(chapter))
                {
                    return false;
                }

                sourceChapter = chapter;
                EditorWindow opened = PreviewWindows().FirstOrDefault(window => ((ChapterPreviewGraph)((IGraphWindow)window).Graph).Displays(chapter));
                viewport = opened != null ? ChapterViewport.Attach(opened, chapter.Id, OnNativeStepSelected) : null;
                if (opened != null)
                {
                    TrackWindowBounds(opened);
                    ChapterNavigationView.Attach(opened, chaptersLayout);
                    ChapterCanvasMenu.Attach(opened);
                }
                foreach (EditorWindow window in previousWindows)
                {
                    if (window != null && ((IGraphWindow)window).Graph is ChapterPreviewGraph graph && !graph.Displays(chapter))
                    {
                        window.Close();
                    }
                }

                return true;

            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
                return false;
            }
        }

        void IGraphToolkitProcessView.RefreshStep(IChapter chapter, IStep step)
        {
            if (step == null)
            {
                return;
            }

            foreach (var windows in PreviewWindows().GroupBy(window => (ChapterPreviewGraph)((IGraphWindow)window).Graph))
            {
                if (windows.Key.Displays(chapter) && windows.Key.FindStepNode(step.Id) is ChapterStepNode node)
                {
                    ChapterViewport.UpdateGraph(windows, () => node.RefreshPresentation(step));
                }
            }
        }

        internal static void UpdateGraph(ChapterPreviewGraph graph, Action edit)
        {
            ChapterViewport.UpdateGraph(PreviewWindows().Where(window => ((IGraphWindow)window).Graph == graph), edit);
        }

        internal static void Reload(ChapterPreviewGraph graph, IChapter chapter)
        {
            graph.Rebuild(chapter);
            GraphDatabase.SaveGraph(graph);
        }

        private static bool WantsFloatingWindow() =>
            EditorPrefs.HasKey(WindowBoundsKey + ".width") && EditorPrefs.GetBool(FloatingWindowKey, true);

        private static void TrackWindowBounds(EditorWindow window)
        {
            var root = window.rootVisualElement;
            root.schedule.Execute(() => RememberWindowBounds(window)).Every(250);
            root.RegisterCallback<DetachFromPanelEvent>(evt =>
            {
                if (evt.target == root)
                {
                    RememberWindowBounds(window);
                }
            });
        }

        private static void RememberWindowBounds(EditorWindow window)
        {
            if (window == null || window.maximized)
            {
                return;
            }

            bool floating = !window.docked;
            if (EditorPrefs.GetBool(FloatingWindowKey, !floating) != floating)
            {
                EditorPrefs.SetBool(FloatingWindowKey, floating);
            }
            if (!floating)
            {
                return;
            }

            Rect bounds = window.position;
            if (bounds.width <= 0 || bounds.height <= 0 || EditorPrefs.GetFloat(WindowBoundsKey + ".width") == bounds.width &&
                EditorPrefs.GetFloat(WindowBoundsKey + ".height") == bounds.height &&
                EditorPrefs.GetFloat(WindowBoundsKey + ".x") == bounds.x && EditorPrefs.GetFloat(WindowBoundsKey + ".y") == bounds.y)
            {
                return;
            }

            EditorPrefs.SetFloat(WindowBoundsKey + ".x", bounds.x);
            EditorPrefs.SetFloat(WindowBoundsKey + ".y", bounds.y);
            EditorPrefs.SetFloat(WindowBoundsKey + ".width", bounds.width);
            EditorPrefs.SetFloat(WindowBoundsKey + ".height", bounds.height);
        }

        bool IGraphToolkitProcessView.Close()
        {
            viewport?.Capture();
            viewport = null;
            EditorWindow[] windows = PreviewWindows().ToArray();
            foreach (EditorWindow window in windows)
            {
                RememberWindowBounds(window);
                window.Close();
            }

            return windows.Length > 0;
        }

        internal static IEnumerable<EditorWindow> PreviewWindows()
        {
            return Resources.FindObjectsOfTypeAll<EditorWindow>()
                .Where(window => window is IGraphWindow graphWindow && graphWindow.Graph is ChapterPreviewGraph);
        }

        internal static ChapterPreviewGraph FindOpenGraph()
        {
            return PreviewWindows().OfType<IGraphWindow>().Select(window => window.Graph).OfType<ChapterPreviewGraph>().FirstOrDefault();
        }

        private static bool Open(IChapter chapter)
        {
            MigrateLegacyGraphs();
            ChapterPreviewGraph graph = Build(chapter);
            if (WantsFloatingWindow() && !PreviewWindows().Any(window =>
                ((ChapterPreviewGraph)((IGraphWindow)window).Graph).Displays(chapter)) && TryOpenFloating(graph))
            {
                return true;
            }

            UnityEngine.Object previewAsset = AssetDatabase.LoadMainAssetAtPath(GraphDatabase.GetGraphAssetPath(graph));
            return previewAsset != null && AssetDatabase.OpenAsset(previewAsset);
        }

        private static bool TryOpenFloating(ChapterPreviewGraph graph)
        {
            Type modelType = Toolkit.GetType("Unity.GraphToolkit.Editor.GraphModel");
            Type commandType = Toolkit.GetType("Unity.GraphToolkit.CSO.ICommand");
            if (CreateFloatingWindow == null || GraphTool == null || modelType == null ||
                commandType == null || Diagnostics?.IsEnum != true || LoadStrategy?.IsEnum != true ||
                GraphModel?.GetValue(graph) is not object model || !modelType.IsInstanceOfType(model))
            {
                return false;
            }

            var load = LoadCommand.GetConstructor(InternalInstance, null,
                new[] { modelType, typeof(GameObject), LoadStrategy, typeof(int), typeof(string) }, null);
            var dispatch = GraphTool.PropertyType.GetMethod("Dispatch", InternalInstance, null,
                new[] { commandType, Diagnostics }, null);
            if (load == null || dispatch == null)
            {
                return false;
            }

            // Use GTK's native graph-load command in a window that has never been docked.
            EditorWindow window = (EditorWindow)ScriptableObject.CreateInstance(ToolkitWindow);
            try
            {
                Rect bounds = new Rect(
                    EditorPrefs.GetFloat(WindowBoundsKey + ".x"), EditorPrefs.GetFloat(WindowBoundsKey + ".y"),
                    EditorPrefs.GetFloat(WindowBoundsKey + ".width"), EditorPrefs.GetFloat(WindowBoundsKey + ".height"));
                window.position = bounds;
                CreateFloatingWindow.Invoke(null, new object[] { window, false, true, true });
                object command = load.Invoke(new[] { model, null, Activator.CreateInstance(LoadStrategy), -1, string.Empty });
                dispatch.Invoke(GraphTool.GetValue(window), new[] { command, Activator.CreateInstance(Diagnostics) });
                window.Focus();
                window.position = bounds;
                window.rootVisualElement.schedule.Execute(() => window.position = bounds);
                return true;
            }
            catch
            {
                window.Close();
                throw;
            }
        }

        internal static ChapterPreviewGraph Build(IChapter chapter) => Build(chapter, ChapterGraphFiles.ResolvePath(chapter));

        internal static string FindGraphAssetPath(IChapter chapter) => ChapterGraphFiles.FindPath(chapter.Id);

        internal static void RenameGraphAsset(IChapter chapter, string name) => ChapterGraphFiles.Rename(chapter.Id, name);

        private static void MigrateLegacyGraphs()
        {
            ChapterGraphFiles.MigrateLegacyGraphs(ProcessStepSearch.EnumerateChapterRoutes(GlobalEditorHandler.GetCurrentProcess())
                .Select(route => route[^1]));
        }

        internal static ChapterPreviewGraph Build(IChapter chapter, string path)
        {
            ChapterPreviewGraph graph = GraphDatabase.LoadGraph<ChapterPreviewGraph>(path)
                ?? GraphDatabase.CreateGraph<ChapterPreviewGraph>(path);
            Reload(graph, chapter);
            return graph;
        }
    }
}
