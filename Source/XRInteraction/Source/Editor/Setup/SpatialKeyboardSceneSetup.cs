using UnityEngine;
using VRBuilder.Core.Editor.Setup;
using VRBuilder.XRInteraction.Configuration;

#if VR_BUILDER_SPATIAL_KEYBOARD_SAMPLE
using System;
using System.Linq;
using UnityEditor;
using UnityEngine.SceneManagement;
using VRBuilder.XRInteraction.UI.Keyboard;
#endif

namespace VRBuilder.XRInteraction.Editor.Setup
{
    /// <summary>
    /// Scene-setup action that, when the spatial keyboard checkbox is on, instantiates the XRI Global
    /// Keyboard Manager prefab. Scene-setup actions that own a UIDocument and need the in-VR keyboard
    /// (e.g. <c>ConnectionWindowSceneSetup</c>) are responsible for attaching their own
    /// <c>UITKKeyboardBridge</c> + backend onto the GameObject they manage.
    /// </summary>
    public class SpatialKeyboardSceneSetup : SceneSetup
    {
        /// <inheritdoc/>
        public override void Validate(ISceneSetupConfiguration configuration)
        {
#if VR_BUILDER_SPATIAL_KEYBOARD_SAMPLE
            if (IsKeyboardEnabled(configuration) && SpatialKeyboardSamples.Resolve().HasAssets)
            {
                GetKeyboardPrefab();
            }
#endif
        }

        /// <inheritdoc/>
        public override void Setup(ISceneSetupConfiguration configuration)
        {
#if VR_BUILDER_SPATIAL_KEYBOARD_SAMPLE
            if (!IsKeyboardEnabled(configuration))
            {
                return;
            }

            GameObject spatialKeyboardBackend = GetKeyboardManager(GetKeyboardPrefab(), configuration.ParentObjectsHierarchy);
            if (spatialKeyboardBackend.GetComponent<XriSpatialKeyboardBackend>() == null)
            {
                spatialKeyboardBackend.AddComponent<XriSpatialKeyboardBackend>();
            }
#endif
        }

#if VR_BUILDER_SPATIAL_KEYBOARD_SAMPLE
        private static GameObject GetKeyboardPrefab()
        {
            SpatialKeyboardSamples samples = SpatialKeyboardSamples.Resolve();
            samples.VerifyKeyboard();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(samples.KeyboardPrefabPath());
            MonoBehaviour[] managers = XriSpatialKeyboardBackend.FindGlobalManagers(prefab);
            if (managers.Length != 1 || !XriSpatialKeyboardBackend.HasGlobalKeyboard(managers[0]))
            {
                throw new InvalidOperationException("The Spatial Keyboard prefab has no valid global keyboard manager.");
            }

            return prefab;
        }

        private GameObject GetKeyboardManager(GameObject prefab, string parentPath)
        {
            MonoBehaviour[] managers = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(XriSpatialKeyboardBackend.FindGlobalManagers).ToArray();
            if (managers.Length == 0)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, SceneManager.GetActiveScene());
                SetPrefabParent(instance, parentPath);
                managers = XriSpatialKeyboardBackend.FindGlobalManagers(instance);
            }

            if (managers.Length != 1 || !managers[0].isActiveAndEnabled || !XriSpatialKeyboardBackend.HasGlobalKeyboard(managers[0]))
            {
                throw new InvalidOperationException("The target scene must have exactly one active global keyboard manager with a keyboard reference.");
            }

            return managers[0].gameObject;
        }
#endif

        /// <summary>
        /// Returns true when the scene-setup configuration has the spatial keyboard checkbox enabled.
        /// Exposed so other setup actions (e.g. scene-specific UIToolkit hosts) can gate their own
        /// keyboard wiring on the same flag.
        /// </summary>
        public static bool IsKeyboardEnabled(ISceneSetupConfiguration configuration)
        {
            if (configuration.CustomSettings == null || !configuration.CustomSettings.TryGetValue(XRInteractionComponentConfiguration.UseSpatialKeyboardKey, out SceneSetupParameter parameter))
            {
                return false;
            }

            return parameter.Value is bool enabled && enabled;
        }
    }
}
