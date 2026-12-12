using System.Collections;
using ReHand.UI;
using UnityEngine;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// Bedroom flow helper (Noor + smooth moves between challenges). Uses the shared RoomFlow, never replaces it.
    /// - Noor introduces the room, names the recommended station and gives each challenge's instruction.
    /// - Auto-continue: after a station is finished and the patient is back in the overview, if he does not
    ///   point at a marker within autoContinueSeconds, the guide takes him to the recommended (glowing)
    ///   station itself (same fade → seat → fade as RoomFlow). The patient can still choose any marker first.
    /// - Noor flies to the station with the patient, so she is always in front of him.
    /// Fixed Arabic lines for now; NoorCoach (LLM) can replace them later through the same events.
    /// </summary>
    public class BedroomGuide : MonoBehaviour
    {
        [SerializeField] RoomFlow flow;
        [SerializeField] NoorAvatar noor;

        [Header("Smooth flow")]
        [Tooltip("Go to the recommended station by itself after the overview.")]
        [SerializeField] bool autoContinue = true;
        [Tooltip("Seconds in the overview before auto-continue (first visit waits longer for the intro).")]
        [SerializeField] float autoContinueSeconds = 6f;
        [SerializeField] float firstVisitExtraSeconds = 6f;
        [Tooltip("Noor at a station: offset from the seat point (right, up, forward), metres.")]
        [SerializeField] Vector3 noorStationOffset = new Vector3(-0.5f, 1.45f, 0.75f);

        Vector3 m_NoorHome;
        TryAgainPrompt m_Prompt;
        TaskStation m_Postponed; // chosen "later": auto-continue skips it
        Coroutine m_Auto;
        bool m_FirstOverview = true;

        void Awake()
        {
            if (flow == null) flow = FindAnyObjectByType<RoomFlow>();
            if (noor == null) noor = NoorAvatar.Instance != null ? NoorAvatar.Instance : FindAnyObjectByType<NoorAvatar>();
            if (noor != null) m_NoorHome = noor.transform.position;
            m_Prompt = TryAgainPrompt.Create();
        }

        void OnEnable()
        {
            RoomFlow.FlowEvent += OnFlowEvent;
            TaskBase.TaskEvent += OnTaskEvent;
        }

        void OnDisable()
        {
            RoomFlow.FlowEvent -= OnFlowEvent;
            TaskBase.TaskEvent -= OnTaskEvent;
        }

        // ---------- Room flow ----------

        void OnFlowEvent(string eventName, string detail)
        {
            switch (eventName)
            {
                case "overview":
                    HidePrompt();
                    MoveNoorHome();
                    string next = string.IsNullOrEmpty(detail)
                        ? "اختر التمرين الذي تريده."
                        : $"التمرين التالي: {detail}. أشر إليه واضغط، أو انتظر وسآخذك إليه.";
                    Say(m_FirstOverview
                        ? "أهلاً بك في غرفة النوم! هنا ثلاثة تمارين: الدواء، والستارة، والخزانة. " + next
                        : next);
                    StartAutoContinue(m_FirstOverview ? autoContinueSeconds + firstVisitExtraSeconds : autoContinueSeconds);
                    m_FirstOverview = false;
                    break;

                case "station_entered":
                    HidePrompt();
                    StopAutoContinue();
                    MoveNoorToStation();
                    break;

                case "all_done":
                    StopAutoContinue();
                    MoveNoorHome();
                    Say("أحسنت! أنهيت تمارين غرفة النوم. أشر إلى الباب واضغط لنرى نتائجك.");
                    break;
            }
        }

        void StartAutoContinue(float seconds)
        {
            StopAutoContinue();
            if (autoContinue && flow != null && !flow.AllDone)
                m_Auto = StartCoroutine(AutoContinueRoutine(seconds));
        }

        void StopAutoContinue()
        {
            if (m_Auto != null) StopCoroutine(m_Auto);
            m_Auto = null;
        }

        IEnumerator AutoContinueRoutine(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            // Rest screen open or patient already moving: do nothing.
            if (RestScreen.Instance != null && RestScreen.Instance.IsShowing) yield break;
            if (flow == null || flow.IsBusy || flow.CurrentStation != null) yield break;
            TaskStation next = null;
            foreach (var s in flow.Stations)
                if (s != null && s.HasTask && !s.IsDone && s != m_Postponed) { next = s; break; }
            if (next != null) flow.GoToStation(next);
            m_Auto = null;
        }

        // ---------- Tasks ----------

        void OnTaskEvent(TaskBase task, string eventName, string detail)
        {
            switch (eventName)
            {
                case "attempt_started":
                    if (detail == "1") Say(Instruction(task));
                    break; // later attempts: the "try again?" prompt already spoke
                case "attempt_failed":
                    AskTryAgain(task);
                    break;
                case "rest":
                    HidePrompt();
                    break;
                case "level_lowered":
                    Say("سنجعل التمرين أسهل قليلاً. خذ وقتك.");
                    break;
                case "task_succeeded":
                    HidePrompt();
                    Say(Praise(task));
                    break;
                case "task_failed":
                    HidePrompt();
                    Say("أحسنت على المحاولة. سننتقل للتمرين التالي.");
                    break;
                case "pull_more":
                case "hold_longer":
                case "trunk_lean":
                case "key_turned":
                    Say(detail);
                    break;
                case "personal_best":
                    Say("رقم قياسي جديد! أحسنت.");
                    break;
            }
        }

        /// <summary>
        /// After a failed attempt (tries left): pause the task, Noor encourages and asks "try again?".
        /// Yes → the next attempt starts. Later → back to the room (the station stays open).
        /// After the last attempt the shared rest screen takes over (TaskBase), so no question then.
        /// </summary>
        void AskTryAgain(TaskBase task)
        {
            if (!(task is IPausableTask pausable)) return;
            int left = task.MaxAttempts - task.Attempt;
            if (left <= 0) return;

            pausable.SetPaused(true);
            string tries = left == 1 ? "بقيت لك محاولة واحدة." : $"بقيت لك {left} محاولات.";
            string message = $"لم تصل هذه المرة، وهذا طبيعي في التمرين. أنت تبذل جهداً رائعاً! {tries} هل تريد أن تحاول مرة أخرى؟";
            Say(message);
            if (m_Prompt == null) { pausable.SetPaused(false); return; }

            m_Prompt.Show(message, "نعم، مرة أخرى", "لاحقاً", tryAgain =>
            {
                pausable.SetPaused(false);
                if (tryAgain)
                {
                    Say("رائع! خذ وقتك وتحرّك ببطء.");
                }
                else
                {
                    Say("حسناً، خذ راحتك. يمكنك العودة إلى هذا التمرين متى شئت.");
                    m_Postponed = task.Station;
                    if (flow != null) flow.ReturnToOverview();
                }
            });
        }

        void HidePrompt()
        {
            if (m_Prompt != null) m_Prompt.Hide();
        }

        static string Instruction(TaskBase task)
        {
            switch (task.TaskId)
            {
                case "B1":
                    string day = task is PillSortTask pills ? pills.TodayName : "اليوم";
                    return $"التقط حبّة الدواء بإصبعيك، أمسكها ثانية كاملة، ثم ضعها في صندوق يوم {day} المضيء.";
                case "B2":
                    return "أمسك طرف الستارة واسحبه على السكة حتى العلامة المضيئة، ولا تفلته قبلها.";
                case "B3":
                    return "أمسك المفتاح وأدِر ساعدك ببطء حتى يُفتح القفل، ثم اسحب مقبض الباب.";
                default:
                    return task.DisplayName;
            }
        }

        static string Praise(TaskBase task)
        {
            switch (task.TaskId)
            {
                case "B1": return "ممتاز! رتّبت دواء اليوم.";
                case "B2": return "رائع! فتحت الستارة، دخل الضوء.";
                case "B3": return "أحسنت! فتحت الخزانة.";
                default: return "أحسنت!";
            }
        }

        // ---------- Noor ----------

        void Say(string text)
        {
            if (noor != null && !string.IsNullOrEmpty(text)) noor.SayText(text);
        }

        void MoveNoorToStation()
        {
            if (noor == null || flow == null || flow.CurrentStation == null) return;
            Transform seat = flow.CurrentStation.SeatPoint;
            Vector3 fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            noor.transform.position = seat.position + right * noorStationOffset.x + Vector3.up * noorStationOffset.y
                                      + fwd * noorStationOffset.z;
        }

        void MoveNoorHome()
        {
            if (noor != null) noor.transform.position = m_NoorHome;
        }
    }
}
