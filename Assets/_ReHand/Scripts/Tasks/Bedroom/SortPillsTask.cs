using System;
using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// B1 – Sort the pills (fine pinch).
    /// 9 pills of 9 different colours lie in a dish (the scene has 3; the others are copied at start).
    /// The pills are sorted for 3 days (today and the next 2 days) in the 7-day pill box: only ONE compartment
    /// glows at a time. The patient pinches a pill (hand tracking: thumb–index &lt; 2 cm; controllers: trigger),
    /// keeps the pinch at least 'minPinchSeconds', and drops it in the glowing compartment. When that day has
    /// 3 pills, the next day's compartment glows. Noor says (voice) which day is glowing.
    /// Success: all 3 days filled. Pills already placed stay. Each day has its own 3 tries (the count starts
    /// again when the next day glows); 3 failed tries on one day → rest screen, then an easier level: the box moves closer
    /// and carries the placed pills with it, so the patient continues on the same day.
    /// Failed attempt: a pill lands in a compartment that is not glowing, or falls (off the table / outside the box);
    /// a fallen pill goes straight back to its place in the dish so the patient can try again.
    /// Not a failure: released near the dish (re-grip), or put in the glowing box with a pinch shorter than 1 s
    /// (the pill goes back to the dish and Noor asks to hold the pinch longer).
    /// Level: the pill box moves farther from the dish with a higher level (reach × level %).
    /// </summary>
    public class SortPillsTask : TaskBase
    {
        [Header("B1 objects")]
        [SerializeField] XRGrabInteractable[] pills = new XRGrabInteractable[3];
        [Tooltip("Centre of the dish (pills start around it).")]
        [SerializeField] Transform dish;
        [Tooltip("The weekly pill box root (moved for the level).")]
        [SerializeField] Transform pillBox;
        [Tooltip("7 compartments, index 0 = Sunday … 6 = Saturday (System.DayOfWeek order).")]
        [SerializeField] MultiDropZone[] dayZones = new MultiDropZone[7];
        [Tooltip("Optional glow object per day (only today's is shown).")]
        [SerializeField] GameObject[] dayGlows = new GameObject[7];
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [SerializeField] AudioSource clickSound;

        [Header("Pills and days")]
        [Tooltip("Number of pills in the dish (extra ones are copied from the first pill).")]
        [SerializeField] int pillCount = 9;
        [Tooltip("Days to fill: today and the following days (one glowing compartment at a time).")]
        [SerializeField] int daysToFill = 3;
        [Tooltip("Pills per day (pillCount should be daysToFill × pillsPerDay).")]
        [SerializeField] int pillsPerDay = 3;
        [Tooltip("One colour per pill, no colour repeated.")]
        [SerializeField] Color[] pillColors =
        {
            new Color(0.90f, 0.25f, 0.25f), // red
            new Color(0.25f, 0.45f, 0.95f), // blue
            new Color(0.98f, 0.85f, 0.25f), // yellow
            new Color(0.25f, 0.75f, 0.35f), // green
            new Color(1.00f, 0.55f, 0.15f), // orange
            new Color(0.60f, 0.35f, 0.85f), // purple
            new Color(1.00f, 0.55f, 0.75f), // pink
            new Color(0.20f, 0.75f, 0.80f), // teal
            new Color(0.50f, 0.32f, 0.18f), // brown
        };
        [Tooltip("Distance between pills in the dish (3 × 3 grid, m).")]
        [SerializeField] float pillSpacing = 0.04f;

        [Header("Rules")]
        [SerializeField] float minPinchSeconds = 1f;
        [Tooltip("Released this close to the dish = re-grip, not a failure (m).")]
        [SerializeField] float dishRadius = 0.1f;
        [Tooltip("Released over today's box but not placed after this many seconds = failed.")]
        [SerializeField] float settleSeconds = 3f;
        [Tooltip("Below the table top by this much = fell (m).")]
        [SerializeField] float fallBelow = 0.1f;
        [Tooltip("For testing: -1 = real day of the week, 0..6 = force a day (0 = Sunday).")]
        [SerializeField] int forceDay = -1;

        [Header("Layout (pill box distance from the dish, along the patient's affected side)")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [SerializeField] float minBoxDistance = 0.15f;
        [SerializeField] float maxBoxDistance = 0.35f;

        /// <summary>Pinch hold needed: 1 s, 0.7 s after the rest (clearly easier).</summary>
        float PinchSeconds => AfterRest(minPinchSeconds, minPinchSeconds * 0.7f);

        public int TodayIndex => forceDay >= 0 ? Mathf.Clamp(forceDay, 0, 6) : (int)DateTime.Now.DayOfWeek;

        Rigidbody[] m_Bodies;
        Pose[] m_Start;
        float[] m_PinchTime;
        float[] m_ReleasedAt;
        bool[] m_ShortPinch;
        float m_TableY;
        float m_BestPinch;
        bool m_FiltersAdded;
        bool m_Resetting;
        int[] m_Days;   // day indexes to fill, in order (today, tomorrow, …)
        int m_Round;    // which of m_Days is glowing now
        int m_Drops;    // pills dropped this task (returned to the dish)

        /// <summary>Fail reason for a dropped pill (Noor says B1_PILL_BACK for it).</summary>
        public const string DroppedReason = "سقطت الحبة";

        static readonly string[] k_DayNames = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };

        /// <summary>Day index (0 = Sunday) of the compartment glowing now.</summary>
        public int CurrentDay => m_Days != null && m_Days.Length > 0 ? m_Days[Mathf.Clamp(m_Round, 0, m_Days.Length - 1)] : TodayIndex;

        MultiDropZone Today => dayZones != null && CurrentDay < dayZones.Length ? dayZones[CurrentDay] : null;

        void Awake()
        {
            CreatePills();
            int n = pills.Length;
            m_Bodies = new Rigidbody[n];
            m_Start = new Pose[n];
            m_PinchTime = new float[n];
            m_ReleasedAt = new float[n];
            m_ShortPinch = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (pills[i] == null) continue;
                m_Bodies[i] = pills[i].GetComponent<Rigidbody>();
                m_Start[i] = new Pose(GridPosition(i, n), pills[i].transform.rotation);
                pills[i].transform.position = m_Start[i].position;
                SetPillColor(pills[i], i);
                foreach (var z in dayZones) if (z != null) z.Accept(m_Bodies[i]);
                int index = i;
                pills[i].selectEntered.AddListener(_ => OnPicked(index));
                pills[i].selectExited.AddListener(_ => OnReleased(index));
                pills[i].enabled = false;
            }
            m_TableY = dish != null ? dish.position.y : (n > 0 && pills[0] != null ? pills[0].transform.position.y : 0.75f);
            PickDays();

            for (int d = 0; d < dayZones.Length; d++)
                if (dayZones[d] != null) dayZones[d].Placed += OnPlaced;
            ShowToday(false);
        }

        void OnDestroy()
        {
            for (int d = 0; d < dayZones.Length; d++)
                if (dayZones[d] != null) dayZones[d].Placed -= OnPlaced;
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null)
            {
                foreach (var p in pills) if (p != null) p.selectFilters.Add(selectFilter);
                m_FiltersAdded = true;
            }
            m_BestPinch = 0f;
            m_Drops = 0;
            PickDays();
            m_Round = 0;
            foreach (var z in dayZones) if (z != null) z.ResetZone();
            Arrange();
            ShowToday(true);
            for (int i = 0; i < pills.Length; i++) ResetPill(i);
            Notify("today", k_DayNames[TodayIndex]);
        }

        protected override void OnAttemptBegin(int attempt)
        {
            for (int i = 0; i < pills.Length; i++)
            {
                if (pills[i] == null || IsPlaced(i)) continue;
                ResetPill(i);
                pills[i].enabled = true;
            }
            // Noor says which compartment is glowing (after the intro / "try again").
            Notify("pill_day", CurrentDay.ToString());
        }

        protected override void OnLevelChanged(int newLevel)
        {
            // Easier level after the rest: the box moves (closer). Pills already placed move WITH the box,
            // so finished days are kept and the patient continues on the same day; loose pills go back to the dish.
            Vector3 before = pillBox != null ? pillBox.position : Vector3.zero;
            Arrange();
            Vector3 delta = pillBox != null ? pillBox.position - before : Vector3.zero;
            for (int i = 0; i < pills.Length; i++)
            {
                if (pills[i] == null) continue;
                if (IsPlaced(i))
                {
                    pills[i].transform.position += delta;
                    if (m_Bodies[i] != null) m_Bodies[i].position = pills[i].transform.position;
                }
                else ResetPill(i);
            }
            ShowToday(true);
        }

        protected override void OnTaskEnd(bool success)
        {
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && !IsPlaced(i)) { ResetPill(i); pills[i].enabled = false; }
            ShowToday(false);
        }

        protected override void OnTaskAbort()
        {
            foreach (var z in dayZones) if (z != null) z.ResetZone();
            for (int i = 0; i < pills.Length; i++) { ResetPill(i); if (pills[i] != null) pills[i].enabled = false; }
            ShowToday(false);
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning) return;
            for (int i = 0; i < pills.Length; i++)
            {
                var p = pills[i];
                if (p == null || IsPlaced(i)) continue;

                if (p.isSelected)
                {
                    // With hand tracking the pinch must really be closed; with controllers the grab is the trigger press.
                    bool pinching = Hands == null || !Hands.AffectedUsesHandTracking || Hands.AffectedIsPinching;
                    if (pinching) m_PinchTime[i] += Time.deltaTime;
                    continue;
                }

                if (m_ReleasedAt[i] < 0f) continue;
                Vector3 pos = p.transform.position;

                // Short pinch into today's box: the pill goes back to the dish (not a failure).
                if (m_ShortPinch[i] && Today != null && Today.Contains(m_Bodies[i]))
                {
                    ResetPill(i);
                    Notify("pinch_short", "أمسك الحبة بإصبعيك ثانية كاملة قبل أن تضعها");
                    continue;
                }

                // Landed in another day's compartment?
                int other = ZoneContaining(i, excludeToday: true);
                if (other >= 0)
                {
                    FailAttempt("ليست في الخانة المضيئة");
                    return;
                }

                // Dropped (fell off the table, or lies outside the box): failed attempt, and the pill goes
                // straight back to its place in the dish so the patient can try again.
                if (pos.y < m_TableY - fallBelow || Time.time - m_ReleasedAt[i] > settleSeconds)
                {
                    m_Drops++;
                    ResetPill(i);
                    pills[i].enabled = true;
                    FailAttempt(DroppedReason);
                    return;
                }
            }
        }

        void OnPicked(int i)
        {
            m_PinchTime[i] = 0f;
            m_ReleasedAt[i] = -1f;
            m_ShortPinch[i] = false;
        }

        void OnReleased(int i)
        {
            if (m_Resetting || !IsRunning || IsPlaced(i)) return;

            if (dish != null)
            {
                Vector3 d = pills[i].transform.position - dish.position;
                d.y = 0f;
                if (d.magnitude < dishRadius) { m_ReleasedAt[i] = -1f; return; } // dropped back in the dish: fine
            }

            m_BestPinch = Mathf.Max(m_BestPinch, m_PinchTime[i]);
            m_ShortPinch[i] = m_PinchTime[i] < PinchSeconds;
            m_ReleasedAt[i] = Time.time; // the Update loop / today's zone decide
        }

        void OnPlaced(MultiDropZone zone, Rigidbody rb)
        {
            int i = Array.IndexOf(m_Bodies, rb);
            if (!IsRunning || i < 0) return;
            if (zone != Today) { zone.Forget(rb); return; } // other days are judged in Update

            if (m_ShortPinch[i])
            {
                zone.Forget(rb);
                ResetPill(i);
                pills[i].enabled = true;
                Notify("pinch_short", "أمسك الحبة بإصبعيك ثانية كاملة قبل أن تضعها");
                return;
            }

            m_ReleasedAt[i] = -1f;
            SettleInCompartment(zone, i, zone.PlacedCount - 1);
            if (clickSound != null) { clickSound.transform.position = rb.position; clickSound.Play(); }
            RecordBest("pinchHoldSeconds", m_PinchTime[i], "s");
            AwardXP(10, "pill sorted");
            Notify("pill_placed", k_DayNames[CurrentDay]);
            if (zone.PlacedCount >= pillsPerDay) DayDone();
        }

        /// <summary>
        /// Lays a placed pill flat on the bottom of its compartment, in its own spot (slot 0, 1, 2 …).
        /// The pill colliders are bigger than the pills (easier to pinch), so pills dropped on top of each other
        /// would otherwise be locked in the air ("floating").
        /// </summary>
        void SettleInCompartment(MultiDropZone zone, int pill, int slot)
        {
            var rb = m_Bodies[pill];
            if (rb == null || zone == null) return;
            // Zone pivot = bottom of the compartment; local Z = depth (6 cm wide, about 6 cm deep).
            int n = Mathf.Max(1, pillsPerDay);
            float z = n > 1 ? Mathf.Lerp(-0.019f, 0.019f, slot / (float)(n - 1)) : 0f;
            float x = (slot % 2 == 0 ? -1f : 1f) * 0.008f;
            Vector3 p = zone.transform.TransformPoint(new Vector3(x, 0.001f, z));
            Quaternion r = zone.transform.rotation * Quaternion.Euler(0f, slot * 25f - 25f, 0f);
            rb.isKinematic = true; // MultiDropZone locks it too
            rb.position = p;
            rb.rotation = r;
            pills[pill].transform.SetPositionAndRotation(p, r);
        }

        /// <summary>The glowing day has its pills: next day, or success after the last one.</summary>
        void DayDone()
        {
            AwardXP(20, "day sorted");
            m_Round++;
            if (m_Round >= m_Days.Length || AllPlaced())
            {
                Succeed();
                return;
            }
            ShowToday(true);
            RestartAttemptCount(); // 3 tries for each day
            Notify("pill_day_done", k_DayNames[m_Days[m_Round - 1]]);
            Notify("pill_day", CurrentDay.ToString());
        }

        // ---------- Helpers ----------

        int ZoneContaining(int i, bool excludeToday)
        {
            for (int d = 0; d < dayZones.Length; d++)
            {
                if (dayZones[d] == null || (excludeToday && d == CurrentDay)) continue;
                if (dayZones[d].Contains(m_Bodies[i])) return d;
            }
            return -1;
        }

        void ShowToday(bool on)
        {
            for (int d = 0; d < dayZones.Length; d++)
            {
                bool isToday = on && d == CurrentDay;
                if (dayZones[d] != null)
                {
                    dayZones[d].enabled = isToday;          // only today's compartment places pills
                    dayZones[d].SetMarkerVisible(isToday);
                }
                if (d < dayGlows.Length && dayGlows[d] != null) dayGlows[d].SetActive(isToday);
            }
        }

        void Arrange()
        {
            if (!adaptLayoutToPatient || pillBox == null || dish == null) return;
            var profile = PatientProfile.Current;
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);
            // Farther from the dish (forward, a little toward the affected side) at higher levels / longer reach.
            float dist = Mathf.Clamp(profile.maxReachM * 0.6f * LevelPercent / 100f, minBoxDistance, maxBoxDistance);
            dist = AfterRest(dist, minBoxDistance); // after the rest: the box comes as close as it can
            Vector3 dir = (fwd + right * sideSign * 0.35f).normalized;
            Vector3 p = dish.position + dir * dist;
            p.y = pillBox.position.y;
            pillBox.position = p;
        }

        void ResetPill(int i)
        {
            var p = pills[i];
            if (p == null) return;
            m_Resetting = true;
            GrabbableReset.Reset(p, m_Start[i]);
            m_Resetting = false;
            m_PinchTime[i] = 0f;
            m_ReleasedAt[i] = -1f;
            m_ShortPinch[i] = false;
        }

        /// <summary>Placed in one of the days already filled or in the glowing one.</summary>
        bool IsPlaced(int i)
        {
            if (m_Bodies[i] == null || m_Days == null) return false;
            for (int r = 0; r <= m_Round && r < m_Days.Length; r++)
            {
                var z = m_Days[r] < dayZones.Length ? dayZones[m_Days[r]] : null;
                if (z != null && z.IsPlaced(m_Bodies[i])) return true;
            }
            return false;
        }

        // ---------- Pills and days ----------

        /// <summary>Copies the first pill until there are pillCount pills.</summary>
        void CreatePills()
        {
            if (pills == null || pills.Length == 0 || pills[0] == null || pills.Length >= pillCount) return;
            var list = new List<XRGrabInteractable>(pills);
            var template = pills[0];
            for (int i = list.Count; i < pillCount; i++)
            {
                var copy = Instantiate(template.gameObject, template.transform.parent);
                copy.name = $"Pill_{i + 1}";
                list.Add(copy.GetComponent<XRGrabInteractable>());
            }
            pills = list.ToArray();
        }

        /// <summary>3 × 3 grid around the dish centre (in the dish's own directions).</summary>
        Vector3 GridPosition(int i, int n)
        {
            Vector3 centre = dish != null ? dish.position : pills[0].transform.position;
            if (pills[0] != null) centre.y = Mathf.Max(centre.y, pills[0].transform.position.y);
            Vector3 right = dish != null ? dish.right : Vector3.right;
            Vector3 fwd = dish != null ? dish.forward : Vector3.forward;
            int cols = Mathf.CeilToInt(Mathf.Sqrt(n));
            int rows = Mathf.CeilToInt(n / (float)cols);
            float x = (i % cols - (cols - 1) / 2f) * pillSpacing;
            float z = (i / cols - (rows - 1) / 2f) * pillSpacing;
            return centre + right * x + fwd * z;
        }

        void SetPillColor(XRGrabInteractable pill, int i)
        {
            if (pillColors == null || pillColors.Length == 0) return;
            Color c = pillColors[i % pillColors.Length];
            foreach (var r in pill.GetComponentsInChildren<Renderer>())
            {
                var m = r.material; // own copy, so every pill has its own colour
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            }
        }

        void PickDays()
        {
            int count = Mathf.Clamp(daysToFill, 1, 7);
            m_Days = new int[count];
            for (int k = 0; k < count; k++) m_Days[k] = (TodayIndex + k) % 7;
        }

        bool AllPlaced()
        {
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && !IsPlaced(i)) return false;
            return true;
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("الخانة المضيئة", k_DayNames[CurrentDay]));
            rows.Add(("الأيام", $"{Mathf.Min(m_Round, m_Days != null ? m_Days.Length : 0)}/{(m_Days != null ? m_Days.Length : 0)}"));
            float pinchNow = 0f;
            for (int i = 0; i < pills.Length; i++)
                if (pills[i] != null && pills[i].isSelected) pinchNow = m_PinchTime[i];
            rows.Add(("مدة القرص", $"{pinchNow:0.0}/{PinchSeconds:0.0} ث"));
            if (Hands != null && Hands.TryGetPinchCm(Hands.AffectedSide, out float cm))
                rows.Add(("المسافة بين الإصبعين", $"{cm:0.0} سم"));
            rows.Add(("حبات سقطت وأُعيدت", $"{m_Drops}"));
            var current = Today;
            rows.Add(("في الخانة المضيئة", $"{(current != null ? current.PlacedCount : 0)}/{pillsPerDay}"));
        }
    }
}
