using System;
using System.Collections.Generic;

namespace ReHand.Core
{
    /// <summary>
    /// All hand paths of one session (every attempt of every task). Saved by SessionReport beside the
    /// session report as sessions/motion_yyyyMMdd_HHmmss.json (same time stamp as session_*.json).
    /// </summary>
    [Serializable]
    public class MotionLog
    {
        public string sessionStartedAtUtc;
        public float sampleIntervalSeconds = 0.05f;
        public List<MotionTrack> tracks = new List<MotionTrack>();

        /// <summary>
        /// Best attempt of each task, in the order the tasks were played:
        /// the successful attempt if there is one, otherwise the attempt with the highest shoulder lift.
        /// </summary>
        public List<MotionTrack> BestPerTask()
        {
            var order = new List<string>();
            var best = new Dictionary<string, MotionTrack>();
            foreach (var t in tracks)
            {
                if (t == null || t.SampleCount < 3) continue;
                string key = t.sceneName + "/" + t.taskId;
                if (!best.TryGetValue(key, out var b)) { best[key] = t; order.Add(key); continue; }
                bool better = t.success && !b.success
                    || t.success == b.success && t.maxShoulderElevationDeg > b.maxShoulderElevationDeg;
                if (better) best[key] = t;
            }
            var list = new List<MotionTrack>();
            foreach (var k in order) list.Add(best[k]);
            return list;
        }
    }
}
