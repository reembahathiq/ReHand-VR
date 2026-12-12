using System;
using System.Collections.Generic;

namespace ReHand.Core
{
    /// <summary>Everything SessionReport saves to JSON for the therapist and the Results scene.</summary>
    [Serializable]
    public class SessionData
    {
        public string startedAtUtc;
        public string endedAtUtc;
        public float durationMinutes;
        public string affectedSide;
        public int totalXP;
        public bool stoppedEarly;
        public string stopReason;

        // Red "إيقاف" button (SessionStopButton): an alert for the therapist.
        public bool stoppedByPatient;
        public string stoppedAtUtc;
        public float stoppedAtMinute;
        public string stoppedDuringTaskId;    // "CAL" = calibration, "" = between tasks
        public string stoppedDuringTaskName;

        // NoorCoach (AI): how often the AI answered and how often the fixed line was used instead.
        public int noorCoachReplies;
        public int noorCoachFallbacks;
        /// <summary>"time | event | task | ai/fallback (reason) | ms | text" per reply.</summary>
        public List<string> noorCoachLog = new List<string>();
        /// <summary>Notes the therapist typed in the Noor chat ("سجّلي ملاحظة"): "HH:mm | text". Never sent to the AI.</summary>
        public List<string> therapistNotes = new List<string>();
        public List<TaskResult> tasks = new List<TaskResult>();
    }
}
