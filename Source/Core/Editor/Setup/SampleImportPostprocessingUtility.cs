using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Localization.Plugins.XLIFF.V12;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRBuilder.Core.Serialization.Pef;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>
    /// Reusable helpers for sample import postprocessing.
    /// </summary>
    public static class SampleImportPostprocessingUtility
    {
        private const string sampleImportedFlagFileName = "ImportSamplePostProcessingFlag.md";
        private const string openSceneAfterReloadFlagKey = "VRB.SampleImport.OpenSceneAfterReload.Flag";
        private const string openSceneAfterReloadNameKey = "VRB.SampleImport.OpenSceneAfterReload.SceneName";
        private const string openSceneAfterReloadsSampleRootPathKey = "VRB.SampleImport.OpenSceneAfterReload.SampleRootPrefix";

        /// <summary>
        /// Checks the presence of a sample imported flag file in the sample root directory.
        /// </summary>
        /// <param name="sampleRoot">The full path to the root directory of the sample.</param>
        /// <returns>
        /// <c>true</c> if there is a file present (indicating the import not should occur); otherwise, <c>false</c>.
        /// </returns>
        public static bool IsSampleImportedFlagSet(string sampleRoot)
        {
            string markerPath = Path.Combine(sampleRoot, sampleImportedFlagFileName);
            if (File.Exists(markerPath))
            {
                return true;
            }
            return false;
        }


        /// <summary>
        /// Creates or overwrites a process copied flag file that indicates the copy step was completed.
        /// </summary>
        /// <param name="sampleName">The name of the sample being imported.</param>
        /// <param name="sampleRoot">The root directory where the sample resides and where the flag file will be created.</param>
        /// <returns>
        /// Returns <c>true</c> if the flag file was successfully created and imported into the AssetDatabase; otherwise, <c>false</c> if an exception occurred during the process.
        /// </returns>
        public static bool TryCreateSampleImportedFlag(string sampleName, string sampleRoot)
        {
            string markerPath = Path.Combine(sampleRoot, sampleImportedFlagFileName);
            try
            {
                string content = $"This file indicates that the sample '{sampleName}' was setup on {DateTime.Now:yyyy-MM-dd HH:mm:ss}.";
                File.WriteAllText(markerPath, content);
                AssetDatabase.ImportAsset(markerPath);
                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[VR Builder Sample Import] Failed to write sample imported flag file at '{markerPath}': {ex}");
                return false;
            }
        }

        public static void InitiateImportPostprocessing(string sampleRootPath, string sampleName, string processFileName, string demoSceneName, string packageProcessRoot, string packageProcessDestination, Action fixValidationIssues)
        {
            if (!TryCopyMissingProcessFiles(processFileName, packageProcessRoot, packageProcessDestination, out int copiedFileCount))
            {
                return;
            }

            if (copiedFileCount == 0 && IsSampleImportedFlagSet(sampleRootPath))
            {
                return;
            }

            TryCreateSampleImportedFlag(sampleName, sampleRootPath);

            SessionState.SetBool(openSceneAfterReloadFlagKey, true);
            SessionState.SetString(openSceneAfterReloadNameKey, demoSceneName);
            SessionState.SetString(openSceneAfterReloadsSampleRootPathKey, sampleRootPath);

            FixAllIssuesSafely(fixValidationIssues, () => OpenSampleSceneSafely(demoSceneName, sampleRootPath));
        }

        private static bool TryCopyMissingProcessFiles(string processFileName, string packageProcessRoot, string packageProcessDestination, out int copiedFileCount)
        {
            copiedFileCount = 0;
            try
            {
                string sourceDirectory = ResolvePackageDirectory(packageProcessRoot);
                string sourceRootPath = Path.Combine(sourceDirectory, processFileName);
                string destinationFolder = NormalizeAssetPath(packageProcessDestination);

                if (!File.Exists(sourceRootPath))
                {
                    UnityEngine.Debug.LogError($"[VR Builder - Sample Import] '{processFileName}' not found at '{sourceRootPath}'.");
                    return false;
                }

                List<string> fileNames = GetProcessFileNamesToCopy(processFileName, sourceRootPath, sourceDirectory, out string copyError);
                if (fileNames == null)
                {
                    UnityEngine.Debug.LogError($"[VR Builder - Sample Import] Cannot copy process '{processFileName}': {copyError}");
                    return false;
                }

                foreach (string fileName in fileNames)
                {
                    string destinationPath = NormalizeAssetPath(Path.Combine(destinationFolder, fileName));
                    if (File.Exists(destinationPath))
                    {
                        continue;
                    }

                    Directory.CreateDirectory(destinationFolder);
                    File.Copy(Path.Combine(sourceDirectory, fileName), destinationPath);
                    AssetDatabase.ImportAsset(destinationPath, ImportAssetOptions.ForceUpdate);
                    copiedFileCount++;
                }

                if (copiedFileCount > 0)
                {
                    AssetDatabase.SaveAssets();
                    UnityEngine.Debug.Log($"[VR Builder - Sample Import] Copied {copiedFileCount} process file(s) to '{destinationFolder}'.");
                }

                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[VR Builder - Sample Import] Failed to copy '{processFileName}' to '{packageProcessDestination}': {ex}");
                return false;
            }
        }

        private static string ResolvePackageDirectory(string directory)
        {
            const string packagePrefix = "Packages/";
            string assetPath = NormalizeAssetPath(directory);
            if (!assetPath.StartsWith(packagePrefix, StringComparison.Ordinal))
            {
                return assetPath;
            }

            int directoryStart = assetPath.IndexOf('/', packagePrefix.Length);
            string packagePath = directoryStart < 0 ? assetPath : assetPath.Substring(0, directoryStart);
            PackageInfo package = PackageInfo.FindForAssetPath($"{packagePath}/package.json");
            if (string.IsNullOrEmpty(package?.resolvedPath))
            {
                return assetPath;
            }

            return directoryStart < 0 ? package.resolvedPath : Path.Combine(package.resolvedPath, assetPath.Substring(directoryStart + 1));
        }


        /// <summary>
        /// Returns the process files to copy. V4 JSON processes stay a single file; a V5 YAML root brings its layout
        /// and the parts listed by the root. User files, backups and non-text files are never copied.
        /// </summary>
        private static List<string> GetProcessFileNamesToCopy(string rootFileName, string sourceRootPath, string packageProcessRoot, out string error)
        {
            error = null;

            if (rootFileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                return new List<string> { rootFileName };
            }

            byte[] rootBytes = File.ReadAllBytes(sourceRootPath);
            List<string> fileNames = PefProcessFileNames.SampleCopyFileNames(
                rootFileName,
                rootBytes,
                name => File.Exists(Path.Combine(packageProcessRoot, name)),
                out error);

            if (fileNames == null)
            {
                return null;
            }

            return fileNames;
        }

        /// <summary>
        /// Copies a file into the destination, it deletes the existing destination (including its .meta) 
        /// and then copies the source (GUID will change).
        /// </summary>
        /// <param name="sourcePath">Project-relative source file path.</param>
        /// <param name="destinationPath">Project-relative destination file path.</param>
        /// <param name="error">Populated on failure with details.</param>
        /// <returns> True on success; otherwise false and <paramref name="error"/> contains details.</returns>
        /// <remarks> Paths must be paths normalized and project-relative (start with "Assets/" or Packages/).</remarks>
        public static bool TryCopyOverrideFile(string sourcePath, string destinationPath, out string error)
        {
            error = string.Empty;

            try
            {
                if (string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(destinationPath))
                {
                    error = "Source or destination path is null or empty.";
                    return false;
                }

                if (!File.Exists(sourcePath))
                {
                    error = $"Source does not exist: {sourcePath}";
                    return false;
                }

                string destDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                if (File.Exists(destinationPath))
                {
                    FileUtil.DeleteFileOrDirectory(destinationPath);

                }

                FileUtil.CopyFileOrDirectory(sourcePath, destinationPath);
                AssetDatabase.ImportAsset(destinationPath);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.ToString();
                return false;
            }
        }

        public static void FixAllIssuesSafely(Action fixValidationIssues, Action openOpenSampleSceneSafely)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess() ||
                EditorApplication.isCompiling ||
                EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += () => FixAllIssuesSafely(fixValidationIssues, openOpenSampleSceneSafely);
                //UnityEngine.Debug.Log("[VR Builder - Sample Import] Delaying project validation until the editor is in a stable state.");
                return;
            }

            UnityEngine.Debug.Log($"[VR Builder - Sample Import] Running validation tasks and adding missing dependencies.");
            fixValidationIssues();

            // Best-effort immediate open; the after-reload hook will cover the reload case.
            EditorApplication.delayCall += () => openOpenSampleSceneSafely();
        }

        public static void OpenSampleSceneSafely(string demoSceneName, string sampleRootPath)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess() ||
                EditorApplication.isCompiling ||
                EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
            {
                // UnityEngine.Debug.Log($"[VR Builder - Sample Import] Delaying opening '{demoSceneName}' until the editor is in a stable state.");
                EditorApplication.delayCall += () => OpenSampleSceneSafely(demoSceneName, sampleRootPath);
                return;
            }

            UnityEngine.Debug.Log($"[VR Builder - Sample Import] Opening the demo scene '{demoSceneName}'.");
            OpenSampleScene(demoSceneName, sampleRootPath);

            SessionState.SetBool(openSceneAfterReloadFlagKey, false);
            SessionState.SetString(openSceneAfterReloadNameKey, string.Empty);
            SessionState.SetString(openSceneAfterReloadsSampleRootPathKey, string.Empty);
        }

        [InitializeOnLoadMethod]
        private static void AfterDomainReload()
        {
            bool shouldOpen = SessionState.GetBool(openSceneAfterReloadFlagKey, false);
            if (!shouldOpen)
            {
                return;
            }

            string sceneName = SessionState.GetString(openSceneAfterReloadNameKey, string.Empty);
            string samplesRootPrefix = SessionState.GetString(openSceneAfterReloadsSampleRootPathKey, string.Empty);
            if (string.IsNullOrEmpty(sceneName))
            {
                // Nothing to do; clear the flag defensively.
                SessionState.SetBool(openSceneAfterReloadFlagKey, false);
                return;
            }

            // Clear first to avoid loops, then schedule the safe open.
            SessionState.SetBool(openSceneAfterReloadFlagKey, false);
            SessionState.SetString(openSceneAfterReloadsSampleRootPathKey, string.Empty);

            EditorApplication.delayCall += () => OpenSampleSceneSafely(sceneName, samplesRootPrefix);
        }

        /// <summary>
        /// From a list of changed asset paths, collects unique sample roots that match:
        /// Assets/Samples/VR Builder/<version>/<sampleDisplayName>/...
        /// </summary>
        /// <param name="changedPaths">Changed asset paths (imported or moved).</param>
        /// <param name="sampleName">Sample folder name, e.g., 'Hands Interaction Demo'.</param>
        /// <param name="output">Destination list to which unique roots will be added.</param>
        /// <param name="samplesRootPrefix">The fixed first part of the path to the sample folder e.g. 'Assets/Samples/VR Builder'.</param>
        public static void CollectSampleRootsFromChanges(string[] changedPaths, string sampleName, List<string> output, string samplesRootPrefix)
        {
            if (changedPaths == null || changedPaths.Length == 0)
            {
                return;
            }

            for (int i = 0; i < changedPaths.Length; i++)
            {
                string p = changedPaths[i];
                if (string.IsNullOrEmpty(p))
                {
                    continue;
                }

                string normalized = p.Replace('\\', '/');
                if (!normalized.StartsWith(samplesRootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string root = TryResolveSampleRootFromPath(normalized, samplesRootPrefix, sampleName);
                if (!string.IsNullOrEmpty(root) && !output.Contains(root, StringComparer.OrdinalIgnoreCase))
                {
                    output.Add(root);
                }
            }
        }

        /// <summary>
        /// Given a path under Assets/Samples/VR Builder/<version>/<sampleDisplayName>/...,
        /// returns the root path 'Assets/Samples/VR Builder/<version>/<sampleDisplayName>'.
        /// </summary>
        /// <param name="anyPathUnderSample">Any child path within the sample.</param>
        /// <param name="samplesRootPrefix">Prefix like 'Assets/Samples/VR Builder'.</param>
        /// <param name="sampleName">Sample folder name to anchor.</param>
        /// <returns>The resolved sample root path or empty string if not matched.</returns>
        public static string TryResolveSampleRootFromPath(string anyPathUnderSample, string samplesRootPrefix, string sampleName)
        {
            // Split into segments and locate the index of the sampleDisplayName.
            string[] parts = anyPathUnderSample.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            int idx = Array.FindIndex(parts, s => string.Equals(s, sampleName, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return string.Empty;
            }

            // We expect parts like: Assets, Samples, VR Builder, <version>, <sampleDisplayName>, ...
            // So the root ends at <sampleDisplayName>.
            string root = string.Join("/", parts.Take(idx + 1));
            if (!root.StartsWith(samplesRootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            return root;
        }

        private static string NormalizeAssetPath(string assetPath)
        {
            return string.IsNullOrEmpty(assetPath) ? string.Empty : assetPath.Replace('\\', '/');
        }

        public static void OpenSampleScene(string demoSceneName, string samplesRootPrefix)
        {
            string scenePath = ResolveScenePathByName(demoSceneName, samplesRootPrefix);

            if (string.IsNullOrEmpty(scenePath))
            {
                UnityEngine.Debug.LogError($"[VR Builder - Sample Import] Could not find scene '{demoSceneName}' at '{samplesRootPrefix}'.");
                return;
            }

            EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            FixTeleportLayersForCurrentScene();
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();

            CheckBuiltInXRInteractionComponent();
        }

        /// <summary>
        /// Resolves the full asset path of a scene by its file name (without extension).
        /// </summary>
        /// <param name="sceneName"> The name of the scene to look for (e.g. "DemoScene" or "DemoScene.unity"). </param>
        /// <param name="pathRestriction"> Optional folder path to restrict the search (e.g. "Assets/Samples/VR Builder"). </param>
        /// <returns>
        /// The resolved Unity asset path of the scene (e.g. "Assets/Samples/VR Builder/0.0.0/Demo/DemoScene.unity"), or <see cref="string.Empty"/> if no matching scene was found.
        /// </returns>
        private static string ResolveScenePathByName(string sceneName, string pathRestriction = null)
        {
            if (string.IsNullOrEmpty(sceneName))
            {
                UnityEngine.Debug.LogError("[VR Builder - Sample Import] Scene name is null or empty.");
                return string.Empty;
            }

            string[] searchInFolders = string.IsNullOrEmpty(pathRestriction) ? null : new[] { pathRestriction };
            string[] guids = AssetDatabase.FindAssets($"{sceneName} t:Scene", searchInFolders);
            if (guids.Length == 0)
            {
                return string.Empty;
            }

            if (guids.Length > 1)
            {
                UnityEngine.Debug.LogWarning($"[VR Builder - Sample Import] Multiple scenes named '{sceneName}' found under '{pathRestriction ?? "Project"}'. Using the first result.");
            }

            return AssetDatabase.GUIDToAssetPath(guids[0]);
        }


        public static void FixTeleportLayersForCurrentScene()
        {
#if VR_BUILDER && VR_BUILDER_XR_INTERACTION
            foreach (GameObject configuratorGameObject in GameObject.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).
                Where(go => go.GetComponent<VRBuilder.Core.Setup.ILayerConfigurator>() != null))
            {
                VRBuilder.Core.Setup.ILayerConfigurator configurator = configuratorGameObject.GetComponent<VRBuilder.Core.Setup.ILayerConfigurator>();
                if (configurator.LayerSet == VRBuilder.Core.Setup.LayerSet.Teleportation)
                {
                    configurator.ConfigureLayers("Teleport", "Teleport");
                    EditorUtility.SetDirty(configuratorGameObject);
                }
            }

            EditorSceneManager.SaveOpenScenes();
#endif
        }

        public static bool CheckBuiltInXRInteractionComponent()
        {
#if !VR_BUILDER_XR_INTERACTION
            if (EditorUtility.DisplayDialog("XR Interaction Component Required", "This demo scene requires VR Builder's built-in XR Interaction Component to be enabled. It looks like it is currently disabled. You can enable it in Project Settings > VR Builder > Settings.", "Ok"))
            {
                return false;
            }
#endif
            return true;
        }
    }
}
