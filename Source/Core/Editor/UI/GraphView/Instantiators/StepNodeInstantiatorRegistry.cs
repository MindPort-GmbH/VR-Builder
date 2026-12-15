using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace VRBuilder.Core.Editor.UI.GraphView.Instantiators
{
    /// <summary>
    /// Resolves the registered editor representation of each step type.
    /// </summary>
    internal static class StepNodeInstantiatorRegistry
    {
        public static IReadOnlyList<IStepNodeInstantiator> CreateInstantiators()
        {
            return TypeCache.GetTypesDerivedFrom<IStepNodeInstantiator>()
                .Select(type => (IStepNodeInstantiator)Activator.CreateInstance(type))
                .ToArray();
        }

        public static IStepNodeInstantiator Find(IEnumerable<IStepNodeInstantiator> instantiators, string stepType)
        {
            return instantiators.FirstOrDefault(instantiator => instantiator.StepType == stepType);
        }
    }
}
