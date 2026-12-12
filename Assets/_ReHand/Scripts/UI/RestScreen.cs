using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ReHand.UI
{
    /// <summary>
    /// Calm rest panel shown after 3 failed attempts (and usable for the 5-minute rest reminder).
    /// The "Continue" button unlocks after minRestSeconds.
    /// Setup: World Space Canvas (~1.5 m away) with a panel, a message text and a Button.
    /// One per scene; tasks find it through RestScreen.Instance.
    /// </summary>
    public class RestScreen : MonoBehaviour
    {
        public static RestScreen Instance { get; private set; }

        [SerializeField] GameObject panel;
        [Tooltip("Message text (TextMeshPro / the RTL TMP component from Lab 7).")]
        [SerializeField] TMP_Text messageText;
        [SerializeField] Button continueButton;
        [Tooltip("Optional text on the button, shows the countdown.")]
        [SerializeField] TMP_Text continueLabel;
        [SerializeField] float minRestSeconds = 10f;

        [Header("Placement")]
        [Tooltip("Move the panel in front of the patient when shown.")]
        [SerializeField] bool placeInFrontOfPatient = true;
        [SerializeField] float distance = 1.5f;
        [SerializeField] float heightOffset = 0f;
        [Tooltip("Never farther than this (m): at many stations the wall is only ~1 m in front of the patient, " +
                 "and a panel behind it can't be seen (the task would wait for 'Continue' forever).")]
        [SerializeField] float maxDistance = 0.9f;
        [Tooltip("Draw the panel on top of walls and furniture (adds GardenUIOnTop, as in the garden).")]
        [SerializeField] bool drawOnTop = true;

        [SerializeField] string continueText = "متابعة";

        /// <summary>For NoorCoach: the message shown.</summary>
        public static event Action<string> Shown;
        public static event Action Hidden;

        public bool IsShowing => panel != null && panel.activeSelf;

        Action m_OnContinue;
        float m_UnlockTime;

        void Awake()
        {
            Instance = this;
            if (drawOnTop && GetComponent<ReHand.Tasks.Garden.GardenUIOnTop>() == null)
                gameObject.AddComponent<ReHand.Tasks.Garden.GardenUIOnTop>();
            if (continueButton != null) continueButton.onClick.AddListener(OnContinuePressed);
            if (panel != null) panel.SetActive(false);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Show(string message, Action onContinue)
        {
            m_OnContinue = onContinue;
            m_UnlockTime = Time.time + minRestSeconds;

            if (messageText != null) messageText.text = message;
            if (panel != null) panel.SetActive(true);
            if (continueButton != null) continueButton.interactable = minRestSeconds <= 0f;
            if (placeInFrontOfPatient) PlaceInFront();

            Shown?.Invoke(message);
        }

        public void Hide()
        {
            if (panel != null) panel.SetActive(false);
            m_OnContinue = null;
            Hidden?.Invoke();
        }

        void Update()
        {
            if (!IsShowing || continueButton == null) return;

            float left = m_UnlockTime - Time.time;
            bool unlocked = left <= 0f;
            continueButton.interactable = unlocked;
            if (continueLabel != null)
                continueLabel.text = unlocked ? continueText : $"{continueText} ({Mathf.CeilToInt(left)})";
        }

        void OnContinuePressed()
        {
            if (Time.time < m_UnlockTime) return;
            var cb = m_OnContinue;
            Hide();
            cb?.Invoke();
        }

        void PlaceInFront()
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = cam.transform.position + fwd * Mathf.Min(distance, maxDistance) + Vector3.up * heightOffset;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd)); // canvas front faces the patient
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Shown = null;
            Hidden = null;
        }
    }
}
