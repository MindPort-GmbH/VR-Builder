using System;
using System.Collections.Generic;
using System.IO;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    internal static class ProcessGraphCommands
    {
        internal delegate IRevertableCommand CreateCommand(ChapterPreviewGraph graph, IChapter chapter, out string message);

        internal static void Apply(EditorWindow window, CreateCommand create, Func<bool> confirm = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ShowMessage("Exit Play Mode before editing the process.");
                return;
            }

            ChapterPreviewGraph graph = (window as IGraphWindow)?.Graph as ChapterPreviewGraph;
            IChapter chapter = graph?.GetActiveChapter();
            if (chapter == null)
            {
                ShowMessage("Open this chapter with the experimental Process Editor to apply changes.");
                return;
            }

            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    ShowMessage("The process file changed on disk. Resolve the external change before applying changes.");
                    return;
                }
            }
            catch (IOException)
            {
                ShowMessage("The process file is currently unavailable. Try again when it can be read.");
                return;
            }

            IRevertableCommand command = create(graph, chapter, out string message);
            if (command == null)
            {
                ShowMessage(message ?? "There are no changes to apply.");
                return;
            }

            if (confirm != null && !confirm())
            {
                return;
            }

            RevertableChangesHandler.Do(command);
            if (window != null)
            {
                window.Repaint();
            }
        }

        internal static bool Save(ChapterPreviewGraph graph, IChapter chapter, bool onlyIfModified = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ShowMessage("Exit Play Mode before saving the process.");
                return false;
            }

            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (process == null || chapter == null || graph?.GetActiveChapter() != chapter)
            {
                ShowMessage("Open this chapter with the experimental Process Editor to save its process.");
                return false;
            }

            if (!ProcessFileChangePrompt.SaveInteractively(process,
                (out string message) => SaveProcess(onlyIfModified, false, out message),
                overwrite: (out string message) => SaveProcess(false, true, out message)))
            {
                return false;
            }

            bool SaveProcess(bool checkForChanges, bool overwriteExternalChanges, out string message) =>
                TrySaveCanvas(graph, chapter, () => ProcessAssetManager.TrySave(process, checkForChanges, overwriteExternalChanges), out message);

            bool graphSaved = true;
            void OnGraphSaveLog(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error || type == LogType.Exception)
                {
                    graphSaved = false;
                }
            }

            // Graph Toolkit can report a write failure by logging an error without throwing.
            Application.logMessageReceived += OnGraphSaveLog;
            try
            {
                GraphDatabase.SaveGraph(graph);
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
                graphSaved = false;
            }
            finally
            {
                Application.logMessageReceived -= OnGraphSaveLog;
            }

            if (!graphSaved)
            {
                ShowMessage("The process was saved, but the graph cache could not be saved. See the Console for details.");
            }
            return graphSaved;
        }

        internal static bool TrySaveCanvas(ChapterPreviewGraph graph, IChapter chapter, Func<bool> save, out string message)
        {
            if (!TryWithCanvasDraft(graph, chapter, save, out IRevertableCommand draft, out message))
            {
                return false;
            }

            if (draft != null)
            {
                RevertableChangesHandler.Do(draft);
            }
            return true;
        }

        internal static bool TryWithCanvasDraft(ChapterPreviewGraph graph, IChapter chapter, Func<bool> action,
            out IRevertableCommand draft, out string message)
        {
            draft = null;
            message = null;
            if (!graph.HasUnappliedChanges(chapter))
            {
                return action();
            }

            var edits = new List<IRevertableCommand>();
            foreach (CreateCommand create in CanvasEdits)
            {
                IRevertableCommand edit = create(graph, chapter, out message);
                if (message != null)
                {
                    return false;
                }
                if (edit != null)
                {
                    edits.Add(edit);
                }
            }

            int applied = 0;
            graph.ModelOnlyEdits = true;
            try
            {
                foreach (IRevertableCommand edit in edits)
                {
                    applied++;
                    edit.Do();
                }
                if (!action())
                {
                    return false;
                }
            }
            finally
            {
                // A failed operation must leave the model and canvas draft as they were.
                while (applied > 0)
                {
                    edits[--applied].Undo();
                }
                graph.ModelOnlyEdits = false;
            }

            if (edits.Count != 0)
            {
                draft = new ProcessCommand(() => edits.ForEach(edit => edit.Do()), () =>
                {
                    for (int index = edits.Count - 1; index >= 0; index--)
                    {
                        edits[index].Undo();
                    }
                });
            }
            return true;
        }

        private static readonly CreateCommand[] CanvasEdits =
        {
            ChapterLayoutEditing.CreateCommand,
            ChapterNameEditing.CreateCommand,
            ChapterConnectionEditing.CreateCommand,
        };

        private static void ShowMessage(string message)
        {
            EditorUtility.DisplayDialog("VR Builder Process Editor", message, "OK");
        }
    }
}
