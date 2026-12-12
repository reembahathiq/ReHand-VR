using UnityEngine;

namespace ReHand.UI
{
    /// <summary>Small sounds generated in code, used when no audio file is assigned.</summary>
    public static class ProceduralAudio
    {
        static AudioClip s_Chime;

        /// <summary>Soft two-note "ding-ding" (≈0.7 s) for a completed movement.</summary>
        public static AudioClip Chime
        {
            get
            {
                if (s_Chime != null) return s_Chime;
                const int rate = 44100;
                float length = 0.75f;
                int n = (int)(rate * length);
                var data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)rate;
                    float a = Note(t, 0f, 880f);         // A5
                    float b = Note(t, 0.14f, 1318.5f);   // E6
                    data[i] = 0.35f * (a + b);
                }
                s_Chime = AudioClip.Create("Chime", n, 1, rate, false);
                s_Chime.SetData(data, 0);
                return s_Chime;
            }
        }

        static float Note(float t, float start, float freq)
        {
            float x = t - start;
            if (x < 0f) return 0f;
            float env = Mathf.Min(1f, x * 200f) * Mathf.Exp(-x * 6f);
            return env * (Mathf.Sin(2f * Mathf.PI * freq * x) + 0.3f * Mathf.Sin(4f * Mathf.PI * freq * x));
        }
    }
}
