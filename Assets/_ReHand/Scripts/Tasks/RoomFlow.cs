using System;
using System.Collections;
using System.Collections.Generic;
using ReHand.Core;
using ReHand.UI;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ReHand.Tasks
{
    /// <summary>
    /// Flow of one room scene:
    /// overview → patient points at a station marker → fade → rig moved to the seat → task
    /// → back to overview (✓ on the station) → ... → all done → door marker → next scene.
    /// The camera never flies: every move is fade-out, teleport the XR Origin, fade-in.
    /// One RoomFlow per room scene.
    /// </summary>
    public class RoomFlow : MonoBehaviour
    {
        public static RoomFlow Instance { get; private set; }

        [Header("Rig")]
        [SerializeField] XROrigin xrOrigin;
        [SerializeField] ScreenFader fader;

        [Header("Room")]
        [Tooltip("Point ON THE FLOOR at the room entrance, forward = looking into the room.")]
        [SerializeField] Transform overviewPoint;
        [Tooltip("Stations in RECOMMENDED order (the first unfinished one glows).")]
        [SerializeField] List<TaskStation> stations = new List<TaskStation>();

        [Header("Exit")]
        [SerializeField] StationMarker doorMarker;
        [SerializeField] string doorLabel = "الغرفة التالية";
        [Tooltip("Exact scene name in Build Profiles, e.g. 02_Garden.")]
        [SerializeField] string nextSceneName = "";

        [Header("Timing")]
        [Tooltip("Seconds to stay at the station after the task ends (praise, Noor).")]
        [SerializeField] float afterTaskDelay = 2.5f;

        [Header("Events")]
        public UnityEvent onOverviewShown;
        public UnityEvent onAllStationsDone;

        /// <summary>Hook for NoorCoach: (eventName, detail). overview, station_entered, all_done.</summary>
        public static event Action<string, string> FlowEvent;

        public IReadOnlyList<TaskStation> Stations => stations;
        public TaskStation CurrentStation { get; private set; }
        public bool IsBusy { get; private set; }

        public bool AllDone
        {
            get
            {
                foreach (var s in stations)
                    if (s != null && s.HasTask && !s.IsDone) return false;
                return true;
            }
        }

        /// <summary>First unfinished station in list order.</summary>
        public TaskStation RecommendedStation
        {
            get
            {
                foreach (var s in stations)
                    if (s != null && s.HasTask && !s.IsDone) return s;
                return null;
            }
        }

        void Awake()
        {
            Instance = this;
            if (xrOrigin == null) xrOrigin = FindAnyObjectByType<XROrigin>();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        IEnumerator Start()
        {
            SessionReport.BeginSessionIfNeeded();

            foreach (var s in stations)
                if (s != null) s.Init(this);

            if (doorMarker != null)
            {
                doorMarker.BindDoor(this, doorLabel);
                doorMarker.SetState(StationMarker.MarkerState.Hidden);
            }

            // Wait one frame so the XR camera has its first tracked pose before we place the rig.
            yield return null;
            IsBusy = true;
            if (fader != null) fader.SetBlack();
            PlaceRig(xrOrigin, overviewPoint);
            RefreshMarkers();
            if (fader != null) yield return fader.FadeIn();
            IsBusy = false;
            ShowOverviewEvents();
        }

        // ---------- Public API ----------

        /// <summary>Called by StationMarker when the patient selects it.</summary>
        public void GoToStation(TaskStation station)
        {
            if (IsBusy || station == null || !station.HasTask || station.IsDone || station == CurrentStation) return;
            StartCoroutine(GoToStationRoutine(station));
        }

        /// <summary>"Back to room" button: leave the station without finishing it.</summary>
        public void ReturnToOverview()
        {
            if (IsBusy || CurrentStation == null) return;
            StartCoroutine(BackToOverviewRoutine(0f));
        }

        /// <summary>Called by TaskStation when its task finished.</summary>
        public void OnStationFinished(TaskStation station)
        {
            if (station != CurrentStation) return;
            StartCoroutine(BackToOverviewRoutine(afterTaskDelay));
        }

        /// <summary>Door marker: fade, save the report, load the next scene.</summary>
        public void GoToNextScene()
        {
            if (IsBusy) return;
            StartCoroutine(NextSceneRoutine());
        }

        /// <summary>
        /// Teleports the XR Origin so the patient's head is above 'target' (on the floor)
        /// and looks along target.forward. Keeps the real head height (seated, Floor tracking).
        /// </summary>
        public static void PlaceRig(XROrigin origin, Transform target)
        {
            if (origin == null || target == null || origin.Camera == null) return;

            Transform rig = origin.transform;
            Transform cam = origin.Camera.transform;

            // 1. Turn the rig around the head so the head yaw matches the target yaw.
            Vector3 camFlat = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            Vector3 targetFlat = Vector3.ProjectOnPlane(target.forward, Vector3.up);
            if (camFlat.sqrMagnitude > 0.0001f && targetFlat.sqrMagnitude > 0.0001f)
            {
                float yaw = Vector3.SignedAngle(camFlat, targetFlat, Vector3.up);
                rig.RotateAround(cam.position, Vector3.up, yaw);
            }

            // 2. Move: head x/z over the target, rig floor at the target height.
            Vector3 camPos = cam.position;
            rig.position += new Vector3(
                target.position.x - camPos.x,
                target.position.y - rig.position.y,
                target.position.z - camPos.z);

            EnsureSeatedHeadHeight(origin);
        }

        /// <summary>Seated eye height (m) used when the device gives no real height.</summary>
        public const float SeatedEyeHeight = 1.2f;

        /// <summary>
        /// The XR Device Simulator (and some tracking start-ups) put the head at the floor (y ≈ 0).
        /// If the head is lower than 0.5 m above the rig, lift the Camera Offset to the seated eye height.
        /// A real seated patient on Quest (Floor mode) is never that low, so real heights are kept.
        /// </summary>
        public static void EnsureSeatedHeadHeight(XROrigin origin)
        {
            // Only for the Editor (XR Device Simulator). On the headset the first frames can report the
            // head at y = 0 before tracking starts; lifting then adds 1.2 m on top of the real height
            // (patient floats ~1.2 m too high). Floor tracking on Quest always gives the real height.
            if (!Application.isEditor) return;
            if (origin == null || origin.Camera == null || origin.CameraFloorOffsetObject == null) return;
            float headHeight = origin.Camera.transform.position.y - origin.transform.position.y;
            if (headHeight >= 0.5f) return;
            origin.CameraFloorOffsetObject.transform.position += Vector3.up * (SeatedEyeHeight - headHeight);
        }

        // ---------- Internals ----------

        IEnumerator GoToStationRoutine(TaskStation station)
        {
            IsBusy = true;
            SetAllMarkers(StationMarker.MarkerState.Hidden);

            if (fader != null) yield return fader.FadeOut();
            if (CurrentStation != null) CurrentStation.Leave();
            PlaceRig(xrOrigin, station.SeatPoint);
            CurrentStation = station;
            if (fader != null) yield return fader.FadeIn();

            IsBusy = false;
            FlowEvent?.Invoke("station_entered", station.DisplayName);
            station.Enter();
        }

        IEnumerator BackToOverviewRoutine(float delay)
        {
            IsBusy = true;
            if (delay > 0f) yield return new WaitForSeconds(delay);

            if (fader != null) yield return fader.FadeOut();
            if (CurrentStation != null) CurrentStation.Leave();
            CurrentStation = null;
            PlaceRig(xrOrigin, overviewPoint);
            RefreshMarkers();
            if (fader != null) yield return fader.FadeIn();

            IsBusy = false;
            ShowOverviewEvents();
        }

        IEnumerator NextSceneRoutine()
        {
            IsBusy = true;
            SessionReport.Save();
            if (fader != null) yield return fader.FadeOut();

            if (string.IsNullOrEmpty(nextSceneName))
            {
                Debug.LogError("[RoomFlow] nextSceneName is empty.");
                IsBusy = false;
                yield break;
            }

            // A room that is not made yet (not in the build) is skipped: load the next scene in build order,
            // so the game can be played through while teammates finish their rooms.
            if (!Application.CanStreamedLevelBeLoaded(nextSceneName))
            {
                int next = SceneManager.GetActiveScene().buildIndex + 1;
                if (next < SceneManager.sceneCountInBuildSettings)
                {
                    Debug.LogWarning($"[RoomFlow] '{nextSceneName}' is not in the build yet; loading build scene {next} instead.");
                    SceneManager.LoadScene(next);
                    yield break;
                }
                Debug.LogError($"[RoomFlow] '{nextSceneName}' is not in the build and there is no next scene.");
                if (fader != null) yield return fader.FadeIn();
                IsBusy = false;
                yield break;
            }
            SceneManager.LoadScene(nextSceneName);
        }

        void RefreshMarkers()
        {
            var recommended = RecommendedStation;
            foreach (var s in stations)
            {
                if (s == null || s.Marker == null) continue;
                if (!s.HasTask) s.Marker.SetState(StationMarker.MarkerState.Hidden);
                else if (s.IsDone) s.Marker.SetState(StationMarker.MarkerState.Done);
                else if (s == recommended) s.Marker.SetState(StationMarker.MarkerState.Recommended);
                else s.Marker.SetState(StationMarker.MarkerState.Available);
            }

            if (doorMarker != null)
                doorMarker.SetState(AllDone ? StationMarker.MarkerState.Recommended : StationMarker.MarkerState.Hidden);
        }

        void SetAllMarkers(StationMarker.MarkerState state)
        {
            foreach (var s in stations)
                if (s != null && s.Marker != null) s.Marker.SetState(state);
            if (doorMarker != null) doorMarker.SetState(StationMarker.MarkerState.Hidden);
        }

        void ShowOverviewEvents()
        {
            onOverviewShown?.Invoke();
            if (AllDone)
            {
                onAllStationsDone?.Invoke();
                FlowEvent?.Invoke("all_done", nextSceneName);
            }
            else
            {
                var rec = RecommendedStation;
                FlowEvent?.Invoke("overview", rec != null ? rec.DisplayName : "");
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            FlowEvent = null;
        }
    }
}
