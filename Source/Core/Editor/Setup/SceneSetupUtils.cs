// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System.IO;
using UnityEditor.SceneManagement;
using UnityEditor.SceneTemplate;
using UnityEngine.SceneManagement;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>Creates scene assets for the scene setup workflow.</summary>
    internal static class SceneSetupUtils
    {
        public const string SceneDirectory = "Assets/Scenes";

        public static string GetScenePath(string sceneName)
        {
            return $"{SceneDirectory}/{sceneName}.unity";
        }

        public static void EnsureScenePathAvailable(string scenePath)
        {
            if (File.Exists(scenePath) || Directory.Exists(scenePath) ||
                File.Exists(scenePath + ".meta") || Directory.Exists(scenePath + ".meta"))
            {
                throw new IOException($"The target scene already exists at '{scenePath}'.");
            }
        }

        public static Scene CreateNewScene(string scenePath, SceneTemplateAsset template)
        {
            Directory.CreateDirectory(SceneDirectory);
            EnsureScenePathAvailable(scenePath);

            Scene scene;
            if (template == null)
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EnsureScenePathAvailable(scenePath);
            }
            else
            {
                scene = SceneTemplateService.Instantiate(template, false, scenePath)?.scene ?? default;
            }

            if (!scene.IsValid() || !EditorSceneManager.SaveScene(scene, scenePath))
            {
                throw new IOException($"Unity could not create scene '{scenePath}'.");
            }
            return scene;
        }
    }
}
