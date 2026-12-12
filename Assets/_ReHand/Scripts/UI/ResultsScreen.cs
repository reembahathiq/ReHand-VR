using System.Collections;
using System.IO;
using ReHand.Core;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Results scene (04_Results): a short, encouraging summary for the patient with Noor beside it,
    /// and three buttons (pointed at with the ray):
    ///   - "التقرير الكامل": opens the full session report (ReportPanel) for the therapist;
    ///   - "أرسله للأخصائي": saves a copy of this session's JSON + CSV in sessions/for_therapist/
    ///     (option A: no network, no email, nothing typed). Noor confirms;
    ///   - "اسمع الملخص": Noor says the summary again.
    /// Numbers come straight from SessionReport; Noor only says fixed, recorded lines (no AI numbers).
    /// Built by ReHand > Build Results Scene; all fields are wired by the builder.
    /// </summary>
    public class ResultsScreen : MonoBehaviour
    {
        [Header("Summary texts")]
        [SerializeField] ArabicText title;
        [SerializeField] ArabicText tasksValue;
        [SerializeField] ArabicText xpValue;
        [SerializeField] ArabicText minutesValue;
        [SerializeField] ArabicText bestValue;
        [SerializeField] ArabicText roomsLine;
        [SerializeField] ArabicText statusLine;

        [Header("Buttons")]
        [SerializeField] ArabicText reportButtonLabel;
        [SerializeField] ArabicText sendButtonLabel;
        [Tooltip("Label of the 'حركتي' button (hand-path replay).")]
        [SerializeField] ArabicText motionButtonLabel;

        [Header("Other")]
        [SerializeField] NoorAvatar noor;
        [Tooltip("Where the full report appears (beside the summary).")]
        [SerializeField] Transform reportAnchor;

        [Header("Rig (this scene has no RoomFlow)")]
        [SerializeField] Unity.XR.CoreUtils.XROrigin xrOrigin;
        [Tooltip("Floor point under the patient's eyes, facing the board.")]
        [SerializeField] Transform seatPoint;
        [Tooltip("Black fader on the camera; starts black, so this scene must fade in itself.")]
        [SerializeField] ScreenFader fader;

        SessionData m_Data;
        bool m_Sent;

        public const string TherapistFolderName = "for_therapist";

        IEnumerator Start()
        {
            m_Data = SessionReport.IsStarted && SessionReport.Data.tasks.Count > 0 ? SessionReport.Data : SessionReport.LoadLatest();
            if (SessionReport.IsStarted) SessionReport.Save(); // final duration
            Fill();
            ReportPanel.Hide();

            // Scenes saved before these fields existed have them empty: find them, so the black fader
            // (it starts black) is always faded in and the patient is seated in front of the board.
            if (fader == null) fader = FindFirstObjectByType<ScreenFader>(FindObjectsInactive.Include);
            if (xrOrigin == null) xrOrigin = FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (seatPoint == null)
            {
                var seat = GameObject.Find("SeatPoint");
                if (seat != null) seatPoint = seat.transform;
            }
            if (fader == null) Debug.LogWarning("[ResultsScreen] No ScreenFader in the scene.");

            // Seat the patient in front of the board, then fade in (like RoomFlow does in the rooms).
            yield return null; // first tracked camera pose
            if (fader != null) fader.SetBlack();
            if (xrOrigin != null && seatPoint != null) ReHand.Tasks.RoomFlow.PlaceRig(xrOrigin, seatPoint);
            if (fader != null) yield return fader.FadeIn();

            StartCoroutine(SpeakSummary(0.6f));
        }

        // ---------- Buttons ----------

        /// <summary>"حركتي" button: the hand-path panel (best attempt of each task, replay, 3D download).</summary>
        public void ToggleMotionReplay()
        {
            if (m_Replay != null && m_Replay.IsVisible)
            {
                m_Replay.Hide();
                Set(motionButtonLabel, "حركتي");
                return;
            }
            if (ReportPanel.IsVisible)
            {
                ReportPanel.Hide();
                Set(reportButtonLabel, "التقرير الكامل");
            }
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : transform.position - transform.forward;
            Vector3 pos = reportAnchor != null ? reportAnchor.position : transform.position + transform.right * 0.9f;
            if (m_Replay == null) m_Replay = MotionReplayView.Create(pos, eye);
            m_Replay.Show();
            Set(motionButtonLabel, "إخفاء الحركة");
            Say("RES_MOTION");
        }

        MotionReplayView m_Replay;

        public void ToggleFullReport()
        {
            if (ReportPanel.IsVisible)
            {
                ReportPanel.Hide();
                Set(reportButtonLabel, "التقرير الكامل");
                return;
            }
            if (m_Replay != null && m_Replay.IsVisible)
            {
                m_Replay.Hide();
                Set(motionButtonLabel, "حركتي");
            }
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : transform.position - transform.forward;
            // The report is 1.2 m wide (two columns): a little farther right so it never covers the board.
            Vector3 pos = (reportAnchor != null ? reportAnchor.position : transform.position + transform.right * 0.9f)
                          + transform.right * 0.25f;
            ReportPanel.ShowAt(pos, eye);
            Set(reportButtonLabel, "إخفاء التقرير");
            Say("RES_REPORT_OPEN");
        }

        public void SendToTherapist()
        {
            if (m_Data == null || m_Data.tasks.Count == 0)
            {
                Set(statusLine, "لا توجد نتائج لإرسالها بعد.");
                return;
            }
            if (m_Sent)
            {
                Say("RES_SENT");
                return;
            }
            if (CopyForTherapist(out string folder))
            {
                m_Sent = true;
                Set(sendButtonLabel, "تم الإرسال");
                Set(statusLine, "حُفظ التقرير وجاهز لمراجعة الأخصائي.");
                Debug.Log($"[ResultsScreen] Report copied for the therapist: {folder}");
                Say("RES_SENT");
            }
            else
            {
                Set(statusLine, "تعذّر حفظ التقرير. أخبر الأخصائي.");
            }
        }

        public void ReadSummaryAgain() => StartCoroutine(SpeakSummary(0f));

        /// <summary>"تصدير إكسل" button: saves an Excel-ready table in the device's Downloads/ReHand folder.</summary>
        public void ExportExcel()
        {
            if (m_Data == null || m_Data.tasks.Count == 0)
            {
                Set(statusLine, "لا توجد نتائج لتصديرها بعد.");
                return;
            }
            if (ReportExporter.Export(m_Data, out string path))
            {
                bool downloads = path.Replace('\\', '/').Contains("/Download");
                Set(statusLine, downloads ? "حُفظ ملف الإكسل في مجلد التنزيلات."
                                          : "حُفظ ملف الإكسل في مجلد التقارير على الجهاز.");
                Say("RES_EXPORTED");
            }
            else Set(statusLine, "تعذّر حفظ ملف الإكسل. أخبر الأخصائي.");
        }

        // ---------- Content ----------

        void Fill()
        {
            Set(title, "ملخص جلستك اليوم");
            if (m_Data == null)
            {
                Set(tasksValue, "0");
                Set(xpValue, "0");
                Set(minutesValue, "0");
                Set(bestValue, "-");
                Set(roomsLine, "لا توجد نتائج بعد.");
                Set(statusLine, "");
                return;
            }

            Count(m_Data, out int done, out int total, out _);
            Set(tasksValue, $"{done} / {total}");
            Set(xpValue, $"+{m_Data.totalXP}");
            Set(minutesValue, $"{Mathf.Max(1, Mathf.RoundToInt(m_Data.durationMinutes))} د");
            float best = BestValue(m_Data, "shoulderElevationDeg");
            Set(bestValue, best > 0f ? $"{best:0}°" : "-");
            Set(roomsLine, RoomsText(m_Data));
            Set(statusLine, m_Data.stoppedByPatient ? "أوقفت الجلسة بنفسك، وهذا قرار صحيح. أُبلغ الأخصائي."
                          : m_Data.stoppedEarly ? "توقفت الجلسة مبكراً للراحة، وهذا صحيح تماماً." : "");
        }

        IEnumerator SpeakSummary(float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            if (noor == null) noor = NoorAvatar.Instance;
            if (noor == null) yield break;

            yield return noor.SayAndWait("RES_WELCOME");
            if (m_Data == null) yield break;
            Count(m_Data, out int done, out int total, out int review);
            if (m_Data.stoppedEarly) yield return noor.SayAndWait("RES_STOPPED");
            else if (total > 0 && done == total) yield return noor.SayAndWait("RES_ALL_DONE");
            else yield return noor.SayAndWait("RES_SOME_DONE");
            if (review > 0) yield return noor.SayAndWait("RES_REVIEW");
            yield return noor.SayAndWait("RES_BUTTONS");
        }

        void Say(string id)
        {
            if (noor == null) noor = NoorAvatar.Instance;
            if (noor != null) noor.Say(id);
        }

        /// <summary>Task counts without the calibration (CAL).</summary>
        static void Count(SessionData d, out int done, out int total, out int review)
        {
            done = total = review = 0;
            foreach (var t in d.tasks)
            {
                if (t.taskId == "CAL") continue;
                total++;
                if (t.success) done++;
                if (t.needsTherapistReview) review++;
            }
        }

        static float BestValue(SessionData d, string key)
        {
            float best = 0f;
            foreach (var t in d.tasks)
                foreach (var b in t.bestValues)
                    if (b.key == key && b.value > best) best = b.value;
            return best;
        }

        /// <summary>"المطبخ مكتمل   الحديقة 2 / 3" (done / played per room).</summary>
        static string RoomsText(SessionData d)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var (key, name) in new[] { ("Kitchen", "المطبخ"), ("Garden", "الحديقة"), ("Bedroom", "غرفة النوم") })
            {
                int done = 0, played = 0;
                foreach (var t in d.tasks)
                {
                    if (t.taskId == "CAL" || t.sceneName == null || !t.sceneName.Contains(key)) continue;
                    played++;
                    if (t.success) done++;
                }
                if (played == 0) continue;
                if (sb.Length > 0) sb.Append("     ");
                sb.Append(name).Append(' ').Append(done == played ? "مكتمل" : $"{done} / {played}");
            }
            return sb.Length > 0 ? sb.ToString() : "";
        }

        /// <summary>Copies the session JSON + CSV into sessions/for_therapist/ (the newest session if none is in memory).</summary>
        static bool CopyForTherapist(out string folder)
        {
            folder = Path.Combine(SessionReport.FolderPath, TherapistFolderName);
            try
            {
                string json = SessionReport.FilePath;
                if (json == null || !File.Exists(json))
                {
                    if (!Directory.Exists(SessionReport.FolderPath)) return false;
                    var files = Directory.GetFiles(SessionReport.FolderPath, "session_*.json");
                    if (files.Length == 0) return false;
                    System.Array.Sort(files, System.StringComparer.Ordinal);
                    json = files[files.Length - 1];
                }
                Directory.CreateDirectory(folder);
                File.Copy(json, Path.Combine(folder, Path.GetFileName(json)), true);
                string csv = Path.ChangeExtension(json, ".csv");
                if (File.Exists(csv)) File.Copy(csv, Path.Combine(folder, Path.GetFileName(csv)), true);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[ResultsScreen] Could not copy the report. {e.Message}");
                return false;
            }
        }

        static void Set(ArabicText t, string s)
        {
            if (t != null) t.SetText(s);
        }
    }
}
