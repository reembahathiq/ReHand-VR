using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReHand.UI
{
    /// <summary>
    /// Very soft background sound for each scene, generated in code (no audio files, no downloads):
    ///   Garden      – slow sea waves + birds
    ///   Kitchen     – quiet room tone + distant birds outside the window
    ///   Living room, Bedroom, Results – quiet room tone + rare distant birds
    /// It is 2D (not in a place) and much quieter than Noor. While Noor speaks it goes down even more
    /// (ducking), so it never covers her voice. Created automatically in every scene; nothing to wire.
    /// Editor test key F9 turns it on/off (EditorTestKeys).
    /// </summary>
    public class AmbientSoundscape : MonoBehaviour
    {
        public static AmbientSoundscape Instance { get; private set; }

        /// <summary>Global on/off (e.g. a settings menu or the F9 test key).</summary>
        public static bool Muted;

        // Loudness (AudioSource.volume). The sound itself peaks around 0.5, so these are really soft.
        const float GardenVolume = 0.10f;
        const float IndoorVolume = 0.06f;
        const float MusicVolume = 0.045f;   // living room music: barely there
        const float DuckFactor = 0.3f;      // while Noor speaks: 30 % of the normal volume
        const float FadeSpeed = 0.25f;      // volume units per second (smooth, no jumps)

        struct Profile
        {
            public float waves;              // 0..1 sea waves
            public float birds;              // 0..1 bird loudness
            public float birdGapMin, birdGapMax;
            public float birdBrightness;     // 1 = near and clear, lower = distant (muffled)
            public float roomTone;           // 0..1 soft low hum of a quiet house
            public float music;              // 0..1 calm music (slow warm chords + a soft bell now and then)
        }

        // Music: 4 calm chords, 8 s each, overlapping fades (Cmaj7, Am7, Fmaj7, G6), and a soft bell.
        static readonly float[][] k_Chords =
        {
            new[] { 130.81f, 164.81f, 196.00f, 246.94f },
            new[] { 110.00f, 130.81f, 164.81f, 196.00f },
            new[] { 87.31f, 110.00f, 130.81f, 164.81f },
            new[] { 98.00f, 123.47f, 146.83f, 164.81f },
        };
        static readonly float[] k_Bell = { 523.25f, 587.33f, 659.25f, 783.99f, 880.00f }; // C major pentatonic
        const float ChordSeconds = 8f;
        readonly float[] m_PadPhase = new float[16];
        float m_BellPhase, m_BellFreq, m_BellAmp;
        long m_NextBell;

        AudioSource m_Source;
        float m_BaseVolume;

        // ---- audio-thread state (only touched in OnAudioRead) ----
        Profile m_P;
        int m_Rate;
        long m_Sample;
        readonly System.Random m_Rng = new System.Random(1234);
        float m_Low1, m_Low2, m_Room;
        // bird song: a few short whistles (notes) with a frequency sweep
        long m_NextSong;
        int m_NotesLeft;
        long m_NoteStart, m_NoteLen, m_NextNote;
        float m_F0, m_F1, m_BirdPhase, m_BirdLp, m_SongGain;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Instance != null) return;
            var go = new GameObject("AmbientSoundscape");
            DontDestroyOnLoad(go);
            go.AddComponent<AmbientSoundscape>();
        }

        void Awake()
        {
            Instance = this;
            m_Rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            m_Source = gameObject.AddComponent<AudioSource>();
            m_Source.spatialBlend = 0f;   // background, everywhere
            m_Source.loop = true;
            m_Source.playOnAwake = false;
            m_Source.priority = 200;      // lower priority than Noor and task sounds
            m_Source.volume = 0f;
            // Streamed clip: samples are made on demand by OnAudioRead, endlessly.
            m_Source.clip = AudioClip.Create("Ambient", m_Rate * 10, 1, m_Rate, true, OnAudioRead);
            SceneManager.sceneLoaded += OnSceneLoaded;
            ApplyScene(SceneManager.GetActiveScene().name);
            m_Source.Play();
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            m_Source.volume = 0f; // fade in again in the new scene
            ApplyScene(scene.name);
        }

        void ApplyScene(string sceneName)
        {
            var p = new Profile();
            if (sceneName.Contains("Garden"))
            {
                p.waves = 1f; p.birds = 1f; p.birdGapMin = 2f; p.birdGapMax = 6f; p.birdBrightness = 1f; p.roomTone = 0f;
                m_BaseVolume = GardenVolume;
            }
            else if (sceneName.Contains("Kitchen"))
            {
                p.waves = 0f; p.birds = 0.6f; p.birdGapMin = 6f; p.birdGapMax = 14f; p.birdBrightness = 0.45f; p.roomTone = 0.6f;
                m_BaseVolume = IndoorVolume;
            }
            else if (sceneName.Contains("LivingRoom"))
            {
                // Living room: very soft calm music, a faint room tone, no birds.
                p.music = 1f; p.roomTone = 0.15f;
                m_BaseVolume = MusicVolume;
            }
            else
            {
                // Bedroom, results, sandboxes.
                p.waves = 0f; p.birds = 0.45f; p.birdGapMin = 9f; p.birdGapMax = 20f; p.birdBrightness = 0.4f; p.roomTone = 0.6f;
                m_BaseVolume = IndoorVolume;
            }
            m_P = p; // a struct copy: the audio thread reads it as a whole
            m_NextSong = m_Sample + (long)(m_Rate * 1.5f);
        }

        void Update()
        {
            // Ducking: quieter while Noor speaks; smooth fades.
            var noor = NoorAvatar.Instance;
            bool noorSpeaking = noor != null && noor.IsSpeaking;
            float target = Muted ? 0f : m_BaseVolume * (noorSpeaking ? DuckFactor : 1f);
            m_Source.volume = Mathf.MoveTowards(m_Source.volume, target, FadeSpeed * Time.unscaledDeltaTime * (noorSpeaking ? 2f : 1f));
        }

        // ---------- Sound generation (audio thread) ----------

        void OnAudioRead(float[] data)
        {
            var p = m_P;
            float dt = 1f / m_Rate;
            // One-pole low-pass coefficients.
            float aLow = 1f - Mathf.Exp(-2f * Mathf.PI * 180f * dt);   // deep rumble of waves
            float aBand = 1f - Mathf.Exp(-2f * Mathf.PI * 900f * dt);  // foam / hiss
            float aRoom = 1f - Mathf.Exp(-2f * Mathf.PI * 90f * dt);   // room tone
            float aBird = 1f - Mathf.Exp(-2f * Mathf.PI * Mathf.Lerp(1500f, 9000f, p.birdBrightness) * dt);

            for (int i = 0; i < data.Length; i++, m_Sample++)
            {
                float t = m_Sample * dt;
                float noise = (float)(m_Rng.NextDouble() * 2.0 - 1.0);
                float s = 0f;

                // Sea waves: filtered noise with a slow swell (two overlapping rhythms, ~9 s and ~13 s).
                if (p.waves > 0f)
                {
                    m_Low1 += aLow * (noise - m_Low1);
                    m_Low2 += aBand * (noise - m_Low2);
                    float foam = m_Low2 - m_Low1;
                    float sw1 = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * t / 9f);
                    float sw2 = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * t / 13f + 1.7f);
                    float swell = 0.25f + 0.75f * sw1 * sw1 * (0.6f + 0.4f * sw2);
                    s += p.waves * swell * (m_Low1 * 2.2f + foam * 0.5f * swell);
                }

                // Quiet room tone (a calm house).
                if (p.roomTone > 0f)
                {
                    m_Room += aRoom * (noise - m_Room);
                    s += p.roomTone * m_Room * 1.2f;
                }

                // Birds: songs of 2–5 short whistles, then a pause.
                if (p.birds > 0f) s += p.birds * Bird(p, aBird);

                if (p.music > 0f) s += p.music * Music(t);

                data[i] = Mathf.Clamp(s, -1f, 1f) * 0.5f;
            }
        }

        /// <summary>One sample of the calm music at time t (s).</summary>
        float Music(float t)
        {
            float loop = ChordSeconds * k_Chords.Length;
            float tl = t % loop;
            float pad = 0f;
            for (int c = 0; c < k_Chords.Length; c++)
            {
                // Chord c sounds from c·8 s to (c+1)·8 s with 2 s cross-fades (wrapped around the loop).
                float local = tl - c * ChordSeconds;
                if (local < -loop / 2f) local += loop;
                if (local > loop / 2f) local -= loop;
                float g = Mathf.Clamp01((local + 1f) / 2f) * Mathf.Clamp01((ChordSeconds + 1f - local) / 2f);
                g = g * g * (3f - 2f * g); // smooth
                for (int v = 0; v < 4; v++)
                {
                    int k = c * 4 + v;
                    m_PadPhase[k] += 2f * Mathf.PI * k_Chords[c][v] / m_Rate;
                    if (m_PadPhase[k] > 2f * Mathf.PI) m_PadPhase[k] -= 2f * Mathf.PI;
                    if (g <= 0f) continue;
                    float ph = m_PadPhase[k];
                    pad += g * (Mathf.Sin(ph) + 0.22f * Mathf.Sin(2f * ph)); // warm: a little second harmonic
                }
            }
            pad *= 0.11f * (0.9f + 0.1f * Mathf.Sin(2f * Mathf.PI * t * 0.2f)); // slow breathing

            // Soft bell every 3–7 s, fading over ~3 s.
            if (m_Sample >= m_NextBell)
            {
                m_BellFreq = k_Bell[m_Rng.Next(k_Bell.Length)];
                m_BellAmp = 0.09f + 0.05f * (float)m_Rng.NextDouble();
                m_NextBell = m_Sample + (long)(m_Rate * (3f + 4f * (float)m_Rng.NextDouble()));
            }
            m_BellAmp *= 1f - 1f / (m_Rate * 1.1f);
            m_BellPhase += 2f * Mathf.PI * m_BellFreq / m_Rate;
            if (m_BellPhase > 2f * Mathf.PI) m_BellPhase -= 2f * Mathf.PI;
            float bell = m_BellAmp * (Mathf.Sin(m_BellPhase) + 0.12f * Mathf.Sin(2f * m_BellPhase));

            return pad + bell;
        }

        float Bird(Profile p, float aBird)
        {
            if (m_NotesLeft == 0 && m_Sample >= m_NextSong)
            {
                m_NotesLeft = 2 + m_Rng.Next(4);
                m_NextNote = m_Sample;
                m_SongGain = 0.5f + 0.5f * (float)m_Rng.NextDouble(); // near / far bird
            }
            if (m_NotesLeft > 0 && m_Sample >= m_NextNote && m_NoteLen == 0)
            {
                m_NoteStart = m_Sample;
                m_NoteLen = (long)(m_Rate * (0.06f + 0.12f * (float)m_Rng.NextDouble()));
                m_F0 = 2600f + 2200f * (float)m_Rng.NextDouble();
                m_F1 = m_F0 * (0.75f + 0.6f * (float)m_Rng.NextDouble()); // up or down sweep
            }

            float outS = 0f;
            if (m_NoteLen > 0)
            {
                float u = (m_Sample - m_NoteStart) / (float)m_NoteLen;
                if (u >= 1f)
                {
                    m_NoteLen = 0;
                    m_NotesLeft--;
                    m_NextNote = m_Sample + (long)(m_Rate * (0.04f + 0.1f * (float)m_Rng.NextDouble()));
                    if (m_NotesLeft == 0)
                        m_NextSong = m_Sample + (long)(m_Rate * Mathf.Lerp(p.birdGapMin, p.birdGapMax, (float)m_Rng.NextDouble()));
                }
                else
                {
                    float f = Mathf.Lerp(m_F0, m_F1, u) * (1f + 0.04f * Mathf.Sin(2f * Mathf.PI * 30f * u)); // small trill
                    m_BirdPhase += 2f * Mathf.PI * f / m_Rate;
                    if (m_BirdPhase > 2f * Mathf.PI) m_BirdPhase -= 2f * Mathf.PI;
                    float env = Mathf.Sin(Mathf.PI * u);
                    outS = Mathf.Sin(m_BirdPhase) * env * env * 0.35f * m_SongGain;
                }
            }
            // Distant birds sound muffled (behind a window).
            m_BirdLp += aBird * (outS - m_BirdLp);
            return m_BirdLp;
        }
    }
}
