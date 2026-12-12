using System;
using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// B1 – Sort the pills (fine pinch).
    /// Pinch a pill from the dish, hold the pinch for 1 s, and put it in TODAY's glowing box
    /// of the weekly organizer (Saturday … Friday).
    /// Success: every pill lands in today's box after being held ≥ holdSeconds.
    /// Failed attempt: pill dropped (falls off the table) or it comes to rest outside today's box.
    /// A pill put in today's box too quickly (held &lt; 1 s) or with trunk lean is not counted: it goes back
    /// to the dish (not a failure). Pills already in the box stay between attempts.
    ///
    /// Layout at task start: the organizer sits on the AFFECTED side at a forward distance from the
    /// level (% of the patient's reach), the dish on the other side, so every pill is a real reach + pinch.
    /// </summary>
    public class PillSortTask : TaskBase, IPausableTask
    {
        /// <summary>Boxes left → right as the patient sees them: Saturday first (Arabic week).</summary>
        public static readonly string[] DayNamesArabic =
            { "السبت", "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة" };

        [Header("B1 objects")]
        [SerializeField] XRGrabInteractable[] pills = new XRGrabInteractable[3];
        [Tooltip("Weekly organizer. Pivot = centre of its base on the table, forward = away from the patient.")]
        [SerializeField] Transform organizerRig;
        [Tooltip("7 empty transforms, pivot = floor centre of each box, Saturday … Friday.")]
        [SerializeField] Transform[] dayBoxes = new Transform[7];
        [Tooltip("Glow tile in each box (same order). Only today's box glows.")]
        [SerializeField] MarkerGlow[] dayGlows = new MarkerGlow[7];
        [Tooltip("Pill dish. Pivot = centre of the dish top.")]
        [SerializeField] Transform dish;
        [Tooltip("Only the affected hand, near grab only.")]
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional small click when a pill is in the box.")]
        [SerializeField] AudioSource placeSound;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [Tooltip("Organizer distance uses this part of the patient's max reach (× level %).")]
        [SerializeField, Range(0.5f, 1.2f)] float reachFraction = 1f;
        [Tooltip("Organizer forward distance from the seat point is clamped to the table (m).")]
        [SerializeField] float minOrganizerForward = 0.58f;
        [SerializeField] float maxOrganizerForward = 0.86f;
        [Tooltip("Organizer centre: offset toward the affected side (m).")]
        [SerializeField] float organizerSide = 0.12f;
        [Tooltip("Dish: forward distance from the seat point and offset toward the unaffected side (m).")]
        [SerializeField] float dishForward = 0.58f;
        [SerializeField] float dishSide = 0.18f;

        [Header("Rules")]
        [Tooltip("Pinch must be held at least this long before the pill counts (s).")]
        [SerializeField] float holdSeconds = 1f;
        [Tooltip("Inner width of one box (m).")]
        [SerializeField] float boxInnerSize = 0.056f;
        [SerializeField] float boxDepth = 0.04f;
        [SerializeField] float dishRadius = 0.075f;
        [Tooltip("Pill must rest in today's box this long (s).")]
        [SerializeField] float placedRestSeconds = 0.3f;
        [Tooltip("After release, seconds to wait before judging where the pill came to rest.")]
        [SerializeField] float settleSeconds = 1.5f;
        [SerializeField] float restSpeed = 0.05f;
        [Tooltip("Pill lower than its start height minus this = dropped (m).")]
        [SerializeField] float dropBelowStart = 0.08f;

        /// <summary>Index into DayNamesArabic of today's box.</summary>
        public int TodayIndex { get; private set; }
        public string TodayName => DayNamesArabic[Mathf.Clamp(TodayIndex, 0, 6)];

        Rigidbody[] m_Bodies;
        Pose[] m_Start;
        bool[] m_Placed;
        float[] m_GrabTime;
        float[] m_HeldSeconds;
        float[] m_ReleasedAt;
        float[] m_InTodayTimer;
        bool[] m_Leaned;
        float m_OrganizerForward;
        float m_BestHold;
        bool m_FiltersAdded;
        bool m_Resetting;

        public bool Paused { get; private set; }

        /// <summary>Wait between attempts (Noor asks "try again?"): pills cannot be grabbed.</summary>
        public void SetPaused(bool paused)
        {
            Paused = paused;
            if (IsRunning) SetGrabbable(!paused);
        }

        // ---------- Unity ----------

        void Awake()
        {
            int n = pills.Length;
            m_Bodies = new Rigidbody[n];
            m_Start = new Pose[n];
            m_Placed = new bool[n];
            m_GrabTime = new float[n];
            m_HeldSeconds = new float[n];
            m_ReleasedAt = new float[n];
            m_InTodayTimer = new float[n];
            m_Leaned = new bool[n];

            for (int i = 0; i < n; i++)
            {
                if (pills[i] == null) continue;
                m_Bodies[i] = pills[i].GetComponent<Rigidbody>();
                m_Start[i] = new Pose(pills[i].transform.position, pills[i].transform.rotation);
                pills[i].throwOnDetach = false; // a pill is placed, never thrown

                int index = i;
                pills[i].selectEntered.AddListener(args => OnPillGrabbed(index));
                pills[i].selectExited.AddListener(args => OnPillReleased(index));
            }

            TodayIndex = ((int)DateTime.Now.DayOfWeek + 1) % 7; // Sunday=0 … Saturday=6 → Saturday first
            SetGlows(MarkerGlow.GlowState.Off);
            SetGrabbable(false);
        }

        void Update()
        {
            if (!IsRunning || Paused) return;

            for (int i = 0; i < pills.Length; i++)
            {
                var pill = pills[i];
                if (pill == null || m_Placed[i]) continue;

                if (pill.isSelected)
                {
                    m_HeldSeconds[i] = Time.time - m_GrabTime[i];
                    if (Hands != null && Hands.IsTrunkLeaning) m_Leaned[i] = true;
                    continue;
                }

                Vector3 pos = pill.transform.position;
                if (pos.y < m_Start[i].position.y - dropBelowStart)
                {
                    FailAttempt("سقط الدواء");
                    return;
                }

                if (m_ReleasedAt[i] < 0f) continue; // resting on the dish, never released

                float speed = m_Bodies[i] != null ? m_Bodies[i].linearVelocity.magnitude : 0f;
                int box = BoxIndexOf(pos);

                // Resting in today's box?
                if (box == TodayIndex && speed < restSpeed)
                {
                    m_InTodayTimer[i] += Time.deltaTime;
                    if (m_InTodayTimer[i] >= placedRestSeconds)
                    {
                        OnPillInTodayBox(i);
                        if (!IsRunning) return;
                    }
                    continue;
                }
                m_InTodayTimer[i] = 0f;

                // Came to rest somewhere else?
                if (Time.time - m_ReleasedAt[i] > settleSeconds && speed < restSpeed)
                {
                    if (InDish(pos))
                    {
                        m_ReleasedAt[i] = -1f; // put back on the dish: just re-gripping
                        continue;
                    }
                    FailAttempt(box >= 0 ? "الدواء في صندوق يوم آخر" : "الدواء خارج صندوق اليوم");
                    return;
                }
            }

            // Near glow when a held pill is above today's box.
            if (TodayIndex >= 0 && TodayIndex < dayGlows.Length && dayGlows[TodayIndex] != null)
            {
                bool near = false;
                for (int i = 0; i < pills.Length; i++)
                    if (pills[i] != null && pills[i].isSelected && IsAboveTodayBox(pills[i].transform.position)) near = true;
                dayGlows[TodayIndex].SetState(near ? MarkerGlow.GlowState.Near : MarkerGlow.GlowState.Idle);
            }
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null)
            {
                foreach (var p in pills)
                    if (p != null) p.selectFilters.Add(selectFilter);
                m_FiltersAdded = true;
            }
            TodayIndex = ((int)DateTime.Now.DayOfWeek + 1) % 7;
            m_BestHold = 0f;
            Paused = false;
            ResetAll();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && !m_Placed[i]) ResetPill(i);
            ShowToday();
            SetGrabbable(!Paused);
        }

        protected override void OnLevelChanged(int newLevel) => ResetAll();

        protected override void OnTaskEnd(bool success)
        {
            SetGrabbable(false);
            if (TodayIndex < dayGlows.Length && dayGlows[TodayIndex] != null)
                dayGlows[TodayIndex].SetState(success ? MarkerGlow.GlowState.Done : MarkerGlow.GlowState.Off);
        }

        protected override void OnTaskAbort()
        {
            ResetAll();
            SetGrabbable(false);
            SetGlows(MarkerGlow.GlowState.Off);
        }

        // ---------- Pill events ----------

        void OnPillGrabbed(int i)
        {
            m_GrabTime[i] = Time.time;
            m_HeldSeconds[i] = 0f;
            m_ReleasedAt[i] = -1f;
            m_InTodayTimer[i] = 0f;
            m_Leaned[i] = false;
        }

        void OnPillReleased(int i)
        {
            if (m_Resetting || !IsRunning || m_Placed[i]) return;
            m_HeldSeconds[i] = Time.time - m_GrabTime[i];
            m_BestHold = Mathf.Max(m_BestHold, m_HeldSeconds[i]);
            m_ReleasedAt[i] = Time.time; // Update decides where it came to rest
        }

        void OnPillInTodayBox(int i)
        {
            m_ReleasedAt[i] = -1f;

            // Not counted (no failure): pinch not held long enough, or trunk lean.
            if (m_HeldSeconds[i] < holdSeconds)
            {
                ResetPill(i);
                Notify("hold_longer", "أمسك الحبّة بإصبعيك ثانية كاملة قبل أن تضعها");
                return;
            }
            if (m_Leaned[i])
            {
                ResetPill(i);
                Notify("trunk_lean", "حاول أن تبقي ظهرك على الكرسي");
                return;
            }

            m_Placed[i] = true;
            Lock(i, true);
            if (placeSound != null)
            {
                placeSound.transform.position = pills[i].transform.position;
                placeSound.Play();
            }

            RecordBest("pinchHoldSeconds", m_HeldSeconds[i], "s");
            RecordBest("organizerDistanceM", m_OrganizerForward, "m");
            if (Hands != null && Hands.TryGetPinchCm(Hands.AffectedSide, out float cm))
                RecordBest("pinchGapCm", cm, "cm", higherIsBetter: false);
            AwardXP(10, "pill placed in today's box");

            if (AllPlaced()) Succeed();
        }

        // ---------- Layout ----------

        void ResetAll()
        {
            for (int i = 0; i < pills.Length; i++)
            {
                if (pills[i] == null) continue;
                if (m_Placed[i]) Lock(i, false);
                m_Placed[i] = false;
            }
            ArrangeForPatient();
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null) ResetPill(i);
        }

        /// <summary>Organizer on the affected side at the level's reach, dish on the other side.</summary>
        void ArrangeForPatient()
        {
            Transform seat = Station != null ? Station.SeatPoint : transform;
            var profile = PatientProfile.Current;
            m_OrganizerForward = Mathf.Clamp(profile.maxReachM * reachFraction * LevelPercent / 100f + 0.15f,
                minOrganizerForward, maxOrganizerForward);

            if (!adaptLayoutToPatient) return;

            float sideSign = profile.affectedSide == HandSide.Right ? 1f : -1f;
            Vector3 fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            if (organizerRig != null)
            {
                Vector3 p = seat.position + fwd * m_OrganizerForward + right * (organizerSide * sideSign);
                p.y = organizerRig.position.y;
                organizerRig.SetPositionAndRotation(p, Quaternion.LookRotation(fwd));
            }

            if (dish != null)
            {
                Vector3 d = seat.position + fwd * dishForward - right * (dishSide * sideSign);
                d.y = dish.position.y;
                dish.SetPositionAndRotation(d, Quaternion.LookRotation(fwd));

                // Pills in a small triangle on the dish.
                for (int i = 0; i < pills.Length; i++)
                {
                    float a = i * Mathf.PI * 2f / Mathf.Max(1, pills.Length);
                    Vector3 offset = (right * Mathf.Cos(a) + fwd * Mathf.Sin(a)) * 0.03f;
                    m_Start[i] = new Pose(d + offset + Vector3.up * 0.002f, Quaternion.LookRotation(fwd));
                }
            }
        }

        // ---------- Helpers ----------

        void ResetPill(int i)
        {
            var pill = pills[i];
            var rb = m_Bodies[i];
            if (pill.isSelected && pill.interactionManager != null)
            {
                m_Resetting = true;
                pill.interactionManager.CancelInteractableSelection((IXRSelectInteractable)pill);
                m_Resetting = false;
            }

            if (rb != null)
            {
                rb.isKinematic = false;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.position = m_Start[i].position;
                rb.rotation = m_Start[i].rotation;
            }
            pill.transform.SetPositionAndRotation(m_Start[i].position, m_Start[i].rotation);
            m_ReleasedAt[i] = -1f;
            m_InTodayTimer[i] = 0f;
            m_HeldSeconds[i] = 0f;
            m_Leaned[i] = false;
        }

        void Lock(int i, bool locked)
        {
            var rb = m_Bodies[i];
            if (rb != null)
            {
                if (locked && !rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = locked;
            }
            pills[i].enabled = !locked;
        }

        void SetGrabbable(bool on)
        {
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && !m_Placed[i]) pills[i].enabled = on;
        }

        void ShowToday()
        {
            for (int k = 0; k < dayGlows.Length; k++)
                if (dayGlows[k] != null)
                    dayGlows[k].SetState(k == TodayIndex ? MarkerGlow.GlowState.Idle : MarkerGlow.GlowState.Off);
        }

        void SetGlows(MarkerGlow.GlowState state)
        {
            foreach (var g in dayGlows)
                if (g != null) g.SetState(state);
        }

        /// <summary>Box (0..6) the point is inside, or -1.</summary>
        int BoxIndexOf(Vector3 worldPos)
        {
            for (int k = 0; k < dayBoxes.Length; k++)
            {
                if (dayBoxes[k] == null) continue;
                Vector3 local = dayBoxes[k].InverseTransformPoint(worldPos);
                float half = boxInnerSize * 0.5f;
                if (Mathf.Abs(local.x) <= half && Mathf.Abs(local.z) <= half && local.y >= -0.01f && local.y <= boxDepth + 0.02f)
                    return k;
            }
            return -1;
        }

        bool IsAboveTodayBox(Vector3 worldPos)
        {
            if (TodayIndex >= dayBoxes.Length || dayBoxes[TodayIndex] == null) return false;
            Vector3 local = dayBoxes[TodayIndex].InverseTransformPoint(worldPos);
            float half = boxInnerSize * 0.5f + 0.01f;
            return Mathf.Abs(local.x) <= half && Mathf.Abs(local.z) <= half && local.y >= -0.01f && local.y <= 0.15f;
        }

        bool InDish(Vector3 worldPos)
        {
            if (dish == null) return false;
            Vector3 d = worldPos - dish.position;
            return Mathf.Abs(d.y) < 0.05f && new Vector2(d.x, d.z).magnitude <= dishRadius;
        }

        bool AllPlaced()
        {
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && !m_Placed[i]) return false;
            return true;
        }

        /// <summary>Therapist panel: pills in the box, today's day, current hold, organizer distance.</summary>
        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            int placed = 0, total = 0;
            for (int i = 0; i < pills.Length; i++)
            {
                if (pills[i] == null) continue;
                total++;
                if (m_Placed[i]) placed++;
            }
            rows.Add(("الحبوب في الصندوق", $"{placed}/{total}"));
            rows.Add(("صندوق اليوم", TodayName));

            float holding = 0f;
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && pills[i].isSelected) holding = Time.time - m_GrabTime[i];
            rows.Add(("مدة الإمساك", $"{holding:0.0} / {holdSeconds:0.0} ث"));
            rows.Add(("أفضل إمساك", $"{m_BestHold:0.0} ث"));
            rows.Add(("بُعد العلبة", $"{m_OrganizerForward * 100f:0} سم"));
            if (Hands != null && Hands.TryGetPinchCm(Hands.AffectedSide, out float cm))
                rows.Add(("المسافة بين الإصبعين", $"{cm:0.0} سم"));
            if (Hands != null && Hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }
    }
}
