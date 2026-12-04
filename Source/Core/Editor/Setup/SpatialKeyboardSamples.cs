// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>Resolves and verifies the keyboard and its published XR Interaction Toolkit dependencies.</summary>
    internal sealed class SpatialKeyboardSamples
    {
        internal const string TmpEssentialsPackage = "TMP Essential Resources";
        internal const string TmpResourcesPath = "Assets/TextMesh Pro";
        private const string XriPackage = "com.unity.xr.interaction.toolkit";
        private const string KeyboardPrefab = "Prefabs/XRI Global Keyboard Manager.prefab";

        // These are the TMP Essentials asset GUIDs in UGUI 2.0 and 2.6. The XRI 3.6 keyboard references the font.
        private const string TmpSettingsGuid = "3f5b5dff67a942289a9defa416b206f3";
        private const string LiberationSansGuid = "8f586378b4e144a9851e7b34d9b748ee";
        private static readonly Regex AssetGuid = new Regex(@"guid: ([0-9a-f]{32})", RegexOptions.Compiled);
        private static readonly Dictionary<string, string[]> StarterDependencies = new Dictionary<string, string[]>();

        internal Sample Keyboard { get; }
        internal Sample Starter { get; }
        internal string TmpArchive { get; }

        private readonly string[] requiredStarterAssets;

        private SpatialKeyboardSamples(Sample keyboard, Sample starter, string tmpArchive)
        {
            Keyboard = keyboard;
            Starter = starter;
            TmpArchive = tmpArchive;
            requiredStarterAssets = GetStarterDependencies(keyboard, starter);
        }

        internal static string GetUnavailableReason()
        {
            try
            {
                Resolve().ValidateImport();
                return null;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidOperationException || exception is UnauthorizedAccessException)
            {
                return exception.Message;
            }
        }

        internal static SpatialKeyboardSamples Resolve()
        {
            Sample keyboard = FindSample("Spatial Keyboard")
                ?? throw new InvalidOperationException("The XR Interaction Toolkit Spatial Keyboard sample is unavailable in this project.");
            Sample starter = FindSample("Starter Assets")
                ?? throw new InvalidOperationException("The Spatial Keyboard requires the XR Interaction Toolkit Starter Assets sample.");
            PackageInfo ugui = PackageInfo.FindForAssetPath("Packages/com.unity.ugui/package.json");
            string archive = ugui == null ? null : Path.Combine(ugui.resolvedPath, "Package Resources", TmpEssentialsPackage + ".unitypackage");
            return new SpatialKeyboardSamples(keyboard, starter, archive);
        }

        internal bool HasTmpResources => HasAsset(TmpSettingsGuid) && HasAsset(LiberationSansGuid);
        internal bool HasStarterAssets => requiredStarterAssets.Length == 0 ? Starter.isImported : requiredStarterAssets.All(HasAsset);
        internal bool HasKeyboard => !string.IsNullOrEmpty(KeyboardPrefabPath());
        internal bool HasAssets => HasTmpResources && HasStarterAssets && HasKeyboard;

        internal void ValidateImport()
        {
            if (!HasTmpResources)
            {
                if (!File.Exists(TmpArchive))
                {
                    throw new InvalidOperationException("The installed Unity UI package does not provide the TMP Essential Resources import package.");
                }

                bool hasExistingResources = HasAsset(TmpSettingsGuid) || HasAsset(LiberationSansGuid)
                    || AssetDatabase.FindAssets("t:TMP_Settings", new[] { "Assets" }).Length != 0
                    || (Directory.Exists(TmpResourcesPath) && Directory.EnumerateFiles(TmpResourcesPath, "*", SearchOption.AllDirectories).Any());
                if (hasExistingResources)
                {
                    throw new InvalidOperationException("The existing TextMesh Pro Essentials installation is incomplete. Restore its settings and Liberation Sans font to avoid replacing the project's existing TMP assets.");
                }
            }

            if (!HasStarterAssets)
            {
                if (Starter.isImported || Directory.Exists(Starter.importPath))
                {
                    throw new InvalidOperationException("The installed Starter Assets sample is missing references used by the Spatial Keyboard. Restore the sample files before running setup.");
                }
                if (PackageInfo.FindForAssetPath("Packages/com.unity.shadergraph/package.json") == null)
                {
                    throw new InvalidOperationException("The XR Interaction Toolkit Starter Assets sample requires Shader Graph.");
                }

                if (PackageInfo.FindForAssetPath("Packages/com.unity.xr.openxr/package.json") == null
                    && Directory.EnumerateFiles(Starter.resolvedPath, "*.asmdef", SearchOption.AllDirectories)
                        .Any(path => File.ReadAllText(path).Contains("\"Unity.XR.OpenXR\"")))
                {
                    throw new InvalidOperationException("The installed XR Interaction Toolkit Starter Assets sample requires the OpenXR package.");
                }
            }

            if (!HasKeyboard && (Keyboard.isImported || Directory.Exists(Keyboard.importPath)))
            {
                throw new InvalidOperationException("The installed Spatial Keyboard sample is missing its Global Keyboard Manager prefab. Restore the sample files before running setup.");
            }
        }

        internal void VerifyKeyboard()
        {
            string prefabPath = KeyboardPrefabPath();
            if (!HasAssets || string.IsNullOrEmpty(prefabPath))
            {
                throw new InvalidOperationException("Spatial Keyboard, Starter Assets and TMP Essentials must all be imported before configuring the scene.");
            }

            foreach (string dependency in AssetDatabase.GetDependencies(prefabPath, true))
            {
                if (!dependency.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(dependency);
                if (prefab == null || prefab.GetComponentsInChildren<Transform>(true)
                    .Any(transform => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) != 0))
                {
                    throw new InvalidOperationException($"The Spatial Keyboard prefab dependency '{dependency}' contains unresolved scripts.");
                }
            }
        }

        internal string KeyboardPrefabPath()
        {
            string file = Path.Combine(Keyboard.importPath, KeyboardPrefab);
            string projectRoot = Directory.GetCurrentDirectory();
            string projectPath = Path.GetRelativePath(projectRoot, file).Replace('\\', '/');
            if (AssetDatabase.LoadAssetAtPath<GameObject>(projectPath) != null)
            {
                return projectPath;
            }

            // An installed copy from a previous package version can still supply the prefab.
            string sourceGuid = ReadGuid(Path.Combine(Keyboard.resolvedPath, KeyboardPrefab + ".meta"));
            string path = string.IsNullOrEmpty(sourceGuid) ? null : AssetDatabase.GUIDToAssetPath(sourceGuid);
            return !string.IsNullOrEmpty(path) && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null ? path : null;
        }

        private static Sample? FindSample(string name)
        {
            return Sample.FindByPackage(XriPackage, null)?
                .Where(sample => sample.displayName == name)
                .Select(sample => (Sample?)sample).FirstOrDefault();
        }

        private static bool HasAsset(string guid)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && AssetDatabase.LoadMainAssetAtPath(path) != null;
        }

        private static string[] GetStarterDependencies(Sample keyboard, Sample starter)
        {
            if (StarterDependencies.TryGetValue(keyboard.resolvedPath, out string[] cached))
            {
                return cached;
            }

            // Use the GUIDs in the installed package rather than pinning the dependent scripts or shaders to a sample version.
            string[] serializedTypes = { ".prefab", ".mat", ".asset" };
            var references = new HashSet<string>(Directory.EnumerateFiles(keyboard.resolvedPath, "*", SearchOption.AllDirectories)
                .Where(file => serializedTypes.Contains(Path.GetExtension(file)))
                .SelectMany(file => AssetGuid.Matches(File.ReadAllText(file)).Cast<Match>())
                .Select(match => match.Groups[1].Value));
            string[] required = Directory.EnumerateFiles(starter.resolvedPath, "*.meta", SearchOption.AllDirectories)
                .Select(ReadGuid)
                .Where(references.Contains)
                .Distinct()
                .ToArray();
            StarterDependencies[keyboard.resolvedPath] = required;
            return required;
        }

        private static string ReadGuid(string metaFile)
        {
            return File.Exists(metaFile) ? AssetGuid.Match(File.ReadAllText(metaFile)).Groups[1].Value : null;
        }
    }
}
