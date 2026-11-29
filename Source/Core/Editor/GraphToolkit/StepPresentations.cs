using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    internal static class StepPresentations
    {
        private static IReadOnlyDictionary<string, IGraphToolkitStepPresentation> presentations;

        internal static IGraphToolkitStepPresentation For(IStep step)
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

            presentations.TryGetValue(step.StepMetadata.StepType ?? string.Empty, out IGraphToolkitStepPresentation result);
            return result;
        }

        internal static string LabelFor(IStep step, IGraphToolkitStepPresentation presentation)
        {
            if (presentation != null)
            {
                return presentation.Label;
            }

            string stepType = step.StepMetadata.StepType;
            switch (stepType)
            {
                case null:
                case "":
                case "default":
                    return string.Empty;
                case "stepGroup":
                    return "Step Group";
                case "parallelExecution":
                    return "Parallel Execution";
                case "endChapter":
                    return "End Chapter";
                default:
                    return $"Unsupported Step ({stepType})";
            }
        }

        internal static bool CanEditConnections(IStep step)
        {
            string stepType = step.StepMetadata.StepType;
            return string.IsNullOrEmpty(stepType) || stepType == "default" || For(step)?.AllowsConnectionEditing == true;
        }
    }
}
