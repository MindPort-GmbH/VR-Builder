using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens a regenerable Graph Toolkit asset without writing back to the source process.
    /// </summary>
    internal sealed class ChapterPreview : IGraphToolkitProcessView
    {
        internal const string CacheFolder = "Assets/VRBuilderGraphToolkitCache";
        private const string MenuPath = "Tools/VR Builder/Preview in Graph Toolkit (experimental)";
        private const string PreviewPath = CacheFolder + "/Chapter Preview." + ChapterPreviewGraph.Extension;
        private IChapter sourceChapter;

        [InitializeOnLoadMethod]
        private static void Register()
        {
            ProcessEditorMode.GraphToolkit = new ChapterPreview();
        }

        bool IGraphToolkitProcessView.IsOpen => PreviewWindows().Any();

        bool IGraphToolkitProcessView.Open(IChapter chapter)
        {
            try
            {
                foreach (EditorWindow window in PreviewWindows())
                {
                    if (sourceChapter == chapter && ((IGraphWindow)window).Graph is ChapterPreviewGraph graph && graph.Displays(chapter))
                    {
                        window.Focus();
                        return true;
                    }
                }

                bool opened = Open(chapter);
                if (opened)
                {
                    sourceChapter = chapter;
                }

                return opened;
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
                return false;
            }
        }

        void IGraphToolkitProcessView.Refresh(IChapter chapter)
        {
            Build(chapter, PreviewPath);
            sourceChapter = chapter;
        }

        bool IGraphToolkitProcessView.Close()
        {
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

        [MenuItem(MenuPath, false, 16)]
        private static void OpenActiveChapter()
        {
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            IChapter chapter = GlobalEditorHandler.GetCurrentChapter() ?? process?.Data.FirstChapter;
            if (chapter != null && !Open(chapter))
            {
                UnityEngine.Debug.LogError("VR Builder could not open the Graph Toolkit chapter preview.");
            }
        }

        [MenuItem(MenuPath, true)]
        private static bool HasChapter()
        {
            return GlobalEditorHandler.GetCurrentProcess()?.Data.FirstChapter != null;
        }

        internal static bool Open(IChapter chapter)
        {
            if (!AssetDatabase.IsValidFolder(CacheFolder))
            {
                AssetDatabase.CreateFolder("Assets", "VRBuilderGraphToolkitCache");
            }

            ChapterPreviewGraph graph = Build(chapter, PreviewPath);
            UnityEngine.Object previewAsset = AssetDatabase.LoadMainAssetAtPath(GraphDatabase.GetGraphAssetPath(graph));
            return previewAsset != null && AssetDatabase.OpenAsset(previewAsset);
        }

        internal static ChapterPreviewGraph Build(IChapter chapter, string path)
        {
            ChapterPreviewGraph graph = GraphDatabase.LoadGraph<ChapterPreviewGraph>(path)
                ?? GraphDatabase.CreateGraph<ChapterPreviewGraph>(path);
            graph.Rebuild(chapter);
            GraphDatabase.SaveGraph(graph);
            return graph;
        }
    }
}
