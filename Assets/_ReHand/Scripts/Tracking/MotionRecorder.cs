using ReHand.Core;
using ReHand.Tasks;
using UnityEngine;

namespace ReHand.Tracking
{
    /// <summary>
    /// Records the affected hand's path during every task attempt (every 0.05 s) and hands each finished
    /// attempt to SessionReport (saved as sessions/motion_*.json). Listens to TaskBase.TaskEvent, so every
    /// task that uses TaskBase is recorded without any change. Created automatically; nothing to wire.
    /// Positions are stored in the station's seat space (see MotionTrack).
    /// </summary>
    public class MotionRecorder : MonoBehaviour
    {
        public const float Interval = 0.05f;

        MotionTrack m_Track;
        TaskBase m_Task;
        Transform m_Seat;
        float m_Start, m_Next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindAnyObjectByType<MotionRecorder>() != null) return;
            var go = new GameObject("MotionRecorder") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<MotionRecorder>();
        }

        void OnEnable() => TaskBase.TaskEvent += OnTaskEvent;

        void OnDisable()
        {
            TaskBase.TaskEvent -= OnTaskEvent;
            Close(false, true);
        }

        void OnTaskEvent(TaskBase task, string eventName, string detail)
        {
            switch (eventName)
            {
                case "attempt_started":
                    Close(false, false);
                    Open(task);
                    break;
                case "attempt_failed":
                case "task_failed":
                    if (task == m_Task) Close(false, false);
                    break;
                case "task_succeeded":
                    if (task == m_Task) Close(true, false);
                    break;
            }
        }

        void Open(TaskBase task)
        {
            m_Task = task;
            m_Seat = task.Station != null ? task.Station.SeatPoint : task.transform;
            m_Track = new MotionTrack
            {
                taskId = task.TaskId,
                taskName = task.DisplayName,
                sceneName = task.gameObject.scene.name,
                level = task.Level,
                attempt = task.Attempt
            };
            m_Start = Time.time;
            m_Next = 0f;
            Sample();
        }

        void Update()
        {
            if (m_Track == null) return;
            // "Back to room", stop button or scene change: the attempt ended without a result.
            if (m_Task == null || TaskBase.Current != m_Task) { Close(false, true); return; }
            if (Time.time >= m_Next) Sample();
        }

        void Sample()
        {
            m_Next = Time.time + Interval;
            var hands = HandSource.Instance;
            if (hands == null || m_Seat == null || !hands.TryGetAffectedPose(out var pose)) return;
            m_Track.Add(Time.time - m_Start, m_Seat.InverseTransformPoint(pose.position), hands.AffectedShoulderElevation);
        }

        void Close(bool success, bool aborted)
        {
            if (m_Track == null) return;
            if (!aborted) Sample();
            m_Track.success = success;
            m_Track.aborted = aborted;
            m_Track.Finish();
            if (m_Track.SampleCount >= 2) SessionReport.AddMotionTrack(m_Track);
            m_Track = null;
            m_Task = null;
        }
    }
}
