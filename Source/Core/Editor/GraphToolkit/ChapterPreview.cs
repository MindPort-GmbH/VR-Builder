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
        private static readonly FieldInfo WindowHost = typeof(EditorWindow).GetField("m_Parent", InternalInstance);
        private static readonly Type DockArea = typeof(EditorWindow).Assembly.GetType("UnityEditor.DockArea");
        private static readonly MethodInfo RemoveTab = DockArea?.GetMethod("RemoveTab", InternalInstance, null,
            new[] { typeof(EditorWindow), typeof(bool), typeof(bool) }, null);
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
                TrackWindowBounds(window, restore: false);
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
                viewport = null;
                if (opened != null)
                {
                    if (opened.docked && WantsFloatingWindow())
                    {
                        // Let GTK finish opening the graph before moving its views to another host.
                        opened.rootVisualElement.schedule.Execute(AttachOpenedWindow).ExecuteLater(200);
                    }
                    else
                    {
                        AttachOpenedWindow();
                    }
                }
                foreach (EditorWindow window in previousWindows)
                {
                    if (window != null && ((IGraphWindow)window).Graph is ChapterPreviewGraph graph && !graph.Displays(chapter))
                    {
                        window.Close();
                    }
                }

                return true;

                void AttachOpenedWindow()
                {
                    if (opened == null || sourceChapter != chapter)
                    {
                        return;
                    }
                    TrackWindowBounds(opened, restore: true);
                    viewport = ChapterViewport.Attach(opened, chapter.Id, OnNativeStepSelected);
                    ChapterNavigationView.Attach(opened, chaptersLayout);
                    ChapterCanvasMenu.Attach(opened);
                    viewport?.SelectStep(GlobalEditorHandler.GetCurrentStep()?.Id);
                }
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

        private static void TrackWindowBounds(EditorWindow window, bool restore)
        {
            if (restore && WantsFloatingWindow())
            {
                Rect bounds = new Rect(
                    EditorPrefs.GetFloat(WindowBoundsKey + ".x"), EditorPrefs.GetFloat(WindowBoundsKey + ".y"),
                    EditorPrefs.GetFloat(WindowBoundsKey + ".width"), EditorPrefs.GetFloat(WindowBoundsKey + ".height"));
                object host = WindowHost?.GetValue(window);
                if (window.docked && DockArea?.IsInstanceOfType(host) == true && RemoveTab != null && CreateFloatingWindow != null)
                {
                    // Follow Unity's tab drag path to move the existing graph window out of the main dock.
                    RemoveTab.Invoke(host, new object[] { window, true, false });
                    CreateFloatingWindow.Invoke(null, new object[] { window, false, true, true });
                }
                if (!window.docked)
                {
                    window.position = bounds;
                }
            }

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
            UnityEngine.Object previewAsset = AssetDatabase.LoadMainAssetAtPath(GraphDatabase.GetGraphAssetPath(graph));
            return previewAsset != null && AssetDatabase.OpenAsset(previewAsset);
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
