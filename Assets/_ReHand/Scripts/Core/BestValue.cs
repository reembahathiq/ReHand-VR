using System;

namespace ReHand.Core
{
    /// <summary>One best measured value of a task, e.g. "shoulderElevationDeg" = 92.</summary>
    [Serializable]
    public class BestValue
    {
        public string key;
        public float value;
        public string unit;
        public bool higherIsBetter = true;
    }
}
