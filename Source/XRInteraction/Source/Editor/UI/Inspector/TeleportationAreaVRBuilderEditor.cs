using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using VRBuilder.Core.Editor.Authoring;
using VRBuilder.XRInteraction.Interactables;

namespace VRBuilder.XRInteraction.Editor.UI.Inspector
{
    [CustomEditor(typeof(TeleportationAreaVRBuilder)), CanEditMultipleObjects]
    public class TeleportationAreaVRBuilderEditor : TeleportationAreaEditor
    {
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            if (GUILayout.Button("Configure VR Builder Defaults"))
            {
                foreach (UnityEngine.Object targetObject in serializedObject.targetObjects)
                {
                    if (targetObject is TeleportationAreaVRBuilder teleportationArea)
                    {
                        ConfigureVRBuilderDefaults(teleportationArea);
                    }
                }
            }
        }

        protected virtual void ConfigureVRBuilderDefaults(TeleportationAreaVRBuilder teleportationArea)
        {
            TeleportationAreaAuthoring.ConfigureDefaults(teleportationArea);
        }
    }

    /// <summary>Shared setup for the Inspector and scene authoring tools.</summary>
    public sealed class TeleportationAreaAuthoring : ITeleportationAreaAuthoring
    {
        private const string TeleportLayer = "Teleport";
        private const string UndoName = "Set Up VR Builder Teleportation Area";
        private const BaseTeleportationInteractable.TeleportTrigger DefaultTrigger =
            BaseTeleportationInteractable.TeleportTrigger.OnSelectExited;

        /// <inheritdoc />
        public string Setup(GameObject target, bool applyVrbDefaults)
        {
            BaseTeleportationInteractable[] interactables = target.GetComponents<BaseTeleportationInteractable>();
            BaseTeleportationInteractable existing = interactables.Length == 1 ? interactables[0] : null;
            if (interactables.Length > 1 || (existing != null && existing.GetType() != typeof(TeleportationArea)
                && !(existing is TeleportationAreaVRBuilder)))
            {
                throw new ArgumentException("The target has a conflicting teleportation component.");
            }

            Collider[] colliders = target.GetComponents<Collider>();
            if (colliders.Length == 0 && (existing == null || !existing.colliders.Exists(collider => collider != null)))
            {
                throw new ArgumentException("Add a collider to the target or assign one to its teleportation area.");
            }

            GameObject reticle = applyVrbDefaults ? GetDefaultReticle() : null;
            if (existing is TeleportationAreaVRBuilder configured)
            {
                return applyVrbDefaults && ApplyDefaults(configured, reticle) ? "updated" : "unchanged";
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                bool replacing = existing != null;
                var area = Undo.AddComponent<TeleportationAreaVRBuilder>(target);
                if (!area)
                {
                    throw new InvalidOperationException("Could not add the VR Builder teleportation area.");
                }

                Undo.RecordObject(area, UndoName);
                if (replacing)
                {
                    EditorUtility.CopySerializedManagedFieldsOnly(existing, area);
                    area.enabled = existing.enabled;
                    Undo.DestroyObjectImmediate(existing);
                    if (existing != null)
                    {
                        throw new InvalidOperationException("Could not remove the existing XRI teleportation area.");
                    }
                }

                if (area.colliders.Count == 0)
                {
                    area.colliders.AddRange(colliders);
                }

                if (applyVrbDefaults)
                {
                    ApplyDefaults(area, reticle);
                }

                PrefabUtility.RecordPrefabInstancePropertyModifications(area);
                EditorSceneManager.MarkSceneDirty(target.scene);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                return replacing ? "replaced" : "added";
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        internal static void ConfigureDefaults(TeleportationAreaVRBuilder area)
        {
            ApplyDefaults(area, GetDefaultReticle());
        }

        private static GameObject GetDefaultReticle()
        {
            GameObject reticle = Resources.Load<GameObject>("TeleportReticle");
            if (LayerMask.NameToLayer(TeleportLayer) < 0 || InteractionLayerMask.NameToLayer(TeleportLayer) < 0 || !reticle)
            {
                throw new InvalidOperationException("VR Builder defaults require the Teleport physics and interaction layers and the TeleportReticle resource.");
            }

            return reticle;
        }

        private static bool ApplyDefaults(TeleportationAreaVRBuilder area, GameObject reticle)
        {
            int interactionMask = 1 << InteractionLayerMask.NameToLayer(TeleportLayer);
            if (area.gameObject.layer == LayerMask.NameToLayer(TeleportLayer) &&
                area.interactionLayers.value == interactionMask && area.teleportTrigger == DefaultTrigger && area.customReticle == reticle)
            {
                return false;
            }

            Undo.RecordObjects(new UnityEngine.Object[] { area, area.gameObject }, UndoName);
            area.ConfigureLayers(TeleportLayer, TeleportLayer);
            area.teleportTrigger = DefaultTrigger;
            area.customReticle = reticle;
            PrefabUtility.RecordPrefabInstancePropertyModifications(area);
            PrefabUtility.RecordPrefabInstancePropertyModifications(area.gameObject);
            if (area.gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(area.gameObject.scene);
            }
            else
            {
                EditorUtility.SetDirty(area);
                EditorUtility.SetDirty(area.gameObject);
            }
            return true;
        }
    }
}
