using System;
using System.IO;
using UnityEngine;

namespace ReHand.Core
{
    /// <summary>
    /// The patient's baseline, measured once in the living-room calibration.
    /// Stored as JSON in Application.persistentDataPath/patient_profile.json.
    /// No names or personal data are stored here, only movement baselines.
    ///
    /// Use PatientProfile.Current anywhere. If no calibration exists yet it
    /// returns safe defaults (isCalibrated = false).
    /// SHARED CONTRACT: change only with the whole team's agreement.
    /// </summary>
    [Serializable]
    public class PatientProfile
    {
        public const string FileName = "patient_profile.json";

        // ---------- General ----------
        [Tooltip("Arm that is trained (chosen in the living room). Only this hand counts in the tasks.")]
        public bool affectedHandIsRight = true;

        /// <summary>Same as affectedHandIsRight, as an enum (not saved separately).</summary>
        public HandSide affectedSide
        {
            get => affectedHandIsRight ? HandSide.Right : HandSide.Left;
            set => affectedHandIsRight = value == HandSide.Right;
        }

        /// <summary>Arabic name of the trained hand: "اليمنى" / "اليسرى".</summary>
        public string AffectedHandArabic => affectedHandIsRight ? "اليمنى" : "اليسرى";

        public bool isCalibrated = false;
        public string calibratedAtUtc = "";

        // ---------- Shoulder (RehabMath.ShoulderElevation, 0 = arm down, 180 = straight up) ----------
        [Tooltip("Highest comfortable forward arm lift, degrees.")]
        public float maxShoulderElevationDeg = 85f;

        [Tooltip("Highest comfortable side arm lift (abduction), degrees.")]
        public float maxSideElevationDeg = 70f;

        // ---------- Reach ----------
        [Tooltip("Longest comfortable reach, shoulder to hand, metres (without leaning the trunk).")]
        public float maxReachM = 0.55f;

        // ---------- Forearm rotation (RehabMath.WristRoll: 0 = thumb up, +90 = palm up, -90 = palm down) ----------
        public float maxSupinationDeg = 60f;
        public float maxPronationDeg = 60f;

        // ---------- Hand ----------
        [Tooltip("Highest hand closure reached, 0-1 (finger curl with hands, grip button with controllers). Not force.")]
        public float gripClosureMax = 0.8f;

        [Tooltip("Smallest thumb-index distance reached, cm.")]
        public float minPinchCm = 1.5f;

        // ---------- Posture (in XR Origin 'Camera Offset' space, so it survives moving the rig) ----------
        public Vector3 neutralHeadLocal = new Vector3(0f, 1.2f, 0f);
        public Vector3 neutralHeadForwardLocal = Vector3.forward;

        // ---------- Static access ----------
        static PatientProfile s_Current;

        /// <summary>The active profile. Loads from disk the first time, or gives defaults.</summary>
        public static PatientProfile Current
        {
            get
            {
                if (s_Current == null)
                    s_Current = LoadOrDefault();
                return s_Current;
            }
        }

        public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        public static bool HasSavedProfile => File.Exists(FilePath);

        /// <summary>Loads the saved profile, or returns a new default one if none/invalid.</summary>
        public static PatientProfile LoadOrDefault()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loaded = JsonUtility.FromJson<PatientProfile>(File.ReadAllText(FilePath));
                    if (loaded != null)
                        return loaded;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PatientProfile] Could not read profile, using defaults. {e.Message}");
            }
            return new PatientProfile();
        }

        /// <summary>Replace the active profile (e.g. after calibration) without saving.</summary>
        public static void SetCurrent(PatientProfile profile)
        {
            s_Current = profile ?? new PatientProfile();
        }

        /// <summary>Saves this profile to disk and makes it the active one.</summary>
        public void Save()
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
                s_Current = this;
                Debug.Log($"[PatientProfile] Saved to {FilePath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[PatientProfile] Could not save profile. {e.Message}");
            }
        }

        public PatientProfile Clone()
        {
            return JsonUtility.FromJson<PatientProfile>(JsonUtility.ToJson(this));
        }

        // Reset static state when entering play mode with domain reload disabled.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Current = null;
        }
    }
}
