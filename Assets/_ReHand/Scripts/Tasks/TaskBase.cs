using System;
using ReHand.Core;
using ReHand.Tracking;
using ReHand.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks
{
    /// <summary>
    /// Base class of every task (K1, K2, G1, ...). Handles the shared rules:
    /// - one completion, max 3 attempts;
    /// - after 3 failed attempts: rest screen, then lower one level (not below the therapist's
    ///   minimum) and 3 new attempts; if it is already at the minimum or fails again → finish;
    /// - writes a TaskResult to SessionReport.
    ///
    /// A task script only has to:
    ///   1. override OnAttemptBegin(attempt) to (re)place its objects for a new attempt,
    ///   2. call Succeed() when done, or FailAttempt("reason") when the attempt fails,
    ///   3. optionally RecordBest(...) and AwardXP(...).
    /// Use LevelPercent (e.g. 70 = 70 % of the baseline) to size the task.
    /// </summary>
    public abstract class TaskBase : MonoBehaviour
    {
        public enum TaskState { Idle, Running, Resting, Finished }

        [Header("Task")]
        [Tooltip("Id used in TherapistSettings and the report, e.g. K1.")]
        [SerializeField] string taskId = "K1";
        [Tooltip("Arabic name shown to the patient.")]
        [SerializeField] string displayName = "مهمة";
        [SerializeField] TherapistSettings therapistSettings;
        [SerializeField, Range(1, 5)] int maxAttempts = 3;

        [Header("Rest (optional, else RestScreen.Instance)")]
        [SerializeField] RestScreen restScreen;
        [TextArea]
        [SerializeField] string restMessage =
            "أحسنت على محاولتك. لنأخذ استراحة قصيرة الآن، وسنرسل نتيجة هذا التمرين إلى معالجك ليساعدك في الخطوة القادمة.";

        [Header("Events (for sounds, Noor, UI)")]
        public UnityEvent<int> onAttemptStarted;
        public UnityEvent<int, string> onAttemptFailed;
        public UnityEvent<int> onLevelLowered;
        public UnityEvent<bool> onTaskFinished;

        /// <summary>
        /// Static hook for NoorCoach and analytics: (task, eventName, detail).
        /// eventName: task_started, attempt_started, attempt_failed, rest, level_lowered, task_succeeded, task_failed.
        /// </summary>
        public static event Action<TaskBase, string, string> TaskEvent;

        /// <summary>The task the patient is doing now (null between tasks). Used by TherapistPanel and debug keys.</summary>
        public static TaskBase Current { get; private set; }

        public string TaskId => taskId;
        public string DisplayName => displayName;
        public TaskState State { get; private set; } = TaskState.Idle;
        public TaskStation Station { get; private set; }

        /// <summary>Current level (1 = easiest).</summary>
        public int Level { get; private set; } = 1;

        /// <summary>Percent of the patient's baseline for the current level.</summary>
        public float LevelPercent => therapistSettings != null ? therapistSettings.GetPercent(Level) : 100f;

        /// <summary>Attempt number in the current round (1..maxAttempts).</summary>
        public int Attempt { get; private set; }

        public int MaxAttempts => maxAttempts;

        /// <summary>False when the therapist turned this task off on the pre-session screen (station is skipped).</summary>
        public bool IsEnabledByTherapist => therapistSettings == null || therapistSettings.IsTaskEnabled(taskId);
        public bool LoweredInSession { get; private set; }
        public bool IsRunning => State == TaskState.Running;

        TaskResult m_Result;
        float m_StartTime;

        // ---------- Called by TaskStation ----------

        public void Begin(TaskStation station)
        {
            if (State == TaskState.Running || State == TaskState.Resting) return;

            if (therapistSettings == null)
                Debug.LogWarning($"[{taskId}] No TherapistSettings assigned, using level 1 / 100 %.");

            Station = station;
            Level = therapistSettings != null ? therapistSettings.GetStartLevel(taskId) : 1;
            LoweredInSession = false;
            Attempt = 0;
            m_StartTime = Time.time;
            m_Result = new TaskResult
            {
                taskId = taskId,
                taskName = displayName,
                sceneName = SceneManager.GetActiveScene().name,
                levelBefore = Level,
                levelPercentBefore = LevelPercent
            };

            State = TaskState.Running;
            Current = this;
            OnTaskBegin();
            Raise("task_started", displayName);
            StartNextAttempt();
        }

        /// <summary>Patient pressed "Back to room": stop without reporting. The station stays open.</summary>
        public void Abort()
        {
            if (State != TaskState.Running && State != TaskState.Resting) return;
            if (State == TaskState.Resting)
            {
                var rest = restScreen != null ? restScreen : RestScreen.Instance;
                if (rest != null) rest.Hide();
            }
            State = TaskState.Idle;
            if (Current == this) Current = null;
            OnTaskAbort();
        }

        // ---------- Therapist panel ----------

        /// <summary>
        /// Rows for the therapist panel: task, attempt, level, then the task's own values (AddPanelValues).
        /// Called by TherapistPanel a few times per second while this task is Current.
        /// </summary>
        public void FillTherapistPanel(System.Collections.Generic.List<(string label, string value)> rows)
        {
            rows.Add(("المحاولة", $"{Mathf.Max(1, Attempt)}/{maxAttempts}"));
            rows.Add(("المستوى", $"{Level} ({LevelPercent:0}%)" + (LoweredInSession ? " - خُفّض" : "")));
            if (State == TaskState.Resting) rows.Add(("الحالة", "استراحة"));
            AddPanelValues(rows);
        }

        /// <summary>Task-specific rows: current value, target for the level, best so far, progress.</summary>
        protected virtual void AddPanelValues(System.Collections.Generic.List<(string label, string value)> rows) { }

#if UNITY_EDITOR
        /// <summary>Editor test key: finish the running task as done (marked in the report).</summary>
        public void DebugSkip()
        {
            if (State != TaskState.Running) return;
            m_Result.failReasons.Add("skipped with the editor test key");
            Succeed();
        }
#endif

        // ---------- Called by the task script ----------

        /// <summary>The task is completed successfully.</summary>
        protected void Succeed()
        {
            if (State != TaskState.Running) return;
            m_Result.successOnAttempt = Attempt;
            Finish(true);
        }

        /// <summary>The current attempt failed. The task resets it (OnAttemptBegin) or goes to rest.</summary>
        protected void FailAttempt(string reason)
        {
            if (State != TaskState.Running) return;

            m_Result.failReasons.Add($"L{Level} A{Attempt}: {reason}");
            onAttemptFailed?.Invoke(Attempt, reason);
            Raise("attempt_failed", reason);
            OnAttemptFailed(Attempt, reason);

            if (Attempt < maxAttempts)
            {
                StartNextAttempt();
                return;
            }

            // 3 failed attempts → rest screen
            State = TaskState.Resting;
            Raise("rest", restMessage);
            var rest = restScreen != null ? restScreen : RestScreen.Instance;
            if (rest != null)
                rest.Show(restMessage, AfterRest);
            else
                AfterRest();
        }

        /// <summary>
        /// A new part of the task starts (e.g. the next day in B1): the attempt that is running now counts as
        /// attempt 1 again, so the patient has maxAttempts tries for this part.
        /// </summary>
        /// <summary>
        /// After 3 failed tries and the rest the task is one level lower. The level % alone changes a task only a
        /// little (70 → 60 %), so tasks use this to make the lowered round clearly easier:
        /// returns 'easier' after a lowering in this session, else 'normal'.
        /// </summary>
        protected float AfterRest(float normal, float easier) => LoweredInSession ? easier : normal;

        protected void RestartAttemptCount()
        {
            if (State != TaskState.Running) return;
            Attempt = 1;
        }

        /// <summary>Keep the best value of a measure for the report (e.g. "shoulderElevationDeg").</summary>
        protected void RecordBest(string key, float value, string unit = "", bool higherIsBetter = true)
        {
            if (m_Result == null) return;
            foreach (var b in m_Result.bestValues)
            {
                if (b.key != key) continue;
                if (higherIsBetter ? value > b.value : value < b.value) b.value = value;
                return;
            }
            m_Result.bestValues.Add(new BestValue { key = key, value = value, unit = unit, higherIsBetter = higherIsBetter });
        }

        /// <summary>+10 correct slow rep, +5 steady, +20 personal best. Never for speed.</summary>
        protected void AwardXP(int amount, string reason)
        {
            SessionReport.AddXP(amount, reason);
        }

        /// <summary>Game rule: only the affected hand counts. Use in selectEntered.</summary>
        protected static bool IsAffectedHand(IXRInteractor interactor)
        {
            return HandSource.IsAffectedInteractor(interactor);
        }

        /// <summary>Send a task-specific event to listeners (Noor), e.g. Notify("trunk_lean", "...").</summary>
        protected void Notify(string eventName, string detail)
        {
            Raise(eventName, detail);
        }

        /// <summary>Patient-side HandSource of this scene.</summary>
        protected static HandSource Hands => HandSource.Instance;

        // ---------- Overridables ----------

        /// <summary>Once at task start (after Level is set). Spawn/arrange objects for this level.</summary>
        protected virtual void OnTaskBegin() { }

        /// <summary>Start of each attempt (1..3). Reset only the objects that failed; keep placed ones.</summary>
        protected abstract void OnAttemptBegin(int attempt);

        /// <summary>Right after an attempt failed (before the next one / the rest screen).</summary>
        protected virtual void OnAttemptFailed(int attempt, string reason) { }

        /// <summary>Level was lowered by one. Resize the task (use LevelPercent).</summary>
        protected virtual void OnLevelChanged(int newLevel) { }

        /// <summary>Task finished (success or not). Disable interaction here.</summary>
        protected virtual void OnTaskEnd(bool success) { }

        /// <summary>Patient left with "Back to room". Put objects back so the task can start fresh later.</summary>
        protected virtual void OnTaskAbort() { }

        // ---------- Internals ----------

        void StartNextAttempt()
        {
            Attempt++;
            m_Result.attemptsUsed++;
            onAttemptStarted?.Invoke(Attempt);
            Raise("attempt_started", Attempt.ToString());
            OnAttemptBegin(Attempt);
        }

        void AfterRest()
        {
            if (State != TaskState.Resting) return;

            int minLevel = therapistSettings != null ? therapistSettings.GetMinLevel(taskId) : 1;
            bool canLower = !LoweredInSession && Level - 1 >= minLevel;

            if (!canLower)
            {
                State = TaskState.Running; // so Finish runs normally
                Finish(false);
                return;
            }

            Level--;
            LoweredInSession = true;
            Attempt = 0;
            State = TaskState.Running;
            onLevelLowered?.Invoke(Level);
            Raise("level_lowered", Level.ToString());
            OnLevelChanged(Level);
            StartNextAttempt();
        }

        void Finish(bool success)
        {
            State = TaskState.Finished;
            if (Current == this) Current = null;

            m_Result.success = success;
            m_Result.levelAfter = Level;
            m_Result.levelPercentAfter = LevelPercent;
            m_Result.loweredInSession = LoweredInSession;
            m_Result.needsTherapistReview = !success || LoweredInSession;
            m_Result.durationSeconds = Time.time - m_StartTime;
            SessionReport.AddTaskResult(m_Result);

            OnTaskEnd(success);
            onTaskFinished?.Invoke(success);
            Raise(success ? "task_succeeded" : "task_failed", displayName);

            if (Station != null)
                Station.NotifyTaskFinished(this, success);
        }

        void Raise(string eventName, string detail)
        {
            TaskEvent?.Invoke(this, eventName, detail);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            TaskEvent = null;
            Current = null;
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
        }
    }
}
