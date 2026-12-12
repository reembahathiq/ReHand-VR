using System.Collections.Generic;
using ReHand.Core;
using ReHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// B2 – Open the curtains (shoulder abduction / side reach).
    /// Grab the curtain's leading edge and slide it along the rail to the glowing side marker.
    /// Success: the edge reaches the marker while still held.
    /// Failed attempt: the edge is let go before the marker (after moving more than a few cm).
    /// A success with trunk lean is not counted: the curtain slides back (not a failure).
    ///
    /// The curtain rig is placed at task start from the patient: the rail height follows the level's
    /// side lift (profile maxSideElevationDeg × level %), the marker is out to the AFFECTED side at the
    /// level's reach. The edge only moves along the rail (rig local +X), never off it.
    /// </summary>
    public class CurtainSlideTask : TaskBase, IPausableTask
    {
        [Header("B2 objects")]
        [Tooltip("Rig: pivot = the edge's closed position AT THE RAIL (top of the curtain), local +X = slide direction (set at runtime). Its height never changes.")]
        [SerializeField] Transform curtainRig;
        [Tooltip("Curtain leading edge (moves along rig local X). Full-height hem bar is its child.")]
        [SerializeField] XRSimpleInteractable edgeHandle;
        [Tooltip("Grab point on the edge (tie-back / glow). Moved to the level's hand height.")]
        [SerializeField] Transform grabPoint;
        [Tooltip("Collider of the edge that the hand grabs. Its centre follows the grab point.")]
        [SerializeField] BoxCollider grabCollider;
        [Tooltip("Moving cloth panel (child of the rig, pivot at its centre, 1 m wide at scale 1). It spans from the edge to its anchor and bunches up as the edge moves.")]
        [SerializeField] Transform cloth;
        [Tooltip("Width of the bunched-up cloth at the end of the slide (m).")]
        [SerializeField] float bunchWidth = 0.14f;
        [Tooltip("Rail visual: a cylinder turned along X; resized to cover the window and the slide at runtime.")]
        [SerializeField] Transform railVisual;
        [Tooltip("How far the rail goes past the closed edge on the other side (m).")]
        [SerializeField] float railBehind = 0.8f;
        [Tooltip("Grab height (m above the floor) when the layout is not adapted.")]
        [SerializeField] float defaultGrabHeight = 1.15f;
        [Tooltip("Side marker at the end of the slide.")]
        [SerializeField] Transform endMarker;
        [SerializeField] MarkerGlow endGlow;
        [SerializeField] MarkerGlow handleGlow;
        [Tooltip("Only the affected hand, near grab only.")]
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional curtain swish while sliding.")]
        [SerializeField] AudioSource slideSound;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [SerializeField, Range(0.5f, 1f)] float reachFraction = 0.85f;
        [SerializeField] float minSideElevationDeg = 30f;
        [SerializeField] float maxSideElevationDeg = 110f;
        [Tooltip("Rail distance in front of the seat point (m). Keep it just in front of the window.")]
        [SerializeField] float railForward = 0.44f;
        [Tooltip("Closed edge: this far toward the UNaffected side of the seat centre (m).")]
        [SerializeField] float startInner = 0.05f;
        [SerializeField] float minRailHeight = 0.85f;
        [SerializeField] float maxRailHeight = 1.75f;
        [Tooltip("Slide length when the layout is not adapted (m).")]
        [SerializeField] float defaultSlideLength = 0.5f;
        [SerializeField] float minSlideLength = 0.25f;
        [SerializeField] float maxSlideLength = 0.8f;

        [Header("Rules")]
        [Tooltip("Edge within this of the marker = reached (m).")]
        [SerializeField] float reachTolerance = 0.02f;
        [Tooltip("Let go after moving more than this = failed attempt; less = just re-gripping (m).")]
        [SerializeField] float minMoveForFail = 0.04f;

        public float SlideLength { get; private set; }
        public float TargetSideElevationDeg { get; private set; }
        public float EdgeX { get; private set; }

        IXRSelectInteractor m_Holder;
        float m_EdgeAtGrab;
        float m_HandAtGrab;
        bool m_Leaned;
        float m_MaxElevation;
        float m_BestSlide;
        bool m_FilterAdded;
        bool m_Resetting;
        float m_RigY;

        public bool Paused { get; private set; }

        /// <summary>Wait between attempts (Noor asks "try again?"): the curtain cannot be grabbed.</summary>
        public void SetPaused(bool paused)
        {
            Paused = paused;
            if (paused) ReleaseHolder();
            if (IsRunning && edgeHandle != null) edgeHandle.enabled = !paused;
        }
        float m_GrabLocalY;

        // ---------- Unity ----------

        void Awake()
        {
            SlideLength = defaultSlideLength;
            m_RigY = curtainRig != null ? curtainRig.position.y : 2.05f;
            m_GrabLocalY = defaultGrabHeight - m_RigY;
            if (edgeHandle != null)
            {
                edgeHandle.selectEntered.AddListener(OnEdgeGrabbed);
                edgeHandle.selectExited.AddListener(OnEdgeReleased);
                edgeHandle.enabled = false;
            }
            ApplySlideLength();
            SetEdge(0f);
            SetGlows(MarkerGlow.GlowState.Off, MarkerGlow.GlowState.Off);
        }

        void OnDestroy()
        {
            if (edgeHandle == null) return;
            edgeHandle.selectEntered.RemoveListener(OnEdgeGrabbed);
            edgeHandle.selectExited.RemoveListener(OnEdgeReleased);
        }

        void Update()
        {
            if (!IsRunning || Paused || m_Holder == null || curtainRig == null) return;

            // Edge follows the hand along the rail only.
            var attach = m_Holder.GetAttachTransform(edgeHandle);
            float handX = Vector3.Dot(attach.position - curtainRig.position, curtainRig.right);
            float before = EdgeX;
            SetEdge(Mathf.Clamp(m_EdgeAtGrab + (handX - m_HandAtGrab), 0f, SlideLength));

            if (slideSound != null)
            {
                bool moving = Mathf.Abs(EdgeX - before) > 0.0005f;
                if (moving && !slideSound.isPlaying) slideSound.Play();
                else if (!moving && slideSound.isPlaying) slideSound.Pause();
            }

            if (Hands != null)
            {
                Vector3 hand = Hands.AffectedPosition;
                m_MaxElevation = Mathf.Max(m_MaxElevation, RehabMath.ShoulderElevation(Hands.AffectedShoulder, hand));
                if (Hands.IsTrunkLeaning) m_Leaned = true;
            }

            bool near = EdgeX >= SlideLength - reachTolerance * 3f;
            if (endGlow != null) endGlow.SetState(near ? MarkerGlow.GlowState.Near : MarkerGlow.GlowState.Idle);

            if (EdgeX >= SlideLength - reachTolerance)
                OnReachedMarker();
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FilterAdded && selectFilter != null && edgeHandle != null)
            {
                edgeHandle.selectFilters.Add(selectFilter);
                m_FilterAdded = true;
            }
            m_BestSlide = 0f;
            Paused = false;
            ArrangeForPatient();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            ReleaseHolder();
            SetEdge(0f);
            m_Leaned = false;
            m_MaxElevation = 0f;
            if (edgeHandle != null) edgeHandle.enabled = !Paused;
            SetGlows(MarkerGlow.GlowState.Idle, MarkerGlow.GlowState.Idle);
        }

        protected override void OnLevelChanged(int newLevel) => ArrangeForPatient();

        protected override void OnTaskEnd(bool success)
        {
            ReleaseHolder();
            if (edgeHandle != null) edgeHandle.enabled = false;
            if (slideSound != null) slideSound.Stop();
            SetGlows(success ? MarkerGlow.GlowState.Done : MarkerGlow.GlowState.Off, MarkerGlow.GlowState.Off);
        }

        protected override void OnTaskAbort()
        {
            ReleaseHolder();
            SetEdge(0f);
            if (edgeHandle != null) edgeHandle.enabled = false;
            if (slideSound != null) slideSound.Stop();
            SetGlows(MarkerGlow.GlowState.Off, MarkerGlow.GlowState.Off);
        }

        // ---------- Edge events ----------

        void OnEdgeGrabbed(SelectEnterEventArgs args)
        {
            if (!IsRunning || curtainRig == null) return;
            m_Holder = args.interactorObject;
            var attach = m_Holder.GetAttachTransform(edgeHandle);
            m_HandAtGrab = Vector3.Dot(attach.position - curtainRig.position, curtainRig.right);
            m_EdgeAtGrab = EdgeX;
            if (handleGlow != null) handleGlow.SetState(MarkerGlow.GlowState.Near);
        }

        void OnEdgeReleased(SelectExitEventArgs args)
        {
            if (m_Resetting) return;
            m_Holder = null;
            if (slideSound != null) slideSound.Pause();
            if (!IsRunning) return;
            if (handleGlow != null) handleGlow.SetState(MarkerGlow.GlowState.Idle);

            if (EdgeX > minMoveForFail)
            {
                m_BestSlide = Mathf.Max(m_BestSlide, EdgeX);
                RecordBest("curtainSlideM", EdgeX, "m");
                FailAttempt("أفلتَّ الستارة قبل العلامة");
            }
            else
            {
                SetEdge(0f); // only re-gripping
            }
        }

        void OnReachedMarker()
        {
            ReleaseHolder();

            // Trunk lean → not counted: the curtain slides back.
            if (m_Leaned)
            {
                SetEdge(0f);
                m_Leaned = false;
                m_MaxElevation = 0f;
                Notify("trunk_lean", "حاول أن تبقي ظهرك على الكرسي");
                return;
            }

            m_BestSlide = Mathf.Max(m_BestSlide, SlideLength);
            RecordBest("curtainSlideM", SlideLength, "m");
            RecordBest("sideElevationDeg", m_MaxElevation, "deg");
            AwardXP(10, "curtain opened without letting go");
            if (m_MaxElevation > PatientProfile.Current.maxSideElevationDeg)
            {
                AwardXP(20, "personal best side lift");
                Notify("personal_best", $"{m_MaxElevation:0}");
            }
            Succeed();
        }

        // ---------- Layout ----------

        void ArrangeForPatient()
        {
            ReleaseHolder();
            SetEdge(0f);
            if (!adaptLayoutToPatient || curtainRig == null || Hands == null || Hands.Head == null)
            {
                ApplySlideLength();
                return;
            }

            var profile = PatientProfile.Current;
            float sideSign = profile.affectedSide == HandSide.Right ? 1f : -1f;
            Transform seat = Station != null ? Station.SeatPoint : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            TargetSideElevationDeg = Mathf.Clamp(profile.maxSideElevationDeg * LevelPercent / 100f,
                minSideElevationDeg, maxSideElevationDeg);
            float theta = TargetSideElevationDeg * Mathf.Deg2Rad;
            float reach = profile.maxReachM * reachFraction;
            Vector3 shoulder = Hands.AffectedShoulder;

            // Grab height: hand height for this side lift. The rail itself stays above the window.
            float grabY = Mathf.Clamp(shoulder.y - reach * Mathf.Cos(theta), minRailHeight, Mathf.Min(maxRailHeight, m_RigY - 0.15f));
            m_GrabLocalY = grabY - m_RigY;

            // Marker: out to the affected side, past the shoulder by the arm's sideways reach.
            float shoulderLateral = Vector3.Dot(shoulder - seat.position, right) * sideSign; // ≈ 0.17
            float endLateral = shoulderLateral + reach * Mathf.Sin(theta);
            float startLateral = -startInner;
            SlideLength = Mathf.Clamp(endLateral - startLateral, minSlideLength, maxSlideLength);

            // Local +X of the rig = slide direction (toward the affected side).
            Vector3 lookDir = sideSign > 0f ? fwd : -fwd;
            Vector3 pivot = seat.position + fwd * railForward + right * (startLateral * sideSign);
            pivot.y = m_RigY;
            curtainRig.SetPositionAndRotation(pivot, Quaternion.LookRotation(lookDir));
            ApplySlideLength();
        }

        void ApplySlideLength()
        {
            // Grab point and end marker at the level's hand height.
            if (grabPoint != null) grabPoint.localPosition = new Vector3(0f, m_GrabLocalY, 0f);
            if (grabCollider != null) grabCollider.center = new Vector3(0f, m_GrabLocalY, 0f);
            if (endMarker != null) endMarker.localPosition = new Vector3(SlideLength, m_GrabLocalY, 0f);

            // Rail from behind the closed edge to past the bunched cloth.
            if (railVisual != null)
            {
                float from = -railBehind, to = SlideLength + bunchWidth + 0.1f;
                var s = railVisual.localScale;
                railVisual.localScale = new Vector3(s.x, (to - from) / 2f, s.z); // cylinder height = 2 units
                var p = railVisual.localPosition;
                railVisual.localPosition = new Vector3((from + to) / 2f, p.y, p.z);
            }
            SetEdge(EdgeX);
        }

        // ---------- Helpers ----------

        /// <summary>Moves the edge; the cloth spans edge → anchor (bunched at the end of the slide).</summary>
        void SetEdge(float x)
        {
            EdgeX = x;
            if (edgeHandle != null) edgeHandle.transform.localPosition = new Vector3(x, 0f, 0f);
            if (cloth != null)
            {
                float anchor = SlideLength + bunchWidth;
                float width = Mathf.Max(bunchWidth, anchor - x);
                var s = cloth.localScale;
                cloth.localScale = new Vector3(width, s.y, s.z);
                var p = cloth.localPosition;
                cloth.localPosition = new Vector3(anchor - width / 2f, p.y, p.z);
            }
        }

        void ReleaseHolder()
        {
            if (edgeHandle != null && edgeHandle.isSelected && edgeHandle.interactionManager != null)
            {
                m_Resetting = true;
                edgeHandle.interactionManager.CancelInteractableSelection((IXRSelectInteractable)edgeHandle);
                m_Resetting = false;
            }
            m_Holder = null;
            if (slideSound != null) slideSound.Pause();
        }

        void SetGlows(MarkerGlow.GlowState end, MarkerGlow.GlowState handle)
        {
            if (endGlow != null) endGlow.SetState(end);
            if (handleGlow != null) handleGlow.SetState(handle);
        }

        /// <summary>Therapist panel: slide progress, target side lift, live side lift.</summary>
        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("سحب الستارة", $"{EdgeX * 100f:0} / {SlideLength * 100f:0} سم"));
            rows.Add(("رفع جانبي مطلوب", $"{TargetSideElevationDeg:0}°"));
            if (Hands != null)
                rows.Add(("رفع الذراع الآن", $"{RehabMath.ShoulderElevation(Hands.AffectedShoulder, Hands.AffectedPosition):0}°"));
            rows.Add(("خط الأساس الجانبي", $"{PatientProfile.Current.maxSideElevationDeg:0}°"));
            rows.Add(("أفضل سحب", $"{m_BestSlide * 100f:0} سم"));
            if (Hands != null && Hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }
    }
}
