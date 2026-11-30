using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens a regenerable Graph Toolkit asset without writing back to the source process.
    /// </summary>
    internal sealed class ChapterPreview : IGraphToolkitProcessView
    {
        internal const string CacheFolder = "Assets/VRBuilderGraphToolkitCache";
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
            if (graph == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return true;
            }

            if (!ProcessGraphCommands.Save(graph, chapter))
            {
                return false;
            }

            try
            {
                GraphDatabase.SaveGraph(graph);
                return true;
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
                EditorUtility.DisplayDialog("VR Builder Process Editor",
                    "The graph cache could not be saved. See the Console for details.", "OK");
                return false;
            }
        }

        internal static bool ConfirmLeavingChapter(ChapterPreviewGraph graph, IChapter chapter, Func<int> choose, Func<bool> save)
        {
            if (graph == null || !graph.HasUnappliedChanges(chapter))
            {
                return true;
            }

            int decision = choose();
            return decision == 2 || (decision == 0 && save());
        }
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
            foreach (EditorWindow window in PreviewWindows())
            {
                var graph = (ChapterPreviewGraph)((IGraphWindow)window).Graph;
                if (graph.Displays(chapter) && step != null)
                {
                    graph.FindStepNode(step.Id)?.RefreshPresentation(step);
                    window.Repaint();
                }
            }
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

        private static IEnumerable<EditorWindow> PreviewWindows()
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
            if (!AssetDatabase.IsValidFolder(CacheFolder))
            {
                AssetDatabase.CreateFolder("Assets", "VRBuilderGraphToolkitCache");
            }

            string path = $"{CacheFolder}/{chapter.Id:N}.{ChapterPreviewGraph.Extension}";
            ChapterPreviewGraph graph = Build(chapter, path);
            UnityEngine.Object previewAsset = AssetDatabase.LoadMainAssetAtPath(GraphDatabase.GetGraphAssetPath(graph));
            return previewAsset != null && AssetDatabase.OpenAsset(previewAsset);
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
