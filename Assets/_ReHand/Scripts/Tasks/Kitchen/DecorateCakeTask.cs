using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Kitchen
{
    /// <summary>
    /// K4 – Decorate the cake (steady index finger + wrist).
    /// A pale icing line (an S-curve) lies on top of the cake; its width is the allowed band (1.5 cm at 100 %).
    /// The patient puts the index fingertip on the glowing start point, then traces the line to its end;
    /// cream appears behind the fingertip. A small dot shows the fingertip: green on the line, red off it.
    /// Hands: the XR Hands index tip. Controllers: the controller position.
    /// Success: the fingertip reaches the end of the line without leaving it.
    /// Failed attempt: the fingertip leaves the band, or lifts off the cake, for longer than a short moment.
    /// Level: easier = wider band and a shorter line (50 %: 3 cm wide, 14 cm; 100 %: 1.5 cm, 20 cm).
    /// Layout: the cake is moved within the patient's reach in front of the seat; the line starts on the
    /// unaffected side and runs toward the affected side.
    /// </summary>
    public class DecorateCakeTask : TaskBase
    {
        public const string OffLineReason = "خرج الإصبع عن خط الكريمة";

        [Header("K4 objects")]
        [Tooltip("Cake cylinder. Pivot = centre; height = scale Y × 2.")]
        [SerializeField] Transform cake;
        [Tooltip("Start marker (moved to the start of the line).")]
        [SerializeField] Transform icingStart;
        [Tooltip("Optional soft sound while piping.")]
        [SerializeField] AudioSource pipeSound;

        [Header("Level")]
        [Tooltip("Line width at 100 % (m). CLAUDE.md: 1.5 cm.")]
        [SerializeField] float widthHard = 0.015f;
        [SerializeField] float widthEasy = 0.03f;
        [SerializeField] float lengthHard = 0.2f;
        [SerializeField] float lengthEasy = 0.14f;
        [Tooltip("Sideways swing of the S-curve (m).")]
        [SerializeField] float curveAmplitude = 0.03f;

        [Header("Rules")]
        [Tooltip("Fingertip counts as on the cake within this height above (or below) the top (m).")]
        [SerializeField] float heightTolerance = 0.03f;
        [Tooltip("Start: fingertip this close to the start point (m).")]
        [SerializeField] float startRadius = 0.02f;
        [Tooltip("Off the line longer than this = failed (s). Filters tracking jitter.")]
        [SerializeField] float offGraceSeconds = 0.25f;

        [Header("Layout")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [SerializeField] float cakeForward = 0.6f;

        public float LineWidth { get; private set; } = 0.015f;
        public float LineLength { get; private set; } = 0.2f;

        enum Phase { WaitStart, Tracing, Done }

        Phase m_Phase;
        readonly List<Vector3> m_Path = new List<Vector3>();   // world points on the cake top
        readonly List<float> m_Dist = new List<float>();       // distance along the path
        float m_Progress;     // metres traced
        float m_Off;
        float m_DevSum;
        int m_DevCount;
        float m_LastDistance;
        bool m_TipOk;
        Vector3 m_Fwd = Vector3.forward, m_Right = Vector3.right;
        float m_SideSign = 1f;

        LineRenderer m_Guide, m_Cream;
        Transform m_TipDot;
        Renderer m_TipDotR;

        float CakeTopY => cake != null ? cake.position.y + cake.lossyScale.y : 0.85f;

        void Awake()
        {
            BuildVisuals();
            ShowVisuals(false);
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            ApplyLevel();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            m_Phase = Phase.WaitStart;
            m_Progress = 0f;
            m_Off = 0f;
            m_DevSum = 0f;
            m_DevCount = 0;
            UpdateCream();
            ShowVisuals(true);
        }

        protected override void OnLevelChanged(int newLevel) => ApplyLevel();

        protected override void OnTaskEnd(bool success)
        {
            if (m_Guide != null) m_Guide.enabled = false;
            if (m_TipDot != null) m_TipDot.gameObject.SetActive(false);
            // The cream stays on the cake after success.
        }

        protected override void OnTaskAbort() => ShowVisuals(false);

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning || m_Path.Count < 2) return;

            Vector3 tip = Vector3.zero;
            bool haveTip = Hands != null && Hands.TryGetIndexTip(Hands.AffectedSide, out tip);
            if (!haveTip) { if (m_TipDot != null) m_TipDot.gameObject.SetActive(false); return; }

            float top = CakeTopY;
            bool onCake = Mathf.Abs(tip.y - top) <= heightTolerance;
            float along = Nearest(tip, out float distance);
            m_LastDistance = distance;
            m_TipOk = onCake && distance <= LineWidth * 0.5f;
            UpdateTipDot(tip, top, onCake);

            if (m_Phase == Phase.WaitStart)
            {
                Vector3 d = tip - m_Path[0];
                d.y = 0f;
                if (onCake && d.magnitude <= Mathf.Max(startRadius, LineWidth * 0.5f))
                {
                    m_Phase = Phase.Tracing;
                    m_Progress = 0f;
                    Notify("icing_started", "");
                }
                return;
            }
            if (m_Phase != Phase.Tracing) return;

            if (!m_TipOk)
            {
                m_Off += Time.deltaTime;
                if (pipeSound != null) pipeSound.Pause();
                if (m_Off >= offGraceSeconds) { FailAttempt(OffLineReason); return; }
                return;
            }
            m_Off = 0f;
            if (pipeSound != null && !pipeSound.isPlaying) pipeSound.Play();

            // Progress only forward and only in small steps (no skipping across the cake).
            if (along > m_Progress && along - m_Progress < 0.04f)
            {
                m_Progress = along;
                m_DevSum += distance;
                m_DevCount++;
                UpdateCream();
            }

            if (m_Progress >= LineLength - 0.008f)
            {
                m_Phase = Phase.Done;
                if (pipeSound != null) pipeSound.Stop();
                float meanMm = m_DevCount > 0 ? m_DevSum / m_DevCount * 1000f : 0f;
                RecordBest("icingMeanDeviationMm", meanMm, "mm", higherIsBetter: false);
                AwardXP(10, "icing line traced");
                if (meanMm <= LineWidth * 1000f * 0.25f) AwardXP(5, "steady finger");
                Notify("icing_done", $"{meanMm:0.0}");
                Succeed();
            }
        }

        // ---------- Path ----------

        void ApplyLevel()
        {
            float t = Mathf.InverseLerp(50f, 100f, LevelPercent);
            LineWidth = Mathf.Lerp(widthEasy, widthHard, t);
            LineLength = Mathf.Lerp(lengthEasy, lengthHard, t);
            // After the rest: clearly easier – a 4 cm wide, shorter line.
            LineWidth = AfterRest(LineWidth, 0.04f);
            LineLength = AfterRest(LineLength, 0.12f);
            Arrange();
            BuildPath();
        }

        void Arrange()
        {
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);
            m_Fwd = fwd;
            m_Right = right;
            m_SideSign = sideSign;
            if (!adaptLayoutToPatient || cake == null) return;
            Vector3 p = seat.position + fwd * cakeForward + right * (sideSign * 0.05f);
            cake.position = new Vector3(p.x, cake.position.y, p.z);
        }

        /// <summary>S-curve across the cake top, from the unaffected side toward the affected side.</summary>
        void BuildPath()
        {
            m_Path.Clear();
            m_Dist.Clear();
            if (cake == null) return;
            Vector3 c = cake.position;
            float y = CakeTopY + 0.002f;
            const int n = 40;
            float half = LineLength * 0.5f;
            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n;                       // 0..1
                float x = Mathf.Lerp(-half, half, u);          // along 'right' (affected side = +)
                float z = curveAmplitude * Mathf.Sin(u * Mathf.PI * 2f);
                Vector3 p = c + m_Right * (m_SideSign * x) + m_Fwd * z;
                p.y = y;
                m_Path.Add(p);
            }
            // The S-curve is a bit longer than LineLength: measure the real length.
            float acc = 0f;
            m_Dist.Add(0f);
            for (int i = 1; i < m_Path.Count; i++)
            {
                acc += Vector3.Distance(m_Path[i - 1], m_Path[i]);
                m_Dist.Add(acc);
            }
            LineLength = acc;

            if (icingStart != null) icingStart.position = m_Path[0] + Vector3.down * 0.001f;
            if (m_Guide != null)
            {
                m_Guide.positionCount = m_Path.Count;
                m_Guide.SetPositions(m_Path.ToArray());
                m_Guide.widthMultiplier = LineWidth;
            }
            UpdateCream();
        }

        /// <summary>Distance along the path of the nearest point to 'p' (horizontal), and the horizontal distance to it.</summary>
        float Nearest(Vector3 p, out float distance)
        {
            distance = float.MaxValue;
            float along = 0f;
            Vector3 q = new Vector3(p.x, 0f, p.z);
            for (int i = 1; i < m_Path.Count; i++)
            {
                Vector3 a = new Vector3(m_Path[i - 1].x, 0f, m_Path[i - 1].z);
                Vector3 b = new Vector3(m_Path[i].x, 0f, m_Path[i].z);
                Vector3 ab = b - a;
                float t = Mathf.Clamp01(Vector3.Dot(q - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                float d = Vector3.Distance(q, a + ab * t);
                if (d < distance)
                {
                    distance = d;
                    along = Mathf.Lerp(m_Dist[i - 1], m_Dist[i], t);
                }
            }
            return along;
        }

        // ---------- Visuals ----------

        void BuildVisuals()
        {
            Material clear = null;
            if (icingStart != null)
            {
                var r = icingStart.GetComponentInChildren<Renderer>();
                if (r != null) clear = r.sharedMaterial;
            }
            if (clear == null && cake != null) clear = cake.GetComponent<Renderer>()?.sharedMaterial;

            m_Guide = NewLine("IcingGuide", clear, new Color(1f, 1f, 1f, 0.35f), LineWidth);
            m_Cream = NewLine("Cream", clear, new Color(1f, 0.98f, 0.93f, 0.95f), 0.012f);

            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(dot.GetComponent<Collider>());
            dot.name = "FingertipDot";
            dot.transform.SetParent(transform, false);
            dot.transform.localScale = Vector3.one * 0.012f;
            m_TipDotR = dot.GetComponent<Renderer>();
            if (clear != null) m_TipDotR.sharedMaterial = clear;
            m_TipDot = dot.transform;
        }

        LineRenderer NewLine(string name, Material mat, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.widthMultiplier = width;
            lr.numCapVertices = 4;
            lr.numCornerVertices = 2;
            lr.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.LookRotation(Vector3.down); // lie flat on the cake top
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            if (mat != null) lr.sharedMaterial = mat;
            lr.startColor = lr.endColor = c;
            SetColor(lr, c);
            lr.positionCount = 0;
            return lr;
        }

        void UpdateCream()
        {
            if (m_Cream == null) return;
            var pts = new List<Vector3>();
            for (int i = 0; i < m_Path.Count && m_Dist[i] <= m_Progress; i++) pts.Add(m_Path[i] + Vector3.up * 0.003f);
            if (m_Progress > 0f && pts.Count > 0 && pts.Count < m_Path.Count)
            {
                int i = pts.Count;
                float t = Mathf.InverseLerp(m_Dist[i - 1], m_Dist[i], m_Progress);
                pts.Add(Vector3.Lerp(m_Path[i - 1], m_Path[i], t) + Vector3.up * 0.003f);
            }
            m_Cream.positionCount = pts.Count;
            m_Cream.SetPositions(pts.ToArray());
        }

        void UpdateTipDot(Vector3 tip, float top, bool onCake)
        {
            if (m_TipDot == null) return;
            Vector3 flat = tip - (cake != null ? cake.position : tip);
            flat.y = 0f;
            bool overCake = cake != null && flat.magnitude < cake.lossyScale.x * 0.5f + 0.05f && tip.y < top + 0.12f;
            m_TipDot.gameObject.SetActive(overCake);
            if (!overCake) return;
            m_TipDot.position = new Vector3(tip.x, Mathf.Max(tip.y, top + 0.004f), tip.z);
            SetColor(m_TipDotR, m_TipOk ? new Color(0.2f, 1f, 0.35f, 0.9f) : onCake ? new Color(1f, 0.3f, 0.25f, 0.9f) : new Color(1f, 1f, 1f, 0.7f));
        }

        void ShowVisuals(bool on)
        {
            if (m_Guide != null) m_Guide.enabled = on;
            if (m_Cream != null) { m_Cream.enabled = on; if (!on) m_Cream.positionCount = 0; }
            if (m_TipDot != null) m_TipDot.gameObject.SetActive(false);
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
            rows.Add(("التقدّم على الخط", $"{(LineLength > 0f ? m_Progress / LineLength * 100f : 0f):0}%"));
            rows.Add(("عرض الخط للمستوى", $"{LineWidth * 100f:0.0} سم"));
            rows.Add(("بعد الإصبع عن الخط", m_LastDistance < 1f ? $"{m_LastDistance * 1000f:0} مم" : "-"));
            if (m_DevCount > 0) rows.Add(("متوسط الانحراف", $"{m_DevSum / m_DevCount * 1000f:0.0} مم"));
            string step = m_Phase == Phase.WaitStart ? "ضع الإصبع على البداية" : m_Phase == Phase.Tracing ? "التتبّع" : "تم";
            rows.Add(("الخطوة", step));
        }
    }
}
