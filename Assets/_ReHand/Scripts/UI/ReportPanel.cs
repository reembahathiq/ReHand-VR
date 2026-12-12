using System.Collections.Generic;
using System.Text;
using ReHand.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ReHand.UI
{
    /// <summary>
    /// World-space session report: every task of this session (calibration included) with
    /// success, attempts, level before/after, best values and "needs therapist review".
    /// Builds its own UI, so it needs no wiring.
    ///
    /// Use:
    ///  - from code: ReportPanel.ShowAt(position, eyePosition), ReportPanel.Toggle(), ReportPanel.Hide()
    ///    (living room shows it at the end of the calibration; editor key F4 toggles it);
    ///  - Results scene: add an empty GameObject with ReportPanel, tick showOnStart and place it
    ///    ~1.5 m in front of the seat. With no session in memory it shows the latest saved one.
    /// </summary>
    public class ReportPanel : MonoBehaviour
    {
        [Tooltip("Show at this object's position when the scene starts (Results scene).")]
        [SerializeField] bool showOnStart;
        [Tooltip("No session in memory (scene played alone): show the latest saved session file.")]
        [SerializeField] bool loadLatestIfEmpty = true;

        static ReportPanel s_Instance;

        public static bool IsVisible => s_Instance != null && s_Instance.m_Root != null && s_Instance.m_Root.activeSelf;

        GameObject m_Root;
        ArabicText m_Title;
        ArabicText m_Header;      // hand, duration, points (full width)
        ArabicText m_Body;        // right column (Arabic reads right to left): living room + kitchen
        ArabicText m_Body2;       // left column: garden + bedroom
        GameObject m_Divider;

        static readonly Dictionary<string, string> k_Labels = new Dictionary<string, string>
        {
            { "shoulderElevationDeg", "رفع الكتف للأمام" },
            { "sideElevationDeg", "رفع الكتف للجانب" },
            { "reachCm", "مدّ اليد" },
            { "supinationDeg", "قلب الكف للأعلى" },
            { "pronationDeg", "قلب الكف للأسفل" },
            { "gripClosure", "التحكم بالقبضة" },
            { "pinchCm", "مسافة القرص" },
            { "placementErrorCm", "بعد الكوب عن العلامة" },
            { "plateCentringErrorCm", "بعد الطبق عن المركز" },
            { "gripHoldInBandSeconds", "الثبات في المنطقة الخضراء" },
            { "icingMeanDeviationMm", "متوسط الانحراف عن الخط" },
            { "canTiltDeg", "إمالة الإبريق" },
            { "spillPercent", "الماء خارج الأصيص" },
            { "birdsFed", "الطيور التي أُطعمت" },
            { "birdRingHeightCm", "ارتفاع الحلقة" },
            { "birdRingLowered", "خفض الحلقة" },
            { "pinchHoldSeconds", "مدة القرص" },
            { "pinchGapCm", "المسافة بين الإصبعين" },
            { "organizerDistanceM", "بعد العلبة" },
            { "curtainSlideM", "سحب الستارة" },
            { "slidePercent", "نسبة السحب" },
            { "keyTurnDeg", "دوران المفتاح" },
            { "forearmRotationDeg", "دوران الساعد" },
            { "doorErrorDeg", "بعد الباب عن الهدف" },
            { "doorBestAngleDeg", "أكبر فتح للباب" },
            { "shirtArmLiftDeg", "رفع الذراع لتعليق القميص" },
        };

        // ---------- Static API ----------

        /// <summary>Shows the report at 'position', turned toward 'viewerEye'.</summary>
        public static void ShowAt(Vector3 position, Vector3 viewerEye)
        {
            var p = GetOrCreate();
            p.transform.position = position;
            Vector3 dir = position - viewerEye;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f) p.transform.rotation = Quaternion.LookRotation(dir);
            p.Refresh();
        }

        /// <summary>Shows the report ~1.3 m in front of the camera, a little to the right.</summary>
        public static void ShowInFrontOfCamera()
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 pos = cam.transform.position + fwd * 1.3f + right * 0.25f;
            ShowAt(pos, cam.transform.position);
        }

        public static void Toggle()
        {
            if (IsVisible) Hide();
            else ShowInFrontOfCamera();
        }

        public static void Hide()
        {
            if (s_Instance != null && s_Instance.m_Root != null) s_Instance.m_Root.SetActive(false);
        }

        static ReportPanel GetOrCreate()
        {
            if (s_Instance == null) s_Instance = new GameObject("ReportPanel").AddComponent<ReportPanel>();
            return s_Instance;
        }

        // ---------- Unity ----------

        void Awake()
        {
            if (s_Instance != null && s_Instance != this) { Destroy(gameObject); return; }
            s_Instance = this;
            Build();
            m_Root.SetActive(false);
        }

        void Start()
        {
            if (showOnStart) Refresh();
        }

        void OnEnable() => SessionReport.TaskResultAdded += OnTaskAdded;
        void OnDisable() => SessionReport.TaskResultAdded -= OnTaskAdded;

        void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
        }

        void OnTaskAdded(TaskResult _)
        {
            if (m_Root != null && m_Root.activeSelf) Refresh();
        }

        // ---------- Content ----------

        /// <summary>Rebuilds the text from the current (or latest saved) session and shows the panel.</summary>
        public void Refresh()
        {
            SessionData d = SessionReport.IsStarted ? SessionReport.Data : null;
            if ((d == null || d.tasks.Count == 0) && loadLatestIfEmpty)
                d = SessionReport.LoadLatest() ?? d;

            m_Root.SetActive(true);
            m_Title.SetText("تقرير الجلسة");
            if (d == null)
            {
                m_Header.SetText("");
                SetColumns("لا توجد نتائج بعد.", "");
                return;
            }
            m_Header.SetText(Header(d));
            SetColumns(Column(d, 0, 1), Column(d, 2, 3));
        }

        /// <summary>Two columns side by side; with one empty, the other uses the full width.</summary>
        void SetColumns(string right, string left)
        {
            bool two = !string.IsNullOrEmpty(right) && !string.IsNullOrEmpty(left);
            var r1 = (RectTransform)m_Body.transform;
            float colW = two ? (k_W - 100f) / 2f : k_W - 70f;
            r1.sizeDelta = new Vector2(colW, k_BodyH);
            r1.anchoredPosition = new Vector2(two ? (k_W / 4f - 12f) : 0f, k_BodyY);
            m_Body.SetText(string.IsNullOrEmpty(right) ? left : right);
            m_Body2.gameObject.SetActive(two);
            m_Divider.SetActive(two);
            if (two) m_Body2.SetText(left);
        }

        static string Header(SessionData d)
        {
            var sb = new StringBuilder();
            string hand = d.affectedSide == "Left" ? "اليسرى" : "اليمنى";
            sb.Append("اليد: ").Append(hand)
              .Append("   المدة: ").Append(d.durationMinutes.ToString("0.0")).Append(" د")
              .Append("   النقاط: ").Append(d.totalXP);
            if (d.stoppedEarly) sb.Append('\n').Append("توقفت الجلسة مبكراً: ").Append(d.stopReason);
            return sb.ToString();
        }

        /// <summary>Room of a task: 0 living room (calibration), 1 kitchen, 2 garden, 3 bedroom.</summary>
        static int RoomOf(string taskId)
        {
            if (string.IsNullOrEmpty(taskId)) return 1;
            switch (char.ToUpperInvariant(taskId[0]))
            {
                case 'K': return 1;
                case 'G': return 2;
                case 'B': return 3;
                default: return 0; // CAL, LR…
            }
        }

        static readonly string[] k_RoomNames = { "غرفة الجلوس", "المطبخ", "الحديقة", "غرفة النوم" };

        /// <summary>The tasks of rooms 'from'..'to', in play order, each room under its heading.</summary>
        static string Column(SessionData d, int from, int to)
        {
            var sb = new StringBuilder();
            for (int room = from; room <= to; room++)
            {
                bool heading = false;
                foreach (var t in d.tasks)
                {
                    if (RoomOf(t.taskId) != room) continue;
                    if (!heading)
                    {
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append("<color=#6FCBBE><b>").Append(k_RoomNames[room]).Append("</b></color>");
                        heading = true;
                    }
                    AppendTask(sb, t);
                }
            }
            return sb.ToString();
        }

        static void AppendTask(StringBuilder sb, TaskResult t)
        {
            {
                sb.Append('\n');
                sb.Append("<b>").Append(t.taskName).Append("</b> (").Append(t.taskId).Append("): ")
                  .Append(t.success ? "<color=#6EE79A>نجحت</color>" : "<color=#FFB35C>لم تكتمل</color>");
                if (t.taskId != "CAL")
                {
                    sb.Append('\n').Append("المحاولات: ").Append(t.attemptsUsed)
                      .Append("   المستوى: ").Append(t.levelBefore);
                    if (t.levelAfter != t.levelBefore) sb.Append(" إلى ").Append(t.levelAfter);
                }
                foreach (var b in t.bestValues)
                {
                    string label = k_Labels.TryGetValue(b.key, out var l) ? l : b.key;
                    sb.Append('\n').Append("  ").Append(label).Append(": ").Append(b.value.ToString("0.#")).Append(Unit(b.unit));
                }
                if (t.needsTherapistReview) sb.Append('\n').Append("<color=#FFB35C>يحتاج مراجعة المعالج</color>");
            }
        }

        static string Unit(string unit) => unit switch
        {
            "deg" => "°",
            "cm" => " سم",
            "m" => " م",
            "%" => "%",
            "s" => " ث",
            null => "",
            "" => "",
            _ => " " + unit
        };

        // ---------- UI built in code (1.2 × 0.95 m, two columns) ----------

        const float k_W = 1200f, k_H = 950f;
        const float k_BodyH = k_H - 200f;            // text area height of each column
        const float k_BodyY = -k_H / 2f + 25f + k_BodyH / 2f;

        void Build()
        {
            const float w = k_W, h = k_H;
            m_Root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            m_Root.transform.SetParent(transform, false);
            m_Root.transform.localScale = Vector3.one * 0.001f;
            var canvas = m_Root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)m_Root.transform).sizeDelta = new Vector2(w, h);

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(m_Root.transform, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var img = bg.GetComponent<Image>();
            img.color = new Color(0.05f, 0.09f, 0.16f, 0.92f);
            img.raycastTarget = false;

            m_Title = MakeText("Title", new Vector2(0f, h / 2f - 55f), new Vector2(w - 60f, 80f), 52f, new Color(1f, 0.84f, 0.35f),
                TextAlignmentOptions.Center);
            m_Header = MakeText("Header", new Vector2(0f, h / 2f - 120f), new Vector2(w - 60f, 50f), 28f, new Color(0.8f, 0.87f, 0.9f),
                TextAlignmentOptions.Center);
            float colW = (w - 100f) / 2f;
            m_Body = MakeText("Body", new Vector2(w / 4f - 12f, k_BodyY), new Vector2(colW, k_BodyH), 30f, Color.white,
                TextAlignmentOptions.TopRight);
            m_Body2 = MakeText("Body2", new Vector2(-(w / 4f - 12f), k_BodyY), new Vector2(colW, k_BodyH), 30f, Color.white,
                TextAlignmentOptions.TopRight);

            // Thin line between the two columns.
            m_Divider = new GameObject("Divider", typeof(RectTransform), typeof(Image));
            m_Divider.transform.SetParent(m_Root.transform, false);
            var dr = (RectTransform)m_Divider.transform;
            dr.anchoredPosition = new Vector2(0f, k_BodyY);
            dr.sizeDelta = new Vector2(2f, k_BodyH);
            var di = m_Divider.GetComponent<Image>();
            di.color = new Color(0.43f, 0.8f, 0.75f, 0.45f);
            di.raycastTarget = false;
        }

        ArabicText MakeText(string name, Vector2 pos, Vector2 size, float fontSize, Color color, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(m_Root.transform, false);
            var r = (RectTransform)go.transform;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.richText = true;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 14f;
            tmp.fontSizeMax = fontSize;
            return go.AddComponent<ArabicText>();
        }
    }
}
