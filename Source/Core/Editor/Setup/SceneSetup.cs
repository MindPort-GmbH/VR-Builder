// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>
    /// This base class is supposed to be implemented by classes which will be called to setup the scene.
    /// Can be used to e.g. setup process classes or interaction frameworks.
    /// </summary>
    /// <remarks>
    /// See <see cref="ProcessConfigurationSetup"/> as a reference.
    /// </remarks>
    public abstract class SceneSetup
    {
        /// <summary>
        /// Identifier key for specific scene setup types,
        /// e.g. for every interaction framework.
        /// </summary>
        public virtual string Key { get; } = null;

        /// <summary>
        /// Priority lets you tweak in which order different <see cref="SceneSetup"/>s will be performed.
        /// The priority is considered from lowest to highest.
        /// </summary>
        public virtual int Priority { get; } = 0;

        /// <summary>Checks project prerequisites before any setup action runs.</summary>
        public virtual void Validate(ISceneSetupConfiguration configuration)
        {
        }

        /// <summary>
        /// Setup the scene with necessary objects and/or logic.
        /// </summary>
        public abstract void Setup(ISceneSetupConfiguration configuration);

        /// <summary>
        /// Sets up given <paramref name="prefab"/> in current scene.
        /// </summary>
        /// <remarks>Extensions must be omitted. All asset names and paths in Unity use forward slashes, paths using backslashes will not work.</remarks>
        /// <param name="prefab">Name or path to the target resource to setup.</param>
        /// <exception cref="FileNotFoundException">Exception thrown if no prefab can be found in project with given <paramref name="prefab"/>.</exception>
        protected GameObject SetupPrefab(string prefab, string parentPath)
        {
            if (IsPrefabMissingInScene(Path.GetFileName(prefab)))
            {
                GameObject instance = Object.Instantiate(FindPrefab(prefab));
                instance.name = instance.name.Replace("(Clone)", string.Empty);
                SetPrefabParent(instance, parentPath);
                return instance;
            }

            return null;
        }

        /// <summary>
        /// Sets the parent transform of the given prefab instance based on a path string.
        /// The path can contain multiple levels separated by forward or back slashes.
        /// Missing GameObjects in the hierarchy will be created automatically.
        /// </summary>
        /// <param name="prefab">The prefab instance to set the parent for</param>
        /// <param name="parentPath">Path to the desired parent object in the scene hierarchy (e.g. "Parent/Child")</param>
        protected void SetPrefabParent(GameObject prefab, string parentPath)
        {
            if (string.IsNullOrEmpty(parentPath))
            {
                return;
            }

            string[] hierarchyLevels = parentPath.Split(new[] { '\\', '/' });
            
            Transform parentTransform = hierarchyLevels.Aggregate<string, Transform>(null, (current, levelName) =>
            {
                GameObject levelObject;
                
                if (current == null)
                {
                    levelObject = FindSceneObject(levelName) ?? new GameObject(levelName);
                }
                else
                {
                    levelObject = current.Find(levelName)?.gameObject ?? new GameObject(levelName) { transform = { parent = current } };
                }
                
                return levelObject.transform;
            });

            prefab.transform.SetParent(parentTransform, false);
        }

        /// <summary>
        /// Finds and returns a prefab
        /// </summary>
        /// <remarks>Extensions must be omitted. All asset names and paths in Unity use forward slashes, paths using backslashes will not work.</remarks>
        /// <param name="prefab">Name or path to the target resource to setup.</param>
        /// <exception cref="FileNotFoundException">Exception thrown if no prefab can be found in project with given <paramref name="prefab"/>.</exception>
        protected GameObject FindPrefab(string prefab)
        {
            string filter = $"{prefab} t:Prefab";
            string[] prefabsGUIDs = AssetDatabase.FindAssets(filter, null);

            if (prefabsGUIDs.Length == 0)
            {
                throw new FileNotFoundException($"No prefabs found that match \"{prefab}\".");
            }

            string assetPath = AssetDatabase.GUIDToAssetPath(prefabsGUIDs.First());

            // Prefer Resources.Load when the asset lives under a Resources folder so that runtime
            // loading paths still work; otherwise fall back to AssetDatabase so we can also pick up
            // prefabs shipped via Unity package samples (e.g. the XRI Spatial Keyboard sample).
            if (assetPath.Contains("Resources/"))
            {
                string[] brokenPaths = Regex.Split(assetPath, "Resources/");
                string relativePath = brokenPaths.Last().Replace(".prefab", string.Empty);
                GameObject fromResources = Resources.Load(relativePath, typeof(GameObject)) as GameObject;
                if (fromResources != null)
                {
                    return fromResources;
                }
            }

            return AssetDatabase.LoadAssetAtPath<GameObject>(assetPath)
                ?? throw new FileNotFoundException($"Could not load prefab '{assetPath}'.");
        }

        /// <summary>
        /// Returns true if given <paramref name="prefabName"/> is missing in current scene.
        /// </summary>
        protected bool IsPrefabMissingInScene(string prefabName)
        {
            return FindSceneObject(prefabName) == null;
        }

        /// <summary>Finds an active object by name in the active scene.</summary>
        protected static GameObject FindSceneObject(string name)
        {
            return SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>())
                .FirstOrDefault(transform => transform.gameObject.activeInHierarchy && transform.name == name)?.gameObject;
        }
    }
}
