using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using VRBuilder.Core.Editor.UI.GraphView;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens the Graph Toolkit asset for a chapter without writing back to the source process.
    /// </summary>
    internal sealed class ChapterPreview : IGraphToolkitProcessView
    {
        internal const string CacheFolder = ChapterGraphFiles.Folder;
        private const BindingFlags InternalInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly Assembly Toolkit = typeof(IGraphWindow).Assembly;
        private static readonly Type ToolkitWindow = Toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.GraphViewEditorWindowImp");
        private static readonly PropertyInfo GraphTool = ToolkitWindow?.GetProperty("GraphTool", InternalInstance);
        private static readonly FieldInfo GraphModel = typeof(Graph).GetField("m_Implementation", InternalInstance);
        private static readonly Type LoadCommand = Toolkit.GetType("Unity.GraphToolkit.Editor.LoadGraphCommand");
        private static readonly Type LoadStrategy = LoadCommand?.GetNestedType("LoadStrategies", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Type Diagnostics = Toolkit.GetType("Unity.GraphToolkit.CSO.Diagnostics");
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

        bool IGraphToolkitProcessView.Close()
        {
            viewport?.Capture();
            viewport = null;
            EditorWindow[] windows = PreviewWindows().ToArray();
            foreach (EditorWindow window in windows)
            {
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
            return TryOpenWindow(Build(chapter));
        }

        private static bool TryOpenWindow(ChapterPreviewGraph graph)
        {
            Type modelType = Toolkit.GetType("Unity.GraphToolkit.Editor.GraphModel");
            Type commandType = Toolkit.GetType("Unity.GraphToolkit.CSO.ICommand");
            if (GraphTool == null || modelType == null ||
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

            // Show the window normally, then load the graph through GTK's native command.
            EditorWindow window = (EditorWindow)ScriptableObject.CreateInstance(ToolkitWindow);
            try
            {
                window.Show();
                object command = load.Invoke(new[] { model, null, Activator.CreateInstance(LoadStrategy), -1, string.Empty });
                dispatch.Invoke(GraphTool.GetValue(window), new[] { command, Activator.CreateInstance(Diagnostics) });
                window.Focus();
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
