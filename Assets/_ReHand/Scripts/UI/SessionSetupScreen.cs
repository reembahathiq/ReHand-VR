using System;
using System.Collections;
using System.Collections.Generic;
using ReHand.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace ReHand.UI
{
    /// <summary>
    /// Living room, BEFORE the calibration: a simple screen for the therapist (ray + trigger / pinch, either hand).
    ///   - trained hand: اليمنى / اليسرى  (saved in PatientProfile)
    ///   - calibration: new / previous      (only when a saved calibration exists)
    ///   - every task: on / off and start level (− / +)   (saved in TherapistSettings + therapist_settings.json)
    ///   - Noor AI (NoorCoach): the laptop's IP, typed with an on-screen keypad (saved in PlayerPrefs, never in a
    ///     file or the code), with a "تحقق" connection test. Empty = Noor uses only her fixed lines.
    ///   - "ابدأ الجلسة" saves and closes; the calibration continues.
    /// Built from code by CalibrationManager (SessionSetupScreen.Run); nothing to wire.
    /// </summary>
    public class SessionSetupScreen : MonoBehaviour
    {
        /// <summary>Task ids and Arabic names, in play order (CLAUDE.md).</summary>
        static readonly (string id, string name)[] k_Tasks =
        {
            ("K1", "المطبخ: الأكواب إلى الرف"),
            ("K2", "المطبخ: ترتيب الصحون"),
            ("K3", "المطبخ: عصر البرتقال"),
            ("K4", "المطبخ: تزيين الكعكة"),
            ("G1", "الحديقة: سقي النباتات"),
            ("G2", "الحديقة: قطف التمر"),
            ("G3", "الحديقة: إطعام الطيور"),
            ("B1", "غرفة النوم: ترتيب الأدوية"),
            ("B2", "غرفة النوم: فتح الستارة"),
            ("B3", "غرفة النوم: فتح الخزانة"),
        };

        const float W = 920f, RowH = 54f;

        TherapistSettings m_Settings;
        HandSide m_Side;
        bool m_UsePrevious, m_HasPrevious, m_Done;
        string m_Ip = "";
        TMP_Text m_IpText;
        ArabicText m_IpStatus;
        Image m_Right, m_Left, m_New, m_Prev;
        readonly Dictionary<string, (Image toggle, ArabicText toggleLabel, TMP_Text level)> m_Rows =
            new Dictionary<string, (Image, ArabicText, TMP_Text)>();

        static readonly Color k_On = new Color(0.25f, 0.62f, 0.45f);
        static readonly Color k_Off = new Color(0.35f, 0.38f, 0.45f);
        static readonly Color k_Pick = new Color(0.2f, 0.55f, 0.85f);

        /// <summary>
        /// Shows the screen in front of 'seat' and waits until the therapist presses "ابدأ الجلسة".
        /// done(hand, usePreviousCalibration) is called before it closes.
        /// </summary>
        public static IEnumerator Run(Transform seat, TherapistSettings settings, bool hasPrevious, Action<HandSide, bool> done)
        {
            var go = new GameObject("SessionSetupScreen");
            go.transform.SetPositionAndRotation(seat.TransformPoint(new Vector3(0f, 1.2f, 1.0f)), Quaternion.LookRotation(seat.forward));
            var screen = go.AddComponent<SessionSetupScreen>();
            screen.m_Settings = settings;
            screen.m_HasPrevious = hasPrevious;
            screen.m_UsePrevious = hasPrevious;
            screen.m_Side = PatientProfile.Current.affectedSide;
            screen.m_Ip = ReHand.AI.NoorCoach.Host;
            screen.Build();
            while (!screen.m_Done) yield return null;
            done?.Invoke(screen.m_Side, screen.m_UsePrevious);
            Destroy(go);
        }

        /// <summary>
        /// Small start screen: a big "ابدأ" for the patient and a small grey "إعدادات الأخصائي" button.
        /// Only when the therapist presses the small button does the full setup screen open.
        /// done(openedSettings, hand, usePreviousCalibration).
        /// </summary>
        public static IEnumerator Gate(Transform seat, TherapistSettings settings, bool hasPrevious, Action<bool, HandSide, bool> done)
        {
            var go = new GameObject("SessionStartGate");
            go.transform.SetPositionAndRotation(seat.TransformPoint(new Vector3(0f, 1.2f, 1.0f)), Quaternion.LookRotation(seat.forward));
            int choice = 0; // 1 = start, 2 = settings
            var cgo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(TrackedDeviceGraphicRaycaster));
            cgo.transform.SetParent(go.transform, false);
            cgo.transform.localScale = Vector3.one * 0.001f;
            var canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 40;
            var root = cgo.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(600f, 300f);
            cgo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            var start = Button(root, "ابدأ", new Vector2(0f, 40f), new Vector2(320f, 100f), () => choice = 1);
            start.color = new Color(0.25f, 0.62f, 0.45f);
            Button(root, "إعدادات الأخصائي", new Vector2(0f, -100f), new Vector2(240f, 44f), () => choice = 2);
            while (choice == 0) yield return null;
            Destroy(go);

            if (choice == 1) { done?.Invoke(false, PatientProfile.Current.affectedSide, hasPrevious); yield break; }
            HandSide side = PatientProfile.Current.affectedSide; bool prev = hasPrevious;
            yield return Run(seat, settings, hasPrevious, (s, p) => { side = s; prev = p; });
            done?.Invoke(true, side, prev);
        }

#if UNITY_EDITOR
        // Editor: the laptop keyboard can also type the IP (digits, '.', Backspace).
        void OnEnable() { if (UnityEngine.InputSystem.Keyboard.current != null) UnityEngine.InputSystem.Keyboard.current.onTextInput += OnChar; }
        void OnDisable() { if (UnityEngine.InputSystem.Keyboard.current != null) UnityEngine.InputSystem.Keyboard.current.onTextInput -= OnChar; }
        void OnChar(char c)
        {
            if (m_IpText == null) return;
            if (char.IsDigit(c) || c == '.') IpKey(c.ToString());
            else if (c == '\b') IpKey("del");
        }
#endif

        // ---------- Actions ----------

        void SetHand(HandSide side) { m_Side = side; Refresh(); }
        void SetPrevious(bool use) { m_UsePrevious = use; Refresh(); }

        void Toggle(string id)
        {
            if (m_Settings == null) return;
            m_Settings.SetTaskEnabled(id, !m_Settings.IsTaskEnabled(id));
            Refresh();
        }

        void Level(string id, int delta)
        {
            if (m_Settings == null) return;
            m_Settings.SetStartLevel(id, m_Settings.GetStartLevel(id) + delta);
            Refresh();
        }

        // ---------- Noor AI address ----------

        void IpKey(string key)
        {
            if (key == "del") m_Ip = m_Ip.Length > 0 ? m_Ip.Substring(0, m_Ip.Length - 1) : "";
            else if (key == "clear") m_Ip = "";
            else if (m_Ip.Length < 15) m_Ip += key;
            m_IpText.text = m_Ip.Length > 0 ? m_Ip : "-";
            m_IpStatus.SetText("");
        }

        void TestIp()
        {
            if (m_Ip.Length == 0) { m_IpStatus.SetText("بدون عنوان: نور تستخدم الجمل الجاهزة فقط"); return; }
            if (ReHand.AI.NoorCoach.Instance == null) return;
            m_IpStatus.SetText("جارٍ التحقق...");
            ReHand.AI.NoorCoach.Instance.TestConnection(m_Ip, ok =>
            {
                if (m_IpStatus != null)
                    m_IpStatus.SetText(ok ? "متصل: نور الذكية جاهزة" : "لا يوجد اتصال: تأكد من الشبكة وتشغيل الخادم على اللاب");
            });
        }

        void StartSession()
        {
            ReHand.AI.NoorCoach.Host = m_Ip;
            if (m_Settings != null) m_Settings.SaveDeviceCopy();
            m_Done = true;
        }

        void Refresh()
        {
            m_Right.color = m_Side == HandSide.Right ? k_Pick : k_Off;
            m_Left.color = m_Side == HandSide.Left ? k_Pick : k_Off;
            if (m_New != null) m_New.color = m_UsePrevious ? k_Off : k_Pick;
            if (m_Prev != null) m_Prev.color = m_UsePrevious ? k_Pick : k_Off;
            if (m_Settings == null) return;
            foreach (var kv in m_Rows)
            {
                bool on = m_Settings.IsTaskEnabled(kv.Key);
                kv.Value.toggle.color = on ? k_On : k_Off;
                kv.Value.toggleLabel.SetText(on ? "مفعّل" : "موقوف");
                int lv = m_Settings.GetStartLevel(kv.Key);
                kv.Value.level.text = $"{lv}  ({m_Settings.GetPercent(lv):0}%)";
                kv.Value.level.color = on ? Color.white : new Color(1f, 1f, 1f, 0.35f);
            }
        }

        // ---------- Building ----------

        void Build()
        {
            int rows = m_Settings != null ? k_Tasks.Length : 0;
            float h = 330f + 175f + rows * RowH + (m_HasPrevious ? 70f : 0f) + (m_Settings == null ? 60f : 0f);

            var cgo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(TrackedDeviceGraphicRaycaster));
            cgo.transform.SetParent(transform, false);
            cgo.transform.localScale = Vector3.one * 0.001f;
            var canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 40;
            var root = cgo.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(W, h);
            cgo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            Box(root, Vector2.zero, new Vector2(W, h), new Color(0.06f, 0.1f, 0.17f, 0.95f));

            float y = h / 2f - 50f;
            Label(root, "إعدادات الجلسة (للأخصائي)", new Vector2(0f, y), new Vector2(W - 40f, 60f), 40f, new Color(1f, 0.85f, 0.4f));
            y -= 75f;

            // Hand.
            Label(root, "اليد المتدربة", new Vector2(270f, y), new Vector2(300f, 50f), 30f, Color.white);
            m_Right = Button(root, "اليمنى", new Vector2(40f, y), new Vector2(170f, 54f), () => SetHand(HandSide.Right));
            m_Left = Button(root, "اليسرى", new Vector2(-150f, y), new Vector2(170f, 54f), () => SetHand(HandSide.Left));
            y -= 70f;

            if (m_HasPrevious)
            {
                Label(root, "المعايرة", new Vector2(270f, y), new Vector2(300f, 50f), 30f, Color.white);
                m_New = Button(root, "جديدة", new Vector2(40f, y), new Vector2(170f, 54f), () => SetPrevious(false));
                m_Prev = Button(root, "السابقة", new Vector2(-150f, y), new Vector2(170f, 54f), () => SetPrevious(true));
                y -= 70f;
            }

            // Noor AI: laptop IP (on-screen keypad: works in the headset without a system keyboard).
            Label(root, "عنوان اللاب لنور الذكية", new Vector2(270f, y), new Vector2(300f, 50f), 26f, Color.white);
            Box(root, new Vector2(-40f, y), new Vector2(280f, 50f), new Color(0f, 0f, 0f, 0.35f));
            m_IpText = Number(root, new Vector2(-40f, y), new Vector2(270f, 48f), 30f);
            m_IpText.text = m_Ip.Length > 0 ? m_Ip : "-";
            var test = Button(root, "تحقق", new Vector2(-300f, y), new Vector2(150f, 50f), TestIp);
            test.color = k_Pick;
            y -= 60f;
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", ".", "del", "clear" };
            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                string label = k == "del" ? "حذف" : k == "clear" ? "مسح" : k;
                float w = k.Length > 1 ? 86f : 56f;
                float x = 400f - i * 64f - (i > 11 ? 41f : i > 10 ? 15f : 0f);
                Button(root, label, new Vector2(x, y), new Vector2(w, 50f), () => IpKey(k));
            }
            y -= 50f;
            m_IpStatus = Label(root, "", new Vector2(0f, y), new Vector2(W - 40f, 40f), 22f, new Color(1f, 0.85f, 0.55f));
            y -= 65f;

            if (m_Settings == null)
            {
                Label(root, "لم تُربط إعدادات المستويات بهذا المشهد.", new Vector2(0f, y), new Vector2(W - 40f, 50f), 26f, new Color(1f, 0.7f, 0.5f));
                y -= 60f;
            }
            else
            {
                // Column captions.
                Label(root, "التمرين", new Vector2(250f, y), new Vector2(360f, 40f), 24f, new Color(0.7f, 0.78f, 0.88f));
                Label(root, "الحالة", new Vector2(-20f, y), new Vector2(150f, 40f), 24f, new Color(0.7f, 0.78f, 0.88f));
                Label(root, "مستوى البداية", new Vector2(-300f, y), new Vector2(260f, 40f), 24f, new Color(0.7f, 0.78f, 0.88f));
                y -= RowH;
                foreach (var (id, name) in k_Tasks)
                {
                    string taskId = id;
                    Label(root, name, new Vector2(230f, y), new Vector2(400f, RowH - 6f), 26f, Color.white).GetComponent<TMP_Text>().alignment = TextAlignmentOptions.Right;
                    var toggle = Button(root, "مفعّل", new Vector2(-20f, y), new Vector2(150f, RowH - 10f), () => Toggle(taskId));
                    Button(root, "+", new Vector2(-180f, y), new Vector2(56f, RowH - 10f), () => Level(taskId, +1));
                    var level = Number(root, new Vector2(-300f, y), new Vector2(170f, RowH - 6f), 28f);
                    Button(root, "-", new Vector2(-420f, y), new Vector2(56f, RowH - 10f), () => Level(taskId, -1));
                    m_Rows[taskId] = (toggle, toggle.GetComponentInChildren<ArabicText>(), level);
                    y -= RowH;
                }
            }

            y -= 20f;
            var start = Button(root, "ابدأ الجلسة", new Vector2(0f, y - 25f), new Vector2(320f, 80f), StartSession);
            start.color = new Color(0.25f, 0.62f, 0.45f);
            Label(root, "تُحفظ الإعدادات على الجهاز", new Vector2(0f, y - 90f), new Vector2(W - 40f, 36f), 22f, new Color(0.65f, 0.72f, 0.8f));
            Refresh();
        }

        static RectTransform Box(RectTransform parent, Vector2 pos, Vector2 size, Color color)
        {
            var go = new GameObject("Box", typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return rt;
        }

        static TextMeshProUGUI Text(RectTransform parent, Vector2 pos, Vector2 size, float fontSize, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            return tmp;
        }

        static ArabicText Label(RectTransform parent, string text, Vector2 pos, Vector2 size, float fontSize, Color color)
        {
            var ar = Text(parent, pos, size, fontSize, color).gameObject.AddComponent<ArabicText>();
            ar.SetText(text);
            return ar;
        }

        static TMP_Text Number(RectTransform parent, Vector2 pos, Vector2 size, float fontSize) =>
            Text(parent, pos, size, fontSize, Color.white);

        static Image Button(RectTransform parent, string label, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = k_Off;
            var b = go.GetComponent<Button>();
            var colors = b.colors;
            colors.highlightedColor = new Color(1.4f, 1.4f, 1.2f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.fadeDuration = 0.08f;
            b.colors = colors;
            b.onClick.AddListener(onClick);
            Label(rt, label, Vector2.zero, size - new Vector2(8f, 4f), Mathf.Min(30f, size.y * 0.55f), Color.white);
            return img;
        }
    }
}
