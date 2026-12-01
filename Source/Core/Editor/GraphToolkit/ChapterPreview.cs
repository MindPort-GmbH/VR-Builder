using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.UI.GraphView;
using VRBuilder.Core.Editor.UI.Windows;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens the Graph Toolkit asset for a chapter without writing back to the source process.
    /// </summary>
    internal sealed class ChapterPreview : IGraphToolkitProcessView
    {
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
            RenameProcessPopup.ProcessRenamed += ChapterGraphFiles.RenameProcessFolder;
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
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            IChapter chapter = ChapterNavigationToolbar.ResolveChapter(process, graph.ChapterId);
            if (chapter != null)
            {
                MigrateLegacyGraphs();
                if (GetGraphFolder(graph) != ChapterGraphFiles.ProcessFolder(process.Data.Name))
                {
                    return;
                }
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

        private void OnNativeStepSelected(ChapterPreviewGraph graph, Guid? stepId)
        {
            IChapter chapter = graph.GetActiveChapter();
            if (chapter == null || chapter != sourceChapter)
            {
                return;
            }

            IStep step = stepId.HasValue ? chapter.Data.Steps.FirstOrDefault(candidate => candidate.Id == stepId.Value) : null;
            if (step == GlobalEditorHandler.GetCurrentStep())
            {
                return;
            }

            updatingFromNativeSelection = true;
            try
            {
                if (step == null)
                {
                    SessionState.SetString(SelectionKey(chapter), string.Empty);
                    GlobalEditorHandler.RestoreGraphToolkitChapter(chapter, null);
                }
                else
                {
                    GlobalEditorHandler.ChangeCurrentStep(step);
                }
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
                string processName = GlobalEditorHandler.GetCurrentProcess()?.Data.Name;
                if (processName == null)
                {
                    return false;
                }
                string processFolder = ChapterGraphFiles.ProcessFolder(processName);
                MigrateLegacyGraphs();
                EditorWindow[] previousWindows = PreviewWindows().ToArray();
                foreach (EditorWindow window in previousWindows)
                {
                    var graph = (ChapterPreviewGraph)((IGraphWindow)window).Graph;
                    if (graph.Displays(chapter) && GetGraphFolder(graph) == processFolder)
                    {
                        if (sourceChapter != chapter)
                        {
                            if (sourceChapter != null)
                            {
                                // The process was reloaded under the same chapter ID.
                                UpdateGraph(graph, () => Reload(graph, chapter));
                            }
                            BindChapter(window, chapter);
                        }
                        window.Focus();
                        return true;
                    }
                }

                EditorWindow previous = previousWindows.FirstOrDefault();
                viewport?.Capture();
                if (!TryOpenWindow(Build(processName, chapter), previous, out EditorWindow opened))
                {
                    return false;
                }

                BindChapter(opened, chapter);
                if (previous == null)
                {
                    ChapterNavigationView.Attach(opened);
                    ChapterCanvasMenu.Attach(opened);
                }

                return true;

            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
                return false;
            }
        }

        private void BindChapter(EditorWindow window, IChapter chapter)
        {
            viewport?.Detach();
            sourceChapter = chapter;
            viewport = ChapterViewport.Attach(window, chapter.Id, OnNativeStepSelected);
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
            viewport?.Detach();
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

        private static bool TryOpenWindow(ChapterPreviewGraph graph, EditorWindow previous, out EditorWindow window)
        {
            window = null;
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
            window = previous ?? (EditorWindow)ScriptableObject.CreateInstance(ToolkitWindow);
            try
            {
                if (previous == null)
                {
                    window.Show();
                }
                object command = load.Invoke(new[] { model, null, Activator.CreateInstance(LoadStrategy), -1, string.Empty });
                dispatch.Invoke(GraphTool.GetValue(window), new[] { command, Activator.CreateInstance(Diagnostics) });
                window.Focus();
                return true;
            }
            catch
            {
                if (previous == null)
                {
                    window.Close();
                }
                throw;
            }
        }

        private static string GetGraphFolder(ChapterPreviewGraph graph) =>
            Path.GetDirectoryName(GraphDatabase.GetGraphAssetPath(graph))?.Replace(Path.DirectorySeparatorChar, '/');

        internal static ChapterPreviewGraph Build(string processName, IChapter chapter) => Build(chapter, ChapterGraphFiles.ResolvePath(processName, chapter));

        internal static string FindGraphAssetPath(string processName, IChapter chapter) => ChapterGraphFiles.FindPath(processName, chapter.Id);

        internal static void RenameGraphAsset(string processName, IChapter chapter, string name) => ChapterGraphFiles.Rename(processName, chapter.Id, name);

        private static void MigrateLegacyGraphs()
        {
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (process != null)
            {
                ChapterGraphFiles.MigrateLegacyGraphs(process.Data.Name, ProcessStepSearch.EnumerateChapterRoutes(process).Select(route => route[^1]));
            }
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
