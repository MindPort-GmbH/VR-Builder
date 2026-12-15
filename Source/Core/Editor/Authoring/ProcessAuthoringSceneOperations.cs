// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.SceneObjects;
using VRBuilder.Core.Settings;
using UnityEditor.SceneManagement;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Creates a snap zone using the installed interaction implementation.</summary>
    public interface ISnapZoneAuthoring
    {
        /// <summary>Creates a zone and returns the GUIDs it accepts.</summary>
        /// <param name="source">The snappable object for which to create the zone.</param>
        /// <param name="placement">The transform used to position the zone.</param>
        /// <param name="useGroups">Whether to accept members of the source object's groups.</param>
        /// <param name="acceptedGuids">The identifiers accepted by the new zone.</param>
        /// <returns>The created snap zone object.</returns>
        GameObject Create(GameObject source, Transform placement, bool useGroups, out Guid[] acceptedGuids);
    }

    /// <summary>Sets up a teleportation area using the installed interaction implementation.</summary>
    public interface ITeleportationAreaAuthoring
    {
        /// <summary>Configures the target and returns the action performed.</summary>
        /// <param name="target">The scene object to configure.</param>
        /// <param name="applyVrbDefaults">Whether to apply VR Builder's default settings.</param>
        /// <returns>A description of the action performed.</returns>
        string Setup(GameObject target, bool applyVrbDefaults);
    }

    /// <summary>Optional settings shared by the teleportation anchor authoring adapters.</summary>
    public sealed class TeleportationAnchorOptions
    {
        public bool ApplyVrbDefaults { get; set; } = true;
        public bool AddDefaultMarker { get; set; }
        public bool AddSnapVolume { get; set; }
        public bool AddInteractionAffordance { get; set; }
        public bool AddProximityEntry { get; set; }
    }

    /// <summary>Sets up a teleportation anchor using the installed interaction implementation.</summary>
    public interface ITeleportationAnchorAuthoring
    {
        /// <summary>Configures the target and reports newly added helpers.</summary>
        /// <param name="target">The scene object to configure.</param>
        /// <param name="destination">The destination transform, or null to retain the existing destination or use the target.</param>
        /// <param name="options">The requested anchor settings.</param>
        /// <param name="addedHelpers">Descriptions of helpers added during setup.</param>
        /// <returns>A description of the action performed.</returns>
        string Setup(GameObject target, Transform destination, TeleportationAnchorOptions options, out string[] addedHelpers);
    }

    /// <summary>Scene reference edits and the inspector's automatic property setup for authoring transactions.</summary>
    public static class ProcessAuthoringSceneOperations
    {
        /// <summary>Sets up a teleportation anchor and returns its bindable scene reference.</summary>
        /// <param name="target">The object to configure in a loaded, saved scene.</param>
        /// <param name="destination">An optional destination object in the same scene.</param>
        /// <param name="options">The requested settings, or null for defaults.</param>
        /// <returns>Details of the configured anchor, including its target identifier.</returns>
        public static object SetupTeleportationAnchor(GameObject target, GameObject destination, TeleportationAnchorOptions options)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Teleportation anchor setup requires Edit Mode.");
            }

            if (!target || !target.scene.isLoaded || !target.scene.path.StartsWith("Assets/", StringComparison.Ordinal)
                || !AssetDatabase.LoadAssetAtPath<SceneAsset>(target.scene.path) || PrefabStageUtility.GetPrefabStage(target) != null)
            {
                throw new ArgumentException("targetId must identify an object in a loaded, saved scene.");
            }

            if (destination && destination.scene != target.scene)
            {
                throw new ArgumentException("destinationId must identify an object in the same scene as the anchor.");
            }

            Type[] implementations = TypeCache.GetTypesDerivedFrom<ITeleportationAnchorAuthoring>()
                .Where(type => !type.IsAbstract).ToArray();
            if (implementations.Length != 1)
            {
                throw new InvalidOperationException("Teleportation anchor setup requires exactly one installed VR Builder interaction implementation.");
            }

            options = options ?? new TeleportationAnchorOptions();
            var authoring = (ITeleportationAnchorAuthoring)Activator.CreateInstance(implementations[0]);
            string action = authoring.Setup(target, destination ? destination.transform : null, options, out string[] addedHelpers);
            return new
            {
                targetId = target.GetComponent<ProcessSceneObject>().Guid.ToString("D"),
                scenePath = target.scene.path,
                action,
                applyVrbDefaults = options.ApplyVrbDefaults,
                addedHelpers,
            };
        }

        /// <summary>Sets up a teleportation area in a loaded, saved scene.</summary>
        /// <param name="target">The object to configure.</param>
        /// <param name="applyVrbDefaults">Whether to apply VR Builder's default settings.</param>
        /// <returns>Details of the configured area, including its target identifier.</returns>
        public static object SetupTeleportationArea(GameObject target, bool applyVrbDefaults = true)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Teleportation area setup requires Edit Mode.");
            }

            if (target == null || !target.scene.isLoaded || !target.scene.path.StartsWith("Assets/", StringComparison.Ordinal)
                || !AssetDatabase.LoadAssetAtPath<SceneAsset>(target.scene.path) || PrefabStageUtility.GetPrefabStage(target) != null)
            {
                throw new ArgumentException("targetId must identify an object in a loaded, saved scene.");
            }

            Type[] implementations = TypeCache.GetTypesDerivedFrom<ITeleportationAreaAuthoring>()
                .Where(type => !type.IsAbstract).ToArray();
            if (implementations.Length != 1)
            {
                throw new InvalidOperationException("Teleportation area setup requires exactly one installed VR Builder interaction implementation.");
            }

            var authoring = (ITeleportationAreaAuthoring)Activator.CreateInstance(implementations[0]);
            string action = authoring.Setup(target, applyVrbDefaults);
            return new
            {
                targetId = GlobalObjectId.GetGlobalObjectIdSlow(target).ToString(),
                scenePath = target.scene.path,
                action,
                applyVrbDefaults,
            };
        }

        /// <summary>Creates a zone in a loaded scene and returns its bindable VR Builder GUID.</summary>
        /// <param name="source">The snappable object for which to create the zone.</param>
        /// <param name="placement">An optional placement object in the same scene; null uses the source.</param>
        /// <param name="mode">Either "object" or "groups", selecting the accepted objects.</param>
        /// <returns>Details of the zone, including its target identifier and accepted identifiers.</returns>
        public static object CreateSnapZone(GameObject source, GameObject placement, string mode)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Snap zone creation requires Edit Mode.");
            }

            if (source == null || !source.scene.isLoaded || !source.scene.path.StartsWith("Assets/", StringComparison.Ordinal)
                || !source.scene.path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                || !AssetDatabase.LoadAssetAtPath<SceneAsset>(source.scene.path)
                || PrefabStageUtility.GetPrefabStage(source) != null)
            {
                throw new ArgumentException("sourceId must identify an object in a loaded, saved scene.");
            }

            if (placement != null && placement.scene != source.scene)
            {
                throw new ArgumentException("placementTargetId must identify an object in the same scene as sourceId.");
            }

            if (mode != "object" && mode != "groups")
            {
                throw new ArgumentException("mode must be 'object' or 'groups'.");
            }

            Type[] implementations = TypeCache.GetTypesDerivedFrom<ISnapZoneAuthoring>()
                .Where(type => !type.IsAbstract).ToArray();
            if (implementations.Length != 1)
            {
                throw new InvalidOperationException("Snap zone creation requires exactly one installed VR Builder interaction implementation.");
            }

            var authoring = (ISnapZoneAuthoring)Activator.CreateInstance(implementations[0]);
            GameObject zone = authoring.Create(source, placement != null ? placement.transform : source.transform,
                mode == "groups", out Guid[] acceptedGuids);
            return new
            {
                targetId = zone.GetComponent<ProcessSceneObject>().Guid.ToString("D"),
                hierarchyPath = "/" + zone.name,
                scenePath = zone.scene.path,
                mode,
                acceptedGuids,
            };
        }

        /// <summary>Lists matching group definitions with membership counts in loaded scenes.</summary>
        /// <param name="query">A case-insensitive name filter, or null or empty to list all groups.</param>
        /// <returns>The matching group identifiers, names, and loaded-scene member counts.</returns>
        public static object ListGroups(string query)
        {
            var members = LoadedGroupMembers();
            return SceneObjectGroups.Instance.Groups
                .Where(group => string.IsNullOrEmpty(query) || group.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(group => group.Label, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.Guid)
                .Select(group => new { groupId = group.Guid, name = group.Label, memberCount = members.Count(member => member.HasGuid(group.Guid)) })
                .ToArray();
        }

        /// <summary>Creates a group and assigns its initial members in one Undo action.</summary>
        /// <param name="name">An available name for the group.</param>
        /// <param name="targets">The initial scene-object members.</param>
        /// <returns>The new group's identifier, name, and member count.</returns>
        public static object CreateGroup(string name, IEnumerable<GameObject> targets)
        {
            RequireGroupEditMode();
            var settings = SceneObjectGroups.Instance;
            if (string.IsNullOrWhiteSpace(name) || !settings.CanCreateGroup(name))
            {
                throw new ArgumentException("Supply an available group name.");
            }

            var members = GroupMembers(targets);
            Guid id = Guid.NewGuid();
            ChangeGroup("Create Scene Object Group", members, () =>
            {
                if (settings.CreateGroup(name, id) == null)
                {
                    throw new InvalidOperationException("The group could not be created.");
                }

                foreach (var member in members)
                {
                    ChangeMembership(member, id, true);
                }
                settings.Save();
            }, settings);
            return new { groupId = id, name = settings.GetLabel(id), memberCount = members.Length };
        }

        /// <summary>Applies an atomic membership delta to an existing group.</summary>
        /// <param name="groupId">The identifier of the group to update.</param>
        /// <param name="addTargets">Scene objects to add.</param>
        /// <param name="removeTargets">Scene objects to remove.</param>
        /// <returns>The group identifier and member, added, and removed counts.</returns>
        public static object UpdateGroupMembers(Guid groupId, IEnumerable<GameObject> addTargets, IEnumerable<GameObject> removeTargets)
        {
            RequireGroupEditMode();
            RequireGroup(groupId);
            var add = GroupMembers(addTargets);
            var remove = GroupMembers(removeTargets);
            if (add.Length + remove.Length == 0 || add.Intersect(remove).Any())
            {
                throw new ArgumentException("Supply at least one target and do not add and remove the same object.");
            }
            add = add.Where(member => !member.HasGuid(groupId)).ToArray();
            remove = remove.Where(member => member.HasGuid(groupId)).ToArray();
            if (add.Length + remove.Length > 0)
            {
                ChangeGroup("Update Scene Object Group Members", add.Concat(remove), () =>
                {
                    foreach (var member in add) ChangeMembership(member, groupId, true);
                    foreach (var member in remove) ChangeMembership(member, groupId, false);
                });
            }
            return new { groupId, memberCount = LoadedGroupMembers().Count(member => member.HasGuid(groupId)), addedCount = add.Length, removedCount = remove.Length };
        }

        internal static void RequireGroup(Guid groupId)
        {
            if (!SceneObjectGroups.Instance.GroupExists(groupId))
            {
                throw new ArgumentException($"Unknown scene group '{groupId}'. Use scene-group-list.");
            }
        }

        private static void RequireGroupEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Scene group editing requires Edit Mode.");
            }
        }

        private static ProcessSceneObject[] LoadedGroupMembers() =>
            UnityEngine.Object.FindObjectsByType<ProcessSceneObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(member => member.gameObject.scene.IsValid() && member.gameObject.scene.isLoaded).ToArray();

        private static ProcessSceneObject[] GroupMembers(IEnumerable<GameObject> targets) =>
            targets.Select(target =>
            {
                if (target == null || !target.scene.IsValid() || !target.scene.isLoaded || string.IsNullOrEmpty(target.scene.path))
                {
                    throw new ArgumentException("Group targets must belong to loaded, saved scenes.");
                }
                return target.GetComponent<ProcessSceneObject>() ??
                    throw new ArgumentException($"'{target.name}' needs a ProcessSceneObject component.");
            }).Distinct().ToArray();

        private static void ChangeGroup(string label, IEnumerable<ProcessSceneObject> members, Action apply, SceneObjectGroups settings = null)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(label);
            try
            {
                var objects = members.Cast<UnityEngine.Object>();
                if (settings != null) objects = objects.Append(settings);
                Undo.RegisterCompleteObjectUndo(objects.ToArray(), label);
                apply();
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private static void ChangeMembership(ProcessSceneObject member, Guid groupId, bool add)
        {
            if (add) member.AddGuid(groupId);
            else member.RemoveGuid(groupId);
            PrefabUtility.RecordPrefabInstancePropertyModifications(member);
            EditorSceneManager.MarkSceneDirty(member.gameObject.scene);
        }

        /// <summary>Builds an operation that adds missing components for the requested capability when applied.</summary>
        /// <param name="target">The scene object to set up.</param>
        /// <param name="requiredCapability">The capability type the object must support.</param>
        /// <returns>The scene setup operation.</returns>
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
        /// Builds an operation that assigns GameObjects to an existing scene reference when applied.
        /// Apply <see cref="FixIt"/> first if a target lacks a ProcessSceneObject or the required capability.
        /// </summary>
        /// <param name="reference">The scene reference to update.</param>
        /// <param name="targets">The GameObjects to assign to the reference.</param>
        /// <returns>The reversible binding operation.</returns>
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
                        throw new InvalidOperationException("'" + target.name + "' needs '" + capability.Name + "'. Set up the object before binding it.");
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
