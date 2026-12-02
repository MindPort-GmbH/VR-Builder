// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.SceneObjects;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Scene reference edits and the inspector's automatic property setup for authoring transactions.</summary>
    public static class ProcessAuthoringSceneOperations
    {
        /// <summary>Adds the required scene property through the existing Fix It setup logic.</summary>
        public static ProcessAuthoringOperation FixIt(GameObject target, Type requiredCapability)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (requiredCapability == null)
            {
                throw new ArgumentNullException(nameof(requiredCapability));
            }

            return ProcessAuthoringOperation.Scene("Set up " + target.name + " for " + requiredCapability.Name, () =>
            {
                RequireSceneObject(target);
                bool plainReference = requiredCapability == typeof(ISceneObject);
                if (!plainReference && !SceneObjectExtensions.CanAutomaticSetup(requiredCapability))
                {
                    throw new InvalidOperationException("No unambiguous implementation exists for '" + requiredCapability.FullName + "'. Specify a concrete supported capability.");
                }

                Component[] original = target.GetComponents<Component>();
                Undo.RegisterCompleteObjectUndo(original.Where(component => component != null).Cast<UnityEngine.Object>().ToArray(),
                    "VR Builder automatic setup");
                try
                {
                    if (target.GetComponent<ProcessSceneObject>() == null)
                    {
                        target.AddComponent<ProcessSceneObject>();
                    }

                    if (!plainReference && target.GetComponent(requiredCapability) == null
                        && !SceneObjectExtensions.SceneObjectAutomaticSetup(target, requiredCapability))
                    {
                        throw new InvalidOperationException("Automatic setup failed for '" + requiredCapability.FullName + "'.");
                    }
                }
                finally
                {
                    // Setup also adds RequireComponent dependencies. Record every new component, even on failure.
                    foreach (Component component in target.GetComponents<Component>().Except(original))
                    {
                        Undo.RegisterCreatedObjectUndo(component, "VR Builder automatic setup");
                    }
                }
            });
        }

        /// <summary>
        /// Binds an existing scene reference to scene GameObjects. Add a Fix It operation first when
        /// a target needs its ProcessSceneObject or capability component.
        /// </summary>
        public static ProcessAuthoringOperation Bind(ProcessSceneReferenceBase reference, IEnumerable<GameObject> targets)
        {
            if (reference == null)
            {
                throw new ArgumentNullException(nameof(reference));
            }

            GameObject[] objects = targets?.ToArray() ?? throw new ArgumentNullException(nameof(targets));
            if (!reference.AllowMultipleValues && objects.Length > 1)
            {
                throw new ArgumentException("This parameter accepts a single scene object.", nameof(targets));
            }

            var history = new Stack<Guid[]>();
            return new ProcessAuthoringOperation("Bind scene reference", () =>
            {
                history.Push(reference.Guids.ToArray());
                Type capability = reference.GetReferenceType();
                var ids = new List<Guid>();
                foreach (GameObject target in objects)
                {
                    RequireSceneObject(target);
                    ProcessSceneObject sceneObject = target.GetComponent<ProcessSceneObject>();
                    if (sceneObject == null || !capability.IsInstanceOfType(sceneObject) && target.GetComponent(capability) == null)
                    {
                        throw new InvalidOperationException("'" + target.name + "' needs '" + capability.Name + "'. Apply Fix It before binding.");
                    }

                    ids.Add(sceneObject.Guid);
                }

                reference.ResetGuids(ids.Distinct());
            }, () =>
            {
                if (history.Count > 0)
                {
                    reference.ResetGuids(history.Pop());
                }
            });
        }

        private static void RequireSceneObject(GameObject target)
        {
            if (target == null || !target.scene.IsValid() || EditorUtility.IsPersistent(target))
            {
                throw new ArgumentException("Select an existing GameObject in a loaded scene.", nameof(target));
            }
        }
    }
}
