using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.AffordanceSystem.State;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using VRBuilder.Core.Utils;
using VRBuilder.Core.Editor.Authoring;
using VRBuilder.XRInteraction.Interactables;
using VRBuilder.XRInteraction.Properties;
using VRBuilder.Core.SceneObjects;

namespace VRBuilder.XRInteraction.Editor.UI.Inspector
{
    [CustomEditor(typeof(TeleportationAnchorVRBuilder)), CanEditMultipleObjects]
    public class TeleportationAnchorVRBuilderEditor : TeleportationAnchorEditor
    {
        internal const string teleportLayerName = "Teleport";
        internal const string anchorPrefabName = "VRBuilderAnchorPrefab";
        internal const string anchorSceneName = "Anchor";
        internal const string srpMaterialPath = "Materials/AnchorMaterialSRP";
        internal const string urpMaterialPath = "Materials/AnchorMaterialURP";
        private const string anchorPlaneObjectName = "Plane";
        internal const string snapVolumePrefabName = "Interactables/VRBuilderTeleportationSnapVolumePrefab";
        internal const string snapVolumeSceneName = "Snap Volume";
        internal const string interactionAffordancePrefabName = "Interactables/VRBuilderTeleportInteractionAffordancePrefab";
        internal const string interactionAffordanceSceneName = "Interaction Affordance";
        internal const string proximityEntryPrefabName = "Interactables/VRBuilderTeleportationAnchorProximityEntryPrefab";
        internal const string proximityEntrySceneName = "Proximity Entry";

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            HandleButtonClick("Configure VR Builder Defaults", ConfigureVRBuilderDefaults);
            HandleButtonClick("Set Default Teleportation Anchor", ConfigureDefaultTeleportationAnchor);
            HandleButtonClick($"Add {snapVolumeSceneName}", CreateSnapVolume);
            HandleButtonClick($"Add {interactionAffordanceSceneName}", CreateInteractionAffordance);
            HandleButtonClick($"Add {proximityEntrySceneName}", ConfigureTeleportationProximityEntry);
        }

        private void HandleButtonClick(string buttonLabel, Action<TeleportationAnchorVRBuilder> action)
        {
            if (GUILayout.Button(buttonLabel))
            {
                foreach (UnityEngine.Object targetObject in serializedObject.targetObjects)
                {
                    if (targetObject is TeleportationAnchorVRBuilder teleportationAnchor)
                    {
                        action(teleportationAnchor);
                    }
                }
            }
        }

        protected virtual void ConfigureVRBuilderDefaults(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            TeleportationAnchorAuthoring.ApplyDefaults(teleportationAnchor, TeleportationAnchorAuthoring.DefaultReticle());

            EditorUtility.SetDirty(teleportationAnchor);
        }

        protected void ConfigureDefaultTeleportationAnchor(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            try
            {
                ConfigureVRBuilderDefaults(teleportationAnchor);
                ConfigureCollider(teleportationAnchor);

                teleportationAnchor.teleportAnchorTransform = CreateVisualEffect(teleportationAnchor).transform;
            }
            catch (Exception e)
            {
                Debug.LogError($"There was an exception of type '{e.GetType()}' when trying to setup {name} as default Teleportation Anchor\n{e.Message}", teleportationAnchor.gameObject);
            }
        }

        protected virtual void CreateSnapVolume(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            CreateChildObject(teleportationAnchor, snapVolumePrefabName, snapVolumeSceneName, (affordancePrefab) =>
            {
                affordancePrefab.GetComponent<XRInteractableSnapVolume>().interactableObject = teleportationAnchor;
            });
        }

        protected virtual void CreateInteractionAffordance(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            CreateChildObject(teleportationAnchor, interactionAffordancePrefabName, interactionAffordanceSceneName, (affordancePrefab) =>
            {
                //TODO fix that state provider if unity adds the new implementation
                #pragma warning disable CS0618 // Type or member is obsolete
                affordancePrefab.GetComponent<XRInteractableAffordanceStateProvider>().interactableSource = teleportationAnchor;
                #pragma warning restore CS0618 // Type or member is obsolete
            });
        }

        protected virtual void ConfigureTeleportationProximityEntry(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            CreateChildObject(teleportationAnchor, proximityEntryPrefabName, proximityEntrySceneName, null);
        }

        private void CreateChildObject(TeleportationAnchorVRBuilder teleportationAnchor, string prefabName, string sceneName, Action<GameObject> additionalSetup)
        {
            try
            {
                teleportationAnchor.gameObject.RemoveChildWithNameImmediate(sceneName);

                GameObject affordancePrefab = TeleportationAnchorAuthoring.AddHelper(teleportationAnchor,
                    TeleportationAnchorAuthoring.RequireResource<GameObject>(prefabName), sceneName);

                additionalSetup?.Invoke(affordancePrefab);
            }
            catch (Exception e)
            {
                Debug.LogError($"There was an exception of type '{e.GetType()}' when trying to setup {name} with {sceneName} \n{e.Message}", teleportationAnchor.gameObject);
            }
        }

        private GameObject CreateVisualEffect(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            teleportationAnchor.gameObject.RemoveChildWithNameImmediate(anchorSceneName);

            GameObject anchorPrefab = TeleportationAnchorAuthoring.AddHelper(teleportationAnchor,
                TeleportationAnchorAuthoring.RequireResource<GameObject>(anchorPrefabName), anchorSceneName);

            for (int i = 0; i < anchorPrefab.transform.childCount; i++)
            {
                MeshRenderer meshRenderer = anchorPrefab.transform.GetChild(i).GetComponent<MeshRenderer>();

                if (meshRenderer != null && meshRenderer.gameObject.name == anchorPlaneObjectName)
                {
                    meshRenderer.sharedMaterial = GraphicsSettings.currentRenderPipeline ? Resources.Load<Material>(urpMaterialPath) : Resources.Load<Material>(srpMaterialPath);
                }
            }

            Transform anchorTransform = teleportationAnchor.transform;
            anchorPrefab.transform.SetPositionAndRotation((anchorTransform.position + (Vector3.up * 0.01f)), anchorTransform.rotation);

            return anchorPrefab;
        }

        private void ConfigureCollider(TeleportationAnchorVRBuilder teleportationAnchor)
        {
            BoxCollider anchorCollider = teleportationAnchor.GetComponent<BoxCollider>();

            if (anchorCollider == null)
            {
                anchorCollider = teleportationAnchor.gameObject.AddComponent<BoxCollider>();
            }

            TeleportationAnchorAuthoring.ConfigureCollider(anchorCollider);
        }
    }

    /// <summary>Sets up a VR Builder anchor and its optional scene helpers.</summary>
    public sealed class TeleportationAnchorAuthoring : ITeleportationAnchorAuthoring
    {
        private const string UndoName = "Set Up VR Builder Teleportation Anchor";
        private const string TeleportLayer = TeleportationAnchorVRBuilderEditor.teleportLayerName;
        private const BaseTeleportationInteractable.TeleportTrigger DefaultTrigger =
            BaseTeleportationInteractable.TeleportTrigger.OnSelectExited;

        /// <inheritdoc />
        public string Setup(GameObject target, Transform destination, TeleportationAnchorOptions options, out string[] addedHelpers)
        {
            BaseTeleportationInteractable[] interactables = target.GetComponents<BaseTeleportationInteractable>();
            BaseTeleportationInteractable existing = interactables.Length == 1 ? interactables[0] : null;
            if (interactables.Length > 1 || (existing && existing.GetType() != typeof(TeleportationAnchor)
                && !(existing is TeleportationAnchorVRBuilder)))
            {
                throw new ArgumentException("The target has a conflicting teleportation component.");
            }

            var original = existing as TeleportationAnchor;
            bool replacing = original && !(original is TeleportationAnchorVRBuilder);
            var reticle = options.ApplyVrbDefaults ? DefaultReticle() : null;
            var marker = options.AddDefaultMarker ? PlanMarker(target) : null;
            var volume = options.AddSnapVolume ? PlanHelper<XRInteractableSnapVolume>(target,
                TeleportationAnchorVRBuilderEditor.snapVolumeSceneName, TeleportationAnchorVRBuilderEditor.snapVolumePrefabName) : null;
#pragma warning disable CS0618
            var affordance = options.AddInteractionAffordance ? PlanHelper<XRInteractableAffordanceStateProvider>(target,
                TeleportationAnchorVRBuilderEditor.interactionAffordanceSceneName, TeleportationAnchorVRBuilderEditor.interactionAffordancePrefabName) : null;
#pragma warning restore CS0618
            var proximity = options.AddProximityEntry ? PlanHelper<TeleportationAnchorProximityEntry>(target,
                TeleportationAnchorVRBuilderEditor.proximityEntrySceneName, TeleportationAnchorVRBuilderEditor.proximityEntryPrefabName) : null;
            XRInteractableSnapVolume[] existingVolumes = replacing
                ? target.GetComponentsInChildren<XRInteractableSnapVolume>(true).Where(item => item.interactableObject == original).ToArray()
                : Array.Empty<XRInteractableSnapVolume>();
#pragma warning disable CS0618
            XRInteractableAffordanceStateProvider[] existingAffordances = replacing
                ? target.GetComponentsInChildren<XRInteractableAffordanceStateProvider>(true).Where(item => item.interactableSource == original).ToArray()
                : Array.Empty<XRInteractableAffordanceStateProvider>();
#pragma warning restore CS0618
            Material markerMaterial = marker ? RequireResource<Material>(GraphicsSettings.currentRenderPipeline
                ? TeleportationAnchorVRBuilderEditor.urpMaterialPath : TeleportationAnchorVRBuilderEditor.srpMaterialPath) : null;
            Collider[] colliders = original ? original.colliders.Where(collider => collider).ToArray() : Array.Empty<Collider>();
            if (colliders.Length == 0)
            {
                colliders = target.GetComponents<Collider>();
            }

            bool needsBox = !target.GetComponent<BoxCollider>() && !target.GetComponent<TeleportationProperty>();
            bool needsProperty = !target.GetComponent<TeleportationProperty>();
            bool defaultsChanged = options.ApplyVrbDefaults && (!original || !HasDefaults(original, reticle));
            bool destinationChanged = original && (!original.teleportAnchorTransform || (destination && destination != original.teleportAnchorTransform));
            if (original && !replacing && !needsBox && !needsProperty && !defaultsChanged && !destinationChanged
                && original.colliders.SequenceEqual(colliders) && !marker && !volume && !affordance && !proximity)
            {
                addedHelpers = Array.Empty<string>();
                return "unchanged";
            }

            var added = new List<string>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                var anchor = original as TeleportationAnchorVRBuilder;
                if (!anchor)
                {
                    anchor = Undo.AddComponent<TeleportationAnchorVRBuilder>(target);
                    if (!anchor)
                    {
                        throw new InvalidOperationException("Could not add the VR Builder teleportation anchor.");
                    }
                }

                Undo.RecordObjects(new UnityEngine.Object[] { anchor, target }, UndoName);
                if (replacing)
                {
                    EditorUtility.CopySerializedManagedFieldsOnly(original, anchor);
                    anchor.enabled = original.enabled;
                    Undo.DestroyObjectImmediate(original);
                    if (original)
                    {
                        throw new InvalidOperationException("Could not remove the existing XRI teleportation anchor.");
                    }
                }

                if (needsBox)
                {
                    BoxCollider box = Undo.AddComponent<BoxCollider>(target);
                    Undo.RecordObject(box, UndoName);
                    ConfigureCollider(box);
                }

                anchor.colliders.Clear();
                anchor.colliders.AddRange(colliders.Length == 0 ? target.GetComponents<Collider>() : colliders);
                if (options.ApplyVrbDefaults)
                {
                    ApplyDefaults(anchor, reticle);
                }

                if (needsProperty && !Undo.AddComponent<TeleportationProperty>(target))
                {
                    throw new InvalidOperationException("Could not add the VR Builder teleportation property.");
                }

                if (marker)
                {
                    GameObject visual = AddHelper(anchor, marker, TeleportationAnchorVRBuilderEditor.anchorSceneName);
                    added.Add(visual.name);
                    Undo.RecordObject(visual.transform, UndoName);
                    visual.transform.localPosition = Vector3.up * 0.01f;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(visual.transform);
                    MeshRenderer plane = visual.transform.Find("Plane").GetComponent<MeshRenderer>();
                    Undo.RecordObject(plane, UndoName);
                    plane.sharedMaterial = markerMaterial;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(plane);
                }

                anchor.teleportAnchorTransform = destination ? destination :
                    anchor.teleportAnchorTransform ? anchor.teleportAnchorTransform : target.transform;
                if (volume)
                {
                    GameObject child = AddHelper(anchor, volume, TeleportationAnchorVRBuilderEditor.snapVolumeSceneName);
                    added.Add(child.name);
                    existingVolumes = existingVolumes.Append(child.GetComponent<XRInteractableSnapVolume>()).ToArray();
                }

                foreach (XRInteractableSnapVolume component in existingVolumes)
                {
                    Undo.RecordObject(component, UndoName);
                    component.interactableObject = anchor;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                }

                if (affordance)
                {
                    GameObject child = AddHelper(anchor, affordance, TeleportationAnchorVRBuilderEditor.interactionAffordanceSceneName);
                    added.Add(child.name);
#pragma warning disable CS0618
                    existingAffordances = existingAffordances.Append(child.GetComponent<XRInteractableAffordanceStateProvider>()).ToArray();
#pragma warning restore CS0618
                }

#pragma warning disable CS0618
                foreach (XRInteractableAffordanceStateProvider component in existingAffordances)
                {
                    Undo.RecordObject(component, UndoName);
                    component.interactableSource = anchor;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                }
#pragma warning restore CS0618

                if (proximity)
                {
                    added.Add(AddHelper(anchor, proximity, TeleportationAnchorVRBuilderEditor.proximityEntrySceneName).name);
                }

                _ = target.GetComponent<ProcessSceneObject>().Guid;
                PrefabUtility.RecordPrefabInstancePropertyModifications(anchor);
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                EditorSceneManager.MarkSceneDirty(target.scene);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                addedHelpers = added.ToArray();
                return replacing ? "replaced" : original ? "updated" : "added";
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        internal static GameObject DefaultReticle()
        {
            if (LayerMask.NameToLayer(TeleportLayer) < 0 || InteractionLayerMask.NameToLayer(TeleportLayer) < 0)
            {
                throw new InvalidOperationException("VR Builder defaults require the Teleport physics and interaction layers.");
            }

            return RequireResource<GameObject>("TeleportReticle");
        }

        private static bool HasDefaults(TeleportationAnchor anchor, GameObject reticle) =>
            anchor.gameObject.layer == LayerMask.NameToLayer(TeleportLayer) &&
            anchor.interactionLayers.value == 1 << InteractionLayerMask.NameToLayer(TeleportLayer) &&
            anchor.teleportTrigger == DefaultTrigger && anchor.customReticle == reticle;

        internal static void ApplyDefaults(TeleportationAnchorVRBuilder anchor, GameObject reticle)
        {
            anchor.ConfigureLayers(TeleportLayer, TeleportLayer);
            anchor.teleportTrigger = DefaultTrigger;
            anchor.customReticle = reticle;
        }

        internal static void ConfigureCollider(BoxCollider box)
        {
            box.center = new Vector3(0f, 0.02f, 0f);
            box.size = new Vector3(1f, 0.01f, 1f);
        }

        private static GameObject PlanMarker(GameObject target)
        {
            Transform existing = target.transform.Find(TeleportationAnchorVRBuilderEditor.anchorSceneName);
            GameObject prefab = existing ? existing.gameObject : RequireResource<GameObject>(TeleportationAnchorVRBuilderEditor.anchorPrefabName);
            Transform plane = prefab.transform.Find("Plane");
            if (!plane || !plane.GetComponent<MeshRenderer>())
            {
                throw new InvalidOperationException("The anchor marker must contain a Plane with a MeshRenderer.");
            }

            return existing ? null : prefab;
        }

        private static GameObject PlanHelper<T>(GameObject target, string name, string resource) where T : Component
        {
            Transform existing = target.transform.Cast<Transform>().FirstOrDefault(child => child.GetComponent<T>());
            if (existing)
            {
                return null;
            }

            GameObject prefab = RequireResource<GameObject>(resource);
            if (target.transform.Find(name) || !prefab.GetComponent<T>())
            {
                throw new InvalidOperationException($"Cannot add {name}. Check the existing child and its VR Builder prefab.");
            }

            return prefab;
        }

        internal static T RequireResource<T>(string resource) where T : UnityEngine.Object
        {
            T asset = Resources.Load<T>(resource);
            return asset ? asset : throw new InvalidOperationException($"Missing VR Builder resource '{resource}'.");
        }

        internal static GameObject AddHelper(TeleportationAnchorVRBuilder anchor, GameObject prefab, string name)
        {
            var child = (GameObject)PrefabUtility.InstantiatePrefab(prefab, anchor.transform);
            if (!child)
            {
                throw new InvalidOperationException($"Could not instantiate {name}.");
            }

            Undo.RegisterCreatedObjectUndo(child, UndoName);
            Undo.RecordObject(child, UndoName);
            Undo.RecordObject(child.transform, UndoName);
            child.name = name;
            child.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            child.SetLayer<Transform>(anchor.gameObject.layer, true);
            PrefabUtility.RecordPrefabInstancePropertyModifications(child);
            PrefabUtility.RecordPrefabInstancePropertyModifications(child.transform);
            return child;
        }
    }
}
