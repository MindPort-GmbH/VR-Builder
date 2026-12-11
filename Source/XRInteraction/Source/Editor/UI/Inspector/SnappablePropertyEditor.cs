using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRBuilder.BasicInteraction.Validation;
using VRBuilder.Core.Editor.Authoring;
using VRBuilder.XRInteraction.Interactors;
using VRBuilder.XRInteraction.Properties;
using VRBuilder.XRInteraction.Editor.Settings;

namespace VRBuilder.XRInteraction.Editor.UI.Inspector
{
    /// <summary>
    /// Custom inspector for <see cref="SnappableProperty"/>, adding a button to create <see cref="VRBuilder.XRInteraction.SnapZone"/>s automatically.
    /// </summary>
    [CustomEditor(typeof(SnappableProperty)), CanEditMultipleObjects]
    internal class SnappablePropertyEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            EditorGUILayout.Space();

            if (GUILayout.Button("Create Snap Zone for this object"))
            {
                foreach (UnityEngine.Object targetObject in serializedObject.targetObjects)
                {
                    if (targetObject is SnappableProperty snappable)
                    {
                        Selection.activeGameObject = new SnapZoneAuthoring().Create(snappable.gameObject,
                            snappable.transform, false, out _);
                    }
                }
            }

            if (GUILayout.Button("Create Snap Zone for objects in the same groups"))
            {
                foreach (UnityEngine.Object targetObject in serializedObject.targetObjects)
                {
                    if (targetObject is SnappableProperty snappable)
                    {
                        Selection.activeGameObject = new SnapZoneAuthoring().Create(snappable.gameObject,
                            snappable.transform, true, out _);
                    }
                }
            }
        }
    }

    /// <summary>Implements XR snap zone creation for the Inspector and authoring tools.</summary>
    public sealed class SnapZoneAuthoring : ISnapZoneAuthoring
    {
        private const string PrefabPath = "Assets/MindPort/VR Builder/Resources/SnapZones/Prefabs";

        /// <inheritdoc />
        public GameObject Create(GameObject source, Transform placement, bool useGroups, out Guid[] acceptedGuids)
        {
            var snappable = source.GetComponent<SnappableProperty>();
            if (snappable == null || snappable.SceneObject == null)
            {
                throw new ArgumentException($"'{source.name}' needs a SnappableProperty and a process scene object.");
            }

            acceptedGuids = useGroups
                ? snappable.SceneObject.Guids.Where(guid => guid != Guid.Empty).Distinct().ToArray()
                : new[] { snappable.SceneObject.Guid };
            if (acceptedGuids.Length == 0)
            {
                throw new ArgumentException($"'{source.name}' has no scene object groups.");
            }

            string cleanName = CleanName(source.name);
            string prefabPath = null;
            Scene previousScene = SceneManager.GetActiveScene();
            bool switchScene = previousScene != source.scene && PrefabStageUtility.GetPrefabStage(source) == null;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Create Snap Zone");
            GameObject blueprint = null;
            GameObject zone = null;
            GameObject snapPoint = null;
            try
            {
                if (switchScene && !SceneManager.SetActiveScene(source.scene))
                {
                    throw new InvalidOperationException("Could not activate the source scene.");
                }

                blueprint = new GameObject(cleanName + "_Highlight");
                CopyPreview(source, blueprint);
                var renderers = blueprint.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    throw new ArgumentException($"'{source.name}' needs a mesh for the snap zone preview.");
                }

                var bounds = renderers[0].bounds;
                SnapZoneSettings settings = SnapZoneSettings.Instance;
                Material highlightMaterial = settings.HighlightMaterial;
                foreach (MeshRenderer renderer in renderers)
                {
                    bounds.Encapsulate(renderer.bounds);
                    Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    renderer.sharedMaterials = Enumerable.Repeat(highlightMaterial, mesh.subMeshCount).ToArray();
                }

                Directory.CreateDirectory(PrefabPath);
                prefabPath = AssetDatabase.GenerateUniqueAssetPath($"{PrefabPath}/{cleanName}_Highlight.prefab");
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(blueprint, prefabPath, out bool saved);
                if (!saved || prefab == null)
                {
                    throw new IOException($"Could not save snap zone preview at '{prefabPath}'.");
                }

                string name = ObjectNames.GetUniqueName(source.scene.GetRootGameObjects().Select(root => root.name).ToArray(),
                    cleanName + "_SnapZone");
                zone = new GameObject(name);
                if (zone.scene != source.scene)
                {
                    SceneManager.MoveGameObjectToScene(zone, source.scene);
                }
                zone.transform.SetPositionAndRotation(placement.position, placement.rotation);
                zone.transform.localScale = source.transform.lossyScale;

                var collider = zone.AddComponent<BoxCollider>();
                collider.center = bounds.center;
                collider.size = bounds.size;
                collider.isTrigger = true;

                var property = zone.AddComponent<SnapZoneProperty>();
                property.IsAlwaysUnlocked = snappable.IsAlwaysUnlocked;
                SnapZone snapZone = property.SnapZone;
                settings.ApplySettings(snapZone);
                snapZone.ShownHighlightObject = prefab;

                snapPoint = new GameObject("SnapPoint");
                snapPoint.transform.SetParent(zone.transform, false);
                snapPoint.AddComponent<SnapZonePreviewDrawer>();
                snapZone.attachTransform = snapPoint.transform;

                var validation = zone.AddComponent<HasGuidValidation>();
                foreach (Guid guid in acceptedGuids)
                {
                    validation.AddGuid(guid);
                }

                Undo.RegisterCreatedObjectUndo(zone, "Create Snap Zone");
                EditorSceneManager.MarkSceneDirty(source.scene);
                Undo.CollapseUndoOperations(undoGroup);
                return zone;
            }
            catch
            {
                Undo.RevertAllDownToGroup(undoGroup);
                if (snapPoint != null)
                {
                    UnityEngine.Object.DestroyImmediate(snapPoint);
                }
                if (zone != null)
                {
                    UnityEngine.Object.DestroyImmediate(zone);
                }
                if (prefabPath != null && AssetDatabase.LoadMainAssetAtPath(prefabPath) != null)
                {
                    AssetDatabase.DeleteAsset(prefabPath);
                }
                throw;
            }
            finally
            {
                if (blueprint != null)
                {
                    UnityEngine.Object.DestroyImmediate(blueprint);
                }
                if (switchScene && SceneManager.GetActiveScene() != previousScene)
                {
                    SceneManager.SetActiveScene(previousScene);
                }
            }
        }

        private static void CopyPreview(GameObject source, GameObject preview)
        {
            Mesh mesh = source.TryGetComponent(out SkinnedMeshRenderer skinnedRenderer) ? skinnedRenderer.sharedMesh : null;
            bool hasMeshRenderer = source.TryGetComponent<MeshRenderer>(out _);
            if (mesh == null && hasMeshRenderer && source.TryGetComponent(out MeshFilter meshFilter))
            {
                mesh = meshFilter.sharedMesh;
            }

            if (mesh != null)
            {
                preview.AddComponent<MeshFilter>().sharedMesh = mesh;
                preview.AddComponent<MeshRenderer>();
                if (!mesh.isReadable && hasMeshRenderer)
                {
                    Debug.LogWarning($"The mesh '{mesh.name}' on '{source.name}' needs Read/Write enabled to show the snap zone highlight in builds.");
                }
            }

            foreach (Transform child in source.transform)
            {
                var previewChild = new GameObject(CleanName(child.name));
                previewChild.transform.SetParent(preview.transform, false);
                previewChild.transform.SetLocalPositionAndRotation(child.localPosition, child.localRotation);
                previewChild.transform.localScale = child.localScale;
                CopyPreview(child.gameObject, previewChild);
            }
        }

        private static string CleanName(string name) =>
            Path.GetInvalidFileNameChars().Aggregate(name, (current, character) => current.Replace(character, '_')).Replace('\\', '_');
    }
}
