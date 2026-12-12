using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Kitchen
{
    /// <summary>
    /// K2 – Set the plates (grip &amp; release, hand–eye coordination).
    /// 3 plates are stacked on the near side of the dining table; one green ring lies in front of each seat.
    /// The patient takes a plate and lays it in the middle of a ring.
    /// Success: every ring has a plate, centred (within the level's tolerance, 1 cm at 100 %) and resting (not sliding)
    /// for 1 s (PlacementTarget). Placed plates stay between attempts.
    /// Failed attempt: a plate is left off-centre in a ring, released outside every ring, or falls / slides off the table.
    /// Not a failure: put back on the stack (re-grip).
    /// Layout (at task start): the rings are placed in a row within the patient's reach (profile reach × level %),
    /// the stack on the unaffected side near the patient.
    /// </summary>
    public class SetPlatesTask : TaskBase
    {
        [Header("K2 objects")]
        [SerializeField] XRGrabInteractable[] plates = new XRGrabInteractable[3];
        [Tooltip("One green ring per seat (PlacementTarget, horizontalOnly).")]
        [SerializeField] PlacementTarget[] targets = new PlacementTarget[3];
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional sound when a plate is placed.")]
        [SerializeField] AudioSource placeSound;

        [Header("Level")]
        [Tooltip("Centring tolerance at 100 % (m). CLAUDE.md: < 1 cm.")]
        [SerializeField] float toleranceHard = 0.01f;
        [Tooltip("Centring tolerance at the easiest level, 50 % (m).")]
        [SerializeField] float toleranceEasy = 0.03f;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [Tooltip("Ring row distance in front of the seat = 0.2 m + max reach × this × level %, clamped (m).")]
        [SerializeField, Range(0.4f, 1f)] float reachFraction = 0.85f;
        [SerializeField] float minRingForward = 0.6f;
        [SerializeField] float maxRingForward = 0.8f;
        [Tooltip("Distance between rings (m). Plates are 22 cm wide.")]
        [SerializeField] float ringSpacing = 0.28f;
        [Tooltip("Plate stack: distance in front of the seat point (m).")]
        [SerializeField] float stackForward = 0.55f;
        [Tooltip("Plate stack: offset toward the UNaffected side (m), beside the ring row.")]
        [SerializeField] float stackInner = 0.45f;
        [SerializeField] float stackStep = 0.012f;

        [Header("Rules")]
        [Tooltip("Plate this far below the table top = fell (m).")]
        [SerializeField] float dropBelowTable = 0.1f;
        [Tooltip("Released in a ring but not centred after this many seconds = off-centre (failed).")]
        [SerializeField] float notCentredSeconds = 3f;
        [Tooltip("Released this close to the stack = re-grip, not a failure (m).")]
        [SerializeField] float regripRadius = 0.12f;

        public float CentringTolerance { get; private set; }

        Rigidbody[] m_Bodies;
        Pose[] m_Start;
        float[] m_ReleasedAt;
        float m_TableY;
        bool m_FiltersAdded;
        bool m_Resetting;

        void Awake()
        {
            int n = plates.Length;
            m_Bodies = new Rigidbody[n];
            m_Start = new Pose[n];
            m_ReleasedAt = new float[n];
            m_TableY = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (plates[i] == null) continue;
                m_Bodies[i] = plates[i].GetComponent<Rigidbody>();
                m_Start[i] = new Pose(plates[i].transform.position, plates[i].transform.rotation);
                m_TableY = Mathf.Min(m_TableY, plates[i].transform.position.y);
                int index = i;
                plates[i].selectEntered.AddListener(_ => m_ReleasedAt[index] = -1f);
                plates[i].selectExited.AddListener(_ => OnReleased(index));
            }
            if (m_TableY == float.MaxValue) m_TableY = 0.75f;
            foreach (var t in targets) if (t != null) t.Placed += OnPlaced;
            SetGrabbable(false);
        }

        void OnDestroy()
        {
            foreach (var t in targets) if (t != null) t.Placed -= OnPlaced;
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null)
            {
                foreach (var p in plates) if (p != null) p.selectFilters.Add(selectFilter);
                m_FiltersAdded = true;
            }
            ResetAll();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            for (int i = 0; i < plates.Length; i++)
                if (plates[i] != null && !IsPlaced(i)) ResetPlate(i);
            SetGrabbable(true);
        }

        protected override void OnLevelChanged(int newLevel) => ResetAll();

        protected override void OnTaskEnd(bool success) => SetGrabbable(false);

        protected override void OnTaskAbort()
        {
            foreach (var t in targets) if (t != null) t.ResetTarget();
            for (int i = 0; i < plates.Length; i++) if (plates[i] != null) ResetPlate(i);
            SetGrabbable(false);
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning) return;
            for (int i = 0; i < plates.Length; i++)
            {
                var p = plates[i];
                if (p == null || IsPlaced(i) || p.isSelected) continue;

                if (p.transform.position.y < m_TableY - dropBelowTable)
                {
                    ResetPlate(i); // back on the stack straight away
                    FailAttempt("سقط الطبق");
                    return;
                }
                if (m_ReleasedAt[i] >= 0f && Time.time - m_ReleasedAt[i] > notCentredSeconds)
                {
                    FailAttempt("الطبق ليس في وسط الدائرة");
                    return;
                }
            }
        }

        void OnReleased(int i)
        {
            if (m_Resetting || !IsRunning || IsPlaced(i)) return;
            var rb = m_Bodies[i];
            if (InAnyTarget(rb))
            {
                m_ReleasedAt[i] = Time.time; // PlacementTarget decides (centred + resting), timeout in Update
                return;
            }
            Vector3 d = plates[i].transform.position - m_Start[i].position;
            d.y = 0f;
            if (d.magnitude < regripRadius)
            {
                ResetPlate(i); // put back on the stack: not a failure
                return;
            }
            FailAttempt("الطبق خارج الدائرة");
        }

        void OnPlaced(PlacementTarget target, Rigidbody rb)
        {
            int i = System.Array.IndexOf(m_Bodies, rb);
            if (!IsRunning || i < 0) return;
            m_ReleasedAt[i] = -1f;
            if (placeSound != null) { placeSound.transform.position = rb.position; placeSound.Play(); }
            RecordBest("plateCentringErrorCm", target.LastPlacementError * 100f, "cm", higherIsBetter: false);
            AwardXP(10, "plate placed");
            if (target.LastPlacementError <= CentringTolerance * 0.5f) AwardXP(5, "plate well centred");
            Notify("plate_placed", $"{target.LastPlacementError * 100f:0.0}");
            if (AllPlaced()) Succeed();
        }

        // ---------- Layout ----------

        void ResetAll()
        {
            float t = Mathf.InverseLerp(50f, 100f, LevelPercent);
            CentringTolerance = Mathf.Lerp(toleranceEasy, toleranceHard, t);
            CentringTolerance = AfterRest(CentringTolerance, 0.04f); // after the rest: clearly easier (4 cm)
            foreach (var tg in targets)
            {
                if (tg == null) continue;
                tg.ResetTarget();
                tg.SetPositionTolerance(CentringTolerance);
            }
            Arrange();
            for (int i = 0; i < plates.Length; i++) if (plates[i] != null) ResetPlate(i);
        }

        void Arrange()
        {
            if (!adaptLayoutToPatient) return;
            var profile = PatientProfile.Current;
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);

            // Rings: a row across the table, a little toward the affected side, as far as the level asks.
            float forward = Mathf.Clamp(0.2f + profile.maxReachM * reachFraction * LevelPercent / 100f, minRingForward, maxRingForward);
            forward = AfterRest(forward, minRingForward); // after the rest: rings as close as they can be
            Vector3 seatFlat = new Vector3(seat.position.x, m_TableY, seat.position.z);
            Vector3 rowCentre = seatFlat + fwd * forward + right * (sideSign * 0.05f);
            int n = targets.Length;
            for (int k = 0; k < n; k++)
            {
                if (targets[k] == null) continue;
                Vector3 p = rowCentre + right * ((k - (n - 1) / 2f) * ringSpacing);
                p.y = targets[k].transform.position.y;
                targets[k].transform.SetPositionAndRotation(p, Quaternion.LookRotation(fwd));
            }

            // Stack: near the patient, on the unaffected side.
            Vector3 stack = seatFlat + fwd * stackForward - right * (sideSign * stackInner);
            for (int i = 0; i < plates.Length; i++)
            {
                if (plates[i] == null) continue;
                m_Start[i] = new Pose(stack + Vector3.up * (stackStep * i), Quaternion.LookRotation(fwd));
            }
        }

        // ---------- Helpers ----------

        void ResetPlate(int i)
        {
            m_Resetting = true;
            GrabbableReset.Reset(plates[i], m_Start[i]);
            m_Resetting = false;
            plates[i].enabled = IsRunning;
            m_ReleasedAt[i] = -1f;
        }

        void SetGrabbable(bool on)
        {
            for (int i = 0; i < plates.Length; i++)
                if (plates[i] != null && !IsPlaced(i)) plates[i].enabled = on;
        }

        bool IsPlaced(int i)
        {
            var rb = m_Bodies[i];
            if (rb == null) return false;
            foreach (var t in targets) if (t != null && t.PlacedObject == rb) return true;
            return false;
        }

        bool AllPlaced()
        {
            int filled = 0, rings = 0;
            foreach (var t in targets)
            {
                if (t == null) continue;
                rings++;
                if (t.IsPlaced) filled++;
            }
            return rings > 0 && filled >= rings;
        }

        bool InAnyTarget(Rigidbody rb)
        {
            foreach (var t in targets) if (t != null && t.Contains(rb)) return true;
            return false;
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            int filled = 0;
            foreach (var t in targets) if (t != null && t.IsPlaced) filled++;
            rows.Add(("الأطباق في مكانها", $"{filled}/{targets.Length}"));
            rows.Add(("دقة التوسيط للمستوى", $"{CentringTolerance * 100f:0.0} سم"));
            foreach (var t in targets)
            {
                if (t == null || t.IsPlaced || t.Candidate == null) continue;
                rows.Add(("بعد الطبق عن المركز", $"{t.ErrorOf(t.Candidate.transform) * 100f:0.0} سم"));
                break;
            }
        }
    }
}
