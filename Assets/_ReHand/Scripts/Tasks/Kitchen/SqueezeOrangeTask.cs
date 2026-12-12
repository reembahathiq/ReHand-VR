using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Kitchen
{
    /// <summary>
    /// K3 – Squeeze the orange over the glass ("grip control", not force: the headset cannot measure force).
    /// Grip = hand closure 0–100 % from HandSource (hands: average finger curl; controllers: analog grip button).
    /// 1. Carry: take the orange and bring it over the glass → it settles on top of the glass (like a juicer).
    /// 2. Open the hand (closure below the band), then squeeze: keep the grip inside the green band
    ///    (60–80 % at 100 %) for 'hold seconds' in a row while the hand stays at the orange. Juice fills the glass.
    /// Success: held in the band for the hold time.
    /// Failed attempt: grip goes over the band (too hard) or, after reaching the band, drops under it (too loose).
    /// The orange stays on the glass between attempts. Dropping the orange while carrying is not a failure (it comes back).
    /// Level: easier = wider band and shorter hold (50 %: 55–85 %, 3 s; 100 %: 60–80 %, 5 s).
    /// A gauge next to the glass shows the band (green), the current grip (white line) and goes red when too hard.
    /// </summary>
    public class SqueezeOrangeTask : TaskBase
    {
        public const string TooHardReason = "الضغط أقوى من المنطقة الخضراء";
        public const string TooSoftReason = "القبضة أرخى من المنطقة الخضراء";

        [Header("K3 objects")]
        [SerializeField] XRGrabInteractable orange;
        [Tooltip("The glass (its renderer becomes see-through so the juice shows). Pivot = centre.")]
        [SerializeField] Transform glass;
        [Tooltip("Zone over the glass: the orange settles when it enters it while held.")]
        [SerializeField] PlacementTarget squeezeTarget;
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional squish/juice sound.")]
        [SerializeField] AudioSource squeezeSound;

        [Header("Band (grip closure 0-1)")]
        [SerializeField] float bandCentre = 0.70f;
        [Tooltip("Half width of the band at 100 % (0.10 = 60–80 %).")]
        [SerializeField] float halfWidthHard = 0.10f;
        [Tooltip("Half width at the easiest level, 50 %.")]
        [SerializeField] float halfWidthEasy = 0.15f;
        [SerializeField] float holdSecondsHard = 5f;
        [SerializeField] float holdSecondsEasy = 3f;
        [Tooltip("Over the band this long = too hard (s). Filters tracking jitter.")]
        [SerializeField] float overSeconds = 0.3f;
        [Tooltip("Under the band this long (after reaching it) = too loose (s).")]
        [SerializeField] float underSeconds = 0.6f;
        [Tooltip("The squeeze counts only with the hand this close to the orange (m).")]
        [SerializeField] float handNearRadius = 0.2f;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [SerializeField] float forward = 0.55f;
        [SerializeField] float sideSpacing = 0.13f;
        [SerializeField] float dropBelowCounter = 0.1f;

        enum Phase { Carry, OpenHand, Squeeze, Done }

        public float BandLow { get; private set; } = 0.6f;
        public float BandHigh { get; private set; } = 0.8f;
        public float HoldSeconds { get; private set; } = 5f;

        Phase m_Phase;
        Rigidbody m_Body;
        Pose m_OrangeStart;
        Vector3 m_OrangeScale;
        float m_PivotToBottom;    // orange pivot height above its lowest point (builder pivots are at the bottom)
        Vector3 m_TargetOffset;   // squeeze target relative to the glass
        float m_CounterY;
        float m_Grip;
        float m_Hold;             // seconds in the band in a row
        float m_Over, m_Under;
        bool m_ReachedBand;
        float m_BestHold;
        bool m_FilterAdded, m_Resetting;

        // Visuals made at runtime
        Transform m_Juice;
        Transform m_Gauge, m_GaugeLine;
        Renderer m_GaugeBand, m_GaugeLineR;
        float m_GlassHeight, m_GlassBottomY;

        void Awake()
        {
            if (orange != null)
            {
                m_Body = orange.GetComponent<Rigidbody>();
                m_OrangeStart = new Pose(orange.transform.position, orange.transform.rotation);
                m_OrangeScale = orange.transform.localScale;
                var r = orange.GetComponentInChildren<Renderer>();
                m_PivotToBottom = r != null ? orange.transform.position.y - r.bounds.min.y : 0f;
                m_CounterY = orange.transform.position.y;
                orange.selectExited.AddListener(_ => OnOrangeReleased());
                orange.enabled = false;
            }
            if (glass != null && squeezeTarget != null) m_TargetOffset = squeezeTarget.transform.position - glass.position;
            BuildVisuals();
            ShowGauge(false);
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FilterAdded && selectFilter != null && orange != null)
            {
                orange.selectFilters.Add(selectFilter);
                m_FilterAdded = true;
            }
            m_BestHold = 0f;
            ApplyLevel();
            Arrange();
            ResetOrange();
            m_Phase = Phase.Carry;
        }

        protected override void OnAttemptBegin(int attempt)
        {
            m_Hold = m_Over = m_Under = 0f;
            m_ReachedBand = false;
            SetJuice(0f);
            if (m_Phase == Phase.Carry || orange == null)
            {
                ResetOrange();
                orange.enabled = true;
                ShowGauge(false);
            }
            else
            {
                m_Phase = Phase.OpenHand; // the orange stays on the glass: squeeze again
                ShowGauge(true);
            }
        }

        protected override void OnLevelChanged(int newLevel) => ApplyLevel();

        protected override void OnTaskEnd(bool success)
        {
            if (orange != null && m_Phase == Phase.Carry) orange.enabled = false;
            ShowGauge(false);
        }

        protected override void OnTaskAbort()
        {
            m_Phase = Phase.Carry;
            ResetOrange();
            if (orange != null) orange.enabled = false;
            SetJuice(0f);
            ShowGauge(false);
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning || orange == null) return;

            if (m_Phase == Phase.Carry)
            {
                if (orange.isSelected && squeezeTarget != null && squeezeTarget.Contains(m_Body))
                    SettleOnGlass();
                else if (!orange.isSelected && orange.transform.position.y < m_CounterY - dropBelowCounter)
                    ResetOrange(); // dropped while carrying: back on the counter, not a failure
                return;
            }

            m_Grip = HandNear() && Hands != null ? Hands.AffectedGripClosure : 0f;
            UpdateGauge();

            if (m_Phase == Phase.OpenHand)
            {
                if (m_Grip < BandLow - 0.05f) { m_Phase = Phase.Squeeze; Notify("orange_squeeze_now", ""); }
                return;
            }
            if (m_Phase != Phase.Squeeze) return;

            float dt = Time.deltaTime;
            if (m_Grip > BandHigh)
            {
                m_Over += dt;
                m_Hold = 0f;
                if (m_Over >= overSeconds) { FailAttempt(TooHardReason); return; }
            }
            else m_Over = 0f;

            if (m_Grip >= BandLow && m_Grip <= BandHigh)
            {
                m_ReachedBand = true;
                m_Under = 0f;
                m_Hold += dt;
                m_BestHold = Mathf.Max(m_BestHold, m_Hold);
                if (squeezeSound != null && !squeezeSound.isPlaying) squeezeSound.Play();
            }
            else if (m_Grip < BandLow && m_ReachedBand)
            {
                m_Under += dt;
                if (m_Under >= underSeconds) { FailAttempt(TooSoftReason); return; }
            }

            float fill = Mathf.Clamp01(m_Hold / HoldSeconds);
            SetJuice(fill);
            orange.transform.localScale = Vector3.Scale(m_OrangeScale, new Vector3(1f + 0.08f * fill, 1f - 0.25f * fill, 1f + 0.08f * fill));

            if (m_Hold >= HoldSeconds)
            {
                m_Phase = Phase.Done;
                RecordBest("gripHoldInBandSeconds", m_Hold, "s");
                AwardXP(10, "steady grip in the band");
                AwardXP(5, "steady");
                ShowGauge(false);
                Succeed();
            }
        }

        void SettleOnGlass()
        {
            m_Resetting = true;
            var pose = new Pose(new Vector3(glass.position.x, m_GlassBottomY + m_GlassHeight + m_PivotToBottom, glass.position.z),
                                Quaternion.identity);
            GrabbableReset.Reset(orange, pose, kinematic: true);
            m_Resetting = false;
            orange.enabled = false;
            m_Phase = Phase.OpenHand;
            ShowGauge(true);
            Notify("orange_on_glass", "");
        }

        void OnOrangeReleased()
        {
            if (m_Resetting || !IsRunning || m_Phase != Phase.Carry) return;
            // Released somewhere on the counter: fine, it can be taken again (drops are handled in Update).
        }

        bool HandNear()
        {
            if (Hands == null || orange == null || !Hands.TryGetAffectedPose(out var p)) return false;
            return Vector3.Distance(p.position, orange.transform.position) <= handNearRadius;
        }

        // ---------- Level / layout ----------

        void ApplyLevel()
        {
            float t = Mathf.InverseLerp(50f, 100f, LevelPercent);
            float half = Mathf.Lerp(halfWidthEasy, halfWidthHard, t);
            half = AfterRest(half, 0.2f);                       // after the rest: band 50–90 %
            BandLow = Mathf.Clamp01(bandCentre - half);
            BandHigh = Mathf.Clamp01(bandCentre + half);
            HoldSeconds = Mathf.Lerp(holdSecondsEasy, holdSecondsHard, t);
            HoldSeconds = AfterRest(HoldSeconds, 2.5f);         // ...and a 2.5 s hold
            UpdateGaugeBand();
        }

        void Arrange()
        {
            if (!adaptLayoutToPatient || glass == null || orange == null) return;
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);
            Vector3 c = seat.position + fwd * forward;
            // Glass in front of the affected hand, orange beside it toward the middle.
            Vector3 g = c + right * (sideSign * sideSpacing);
            glass.position = new Vector3(g.x, glass.position.y, g.z);
            if (squeezeTarget != null) squeezeTarget.transform.position = glass.position + m_TargetOffset;
            Vector3 o = c - right * (sideSign * sideSpacing * 0.5f);
            m_OrangeStart = new Pose(new Vector3(o.x, m_CounterY, o.z), m_OrangeStart.rotation);
            PlaceVisuals(fwd, right, sideSign);
        }

        void ResetOrange()
        {
            if (orange == null) return;
            if (squeezeTarget != null) squeezeTarget.ResetTarget(); // in case it "placed" (locked) the orange
            m_Resetting = true;
            GrabbableReset.Reset(orange, m_OrangeStart);
            m_Resetting = false;
            orange.transform.localScale = m_OrangeScale;
            orange.enabled = IsRunning;
        }

        // ---------- Visuals ----------

        void BuildVisuals()
        {
            if (glass == null) return;
            var glassR = glass.GetComponent<Renderer>();
            Material lit = glassR != null ? glassR.sharedMaterial : null;
            Material clear = squeezeTarget != null && squeezeTarget.GetComponentInChildren<Renderer>() != null
                ? squeezeTarget.GetComponentInChildren<Renderer>().sharedMaterial : null;

            m_GlassHeight = glass.lossyScale.y;
            m_GlassBottomY = glass.position.y - m_GlassHeight * 0.5f;

            // See-through glass so the juice shows (the marker material is transparent).
            if (glassR != null && clear != null)
            {
                glassR.sharedMaterial = clear;
                SetColor(glassR, new Color(0.85f, 0.95f, 1f, 0.35f));
            }

            // Juice: an orange box inside the glass that grows from the bottom.
            var juice = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(juice.GetComponent<Collider>());
            juice.name = "Juice";
            juice.transform.SetParent(transform, false);
            var jr = juice.GetComponent<Renderer>();
            if (lit != null) jr.sharedMaterial = lit;
            SetColor(jr, new Color(1f, 0.6f, 0.1f));
            m_Juice = juice.transform;
            SetJuice(0f);

            // Gauge: background, green band, white line for the current grip.
            m_Gauge = new GameObject("GripGauge").transform;
            m_Gauge.SetParent(transform, false);
            var bg = Part("Back", new Vector3(0.025f, 0.2f, 0.006f), Vector3.zero, lit, new Color(0.25f, 0.25f, 0.28f));
            m_GaugeBand = Part("Band", new Vector3(0.03f, 0.04f, 0.008f), Vector3.zero, lit, new Color(0.2f, 0.85f, 0.35f));
            m_GaugeLineR = Part("Grip", new Vector3(0.04f, 0.004f, 0.01f), Vector3.zero, lit, Color.white);
            m_GaugeLine = m_GaugeLineR.transform;
            UpdateGaugeBand();
        }

        Renderer Part(string name, Vector3 size, Vector3 local, Material mat, Color c)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(m_Gauge, false);
            go.transform.localScale = size;
            go.transform.localPosition = local;
            var r = go.GetComponent<Renderer>();
            if (mat != null) r.sharedMaterial = mat;
            SetColor(r, c);
            return r;
        }

        void PlaceVisuals(Vector3 fwd, Vector3 right, float sideSign)
        {
            if (m_Gauge != null && glass != null)
            {
                // Beside the glass toward the middle, facing the patient, bottom at the counter.
                Vector3 p = glass.position + right * (sideSign * 0.09f) + Vector3.up * (0.1f - m_GlassHeight * 0.5f);
                m_Gauge.SetPositionAndRotation(p, Quaternion.LookRotation(fwd));
            }
            m_GlassBottomY = glass.position.y - m_GlassHeight * 0.5f;
            SetJuice(0f);
        }

        void UpdateGaugeBand()
        {
            if (m_GaugeBand == null) return;
            float h = 0.2f;
            m_GaugeBand.transform.localScale = new Vector3(0.03f, h * (BandHigh - BandLow), 0.008f);
            m_GaugeBand.transform.localPosition = new Vector3(0f, h * ((BandLow + BandHigh) * 0.5f - 0.5f), -0.002f);
        }

        void UpdateGauge()
        {
            if (m_GaugeLine == null) return;
            m_GaugeLine.localPosition = new Vector3(0f, 0.2f * (Mathf.Clamp01(m_Grip) - 0.5f), -0.004f);
            bool inBand = m_Grip >= BandLow && m_Grip <= BandHigh;
            SetColor(m_GaugeLineR, m_Grip > BandHigh ? new Color(1f, 0.25f, 0.2f) : inBand ? new Color(0.6f, 1f, 0.6f) : Color.white);
        }

        void ShowGauge(bool on)
        {
            if (m_Gauge != null) m_Gauge.gameObject.SetActive(on);
        }

        void SetJuice(float fill)
        {
            if (m_Juice == null || glass == null) return;
            float h = Mathf.Max(0.001f, m_GlassHeight * 0.85f * fill);
            Vector3 s = glass.lossyScale;
            m_Juice.localScale = new Vector3(s.x * 0.8f, h, s.z * 0.8f);
            m_Juice.position = new Vector3(glass.position.x, m_GlassBottomY + 0.004f + h * 0.5f, glass.position.z);
            m_Juice.rotation = glass.rotation;
            m_Juice.gameObject.SetActive(fill > 0.001f);
        }

        static void SetColor(Renderer r, Color c)
        {
            if (r == null) return;
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            r.SetPropertyBlock(block);
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("القبضة الآن", $"{m_Grip * 100f:0}%"));
            rows.Add(("المنطقة الخضراء", $"{BandLow * 100f:0}–{BandHigh * 100f:0}%"));
            rows.Add(("الثبات", $"{m_Hold:0.0}/{HoldSeconds:0} ث"));
            rows.Add(("أفضل ثبات", $"{m_BestHold:0.0} ث"));
            string step = m_Phase == Phase.Carry ? "حمل البرتقالة" : m_Phase == Phase.OpenHand ? "افتح اليد" : m_Phase == Phase.Squeeze ? "العصر" : "تم";
            rows.Add(("الخطوة", step));
            if (Hands != null) rows.Add(("الإدخال", Hands.AffectedUsesHandTracking ? "اليد" : "زر القبضة"));
        }
    }
}
