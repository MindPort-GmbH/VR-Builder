using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Opens a regenerable Graph Toolkit asset without writing back to the source process.
    /// </summary>
    internal static class ChapterPreview
    {
        internal const string CacheFolder = "Assets/VRBuilderGraphToolkitCache";
        private const string MenuPath = "Tools/VR Builder/Preview in Graph Toolkit (experimental)";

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

            string path = $"{CacheFolder}/Chapter Preview.{ChapterPreviewGraph.Extension}";
            ChapterPreviewGraph graph = Build(chapter, path);
            Object previewAsset = AssetDatabase.LoadMainAssetAtPath(GraphDatabase.GetGraphAssetPath(graph));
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
