
#if !OPENXR_AVAILABLE
using VRBuilder.PackageManager.Editor;
using VRBuilder.Core.Editor.XRUtils;
#else
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using VRBuilder.XRInteraction.Editor.Validation;
#endif

namespace VRBuilder.XRInteraction.Editor.Setup
{
	public static class EnableOpenXRHandSettings
	{
#if !OPENXR_AVAILABLE

		/// <summary>Installs the OpenXR package when the package manager is ready.</summary>
		public static void FixIssues()
		{
			if (PackageOperationsManager.IsInitialized)
			{
				InstallOpenXRPackage();
			}
			else
			{
				PackageOperationsManager.OnInitialized += OnPackageManagerInitialized;
			}
		}

		private static void OnPackageManagerInitialized(object sender, PackageOperationsManager.InitializedEventArgs e)
		{
			PackageOperationsManager.OnInitialized -= OnPackageManagerInitialized;
			InstallOpenXRPackage();
		}

		private static void InstallOpenXRPackage()
		{
			XRLoaderHelper.LoadOpenXR();
		}
#else
        internal static bool CanConfigureActiveTarget()
        {
            BuildTargetGroup group = ActiveTargetGroup();
            return (group == BuildTargetGroup.Standalone || group == BuildTargetGroup.Android)
                && OpenXRHandsProjectValidation.FindSettings(group) != null
                && FindManagerSettings() != null;
        }

        /// <summary>Configures OpenXR and hand-tracking features for the active build target.</summary>
        public static void FixIssues() => FixIssues(null);

        internal static void FixIssues(Action<string> report)
        {
            BuildTargetGroup group = ActiveTargetGroup();
            if (!CanConfigureActiveTarget())
            {
                throw new InvalidOperationException($"OpenXR and XR Plug-in Management settings are required to configure hand tracking for {group}.");
            }

            XRGeneralSettingsPerBuildTarget generalSettings = FindManagerSettings();
            XRManagerSettings manager = GetOrCreateManager(generalSettings, group, report);
            if (manager.activeLoaders.FirstOrDefault() is not OpenXRLoader)
            {
                OpenXRLoader loader = manager.activeLoaders.OfType<OpenXRLoader>().FirstOrDefault() ?? FindOrCreateLoader(report);
                // XR Management starts the first loader that initializes. Keep the existing loaders as fallbacks.
                var loaders = manager.activeLoaders.Where(existing => existing != loader).ToList();
                loaders.Insert(0, loader);
                if (!manager.TrySetLoaders(loaders))
                {
                    throw new InvalidOperationException($"XR Plug-in Management could not activate the OpenXR loader for {group}.");
                }
                EditorUtility.SetDirty(manager);
                AssetDatabase.SaveAssetIfDirty(manager);
                report?.Invoke($"project-settings-configured: OpenXR loader for {group} ({AssetDatabase.GetAssetPath(manager)})");
            }

            // Resolve through XR Plug-in Management to verify the settings Unity will use.
            if (XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group)?.AssignedSettings?.activeLoaders.FirstOrDefault() is not OpenXRLoader)
            {
                throw new InvalidOperationException($"XR Plug-in Management did not assign OpenXR as the first loader for {group}.");
            }

            try
            {
                OpenXRHandsProjectValidation.FixAllValidationIssues(report);
                OpenXRHandsProjectValidation.VerifyActiveTargetFeatures();
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"OpenXR is active for {group}, but configuring its hand tracking features failed. {exception.Message}", exception);
            }
        }

        private static BuildTargetGroup ActiveTargetGroup()
        {
            return BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
        }

        private static XRGeneralSettingsPerBuildTarget FindManagerSettings()
        {
            const string settingsKey = "com.unity.xr.management.loader_settings";
            if (EditorBuildSettings.TryGetConfigObject(settingsKey, out XRGeneralSettingsPerBuildTarget settings))
            {
                return settings;
            }

            return AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget")
                .Select(guid => AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetDatabase.GUIDToAssetPath(guid)))
                .FirstOrDefault(asset => asset != null);
        }

        private static XRManagerSettings GetOrCreateManager(XRGeneralSettingsPerBuildTarget generalSettings, BuildTargetGroup group, Action<string> report)
        {
            XRGeneralSettings targetSettings = generalSettings.SettingsForBuildTarget(group);
            if (targetSettings == null)
            {
                targetSettings = ScriptableObject.CreateInstance<XRGeneralSettings>();
                targetSettings.name = $"{group} Settings";
                AssetDatabase.AddObjectToAsset(targetSettings, generalSettings);
                generalSettings.SetSettingsForBuildTarget(group, targetSettings);
            }

            XRManagerSettings manager = targetSettings.AssignedSettings;
            if (manager == null)
            {
                manager = ScriptableObject.CreateInstance<XRManagerSettings>();
                manager.name = $"{group} Providers";
                AssetDatabase.AddObjectToAsset(manager, generalSettings);
                targetSettings.AssignedSettings = manager;
                EditorUtility.SetDirty(targetSettings);
                EditorUtility.SetDirty(generalSettings);
                AssetDatabase.SaveAssetIfDirty(generalSettings);
                report?.Invoke($"project-settings-created: XR Plugin Management for {group} ({AssetDatabase.GetAssetPath(generalSettings)})");
            }

            return manager;
        }

        private static OpenXRLoader FindOrCreateLoader(Action<string> report)
        {
            OpenXRLoader loader = AssetDatabase.FindAssets("t:OpenXRLoader")
                .Select(guid => AssetDatabase.LoadAssetAtPath<OpenXRLoader>(AssetDatabase.GUIDToAssetPath(guid)))
                .FirstOrDefault(asset => asset != null);

            if (loader == null)
            {
                const string folder = "Assets/XR/Loaders";
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
                loader = ScriptableObject.CreateInstance<OpenXRLoader>();
                string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/OpenXRLoader.asset");
                AssetDatabase.CreateAsset(loader, path);
                if (!AssetDatabase.Contains(loader))
                {
                    throw new IOException($"Could not create an OpenXR loader asset at '{path}'.");
                }
                report?.Invoke("project-settings-created: " + path);
            }

            return loader;
        }
#endif
    }
}
