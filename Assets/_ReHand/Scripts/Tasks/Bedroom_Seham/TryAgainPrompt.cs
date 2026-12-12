using System;
using ReHand.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// "Try again?" panel shown after a failed attempt: an encouraging message and two buttons
    /// (pointed at with either hand). Built at runtime, so no scene wiring is needed.
    /// Appears 1.2 m in front of the patient, facing them.
    /// </summary>
    public class TryAgainPrompt : MonoBehaviour
    {
        [SerializeField] float distance = 1.1f;
        [SerializeField] float heightOffset = -0.1f;

        GameObject m_Panel;
        ArabicText m_Message;
        ArabicText m_YesLabel;
        ArabicText m_NoLabel;
        Action<bool> m_Callback;

        public bool IsShowing => m_Panel != null && m_Panel.activeSelf;

        /// <summary>Creates the prompt (world-space canvas) in the scene.</summary>
        public static TryAgainPrompt Create()
        {
            var go = new GameObject("TryAgainPrompt", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(TrackedDeviceGraphicRaycaster));
            var prompt = go.AddComponent<TryAgainPrompt>();
            prompt.Build();
            return prompt;
        }

        void Build()
        {
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 500;
            GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            var rt = (RectTransform)transform;
            rt.sizeDelta = new Vector2(1000f, 460f);
            transform.localScale = Vector3.one * 0.001f;

            m_Panel = NewUI("Panel", transform, Vector2.zero, new Vector2(1000f, 460f));
            var bg = m_Panel.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.15f, 0.25f, 0.92f);

            m_Message = Text("Message", m_Panel.transform, new Vector2(0f, 90f), new Vector2(920f, 250f), 46f);

            var yes = Button("YesButton", m_Panel.transform, new Vector2(-230f, -140f), new Color(0.2f, 0.65f, 0.4f),
                () => Answer(true), out m_YesLabel);
            var no = Button("NoButton", m_Panel.transform, new Vector2(230f, -140f), new Color(0.35f, 0.45f, 0.6f),
                () => Answer(false), out m_NoLabel);

            m_Panel.SetActive(false);
        }

        /// <summary>Show the question. callback(true) = try again, callback(false) = later.</summary>
        public void Show(string message, string yesText, string noText, Action<bool> callback)
        {
            m_Callback = callback;
            m_Message.SetText(message);
            m_YesLabel.SetText(yesText);
            m_NoLabel.SetText(noText);
            PlaceInFront();
            m_Panel.SetActive(true);
        }

        public void Hide()
        {
            if (m_Panel != null) m_Panel.SetActive(false);
            m_Callback = null;
        }

        void Answer(bool tryAgain)
        {
            var cb = m_Callback;
            Hide();
            cb?.Invoke(tryAgain);
        }

        void PlaceInFront()
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = cam.transform.position + fwd * distance + Vector3.up * heightOffset;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd));
        }

        // ---------- UI helpers ----------

        static GameObject NewUI(string name, Transform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return go;
        }

        static ArabicText Text(string name, Transform parent, Vector2 pos, Vector2 size, float fontSize)
        {
            var go = NewUI(name, parent, pos, size);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            return go.AddComponent<ArabicText>();
        }

        static Button Button(string name, Transform parent, Vector2 pos, Color color, UnityEngine.Events.UnityAction onClick,
            out ArabicText label)
        {
            var go = NewUI(name, parent, pos, new Vector2(400f, 120f));
            var img = go.AddComponent<Image>();
            img.color = color;
            var button = go.AddComponent<Button>();
            var colors = button.colors;
            colors.highlightedColor = new Color(1.4f, 1.4f, 1.2f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            button.colors = colors;
            button.onClick.AddListener(onClick);
            label = Text("Label", go.transform, Vector2.zero, new Vector2(380f, 110f), 44f);
            return button;
        }
    }
}
