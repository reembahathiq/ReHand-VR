using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks
{
    /// <summary>
    /// Floating marker (icon + name) above a station or the exit door, chosen by pointing
    /// with EITHER hand (ray) and selecting (pinch / grip / trigger). Navigation is not therapy,
    /// so any hand is accepted here.
    /// Needs an XRSimpleInteractable and a collider on the same GameObject.
    /// </summary>
    [RequireComponent(typeof(XRSimpleInteractable))]
    public class StationMarker : MonoBehaviour
    {
        public enum MarkerState { Hidden, Available, Recommended, Done }

        [Tooltip("Name text (TextMeshPro / the RTL TMP component from Lab 7).")]
        [SerializeField] TMP_Text label;
        [Tooltip("Normal look (icon, ring).")]
        [SerializeField] GameObject normalVisual;
        [Tooltip("Glow shown on the recommended next station.")]
        [SerializeField] GameObject recommendedGlow;
        [Tooltip("Check mark shown when the station is finished.")]
        [SerializeField] GameObject doneCheck;
        [Tooltip("Turn to face the patient (yaw only).")]
        [SerializeField] bool faceCamera = true;

        public MarkerState State { get; private set; } = MarkerState.Hidden;

        XRSimpleInteractable m_InteractableCache;
        TaskStation m_Station;
        RoomFlow m_Flow;
        bool m_IsDoor;
        System.Action m_Action;

        // Lazy, so SetState works even if RoomFlow calls it before this Awake ran.
        XRSimpleInteractable Interactable =>
            m_InteractableCache != null ? m_InteractableCache : (m_InteractableCache = GetComponent<XRSimpleInteractable>());

        // Rays currently pointing at this marker (so the trigger can choose it too).
        readonly List<XRBaseInputInteractor> m_Hovering = new List<XRBaseInputInteractor>();

        void OnEnable()
        {
            Interactable.selectEntered.AddListener(OnSelected);
            Interactable.hoverEntered.AddListener(OnHoverEntered);
            Interactable.hoverExited.AddListener(OnHoverExited);
        }

        void OnDisable()
        {
            Interactable.selectEntered.RemoveListener(OnSelected);
            Interactable.hoverEntered.RemoveListener(OnHoverEntered);
            Interactable.hoverExited.RemoveListener(OnHoverExited);
            m_Hovering.Clear();
        }

        void OnHoverEntered(HoverEnterEventArgs args)
        {
            if (args.interactorObject is XRBaseInputInteractor i && !m_Hovering.Contains(i)) m_Hovering.Add(i);
        }

        void OnHoverExited(HoverExitEventArgs args)
        {
            if (args.interactorObject is XRBaseInputInteractor i) m_Hovering.Remove(i);
        }

        void Update()
        {
            // Pointing + TRIGGER also chooses the marker (same as the UI buttons), not only grip / pinch.
            for (int k = m_Hovering.Count - 1; k >= 0; k--)
            {
                var i = m_Hovering[k];
                if (i == null) { m_Hovering.RemoveAt(k); continue; }
                if (i.activateInput != null && i.activateInput.ReadWasPerformedThisFrame())
                {
                    Choose();
                    return;
                }
            }
        }

        public void BindStation(TaskStation station, RoomFlow flow)
        {
            m_Station = station;
            m_Flow = flow;
            m_IsDoor = false;
            m_Action = null;
            if (label != null) label.text = station.DisplayName;
        }

        public void BindDoor(RoomFlow flow, string arabicLabel)
        {
            m_Station = null;
            m_Flow = flow;
            m_IsDoor = true;
            m_Action = null;
            if (label != null && !string.IsNullOrEmpty(arabicLabel)) label.text = arabicLabel;
        }

        /// <summary>Marker that just runs an action when chosen (e.g. the living-room door after calibration).</summary>
        public void BindAction(System.Action action, string arabicLabel)
        {
            m_Station = null;
            m_Flow = null;
            m_IsDoor = false;
            m_Action = action;
            if (label != null && !string.IsNullOrEmpty(arabicLabel)) label.text = arabicLabel;
        }

        public void SetState(MarkerState state)
        {
            State = state;
            bool visible = state != MarkerState.Hidden;

            // Keep this GameObject active (so listeners stay); show/hide the children instead.
            if (normalVisual != null) normalVisual.SetActive(visible);
            if (recommendedGlow != null) recommendedGlow.SetActive(state == MarkerState.Recommended);
            if (doneCheck != null) doneCheck.SetActive(state == MarkerState.Done);
            if (label != null)
            {
                // If the label has its own small canvas on this marker (with a dark backing), hide the whole canvas.
                var c = label.GetComponentInParent<Canvas>(true); // (true): also finds it while hidden
                bool ownCanvas = c != null && c.transform.parent == transform;
                (ownCanvas ? c.gameObject : label.gameObject).SetActive(visible);
            }

            // Hidden or done markers cannot be chosen.
            Interactable.enabled = state == MarkerState.Available || state == MarkerState.Recommended;
        }

        void OnSelected(SelectEnterEventArgs args) => Choose();

        void Choose()
        {
            if (State != MarkerState.Available && State != MarkerState.Recommended) return;

            if (m_Action != null)
            {
                m_Action.Invoke();
                return;
            }
            if (m_Flow == null) return;

            if (m_IsDoor)
                m_Flow.GoToNextScene();
            else
                m_Flow.GoToStation(m_Station);
        }

        void LateUpdate()
        {
            if (!faceCamera || State == MarkerState.Hidden || Camera.main == null) return;
            Vector3 toCam = Camera.main.transform.position - transform.position;
            toCam.y = 0f;
            if (toCam.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(-toCam); // world-space UI front faces the camera
        }
    }
}
