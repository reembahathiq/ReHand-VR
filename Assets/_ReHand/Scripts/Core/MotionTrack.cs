using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ReHand.Core
{
    /// <summary>
    /// The path of the affected hand during ONE attempt of one task, sampled every 0.05 s by MotionRecorder.
    /// Positions are in the station's seat space (metres; x = right, y = up from the floor, z = forward),
    /// so every station's path looks the same however the room is turned.
    /// Samples are packed in one string "t x y z e;..." (t = seconds since the attempt began,
    /// e = shoulder elevation in degrees) to keep the JSON small.
    /// </summary>
    [Serializable]
    public class MotionTrack
    {
        public string taskId;
        public string taskName;
        public string sceneName;
        public int level;
        public int attempt;
        public bool success;
        public bool aborted;
        public float durationSeconds;
        public float maxShoulderElevationDeg;
        public float pathLengthM;
        public string samples = "";

        static readonly CultureInfo k_Inv = CultureInfo.InvariantCulture;

        [NonSerialized] StringBuilder m_Buffer;
        [NonSerialized] Vector3 m_Last;
        [NonSerialized] bool m_HasLast;

        /// <summary>Adds one sample while recording. Call Finish() at the end of the attempt.</summary>
        public void Add(float t, Vector3 seatLocal, float elevation)
        {
            if (m_Buffer == null) m_Buffer = new StringBuilder(samples);
            m_Buffer.Append(t.ToString("0.00", k_Inv)).Append(' ')
                    .Append(seatLocal.x.ToString("0.000", k_Inv)).Append(' ')
                    .Append(seatLocal.y.ToString("0.000", k_Inv)).Append(' ')
                    .Append(seatLocal.z.ToString("0.000", k_Inv)).Append(' ')
                    .Append(elevation.ToString("0.0", k_Inv)).Append(';');
            if (m_HasLast) pathLengthM += Vector3.Distance(m_Last, seatLocal);
            m_Last = seatLocal;
            m_HasLast = true;
            durationSeconds = t;
            maxShoulderElevationDeg = Mathf.Max(maxShoulderElevationDeg, elevation);
        }

        /// <summary>Writes the recorded samples into 'samples' (the saved field).</summary>
        public void Finish()
        {
            if (m_Buffer != null) samples = m_Buffer.ToString();
            m_Buffer = null;
        }

        /// <summary>Unpacks the samples into the given lists (cleared first).</summary>
        public void Decode(List<float> times, List<Vector3> positions, List<float> elevations)
        {
            times.Clear(); positions.Clear(); elevations.Clear();
            if (string.IsNullOrEmpty(samples)) return;
            foreach (var s in samples.Split(';'))
            {
                var p = s.Split(' ');
                if (p.Length < 5) continue;
                if (!float.TryParse(p[0], NumberStyles.Float, k_Inv, out float t)) continue;
                float.TryParse(p[1], NumberStyles.Float, k_Inv, out float x);
                float.TryParse(p[2], NumberStyles.Float, k_Inv, out float y);
                float.TryParse(p[3], NumberStyles.Float, k_Inv, out float z);
                float.TryParse(p[4], NumberStyles.Float, k_Inv, out float e);
                times.Add(t);
                positions.Add(new Vector3(x, y, z));
                elevations.Add(e);
            }
        }

        public int SampleCount
        {
            get
            {
                int n = 0;
                foreach (char c in samples) if (c == ';') n++;
                return n;
            }
        }
    }
}
