using System;
using System.Collections.Generic;

namespace ReHand.Core
{
    /// <summary>Result of one task in one session. Written by TaskBase, stored by SessionReport.</summary>
    [Serializable]
    public class TaskResult
    {
        public string taskId;
        public string taskName;
        public string sceneName;

        public bool success;
        public int attemptsUsed;          // all attempts, both rounds
        public int successOnAttempt;      // 1..3 in the round that succeeded, 0 = no success

        public int levelBefore;
        public int levelAfter;
        public float levelPercentBefore;
        public float levelPercentAfter;
        public bool loweredInSession;
        public bool needsTherapistReview;

        public float durationSeconds;
        public List<string> failReasons = new List<string>();
        public List<BestValue> bestValues = new List<BestValue>();
    }
}
