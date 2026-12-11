#if OPENXR_AVAILABLE
using System;
using Unity.XR.CoreUtils.Editor;
using UnityEditor;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace VRBuilder.XRInteraction.Editor.Validation
{
    /// <summary>
    /// Registers a Project Validation rule that ensures
    /// XR Hands "Hand Tracking Sybsysthem" and "Meta Hand Tracking Aim" are enabled.
    /// </summary>
    public static class OpenXRHandsProjectValidation
    {
        private const string RerunAfterOpenXRIsAvailable = "VRB.OpenXR.RerunAfterOpenXRIsAvailable";
        private const string kCategory = "VR Builder";
        private const string kMessage =
            "[Optional] To use the hand tracking rig 'VRB_XR_Setup_Hands', enable XR Hands 'Hand Tracking Subsystem' and 'Meta Hand Tracking Aim'.";
        private const string kFixItStandalone =
            "Enables <i>Hand Tracking Subsystem</i> and <i>Meta Hand Tracking Aim</i> in Project Settings > XR Plug-in Management > OpenXR (Windows/PC tab).";
        private const string kFixItAndroid =
            "Enables <i>Hand Tracking Subsystem</i> and <i>Meta Hand Tracking Aim</i> in Project Settings > XR Plug-in Management > OpenXR (Android tab).";

        // Guard so we only add once per domain reload.
        private static bool s_Added;

        private static readonly BuildValidationRule[] s_BuildValidationRulesStandalone = new[]
        {
            new BuildValidationRule
            {
                Category       = kCategory,
                Message        = kMessage,
                // Only show this rule if OpenXR is the selected loader for Standalone.
                IsRuleEnabled  = () => XRPackageMetadataStore.IsLoaderAssigned(typeof(OpenXRLoader).FullName, BuildTargetGroup.Standalone),
                // Passes only if both features are enabled.
                CheckPredicate = () => AreFeaturesEnabled(BuildTargetGroup.Standalone),
                // Explain how to fix it manually.
                FixItMessage   = kFixItStandalone,
                // One-click auto-fix.
                FixItAutomatic = true,
                FixIt          = () => EnableFeatures(BuildTargetGroup.Standalone),
                // We want a warning, not a build-stopping error.
                Error          = false,
            }
        };

        private static readonly BuildValidationRule[] s_BuildValidationRulesAndroid = new[]
        {
            new BuildValidationRule
            {
                Category       = kCategory,
                Message        = kMessage,
                // Only show this rule if OpenXR is the selected loader for Android.
                IsRuleEnabled  = () => XRPackageMetadataStore.IsLoaderAssigned(typeof(OpenXRLoader).FullName, BuildTargetGroup.Android),
                // Passes only if both features are enabled.
                CheckPredicate = () => AreFeaturesEnabled(BuildTargetGroup.Android),
                // Explain how to fix it manually.
                FixItMessage   = kFixItAndroid,
                // One-click auto-fix.
                FixItAutomatic = true,
                FixIt          = () => EnableFeatures(BuildTargetGroup.Android),
                // We want a warning, not a build-stopping error.
                Error          = false,
            }
        };

        [InitializeOnLoadMethod]
        private static void Setup()
        {
            RegisterRules();
        }

        private static void RegisterRules()
        {
            if (s_Added)
            {
                return;
            }
            s_Added = true;

            BuildValidator.AddRules(BuildTargetGroup.Standalone, s_BuildValidationRulesStandalone);
            BuildValidator.AddRules(BuildTargetGroup.Android, s_BuildValidationRulesAndroid);
        }

        internal static OpenXRSettings FindSettings(BuildTargetGroup group)
        {
            if (!EditorBuildSettings.TryGetConfigObject<UnityEngine.Object>(Constants.k_SettingsKey, out var packageSettings))
            {
                return null;
            }

            // The public OpenXR getter creates missing platform subassets and saves all dirty assets.
            // Read the registered package asset's serialized build-target mapping instead.
            using (var serialized = new SerializedObject(packageSettings))
            {
                SerializedProperty keys = serialized.FindProperty("Keys");
                SerializedProperty values = serialized.FindProperty("Values");
                if (keys == null || values == null)
                {
                    return null;
                }

                for (int index = 0; index < System.Math.Min(keys.arraySize, values.arraySize); index++)
                {
                    if (keys.GetArrayElementAtIndex(index).intValue == (int)group)
                    {
                        return values.GetArrayElementAtIndex(index).objectReferenceValue as OpenXRSettings;
                    }
                }
            }

            return null;
        }

        private static bool AreFeaturesEnabled(BuildTargetGroup group)
        {
            OpenXRSettings settings = FindSettings(group);
            if (settings == null)
            {
                return false;
            }

            HandTracking hand = settings.GetFeature<HandTracking>();
            MetaHandTrackingAim metaAim = settings.GetFeature<MetaHandTrackingAim>();

            return hand != null && hand.enabled && metaAim != null && metaAim.enabled;
        }

        private static void EnableFeatures(BuildTargetGroup group, Action<string> report = null)
        {
            EnsureFeatureExistsAndEnabled<HandTracking>(group, "Hand Tracking Subsystem", report);
            EnsureFeatureExistsAndEnabled<MetaHandTrackingAim>(group, "Meta Hand Tracking Aim", report);
        }

        private static T EnsureFeatureExistsAndEnabled<T>(BuildTargetGroup group, string assetName, Action<string> report) where T : OpenXRFeature
        {
            OpenXRSettings settings = FindSettings(group);
            if (settings == null)
            {
                Debug.LogWarning($"[VR Builder - OpenXRHandsProjectValidation] Couldn't enable {assetName} on {group} - no OpenXR settings for {group}");
                return null;
            }

            T feature = settings.GetFeature<T>();

            if (feature != null && feature.enabled)
            {
                return feature;
            }

            if (feature == null)
            {
                feature = ScriptableObject.CreateInstance<T>();
                feature.name = assetName;

                string settingsPath = AssetDatabase.GetAssetPath(settings);
                AssetDatabase.AddObjectToAsset(feature, settingsPath);

                SerializedObject so = new SerializedObject(settings);
                SerializedProperty featuresProp = so.FindProperty("features") ?? so.FindProperty("m_Features");
                int idx = featuresProp.arraySize;
                featuresProp.InsertArrayElementAtIndex(idx);
                featuresProp.GetArrayElementAtIndex(idx).objectReferenceValue = feature;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            if (!feature.enabled)
            {
                feature.enabled = true;
            }

            EditorUtility.SetDirty(feature);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            report?.Invoke($"project-settings-configured: {assetName} for {group} ({AssetDatabase.GetAssetPath(settings)})");
            return feature;
        }

        internal static void VerifyActiveTargetFeatures()
        {
            BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
            if (!AreFeaturesEnabled(group))
            {
                throw new System.InvalidOperationException($"OpenXR hand tracking features could not be enabled for {group}.");
            }
        }

        /// <summary>Enables the required hand-tracking features for configured Standalone and Android targets.</summary>
        public static void FixAllValidationIssues() => FixAllValidationIssues(null);

        internal static void FixAllValidationIssues(Action<string> report)
        {
            foreach (BuildTargetGroup group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                if (FindSettings(group) != null && !AreFeaturesEnabled(group))
                {
                    EnableFeatures(group, report);
                }
            }
        }
    }
}

#endif
