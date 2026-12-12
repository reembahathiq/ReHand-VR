using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ReHand.Core
{
    /// <summary>
    /// Difficulty set by the therapist. Levels are a % of the patient's baseline
    /// (PatientProfile). The game may lower a task one level after 3 failed
    /// attempts, never below minLevel. The AI never changes these numbers.
    /// Create: Assets > Create > ReHand > Therapist Settings.
    /// </summary>
    [CreateAssetMenu(menuName = "ReHand/Therapist Settings", fileName = "TherapistSettings")]
    public class TherapistSettings : ScriptableObject
    {
        [Tooltip("Level n uses levelPercents[n-1] % of the baseline. Level 1 = easiest.")]
        public float[] levelPercents = { 50f, 60f, 70f, 80f, 90f, 100f };

        [Tooltip("Used for tasks that are not in the list below.")]
        [Min(1)] public int defaultStartLevel = 3;
        [Min(1)] public int defaultMinLevel = 1;

        public List<TaskLevelSetting> tasks = new List<TaskLevelSetting>();

        [Header("Session")]
        public float sessionLimitMinutes = 15f;
        public float restReminderMinutes = 5f;

        public int MaxLevel => Mathf.Max(1, levelPercents != null ? levelPercents.Length : 1);

        // ---------- Pre-session screen (SessionSetupScreen) ----------
        // On the headset a ScriptableObject cannot be saved, so the therapist's choices (task on/off, start
        // level) are also written to persistentDataPath/therapist_settings.json and read back the first time
        // the settings are used in a run. In the Editor they are also kept in this asset.

        public const string DeviceFileName = "therapist_settings.json";

        [Serializable]
        class DeviceCopy
        {
            public List<TaskLevelSetting> tasks = new List<TaskLevelSetting>();
        }

        static readonly HashSet<TherapistSettings> s_Loaded = new HashSet<TherapistSettings>();

        public static string DeviceFilePath => Path.Combine(Application.persistentDataPath, DeviceFileName);

        public bool IsTaskEnabled(string taskId)
        {
            LoadDeviceCopyOnce();
            var s = Find(taskId);
            return s == null || s.enabled;
        }

        public void SetTaskEnabled(string taskId, bool on) => FindOrAdd(taskId).enabled = on;

        public void SetStartLevel(string taskId, int level)
        {
            var s = FindOrAdd(taskId);
            s.startLevel = Mathf.Clamp(level, Mathf.Clamp(s.minLevel, 1, MaxLevel), MaxLevel);
        }

        /// <summary>Saves the task choices on the device (and in this asset in the Editor).</summary>
        public void SaveDeviceCopy()
        {
            try
            {
                File.WriteAllText(DeviceFilePath, JsonUtility.ToJson(new DeviceCopy { tasks = tasks }, true));
                Debug.Log($"[TherapistSettings] Saved to {DeviceFilePath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[TherapistSettings] Could not save. {e.Message}");
            }
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        void LoadDeviceCopyOnce()
        {
            if (!Application.isPlaying || s_Loaded.Contains(this)) return;
            s_Loaded.Add(this);
            try
            {
                if (!File.Exists(DeviceFilePath)) return;
                var copy = JsonUtility.FromJson<DeviceCopy>(File.ReadAllText(DeviceFilePath));
                if (copy?.tasks == null) return;
                foreach (var saved in copy.tasks)
                {
                    if (saved == null || string.IsNullOrEmpty(saved.taskId)) continue;
                    var s = FindOrAdd(saved.taskId);
                    s.startLevel = saved.startLevel;
                    s.minLevel = saved.minLevel;
                    s.enabled = saved.enabled;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TherapistSettings] Could not read {DeviceFileName}. {e.Message}");
            }
        }

        TaskLevelSetting FindOrAdd(string taskId)
        {
            var s = Find(taskId);
            if (s != null) return s;
            if (tasks == null) tasks = new List<TaskLevelSetting>();
            s = new TaskLevelSetting { taskId = taskId, startLevel = defaultStartLevel, minLevel = defaultMinLevel };
            tasks.Add(s);
            return s;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_Loaded.Clear();

        // ---------- Levels ----------

        public int GetStartLevel(string taskId)
        {
            LoadDeviceCopyOnce();
            var s = Find(taskId);
            int level = s != null ? s.startLevel : defaultStartLevel;
            return Mathf.Clamp(level, GetMinLevel(taskId), MaxLevel);
        }

        public int GetMinLevel(string taskId)
        {
            LoadDeviceCopyOnce();
            var s = Find(taskId);
            int level = s != null ? s.minLevel : defaultMinLevel;
            return Mathf.Clamp(level, 1, MaxLevel);
        }

        /// <summary>Percent of baseline for a level (1-based).</summary>
        public float GetPercent(int level)
        {
            if (levelPercents == null || levelPercents.Length == 0)
                return 100f;
            return levelPercents[Mathf.Clamp(level, 1, levelPercents.Length) - 1];
        }

        TaskLevelSetting Find(string taskId)
        {
            if (tasks == null) return null;
            foreach (var t in tasks)
                if (t != null && t.taskId == taskId)
                    return t;
            return null;
        }
    }
}
