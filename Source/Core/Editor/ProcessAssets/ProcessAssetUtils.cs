// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// A collection of helper functions which are related to process asset handling.
    /// </summary>
    public static class ProcessAssetUtils
    {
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
        /// Extracts the file name from the <paramref name="processPath"/>. Works with both relative and full paths.
        /// </summary>
        public static string GetProcessNameFromPath(string processPath)
        {
            if (UsesPef)
            {
                return PefProcessFileNames.ProcessNameOf(processPath);
            }

            return Path.GetFileNameWithoutExtension(processPath);
        }

        /// <summary>
        /// Returns the asset path to the process with the <paramref name="processName"/>.
        /// </summary>
        public static string GetProcessAssetPath(string processName)
        {
            string processDirectory = GetProcessAssetDirectory(processName);

            if (UsesPef)
            {
                return $"{processDirectory}/{PefProcessFileNames.StoredFileNameIn(processDirectory, processName, File.Exists)}";
            }

            return $"{processDirectory}/{processName}.{EditorConfigurator.Instance.Serializer.FileFormat}";
        }

        /// <summary>
        /// Returns the relative path from the streaming assets directory to the process with the <paramref name="processName"/>.
        /// </summary>
        public static string GetProcessStreamingAssetPath(string processName)
        {
            string subdirectory = GetProcessStreamingAssetsSubdirectory(processName);

            if (UsesPef)
            {
                Func<string, bool> exists = relativePath => File.Exists(Path.Combine(Application.streamingAssetsPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
                return $"{subdirectory}/{PefProcessFileNames.StoredFileNameIn(subdirectory, processName, exists)}";
            }

            return $"{subdirectory}/{processName}.{EditorConfigurator.Instance.Serializer.FileFormat}";
        }

        /// <summary>
        /// Returns true if the file at given <paramref name="assetPath"/> is a process. It does not check the validity of the file's contents.
        /// </summary>
        public static bool IsValidProcessAssetPath(string assetPath)
        {
            string filePath = Path.Combine(Application.dataPath.Remove(Application.dataPath.LastIndexOf('/')), assetPath).Replace('/', Path.DirectorySeparatorChar);
            string processFolderPath = Path.Combine(Application.streamingAssetsPath, EditorConfigurator.Instance.ProcessStreamingAssetsSubdirectory).Replace('/', Path.DirectorySeparatorChar);

            FileInfo file = new FileInfo(filePath);

            if (UsesPef)
            {
                return
                    file.Directory?.Parent != null
                    && new DirectoryInfo(processFolderPath).FullName == file.Directory.Parent.FullName
                    && PefProcessFileNames.NamesProcess(assetPath, file.Directory.Name);
            }

            return
                file.Directory?.Parent != null
                && new DirectoryInfo(processFolderPath).FullName == file.Directory.Parent.FullName
                && Path.GetFileNameWithoutExtension(assetPath) == file.Directory.Name;
        }

        /// <summary>
        /// Returns a list of names of all processes in the project.
        /// </summary>
        public static IEnumerable<string> GetAllProcesses()
        {
            DirectoryInfo processesDirectory = new DirectoryInfo($"{Application.streamingAssetsPath}/{EditorConfigurator.Instance.ProcessStreamingAssetsSubdirectory}");

            if (UsesPef)
            {
                return processesDirectory.GetDirectories()
                    .Where(directory => PefProcessFileNames.ProcessExists(directory.FullName, directory.Name, File.Exists))
                    .Select(directory => directory.Name)
                    .ToList();
            }

            return processesDirectory.GetDirectories()
                .Select(directory => directory.Name)
                .Where(processName => File.Exists(GetProcessAssetPath(processName)))
                .ToList();
        }

        /// <summary>
        /// Checks if any process exists.
        /// </summary>
        public static bool DoesAnyProcessExist()
        {
            DirectoryInfo processesDirectory = new DirectoryInfo($"{Application.streamingAssetsPath}/{EditorConfigurator.Instance.ProcessStreamingAssetsSubdirectory}");
            if (processesDirectory.Exists == false)
            {
                return false;
            }

            return GetAllProcesses().Any();
        }

        /// <summary>
        /// Checks if you can create a process with the given <paramref name="processName"/>.
        /// </summary>
        /// <param name="errorMessage">Empty if you can create the process or must fail silently.</param>
        public static bool CanCreate(string processName, out string errorMessage)
        {
            errorMessage = string.Empty;

            if (string.IsNullOrEmpty(processName))
            {
                errorMessage = "The process name is empty!";
                return false;
            }

            int invalidCharacterIndex;
            if ((invalidCharacterIndex = processName.IndexOfAny(Path.GetInvalidFileNameChars())) >= 0)
            {
                errorMessage = $"The process name contains invalid character `{processName[invalidCharacterIndex]}` at index {invalidCharacterIndex}";
                return false;
            }

            if (DoesProcessAssetExist(processName))
            {
                errorMessage = $"A process with the name \"{processName}\" already exists!";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Checks if you can rename the <paramref name="process"/> to the <paramref name="newName"/>.
        /// </summary>
        /// <param name="errorMessage">Empty if you can create the process or must fail silently.</param>
        public static bool CanRename(IProcess process, string newName, out string errorMessage)
        {
            errorMessage = string.Empty;

            return process.Data.Name != newName && CanCreate(newName, out errorMessage);
        }

        /// <summary>
        /// Returns true if there is a process asset for the <paramref name="processName"/>.
        /// </summary>
        public static bool DoesProcessAssetExist(string processName)
        {
            if (UsesPef)
            {
                return PefProcessFileNames.ProcessExists(GetProcessAssetDirectory(processName), processName, File.Exists);
            }

            return File.Exists(GetProcessAssetPath(processName));
        }

        /// <summary>
        /// Returns the directory of the process <paramref name="processName"/> relative to the project root folder (Assets/StreamingAssets/...).
        /// </summary>
        public static string GetProcessAssetDirectory(string processName)
        {
            return $"{Application.streamingAssetsPath}/{GetProcessStreamingAssetsSubdirectory(processName)}";
        }

        public static string GetProcessStreamingAssetsSubdirectory(string processName)
        {
            return $"{EditorConfigurator.Instance.ProcessStreamingAssetsSubdirectory}/{processName}";
        }
    }
}
