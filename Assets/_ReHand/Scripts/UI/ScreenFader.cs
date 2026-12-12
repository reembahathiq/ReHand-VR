using System.Collections;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Fade to black and back, for every move of the rig (never a camera fly-through).
    /// Setup: a World Space Canvas, child of the Main Camera, ~0.3 m in front, with a big
    /// black Image and a CanvasGroup. Put this script on the Canvas.
    /// </summary>
    public class ScreenFader : MonoBehaviour
    {
        [SerializeField] CanvasGroup canvasGroup;
        [SerializeField] float fadeSeconds = 0.4f;
        [Tooltip("Start black so the scene appears with a fade-in.")]
        [SerializeField] bool startBlack = true;

        public bool IsBlack => canvasGroup != null && canvasGroup.alpha >= 0.99f;

        void Awake()
        {
            if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup != null)
            {
                canvasGroup.alpha = startBlack ? 1f : 0f;
                canvasGroup.blocksRaycasts = false;
                canvasGroup.interactable = false;
            }
        }

        public void SetBlack()
        {
            if (canvasGroup != null) canvasGroup.alpha = 1f;
        }

        public IEnumerator FadeOut() => FadeTo(1f);

        public IEnumerator FadeIn() => FadeTo(0f, fadeSeconds);

        /// <summary>Slow fade-in, e.g. the first appearance of a scene.</summary>
        public IEnumerator FadeIn(float seconds) => FadeTo(0f, seconds);

        IEnumerator FadeTo(float target) => FadeTo(target, fadeSeconds);

        IEnumerator FadeTo(float target, float seconds)
        {
            if (canvasGroup == null) yield break;
            float start = canvasGroup.alpha;
            float t = 0f;
            seconds = Mathf.Max(0.01f, seconds);
            while (t < seconds)
            {
                t += Time.unscaledDeltaTime;
                canvasGroup.alpha = Mathf.Lerp(start, target, t / seconds);
                yield return null;
            }
            canvasGroup.alpha = target;
        }
    }
}
