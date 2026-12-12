using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// G2 – Pick the dates (overhead reach + grasp/release).
    /// Date bunches hang from the palm on the affected side, as high as the level asks
    /// (forward shoulder lift = baseline × level %). The patient reaches up, grabs a bunch, carries it down and puts it on the plate
    /// (the plate on the side table in front of the seat; the drop zone field is still called 'basket').
    /// Success: all bunches on the plate (MultiDropZone). Bunches already on the plate stay.
    /// Failed attempt: a bunch lands on the ground, or is left outside the plate.
    /// A bunch carried with trunk lean (> 10 cm) is not counted: it goes back to the palm.
    /// </summary>
    public class PickDatesTask : TaskBase
    {
        [Header("G2 objects")]
        [SerializeField] XRGrabInteractable[] bunches = new XRGrabInteractable[3];
        [Tooltip("Palm crown + hanging points. Pivot = where the middle bunch hangs. Moved for the patient at start.")]
        [SerializeField] Transform palmRig;
        [Tooltip("Plate drop zone (its acceptedObjects = the bunches' rigidbodies).")]
        [SerializeField] MultiDropZone basket;
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [SerializeField] AudioSource dropSound;
        [Tooltip("Optional: played once when a held bunch comes over the plate. Empty = a soft built-in chime.")]
        [SerializeField] AudioClip overPlateClip;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [SerializeField, Range(0.5f, 1f)] float reachFraction = 0.9f;
        [Tooltip("Hanging point: this far in front of the shoulder at most (m); the rest of the reach goes sideways. " +
                 "Large (0.6) = the bunches hang straight in front of the patient.")]
        [SerializeField] float forward = 0.6f;
        [Tooltip("Lowest arm lift for the bunches (deg from straight down). 135 = a little above the eyes, in front.")]
        [SerializeField] float minElevationDeg = 135f;
        [SerializeField] float maxElevationDeg = 160f;

        [Header("Rules")]
        [Tooltip("Below this height (m above the floor) a free bunch is 'on the ground'.")]
        [SerializeField] float groundHeight = 0.2f;
        [Tooltip("Released, not in the basket after this many seconds = failed.")]
        [SerializeField] float notInBasketSeconds = 3f;
        [Tooltip("Released this close to its hanging point = only re-gripping (m).")]
        [SerializeField] float regripRadius = 0.08f;
        [Tooltip("EDITOR ONLY (XR Device Simulator): the affected hand may grab a bunch with its ray. " +
                 "Ignored on the headset, where only a near grab counts.")]
        [SerializeField] bool allowRayGrabInEditor = true;

        public float TargetElevationDeg { get; private set; }

        Rigidbody[] m_Bodies;
        Vector3[] m_LocalHang;
        Quaternion[] m_LocalRot;
        float[] m_ReleasedAt;
        float[] m_MaxElevation;
        bool[] m_Leaned;
        bool[] m_NeedsDynamic;
        bool[] m_WasOverPlate;
        AudioSource m_OverPlateSource;
        bool m_FiltersAdded;
        bool m_Resetting;
        bool m_BestGiven;
        DateBunchVisual[] m_Visuals;
        float m_WrongHandAt = -100f;

        void Awake()
        {
            int n = bunches.Length;
            m_Bodies = new Rigidbody[n];
            m_LocalHang = new Vector3[n];
            m_LocalRot = new Quaternion[n];
            m_ReleasedAt = new float[n];
            m_MaxElevation = new float[n];
            m_Leaned = new bool[n];
            m_NeedsDynamic = new bool[n];
            m_WasOverPlate = new bool[n];
            if (basket != null)
            {
                // "You are over the plate" chime, played from the plate (3D).
                m_OverPlateSource = basket.gameObject.AddComponent<AudioSource>();
                m_OverPlateSource.playOnAwake = false;
                m_OverPlateSource.spatialBlend = 1f;
                m_OverPlateSource.volume = 0.6f;
                m_OverPlateSource.clip = overPlateClip != null ? overPlateClip : MakeChime();
            }

            for (int i = 0; i < n; i++)
            {
                if (bunches[i] == null) continue;
                m_Bodies[i] = bunches[i].GetComponent<Rigidbody>();
                var t = bunches[i].transform;
                m_LocalHang[i] = palmRig != null ? palmRig.InverseTransformPoint(t.position) : t.position;
                m_LocalRot[i] = palmRig != null ? Quaternion.Inverse(palmRig.rotation) * t.rotation : t.rotation;
                int index = i;
                bunches[i].selectEntered.AddListener(_ => OnGrabbed(index));
                bunches[i].selectExited.AddListener(_ => OnReleased(index));
                bunches[i].enabled = false;
                bunches[i].throwOnDetach = false; // a bunch is put down / dropped, never thrown (also: kinematic while hanging)
            }
            if (basket != null) basket.Placed += OnPlaced;
            m_Visuals = new DateBunchVisual[n];
            for (int i = 0; i < n; i++) if (bunches[i] != null) m_Visuals[i] = bunches[i].GetComponent<DateBunchVisual>();
        }

        void OnDestroy()
        {
            if (basket != null) basket.Placed -= OnPlaced;
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null)
            {
                foreach (var b in bunches)
                {
                    if (b == null) continue;
#if UNITY_EDITOR
                    if (allowRayGrabInEditor)
                    {
                        // Editor test only: affected hand still required, but the ray may grab from far
                        // (the bunch flies to the controller). The headset build always uses selectFilter (near grab).
                        b.selectFilters.Add(new UnityEngine.XR.Interaction.Toolkit.Filtering.XRSelectFilterDelegate(
                            (interactor, _) => ReHand.Tracking.HandSource.IsAffectedInteractor(interactor)));
                        continue;
                    }
#endif
                    b.selectFilters.Add(selectFilter);
                }
                m_FiltersAdded = true;
            }
            m_BestGiven = false;
            if (basket != null) basket.ResetZone();
            Arrange();
            for (int i = 0; i < bunches.Length; i++) HangBack(i);
        }

        protected override void OnAttemptBegin(int attempt)
        {
            for (int i = 0; i < bunches.Length; i++)
            {
                if (bunches[i] == null || InBasket(i)) continue;
                HangBack(i);
                bunches[i].enabled = true;
            }
        }

        protected override void OnLevelChanged(int newLevel)
        {
            if (basket != null) basket.ResetZone();
            Arrange();
            for (int i = 0; i < bunches.Length; i++) HangBack(i);
        }

        protected override void OnTaskEnd(bool success)
        {
            for (int i = 0; i < bunches.Length; i++)
                if (bunches[i] != null && !InBasket(i)) { HangBack(i); bunches[i].enabled = false; }
        }

        protected override void OnTaskAbort()
        {
            if (basket != null) basket.ResetZone();
            for (int i = 0; i < bunches.Length; i++) { HangBack(i); if (bunches[i] != null) bunches[i].enabled = false; }
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning) { SetHighlights(false); return; }
            UpdateHoverFeedback();
            for (int i = 0; i < bunches.Length; i++)
            {
                var b = bunches[i];
                if (b == null || InBasket(i)) continue;

                // XRI restores "kinematic" on release: a hanging bunch must fall once it is let go.
                if (m_NeedsDynamic[i] && !b.isSelected)
                {
                    m_NeedsDynamic[i] = false;
                    var rb = m_Bodies[i];
                    rb.isKinematic = false;
                    if (basket != null && basket.IsAbove(rb))
                    {
                        // Let go over the plate: drop straight down and stay upright, so the tall bunch
                        // does not tip over the low rim and roll off.
                        rb.constraints = RigidbodyConstraints.FreezeRotation;
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                    rb.WakeUp();
                }

                // Over the plate while held: chime once (the plate marker turns green, see MultiDropZone nearColor).
                bool over = b.isSelected && basket != null && basket.IsAbove(m_Bodies[i]);
                if (over && !m_WasOverPlate[i] && m_OverPlateSource != null) m_OverPlateSource.Play();
                m_WasOverPlate[i] = over;

                if (b.isSelected)
                {
                    if (Hands != null)
                    {
                        m_MaxElevation[i] = Mathf.Max(m_MaxElevation[i], Hands.AffectedShoulderElevation);
                        if (Hands.IsTrunkLeaning) m_Leaned[i] = true;
                    }
                    continue;
                }

                if (m_ReleasedAt[i] < 0f) continue;
                if (b.transform.position.y < groundHeight && (basket == null || !basket.Contains(m_Bodies[i])))
                {
                    if (dropSound != null) { dropSound.transform.position = b.transform.position; dropSound.Play(); }
                    FailAttempt("سقط العذق على الأرض");
                    return;
                }
                if (Time.time - m_ReleasedAt[i] > notInBasketSeconds)
                {
                    FailAttempt("العذق ليس في الصحن");
                    return;
                }
            }
        }

        /// <summary>
        /// Feedback while reaching: the bunch the affected hand can grab now lights up; trying to grab with
        /// the other hand gives a hint (only the affected hand counts), at most every 4 s.
        /// </summary>
        void UpdateHoverFeedback()
        {
            for (int i = 0; i < bunches.Length; i++)
            {
                var b = bunches[i];
                if (b == null) continue;
                bool canGrab = false;
                foreach (var h in b.interactorsHovering)
                {
                    if (ReHand.Tracking.HandSource.IsAffectedInteractor(h)) { canGrab = true; continue; }
                    if (h is IXRSelectInteractor s && s.isSelectActive && Time.time - m_WrongHandAt > 4f)
                    {
                        m_WrongHandAt = Time.time;
                        Notify("wrong_hand", AffectedHandName);
#if UNITY_EDITOR
                        Debug.Log($"[G2] Only the affected ({(PatientProfile.Current.affectedHandIsRight ? "RIGHT" : "LEFT")}) hand can grab the dates. " +
                                  "Use that controller, or press F11 to switch the trained hand for testing.");
#endif
                    }
                }
                if (m_Visuals != null && m_Visuals[i] != null)
                    m_Visuals[i].SetHighlight(canGrab && !b.isSelected && !InBasket(i));
            }
        }

        void SetHighlights(bool on)
        {
            if (m_Visuals == null) return;
            foreach (var v in m_Visuals) if (v != null) v.SetHighlight(on);
        }

        static string AffectedHandName => PatientProfile.Current.affectedHandIsRight ? "اليمنى" : "اليسرى";

        void OnGrabbed(int i)
        {
            m_ReleasedAt[i] = -1f;
            m_MaxElevation[i] = 0f;
            m_Leaned[i] = false;
        }

        void OnReleased(int i)
        {
            if (m_Resetting || !IsRunning || InBasket(i)) return;
            m_NeedsDynamic[i] = true;

            if (palmRig != null && Vector3.Distance(bunches[i].transform.position, palmRig.TransformPoint(m_LocalHang[i])) < regripRadius)
            {
                HangBack(i); // let go near the palm: only re-gripping
                return;
            }
            m_ReleasedAt[i] = Time.time; // falls; ground / basket decide
        }

        void OnPlaced(MultiDropZone zone, Rigidbody rb)
        {
            int i = System.Array.IndexOf(m_Bodies, rb);
            if (!IsRunning || i < 0) return;
            m_ReleasedAt[i] = -1f;

#if UNITY_EDITOR
            // Laptop test: the simulated head cannot lean like a body, and its offset from the calibrated
            // neutral head only blocks the count. Logged, not enforced. The headset build always enforces it.
#pragma warning disable CS0618 // classic XR Device Simulator
            if (m_Leaned[i] && FindAnyObjectByType<UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation.XRDeviceSimulator>() != null)
#pragma warning restore CS0618
            {
                Debug.Log($"[G2] {rb.name}: trunk lean seen while carrying (ignored in the simulator test).");
                m_Leaned[i] = false;
            }
#endif
            if (m_Leaned[i])
            {
                // Not counted: back to the palm (zone must forget it).
                ResetBasketKeepOthers(i);
                Notify("trunk_lean", "حاول أن تبقي ظهرك على الكرسي");
                return;
            }

            if (dropSound != null) { dropSound.transform.position = rb.position; dropSound.Play(); }
            float elevation = m_MaxElevation[i];
            RecordBest("shoulderElevationDeg", elevation, "deg");
            AwardXP(10, "date bunch on the plate");
            if (!m_BestGiven && elevation > PatientProfile.Current.maxShoulderElevationDeg)
            {
                m_BestGiven = true;
                AwardXP(20, "personal best shoulder lift");
                Notify("personal_best", $"{elevation:0}");
            }

#if UNITY_EDITOR
            Debug.Log($"[G2] {rb.name} counted on the plate ({PlacedOnPlate()}/{bunches.Length}).");
#endif
            if (AllInBasket()) Succeed();
        }

        /// <summary>World centre of the bunches still on the palm (where the hand should go to pick).</summary>
        public Vector3 HangingBunchesCentre
        {
            get
            {
                Vector3 sum = Vector3.zero; int n = 0;
                for (int i = 0; i < bunches.Length; i++)
                    if (bunches[i] != null && !InBasket(i)) { sum += bunches[i].transform.position; n++; }
                return n > 0 ? sum / n : (palmRig != null ? palmRig.position : transform.position);
            }
        }

        /// <summary>All grabbable bunches (read only). Used by the editor test helper.</summary>
        public IReadOnlyList<XRGrabInteractable> Bunches => bunches;

        /// <summary>The bunch held right now (null if none). Used by the editor test helper.</summary>
        public XRGrabInteractable HeldBunch
        {
            get
            {
                foreach (var b in bunches) if (b != null && b.isSelected) return b;
                return null;
            }
        }

        /// <summary>World centre of the plate's drop zone (floor of the plate).</summary>
        public Vector3 PlateCentre => basket != null ? basket.transform.position : transform.position;

        /// <summary>Forward of the seat (the way the patient faces at this station).</summary>
        public Vector3 SeatForward
        {
            get { TaskLayout.SeatFrame(this, out _, out var fwd, out _, out _); return fwd; }
        }

        // ---------- Layout ----------

        void Arrange()
        {
            if (!adaptLayoutToPatient || palmRig == null) return;
            var profile = PatientProfile.Current;
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);
            Vector3 shoulder = TaskLayout.Shoulder(seat, right, sideSign);
            TargetElevationDeg = TaskLayout.LevelElevation(profile.maxShoulderElevationDeg, LevelPercent, minElevationDeg, maxElevationDeg);
            // After the rest: clearly easier – the bunches hang lower.
            TargetElevationDeg = AfterRest(TargetElevationDeg, Mathf.Max(45f, TargetElevationDeg - 20f));

            // The hand holds the bunch at its top: hang point = hand point.
            Vector3 hand = TaskLayout.ArmPoint(shoulder, fwd, right * sideSign, TargetElevationDeg,
                profile.maxReachM * reachFraction, forward);
            palmRig.SetPositionAndRotation(hand, Quaternion.LookRotation(fwd));
        }

        void HangBack(int i)
        {
            var b = bunches[i];
            if (b == null) return;
            Vector3 p = palmRig != null ? palmRig.TransformPoint(m_LocalHang[i]) : b.transform.position;
            Quaternion r = palmRig != null ? palmRig.rotation * m_LocalRot[i] : b.transform.rotation;
            m_Resetting = true;
            GrabbableReset.Reset(b, new Pose(p, r), kinematic: true); // hangs until grabbed
            m_Resetting = false;
            m_ReleasedAt[i] = -1f;
            m_MaxElevation[i] = 0f;
            m_Leaned[i] = false;
            m_NeedsDynamic[i] = false;
            m_WasOverPlate[i] = false;
            if (m_Bodies[i] != null) m_Bodies[i].constraints = RigidbodyConstraints.None;
        }

        int PlacedOnPlate()
        {
            int n = 0;
            for (int i = 0; i < bunches.Length; i++) if (bunches[i] != null && InBasket(i)) n++;
            return n;
        }

        /// <summary>Short soft two-note chime (no audio asset needed).</summary>
        static AudioClip MakeChime()
        {
            const int rate = 44100;
            const float length = 0.35f;
            int n = (int)(rate * length);
            var data = new float[n];
            for (int k = 0; k < n; k++)
            {
                float t = k / (float)rate;
                float f = t < 0.12f ? 880f : 1318.5f;                 // A5 then E6
                float tt = t < 0.12f ? t : t - 0.12f;
                float env = Mathf.Exp(-tt * 14f) * Mathf.Min(1f, tt * 400f);
                data[k] = 0.35f * env * Mathf.Sin(2f * Mathf.PI * f * t);
            }
            var clip = AudioClip.Create("OverPlateChime", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Take one bunch out of the basket (trunk lean) and hang it back; the others stay placed.</summary>
        void ResetBasketKeepOthers(int i)
        {
            basket.Forget(m_Bodies[i]);
            HangBack(i);
            bunches[i].enabled = true;
        }

        bool InBasket(int i)
        {
            var rb = m_Bodies[i];
            return rb != null && basket != null && basket.IsPlaced(rb);
        }

        bool AllInBasket()
        {
            for (int i = 0; i < bunches.Length; i++)
                if (bunches[i] != null && !InBasket(i)) return false;
            return true;
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            if (Hands != null) rows.Add(("رفع الكتف الآن", $"{Hands.AffectedShoulderElevation:0}°"));
            rows.Add(("الهدف للمستوى", $"{TargetElevationDeg:0}°"));
            rows.Add(("خط الأساس", $"{PatientProfile.Current.maxShoulderElevationDeg:0}°"));
            int n = 0, total = 0;
            for (int i = 0; i < bunches.Length; i++) { if (bunches[i] == null) continue; total++; if (InBasket(i)) n++; }
            rows.Add(("اليد المدربة", AffectedHandName));
            if (Time.time - m_WrongHandAt < 4f) rows.Add(("تنبيه", $"امسك العذق باليد {AffectedHandName}"));
            rows.Add(("في الصحن", $"{n}/{total}"));
            if (Hands != null && Hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }
    }
}
