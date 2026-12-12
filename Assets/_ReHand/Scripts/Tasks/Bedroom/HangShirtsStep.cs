using System;
using System.Collections.Generic;
using ReHand.Core;
using ReHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// B3 step 3 – Hang the shirts (lifting the arm high: shoulder flexion), done seated after the wardrobe door is open.
    /// 3 shirts on hangers wait on a low stand beside the chair. The patient lifts each one and hooks its hanger on
    /// the rail on the front of the open wardrobe. The rail rises a little after every shirt (set of 3).
    /// Precise: the hook is released at the rail (within the level's tolerance) and the body stayed upright
    /// (trunk lean under 10 cm, RehabMath) while carrying.
    /// Miss (a failed try): leaning instead of lifting, or the shirt dropped (released away from the rail).
    /// Shirts already on the rail STAY (CLAUDE.md: placed objects stay); only the missed shirt goes back to the stand.
    /// Not a miss: putting the shirt back on the stand.
    /// Rail height: the hand point for the level's shoulder lift (profile baseline × level %), within reach and in
    /// front of the wardrobe; never inside it (too deep to reach while seated).
    /// Driven by UnlockWardrobeTask (which owns attempts, rest and level): Arrange → StartSet → Tick every frame.
    /// </summary>
    public class HangShirtsStep : MonoBehaviour
    {
        public const string LeanReason = "مال الجسم بدل رفع الذراع";
        public const string DropReason = "سقط القميص";

        [Header("Objects")]
        [Tooltip("Shirts on hangers. Pivot = top of the hanger hook.")]
        [SerializeField] XRGrabInteractable[] shirts = new XRGrabInteractable[3];
        [Tooltip("Rail root: pivot on the rail's centre line, local X along the rail.")]
        [SerializeField] Transform rail;
        [Tooltip("Glow on the rail where the next shirt goes.")]
        [SerializeField] Renderer slotMarker;
        [Tooltip("Low stand beside the chair the shirts start on (moved to the unaffected side).")]
        [SerializeField] Transform stand;
        [Tooltip("Optional: a point INSIDE the wardrobe, behind the open door (rail depth and sideways place; " +
                 "local X along the rail). Set: the rail hangs inside, only its height follows the level.")]
        [SerializeField] Transform insideAnchor;
        [Tooltip("Inside the wardrobe the rail stays between these heights (m above the floor).")]
        [SerializeField] float minRailHeight = 1.0f;
        [SerializeField] float maxRailHeight = 1.7f;

        [Header("Rail height")]
        [SerializeField] float minElevationDeg = 90f;
        [SerializeField] float maxElevationDeg = 150f;
        [SerializeField, Range(0.5f, 1f)] float reachFraction = 0.85f;
        [Tooltip("The rail rises this much after each shirt (m).")]
        [SerializeField] float riseEachRep = 0.04f;
        [Tooltip("Half length of the rail (m).")]
        [SerializeField] float railHalfLength = 0.28f;
        [Tooltip("Rail stays at least this far in front of the wardrobe front (m).")]
        [SerializeField] float wardrobeGap = 0.03f;
        [SerializeField] float slotSpacing = 0.11f;

        [Header("Hook tolerance")]
        [Tooltip("Hook to rail, sideways (depth) at the easiest level (m).")]
        [SerializeField] float toleranceEasy = 0.05f;
        [Tooltip("Same at 100 % (m).")]
        [SerializeField] float toleranceHard = 0.03f;
        [Tooltip("Hook may be this far above the rail when let go (m).")]
        [SerializeField] float hookAbove = 0.08f;
        [Tooltip("...or this far below it (m).")]
        [SerializeField] float hookBelow = 0.03f;
        [Tooltip("A dropped shirt counts as a miss after this many seconds (s).")]
        [SerializeField] float dropSeconds = 0.8f;
        [Tooltip("Released this close to its place on the stand = put back, not a miss (m).")]
        [SerializeField] float regripRadius = 0.12f;

        [Header("Stand")]
        [SerializeField] float standForward = 0.35f;
        [SerializeField] float standSide = 0.42f;

        public event Action<int, float> RepDone;   // (shirts hung, arm lift deg)
        public event Action<string> Missed;
        public event Action AllDone;

        public bool IsConfigured => shirts != null && shirts.Length > 0 && rail != null && shirts[0] != null;
        public int Reps => shirts.Length;
        public int Hung => m_Hung;
        public float Tolerance { get; private set; } = 0.04f;
        public float RailHeight => rail != null ? rail.position.y : 0f;
        public float ArmLiftNow => HandSource.Instance != null ? HandSource.Instance.AffectedShoulderElevation : 0f;
        public float BestLift { get; private set; }
        public bool Active { get; private set; }

        Rigidbody[] m_Bodies;
        Vector3[] m_StandLocal;    // start poses relative to the stand
        Quaternion[] m_StandRot;
        bool[] m_IsHung;
        int m_Hung;
        int m_Held = -1;
        bool m_Leaned;
        float m_MaxLift;
        int m_Dropped = -1;
        float m_DropAt;
        Vector3 m_RailBase;
        Quaternion m_RailRot = Quaternion.identity;
        bool m_Resetting;
        bool m_FilterAdded;
        float m_SideSign = 1f;

        void Awake()
        {
            if (!IsConfigured) return;
            int n = shirts.Length;
            m_Bodies = new Rigidbody[n];
            m_StandLocal = new Vector3[n];
            m_StandRot = new Quaternion[n];
            m_IsHung = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (shirts[i] == null) continue;
                m_Bodies[i] = shirts[i].GetComponent<Rigidbody>();
                var parent = stand != null ? stand : transform;
                m_StandLocal[i] = parent.InverseTransformPoint(shirts[i].transform.position);
                m_StandRot[i] = Quaternion.Inverse(parent.rotation) * shirts[i].transform.rotation;
                int index = i;
                shirts[i].selectEntered.AddListener(_ => OnGrab(index));
                shirts[i].selectExited.AddListener(_ => OnRelease(index));
                shirts[i].enabled = false;
            }
            if (rail != null) { m_RailBase = rail.position; m_RailRot = rail.rotation; }
            ShowRail(false);
        }

        public void AddFilter(AffectedHandSelectFilter filter)
        {
            if (m_FilterAdded || filter == null || !IsConfigured) return;
            foreach (var s in shirts) if (s != null) s.selectFilters.Add(filter);
            m_FilterAdded = true;
        }

        /// <summary>Places the stand and the rail for the patient and the level. 'wardrobeFront' = a point on the wardrobe front.</summary>
        public void Arrange(TaskBase task, float levelPercent, Vector3 wardrobeFront, bool easier = false)
        {
            if (!IsConfigured) return;
            var profile = PatientProfile.Current;
            TaskLayout.SeatFrame(task, out var seat, out var fwd, out var right, out float sideSign);
            m_SideSign = sideSign;
            Vector3 shoulder = TaskLayout.Shoulder(seat, right, sideSign);

            float t = Mathf.InverseLerp(50f, 100f, levelPercent);
            Tolerance = Mathf.Lerp(toleranceEasy, toleranceHard, t);
            if (easier) Tolerance += 0.02f; // after the rest: the hook may be 2 cm farther off

            // Rail: the hand point for the level's shoulder lift, no deeper than just in front of the wardrobe.
            float elevation = TaskLayout.LevelElevation(profile.maxShoulderElevationDeg, levelPercent, minElevationDeg, maxElevationDeg);
            if (easier) elevation = Mathf.Max(70f, elevation - 20f); // after the rest: a clearly lower rail
            float frontLimit = Vector3.Dot(wardrobeFront - shoulder, fwd) - wardrobeGap;
            float reach = profile.maxReachM * reachFraction;
            Vector3 hand = TaskLayout.ArmPoint(shoulder, fwd, Vector3.zero, elevation, reach, Mathf.Max(0.2f, frontLimit));
            // Keep it straight in front of the shoulder (no sideways part), and no deeper than the front limit.
            float fwdPart = Mathf.Min(Vector3.Dot(hand - shoulder, fwd), frontLimit);
            Vector3 railPos = shoulder + fwd * Mathf.Max(0.2f, fwdPart);
            railPos.y = hand.y + 0.03f; // the hook sits a little above the hand
            m_RailBase = railPos;
            m_RailRot = Quaternion.LookRotation(fwd);

            // Inside the wardrobe: fixed depth and side (behind the open door), height from the level.
            if (insideAnchor != null)
            {
                float top = maxRailHeight - riseEachRep * (CountShirts() - 1); // room to rise for every shirt
                float y = Mathf.Clamp(hand.y + 0.03f, minRailHeight, Mathf.Max(minRailHeight, top));
                m_RailBase = new Vector3(insideAnchor.position.x, y, insideAnchor.position.z);
                m_RailRot = insideAnchor.rotation;
            }

            // Stand: low, beside the chair on the unaffected side.
            if (stand != null)
            {
                Vector3 s = seat.position + fwd * standForward - right * (sideSign * standSide);
                stand.SetPositionAndRotation(new Vector3(s.x, stand.position.y, s.z), Quaternion.LookRotation(fwd));
            }
        }

        /// <summary>Starts (or restarts) the set: every shirt back on the stand, the rail at its base height.</summary>
        public void StartSet()
        {
            if (!IsConfigured) return;
            Active = true;
            m_Hung = 0;
            m_Held = -1;
            m_Dropped = -1;
            for (int i = 0; i < shirts.Length; i++)
            {
                m_IsHung[i] = false;
                ResetShirt(i);
                shirts[i].enabled = true;
            }
            if (rail != null) rail.SetPositionAndRotation(m_RailBase, m_RailRot);
            ShowRail(true);
            PlaceSlotMarker();
        }

        /// <summary>
        /// Next try after a miss: shirts already on the rail stay, the others go back to the stand.
        /// The rail goes to the right height for the shirts hung so far (it may have moved for a lower level:
        /// the hung shirts move with it).
        /// </summary>
        public void ContinueSet()
        {
            if (!IsConfigured) return;
            Active = true;
            m_Held = -1;
            m_Dropped = -1;
            if (rail != null)
            {
                Vector3 target = m_RailBase + Vector3.up * (riseEachRep * m_Hung);
                Vector3 delta = target - rail.position;
                rail.SetPositionAndRotation(target, m_RailRot);
                for (int k = 0; k < shirts.Length; k++)
                {
                    if (!m_IsHung[k] || shirts[k] == null) continue;
                    shirts[k].transform.position += delta;
                    if (m_Bodies[k] != null) m_Bodies[k].position = shirts[k].transform.position;
                }
            }
            for (int i = 0; i < shirts.Length; i++)
            {
                if (shirts[i] == null || m_IsHung[i]) continue;
                ResetShirt(i);
                shirts[i].enabled = true;
            }
            ShowRail(true);
            PlaceSlotMarker();
        }

        /// <summary>Ends the step. keepHung = leave hung shirts on the rail (success); else all go back.</summary>
        public void Stop(bool keepHung)
        {
            if (!IsConfigured) return;
            Active = false;
            for (int i = 0; i < shirts.Length; i++)
            {
                if (shirts[i] == null) continue;
                if (!(keepHung && m_IsHung[i])) ResetShirt(i);
                shirts[i].enabled = false;
            }
            if (slotMarker != null) slotMarker.enabled = false;
            if (!keepHung) ShowRail(false);
        }

        /// <summary>Call every frame while the step runs.</summary>
        public void Tick()
        {
            if (!Active) return;
            var hands = HandSource.Instance;
            if (m_Held >= 0 && hands != null)
            {
                m_MaxLift = Mathf.Max(m_MaxLift, hands.AffectedShoulderElevation);
                if (hands.IsTrunkLeaning) m_Leaned = true;
            }
            if (m_Dropped >= 0 && Time.time - m_DropAt >= dropSeconds)
            {
                m_Dropped = -1;
                Active = false;
                Missed?.Invoke(DropReason);
            }
        }

        // ---------- Shirt events ----------

        void OnGrab(int i)
        {
            if (m_Resetting || !Active) return;
            m_Held = i;
            m_Leaned = false;
            m_MaxLift = 0f;
            if (m_Dropped == i) m_Dropped = -1; // caught again
        }

        void OnRelease(int i)
        {
            if (m_Resetting || !Active || m_IsHung[i]) return;
            if (m_Held == i) m_Held = -1;
            Vector3 hook = shirts[i].transform.position;

            if (OnRail(hook))
            {
                if (m_Leaned)
                {
                    ResetShirt(i);
                    Active = false;
                    Missed?.Invoke(LeanReason);
                    return;
                }
                Hang(i);
                return;
            }

            var parent = stand != null ? stand : transform;
            if (Vector3.Distance(hook, parent.TransformPoint(m_StandLocal[i])) < regripRadius)
            {
                ResetShirt(i); // put back on the stand: fine
                shirts[i].enabled = true;
                return;
            }

            // Let go in the air: the shirt falls.
            var rb = m_Bodies[i];
            if (rb != null) { rb.isKinematic = false; rb.useGravity = true; }
            m_Dropped = i;
            m_DropAt = Time.time;
        }

        bool OnRail(Vector3 hook)
        {
            if (rail == null) return false;
            Vector3 local = rail.InverseTransformPoint(hook); // x along the rail, y up, z depth
            return Mathf.Abs(local.x) <= railHalfLength && Mathf.Abs(local.z) <= Tolerance
                   && local.y >= -hookBelow && local.y <= hookAbove;
        }

        void Hang(int i)
        {
            m_IsHung[i] = true;
            var rb = m_Bodies[i];
            if (rb != null) { rb.isKinematic = true; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            shirts[i].enabled = false;
            shirts[i].transform.SetPositionAndRotation(rail.TransformPoint(new Vector3(SlotX(m_Hung), 0f, 0f)), rail.rotation);
            if (rb != null) { rb.position = shirts[i].transform.position; rb.rotation = shirts[i].transform.rotation; }

            float lift = m_MaxLift;
            BestLift = Mathf.Max(BestLift, lift);
            m_Hung++;
            RepDone?.Invoke(m_Hung, lift);

            if (m_Hung >= CountShirts())
            {
                Active = false;
                if (slotMarker != null) slotMarker.enabled = false;
                AllDone?.Invoke();
                return;
            }

            // The rail (with the shirts on it) rises a little for the next one.
            Vector3 up = Vector3.up * riseEachRep;
            rail.position += up;
            for (int k = 0; k < shirts.Length; k++)
            {
                if (!m_IsHung[k] || shirts[k] == null) continue;
                shirts[k].transform.position += up;
                if (m_Bodies[k] != null) m_Bodies[k].position = shirts[k].transform.position;
            }
            PlaceSlotMarker();
        }

        // ---------- Helpers ----------

        int CountShirts()
        {
            int n = 0;
            foreach (var s in shirts) if (s != null) n++;
            return n;
        }

        /// <summary>Slots fill from the unaffected side toward the affected side.</summary>
        float SlotX(int k) => (k - (CountShirts() - 1) / 2f) * slotSpacing * m_SideSign;

        void PlaceSlotMarker()
        {
            if (slotMarker == null || rail == null) return;
            slotMarker.enabled = true;
            slotMarker.transform.position = rail.TransformPoint(new Vector3(SlotX(m_Hung), 0f, 0f));
            slotMarker.transform.rotation = rail.rotation;
        }

        void ShowRail(bool on)
        {
            if (rail != null) rail.gameObject.SetActive(on);
        }

        void ResetShirt(int i)
        {
            var s = shirts[i];
            if (s == null) return;
            var parent = stand != null ? stand : transform;
            var pose = new Pose(parent.TransformPoint(m_StandLocal[i]), parent.rotation * m_StandRot[i]);
            m_Resetting = true;
            GrabbableReset.Reset(s, pose, kinematic: true);
            m_Resetting = false;
            if (m_Dropped == i) m_Dropped = -1;
            if (m_Held == i) m_Held = -1;
        }

        public void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("القمصان المعلّقة", $"{m_Hung}/{CountShirts()}"));
            rows.Add(("ارتفاع العمود", $"{RailHeight * 100f:0} سم"));
            rows.Add(("رفع الذراع الآن", $"{ArmLiftNow:0}°"));
            rows.Add(("أفضل رفع", $"{BestLift:0}°"));
            rows.Add(("دقة التعليق", $"± {Tolerance * 100f:0} سم"));
            var hands = HandSource.Instance;
            if (hands != null && hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }
    }
}
