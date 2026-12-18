using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRBuilder.BasicInteraction.Interaction;
using VRBuilder.BasicInteraction.Properties;
using VRBuilder.BasicInteraction.Validation;

namespace VRBuilder.XRInteraction.Interactors
{
    /// <summary>
    /// Interactor used for holding interactables via a socket.  This component is not designed to be attached to a controller
    /// (thus does not derive from XRBaseControllerInteractor) and instead will always attempt to select an interactable that it is
    /// hovering (though will not perform exclusive selection of that interactable).
    /// </summary>
    /// <remarks>
    /// Adds the functionality to force the selection and unselection of specific interactables.
    /// It also adds a highlighter to emphasize the position of the socket.
    /// </remarks>
    public partial class SnapZone : XRSocketInteractor, ISnapZone
    {
        /// <summary>
        /// Gets or sets whether <see cref="ShownHighlightObject"/> is shown or not.
        /// </summary>
        public bool ShowHighlightObject { get; set; }

        [Header("VR Builder Snap Zone Settings")]

        [Header("Snap Settings")]
        [SerializeField]
        [Tooltip("When enabled, always snap using the interactable root instead of the XRI default which is using a configured Attach Transform first.")]
        private bool ignoreInteractableAttachTransform;

        /// <summary>
        /// Gets whether interactables use their root transform when snapping to this snap zone.
        /// </summary>
        public bool IgnoreInteractableAttachTransform => ignoreInteractableAttachTransform;

        [Header("Highlight Settings")]
        [SerializeField]
        private GameObject shownHighlightObject = null;

        /// <inheritdoc />
        public bool IsEmpty => SnappedObject == null;

        /// <inheritdoc />
        public ISnappableProperty SnappedObject => hasSelection ? interactablesSelected[0].transform.GetComponent<ISnappableProperty>() : null;

        /// <inheritdoc />
        public Transform Anchor => attachTransform;

        /// <summary>
        /// The 'GameObject' whose mesh is drawn to emphasize the position of the snap zone.
        /// If none is supplied, no highlight object is shown.
        /// </summary>
        public GameObject ShownHighlightObject
        {
            get => shownHighlightObject;
            set
            {
                shownHighlightObject = value;
                UpdateHighlightMeshFilterCache();
            }
        }

        /// <summary>
        /// Shows the highlight
        /// </summary>
        public bool ShowHighlightInEditor = true;

        [SerializeField]
        [Tooltip("The material used for drawing the mesh.")]
        private Material highlightMeshMaterial;

        /// <summary>
        /// The material used for drawing the mesh of the <see cref="ShownHighlightObject"/>.
        /// </summary>
        public Material HighlightMeshMaterial
        {
            get
            {
                if (highlightMeshMaterial == null)
                {
                    Debug.LogWarning($"No highlight material set for snap zone on {gameObject.name}. Assign the material in the inspector or through Project Settings > Snap Zones.");
                    highlightMeshMaterial = CreateFallbackMaterial();
                }

                return highlightMeshMaterial;
            }
            set => highlightMeshMaterial = value;
        }

        [SerializeField]
        [Tooltip("Will be used when a valid object hovers the SnapZone")]
        private Material validationMaterial;

        /// <summary>
        /// The material used for drawing when an <see cref="InteractableObject"/> is hovering this <see cref="SnapZone"/>.
        /// </summary>
        public Material ValidationMaterial
        {
            get
            {
                if (validationMaterial == null)
                {
                    Debug.LogWarning($"No validation material set for snap zone on {gameObject.name}. Assign the material in the inspector or through Project Settings > Snap Zones.");
                    validationMaterial = CreateFallbackMaterial();
                }

                return validationMaterial;
            }
            set => validationMaterial = value;
        }

        [SerializeField]
        [Tooltip("Will be used when an invalid object hovers the SnapZone")]
        private Material invalidMaterial;

        /// <summary>
        /// The material used for drawing when an invalid <see cref="InteractableObject"/> is hovering this <see cref="SnapZone"/>.
        /// </summary>
        public Material InvalidMaterial
        {
            get
            {
                if (invalidMaterial == null)
                {
                    Debug.LogWarning($"No invalid material set for snap zone on {gameObject.name}. Assign the material in the inspector or through Project Settings > Snap Zones.");
                    invalidMaterial = CreateFallbackMaterial();
                }

                return invalidMaterial;
            }
            set => invalidMaterial = value;
        }

        /// <summary>
        /// Forces the socket interactor to unselect the given target, if it is not null.
        /// </summary>
        protected UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable ForceUnselectInteractable { get; set; }

        /// <summary>
        /// Forces the socket interactor to select the given target, if it is not null.
        /// </summary>
        protected UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable ForceSelectInteractable { get; set; }

        /// <summary>
        /// True when an object is about to be snapped to the snapzone.
        /// </summary>
        public bool IsSnapping => ForceSelectInteractable != null;

        /// <summary>
        /// True when an object is about to be unsnapped from the snapzone.
        /// </summary>
        public bool IsUnsnapping => ForceUnselectInteractable != null;

        [SerializeField]
        [Tooltip("The preview mesh used for this SnapZone.")]
        private Mesh previewMesh;

        /// <summary>
        /// Returns the preview mesh used for this SnapZone.
        /// </summary>
        public Mesh PreviewMesh
        {
            get
            {
                if (previewMesh == null && shownHighlightObject != null)
                {
                    UpdateHighlightMeshFilterCache();
                }

                return previewMesh;
            }

            set => previewMesh = value;
        }

        private Transform initialParent;
        private Material activeMaterial;
        private Vector3 tmpCenterOfMass;
        private List<Validator> validators = new List<Validator>();
        private readonly List<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable> snapZoneHoverTargets = new List<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();

        protected override void Awake()
        {
            base.Awake();

            validators = GetComponents<Validator>().ToList();

            if (GetComponentsInChildren<Collider>()?.Any(foundCollider => foundCollider.isTrigger) == false)
            {
                Debug.LogError($"The Snap Zone '{name}' does not have any trigger collider. "
                    + "Make sure you have at least one collider with the property `Is Trigger` enabled.", gameObject);
            }

            ShowHighlightObject = ShownHighlightObject != null;

            activeMaterial = HighlightMeshMaterial;

            if (ShownHighlightObject != null)
            {
                Mesh mesh = ShownHighlightObject.GetComponentInChildren<MeshFilter>()?.sharedMesh;

                if (mesh != null && mesh.isReadable == false)
                {
                    Debug.LogWarning($"The mesh <i>{mesh.name}</i> on <i>{ShownHighlightObject.name}</i> is not set readable. In builds, the mesh will not be visible in the snap zone highlight. Please enable <b>Read/Write</b> in the mesh import settings.");
                }

                UpdateHighlightMeshFilterCache();
            }
        }

        internal void AddHoveredInteractable(UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable interactable)
        {
            if (interactable != null)
            {
                if (snapZoneHoverTargets.Contains(interactable) == false)
                {
                    snapZoneHoverTargets.Add(interactable);
                }
            }
        }

        internal void RemoveHoveredInteractable(UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable interactable)
        {
            snapZoneHoverTargets.Remove(interactable);
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            snapZoneHoverTargets.Clear();

            selectEntered.AddListener(OnAttach);
            selectExited.AddListener(OnDetach);
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            snapZoneHoverTargets.Clear();

            selectEntered.RemoveListener(OnAttach);
            selectExited.RemoveListener(OnDetach);
        }

        private void OnAttach(SelectEnterEventArgs arguments)
        {
            UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable = arguments.interactableObject;

            if (interactable != null)
            {
                Rigidbody rigid = interactable.transform.gameObject.GetComponent<Rigidbody>();
                tmpCenterOfMass = rigid.centerOfMass;
                rigid.centerOfMass = Vector3.zero;
            }
        }

        private void OnDetach(SelectExitEventArgs arguments)
        {
            UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable = arguments.interactableObject;

            if (interactable != null)
            {
                Rigidbody rigid = interactable.transform.gameObject.GetComponent<Rigidbody>();
                rigid.centerOfMass = tmpCenterOfMass;
            }
        }

        private void DetachParent()
        {
            initialParent = transform.parent;

            if (initialParent != null)
            {
                transform.SetParent(null);
            }
        }

        private void AttachParent()
        {
            if (initialParent != null)
            {
                transform.SetParent(initialParent);
                initialParent = null;
            }
        }

        private void OnDrawGizmos()
        {
            Gizmos.DrawIcon(transform.position, "Import", false);
        }

        protected virtual void Update()
        {
            if (socketActive && hasSelection == false)
            {
                DrawHighlightMesh();
            }
        }

        /// <summary>
        /// Updates the <see cref="previewMesh"/> property using the current <see cref="ShownHighlightObject"/>.
        /// </summary>
        internal virtual void UpdateHighlightMeshFilterCache()
        {
            if (ShownHighlightObject == null)
            {
                previewMesh = null;
                return;
            }

            Vector3 savedPosition = ShownHighlightObject.transform.position;
            Quaternion savedRotation = ShownHighlightObject.transform.rotation;

            if (ShownHighlightObject.scene.name != null)
            {
                ShownHighlightObject.transform.position = Vector3.zero;
                ShownHighlightObject.transform.rotation = Quaternion.identity;
            }

            List<CombineInstance> meshes = new List<CombineInstance>();

            foreach (SkinnedMeshRenderer skinnedMeshRenderer in ShownHighlightObject.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skinnedMeshRenderer.sharedMesh == null)
                {
                    continue;
                }

                for (int i = 0; i < skinnedMeshRenderer.sharedMesh.subMeshCount; i++)
                {
                    CombineInstance combineInstance = new CombineInstance
                    {
                        mesh = skinnedMeshRenderer.sharedMesh,
                        subMeshIndex = i,
                        transform = skinnedMeshRenderer.transform.localToWorldMatrix
                    };

                    meshes.Add(combineInstance);
                }
            }

            foreach (MeshFilter meshFilter in ShownHighlightObject.GetComponentsInChildren<MeshFilter>())
            {
                if (meshFilter.sharedMesh == null)
                {
                    continue;
                }

                for (int i = 0; i < meshFilter.sharedMesh.subMeshCount; i++)
                {
                    CombineInstance combineInstance = new CombineInstance
                    {
                        subMeshIndex = i,
                        mesh = meshFilter.sharedMesh,
                        transform = meshFilter.transform.localToWorldMatrix
                    };

                    meshes.Add(combineInstance);
                }
            }

            if (meshes.Count != 0)
            {
                CreatePreviewMesh(meshes);
            }
            else
            {
                Debug.LogErrorFormat(ShownHighlightObject, "Shown Highlight Object '{0}' has no MeshFilter. It cannot be drawn.", ShownHighlightObject);
            }

            if (ShownHighlightObject.scene.name != null)
            {
                ShownHighlightObject.transform.position = savedPosition;
                ShownHighlightObject.transform.rotation = savedRotation;
            }
        }

        private void CreatePreviewMesh(List<CombineInstance> meshes)
        {
            previewMesh = new Mesh();
            int totalVertices = 0;

            for (int i = 0; i < meshes.Count; ++i)
            {
                totalVertices += meshes[i].mesh.vertexCount;
            }

            // If the total vertices of the combined mesh would be above the maximum,
            // change the index format of the preview mesh to int32 to avoid errors.
            if (totalVertices > UInt16.MaxValue - 1)
            {
                previewMesh.indexFormat = IndexFormat.UInt32;
            }

            previewMesh.CombineMeshes(meshes.ToArray());
            previewMesh.UploadMeshData(true);
        }

        /// <summary>
        /// This method is called by the interaction manager to update the interactor.
        /// Please see the interaction manager documentation for more details on update order.
        /// </summary>
        public override void ProcessInteractor(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            if (updatePhase != XRInteractionUpdateOrder.UpdatePhase.Dynamic)
            {
                base.ProcessInteractor(updatePhase);
            }

            if (socketActive)
            {
                snapZoneHoverTargets.RemoveAll(target => target == null || target.enabled == false);

                CheckForReleasedHoverTargets();

                ShowHighlight();
            }
        }

        private void CheckForReleasedHoverTargets()
        {
            if (hasSelection)
            {
                return;
            }

            foreach (UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable target in snapZoneHoverTargets)
            {
                if (interactablesHovered.Contains(target) || target.isSelected)
                {
                    continue;
                }
                if (CanSelect(target as UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable))
                {
                    ForceSelect(target);
                    return;
                }
            }
        }

        private void ShowHighlight()
        {
            if (snapZoneHoverTargets.Count == 0 && ShowHighlightObject)
            {
                activeMaterial = HighlightMeshMaterial;
            }
            else if (snapZoneHoverTargets.Count > 0 && showInteractableHoverMeshes)
            {
                activeMaterial = snapZoneHoverTargets.Any(IsValidSnapTarget) ? ValidationMaterial : InvalidMaterial;
            }
            else
            {
                activeMaterial = null;
            }
        }

        /// <summary>
        /// Creates a transparent Material using Unity's "Standard" or URP/Lit shader.
        /// </summary>
        protected virtual Material CreateFallbackMaterial()
        {
            string shaderName = GraphicsSettings.currentRenderPipeline ? "Universal Render Pipeline/Lit" : "Standard";
            Shader defaultShader = Shader.Find(shaderName);

            if (defaultShader == null)
            {
                throw new NullReferenceException($"{name} failed to create a default material," +
                    $" shader \"{shaderName}\" was not found. Make sure the shader is included into the game build.");
            }

            Material highlightMeshMaterial = new Material(defaultShader);

            if (highlightMeshMaterial != null)
            {
                if (GraphicsSettings.currentRenderPipeline)
                {
                    highlightMeshMaterial.SetFloat("_Surface", 1);
                }
                else
                {
                    highlightMeshMaterial.SetFloat("_Mode", 3);
                }

                highlightMeshMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                highlightMeshMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                highlightMeshMaterial.SetInt("_ZWrite", 0);
                highlightMeshMaterial.DisableKeyword("_ALPHATEST_ON");
                highlightMeshMaterial.EnableKeyword("_ALPHABLEND_ON");
                highlightMeshMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                highlightMeshMaterial.color = Color.magenta;
                highlightMeshMaterial.renderQueue = 3000;
            }

            return highlightMeshMaterial;
        }

        /// <summary>
        /// Draws a highlight mesh.
        /// </summary>
        protected virtual void DrawHighlightMesh()
        {
            if (PreviewMesh != null && activeMaterial != null)
            {
                Graphics.DrawMesh(PreviewMesh, attachTransform.localToWorldMatrix, activeMaterial, gameObject.layer, null);
            }
        }

        /// <summary>
        /// Forces to unselect any selected interactable object.
        /// </summary>
        public virtual void ForceUnselect()
        {
            if (hasSelection)
            {
                ForceUnselectInteractable = interactablesSelected[0];
            }
        }

        /// <summary>
        /// Unselects any selected interactable object and forces the provided interactable object to be selected if it is selectable.
        /// </summary>
        /// <param name="interactable">Interactable object to be selected.</param>
        public virtual void ForceSelect(UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable)
        {
            ForceUnselect();

            if (interactable.IsSelectableBy(this))
            {
                interactionManager.SelectEnter(this, interactable);

                // Selection initializes the interactable's dynamic attach transform, if enabled.
                Transform target = interactable.transform;
                Transform targetAttach = interactable.GetAttachTransform(this);
                Transform socketAttach = GetAttachTransform(interactable);
                Quaternion rotation = socketAttach.rotation * Quaternion.Inverse(targetAttach.rotation);
                target.SetPositionAndRotation(
                    socketAttach.position + rotation * (target.position - targetAttach.position),
                    rotation * target.rotation);

                ForceSelectInteractable = interactable;
            }
            else
            {
                Debug.LogWarning($"Interactable '{interactable.transform.name}' is not selectable by Snap Zone '{name}'. "
                    + $"(Maybe the Interaction Layer Masks settings are not correct or the interactable object is locked?)", interactable.transform.gameObject);
            }
        }

        /// <summary>Determines if the interactable is valid for selection this frame.</summary>
        /// <param name="interactable">Interactable to check.</param>
        /// <returns><c>true</c> if the interactable can be selected this frame.</returns>
        /// <remarks>Adds the functionality of selecting and unselecting specific interactables.</remarks>
        public override bool CanSelect(UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable)
        {
            return IsValidSnapTarget(interactable) && base.CanSelect(interactable);
        }

        protected bool IsValidSnapTarget(UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable)
        {
            // If one specific target should be unselected,
            if (ForceUnselectInteractable == interactable)
            {
                ForceUnselectInteractable = null;
                return false;
            }

            // If one specific target should be selected,
            if (ForceSelectInteractable != null)
            {
                if (ForceSelectInteractable != interactable)
                {
                    return false;
                }

                ForceSelectInteractable = null;
                return true;
            }

            // If one active validator does not allow this to be snapped, return false.
            foreach (Validator validator in validators)
            {
                if (validator.isActiveAndEnabled && validator.Validate(interactable.transform.gameObject) == false)
                {
                    return false;
                }
            }

            return true;
        }

        /// <inheritdoc />
        public bool CanSnap(ISnappableProperty target)
        {
            UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactableObject = target.SceneObject.GameObject.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();

            if (interactableObject == null)
            {
                return false;
            }

            return CanSelect(interactableObject);
        }

        /// <inheritdoc />
        public bool ForceSnap(ISnappableProperty target)
        {
            UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable interactableObject = target.SceneObject.GameObject.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();

            if (interactableObject == null)
            {
                return false;
            }

            ForceSelect(interactableObject);
            return true;
        }

        /// <inheritdoc />
        public bool ForceRelease()
        {
            if (IsEmpty)
            {
                return false;
            }

            ForceUnselect();
            return true;
        }
    }
}
