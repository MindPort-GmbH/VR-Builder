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

        internal static void SaveInteractively(IProcess process)
        {
            try
            {
                if (ProcessAssetManager.HasExternalFileChange())
                {
                    Resolve(process);
                }
                else
                {
                    SaveAndReportFailure(process);
                }
            }
            catch (IOException)
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", "The process file is unavailable. Try saving again when it can be read.", "OK");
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
                    Resolve(process);
                }
            }
            catch (IOException)
            {
                OnExternalFileChange(null, EventArgs.Empty);
            }
        }

        private static void Resolve(IProcess process)
        {
            int decision = EditorUtility.DisplayDialogComplex("External process file change",
                "The process changed on disk. Reloading discards unsaved process edits. Saving the loaded process overwrites the changed files.",
                "Reload from Disk", "Cancel", "Overwrite on Disk");
            if (decision == 0)
            {
                GlobalEditorHandler.ReloadCurrentProcessFromDisk(process);
            }
            else if (decision == 2)
            {
                SaveAndReportFailure(process, overwriteExternalChanges: true);
            }
        }

        private static void SaveAndReportFailure(IProcess process, bool overwriteExternalChanges = false)
        {
            if (!ProcessAssetManager.TrySave(process, overwriteExternalChanges: overwriteExternalChanges))
            {
                EditorUtility.DisplayDialog("VR Builder Process Editor", "The process could not be saved. See the Console for details.", "OK");
            }
        }
    }
}
