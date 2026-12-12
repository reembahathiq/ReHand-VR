using System.Collections.Generic;
using System.Text;
using ReHand.Core;
using ReHand.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ReHand.UI
{
    /// <summary>
    /// Small live-values panel fixed in the lower-left corner of the view, for the therapist
    /// (and for us while testing). Created automatically in every scene, no setup needed.
    ///
    /// What it shows (first that applies):
    ///  1. a running task (TaskBase.Current): name, attempt x/3, level, plus the task's own values
    ///     (override TaskBase.AddPanelValues in your task);
    ///  2. values pushed this frame with TherapistPanel.Show(title, rows) (e.g. CalibrationManager);
    ///  3. otherwise: scene, trained hand, session time.
    /// Hide/show: TherapistPanel.Visible (editor key F6).
    /// </summary>
    public class TherapistPanel : MonoBehaviour
    {
        /// <summary>Show the panel at all (kept across scenes).</summary>
        public static bool Visible = true;

        [Tooltip("Position in camera space (m): left/down of the view centre.")]
        [SerializeField] Vector3 cameraOffset = new Vector3(-0.21f, -0.14f, 0.58f);
        [SerializeField] float refreshSeconds = 0.1f;

        static TherapistPanel s_Instance;
        static string s_PushTitle;
        static readonly List<(string label, string value)> s_PushRows = new List<(string label, string value)>();
        static float s_PushTime = -100f;

        Canvas m_Canvas;
        ArabicText m_Title;
        ArabicText m_Body;
        float m_NextRefresh;
        string m_LastTitle, m_LastBody;
        readonly List<(string label, string value)> m_Rows = new List<(string label, string value)>();
        readonly StringBuilder m_Sb = new StringBuilder();

        /// <summary>Push values for this frame (call every frame while they matter).</summary>
        public static void Show(string title, List<(string label, string value)> rows)
        {
            s_PushTitle = title;
            s_PushRows.Clear();
            if (rows != null) s_PushRows.AddRange(rows);
            s_PushTime = Time.unscaledTime;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoCreate()
        {
            if (s_Instance != null) return;
            var go = new GameObject("TherapistPanel");
            DontDestroyOnLoad(go);
            go.AddComponent<TherapistPanel>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Instance = null;
            s_PushTime = -100f;
            s_PushRows.Clear();
            Visible = true;
        }

        void Awake()
        {
            if (s_Instance != null && s_Instance != this) { Destroy(gameObject); return; }
            s_Instance = this;
            Build();
        }

        void OnEnable() => Application.onBeforeRender += FollowCamera;
        void OnDisable() => Application.onBeforeRender -= FollowCamera;

        void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
        }

        void LateUpdate()
        {
            FollowCamera();

            bool show = Visible && Camera.main != null;
            if (m_Canvas.enabled != show) m_Canvas.enabled = show;
            if (!show || Time.unscaledTime < m_NextRefresh) return;
            m_NextRefresh = Time.unscaledTime + refreshSeconds;

            string title;
            m_Rows.Clear();
            var task = TaskBase.Current;
            if (task != null)
            {
                title = $"{task.DisplayName} ({task.TaskId})";
                task.FillTherapistPanel(m_Rows);
            }
            else if (Time.unscaledTime - s_PushTime < 0.5f)
            {
                title = s_PushTitle;
                m_Rows.AddRange(s_PushRows);
            }
            else
            {
                title = "ReHand";
                m_Rows.Add(("المشهد", SceneManager.GetActiveScene().name));
                m_Rows.Add(("اليد", PatientProfile.Current.AffectedHandArabic));
                m_Rows.Add(("المعايرة", PatientProfile.Current.isCalibrated ? "محفوظة" : "لم تتم"));
                if (SessionReport.IsStarted)
                    m_Rows.Add(("وقت الجلسة", $"{SessionReport.ElapsedMinutes:0.0} د"));
            }

            m_Sb.Clear();
            foreach (var r in m_Rows)
            {
                if (m_Sb.Length > 0) m_Sb.Append('\n');
                m_Sb.Append(r.label).Append(": ").Append(r.value);
            }
            string body = m_Sb.ToString();

            // Only reshape the Arabic text when it changed.
            if (title != m_LastTitle) { m_Title.SetText(title); m_LastTitle = title; }
            if (body != m_LastBody) { m_Body.SetText(body); m_LastBody = body; }
        }

        /// <summary>Keep the panel at a fixed spot in the view (before rendering, so it does not lag the head).</summary>
        void FollowCamera()
        {
            var cam = Camera.main;
            if (cam == null || m_Canvas == null) return;
            var t = cam.transform;
            transform.SetPositionAndRotation(t.TransformPoint(cameraOffset),
                t.rotation * Quaternion.LookRotation(cameraOffset.normalized, Vector3.up));
        }

        // ---------- UI built in code ----------

        void Build()
        {
            const float w = 380f, h = 300f;
            m_Canvas = gameObject.AddComponent<Canvas>();
            m_Canvas.renderMode = RenderMode.WorldSpace;
            m_Canvas.sortingOrder = 500;
            var rt = (RectTransform)transform;
            rt.sizeDelta = new Vector2(w, h);
            transform.localScale = Vector3.one * 0.0006f; // 380 px ≈ 23 cm at 58 cm

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(transform, false);
            Stretch((RectTransform)bg.transform);
            var img = bg.GetComponent<Image>();
            img.color = new Color(0.04f, 0.07f, 0.13f, 0.8f);
            img.raycastTarget = false;

            m_Title = MakeText("Title", new Vector2(0f, h / 2f - 28f), new Vector2(w - 24f, 44f), 26f, new Color(1f, 0.84f, 0.35f));
            m_Body = MakeText("Body", new Vector2(0f, -22f), new Vector2(w - 24f, h - 70f), 21f, Color.white);
            m_Body.GetComponent<TMP_Text>().alignment = TextAlignmentOptions.TopRight;
        }

        ArabicText MakeText(string name, Vector2 pos, Vector2 size, float fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(transform, false);
            var r = (RectTransform)go.transform;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Right;
            tmp.raycastTarget = false;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 12f;
            tmp.fontSizeMax = fontSize;
            return go.AddComponent<ArabicText>();
        }

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;
        }
    }
}
