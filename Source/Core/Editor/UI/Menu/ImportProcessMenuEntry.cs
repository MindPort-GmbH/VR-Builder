// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;
using VRBuilder.Core.Utils;

namespace VRBuilder.Core.Editor.Menu
{
    internal static class ImportProcessMenuEntry
    {
        /// <summary>
        /// Allows importing processes.
        /// </summary>
        [MenuItem("Tools/VR Builder/Developer/Import Process...", false, 1000)]
        private static void ImportProcess()
        {
            string path = EditorUtility.OpenFilePanel("Select your process", ".", String.Empty);

            if (string.IsNullOrEmpty(path) || Directory.Exists(path))
            {
                return;
            }

            string format = Path.GetExtension(path).Replace(".", "");
            List<IProcessSerializer> result = GetFittingSerializer(format);

            if (result.Count == 0)
            {
                UnityEngine.Debug.LogError("Tried to import, but no Serializer found.");
                return;
            }

            Action<IProcessSerializer> import = serializer =>
            {
                if (string.Equals(format, "yaml", StringComparison.OrdinalIgnoreCase))
                {
                    ImportPefRoot(path, serializer);
                }
                else
                {
                    ProcessAssetManager.Import(path, serializer);
                }
            };

            if (result.Count == 1)
            {
                import(result.First());
            }
            else
            {
                ChooseSerializerPopup.Show(result, import);
            }
        }

        /// <summary>
        /// Imports a V5 YAML process root. The source is only read, never backed up: an import from outside the project must not write
        /// files beside the source (plan W51b). When the target name is already taken, the root, its listed parts and its layout are
        /// copied into the target folder; otherwise the usual import with its collision renaming is used.
        /// </summary>
        private static void ImportPefRoot(string path, IProcessSerializer serializer)
        {
            string rootFileName = Path.GetFileName(path);
            string sourceDirectory = Path.GetDirectoryName(path) ?? string.Empty;
            byte[] rootBytes;

            try
            {
                rootBytes = File.ReadAllBytes(path);
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogError($"{exception.GetType().Name} occured while trying to read '{path}'\n\n{exception.StackTrace}");
                return;
            }

            PefProcessStore store = new PefProcessStore(
                serializer,
                new PefFileSystem(),
                (title, message) => EditorUtility.DisplayDialog(title, message, "Yes", "No"),
                message => UnityEngine.Debug.LogWarning(message),
                message => UnityEngine.Debug.LogError(message));

            PefLoadOutcome outcome = store.TryLoad(sourceDirectory, PefProcessFileNames.RootProcessName(rootFileName), writeBackups: false);
            if (outcome.Process == null)
            {
                UnityEngine.Debug.LogError($"The YAML process '{path}' could not be imported.");
                return;
            }

            string targetDirectory = ProcessAssetUtils.GetProcessAssetDirectory(outcome.Process.Data.Name);
            if (PefProcessFileNames.ProcessExists(targetDirectory, outcome.Process.Data.Name, File.Exists) == false)
            {
                ProcessAssetManager.Import(outcome.Process);
                return;
            }

            List<string> filesToCopy = PefProcessFileNames.SampleCopyFileNames(
                rootFileName,
                rootBytes,
                name => File.Exists(Path.Combine(sourceDirectory, name)),
                out string error);

            if (filesToCopy == null)
            {
                UnityEngine.Debug.LogError($"The YAML process '{path}' could not be imported: {error}");
                return;
            }

            try
            {
                Directory.CreateDirectory(targetDirectory);
                foreach (string fileName in filesToCopy)
                {
                    File.Copy(Path.Combine(sourceDirectory, fileName), Path.Combine(targetDirectory, fileName), true);
                }

                AssetDatabase.Refresh();
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogError($"{exception.GetType().Name} occured while trying to import '{path}'\n\n{exception.StackTrace}");
            }
        }

        private static List<IProcessSerializer> GetFittingSerializer(string format)
        {
            List<IProcessSerializer> serializers = ReflectionUtils.GetConcreteImplementationsOf<IProcessSerializer>()
                .Where(t => t.GetConstructor(Type.EmptyTypes) != null)
                .Select(type => (IProcessSerializer)ReflectionUtils.CreateInstanceOfType(type))
                .Where(s => s.FileFormat.Equals(format))
                .ToList();

            // The V5 serializer has no public parameterless constructor on purpose, so it is offered explicitly for YAML (plan W44b).
            if (string.Equals(format, "yaml", StringComparison.OrdinalIgnoreCase))
            {
                serializers.Add(new ProcessSerializerV5(null, guid => false));
            }

            return serializers;
        }
    }
}
