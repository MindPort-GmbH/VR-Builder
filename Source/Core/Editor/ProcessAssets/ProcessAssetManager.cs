// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using VRBuilder.Core.Configuration;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.IO;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;
using VRBuilder.Core.Utils;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// A static class that handles the process assets. It lets you to save, load, delete, and import processes and provides multiple related utility methods.
    /// </summary>
    public static class ProcessAssetManager
    {
        private static FileSystemWatcher watcher;
        private static Dictionary<string, byte[]> savedFileHashes = new Dictionary<string, byte[]>();
        private static PefProcessStore pefStore;
        private static IProcessSerializer pefStoreSerializer;

        /// <summary>
        /// Called when an external change to the process file is detected.
        /// </summary>
        public static event EventHandler ExternalFileChange;

        /// <summary>
        /// True when the configured editor serializer is the V5 pef YAML serializer.
        /// </summary>
        private static bool UsesPef
        {
            get
            {
                IProcessSerializer serializer = EditorConfigurator.Instance.Serializer;
                return serializer is ProcessSerializerV5 || (serializer != null && serializer.FileFormat == "yaml");
            }
        }

        /// <summary>
        /// Returns the editor's store of V5 processes, bound to the configured serializer. It is kept between loads and saves so a
        /// backup failure found during a load still blocks the next save.
        /// </summary>
        private static PefProcessStore GetPefStore()
        {
            IProcessSerializer serializer = EditorConfigurator.Instance.Serializer;
            if (pefStore == null || pefStoreSerializer != serializer)
            {
                pefStore = new PefProcessStore(
                    serializer,
                    new PefFileSystem(),
                    (title, message) => EditorUtility.DisplayDialog(title, message, "Yes", "No"),
                    message => UnityEngine.Debug.LogWarning(message),
                    message => UnityEngine.Debug.LogError(message));
                pefStoreSerializer = serializer;
            }

            return pefStore;
        }

        /// <summary>
        /// Deletes the process with <paramref name="processName"/>.
        /// </summary>
        public static void Delete(string processName)
        {
            if (ProcessAssetUtils.DoesProcessAssetExist(processName))
            {
                Directory.Delete(ProcessAssetUtils.GetProcessAssetDirectory(processName), true);
                if (UsesPef)
                {
                    GetPefStore().Forget(ProcessAssetUtils.GetProcessAssetDirectory(processName));
                }
                AssetDatabase.Refresh();
            }
        }

        /// <summary>
        /// Imports the given <paramref name="process"/> by saving it to the proper directory. If there is a name collision, this process will be renamed.
        /// </summary>
        public static void Import(IProcess process)
        {
            int counter = 0;
            string oldName = process.Data.Name;
            while (ProcessAssetUtils.DoesProcessAssetExist(process.Data.Name))
            {
                if (counter > 0)
                {
                    process.Data.SetName(process.Data.Name.Substring(0, process.Data.Name.Length - 2));
                }

                counter++;
                process.Data.SetName(process.Data.Name + " " + counter);
            }

            if (oldName != process.Data.Name)
            {
                UnityEngine.Debug.LogWarning($"We detected a name collision while importing process \"{oldName}\". We have renamed it to \"{process.Data.Name}\" before importing.");
            }

            Save(process);
        }

        /// <summary>
        /// Imports the process from file at given file <paramref name="path"/> if the file extensions matches the <paramref name="serializer"/>.
        /// </summary>
        public static void Import(string path, IProcessSerializer serializer)
        {
            IProcess process;

            if (Path.GetExtension(path) != $".{serializer.FileFormat}")
            {
                UnityEngine.Debug.LogError($"The file extension of {path} does not match the expected file extension of {serializer.FileFormat} of the current serializer.");
            }

            try
            {
                byte[] file = File.ReadAllBytes(path);
                process = serializer.ProcessFromByteArray(file);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"{e.GetType().Name} occured while trying to import file '{path}' with serializer '{serializer.GetType().Name}'\n\n{e.StackTrace}");
                return;
            }

            Import(process);
        }

        /// <summary>
        /// Save the <paramref name="process"/> to the file system.
        /// </summary>
        public static void Save(IProcess process)
        {
            if (watcher != null)
            {
                watcher.EnableRaisingEvents = false;
            }

            try
            {
                if (UsesPef)
                {
                    GetPefStore().Save(ProcessAssetUtils.GetProcessAssetDirectory(process.Data.Name), process);
                    return;
                }

                IDictionary<string, byte[]> assetData = EditorConfigurator.Instance.ProcessAssetStrategy.CreateSerializedProcessAssets(process, EditorConfigurator.Instance.Serializer);
                List<string> filesToDelete = new List<string>();
                string processDirectory = ProcessAssetUtils.GetProcessAssetDirectory(process.Data.Name);

                if (Directory.Exists(processDirectory))
                {
                    filesToDelete.AddRange(Directory.GetFiles(processDirectory, $"*.{EditorConfigurator.Instance.Serializer.FileFormat}"));
                }

                foreach (string fileName in assetData.Keys)
                {
                    string fullFileName = $"{fileName}.{EditorConfigurator.Instance.Serializer.FileFormat}";
                    filesToDelete.Remove(filesToDelete.FirstOrDefault(file => file.EndsWith(fullFileName)));
                    string path = $"{processDirectory}/{fullFileName}";

                    WriteFileIfChanged(assetData[fileName], path);
                }

                if (EditorConfigurator.Instance.ProcessAssetStrategy.CreateManifest)
                {
                    byte[] manifestData = CreateSerializedManifest(assetData);
                    string fullManifestName = $"{BaseRuntimeConfiguration.ManifestFileName}.{EditorConfigurator.Instance.Serializer.FileFormat}";
                    string manifestPath = $"{processDirectory}/{fullManifestName}";

                    WriteFileIfChanged(manifestData, manifestPath);

                    filesToDelete.Remove(filesToDelete.FirstOrDefault(file => file.EndsWith($"{fullManifestName}")));
                }

                DeleteFiles(filesToDelete);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError(ex);
            }
            finally
            {
                if (watcher != null)
                {
                    savedFileHashes = GetFileHashes(watcher.Path);
                    watcher.EnableRaisingEvents = true;
                }
            }
        }

        private static void DeleteFiles(IEnumerable<string> filesToDelete)
        {
            foreach (string file in filesToDelete)
            {
                UnityEngine.Debug.Log($"File deleted: {file}");
                File.Delete(file);
            }
        }

        private static byte[] CreateSerializedManifest(IDictionary<string, byte[]> assetData)
        {
            IProcessAssetManifest manifest = new ProcessAssetManifest()
            {
                AssetStrategyTypeName = EditorConfigurator.Instance.ProcessAssetStrategy.GetType().FullName,
                AdditionalFileNames = assetData.Keys.Where(name => name != assetData.Keys.First()).ToList(),
                ProcessFileName = assetData.Keys.First(),
            };

            byte[] manifestData = EditorConfigurator.Instance.Serializer.ManifestToByteArray(manifest);
            return manifestData;
        }

        private static void WriteFileIfChanged(byte[] data, string path)
        {
            byte[] storedData = Array.Empty<byte>();

            if (File.Exists(path))
            {
                storedData = File.ReadAllBytes(path);
            }

            if (Enumerable.SequenceEqual(storedData, data) == false)
            {
                if (AssetDatabase.MakeEditable(path))
                {
                    WriteProcessFile(path, data);
                    UnityEngine.Debug.Log($"File saved: \"{path}\"");
                }
                else
                {
                    UnityEngine.Debug.LogError($"Saving of \"{path}\" failed! Could not make it editable.");
                }
            }
        }

        private static void WriteProcessFile(string path, byte[] processData)
        {
            FileStream stream = null;
            try
            {
                if (File.Exists(path))
                    File.SetAttributes(path, FileAttributes.Normal);

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                stream = File.Create(path);
                stream.Write(processData, 0, processData.Length);
                stream.Close();
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError(ex);
            }
            finally
            {
                if (stream != null)
                {
                    stream.Close();
                    stream.Dispose();
                }
            }
        }

        /// <summary>
        /// Loads the process with the given <paramref name="processName"/> from the file system and converts it into the <seealso cref="IProcess"/> instance.
        /// Sets up a file system watcher to monitor changes in the directory of the process.
        /// </summary>
        /// <param name="processName">The name of the process to load or <seealso cref="string.Empty"/> if the scene dos not contain a process.</param>
        public static IProcess Load(string processName)
        {
            if (UsesPef)
            {
                return LoadPefProcess(processName);
            }

            if (ProcessAssetUtils.DoesProcessAssetExist(processName))
            {
                string manifestPath = $"{ProcessAssetUtils.GetProcessAssetDirectory(processName)}/{BaseRuntimeConfiguration.ManifestFileName}.{EditorConfigurator.Instance.Serializer.FileFormat}";

                IProcessAssetManifest manifest = CreateProcessManifest(processName, manifestPath);
                IProcessAssetStrategy assetStrategy = ReflectionUtils.CreateInstanceOfType(ReflectionUtils.GetConcreteImplementationsOf<IProcessAssetStrategy>().FirstOrDefault(type => type.FullName == manifest.AssetStrategyTypeName)) as IProcessAssetStrategy;
                List<byte[]> additionalData = LoadAdditionalDataFromManifest(processName, manifest);

                string processAssetPath = ProcessAssetUtils.GetProcessAssetPath(processName);
                byte[] processData = File.ReadAllBytes(processAssetPath);

                savedFileHashes = GetFileHashes(ProcessAssetUtils.GetProcessAssetDirectory(processName));
                SetupWatcher(processName);

                try
                {
                    return assetStrategy.GetProcessFromSerializedData(processData, additionalData, EditorConfigurator.Instance.Serializer);
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"Failed to load the process '{processName}' from '{processAssetPath}' because of: \n{ex.Message}");
                    UnityEngine.Debug.LogError(ex);
                }
            }
            else
            {
                DisposeWatcher();
                savedFileHashes.Clear();
            }
            return null;
        }

        /// <summary>
        /// Loads a process through the V5 store. When the YAML root is missing or unusable, the JSON file is loaded through the V4
        /// serializer as before; the JSON hint is logged here, the store never mentions JSON in its own diagnostics.
        /// </summary>
        private static IProcess LoadPefProcess(string processName)
        {
            string processDirectory = ProcessAssetUtils.GetProcessAssetDirectory(processName);
            PefLoadOutcome outcome;

            try
            {
                outcome = GetPefStore().TryLoad(processDirectory, processName, writeBackups: true);
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogError(exception);
                DisposeWatcher();
                savedFileHashes.Clear();
                return null;
            }

            if (outcome.Process != null)
            {
                savedFileHashes = GetFileHashes(processDirectory);
                SetupWatcher(processName);
                return outcome.Process;
            }

            string jsonPath = $"{processDirectory}/{processName}.json";
            if (File.Exists(jsonPath) == false)
            {
                DisposeWatcher();
                savedFileHashes.Clear();
                return null;
            }

            UnityEngine.Debug.LogWarning($"The process '{processName}' has no usable YAML root. Loading its JSON file '{jsonPath}' as a fallback; a later save writes the YAML format.");

            IProcess fallback;
            try
            {
                fallback = LoadJsonProcess(processName, processDirectory, new NewtonsoftJsonProcessSerializerV4());
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogError($"Failed to load the process '{processName}' from '{jsonPath}' because of: \n{exception.Message}");
                UnityEngine.Debug.LogError(exception);
                DisposeWatcher();
                savedFileHashes.Clear();
                return null;
            }

            if (fallback == null)
            {
                DisposeWatcher();
                savedFileHashes.Clear();
                return null;
            }

            GetPefStore().AdoptFallback(processDirectory, fallback, outcome.BackupFailed);
            savedFileHashes = GetFileHashes(processDirectory);
            SetupWatcher(processName);
            return fallback;
        }

        /// <summary>
        /// Loads the JSON process of a stored path through its manifest and asset strategy, as before the YAML format.
        /// </summary>
        private static IProcess LoadJsonProcess(string processName, string processDirectory, IProcessSerializer serializer)
        {
            string manifestPath = $"{processDirectory}/{BaseRuntimeConfiguration.ManifestFileName}.json";
            IProcessAssetManifest manifest = CreateProcessManifest(processName, manifestPath, serializer);
            IProcessAssetStrategy assetStrategy = ReflectionUtils.CreateInstanceOfType(ReflectionUtils.GetConcreteImplementationsOf<IProcessAssetStrategy>().FirstOrDefault(type => type.FullName == manifest.AssetStrategyTypeName)) as IProcessAssetStrategy;
            List<byte[]> additionalData = LoadAdditionalDataFromManifest(processName, manifest, serializer);

            string processAssetPath = $"{processDirectory}/{processName}.json";
            byte[] processData = File.ReadAllBytes(processAssetPath);

            return assetStrategy.GetProcessFromSerializedData(processData, additionalData, serializer);
        }

        /// <summary>
        /// Renames the <paramref name="process"/> to the <paramref name="newName"/> and moves it to the appropriate directory. Check if you can rename before with the <seealso cref="CanRename"/> method.
        /// </summary>
        public static void RenameProcess(IProcess process, string newName)
        {
            if (ProcessAssetUtils.CanRename(process, newName, out string errorMessage) == false)
            {
                UnityEngine.Debug.LogError($"Process {process.Data.Name} was not renamed because:\n\n{errorMessage}");
                return;
            }

            string oldName = process.Data.Name;
            string oldDirectory = ProcessAssetUtils.GetProcessAssetDirectory(oldName);
            string newDirectory = ProcessAssetUtils.GetProcessAssetDirectory(newName);

            if (UsesPef)
            {
                RenamePefProcess(process, oldName, newName, oldDirectory, newDirectory);
                return;
            }

            Directory.Move(oldDirectory, newDirectory);
            File.Move($"{oldDirectory}.meta", $"{newDirectory}.meta");

            string newAsset = ProcessAssetUtils.GetProcessAssetPath(newName);
            string oldAsset = $"{ProcessAssetUtils.GetProcessAssetDirectory(newName)}/{process.Data.Name}.{EditorConfigurator.Instance.Serializer.FileFormat}";
            File.Move(oldAsset, newAsset);
            File.Move($"{oldAsset}.meta", $"{newAsset}.meta");
            process.Data.SetName(newName);

            Save(process);

            string streamingAssetPath = ProcessAssetUtils.GetProcessStreamingAssetPath(process.Data.Name);

            if (newAsset.EndsWith(streamingAssetPath) == false)
            {
                UnityEngine.Debug.LogError($"Process {process.Data.Name} is stored in an invalid path.");
            }

            RuntimeConfigurator.Instance.SetSelectedProcess(streamingAssetPath);
        }

        /// <summary>
        /// V5 rename: the process folder moves to the new name, but inside it only the V5-owned files change name. JSON, the
        /// manifest and part files keep theirs. A refused save restores the old name and path so the process stays resolvable.
        /// </summary>
        private static void RenamePefProcess(IProcess process, string oldName, string newName, string oldDirectory, string newDirectory)
        {
            bool watcherWasEnabled = watcher != null && watcher.EnableRaisingEvents;
            if (watcher != null)
            {
                watcher.EnableRaisingEvents = false;
            }

            PefFileSystem files = new PefFileSystem();
            IReadOnlyList<PefFileMove> moves = null;
            bool directoryMoved = false;
            bool directoryMetaMoved = false;
            bool filesMoved = false;
            bool succeeded = false;

            try
            {
                try
                {
                    Directory.Move(oldDirectory, newDirectory);
                    directoryMoved = true;

                    string oldMeta = $"{oldDirectory}.meta";
                    string newMeta = $"{newDirectory}.meta";
                    if (File.Exists(oldMeta) && File.Exists(newMeta) == false)
                    {
                        File.Move(oldMeta, newMeta);
                        directoryMetaMoved = true;
                    }

                    moves = PefProcessRename.PlanOwnFiles(files.ListFileNames(newDirectory), oldName, newName);
                    PefRenameResult renameResult = PefProcessRename.ApplyInDirectory(files, newDirectory, moves);
                    if (renameResult.Succeeded == false)
                    {
                        UnityEngine.Debug.LogError($"Process {oldName} was not renamed because:\n\n{renameResult.Message}");
                        UndoPefRename(files, process, oldName, newDirectory, moves, filesMoved, directoryMoved, directoryMetaMoved);
                        return;
                    }

                    filesMoved = true;
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogError($"Process {oldName} was not renamed because:\n\n{exception.Message}");
                    UndoPefRename(files, process, oldName, newDirectory, moves, filesMoved, directoryMoved, directoryMetaMoved);
                    return;
                }

                process.Data.SetName(newName);
                if (GetPefStore().Save(newDirectory, process) == false)
                {
                    UnityEngine.Debug.LogError($"Process {oldName} was not renamed: saving it as \"{newName}\" was refused. The original name and files were restored.");
                    UndoPefRename(files, process, oldName, newDirectory, moves, filesMoved, directoryMoved, directoryMetaMoved);
                    return;
                }

                succeeded = true;
                SetupWatcher(newName);

                string storedFileName = PefProcessFileNames.StoredFileNameIn(newDirectory, newName, File.Exists);
                string streamingAssetPath = $"{ProcessAssetUtils.GetProcessStreamingAssetsSubdirectory(newName)}/{storedFileName}";
                if ($"{newDirectory}/{storedFileName}".EndsWith(streamingAssetPath) == false)
                {
                    UnityEngine.Debug.LogError($"Process {newName} is stored in an invalid path.");
                }

                RuntimeConfigurator.Instance.SetSelectedProcess(streamingAssetPath);
            }
            finally
            {
                if (watcher != null)
                {
                    savedFileHashes = GetFileHashes(watcher.Path);
                    if (succeeded == false)
                    {
                        watcher.EnableRaisingEvents = watcherWasEnabled;
                    }
                }
                else
                {
                    savedFileHashes = GetFileHashes(succeeded ? newDirectory : oldDirectory);
                }
            }
        }

        /// <summary>
        /// Reverses the file and folder moves of a V5 rename that could not be completed, and restores the process name.
        /// </summary>
        private static void UndoPefRename(PefFileSystem files, IProcess process, string oldName, string movedDirectory,
            IReadOnlyList<PefFileMove> moves, bool filesMoved, bool directoryMoved, bool directoryMetaMoved)
        {
            if (filesMoved && moves != null)
            {
                var undo = new List<PefFileMove>();
                for (int index = moves.Count - 1; index >= 0; index--)
                {
                    undo.Add(new PefFileMove(moves[index].To, moves[index].From));
                }

                string undoDirectory = directoryMoved ? movedDirectory : ProcessAssetUtils.GetProcessAssetDirectory(oldName);
                PefRenameResult undoResult = PefProcessRename.ApplyInDirectory(files, undoDirectory, undo);
                if (undoResult.Succeeded == false)
                {
                    UnityEngine.Debug.LogError($"Process {oldName} could not be fully restored: {undoResult.Message}");
                }
            }

            if (process.Data.Name != oldName)
            {
                process.Data.SetName(oldName);
            }

            string oldDirectory = ProcessAssetUtils.GetProcessAssetDirectory(oldName);
            if (directoryMoved)
            {
                try
                {
                    Directory.Move(movedDirectory, oldDirectory);
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogError($"Process {oldName} could not be moved back from \"{movedDirectory}\": {exception.Message}");
                    return;
                }
            }

            if (directoryMetaMoved)
            {
                try
                {
                    File.Move($"{movedDirectory}.meta", $"{oldDirectory}.meta");
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogError($"The meta file of process {oldName} could not be moved back: {exception.Message}");
                }
            }
        }

        /// <summary>
        /// Creates a new <seealso cref="IProcessAssetManifest"/> for the given <paramref name="processName"/> and <paramref name="manifestPath"/>.
        /// If a <paramref name="manifestPath"/> file does not exist the process was saved with the <seealso cref="SingleFileProcessAssetStrategy"/>.
        /// This strategy does not include a manifest file.
        /// </summary>
        /// <param name="processName">The process name.</param>
        /// <param name="manifestPath">The path including filename to a manifest file.</param>
        /// <returns></returns>
        private static IProcessAssetManifest CreateProcessManifest(string processName, string manifestPath)
        {
            return CreateProcessManifest(processName, manifestPath, EditorConfigurator.Instance.Serializer);
        }

        private static IProcessAssetManifest CreateProcessManifest(string processName, string manifestPath, IProcessSerializer serializer)
        {
            IProcessAssetManifest manifest;
            if (File.Exists(manifestPath))
            {
                byte[] manifestData = File.ReadAllBytes(manifestPath);
                manifest = serializer.ManifestFromByteArray(manifestData);
            }
            else
            {
                manifest = new ProcessAssetManifest()
                {
                    AssetStrategyTypeName = typeof(SingleFileProcessAssetStrategy).FullName,
                    AdditionalFileNames = new List<string>(),
                    ProcessFileName = processName,
                };
            }

            return manifest;
        }

        /// <summary>
        /// Loads all data from the files inside <see cref="IProcessAssetManifest.AdditionalFileNames"/> and returns it.
        /// </summary>
        /// <param name="processName">The process name.</param>
        /// <param name="manifest">The manifest object.</param>
        /// <returns>A list of byte arrays representing additional data.</returns>
        private static List<byte[]> LoadAdditionalDataFromManifest(string processName, IProcessAssetManifest manifest)
        {
            return LoadAdditionalDataFromManifest(processName, manifest, EditorConfigurator.Instance.Serializer);
        }

        private static List<byte[]> LoadAdditionalDataFromManifest(string processName, IProcessAssetManifest manifest, IProcessSerializer serializer)
        {
            List<byte[]> additionalData = new List<byte[]>();
            foreach (string fileName in manifest.AdditionalFileNames)
            {
                string path = $"{ProcessAssetUtils.GetProcessAssetDirectory(processName)}/{fileName}.{serializer.FileFormat}";

                if (File.Exists(path))
                {
                    additionalData.Add(File.ReadAllBytes(path));
                }
                else
                {
                    UnityEngine.Debug.Log($"Error loading process. File not found: {path}");
                }
            }

            return additionalData;
        }


        /// <summary>
        /// Sets up a file system watcher to monitor changes to all files of type <see cref="EditorConfigurator.Instance.Serializer.FileFormat"/>
        /// in the specified process asset directory. If the path changes, we dispose the existing watcher and create a new one.
        /// </summary>
        /// <param name="processName">The name of the new process to be watched.</param>
        /// <remarks>
        /// We need to dispose the watcher and create a new one if the path changes. If we don't do this, the watcher will listen to the old path.
        /// This seems to be a bug in the Unity implementation of FileSystemWatcher (Tested with Unity 2022.3.25).
        /// </remarks>
        private static void SetupWatcher(string processName)
        {
            if (watcher != null)
            {
                if (watcher.Path == ProcessAssetUtils.GetProcessAssetDirectory(processName))
                {
                    return;
                }
                DisposeWatcher();
            }

            watcher = new FileSystemWatcher();
            watcher.Changed += OnFileChanged;
            if (UsesPef)
            {
                watcher.Deleted += OnFileChanged;
            }
            watcher.Path = ProcessAssetUtils.GetProcessAssetDirectory(processName);
            watcher.Filter = UsesPef ? "*.yaml" : $"*.{EditorConfigurator.Instance.Serializer.FileFormat}";
            watcher.EnableRaisingEvents = true;
        }

        private static void DisposeWatcher()
        {
            if (watcher != null)
            {
                watcher.Dispose();
                watcher = null;
            }
        }

        private static void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            if (UsesPef && PefExternalChange.IsExternal(e.Name, e.FullPath, savedFileHashes, ReadFileOrNull) == false)
            {
                return;
            }

            ExternalFileChange?.Invoke(null, EventArgs.Empty);
        }

        private static byte[] ReadFileOrNull(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Checks whether the watched process files differ from the last load or save.
        /// </summary>
        public static bool HasExternalFileChange()
        {
            if (watcher == null)
            {
                return false;
            }

            if (UsesPef)
            {
                return HasExternalPefFileChange();
            }

            Dictionary<string, byte[]> currentFileHashes = GetFileHashes(watcher.Path);
            return currentFileHashes.Count != savedFileHashes.Count ||
                currentFileHashes.Any(file => !savedFileHashes.TryGetValue(file.Key, out byte[] hash) || !hash.SequenceEqual(file.Value));
        }

        /// <summary>
        /// V5 check: a YAML file that is new, gone or different from its saved digest counts as an external change; backups
        /// and other file kinds are ignored by <see cref="PefExternalChange.IsExternal"/>.
        /// </summary>
        private static bool HasExternalPefFileChange()
        {
            foreach (string file in GetFileHashes(watcher.Path).Keys.Concat(savedFileHashes.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (PefExternalChange.IsExternal(Path.GetFileName(file), file, savedFileHashes, ReadFileOrNull))
                {
                    return true;
                }
            }

            return false;
        }

        private static Dictionary<string, byte[]> GetFileHashes(string directory)
        {
            if (UsesPef)
            {
                if (string.IsNullOrEmpty(directory))
                {
                    return new Dictionary<string, byte[]>();
                }

                directory = Path.GetFullPath(directory);
                if (!Directory.Exists(directory))
                {
                    return new Dictionary<string, byte[]>();
                }

                return Directory.GetFiles(directory, "*.yaml")
                    .Where(file => PefProcessFileNames.IsBackupFileName(Path.GetFileName(file)) == false)
                    .ToDictionary(file => file.Replace('\\', '/'), file => PefExternalChange.DigestOf(file, ReadFileOrNull));
            }

            directory = Path.GetFullPath(directory);
            if (!Directory.Exists(directory))
            {
                return new Dictionary<string, byte[]>();
            }

            using (SHA256 sha256 = SHA256.Create())
            {
                return Directory.GetFiles(directory, $"*.{EditorConfigurator.Instance.Serializer.FileFormat}")
                    .ToDictionary(path => path, path => sha256.ComputeHash(File.ReadAllBytes(path)));
            }
        }
    }
}
