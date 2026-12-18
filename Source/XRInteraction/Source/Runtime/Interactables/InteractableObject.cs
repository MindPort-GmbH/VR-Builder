using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRBuilder.BasicInteraction.Interaction;
using VRBuilder.Core.Settings;
using VRBuilder.XRInteraction.Interactors;

namespace VRBuilder.XRInteraction.Interactables
{
    /// <summary>
    /// Interactable component that allows basic "grab" functionality.
    /// Can attach to selecting interactor and follow it around while obeying physics (and inherit velocity when released).
    /// </summary>
    /// <remarks>Adds extra control over applicable interactions.</remarks>
    [AddComponentMenu("VR Builder/Interactables/Interactable Object (VR Builder)")]
    public partial class InteractableObject : XRGrabInteractable, IInteractableObject
    {
        [SerializeField]
        private bool isTouchable = true;

        [SerializeField]
        private bool isGrabbable = true;

        [SerializeField]
        private bool isUsable = true;

        private Rigidbody internalRigidbody;
        private XRSocketInteractor selectingSocket;
        private bool defaultRigidbodyKinematic;

        /// <summary>
        /// This interactable's rigidbody.
        /// </summary>
        public Rigidbody Rigidbody
        {
            get
            {
                if (internalRigidbody == null)
                {
                    internalRigidbody = GetComponent<Rigidbody>();
                }

                return internalRigidbody;
            }
        }

        /// <inheritdoc/>
        public GameObject GameObject => gameObject;

        /// <summary>
        /// Determines if this <see cref="InteractableObject"/> can be touched.
        /// </summary>
        public bool IsTouchable
        {
            set => isTouchable = value;
        }

        /// <summary>
        /// Determines if this <see cref="InteractableObject"/> can be grabbed.
        /// </summary>
        public bool IsGrabbable
        {
            set => isGrabbable = value;
        }

        /// <summary>
        /// Determines if this <see cref="InteractableObject"/> can be used.
        /// </summary>
        public bool IsUsable
        {
            set => isUsable = value;
        }

        /// <summary>
        /// Gets whether this <see cref="InteractableObject"/> is currently being activated.
        /// </summary>
        public bool IsActivated { get; private set; }

        /// <summary>
        /// Gets whether this <see cref="InteractableObject"/> is currently being selected by any 'XRSocketInteractor'.
        /// </summary>
        public bool IsInSocket => selectingSocket != null;

        /// <summary>
        /// Get the current selecting 'XRSocketInteractor' for this <see cref="InteractableObject"/>.
        /// </summary>
        public XRSocketInteractor SelectingSocket => selectingSocket;


        protected override void Awake()
        {
            base.Awake();

            defaultRigidbodyKinematic = Rigidbody.isKinematic;
        }

        /// <summary>
        /// Reset to default values.
        /// </summary>
        protected override void Reset()
        {
            base.Reset();

            this.IsTouchable = true;
            this.isGrabbable = false;
            this.IsUsable = false;
            this.useDynamicAttach = true;
            this.snapToColliderVolume = false;

            // Sets the 'interactionLayerMask' to Default in order to not interact with Teleportation or UI rays.            
            interactionLayers = 1;
            movementType = MovementType.Kinematic;

            Rigidbody.isKinematic = InteractionSettings.Instance.MakeGrabbablesKinematic;
            Rigidbody.useGravity = !InteractionSettings.Instance.MakeGrabbablesKinematic;
            throwOnDetach = !InteractionSettings.Instance.MakeGrabbablesKinematic;
            forceGravityOnDetach = !InteractionSettings.Instance.MakeGrabbablesKinematic;
        }

        internal void OnTriggerEnter(Collider other)
        {
            SnapZone target = other.gameObject.GetComponentInParent<SnapZone>();
            if (target != null && target.enabled && !IsInSocket && isSelected)
            {
                target.AddHoveredInteractable(this);
            }
        }

        internal void OnTriggerExit(Collider other)
        {
            SnapZone target = other.gameObject.GetComponentInParent<SnapZone>();
            if (target != null && target.enabled)
            {
                target.RemoveHoveredInteractable(this);
            }
        }

        /// <summary>
        /// Determines if this <see cref="InteractableObject"/> can be hovered by a given interactor.
        /// </summary>
        /// <param name="interactor">Interactor to check for a valid hover state with.</param>
        /// <returns>True if hovering is valid this frame, False if not.</returns>
        public override bool IsHoverableBy(IXRHoverInteractor interactor)
        {
            return (isTouchable || isGrabbable) && base.IsHoverableBy(interactor);
        }

        /// <summary>
        /// Determines if this <see cref="InteractableObject"/> can be selected by a given interactor.
        /// </summary>
        /// <param name="interactor">Interactor to check for a valid selection with.</param>
        /// <returns>True if selection is valid this frame, False if not.</returns>
        /// <remarks>It always returns false when <see cref="IsGrabbable"/> is false.</remarks>
        public override bool IsSelectableBy(IXRSelectInteractor interactor)
        {
            if (IsInSocket && interactor as XRSocketInteractor == selectingSocket)
            {
                return true;
            }

            return isGrabbable && base.IsSelectableBy(interactor);
        }

        /// <inheritdoc />
        public override Transform GetAttachTransform(IXRInteractor interactor)
        {
            if (interactor is SnapZone snapZone && snapZone.IgnoreInteractableAttachTransform)
            {
                return transform;
            }

            return base.GetAttachTransform(interactor);
        }

        /// <summary>
        /// Forces all hovering and selecting interactors to not have interactions with this <see cref="InteractableObject"/> for one frame.
        /// </summary>
        /// <remarks>Interactions are not disabled immediately.</remarks>
        public virtual void ForceStopInteracting()
        {
            StopUse();
            StartCoroutine(StopInteractingForOneFrame());
        }

        internal void StopUse()
        {
            if (IsActivated)
            {
                OnDeactivated(new DeactivateEventArgs
                {
                    interactableObject = this,
                    interactorObject = isSelected ? interactorsSelecting[0] as IXRActivateInteractor : null,
                });
            }

        }

        /// <summary>
        /// Attempts to use this <see cref="InteractableObject"/>.
        /// </summary>
        public virtual void ForceUse()
        {
            OnActivated(new ActivateEventArgs
            {
                interactableObject = this,
                interactorObject = isSelected ? interactorsSelecting[0] as IXRActivateInteractor : null,
            });
        }

        internal void ForceSelectEnter(IXRSelectInteractor interactor)
        {
            interactionManager.SelectEnter(interactor, this);
        }

        /// <summary>
        /// This method is called by the Interaction Manager
        /// right before the Interactor first initiates selection of an Interactable
        /// in a first pass.
        /// </summary>
        /// <param name="arguments">Event data containing the Interactor that is initiating the selection.</param>
        /// <remarks>
        /// <paramref name="arguments"/> is only valid during this method call, do not hold a reference to it.
        /// </remarks>
        /// <seealso cref="OnSelectEntered(SelectEnterEventArgs)"/>
        protected override void OnSelectEntering(SelectEnterEventArgs arguments)
        {
            IXRInteractor interactor = arguments.interactorObject;

            base.OnSelectEntering(arguments);

            if (IsInSocket == false)
            {
                XRSocketInteractor socket = interactor.transform.GetComponent<XRSocketInteractor>();

                if (socket != null)
                {
                    selectingSocket = socket;
                }
            }
        }

        /// <summary>
        /// This method is called by the Interaction Manager
        /// right before the Interactor ends selection of an Interactable
        /// in a first pass.
        /// </summary>
        /// <param name="arguments">Event data containing the Interactor that is ending the selection.</param>
        /// <remarks>
        /// <paramref name="arguments"/> is only valid during this method call, do not hold a reference to it.
        /// </remarks>
        /// <seealso cref="OnSelectExited(SelectExitEventArgs)"/>
        protected override void OnSelectExiting(SelectExitEventArgs arguments)
        {
            base.OnSelectExiting(arguments);
            IXRSelectInteractor interactor = arguments.interactorObject;

            if (IsInSocket && interactor as XRSocketInteractor == selectingSocket)
            {
                selectingSocket = null;
            }

            Rigidbody.isKinematic = defaultRigidbodyKinematic;
        }

        /// <summary>
        /// This method is called by the <see cref="XRBaseControllerInteractor"/>
        /// when the Interactor begins an activation event on this selected Interactable.
        /// </summary>
        /// <param name="arguments">Event data containing the Interactor that is sending the activate event.</param>
        /// <remarks>
        /// <paramref name="arguments"/> is only valid during this method call, do not hold a reference to it.
        /// </remarks>
        /// <seealso cref="OnDeactivated"/>
        protected override void OnActivated(ActivateEventArgs arguments)
        {
            if (isUsable)
            {
                IsActivated = true;
                base.OnActivated(arguments);
            }
        }

        /// <summary>
        /// This method is called by the <see cref="XRBaseControllerInteractor"/>
        /// when the Interactor ends an activation event on this selected Interactable.
        /// </summary>
        /// <param name="arguments">Event data containing the Interactor that is sending the deactivate event.</param>
        /// <remarks>
        /// <paramref name="arguments"/> is only valid during this method call, do not hold a reference to it.
        /// </remarks>
        /// <seealso cref="OnActivated"/>
        protected override void OnDeactivated(DeactivateEventArgs arguments)
        {
            // A lock may have disabled new activations before ending the current one.
            if (IsActivated)
            {
                IsActivated = false;
                base.OnDeactivated(arguments);
            }
        }

        private IEnumerator StopInteractingForOneFrame()
        {
            bool wasTouchable = isTouchable, wasGrabbable = isGrabbable, wasUsable = isUsable;
            isTouchable = isGrabbable = isUsable = false;

            IXRSelectInteractor snapZone = null;

            if (selectingSocket != null)
            {
                snapZone = selectingSocket;
            }

            yield return new WaitUntil(() => interactorsHovering.Count == 0 && interactorsSelecting.Any(i => i != snapZone) == false);

            isTouchable = wasTouchable;
            isGrabbable = wasGrabbable;
            isUsable = wasUsable;
        }
    }
}
