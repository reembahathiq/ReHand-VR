using System.Collections.Generic;
using ReHand.Core;
using ReHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Kitchen
{
    /// <summary>
    /// K1 – Cups to the shelf (shoulder reach).
    /// 3 cups on the counter → each onto a glowing target on the shelf.
    /// Success: all 3 cups rest on targets (each: 1 s, released slower than 0.05 m/s – PlacementTarget).
    /// Failed attempt: cup thrown (fast release), released outside a target, dropped, or left off the marker.
    /// Placed cups stay between attempts. Rep with trunk lean (> 10 cm) is not counted: the cup goes back.
    ///
    /// Layout is made at task start from the patient:
    /// - shelf height/distance = shoulder elevation of the level (profile baseline × level %), on the affected side;
    /// - cups in a row on the counter toward the other side, so they are never under the shelf.
    /// The shelf can't go lower than just above the counter (≈ 75–80° lift for a seated patient).
    /// </summary>
    public class CupsToShelfTask : TaskBase
    {
        [Header("K1 objects")]
        [SerializeField] XRGrabInteractable[] cups = new XRGrabInteractable[3];
        [Tooltip("Targets on the shelf (children of the shelf rig).")]
        [SerializeField] PlacementTarget[] targets = new PlacementTarget[3];
        [Tooltip("Shelf board + targets. Pivot = centre of the shelf surface, forward = away from the patient.")]
        [SerializeField] Transform shelfRig;
        [Tooltip("Only the affected hand, near grab only. Added to every cup's select filters.")]
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional spatial clink when a cup is placed.")]
        [SerializeField] AudioSource clinkSound;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [Tooltip("Shelf distance uses this part of the patient's max reach.")]
        [SerializeField, Range(0.5f, 1f)] float reachFraction = 0.85f;
        [Tooltip("Shelf centre sits this far beyond the shoulder toward the affected side (m).")]
        [SerializeField] float shelfSideOffset = 0.15f;
        [SerializeField] float minElevationDeg = 40f;
        [SerializeField] float maxElevationDeg = 150f;
        [Tooltip("Shelf surface at least this high above the counter top (m).")]
        [SerializeField] float minShelfAboveCounter = 0.14f;
        [Tooltip("Cup row: distance in front of the seat point (m).")]
        [SerializeField] float cupRowForward = 0.55f;
        [Tooltip("First cup: lateral offset from the seat centre toward the UNaffected side (m).")]
        [SerializeField] float cupRowInner = 0.08f;
        [SerializeField] float cupSpacing = 0.13f;

        [Header("Rules")]
        [Tooltip("Cup lower than its start height minus this = dropped (m).")]
        [SerializeField] float dropBelowStart = 0.15f;
        [Tooltip("Released inside a target zone but not placed after this many seconds = failed.")]
        [SerializeField] float notOnMarkerSeconds = 3f;
        [Tooltip("Released this close to its start point = just re-gripping, not a failure (m).")]
        [SerializeField] float regripRadius = 0.08f;

        /// <summary>Shoulder elevation the shelf was placed for (deg).</summary>
        public float TargetElevationDeg { get; private set; }

        Rigidbody[] m_Bodies;
        Pose[] m_Start;
        float[] m_ReleasedAt;
        float[] m_MaxElevation;
        bool[] m_Leaned;
        float m_CounterTopY;
        bool m_PersonalBestGiven;
        bool m_FiltersAdded;
        bool m_Resetting; // ignore selectExited caused by our own reset

        // ---------- Unity ----------

        void Awake()
        {
            int n = cups.Length;
            m_Bodies = new Rigidbody[n];
            m_Start = new Pose[n];
            m_ReleasedAt = new float[n];
            m_MaxElevation = new float[n];
            m_Leaned = new bool[n];

            for (int i = 0; i < n; i++)
            {
                if (cups[i] == null) continue;
                m_Bodies[i] = cups[i].GetComponent<Rigidbody>();
                m_Start[i] = new Pose(cups[i].transform.position, cups[i].transform.rotation);
                m_CounterTopY = Mathf.Max(m_CounterTopY, cups[i].transform.position.y);

                int index = i;
                cups[i].selectEntered.AddListener(args => OnCupGrabbed(index));
                cups[i].selectExited.AddListener(args => OnCupReleased(index));
            }

            foreach (var t in targets)
            {
                if (t == null) continue;
                t.Placed += OnCupPlaced;
                t.ReleasedTooFast += OnReleasedTooFast;
            }

            SetGrabbable(false); // only during the task
        }

        void OnDestroy()
        {
            foreach (var t in targets)
            {
                if (t == null) continue;
                t.Placed -= OnCupPlaced;
                t.ReleasedTooFast -= OnReleasedTooFast;
            }
        }

        void Update()
        {
            if (!IsRunning) return;

            for (int i = 0; i < cups.Length; i++)
            {
                var cup = cups[i];
                if (cup == null || IsPlaced(i)) continue;

                if (cup.isSelected)
                {
                    // Measure while the patient holds the cup.
                    if (Hands != null)
                    {
                        m_MaxElevation[i] = Mathf.Max(m_MaxElevation[i], Hands.AffectedShoulderElevation);
                        if (Hands.IsTrunkLeaning) m_Leaned[i] = true;
                    }
                    continue;
                }

                if (cup.transform.position.y < m_Start[i].position.y - dropBelowStart)
                {
                    FailAttempt("سقط الكوب");
                    return; // cups were reset by the next attempt
                }

                if (m_ReleasedAt[i] >= 0f && Time.time - m_ReleasedAt[i] > notOnMarkerSeconds)
                {
                    FailAttempt("الكوب ليس على العلامة");
                    return;
                }
            }
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            // Add the filter here (after every cup's Awake has run).
            if (!m_FiltersAdded && selectFilter != null)
            {
                foreach (var cup in cups)
                    if (cup != null) cup.selectFilters.Add(selectFilter);
                m_FiltersAdded = true;
            }
            m_PersonalBestGiven = false;
            ResetAll();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            // Placed cups stay; only the others go back to the counter.
            for (int i = 0; i < cups.Length; i++)
                if (cups[i] != null && !IsPlaced(i))
                    ResetCup(i);
            SetGrabbable(true);
        }

        protected override void OnLevelChanged(int newLevel)
        {
            // New round at a lower level: shelf moves, all cups start again.
            ResetAll();
        }

        protected override void OnTaskEnd(bool success)
        {
            SetGrabbable(false);
        }

        protected override void OnTaskAbort()
        {
            foreach (var t in targets) if (t != null) t.ResetTarget();
            for (int i = 0; i < cups.Length; i++) if (cups[i] != null) ResetCup(i);
            SetGrabbable(false);
        }

        // ---------- Cup events ----------

        void OnCupGrabbed(int i)
        {
            m_ReleasedAt[i] = -1f;
            m_MaxElevation[i] = 0f;
            m_Leaned[i] = false;
        }

        void OnCupReleased(int i)
        {
            if (m_Resetting || !IsRunning || IsPlaced(i)) return;
            var rb = m_Bodies[i];

            if (InAnyTarget(rb))
            {
                m_ReleasedAt[i] = Time.time; // PlacementTarget decides; timeout in Update
                return;
            }

            if (Vector3.Distance(cups[i].transform.position, m_Start[i].position) < regripRadius)
            {
                ResetCup(i); // only re-gripping on the counter: no failure
                return;
            }

            FailAttempt("الكوب لم يصل إلى الرف");
        }

        void OnReleasedTooFast(PlacementTarget target, Rigidbody rb)
        {
            if (!IsRunning || IndexOf(rb) < 0) return;
            FailAttempt("أُفلت الكوب بسرعة");
        }

        void OnCupPlaced(PlacementTarget target, Rigidbody rb)
        {
            int i = IndexOf(rb);
            if (!IsRunning || i < 0) return;
            m_ReleasedAt[i] = -1f;

            // Trunk lean → rep not counted (not a failure): the cup goes back to the counter.
            if (m_Leaned[i])
            {
                target.ResetTarget();
                ResetCup(i);
                Notify("trunk_lean", "حاول أن تبقي ظهرك على الكرسي");
                return;
            }

            if (clinkSound != null)
            {
                clinkSound.transform.position = rb.position;
                clinkSound.Play();
            }

            float elevation = m_MaxElevation[i];
            RecordBest("shoulderElevationDeg", elevation, "deg");
            RecordBest("placementErrorCm", target.LastPlacementError * 100f, "cm", higherIsBetter: false);
            AwardXP(10, "cup placed slowly");

            if (!m_PersonalBestGiven && elevation > PatientProfile.Current.maxShoulderElevationDeg)
            {
                m_PersonalBestGiven = true;
                AwardXP(20, "personal best shoulder lift");
                Notify("personal_best", $"{elevation:0}");
            }

            if (AllPlaced()) Succeed();
        }

        // ---------- Layout ----------

        void ResetAll()
        {
            // After the rest the cups may land a little farther from the marker centre.
            foreach (var t in targets) if (t != null) { t.ResetTarget(); t.SetPositionTolerance(AfterRest(0.04f, 0.07f)); }
            ArrangeForPatient();
            for (int i = 0; i < cups.Length; i++) if (cups[i] != null) ResetCup(i);
        }

        /// <summary>Places the shelf for the level's shoulder lift and lines up the cups.</summary>
        void ArrangeForPatient()
        {
            if (!adaptLayoutToPatient || Hands == null || Hands.Head == null) return;

            var profile = PatientProfile.Current;
            float sideSign = profile.affectedSide == HandSide.Right ? 1f : -1f;
            Transform seat = Station != null ? Station.SeatPoint : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            // ----- Shelf -----
            if (shelfRig != null)
            {
                TargetElevationDeg = Mathf.Clamp(profile.maxShoulderElevationDeg * LevelPercent / 100f,
                    minElevationDeg, maxElevationDeg);
                // After the rest: clearly easier (lower and closer shelf), not just −10 %.
                TargetElevationDeg = AfterRest(TargetElevationDeg, Mathf.Max(minElevationDeg, TargetElevationDeg - 15f));
                float theta = TargetElevationDeg * Mathf.Deg2Rad;
                float reach = profile.maxReachM * reachFraction * AfterRest(1f, 0.85f);

                // Arm vector of length 'reach' at angle theta from straight down.
                float horizontal = reach * Mathf.Sin(theta);
                float vertical = -reach * Mathf.Cos(theta);
                float forward = Mathf.Sqrt(Mathf.Max(0.04f, horizontal * horizontal - shelfSideOffset * shelfSideOffset));

                Vector3 shoulder = Hands.AffectedShoulder;
                Vector3 hand = shoulder + fwd * forward + right * (shelfSideOffset * sideSign) + Vector3.up * vertical;

                // The hand holds the cup ~5 cm above its bottom → shelf surface a bit lower.
                float surfaceY = Mathf.Max(hand.y - 0.05f, m_CounterTopY + minShelfAboveCounter);
                shelfRig.SetPositionAndRotation(new Vector3(hand.x, surfaceY, hand.z), Quaternion.LookRotation(fwd));
            }

            // ----- Cups on the counter, toward the unaffected side -----
            for (int i = 0; i < cups.Length; i++)
            {
                if (cups[i] == null) continue;
                Vector3 p = seat.position + fwd * cupRowForward - right * sideSign * (cupRowInner + cupSpacing * i);
                p.y = m_CounterTopY;
                m_Start[i] = new Pose(p, Quaternion.LookRotation(fwd));
            }
        }

        // ---------- Helpers ----------

        void ResetCup(int i)
        {
            var cup = cups[i];
            var rb = m_Bodies[i];

            if (cup.isSelected && cup.interactionManager != null)
            {
                m_Resetting = true;
                cup.interactionManager.CancelInteractableSelection((IXRSelectInteractable)cup);
                m_Resetting = false;
            }

            cup.enabled = true;
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.position = m_Start[i].position;
                rb.rotation = m_Start[i].rotation;
            }
            cup.transform.SetPositionAndRotation(m_Start[i].position, m_Start[i].rotation);

            m_ReleasedAt[i] = -1f;
            m_MaxElevation[i] = 0f;
            m_Leaned[i] = false;
        }

        void SetGrabbable(bool on)
        {
            for (int i = 0; i < cups.Length; i++)
                if (cups[i] != null && !IsPlaced(i))
                    cups[i].enabled = on;
        }

        /// <summary>Therapist panel: live shoulder lift, target for this level, baseline, cups placed.</summary>
        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            if (Hands != null) rows.Add(("رفع الكتف الآن", $"{Hands.AffectedShoulderElevation:0}°"));
            rows.Add(("الهدف للمستوى", $"{TargetElevationDeg:0}°"));
            rows.Add(("خط الأساس", $"{PatientProfile.Current.maxShoulderElevationDeg:0}°"));
            int placed = 0, total = 0;
            for (int i = 0; i < cups.Length; i++)
            {
                if (cups[i] == null) continue;
                total++;
                if (IsPlaced(i)) placed++;
            }
            rows.Add(("الأكواب على الرف", $"{placed}/{total}"));
            if (Hands != null && Hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }

        bool IsPlaced(int i)
        {
            var rb = m_Bodies[i];
            if (rb == null) return false;
            foreach (var t in targets)
                if (t != null && t.PlacedObject == rb) return true;
            return false;
        }

        bool AllPlaced()
        {
            for (int i = 0; i < cups.Length; i++)
                if (cups[i] != null && !IsPlaced(i)) return false;
            return true;
        }

        bool InAnyTarget(Rigidbody rb)
        {
            foreach (var t in targets)
                if (t != null && t.Contains(rb)) return true;
            return false;
        }

        int IndexOf(Rigidbody rb)
        {
            for (int i = 0; i < m_Bodies.Length; i++)
                if (m_Bodies[i] == rb) return i;
            return -1;
        }
    }
}
