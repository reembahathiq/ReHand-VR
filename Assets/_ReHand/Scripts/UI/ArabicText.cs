using TMPro;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Put next to any TextMeshPro / TextMeshProUGUI that may show Arabic.
    /// Whenever the text changes (from code: tmp.text = "...", or in the Inspector), it is
    /// automatically shaped (letters joined) and laid out right-to-left. Other scripts keep
    /// setting tmp.text normally; nothing else to change.
    /// Texts without Arabic are left as they are (normal left-to-right).
    /// Needs an Arabic font in the TMP fallback list (menu ReHand > Setup Arabic Font).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public class ArabicText : MonoBehaviour
    {
        [Tooltip("Lay Arabic text out right-to-left (TMP 'Right To Left Text').")]
        [SerializeField] bool rightToLeft = true;

        // The original (readable) text and what we gave TMP. Serialized so a saved scene
        // is not shaped a second time when it loads.
        [SerializeField, HideInInspector] string m_Source = "";
        [SerializeField, HideInInspector] string m_Output = "";

        TMP_Text m_Text;

        TMP_Text Tmp => m_Text != null ? m_Text : (m_Text = GetComponent<TMP_Text>());

        /// <summary>The readable (unshaped) text, e.g. for logs or Noor.</summary>
        public string SourceText => m_Source;

        /// <summary>Set Arabic text from code (same as tmp.text = value).</summary>
        public void SetText(string value)
        {
            m_Source = value ?? "";
            Apply();
        }

        void OnEnable()
        {
            Refresh();
        }

        void LateUpdate()
        {
            // Runs before the canvas is drawn, so unshaped text is never shown.
            Refresh();
        }

        /// <summary>Re-shape if somebody changed the TMP text since our last write.</summary>
        public void Refresh()
        {
            var tmp = Tmp;
            if (tmp == null) return;

            string current = tmp.text ?? "";
            if (current == m_Output) return;

            // Same text set again (e.g. every frame by a UI script): reuse the last result.
            if (current == m_Source && m_Source != m_Output)
            {
                tmp.text = m_Output;
                return;
            }

            // Safety: text that is already shaped (presentation forms, no plain letters)
            // must not be processed again.
            if (!ArabicShaper.NeedsShaping(current) && ArabicShaper.ContainsRtl(current))
            {
                m_Output = current;
                tmp.isRightToLeftText = rightToLeft;
                return;
            }

            m_Source = current;
            Apply();
        }

        void Apply()
        {
            var tmp = Tmp;
            if (tmp == null) return;

            bool arabic = ArabicShaper.ContainsRtl(m_Source);
            m_Output = arabic ? ArabicShaper.Shape(m_Source) : m_Source;
            tmp.isRightToLeftText = arabic && rightToLeft;
            tmp.text = m_Output;

#if UNITY_EDITOR
            // Keep the TMP text and our cache saved together in edit mode.
            if (!Application.isPlaying)
            {
                UnityEditor.EditorUtility.SetDirty(tmp);
                UnityEditor.EditorUtility.SetDirty(this);
            }
#endif
        }
    }
}
