using System;
using Unity.GraphToolkit.Editor.GraphVisualization;
using UnityEditor;
using UnityEngine;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Displays the running Step on the open chapter without changing the serialized graph.
    /// </summary>
    [InitializeOnLoad]
    internal static class PlayModeGraphHighlight
    {
        private static Context visualization;
        private static Hash128 graphId;
        private static Hash128 shownNodeId;
        private static IProcess observedProcess;
        private static Guid observedChapterId;
        private static IChapter observedChapter;
        private static double nextRefresh;

        static PlayModeGraphHighlight()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            if (EditorApplication.isPlaying)
            {
                EditorApplication.update += Update;
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                EditorApplication.update -= Update;
                EditorApplication.update += Update;
                nextRefresh = 0;
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Stop();
            }
        }

        private static void Update()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < nextRefresh)
            {
                return;
            }

            nextRefresh = now + 0.05;
            IProcess process = ProcessRunner.Current;
            ChapterPreviewGraph graph = ProcessEditorMode.UseGraphToolkit ? ChapterPreview.FindOpenGraph() : null;
            if (graph == null || process == null || process.LifeCycle.Stage == Stage.Inactive)
            {
                Clear();
                return;
            }

            if (observedProcess != process || observedChapterId != graph.ChapterId)
            {
                observedProcess = process;
                observedChapterId = graph.ChapterId;
                observedChapter = ChapterNavigationToolbar.ResolveChapter(process, observedChapterId);
            }

            ChapterStepNode activeNode = FindActiveNode(graph, observedChapter);
            if (activeNode == null)
            {
                Clear();
                return;
            }

            if (visualization == null || !visualization.IsValid || graphId != graph.ID)
            {
                Clear();
                graphId = graph.ID;
                visualization = Registry.CreateVisualizationContext(graphId);
                visualization.NodeCustomizationEnabled = true;
            }

            if (shownNodeId != activeNode.ID)
            {
                if (shownNodeId.isValid)
                {
                    TrySetHighlight(shownNodeId, false);
                    shownNodeId = default;
                }

                if (TrySetHighlight(activeNode.ID, true))
                {
                    shownNodeId = activeNode.ID;
                }
            }
        }

        private static bool TrySetHighlight(Hash128 id, bool active)
        {
            try
            {
                NodeReference node = visualization.GetNodeReference(id);
                if (active)
                {
                    node.FillAmount = 100f;
                }
                else
                {
                    node.ClearCustomization();
                }

                return true;
            }
            catch (ArgumentException exception) when (exception.ParamName == "NodeID")
            {
                // GTK can cull a node view while the underlying node remains in the graph.
                return false;
            }
        }

        internal static ChapterStepNode FindActiveNode(ChapterPreviewGraph graph, IChapter chapter)
        {
            IStep step = chapter?.Data.Current;
            return graph.Displays(chapter) && step != null && step.LifeCycle.Stage != Stage.Inactive ? graph.FindStepNode(step.Id) : null;
        }

        private static void Clear()
        {
            visualization?.Dispose();
            visualization = null;
            shownNodeId = default;
        }

        private static void Stop()
        {
            EditorApplication.update -= Update;
            Clear();
            observedProcess = null;
            observedChapter = null;
            observedChapterId = Guid.Empty;
        }
    }
}
