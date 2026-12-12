using ReHand.Core;
using ReHand.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReHand.UI
{
    /// <summary>
    /// Noor's FIXED lines in the room scenes (kitchen, garden, bedroom): welcome, task instructions,
    /// "try again", rest, success, door. It listens to RoomFlow.FlowEvent and TaskBase.TaskEvent and calls
    /// NoorAvatar.Say(id) with lines from NoorLines.asset (voices in Audio/Noor/&lt;ID&gt;.mp3).
    /// The living room is not handled here (CalibrationManager speaks itself).
    ///
    /// This is not the AI coach. When NoorCoach (LLM, Ollama) is added it can set NoorRoomGuide.Enabled = false
    /// and speak instead, or keep these lines as its offline fallback.
    /// Created automatically in every scene; nothing to wire. A line missing from NoorLines is skipped quietly.
    ///
    /// Line IDs: &lt;ROOM&gt;_WELCOME, &lt;ROOM&gt;_DONE (ROOM = KITCHEN / GARDEN / BEDROOM), ROOM_NEXT,
    /// &lt;TaskId&gt;_INTRO (K1..K4, G1..G3, B1..B3), TASK_TRY_AGAIN(_2), TASK_REST, TASK_EASIER,
    /// TASK_SUCCESS_1..3, TASK_FAILED_NEXT, TASK_PERSONAL_BEST, TASK_WRONG_HAND_RIGHT/LEFT, plus a few task hints.
    /// </summary>
    public class NoorRoomGuide : MonoBehaviour
    {
        /// <summary>Set false to silence the fixed lines (e.g. when NoorCoach speaks instead).</summary>
        public static bool Enabled = true;

        /// <summary>
        /// Set by NoorCoach (AI): returns true for the events it answers itself, so the fixed line is not said
        /// twice. Null or false = NoorRoomGuide speaks as usual.
        /// </summary>
        public static System.Func<string, string, bool> HandledElsewhere;

        /// <summary>Failed-attempt reasons that have their own fixed hint line (kept even when NoorCoach runs).</summary>
        public static bool IsSpecificFailReason(string detail) =>
            detail == ReHand.Tasks.Bedroom.SortPillsTask.DroppedReason ||
            detail == ReHand.Tasks.Kitchen.SqueezeOrangeTask.TooHardReason ||
            detail == ReHand.Tasks.Kitchen.SqueezeOrangeTask.TooSoftReason ||
            detail == ReHand.Tasks.Kitchen.DecorateCakeTask.OffLineReason ||
            detail == ReHand.Tasks.Bedroom.HangShirtsStep.LeanReason ||
            detail == ReHand.Tasks.Bedroom.HangShirtsStep.DropReason ||
            detail == ReHand.Tasks.Bedroom.UnlockWardrobeTask.DoorShortReason;

        enum Mode
        {
            Interrupt, // say now, cutting the current sentence (instructions, results)
            WhenFree,  // say as soon as Noor has finished the current sentence (room lines)
            IfFree     // say only if Noor is quiet now (small praise and hints)
        }

        static NoorRoomGuide s_Instance;

        bool m_WelcomeSaid;
        int m_TryIndex, m_SuccessIndex;
        string m_Pending;
        float m_PendingUntil;
        float m_HintAllowedAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (s_Instance != null) return;
            var go = new GameObject("NoorRoomGuide");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<NoorRoomGuide>();
        }

        void OnEnable()
        {
            RoomFlow.FlowEvent += OnFlow;
            TaskBase.TaskEvent += OnTask;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDisable()
        {
            RoomFlow.FlowEvent -= OnFlow;
            TaskBase.TaskEvent -= OnTask;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        float m_WelcomeFallbackAt = -1f;

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            m_WelcomeSaid = false;
            m_Pending = null;
            // Safety net: if the room's "overview" event is missed, still welcome the patient after a few seconds.
            m_WelcomeFallbackAt = RoomKey() != null ? Time.time + 4f : -1f;
        }

        void Start()
        {
            // First scene of Play mode: sceneLoaded already happened before this object existed.
            if (RoomKey() != null && !m_WelcomeSaid) m_WelcomeFallbackAt = Time.time + 4f;
        }

        void Update()
        {
            if (m_WelcomeFallbackAt > 0f && Time.time >= m_WelcomeFallbackAt)
            {
                m_WelcomeFallbackAt = -1f;
                if (!m_WelcomeSaid)
                {
                    Debug.Log("[NoorRoomGuide] No room event yet: saying the welcome now.");
                    m_WelcomeSaid = true;
                    Say(RoomKey() + "_WELCOME", Mode.WhenFree);
                }
            }

            // A waiting room line is said when Noor is free (gives up after a while).
            if (m_Pending == null) return;
            if (Time.time > m_PendingUntil) { m_Pending = null; return; }
            var noor = NoorAvatar.Instance;
            if (noor == null || noor.IsSpeaking) return;
            noor.Say(m_Pending);
            m_Pending = null;
        }

        // ---------- Room events ----------

        void OnFlow(string eventName, string detail)
        {
            if (HandledElsewhere != null && HandledElsewhere(eventName, detail)) return;
            string room = RoomKey();
            switch (eventName)
            {
                case "overview":
                    if (!m_WelcomeSaid && room != null)
                    {
                        m_WelcomeSaid = true;
                        Say(room + "_WELCOME", Mode.WhenFree);
                    }
                    else Say("ROOM_NEXT", Mode.WhenFree);
                    break;

                case "all_done":
                    m_WelcomeSaid = true;
                    if (room != null) Say(room + "_DONE", Mode.WhenFree);
                    break;
            }
        }

        // ---------- Task events ----------

        void OnTask(TaskBase task, string eventName, string detail)
        {
            if (HandledElsewhere != null && HandledElsewhere(eventName, detail)) return;
            switch (eventName)
            {
                case "task_started":
                    Say(task.TaskId + "_INTRO", Mode.Interrupt);
                    break;

                case "attempt_failed":
                    if (detail == ReHand.Tasks.Bedroom.SortPillsTask.DroppedReason)
                        Say("B1_PILL_BACK", Mode.Interrupt); // the pill fell and is back in the dish
                    else if (detail == ReHand.Tasks.Kitchen.SqueezeOrangeTask.TooHardReason)
                        Say("K3_TOO_HARD", Mode.Interrupt);
                    else if (detail == ReHand.Tasks.Kitchen.SqueezeOrangeTask.TooSoftReason)
                        Say("K3_TOO_SOFT", Mode.Interrupt);
                    else if (detail == ReHand.Tasks.Kitchen.DecorateCakeTask.OffLineReason)
                        Say("K4_OFF_LINE", Mode.Interrupt);
                    else if (detail == ReHand.Tasks.Bedroom.HangShirtsStep.LeanReason)
                        Say("B3_SHIRT_LEAN", Mode.Interrupt);
                    else if (detail == ReHand.Tasks.Bedroom.HangShirtsStep.DropReason)
                        Say("B3_SHIRT_DROP", Mode.Interrupt);
                    else if (detail == ReHand.Tasks.Bedroom.UnlockWardrobeTask.DoorShortReason)
                        Say("B3_DOOR_AGAIN", Mode.Interrupt); // door let go too early twice: door closed, lock open
                    else
                        Say(m_TryIndex++ % 2 == 0 ? "TASK_TRY_AGAIN" : "TASK_TRY_AGAIN_2", Mode.Interrupt);
                    break;

                case "rest":
                    Say("TASK_REST", Mode.Interrupt);
                    break;

                case "level_lowered":
                    Say("TASK_EASIER", Mode.Interrupt);
                    break;

                case "task_succeeded":
                    Say("TASK_SUCCESS_" + (m_SuccessIndex++ % 3 + 1), Mode.Interrupt);
                    break;

                case "task_failed":
                    Say("TASK_FAILED_NEXT", Mode.Interrupt);
                    break;

                // Task-specific hints and praise (Notify in the task scripts).
                case "trunk_lean":
                    Hint("LR_LEAN");
                    break;
                case "wrong_hand":
                    Hint(PatientProfile.Current.affectedHandIsRight ? "TASK_WRONG_HAND_RIGHT" : "TASK_WRONG_HAND_LEFT");
                    break;
                case "pinch_short":
                    Hint("B1_PINCH_LONGER");
                    break;
                case "pill_day":        // B1: which day's compartment glows now (detail = 0 Sunday … 6 Saturday)
                    Say("B1_DAY_" + detail, Mode.WhenFree, 25f);
                    break;
                case "pill_day_done":   // B1: a day has all its pills
                    Say("B1_DAY_DONE", Mode.Interrupt);
                    break;
                case "key_unlocked":
                    Say("B3_OPEN_DOOR", Mode.Interrupt); // the next step of the task
                    break;
                case "door_in_zone":    // B3: the door entered the green zone
                    Say("B3_DOOR_HOLD", Mode.IfFree);
                    break;
                case "orange_on_glass": // K3: the orange sits on the glass, now squeeze
                    Say("K3_SQUEEZE_NOW", Mode.Interrupt);
                    break;
                case "shirts_start":    // B3 step 3: door open, now hang the shirts
                    Say("B3_SHIRTS_INTRO", Mode.Interrupt);
                    break;
                case "shirt_hung":      // B3: one shirt on the rail, next one
                    Say("B3_SHIRT_NEXT", Mode.Interrupt);
                    break;
                case "door_short":      // B3: let go of the handle before the green zone (1st time)
                    Say("B3_DOOR_MORE", Mode.Interrupt);
                    break;
                case "door_past_zone":  // B3: the door went past the green zone
                    Hint("B3_DOOR_BACK");
                    break;
                case "personal_best":
                    Say("TASK_PERSONAL_BEST", Mode.IfFree);
                    break;
                case "pot_full":
                    Say("G1_POT_FULL", Mode.IfFree);
                    break;
                case "bird_fed":
                    Say("G3_BIRD_FED", Mode.IfFree);
                    break;
            }
        }

        // ---------- Helpers ----------

        /// <summary>Corrections: at most one every 4 s, so Noor does not nag.</summary>
        void Hint(string id)
        {
            if (Time.time < m_HintAllowedAt) return;
            m_HintAllowedAt = Time.time + 4f;
            Say(id, Mode.Interrupt);
        }

        void Say(string id, Mode mode, float waitSeconds = 12f)
        {
            if (!Enabled) return;
            var noor = NoorAvatar.Instance;
            if (noor == null) { Debug.LogWarning($"[NoorRoomGuide] '{id}': no NoorAvatar in this scene."); return; }
            if (noor.Lines == null || noor.Lines.Find(id) == null) return; // no such line: skipped quietly (by design)
            Debug.Log($"[NoorRoomGuide] {id} ({mode})");

            switch (mode)
            {
                case Mode.Interrupt:
                    m_Pending = null;
                    noor.Say(id);
                    break;
                case Mode.WhenFree:
                    if (!noor.IsSpeaking) noor.Say(id);
                    else { m_Pending = id; m_PendingUntil = Time.time + waitSeconds; }
                    break;
                case Mode.IfFree:
                    if (!noor.IsSpeaking && m_Pending == null) noor.Say(id);
                    break;
            }
        }

        /// <summary>KITCHEN / GARDEN / BEDROOM from the scene name (01_Kitchen …), null elsewhere.</summary>
        static string RoomKey()
        {
            string name = SceneManager.GetActiveScene().name;
            if (name.Contains("Kitchen")) return "KITCHEN";
            if (name.Contains("Garden")) return "GARDEN";
            if (name.Contains("Bedroom")) return "BEDROOM";
            return null;
        }
    }
}
