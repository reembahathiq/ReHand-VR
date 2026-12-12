using System.Collections;
using ReHand.Core;
using ReHand.Tasks;
using ReHand.Tracking;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace ReHand.UI
{
    /// <summary>
    /// A clear red "إيقاف" (stop) button, low in front of the patient on the UNTRAINED side, in the living-room
    /// calibration and in every room (overview and stations). Chosen with the ray of EITHER hand + trigger/pinch.
    /// Pressing it:
    ///   1. stops the session at once (the running task / calibration is stopped, nothing more is asked);
    ///   2. writes "أوقف المريض الجلسة" with the time and the task into the report (SessionReport.PatientStopped),
    ///      flagged for the therapist;
    ///   3. Noor reassures the patient (SESSION_STOPPED), then the Results scene opens.
    /// Created automatically from code; nothing to wire. The button moves with the patient when the rig moves.
    /// </summary>
    public class SessionStopButton : MonoBehaviour
    {
        const string ResultsScene = "04_Results";

        Canvas m_Canvas;
        Button m_Button;
        ArabicText m_Label;
        XROrigin m_Origin;
        Vector3 m_RigPos;
        Quaternion m_RigRot;
        bool m_Placed, m_Stopping;
        float m_ShowAfter;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindAnyObjectByType<SessionStopButton>() != null) return;
            var go = new GameObject("SessionStopButton");
            DontDestroyOnLoad(go);
            go.AddComponent<SessionStopButton>();
        }

        void Awake()
        {
            Build();
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        void OnDestroy() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            m_Stopping = false;
            m_Placed = false;
            m_Origin = null;
            m_ShowAfter = Time.time + 1.5f; // after the first fade-in
            m_Button.interactable = true;
            m_Label.SetText("إيقاف");
        }

        /// <summary>Only where the patient exercises: rooms (RoomFlow) and the calibration.</summary>
        static bool SceneHasExercises() =>
            RoomFlow.Instance != null || FindAnyObjectByType<CalibrationManager>() != null;

        void LateUpdate()
        {
            bool show = (m_Stopping || Time.time >= m_ShowAfter) && SceneHasExercises();
            if (m_Canvas.gameObject.activeSelf != show) m_Canvas.gameObject.SetActive(show);
            if (!show) return;

            if (m_Origin == null) m_Origin = FindAnyObjectByType<XROrigin>();
            if (m_Origin == null || m_Origin.Camera == null) return;
            var rig = m_Origin.transform;
            Transform head = m_Origin.Camera.transform;
            // Re-place after every teleport (station / overview) or if it ended up far from the head.
            bool moved = (rig.position - m_RigPos).sqrMagnitude > 0.0004f || Quaternion.Angle(rig.rotation, m_RigRot) > 1f;
            if (!m_Placed || moved || Vector3.Distance(head.position, transform.position) > 1.2f) Place(head);
            m_RigPos = rig.position;
            m_RigRot = rig.rotation;
        }

        void Place(Transform head)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            // Untrained side, so the exercising arm does not sweep over it.
            float side = PatientProfile.Current.affectedHandIsRight ? -1f : 1f;
            Vector3 pos = head.position + fwd * 0.5f + right * (0.36f * side) + Vector3.down * 0.4f;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position));
            m_Placed = true;
        }

        // ---------- Stop ----------

        public void Stop()
        {
            if (m_Stopping) return;
            m_Stopping = true;
            StartCoroutine(StopRoutine());
        }

        IEnumerator StopRoutine()
        {
            m_Button.interactable = false;
            m_Label.SetText("تم الإيقاف");

            // 1. Stop what is running.
            var task = TaskBase.Current;
            var cal = FindAnyObjectByType<CalibrationManager>();
            string id = "", name = "";
            if (task != null) { id = task.TaskId; name = task.DisplayName; }
            else if (cal != null && !cal.IsFinished) { id = "CAL"; name = "المعايرة"; }
            if (task != null) task.Abort();
            if (cal != null && !cal.IsFinished) cal.StopAllCoroutines();
            var flow = RoomFlow.Instance;
            if (flow != null)
            {
                flow.StopAllCoroutines();
                foreach (var s in flow.Stations)
                    if (s != null && s.Marker != null) s.Marker.SetState(StationMarker.MarkerState.Hidden);
            }
            var rest = RestScreen.Instance;
            if (rest != null) rest.Hide();

            // 2. Alert for the therapist (saved now).
            SessionReport.PatientStopped(id, name);
            Debug.Log($"[SessionStopButton] Patient stopped the session ({(string.IsNullOrEmpty(id) ? "between tasks" : id)}).");

            // 3. Noor reassures, then the Results scene.
            float wait = 3f;
            var noor = NoorAvatar.Instance;
            if (noor != null)
            {
                noor.StopSpeaking();
                wait = Mathf.Max(wait, noor.Say("SESSION_STOPPED") + 0.8f);
            }
            yield return new WaitForSeconds(wait);
            while (noor != null && noor.IsSpeaking) yield return null;

            var fader = FindAnyObjectByType<ScreenFader>(FindObjectsInactive.Include);
            if (fader != null) yield return fader.FadeOut();
            if (Application.CanStreamedLevelBeLoaded(ResultsScene)) SceneManager.LoadScene(ResultsScene);
            else
            {
                Debug.LogWarning($"[SessionStopButton] '{ResultsScene}' is not in the build; staying here.");
                if (fader != null) yield return fader.FadeIn();
            }
        }

        // ---------- Building ----------

        void Build()
        {
            var cgo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(TrackedDeviceGraphicRaycaster));
            cgo.transform.SetParent(transform, false);
            cgo.transform.localScale = Vector3.one * 0.001f;
            m_Canvas = cgo.GetComponent<Canvas>();
            m_Canvas.renderMode = RenderMode.WorldSpace;
            m_Canvas.sortingOrder = 50;
            cgo.GetComponent<RectTransform>().sizeDelta = new Vector2(240f, 100f);
            cgo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;

            var go = new GameObject("Btn_Stop", typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(cgo.transform, false);
            rt.sizeDelta = new Vector2(240f, 100f);
            go.GetComponent<Image>().color = new Color(0.82f, 0.12f, 0.12f);
            m_Button = go.GetComponent<Button>();
            var colors = m_Button.colors;
            colors.highlightedColor = new Color(1.3f, 1.15f, 1.15f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f);
            colors.fadeDuration = 0.08f;
            m_Button.colors = colors;
            m_Button.onClick.AddListener(Stop);

            // White border so it reads as a button from far.
            var frame = new GameObject("Frame", typeof(RectTransform), typeof(Image), typeof(Outline));
            var frt = frame.GetComponent<RectTransform>();
            frt.SetParent(rt, false);
            frt.sizeDelta = new Vector2(226f, 86f);
            var fimg = frame.GetComponent<Image>();
            fimg.color = new Color(0f, 0f, 0f, 0f);
            fimg.raycastTarget = false;
            var outline = frame.GetComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.85f);
            outline.effectDistance = new Vector2(3f, 3f);

            var tgo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = tgo.GetComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.sizeDelta = new Vector2(230f, 96f);
            var tmp = tgo.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = 48f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            m_Label = tgo.AddComponent<ArabicText>();
            m_Label.SetText("إيقاف");

            m_Canvas.gameObject.SetActive(false);
        }
    }
}
