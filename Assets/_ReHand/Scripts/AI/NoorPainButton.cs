using ReHand.Tasks;
using ReHand.Tracking;
using ReHand.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace ReHand.AI
{
    /// <summary>
    /// "أحس بألم" (I feel pain) button just under Noor, in the calibration and every room. Ray of either hand
    /// + trigger / pinch. Calls NoorCoach.ReportPain: safe stop + rest screen, decided by fixed code (the AI is
    /// never asked). Works also when no AI address is set. Created automatically; nothing to wire.
    /// </summary>
    public class NoorPainButton : MonoBehaviour
    {
        Canvas m_Canvas;
        Button m_Button;
        ArabicText m_Label;

        // Turned off (team decision, 13 Dec): the red "إيقاف" button (SessionStopButton) is the only stop button
        // for the patient. Pain words typed by the therapist still stop the session (NoorCoach.HandleText).
        static void Install()
        {
            if (FindAnyObjectByType<NoorPainButton>() != null) return;
            var go = new GameObject("NoorPainButton");
            DontDestroyOnLoad(go);
            go.AddComponent<NoorPainButton>();
        }

        void Awake()
        {
            Build();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDestroy() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            m_Button.interactable = true;
            m_Label.SetText("أحس بألم");
        }

        void LateUpdate()
        {
            var noor = NoorAvatar.Instance;
            bool show = noor != null && (RoomFlow.Instance != null || FindAnyObjectByType<CalibrationManager>() != null);
            if (m_Canvas.gameObject.activeSelf != show) m_Canvas.gameObject.SetActive(show);
            if (!show) return;

            // Under Noor's orb, turned to the patient.
            var cam = Camera.main;
            Vector3 pos = noor.transform.position + Vector3.down * 0.3f;
            Vector3 look = cam != null ? pos - cam.transform.position : noor.transform.forward;
            look.y = 0f;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look.sqrMagnitude > 0.001f ? look : Vector3.forward));
        }

        void Press()
        {
            if (NoorCoach.Instance == null) return;
            m_Button.interactable = false;
            m_Label.SetText("سنرتاح الآن");
            NoorCoach.Instance.ReportPain("زر أحس بألم");
        }

        void Build()
        {
            var cgo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(TrackedDeviceGraphicRaycaster));
            cgo.transform.SetParent(transform, false);
            cgo.transform.localScale = Vector3.one * 0.001f;
            m_Canvas = cgo.GetComponent<Canvas>();
            m_Canvas.renderMode = RenderMode.WorldSpace;
            m_Canvas.sortingOrder = 45;
            cgo.GetComponent<RectTransform>().sizeDelta = new Vector2(240f, 80f);
            cgo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;

            var go = new GameObject("Btn_Pain", typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(cgo.transform, false);
            rt.sizeDelta = new Vector2(240f, 80f);
            go.GetComponent<Image>().color = new Color(0.85f, 0.45f, 0.15f); // warm orange: "tell me", not alarm red
            m_Button = go.GetComponent<Button>();
            var colors = m_Button.colors;
            colors.highlightedColor = new Color(1.3f, 1.2f, 1.1f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f);
            colors.fadeDuration = 0.08f;
            m_Button.colors = colors;
            m_Button.onClick.AddListener(Press);

            var tgo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = tgo.GetComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.sizeDelta = new Vector2(230f, 76f);
            var tmp = tgo.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = 38f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            m_Label = tgo.AddComponent<ArabicText>();
            m_Label.SetText("أحس بألم");
            m_Canvas.gameObject.SetActive(false);
        }
    }
}
