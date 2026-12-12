using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ReHand.UI
{
    /// <summary>
    /// The TV screen in the living room during calibration:
    /// welcome text, choose-hand buttons, live counter (angle / distance), steadiness bar,
    /// a big check mark per movement, 4 progress dots, and the final summary.
    /// CalibrationManager drives it; it has no logic of its own.
    /// </summary>
    public class CalibrationDisplay : MonoBehaviour
    {
        [Header("Panels")]
        [SerializeField] GameObject welcomePanel;
        [SerializeField] TMP_Text welcomeText;
        [SerializeField] GameObject chooseHandPanel;
        [SerializeField] GameObject usePreviousButton;
        [SerializeField] GameObject movementPanel;
        [SerializeField] GameObject summaryPanel;
        [SerializeField] TMP_Text summaryText;

        [Header("Movement panel")]
        [SerializeField] TMP_Text titleText;
        [SerializeField] TMP_Text valueText;
        [SerializeField] TMP_Text bestText;
        [SerializeField] TMP_Text hintText;
        [Tooltip("Bar fill: its anchorMax.x is set to the steadiness 0..1.")]
        [SerializeField] RectTransform steadyFill;
        [SerializeField] GameObject checkMark;

        [Header("Progress (one dot per movement)")]
        [SerializeField] Image[] progressDots;
        [SerializeField] Color dotTodo = new Color(1f, 1f, 1f, 0.25f);
        [SerializeField] Color dotCurrent = new Color(1f, 0.82f, 0.25f);
        [SerializeField] Color dotDone = new Color(0.3f, 0.9f, 0.45f);

        void Show(GameObject panel)
        {
            if (welcomePanel != null) welcomePanel.SetActive(panel == welcomePanel);
            if (chooseHandPanel != null) chooseHandPanel.SetActive(panel == chooseHandPanel);
            if (movementPanel != null) movementPanel.SetActive(panel == movementPanel);
            if (summaryPanel != null) summaryPanel.SetActive(panel == summaryPanel);
        }

        public void ShowWelcome(string text)
        {
            Show(welcomePanel);
            if (welcomeText != null) welcomeText.text = text;
        }

        public void ShowChooseHand(bool canUsePrevious)
        {
            Show(chooseHandPanel);
            if (usePreviousButton != null) usePreviousButton.SetActive(canUsePrevious);
        }

        public void ShowMovement(string title)
        {
            Show(movementPanel);
            if (titleText != null) titleText.text = title;
            SetLive("--", "", 0f, "");
            ShowCheck(false);
        }

        public void SetTitle(string title)
        {
            if (titleText != null) titleText.text = title;
        }

        /// <summary>Live counter: value (e.g. "72°"), best so far, steadiness 0..1 and a short hint.</summary>
        public void SetLive(string value, string best, float steady01, string hint)
        {
            if (valueText != null) valueText.text = value;
            if (bestText != null) bestText.text = best;
            if (hintText != null) hintText.text = hint;
            if (steadyFill != null)
            {
                var max = steadyFill.anchorMax;
                max.x = Mathf.Clamp01(steady01);
                steadyFill.anchorMax = max;
            }
        }

        public void ShowCheck(bool on)
        {
            if (checkMark != null) checkMark.SetActive(on);
        }

        /// <summary>done = finished movements, current = index of the running one (-1 = none).</summary>
        public void SetProgress(int done, int current)
        {
            if (progressDots == null) return;
            for (int i = 0; i < progressDots.Length; i++)
            {
                if (progressDots[i] == null) continue;
                progressDots[i].color = i < done ? dotDone : (i == current ? dotCurrent : dotTodo);
            }
        }

        public void ShowSummary(string text)
        {
            Show(summaryPanel);
            if (summaryText != null) summaryText.text = text;
        }
    }
}
