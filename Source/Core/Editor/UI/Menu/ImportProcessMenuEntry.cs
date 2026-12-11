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
        /// Imports a V5 YAML process root. The source is only read, never written (plan W51b). The parts the root lists are checked
        /// first, so a part name that leaves the folder is refused before anything is read. The process is then saved under a free
        /// name: a taken name gets " 1", " 2", ... and the existing process is never overwritten. The user file of the source is not
        /// imported.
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

            if (PefProcessFileNames.SampleCopyFileNames(
                rootFileName,
                rootBytes,
                name => File.Exists(Path.Combine(sourceDirectory, name)),
                out string error) == null)
            {
                UnityEngine.Debug.LogError($"The YAML process '{path}' could not be imported: {error}");
                return;
            }

            PefProcessStore store = new PefProcessStore(
                serializer,
                new PefFileSystem(),
                (title, message) => EditorUtility.DisplayDialog(title, message, "Yes", "No"),
                message => UnityEngine.Debug.LogWarning(message),
                message => UnityEngine.Debug.LogError(message));

            PefLoadOutcome outcome = store.TryLoad(
                sourceDirectory, PefProcessFileNames.RootProcessName(rootFileName), writeBackups: false, readUser: false);
            if (outcome.Process == null)
            {
                UnityEngine.Debug.LogError($"The YAML process '{path}' could not be imported.");
                return;
            }

            string requestedName = outcome.Process.Data.Name;
            string freeName = PefProcessFileNames.FreeProcessName(requestedName, ProcessAssetUtils.DoesProcessAssetExist);
            if (freeName != requestedName)
            {
                outcome.Process.Data.SetName(freeName);
                UnityEngine.Debug.LogWarning($"We detected a name collision while importing process \"{requestedName}\". We have renamed it to \"{freeName}\" before importing.");
            }

            ProcessAssetManager.Import(outcome.Process);
            AssetDatabase.Refresh();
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
