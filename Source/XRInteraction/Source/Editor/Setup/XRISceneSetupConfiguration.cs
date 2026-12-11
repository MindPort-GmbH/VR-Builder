using System.Collections.Generic;
using VRBuilder.Core.Editor.Setup;
using VRBuilder.XRInteraction.Configuration;

namespace VRBuilder.XRInteraction.Editor.Setup
{
    /// <summary>
    /// Abstract base class for XR Interaction Toolkit based scene setup configurations.
    /// </summary>
    public abstract class XRISceneSetupConfiguration : ISceneSetupConfiguration
    {
        protected readonly Dictionary<string, SceneSetupParameter> customSettings = new Dictionary<string, SceneSetupParameter>();

        /// <inheritdoc/>
        public abstract int Priority { get; }

        /// <inheritdoc/>
        public abstract string Name { get; }

        /// <inheritdoc/>
        public abstract string Description { get; }

        /// <inheritdoc/>
        public abstract string SceneTemplatePath { get; }

        /// <inheritdoc/>
        public abstract string DefaultProcessController { get; }

        /// <inheritdoc/>
        public abstract string DefaultConfettiPrefab { get; }

        /// <inheritdoc/>
        public abstract string RuntimeConfigurationName { get; }

        /// <inheritdoc/>
        public abstract IEnumerable<string> AllowedExtensionAssemblies { get; }

        /// <inheritdoc/>
        public abstract string ParentObjectsHierarchy { get; }

        /// <inheritdoc/>
        public virtual Dictionary<string, SceneSetupParameter> CustomSettings => customSettings;

        /// <inheritdoc/>
        public abstract IEnumerable<string> GetSetupNames();

        public XRISceneSetupConfiguration()
        {
            customSettings.Add(XRInteractionComponentConfiguration.UseHandTrackingKey, new SceneSetupParameter(
                "Use hand tracking (OpenXR)",
                typeof(bool),
                false,
                "If enabled, a rig supporting hand tracking will be added to the scene and OpenXR will be configured accordingly. The project must have OpenXR and XR Plug-in Management settings for Standalone or Android.",
                IsOpenXRUnavailable,
                HandTrackingChangedCallback)
            {
#if OPENXR_AVAILABLE
                ApplyWithReporting = (value, report) =>
                {
                    if (value is true)
                    {
                        EnableOpenXRHandSettings.FixIssues(report);
                    }
                },
#endif
            });

            customSettings.Add(XRInteractionComponentConfiguration.UseSpatialKeyboardKey, new SceneSetupParameter(
                "Add XR spatial keyboard support",
                typeof(bool),
                false,
                "If enabled, a spatial keyboard working with UI Toolkit is setup in the scene. The keyboard is based on the XRI Spatial Keyboard sample. The wizard can import the Spatial Keyboard sample when it is available in XR Interaction Toolkit.",
                IsSpatialKeyboardSampleMissing,
                null));
        }

        private static void HandTrackingChangedCallback(object newValue)
        {
            bool useHandTracking = (bool)newValue;

            if (useHandTracking)
            {
                EnableOpenXRHandSettings.FixIssues();
            }
        }

        private static bool IsOpenXRUnavailable()
        {
#if OPENXR_AVAILABLE
            return !EnableOpenXRHandSettings.CanConfigureActiveTarget();
#else
            return true;
#endif
        }

        private static bool IsSpatialKeyboardSampleMissing()
        {
#if VR_BUILDER_SPATIAL_KEYBOARD_SAMPLE
            return false;
#else
            return true;
#endif
        }
    }
}
