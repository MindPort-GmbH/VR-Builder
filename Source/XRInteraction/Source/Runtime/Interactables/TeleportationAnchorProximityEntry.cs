using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using VRBuilder.Core.SceneObjects;

namespace VRBuilder.XRInteraction.Interactables
{
    /// <summary>
    /// Raises the <see cref="TeleportationAnchor"/> teleporting event when the
    /// user's collider enters the trigger. This lets users trigger the event by
    /// entering the anchor without using teleportation.
    /// </summary>
    public class TeleportationAnchorProximityEntry : MonoBehaviour
    {
        private TeleportationAnchor teleportationAnchor;

        private void Start()
        {
            teleportationAnchor = GetComponentInParent<TeleportationAnchor>();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!teleportationAnchor.enabled)
                return;

            Transform objectRoot = other.transform.root;
            UserSceneObject userSceneObject = objectRoot.GetComponentInChildren<UserSceneObject>();
            if (userSceneObject != null)
            {
                teleportationAnchor.teleporting.Invoke(new TeleportingEventArgs());
            }
        }
    }
}
