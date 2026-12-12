using UnityEngine;

namespace ReHand.Tasks
{
    /// <summary>
    /// One station in a room: where the patient sits (seat point), the task done there,
    /// its floating marker in the overview, and the "Back to room" UI.
    /// RoomFlow owns the list of stations.
    /// </summary>
    public class TaskStation : MonoBehaviour
    {
        [Tooltip("Arabic name on the marker, e.g. 'رف الأكواب'.")]
        [SerializeField] string displayName = "محطة";

        [Tooltip("Point ON THE FLOOR where the patient's chair is. Blue arrow (forward) = direction he faces.")]
        [SerializeField] Transform seatPoint;

        [SerializeField] TaskBase task;

        [Tooltip("Floating marker shown in the room overview.")]
        [SerializeField] StationMarker marker;

        [Tooltip("Shown only while the patient is at this station (e.g. the 'Back to room' button canvas).")]
        [SerializeField] GameObject stationUI;

        public string DisplayName => displayName;
        public Transform SeatPoint => seatPoint != null ? seatPoint : transform;
        public TaskBase Task => task;

        /// <summary>
        /// Stations without a task script yet, or whose task the therapist turned off before the session,
        /// are hidden and ignored by RoomFlow.
        /// </summary>
        public bool HasTask => task != null && task.IsEnabledByTherapist;
        public StationMarker Marker => marker;

        public bool IsDone { get; private set; }
        public bool Succeeded { get; private set; }
        public bool IsActive { get; private set; }

        RoomFlow m_Flow;

        /// <summary>Called once by RoomFlow at scene start.</summary>
        public void Init(RoomFlow flow)
        {
            m_Flow = flow;
            if (marker != null) marker.BindStation(this, flow);
            SetActive(false);
        }

        /// <summary>Called by RoomFlow after the fade-in at the seat point.</summary>
        public void Enter()
        {
            SetActive(true);
            if (task != null)
                task.Begin(this);
            else
                Debug.LogWarning($"[TaskStation] '{name}' has no task.");
        }

        /// <summary>Called by RoomFlow when leaving the station (stops an unfinished task without reporting).</summary>
        public void Leave()
        {
            if (task != null) task.Abort();
            SetActive(false);
        }

        /// <summary>Called by TaskBase when the task ends (success, or failed after rest/lowering).</summary>
        public void NotifyTaskFinished(TaskBase finishedTask, bool success)
        {
            IsDone = true;
            Succeeded = success;
            if (m_Flow != null) m_Flow.OnStationFinished(this);
        }

        /// <summary>Wire to the "Back to room" button OnClick.</summary>
        public void BackToRoom()
        {
            if (m_Flow != null) m_Flow.ReturnToOverview();
        }

        void SetActive(bool active)
        {
            IsActive = active;
            if (stationUI != null) stationUI.SetActive(active);
        }
    }
}
