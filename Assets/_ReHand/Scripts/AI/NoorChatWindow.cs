#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using ReHand.Core;
using ReHand.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ReHand.AI
{
    /// <summary>
    /// EDITOR ONLY (laptop). A round Noor icon in the top-right corner of the Game view opens a small chat:
    ///   "اسألي نور"     → NoorCoach.HandleText: pain words stop the session at once (no AI), medicine questions
    ///                     get "اسأل طبيبك", anything else gets a short AI reply (or the fixed fallback line).
    ///   "سجّلي ملاحظة" → SessionReport.AddNote: saved in the session report / Excel for the doctor, never sent to the AI.
    /// Typing uses the keyboard's text events directly (works while the XR simulator is running).
    /// Created automatically; nothing to wire.
    /// </summary>
    public class NoorChatWindow : MonoBehaviour
    {
        bool m_Open, m_Busy;
        readonly StringBuilder m_Typed = new StringBuilder();
        readonly List<string> m_Lines = new List<string>();
        Vector2 m_Scroll;
        Texture2D m_Icon;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindAnyObjectByType<NoorChatWindow>() != null) return;
            var go = new GameObject("[Editor] Noor Chat") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<NoorChatWindow>();
        }

        void OnEnable() { if (Keyboard.current != null) Keyboard.current.onTextInput += OnChar; }
        void OnDisable() { if (Keyboard.current != null) Keyboard.current.onTextInput -= OnChar; }

        void OnChar(char c)
        {
            if (!m_Open || m_Busy) return;
            if (c == '\b') { if (m_Typed.Length > 0) m_Typed.Length--; }
            else if (c == '\r' || c == '\n') Ask();
            else if (!char.IsControl(c) && m_Typed.Length < 200) m_Typed.Append(c);
        }

        void OnGUI()
        {
            if (m_Icon == null) m_Icon = MakeIcon();
            if (GUI.Button(new Rect(Screen.width - 74f, 10f, 64f, 64f), m_Icon, GUIStyle.none)) m_Open = !m_Open;
            if (!m_Open) return;

            var area = new Rect(Screen.width - 430f, 80f, 420f, 360f);
            GUILayout.BeginArea(area, GUI.skin.window);
            GUILayout.Label(ArabicShaper.Shape("الدردشة مع نور"), Bold());
            if (!NoorCoach.IsConfigured) GUILayout.Label(ArabicShaper.Shape("لا يوجد عنوان: نور ترد بالجمل الجاهزة"));

            m_Scroll = GUILayout.BeginScrollView(m_Scroll, GUI.skin.box, GUILayout.ExpandHeight(true));
            foreach (var line in m_Lines) GUILayout.Label(ArabicShaper.Shape(line), Right());
            GUILayout.EndScrollView();

            // Typed text (shaped so Arabic reads correctly) with a cursor.
            GUILayout.Label(ArabicShaper.Shape(m_Typed.ToString()) + "|", GUI.skin.textField, GUILayout.Height(28f));

            GUI.enabled = !m_Busy && m_Typed.Length > 0;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(ArabicShaper.Shape("سجّلي ملاحظة"), GUILayout.Height(30f))) Note();
            if (GUILayout.Button(ArabicShaper.Shape("اسألي نور"), GUILayout.Height(30f))) Ask();
            GUILayout.EndHorizontal();
            GUI.enabled = true;
            if (m_Busy) GUILayout.Label(ArabicShaper.Shape("نور تفكر..."));
            GUILayout.EndArea();
        }

        void Ask()
        {
            string q = m_Typed.ToString().Trim();
            if (q.Length == 0 || m_Busy || NoorCoach.Instance == null) return;
            m_Typed.Clear();
            Add("أنتِ: " + q);
            m_Busy = true;
            NoorCoach.Instance.HandleText(q, r =>
            {
                m_Busy = false;
                Add("نور: " + r.reply);
                if (r.safetyStop) Add("(أُوقفت الجلسة بسبب الألم)");
            });
        }

        void Note()
        {
            string q = m_Typed.ToString().Trim();
            if (q.Length == 0) return;
            m_Typed.Clear();
            SessionReport.AddNote(q);
            Add("ملاحظة محفوظة للطبيب: " + q);
        }

        void Add(string line)
        {
            m_Lines.Add(line);
            m_Scroll.y = float.MaxValue;
        }

        static GUIStyle Bold() => new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
        static GUIStyle Right() => new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, wordWrap = true };

        /// <summary>Noor's face drawn in code: a turquoise circle with two eyes.</summary>
        static Texture2D MakeIcon()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var face = new Color(0.45f, 0.88f, 0.86f);
            var ring = new Color(0.95f, 0.85f, 0.6f);
            var eye = new Color(0.15f, 0.2f, 0.25f);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(31.5f, 31.5f));
                Color c = d < 26f ? face : d < 31f ? ring : Color.clear;
                if (Vector2.Distance(new Vector2(x, y), new Vector2(22f, 36f)) < 4.5f ||
                    Vector2.Distance(new Vector2(x, y), new Vector2(42f, 36f)) < 4.5f) c = eye;
                if (y > 19 && y < 22 && x > 26 && x < 38) c = eye; // mouth
                tex.SetPixel(x, y, c);
            }
            tex.Apply();
            return tex;
        }
    }
}
#endif
