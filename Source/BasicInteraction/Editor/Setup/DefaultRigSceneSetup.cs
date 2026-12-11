using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRBuilder.Core.Configuration;
using VRBuilder.Core.Editor.Setup;
using VRBuilder.Core.Setup;
using VRBuilder.Core.Utils;

namespace VRBuilder.BasicInteraction.Editor.Setup
{
    /// <summary>
    /// Setups the default rig for the active interaction component.
    /// </summary>
    public class DefaultRigSceneSetup : SceneSetup
    {
        /// <inheritdoc />
        public override int Priority { get; } = 10;

        /// <inheritdoc />
        public override string Key { get; } = "InteractionFrameworkSetup";

        /// <inheritdoc/>
        public override void Validate(ISceneSetupConfiguration configuration)
        {
            FindPrefab(GetRigPath(configuration));
        }

        /// <inheritdoc/>
        public override void Setup(ISceneSetupConfiguration configuration)
        {
            Camera oldCamera = FindSceneCamera();
            string rigPath = GetRigPath(configuration);
            GameObject rig = SetupPrefab(rigPath, configuration.ParentObjectsHierarchy);
            if (oldCamera != null && oldCamera.gameObject != rig && oldCamera.gameObject.name != "USER_DUMMY")
            {
                UnityEngine.Object.DestroyImmediate(oldCamera.gameObject);
            }
            if (rig == null)
            {
                return;
            }

            RemoveUnsupportedPanelInput(rig, rigPath);

            foreach (ILayerConfigurator layerConfigurator in rig.GetComponentsInChildren<ILayerConfigurator>())
            {
                switch (layerConfigurator.LayerSet)
                {
                    case LayerSet.Teleportation:
                        layerConfigurator.ConfigureLayers("Teleport", "Teleport");
                        break;
                    default:
                        break;
                }
            }
        }

        private void RemoveUnsupportedPanelInput(GameObject rig, string rigPath)
        {
            if ((rigPath != "VRB_XR_Setup" && rigPath != "VRB_XR_Setup_Hands")
                || typeof(UnityEngine.UIElements.VisualElement).Assembly.GetType("UnityEngine.UIElements.PanelInputConfiguration") != null)
            {
                return;
            }

            string source = AssetDatabase.GetAssetPath(FindPrefab(rigPath));
            if (source != $"Packages/co.mindport.vrbuilder.core/Source/XRInteraction/StaticAssets/Prefabs/Resources/{rigPath}.prefab")
            {
                return;
            }

            // The shipped EventSystem references one native component introduced after Unity 6000.0.
            Transform eventSystem = rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(child => child.name == "EventSystem");
            if (eventSystem != null && GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(eventSystem.gameObject) == 1)
            {
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(eventSystem.gameObject);
            }
        }

        private static Camera FindSceneCamera()
        {
            Scene scene = SceneManager.GetActiveScene();
            return scene.GetRootGameObjects()
                .Select(root => root.GetComponent<Camera>())
                .FirstOrDefault(component => component != null && component.isActiveAndEnabled && component.CompareTag("MainCamera"));
        }

        private static string GetRigPath(ISceneSetupConfiguration configuration)
        {
            Type[] interactionComponents = ReflectionUtils.GetConcreteImplementationsOf<IInteractionComponentConfiguration>().ToArray();
            if (interactionComponents.Length == 0)
            {
                throw new InvalidOperationException("No interaction component is enabled. Enable the default component in Project Settings.");
            }
            if (interactionComponents.Length > 1)
            {
                Debug.LogWarning("Multiple interaction components are enabled. Verify that the correct user rig has been placed in the scene.");
            }

            var interactionConfiguration = (IInteractionComponentConfiguration)ReflectionUtils.CreateInstanceOfType(interactionComponents[0]);
            return interactionConfiguration.GetRigResourcesPath(GetCustomSettings(configuration));
        }

        /// <summary>
        /// Utility function to extract custom settings from <paramref name="configuration"/> in a string/object dictionary.
        /// </summary>
        /// <param name="configuration"> The target scene setup configuration.</param>
        /// <returns> A string/object dictionary containing the custom settings for the configuration.</returns>
        /// <remarks> This is needed for passing the settings in a generic format to classes that have no access to the Editor assembly, for example <see cref="IInteractionComponentConfiguration"/>.</remarks>
        private static Dictionary<string, object> GetCustomSettings(ISceneSetupConfiguration configuration)
        {
            Dictionary<string, object> customSettings = new Dictionary<string, object>();
            if (configuration.CustomSettings != null)
            {
                foreach (string key in configuration.CustomSettings.Keys)
                {
                    if (string.IsNullOrEmpty(key) == false && configuration.CustomSettings[key] != null)
                    {
                        customSettings.Add(key, configuration.CustomSettings[key].Value);
                    }
                }
            }
            return customSettings;
        }
    }
}
