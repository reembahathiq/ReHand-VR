using System;
using UnityEngine;

namespace ReHand.Core
{
    /// <summary>Start level and minimum level of one task, set by the therapist.</summary>
    [Serializable]
    public class TaskLevelSetting
    {
        [Tooltip("Task id, e.g. K1, K2, G1, B1.")]
        public string taskId = "K1";

        [Tooltip("Level the task starts at (1 = easiest).")]
        [Min(1)] public int startLevel = 3;

        [Tooltip("The game may lower the task in-session, but never below this level.")]
        [Min(1)] public int minLevel = 1;

        [Tooltip("Off = the station is hidden and skipped this session (set on the pre-session screen).")]
        public bool enabled = true;
    }
}
