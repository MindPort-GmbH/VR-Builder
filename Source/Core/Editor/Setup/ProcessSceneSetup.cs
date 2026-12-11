// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Linq;
using VRBuilder.Core.Utils;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>Resolves and runs a configuration's scene setup actions in priority order.</summary>
    internal static class ProcessSceneSetup
    {
        /// <summary>Runs all setup actions for the current scene.</summary>
        public static void Run(ISceneSetupConfiguration configuration)
        {
            SceneSetup[] actions = GetActions(configuration);
            foreach (SceneSetup action in actions)
            {
                action.Validate(configuration);
            }
            foreach (SceneSetup action in actions)
            {
                action.Setup(configuration);
            }
        }

        internal static SceneSetup[] GetActions(ISceneSetupConfiguration configuration)
        {
            var requiredTypes = new HashSet<string>(configuration.GetSetupNames());
            Type[] types = ReflectionUtils.GetConcreteImplementationsOf<SceneSetup>()
                .Where(type => requiredTypes.Contains(type.FullName)).ToArray();
            string missingType = requiredTypes.Except(types.Select(type => type.FullName)).FirstOrDefault();
            if (missingType != null)
            {
                throw new InvalidOperationException($"Scene setup action '{missingType}' is unavailable.");
            }

            var initializedKeys = new HashSet<string>();
            var actions = new List<SceneSetup>();
            foreach (Type type in types)
            {
                SceneSetup action = ReflectionUtils.CreateInstanceOfType(type) as SceneSetup;
                if (action == null)
                {
                    throw new InvalidOperationException($"Scene setup action '{type.FullName}' could not be initialized.");
                }
                if (action.Key != null && !initializedKeys.Add(action.Key))
                {
                    UnityEngine.Debug.LogWarning($"Multiple scene setup actions use key '{action.Key}'.");
                }
                actions.Add(action);
            }
            return actions.OrderBy(action => action.Priority).ToArray();
        }
    }
}
