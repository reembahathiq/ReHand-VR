using ReHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks
{
    /// <summary>
    /// XRI select filter for therapy objects:
    /// - only the AFFECTED hand can grab (game rule);
    /// - optionally only a NEAR grab (the hand must really reach the object, no ray grab from far).
    /// Add it to an XRGrabInteractable's Select Filters (Inspector list or grab.selectFilters.Add in code).
    /// Rejected grabs are not failed attempts; nothing happens.
    /// </summary>
    public class AffectedHandSelectFilter : MonoBehaviour, IXRSelectFilter
    {
        [SerializeField] bool requireNearGrab = true;
        [Tooltip("Max distance hand ↔ object surface for a grab (m).")]
        [SerializeField] float maxGrabDistance = 0.2f;

        public bool canProcess => isActiveAndEnabled;

#if UNITY_EDITOR
        /// <summary>
        /// Laptop test mode (EditorTestKeys F8): grabbing with the ray from far is allowed, so tasks can be tried
        /// with the XR Device Simulator. Editor only: on the Quest the hand must really reach the object.
        /// </summary>
        public static bool EditorAllowFarGrab = true;
#endif

        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
        {
            if (!HandSource.IsAffectedInteractor(interactor))
                return false;

#if UNITY_EDITOR
            if (EditorAllowFarGrab)
                return true;
#endif

            if (!requireNearGrab)
                return true;

            Vector3 hand = interactor.transform.position;
            float best = Vector3.Distance(hand, interactable.transform.position);
            if (interactable is XRBaseInteractable baseInteractable)
            {
                foreach (var c in baseInteractable.colliders)
                {
                    if (c == null || !c.enabled) continue;
                    best = Mathf.Min(best, Vector3.Distance(hand, c.ClosestPoint(hand)));
                }
            }
            return best <= maxGrabDistance;
        }
    }
}
