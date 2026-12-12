using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// B2 – Open the curtains (shoulder abduction, side reach).
    /// The patient grabs the curtain edge in front of him and slides it sideways along the rail to the side marker
    /// on his affected side, without letting go. The edge follows the hand projected on the rail.
    /// Success: the edge reaches the marker while held.
    /// Failed attempt: the curtain is let go after it was moved, before the marker.
    /// Level: marker position = arm lifted sideways to (side-lift baseline × level %), so a lower level = shorter slide.
    /// The whole curtain (rail, panel, edge handle, marker) is placed for the patient at task start.
    /// </summary>
    public class OpenCurtainTask : TaskBase
    {
        [Header("B2 objects")]
        [Tooltip("Grab point on the curtain edge (XRSimpleInteractable + collider). Moved by this script.")]
        [SerializeField] XRSimpleInteractable edgeHandle;
        [Tooltip("Curtain cloth: a cube, scaled/placed between the fixed side and the edge.")]
        [SerializeField] Transform curtainPanel;
        [Tooltip("Rail bar above the curtain (cube).")]
        [SerializeField] Transform rail;
        [Tooltip("Side marker (where the edge must go).")]
        [SerializeField] Renderer sideMarker;
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [SerializeField] AudioSource slideSound;

        [Header("Layout")]
        [SerializeField] float minElevationDeg = 40f;
        [SerializeField] float maxElevationDeg = 150f;
        [Tooltip("Hand path: this far in front of the shoulder (m), clamped from the patient's reach.")]
        [SerializeField] float minForward = 0.35f;
        [SerializeField] float maxForward = 0.55f;
        [Tooltip("Start of the slide: this far past the body midline toward the unaffected side (m).")]
        [SerializeField] float startPastMidline = 0.08f;
        [SerializeField] float minHandHeight = 0.8f;
        [Tooltip("Hem height above the floor (m): floor-length curtain.")]
        [SerializeField] float clothBottom = 0.03f;
        [Tooltip("Rail height (m); raised if the marker is high.")]
        [SerializeField] float clothTop = 2.25f;
        [Tooltip("Width of the opened (bunched) curtain beyond the marker (m).")]
        [SerializeField] float bunchedWidth = 0.14f;
        [Tooltip("The cloth hangs this far behind the hand path, toward the window (m).")]
        [SerializeField] float clothBehindPath = 0.04f;
        [Tooltip("Keep the hand path at least this far from the wall in front (m).")]
        [SerializeField] float minWallGap = 0.12f;

        [Header("Optional realistic parts")]
        [Tooltip("Second, already-open panel on the other side of the window (CurtainCloth).")]
        [SerializeField] Transform fixedPanel;
        [SerializeField] float fixedPanelWidth = 0.3f;
        [Tooltip("Fixed curtain rod above the window (cylinder along the wall). When set, both panels hang from it.")]
        [SerializeField] Transform rodLine;
        [Tooltip("Pull wand (cylinder) hanging from the rail down to the grab point.")]
        [SerializeField] Transform wand;
        [Tooltip("Fabric is this many times the closed width (folds even when closed).")]
        [SerializeField] float fullness = 1.4f;

        [Header("Rules")]
        [Tooltip("Edge within this fraction of the end = reached the marker.")]
        [SerializeField, Range(0.8f, 1f)] float successFraction = 0.95f;
        [Tooltip("Let go after moving more than this (m) = failed attempt.")]
        [SerializeField] float failAfterMoved = 0.05f;

        [Header("Colours")]
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color nearColor = new Color(1f, 0.85f, 0.3f, 0.55f);
        [SerializeField] Color doneColor = new Color(0.2f, 1f, 0.35f, 0.7f);

        public float TargetElevationDeg { get; private set; }

        Vector3 m_P0, m_P1;   // slide path (world), P1 = marker
        Vector3 m_Side;       // unit vector toward the affected side
        Vector3 m_Fwd;        // seat forward (toward the window)
        float m_Fabric;       // real fabric width of the moving panel (m)
        float m_U;            // 0 = closed, 1 = at the marker
        float m_MaxU;
        float m_MaxElevation;
        IXRSelectInteractor m_Interactor;
        bool m_FilterAdded;
        bool m_Resetting;
        MaterialPropertyBlock m_Block;

        float PathLength => Vector3.Distance(m_P0, m_P1);

        void Awake()
        {
            m_Block = new MaterialPropertyBlock();
            if (edgeHandle != null)
            {
                edgeHandle.selectEntered.AddListener(OnGrab);
                edgeHandle.selectExited.AddListener(OnRelease);
                edgeHandle.enabled = false;
            }
        }

        System.Collections.IEnumerator Start()
        {
            // Hang the curtain in its real place already in the room overview (before the task starts):
            // wait until RoomFlow gave this task its station, then lay it out from the seat.
            for (int i = 0; i < 60 && Station == null; i++) yield return null;
            if (!IsRunning && Station != null) Arrange(fromSeat: true);
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FilterAdded && selectFilter != null && edgeHandle != null)
            {
                edgeHandle.selectFilters.Add(selectFilter);
                m_FilterAdded = true;
            }
            Arrange();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            ReleaseHandle();
            m_U = m_MaxU = 0f;
            m_MaxElevation = 0f;
            ApplyCurtain();
            SetMarker(idleColor);
            if (edgeHandle != null) edgeHandle.enabled = true;
        }

        protected override void OnLevelChanged(int newLevel) => Arrange();

        protected override void OnTaskEnd(bool success)
        {
            ReleaseHandle();
            if (edgeHandle != null) edgeHandle.enabled = false;
            if (!success) { m_U = 0f; ApplyCurtain(); }
        }

        protected override void OnTaskAbort()
        {
            ReleaseHandle();
            if (edgeHandle != null) edgeHandle.enabled = false;
            m_U = 0f;
            ApplyCurtain();
            SetMarker(idleColor);
        }

        // ---------- Grab ----------

        void OnGrab(SelectEnterEventArgs args)
        {
            m_Interactor = args.interactorObject;
            if (slideSound != null && !slideSound.isPlaying) slideSound.Play();
        }

        void OnRelease(SelectExitEventArgs args)
        {
            m_Interactor = null;
            if (slideSound != null) slideSound.Stop();
            if (m_Resetting || !IsRunning) return;

            if (m_U * PathLength > failAfterMoved)
            {
                RecordBest("sideElevationDeg", m_MaxElevation, "deg");
                RecordBest("slidePercent", m_MaxU * 100f, "%");
                FailAttempt("أُفلتت الستارة قبل العلامة");
            }
        }

        void ReleaseHandle()
        {
            m_Resetting = true;
            GrabbableReset.Release(edgeHandle);
            m_Resetting = false;
            m_Interactor = null;
            if (slideSound != null) slideSound.Stop();
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning || m_Interactor == null) return;

            var attach = m_Interactor.GetAttachTransform(edgeHandle);
            Vector3 hand = attach != null ? attach.position : m_Interactor.transform.position;
            float len = Mathf.Max(0.01f, PathLength);
            float u = Mathf.Clamp01(Vector3.Dot(hand - m_P0, m_Side) / len);

            // Leaning the trunk sideways is not a shoulder movement: the curtain does not advance.
            bool leaning = Hands != null && Hands.IsTrunkLeaning;
            if (!leaning || u < m_U) m_U = u;
            m_MaxU = Mathf.Max(m_MaxU, m_U);
            if (Hands != null && !leaning) m_MaxElevation = Mathf.Max(m_MaxElevation, Hands.AffectedShoulderElevation);
            ApplyCurtain();
            SetMarker(m_U > 0.75f ? nearColor : idleColor);

            if (m_U >= successFraction)
            {
                SetMarker(doneColor);
                RecordBest("sideElevationDeg", m_MaxElevation, "deg");
                RecordBest("slidePercent", 100f, "%");
                AwardXP(10, "curtain opened");
                if (m_MaxElevation > PatientProfile.Current.maxSideElevationDeg)
                {
                    AwardXP(20, "personal best side lift");
                    Notify("personal_best", $"{m_MaxElevation:0}");
                }
                m_U = 1f;
                ApplyCurtain();
                Succeed();
            }
        }

        // ---------- Layout / visuals ----------

        void Arrange() => Arrange(fromSeat: false);

        /// <param name="fromSeat">true = estimate the shoulder from the seat (room overview, the patient is not seated here yet).</param>
        void Arrange(bool fromSeat)
        {
            var profile = PatientProfile.Current;
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);
            m_Side = right * sideSign;
            m_Fwd = fwd;
            Vector3 shoulder = fromSeat
                ? seat.position + Vector3.up * (RoomFlow.SeatedEyeHeight - 0.22f) + right * (0.17f * sideSign)
                : TaskLayout.Shoulder(seat, right, sideSign);
            TargetElevationDeg = TaskLayout.LevelElevation(profile.maxSideElevationDeg, LevelPercent, minElevationDeg, maxElevationDeg);
            // After the rest: clearly easier – a lower side lift, so a shorter slide.
            TargetElevationDeg = AfterRest(TargetElevationDeg, Mathf.Max(25f, TargetElevationDeg - 15f));
            float forward = Mathf.Clamp(profile.maxReachM * 0.7f, minForward, maxForward);
            // Never push the curtain into the wall in front.
            Vector3 probe = new Vector3(seat.position.x, 0.3f, seat.position.z);
            if (Physics.Raycast(probe, fwd, out var wallHit, 2f, ~0, QueryTriggerInteraction.Ignore))
                forward = Mathf.Min(forward, Vector3.Dot(wallHit.point - shoulder, fwd) - minWallGap);
            forward = Mathf.Max(0.25f, forward);
            float reach = Mathf.Max(profile.maxReachM, forward + 0.05f);

            m_P1 = TaskLayout.ArmPoint(shoulder, fwd, m_Side, TargetElevationDeg, reach, forward);
            m_P1.y = Mathf.Max(m_P1.y, seat.position.y + minHandHeight);

            // Start: in front of the body, a little past the midline toward the unaffected side, same height.
            Vector3 mid = new Vector3(seat.position.x, 0f, seat.position.z);
            Vector3 p1Flat = new Vector3(m_P1.x, 0f, m_P1.z);
            float sideOfP1 = Vector3.Dot(p1Flat - mid, m_Side);
            m_P0 = m_P1 - m_Side * (sideOfP1 + startPastMidline);
            if (PathLength < 0.15f) m_P0 = m_P1 - m_Side * 0.15f; // always a real slide

            if (sideMarker != null)
            {
                sideMarker.transform.position = m_P1;
                sideMarker.transform.rotation = Quaternion.LookRotation(fwd);
            }
            m_Fabric = Mathf.Max(0.2f, Vector3.Dot(Flat(Anchor()) - Flat(m_P0), m_Side)) * fullness;

            if (rail != null && rodLine == null)
            {
                float top = Top;
                Vector3 back = fwd * clothBehindPath;
                Vector3 a = m_P0 - m_Side * (fixedPanel != null ? fixedPanelWidth + 0.12f : 0.25f) + back;
                Vector3 b = m_P1 + m_Side * (bunchedWidth + 0.12f) + back;
                a.y = b.y = top + 0.03f;
                var rod = rail.GetComponent<CurtainRod>();
                if (rod != null) rod.SetSpan(a, b, fwd);
                else
                {
                    rail.position = (a + b) * 0.5f;
                    rail.rotation = Quaternion.LookRotation(fwd);
                    rail.localScale = new Vector3(Vector3.Distance(a, b), 0.03f, 0.03f);
                }
            }
            if (fixedPanel != null)
            {
                // The other curtain. With a fixed rod: it covers the window from the rod end (unaffected side)
                // to where the moving curtain closes, so the closed pair meets in the middle like real curtains.
                float h = ClothTop - clothBottom, width;
                Vector3 c;
                if (rodLine != null)
                {
                    RodEnds(out var unaffectedEnd, out _);
                    Vector3 from = unaffectedEnd + m_Side * 0.08f;
                    width = Mathf.Max(0.15f, Vector3.Dot(Flat(m_P0) - Flat(from), m_Side));
                    c = ToClothPlane(from + m_Side * (width / 2f));
                }
                else
                {
                    width = fixedPanelWidth;
                    c = ToClothPlane(m_P0 - m_Side * (fixedPanelWidth / 2f + 0.03f));
                }
                fixedPanel.SetPositionAndRotation(new Vector3(c.x, clothBottom + h / 2f, c.z), Quaternion.LookRotation(fwd));
                var cc = fixedPanel.GetComponent<CurtainCloth>();
                if (cc != null) { fixedPanel.localScale = Vector3.one; cc.SetShape(width, h, width * 1.7f); }
                else fixedPanel.localScale = new Vector3(width, h, 0.03f);
            }
            ApplyCurtain();
        }

        float Top => Mathf.Max(clothTop, m_P1.y + 0.35f);

        /// <summary>Top of the cloth: just under the fixed rod (rings), or the computed rail height.</summary>
        float ClothTop => rodLine != null ? rodLine.position.y - 0.035f : Top;

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Same point moved (along the seat forward) onto the plane where the cloth hangs.</summary>
        Vector3 ToClothPlane(Vector3 p) => rodLine != null
            ? p + m_Fwd * Vector3.Dot(rodLine.position - p, m_Fwd)
            : p + m_Fwd * clothBehindPath;

        /// <summary>Ends of the fixed rod (a cylinder: 2 × scale.y long on its local up).</summary>
        void RodEnds(out Vector3 unaffectedEnd, out Vector3 affectedEnd)
        {
            Vector3 axis = rodLine.up * rodLine.lossyScale.y;
            Vector3 a = rodLine.position - axis, b = rodLine.position + axis;
            bool aIsUnaffected = Vector3.Dot(a - b, m_Side) < 0f;
            unaffectedEnd = aIsUnaffected ? a : b;
            affectedEnd = aIsUnaffected ? b : a;
        }

        /// <summary>Where the opened curtain gathers (affected side), kept on the rod.</summary>
        Vector3 Anchor()
        {
            Vector3 anchor = m_P1 + m_Side * bunchedWidth;
            if (rodLine != null)
            {
                RodEnds(out _, out var affectedEnd);
                float over = Vector3.Dot(Flat(anchor) - Flat(affectedEnd), m_Side) + 0.06f;
                if (over > 0f) anchor -= m_Side * over;
            }
            return anchor;
        }

        void ApplyCurtain()
        {
            Vector3 edge = Vector3.Lerp(m_P0, m_P1, m_U);
            if (edgeHandle != null) edgeHandle.transform.position = edge;
            float top = ClothTop;

            // Pull wand: hangs from the curtain's leading edge at the rod down to the grab point.
            if (wand != null)
            {
                Vector3 hangPoint = ToClothPlane(edge);
                hangPoint.y = top;
                Vector3 dir = hangPoint - edge;
                float len = Mathf.Max(0.05f, dir.magnitude);
                wand.SetPositionAndRotation((edge + hangPoint) * 0.5f, Quaternion.FromToRotation(Vector3.up, dir / len));
                wand.localScale = new Vector3(0.016f, len / 2f, 0.016f);
            }
            if (curtainPanel == null) return;

            // Moving cloth: from where it gathers (affected side) to the leading edge.
            Vector3 anchor = Anchor();
            float width = Mathf.Max(0.04f, Vector3.Distance(Flat(anchor), Flat(edge)));
            float height = top - clothBottom;
            Vector3 c = ToClothPlane((anchor + edge) * 0.5f);
            Vector3 f = m_Fwd.sqrMagnitude > 0.0001f ? m_Fwd : Vector3.forward;
            curtainPanel.SetPositionAndRotation(new Vector3(c.x, clothBottom + height * 0.5f, c.z), Quaternion.LookRotation(f));
            var cloth = curtainPanel.GetComponent<CurtainCloth>();
            if (cloth != null)
            {
                curtainPanel.localScale = Vector3.one;
                cloth.SetShape(width, height, Mathf.Max(m_Fabric, width * 1.05f));
            }
            else curtainPanel.localScale = new Vector3(width, height, 0.02f);
        }

        void SetMarker(Color c)
        {
            if (sideMarker == null) return;
            sideMarker.GetPropertyBlock(m_Block);
            m_Block.SetColor("_BaseColor", c);
            sideMarker.SetPropertyBlock(m_Block);
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            if (Hands != null) rows.Add(("رفع الكتف الآن", $"{Hands.AffectedShoulderElevation:0}°"));
            rows.Add(("الهدف للمستوى", $"{TargetElevationDeg:0}°"));
            rows.Add(("خط الأساس الجانبي", $"{PatientProfile.Current.maxSideElevationDeg:0}°"));
            rows.Add(("فتح الستارة", $"{m_U * 100f:0}%"));
            if (Hands != null && Hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }
    }
}
