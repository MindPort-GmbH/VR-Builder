using System;
using System.IO;
using UnityEditor;
using VRBuilder.Core.Editor.UI.Windows;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// Keeps the editor's loaded process and externally changed files from overwriting each other.
    /// </summary>
    [InitializeOnLoad]
    internal static class ProcessFileChangePrompt
    {
        internal delegate bool SaveAttempt(out string message);

        private static readonly object sync = new object();
        private static DateTime lastNotice;
        private static bool pending;

        static ProcessFileChangePrompt()
        {
            ProcessAssetManager.ExternalFileChange += OnExternalFileChange;
            EditorApplication.update += CheckChanges;
        }

        internal static bool SaveIfUnchanged(IProcess process)
        {
            if (ProcessAssetManager.IsAutosaveSuppressed(process))
            {
                return true;
            }

            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    UnityEngine.Debug.LogWarning("VR Builder left externally changed files intact. Resolve the change in the Process Editor before saving.");
                    return false;
                }

                return ProcessAssetManager.TrySave(process, onlyIfModified: true);
            }
            catch (IOException exception)
            {
                UnityEngine.Debug.LogException(exception);
                return false;
            }
        }

        internal static bool SaveInteractively(IProcess process, SaveAttempt save, Func<int> chooseExternalChange = null,
            SaveAttempt overwrite = null)
        {
            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    return Resolve(process, overwrite ?? save, (chooseExternalChange ?? AskAboutExternalChange)());
                }
                else
                {
                    return SaveAndReportFailure(save);
                }
            }
            catch (IOException)
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", "The process file is unavailable. Try saving again when it can be read.", "OK");
                return false;
            }
        }

        internal static void CheckOnOpen()
        {
            OnExternalFileChange(null, EventArgs.Empty);
        }

        private static void OnExternalFileChange(object sender, EventArgs args)
        {
            lock (sync)
            {
                pending = true;
                lastNotice = DateTime.UtcNow;
            }
        }

        private static void CheckChanges()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            lock (sync)
            {
                if (!pending || DateTime.UtcNow - lastNotice < TimeSpan.FromMilliseconds(200))
                {
                    return;
                }

                pending = false;
            }

            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (process == null || !WindowUtils.IsAnyProcessEditorOpen())
            {
                return;
            }

            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    Resolve(process, (out string message) =>
                    {
                        message = null;
                        return ProcessAssetManager.TrySave(process, overwriteExternalChanges: true);
                    }, AskAboutExternalChange());
                }
            }
            catch (IOException)
            {
                OnExternalFileChange(null, EventArgs.Empty);
            }
        }

        private static int AskAboutExternalChange()
        {
            return EditorUtility.DisplayDialogComplex("External process file change",
                "The process changed on disk. Reloading discards unsaved process edits. Saving the loaded process overwrites the changed files.",
                "Reload from Disk", "Cancel", "Overwrite on Disk");
        }

        private static bool Resolve(IProcess process, SaveAttempt save, int decision)
        {
            if (decision == 0)
            {
                GlobalEditorHandler.ReloadCurrentProcessFromDisk(process);
            }
            else if (decision == 2)
            {
                return SaveAndReportFailure(save);
            }

            return false;
        }

        private static bool SaveAndReportFailure(SaveAttempt save)
        {
            if (save(out string message))
            {
                return true;
            }

            EditorUtility.DisplayDialog("VR Builder Process Editor", message ?? "The process could not be saved. See the Console for details.", "OK");
            return false;
        }
    }
}
