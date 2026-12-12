using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace ReHand.Core
{
    /// <summary>
    /// Collects the results of the whole session (all scenes). Static, so it
    /// survives scene loads without a GameObject. Saved as JSON in
    /// Application.persistentDataPath/sessions/session_yyyyMMdd_HHmmss.json (+ the same name .csv)
    /// after every task and when the scene changes. Editor: ReHand > Open Reports Folder.
    /// </summary>
    public static class SessionReport
    {
        static SessionData s_Data;
        static float s_StartRealtime;
        static string s_FileName;

        /// <summary>Raised after a task result is added (Results screen, Noor, XP UI).</summary>
        public static event Action<TaskResult> TaskResultAdded;

        /// <summary>Raised when XP is given: (amount, reason).</summary>
        public static event Action<int, string> XPAwarded;

        public static bool IsStarted => s_Data != null;

        /// <summary>Current session data (starts a session if none yet).</summary>
        public static SessionData Data
        {
            get
            {
                BeginSessionIfNeeded();
                return s_Data;
            }
        }

        public static float ElapsedMinutes => IsStarted ? (Time.realtimeSinceStartup - s_StartRealtime) / 60f : 0f;

        public static string FolderPath => Path.Combine(Application.persistentDataPath, "sessions");

        public static string FilePath => s_FileName == null ? null : Path.Combine(FolderPath, s_FileName);

        public static void BeginSessionIfNeeded()
        {
            if (s_Data != null) return;

            var now = DateTime.UtcNow;
            s_Data = new SessionData
            {
                startedAtUtc = now.ToString("o"),
                affectedSide = PatientProfile.Current.affectedSide.ToString()
            };
            s_StartRealtime = Time.realtimeSinceStartup;
            s_FileName = $"session_{now:yyyyMMdd_HHmmss}.json";
        }

        public static void AddTaskResult(TaskResult result)
        {
            if (result == null) return;
            Data.tasks.Add(result);
            Save();
            TaskResultAdded?.Invoke(result);
        }

        /// <summary>XP rules: +10 correct slow rep, +5 steady, +20 personal best. Never for speed, never negative.</summary>
        public static void AddXP(int amount, string reason)
        {
            if (amount <= 0) return;
            Data.totalXP += amount;
            XPAwarded?.Invoke(amount, reason);
        }

        /// <summary>Safe end (pain word, time limit). Marks the session and saves.</summary>
        public static void StopEarly(string reason)
        {
            Data.stoppedEarly = true;
            Data.stopReason = reason;
            Save();
        }

        /// <summary>
        /// The patient pressed the red stop button. Saved at once with the time and the task, and flagged
        /// for the therapist (stopReason shows in the report panel, the Excel export and the Results screen).
        /// </summary>
        public static void PatientStopped(string taskId, string taskName)
        {
            var d = Data;
            d.stoppedByPatient = true;
            d.stoppedAtUtc = DateTime.UtcNow.ToString("o");
            d.stoppedAtMinute = ElapsedMinutes;
            d.stoppedDuringTaskId = taskId ?? "";
            d.stoppedDuringTaskName = taskName ?? "";
            string where = string.IsNullOrEmpty(taskName) ? "بين التمارين" : "أثناء " + taskName;
            StopEarly($"أوقف المريض الجلسة {where} بعد {Mathf.Max(1, Mathf.CeilToInt(d.stoppedAtMinute))} دقيقة");
        }

        /// <summary>One NoorCoach reply: AI text, or "fallback" (fixed line) with the reason. Saved at once.</summary>
        public static void LogNoorCoach(string eventName, string taskId, bool fallback, string reason, long ms, string text)
        {
            var d = Data;
            if (fallback) d.noorCoachFallbacks++; else d.noorCoachReplies++;
            d.noorCoachLog.Add($"{DateTime.UtcNow:HH:mm:ss} | {eventName} | {taskId} | " +
                               $"{(fallback ? "fallback" : "ai")} ({reason}) | {ms} ms | {text}");
            Save();
        }

        /// <summary>A note for the doctor (Noor chat). Saved at once; shown in the Excel export.</summary>
        public static void AddNote(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Data.therapistNotes.Add($"{DateTime.Now:HH:mm} | {text.Trim()}");
            Save();
        }

        // ---------- Hand paths (MotionRecorder) ----------

        static MotionLog s_Motion;

        /// <summary>Hand paths of this session (in memory), or null before the first attempt.</summary>
        public static MotionLog Motion => s_Motion;

        public static string MotionPath => s_FileName == null ? null
            : Path.Combine(FolderPath, s_FileName.Replace("session_", "motion_"));

        /// <summary>Adds the path of one finished attempt and saves motion_*.json.</summary>
        public static void AddMotionTrack(MotionTrack track)
        {
            if (track == null) return;
            BeginSessionIfNeeded();
            if (s_Motion == null) s_Motion = new MotionLog { sessionStartedAtUtc = s_Data.startedAtUtc };
            s_Motion.tracks.Add(track);
            try
            {
                Directory.CreateDirectory(FolderPath);
                File.WriteAllText(MotionPath, JsonUtility.ToJson(s_Motion));
            }
            catch (Exception e)
            {
                Debug.LogError($"[SessionReport] Could not save the hand paths. {e.Message}");
            }
        }

        /// <summary>Hand paths of this session, or of the newest saved session on this device.</summary>
        public static MotionLog LoadLatestMotion()
        {
            if (s_Motion != null && s_Motion.tracks.Count > 0) return s_Motion;
            try
            {
                if (!Directory.Exists(FolderPath)) return null;
                var files = Directory.GetFiles(FolderPath, "motion_*.json");
                if (files.Length == 0) return null;
                Array.Sort(files, StringComparer.Ordinal);
                return JsonUtility.FromJson<MotionLog>(File.ReadAllText(files[files.Length - 1]));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SessionReport] Could not read the hand paths. {e.Message}");
                return null;
            }
        }

        /// <summary>Same session as a table (one row per task), for Excel / the therapist.</summary>
        public static string CsvPath => FilePath == null ? null : Path.ChangeExtension(FilePath, ".csv");

        static bool s_LoggedPath;

        /// <summary>Writes session_*.json and session_*.csv (called after every task and on scene change).</summary>
        public static void Save()
        {
            if (s_Data == null) return;
            try
            {
                s_Data.endedAtUtc = DateTime.UtcNow.ToString("o");
                s_Data.durationMinutes = ElapsedMinutes;
                Directory.CreateDirectory(FolderPath);
                File.WriteAllText(FilePath, JsonUtility.ToJson(s_Data, true));
                // UTF-8 with BOM so Excel shows the Arabic task names correctly.
                File.WriteAllText(CsvPath, ToCsv(s_Data), new UTF8Encoding(true));
                if (!s_LoggedPath)
                {
                    s_LoggedPath = true;
                    Debug.Log($"[SessionReport] Saving to {FolderPath}");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[SessionReport] Could not save. {e.Message}");
            }
        }

        /// <summary>Newest saved session on this device (e.g. for the Results scene), or null.</summary>
        public static SessionData LoadLatest()
        {
            try
            {
                if (!Directory.Exists(FolderPath)) return null;
                var files = Directory.GetFiles(FolderPath, "session_*.json");
                if (files.Length == 0) return null;
                Array.Sort(files, StringComparer.Ordinal); // names are session_yyyyMMdd_HHmmss
                return JsonUtility.FromJson<SessionData>(File.ReadAllText(files[files.Length - 1]));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SessionReport] Could not read the latest session. {e.Message}");
                return null;
            }
        }

        public static string ToCsv(SessionData d)
        {
            var sb = new StringBuilder();
            sb.AppendLine("session_start_utc,affected_side,scene,task_id,task_name,success,success_on_attempt,attempts_used," +
                          "level_before,level_after,level_pct_before,level_pct_after,lowered_in_session,needs_therapist_review," +
                          "duration_s,best_values,fail_reasons,total_xp,stopped_early");
            var inv = CultureInfo.InvariantCulture;
            foreach (var t in d.tasks)
            {
                var best = new StringBuilder();
                foreach (var b in t.bestValues)
                {
                    if (best.Length > 0) best.Append("; ");
                    best.Append(b.key).Append('=').Append(b.value.ToString("0.##", inv));
                    if (!string.IsNullOrEmpty(b.unit)) best.Append(' ').Append(b.unit);
                }
                sb.Append(Csv(d.startedAtUtc)).Append(',')
                  .Append(Csv(d.affectedSide)).Append(',')
                  .Append(Csv(t.sceneName)).Append(',')
                  .Append(Csv(t.taskId)).Append(',')
                  .Append(Csv(t.taskName)).Append(',')
                  .Append(t.success ? "1" : "0").Append(',')
                  .Append(t.successOnAttempt).Append(',')
                  .Append(t.attemptsUsed).Append(',')
                  .Append(t.levelBefore).Append(',')
                  .Append(t.levelAfter).Append(',')
                  .Append(t.levelPercentBefore.ToString("0", inv)).Append(',')
                  .Append(t.levelPercentAfter.ToString("0", inv)).Append(',')
                  .Append(t.loweredInSession ? "1" : "0").Append(',')
                  .Append(t.needsTherapistReview ? "1" : "0").Append(',')
                  .Append(t.durationSeconds.ToString("0.0", inv)).Append(',')
                  .Append(Csv(best.ToString())).Append(',')
                  .Append(Csv(string.Join(" | ", t.failReasons))).Append(',')
                  .Append(d.totalXP).Append(',')
                  .Append(d.stoppedEarly ? "1" : "0")
                  .AppendLine();
            }
            return sb.ToString();
        }

        static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            bool quote = s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0;
            s = s.Replace("\"", "\"\"");
            return quote ? "\"" + s + "\"" : s;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Data = null;
            s_Motion = null;
            s_FileName = null;
            s_LoggedPath = false;
            TaskResultAdded = null;
            XPAwarded = null;
        }
    }
}
