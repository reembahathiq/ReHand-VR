using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ReHand.Core;
using TMPro;
using UnityEngine;

namespace ReHand.Tracking
{
    /// <summary>
    /// Accuracy test for the shoulder angle (scene _Sandbox_AngleTest, run on the Quest).
    /// A helper holds a phone goniometer app on the patient's arm, sets the reference angle
    /// (45 / 90 / 135, ±5), presses Record: after a 3 s countdown (so the arm is still) the tool
    /// averages RehabMath.ShoulderElevation for 1 s and appends a row to
    /// persistentDataPath/angle_tests/angle_test_yyyyMMdd.csv:
    ///   time, hand, plane, reference, measured, error, |error|, samples, trunk lean.
    /// The screen shows the live angle in big numbers and the mean absolute error per reference.
    /// </summary>
    public class AngleTestTool : MonoBehaviour
    {
        [SerializeField] HandSource handSource;

        [Header("Texts")]
        [SerializeField] TMP_Text angleText;
        [SerializeField] TMP_Text referenceText;
        [SerializeField] TMP_Text settingsText;
        [SerializeField] TMP_Text statusText;
        [SerializeField] TMP_Text summaryText;

        [Header("Recording")]
        [SerializeField] float countdownSeconds = 3f;
        [SerializeField] float sampleSeconds = 1f;

        public static string FolderPath => Path.Combine(Application.persistentDataPath, "angle_tests");

        struct Row
        {
            public string hand, plane;
            public float reference, measured;
        }

        readonly List<Row> m_Rows = new List<Row>();
        HandSide m_Side;
        bool m_SidePlane;          // false = forward (flexion), true = side (abduction)
        float m_Reference = 90f;
        bool m_Recording;
        float m_Smooth = -1f;

        static readonly CultureInfo k_Inv = CultureInfo.InvariantCulture;

        void Start()
        {
            if (handSource == null) handSource = HandSource.Instance;
            m_Side = PatientProfile.Current.affectedSide;
            // Simulator puts the head at the floor: lift it to seated eye height (no effect on the Quest).
            if (handSource != null && handSource.Origin != null)
                ReHand.Tasks.RoomFlow.EnsureSeatedHeadHeight(handSource.Origin);
            UpdateTexts();
            SetStatus("اضبط الزاوية المرجعية ثم اضغط تسجيل");
        }

        void Update()
        {
            float a = CurrentAngle(out bool ok);
            if (ok) m_Smooth = m_Smooth < 0f ? a : Mathf.Lerp(m_Smooth, a, 1f - Mathf.Exp(-Time.deltaTime / 0.1f));
            if (angleText != null) angleText.text = ok ? $"{m_Smooth:0}°" : "--";
        }

        float CurrentAngle(out bool ok)
        {
            ok = false;
            var hs = handSource != null ? handSource : HandSource.Instance;
            if (hs == null || hs.Head == null) return 0f;
            if (!hs.TryGetHandPose(m_Side, out Pose hand)) return 0f;
            ok = true;
            return RehabMath.ShoulderElevation(RehabMath.ShoulderPos(hs.Head, m_Side), hand.position);
        }

        // ---------- Buttons ----------

        public void SetReference45() => SetReference(45f);
        public void SetReference90() => SetReference(90f);
        public void SetReference135() => SetReference(135f);
        public void ReferencePlus5() => SetReference(m_Reference + 5f);
        public void ReferenceMinus5() => SetReference(m_Reference - 5f);

        public void ToggleHand()
        {
            m_Side = m_Side == HandSide.Right ? HandSide.Left : HandSide.Right;
            m_Smooth = -1f;
            UpdateTexts();
        }

        public void TogglePlane()
        {
            m_SidePlane = !m_SidePlane;
            UpdateTexts();
        }

        public void Record()
        {
            if (!m_Recording) StartCoroutine(RecordRoutine());
        }

        public void UndoLast()
        {
            if (m_Recording || m_Rows.Count == 0) return;
            m_Rows.RemoveAt(m_Rows.Count - 1);
            SetStatus("حُذفت آخر قراءة من الملخص (تبقى في ملف CSV مع ملاحظة).");
            AppendLine($"{DateTime.UtcNow:o},,,,,,,,,undo_last");
            UpdateSummary();
        }

        void SetReference(float v)
        {
            m_Reference = Mathf.Clamp(Mathf.Round(v), 0f, 180f);
            UpdateTexts();
        }

        IEnumerator RecordRoutine()
        {
            m_Recording = true;
            for (float t = countdownSeconds; t > 0f; t -= Time.deltaTime)
            {
                SetStatus($"اثبت... {Mathf.CeilToInt(t)}");
                yield return null;
            }

            float sum = 0f, lean = 0f;
            int n = 0;
            for (float t = 0f; t < sampleSeconds; t += Time.deltaTime)
            {
                SetStatus("جارٍ القياس...");
                float a = CurrentAngle(out bool ok);
                if (ok)
                {
                    sum += a;
                    n++;
                    if (handSource != null) lean = Mathf.Max(lean, handSource.TrunkLeanM);
                }
                yield return null;
            }

            if (n == 0)
            {
                SetStatus("لم تُرَ اليد، أعد المحاولة.");
                m_Recording = false;
                yield break;
            }

            var row = new Row
            {
                hand = m_Side.ToString(),
                plane = m_SidePlane ? "side" : "forward",
                reference = m_Reference,
                measured = sum / n
            };
            m_Rows.Add(row);
            float err = row.measured - row.reference;
            AppendLine(string.Join(",",
                DateTime.UtcNow.ToString("o"), row.hand, row.plane,
                row.reference.ToString("0", k_Inv), row.measured.ToString("0.0", k_Inv),
                err.ToString("0.0", k_Inv), Mathf.Abs(err).ToString("0.0", k_Inv),
                n.ToString(k_Inv), lean.ToString("0.000", k_Inv), ""));

            SetStatus($"سُجّلت: المرجع {row.reference:0}°  المقاس {row.measured:0.0}°  الخطأ {err:+0.0;-0.0}°");
            UpdateSummary();
            m_Recording = false;
        }

        // ---------- Output ----------

        void AppendLine(string line)
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                string path = Path.Combine(FolderPath, $"angle_test_{DateTime.Now:yyyyMMdd}.csv");
                if (!File.Exists(path))
                    File.WriteAllText(path,
                        "time_utc,hand,plane,reference_deg,measured_deg,error_deg,abs_error_deg,samples,max_trunk_lean_m,note\n",
                        new UTF8Encoding(true));
                File.AppendAllText(path, line + "\n");
            }
            catch (Exception e)
            {
                Debug.LogError($"[AngleTest] Could not write CSV. {e.Message}");
            }
        }

        void UpdateSummary()
        {
            if (summaryText == null) return;
            var groups = new SortedDictionary<float, List<float>>();
            float total = 0f;
            float bias = 0f;
            foreach (var r in m_Rows)
            {
                float e = r.measured - r.reference;
                if (!groups.TryGetValue(r.reference, out var list)) groups[r.reference] = list = new List<float>();
                list.Add(e);
                total += Mathf.Abs(e);
                bias += e;
            }

            var sb = new StringBuilder();
            sb.Append($"القراءات: {m_Rows.Count}");
            if (m_Rows.Count > 0)
                sb.Append($"   متوسط الخطأ المطلق: {total / m_Rows.Count:0.0}°   الانحياز: {bias / m_Rows.Count:+0.0;-0.0}°");
            foreach (var g in groups)
            {
                float mae = 0f;
                foreach (var e in g.Value) mae += Mathf.Abs(e);
                sb.Append($"\n{g.Key:0}°: {g.Value.Count} قراءات، متوسط الخطأ {mae / g.Value.Count:0.0}°");
            }
            summaryText.text = sb.ToString();
        }

        void UpdateTexts()
        {
            if (referenceText != null) referenceText.text = $"المرجع: {m_Reference:0}°";
            if (settingsText != null)
                settingsText.text = $"اليد: {(m_Side == HandSide.Right ? "اليمنى" : "اليسرى")}   الاتجاه: {(m_SidePlane ? "للجانب" : "للأمام")}";
            UpdateSummary();
        }

        void SetStatus(string s)
        {
            if (statusText != null) statusText.text = s;
        }
    }
}
