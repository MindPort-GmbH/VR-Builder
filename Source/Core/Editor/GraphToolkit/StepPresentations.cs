using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    internal static class StepPresentations
    {
        private static IReadOnlyDictionary<string, IGraphToolkitStepPresentation> presentations;
        private static readonly IReadOnlyDictionary<string, string> coreTypes = new Dictionary<string, string>
        {
            { "stepGroup", "Step Group" },
            { "parallelExecution", "Parallel Execution" },
            { "endChapter", "End Chapter" }
        };

        internal static IGraphToolkitStepPresentation For(IStep step)
        {
            return ForType(step.StepMetadata.StepType);
        }

        private static IGraphToolkitStepPresentation ForType(string stepType)
        {
            if (presentations == null)
            {
                var registered = new Dictionary<string, IGraphToolkitStepPresentation>();
                foreach (Type type in TypeCache.GetTypesDerivedFrom<IGraphToolkitStepPresentation>().OrderBy(type => type.FullName))
                {
                    if (type.IsAbstract || type.ContainsGenericParameters || type.GetConstructor(Type.EmptyTypes) == null)
                    {
                        continue;
                    }

                    try
                    {
                        var presentation = (IGraphToolkitStepPresentation)Activator.CreateInstance(type);
                        if (!string.IsNullOrEmpty(presentation.StepType))
                        {
                            registered.TryAdd(presentation.StepType, presentation);
                        }
                    }
                    catch (Exception exception)
                    {
                        UnityEngine.Debug.LogException(exception);
                    }
                }

                presentations = registered;
            }

            presentations.TryGetValue(stepType ?? string.Empty, out IGraphToolkitStepPresentation result);
            return result;
        }

        internal static IEnumerable<KeyValuePair<string, string>> CreatableSpecialTypes()
        {
            ForType(null);
            return coreTypes.Concat(presentations.Values.Where(presentation => presentation.AllowsCreation)
                .Select(presentation => new KeyValuePair<string, string>(presentation.StepType, presentation.Label)));
        }

        internal static string LabelFor(IStep step, IGraphToolkitStepPresentation presentation)
        {
            if (presentation != null)
            {
                return presentation.Label;
            }

            string stepType = step.StepMetadata.StepType;
            if (string.IsNullOrEmpty(stepType) || stepType == "default")
            {
                return string.Empty;
            }

            return coreTypes.TryGetValue(stepType, out string label) ? label : $"Unsupported Step ({stepType})";
        }

        internal static bool CanEditConnections(IStep step)
        {
            string stepType = step.StepMetadata.StepType;
            return string.IsNullOrEmpty(stepType)
                || stepType is "default" or "stepGroup" or "parallelExecution"
                || For(step)?.AllowsConnectionEditing == true;
        }
    }
}
