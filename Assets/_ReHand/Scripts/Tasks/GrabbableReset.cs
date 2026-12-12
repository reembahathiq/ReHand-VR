using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks
{
    /// <summary>Shared helper for tasks: put a grabbable object back (lets go of it first if it is held).</summary>
    public static class GrabbableReset
    {
        /// <summary>
        /// Cancels the grab (if held), stops the body and puts it at 'pose'.
        /// Note: cancelling raises selectExited. Tasks set their own "resetting" flag around this call
        /// so that release is not counted as a failed attempt.
        /// </summary>
        public static void Reset(XRGrabInteractable grab, Pose pose, bool kinematic = false)
        {
            if (grab == null) return;
            if (grab.isSelected && grab.interactionManager != null)
                grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)grab);

            var rb = grab.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = false; // velocities can only be set on dynamic bodies
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.position = pose.position;
                rb.rotation = pose.rotation;
                rb.isKinematic = kinematic;
            }
            grab.transform.SetPositionAndRotation(pose.position, pose.rotation);
        }

        /// <summary>Cancels a grab/hold on any interactable (e.g. XRSimpleInteractable handles).</summary>
        public static void Release(XRBaseInteractable interactable)
        {
            if (interactable != null && interactable.isSelected && interactable.interactionManager != null)
                interactable.interactionManager.CancelInteractableSelection((IXRSelectInteractable)interactable);
        }
    }
}
