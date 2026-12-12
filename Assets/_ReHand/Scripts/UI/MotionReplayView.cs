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
    /// Results scene: "حركتي" panel. For each task it shows the best attempt's hand path as a 3D line
    /// coloured by speed (blue slow ... red fast), a small chart of the shoulder angle over time, and buttons:
    ///   السابق / التالي        previous / next task
    ///   أعد الحركة             a see-through hand moves along the path at the real speed
    ///   تحميل ثلاثي الأبعاد    saves all paths as a 3D model (.obj) beside the Excel export (MotionExporter)
    /// Built entirely from code (ResultsScreen creates it), so it needs no scene wiring.
    /// Data: SessionReport.LoadLatestMotion() (this session, or the newest saved one).
    /// </summary>
    public class MotionReplayView : MonoBehaviour
    {
        const float PxToM = 0.001f;
        const float W = 760f, H = 840f;
        const float AreaSize = 0.34f;          // the 3D path is fitted into a cube this big (m)
        const float ChartW = 640f, ChartH = 150f;

        MotionLog m_Log;
        List<MotionTrack> m_Best = new List<MotionTrack>();
        int m_Index;

        // UI
        ArabicText m_Title, m_Subtitle, m_Status;
        TMP_Text m_Elev, m_Length, m_Time, m_ChartMax, m_ChartEnd;
        RectTransform m_Chart, m_Playhead;
        readonly List<GameObject> m_ChartLines = new List<GameObject>();

        // 3D
        Transform m_PathRoot, m_Spin, m_Ghost;
        MeshFilter m_PathMesh;
        Material m_PathMat, m_GhostMat;
        Coroutine m_Replay;

        readonly List<float> m_T = new List<float>();
        readonly List<Vector3> m_P = new List<Vector3>();
        readonly List<float> m_E = new List<float>();
        readonly List<Vector3> m_Pts = new List<Vector3>();
        readonly List<float> m_Speeds = new List<float>();
        readonly List<float> m_PtTimes = new List<float>();
        Vector3 m_Center;
        float m_Scale = 1f;

        public bool IsVisible => gameObject.activeSelf;

        /// <summary>Creates the panel at 'position', turned toward 'eye'.</summary>
        public static MotionReplayView Create(Vector3 position, Vector3 eye)
        {
            var go = new GameObject("MotionReplayView");
            Vector3 fwd = position - eye; fwd.y = 0f;
            go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(fwd.sqrMagnitude > 0.001f ? fwd : Vector3.forward));
            var view = go.AddComponent<MotionReplayView>();
            view.Build();
            return view;
        }

        public void Show()
        {
            gameObject.SetActive(true);
            m_Log = SessionReport.LoadLatestMotion();
            m_Best = m_Log != null ? m_Log.BestPerTask() : new List<MotionTrack>();
            m_Index = Mathf.Clamp(m_Index, 0, Mathf.Max(0, m_Best.Count - 1));
            ShowTrack();
        }

        public void Hide()
        {
            StopReplay();
            gameObject.SetActive(false);
        }

        // ---------- Buttons ----------

        public void Next() { if (m_Best.Count == 0) return; m_Index = (m_Index + 1) % m_Best.Count; ShowTrack(); }
        public void Previous() { if (m_Best.Count == 0) return; m_Index = (m_Index - 1 + m_Best.Count) % m_Best.Count; ShowTrack(); }

        public void Replay()
        {
            if (m_Pts.Count < 2) return;
            StopReplay();
            m_Replay = StartCoroutine(ReplayRoutine());
        }

        public void Export3D()
        {
            if (m_Best.Count == 0) { m_Status.SetText("لا توجد حركات لتحميلها بعد."); return; }
            DateTime stamp = DateTime.Now;
            if (m_Log != null && DateTime.TryParse(m_Log.sessionStartedAtUtc, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var t)) stamp = t.ToLocalTime();
            if (MotionExporter.Export(m_Best, stamp, out string path))
            {
                bool downloads = path.Replace('\\', '/').Contains("/Download");
                m_Status.SetText(downloads ? "حُفظ الملف ثلاثي الأبعاد في مجلد التنزيلات." : "حُفظ الملف ثلاثي الأبعاد في مجلد التقارير.");
            }
            else m_Status.SetText("تعذّر حفظ الملف. أخبر الأخصائي.");
        }

        // ---------- Content ----------

        void ShowTrack()
        {
            StopReplay();
            ClearChart();
            m_Status.SetText("");
            if (m_Best.Count == 0)
            {
                m_Title.SetText("لا توجد حركات مسجلة بعد");
                m_Subtitle.SetText("ستظهر هنا حركة يدك في كل تمرين.");
                m_Elev.text = m_Length.text = m_Time.text = "-";
                m_ChartMax.text = m_ChartEnd.text = "";
                m_PathMesh.sharedMesh = null;
                m_Ghost.gameObject.SetActive(false);
                return;
            }

            var track = m_Best[m_Index];
            m_Title.SetText(track.taskName);
            m_Subtitle.SetText(track.success ? "أفضل محاولة - نجحت" : "أفضل محاولة - لم تكتمل");
            m_Elev.text = $"{track.maxShoulderElevationDeg:0}°";
            m_Length.text = $"{track.pathLengthM * 100f:0}";
            m_Time.text = $"{track.durationSeconds:0.0}";

            track.Decode(m_T, m_P, m_E);
            MotionPathMesh.Prepare(m_T, m_P, m_Pts, m_Speeds, m_PtTimes);

            // Fit the path into the 3D area (real size if it fits).
            var b = new Bounds(m_Pts.Count > 0 ? m_Pts[0] : Vector3.zero, Vector3.zero);
            foreach (var p in m_Pts) b.Encapsulate(p);
            m_Center = b.center;
            float extent = Mathf.Max(b.size.x, b.size.y, b.size.z);
            m_Scale = extent > AreaSize ? AreaSize / extent : 1f;
            var local = new List<Vector3>(m_Pts.Count);
            foreach (var p in m_Pts) local.Add((p - m_Center) * m_Scale);
            if (m_PathMesh.sharedMesh != null) Destroy(m_PathMesh.sharedMesh);
            m_PathMesh.sharedMesh = MotionPathMesh.BuildTube(local, m_Speeds, 0.006f);
            m_Ghost.localScale = Vector3.one * Mathf.Max(0.5f, m_Scale);
            m_Ghost.gameObject.SetActive(local.Count > 0);
            if (local.Count > 0) m_Ghost.localPosition = local[0];

            DrawChart();
        }

        IEnumerator ReplayRoutine()
        {
            m_Ghost.gameObject.SetActive(true);
            float end = m_PtTimes.Count > 0 ? m_PtTimes[m_PtTimes.Count - 1] : 0f;
            float start = m_PtTimes.Count > 0 ? m_PtTimes[0] : 0f;
            float t = start;
            int i = 0;
            while (t <= end)
            {
                while (i < m_PtTimes.Count - 2 && m_PtTimes[i + 1] < t) i++;
                float span = Mathf.Max(0.0001f, m_PtTimes[i + 1] - m_PtTimes[i]);
                float u = Mathf.Clamp01((t - m_PtTimes[i]) / span);
                Vector3 a = (m_Pts[i] - m_Center) * m_Scale, b = (m_Pts[i + 1] - m_Center) * m_Scale;
                m_Ghost.localPosition = Vector3.Lerp(a, b, u);
                SetPlayhead(end > start ? (t - start) / (end - start) : 0f);
                t += Time.deltaTime;
                yield return null;
            }
            SetPlayhead(1f);
            m_Replay = null;
        }

        void StopReplay()
        {
            if (m_Replay != null) StopCoroutine(m_Replay);
            m_Replay = null;
            SetPlayhead(-1f);
        }

        void Update()
        {
            // Slow sway so the depth of the path is easy to see.
            if (m_Spin != null) m_Spin.localRotation = Quaternion.Euler(0f, Mathf.Sin(Time.time * 0.5f) * 25f, 0f);
        }

        // ---------- Chart (shoulder angle over time) ----------

        void DrawChart()
        {
            int n = m_E.Count;
            if (n < 2) return;
            float maxE = 30f;
            foreach (var e in m_E) maxE = Mathf.Max(maxE, e);
            maxE = Mathf.Ceil(maxE / 10f) * 10f;
            float end = Mathf.Max(0.01f, m_T[n - 1] - m_T[0]);
            m_ChartMax.text = $"{maxE:0}°";
            m_ChartEnd.text = $"{end:0.0}";

            int step = Mathf.Max(1, n / 80); // at most ~80 segments
            Vector2 Prev(int k) => new Vector2((m_T[k] - m_T[0]) / end * ChartW - ChartW / 2f, m_E[k] / maxE * ChartH - ChartH / 2f);
            Vector2 last = Prev(0);
            for (int k = step; k < n; k += step)
            {
                Vector2 p = Prev(k);
                m_ChartLines.Add(Segment(m_Chart, last, p, 4f, new Color(1f, 0.82f, 0.4f)));
                last = p;
            }
        }

        void ClearChart()
        {
            foreach (var g in m_ChartLines) if (g != null) Destroy(g);
            m_ChartLines.Clear();
        }

        void SetPlayhead(float u)
        {
            if (m_Playhead == null) return;
            m_Playhead.gameObject.SetActive(u >= 0f);
            if (u >= 0f) m_Playhead.anchoredPosition = new Vector2(u * ChartW - ChartW / 2f, 0f);
        }

        static GameObject Segment(RectTransform parent, Vector2 a, Vector2 b, float width, Color color)
        {
            var go = new GameObject("Seg", typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            Vector2 d = b - a;
            rt.sizeDelta = new Vector2(d.magnitude + width * 0.5f, width);
            rt.anchoredPosition = (a + b) * 0.5f;
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return go;
        }

        // ---------- Building ----------

        void Build()
        {
            // Canvas: readable when looking along its forward = this transform's forward (away from the viewer).
            var cgo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(TrackedDeviceGraphicRaycaster));
            cgo.transform.SetParent(transform, false);
            cgo.transform.localScale = Vector3.one * PxToM;
            var canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            cgo.GetComponent<RectTransform>().sizeDelta = new Vector2(W, H);
            cgo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            var root = cgo.GetComponent<RectTransform>();

            Box(root, "Background", Vector2.zero, new Vector2(W, H), new Color(0.06f, 0.1f, 0.17f, 0.93f));

            m_Title = Label(root, "Title", "", new Vector2(0f, 375f), new Vector2(W - 40f, 70f), 46f, new Color(1f, 0.85f, 0.4f));
            m_Subtitle = Label(root, "Subtitle", "", new Vector2(0f, 322f), new Vector2(W - 40f, 44f), 28f, new Color(0.75f, 0.85f, 0.95f));

            // 3D area frame (the path floats just in front of it).
            Box(root, "PathArea", new Vector2(0f, 120f), new Vector2(W - 60f, 360f), new Color(1f, 1f, 1f, 0.05f));
            Label(root, "PathHint", "مسار يدك كما رأيته أنت (من خلفك)", new Vector2(0f, -45f), new Vector2(W - 60f, 34f), 22f, new Color(0.65f, 0.72f, 0.8f));

            // Speed legend: blue (slow) → red (fast), right to left like Arabic reading.
            for (int i = 0; i < MotionPathMesh.StopColors.Length; i++)
                Box(root, "Legend" + i, new Vector2(110f - i * 60f, -85f), new Vector2(52f, 16f), MotionPathMesh.StopColors[i]);
            Label(root, "Slow", "بطيء وهادئ", new Vector2(250f, -85f), new Vector2(180f, 34f), 24f, Color.white);
            Label(root, "Fast", "سريع", new Vector2(-170f, -85f), new Vector2(120f, 34f), 24f, Color.white);

            // Three numbers.
            string[] caps = { "أعلى رفع للكتف", "طول المسار (سم)", "المدة (ثانية)" };
            var vals = new TMP_Text[3];
            for (int i = 0; i < 3; i++)
            {
                float x = 240f - i * 240f;
                vals[i] = Number(root, "Value" + i, new Vector2(x, -135f), 38f);
                Label(root, "Cap" + i, caps[i], new Vector2(x, -172f), new Vector2(230f, 30f), 20f, new Color(0.7f, 0.78f, 0.88f));
            }
            m_Elev = vals[0]; m_Length = vals[1]; m_Time = vals[2];

            // Chart.
            Label(root, "ChartTitle", "زاوية الكتف عبر الزمن", new Vector2(0f, -205f), new Vector2(W - 60f, 30f), 22f, new Color(0.85f, 0.9f, 1f));
            m_Chart = Box(root, "Chart", new Vector2(0f, -305f), new Vector2(ChartW, ChartH), new Color(0f, 0f, 0f, 0.3f));
            m_ChartMax = Number(m_Chart, "Max", new Vector2(-ChartW / 2f - 40f, ChartH / 2f - 10f), 20f);
            m_ChartEnd = Number(m_Chart, "End", new Vector2(ChartW / 2f + 36f, -ChartH / 2f + 10f), 20f);
            m_Playhead = Box(m_Chart, "Playhead", Vector2.zero, new Vector2(3f, ChartH), new Color(0.7f, 0.95f, 1f, 0.9f));
            m_Playhead.gameObject.SetActive(false);

            // Buttons, right to left.
            var size = new Vector2(170f, 62f);
            Button(root, "السابق", new Vector2(285f, -400f), size, Previous, new Color(0.35f, 0.4f, 0.5f));
            Button(root, "التالي", new Vector2(95f, -400f), size, Next, new Color(0.35f, 0.4f, 0.5f));
            Button(root, "أعد الحركة", new Vector2(-95f, -400f), size, Replay, new Color(0.2f, 0.55f, 0.85f));
            Button(root, "تحميل ثلاثي الأبعاد", new Vector2(-285f, -400f), size, Export3D, new Color(0.2f, 0.5f, 0.32f));
            m_Status = Label(root, "Status", "", new Vector2(0f, -448f), new Vector2(W, 30f), 20f, new Color(1f, 0.85f, 0.55f));

            // 3D path, 12 cm in front of the canvas, over the frame.
            m_Spin = new GameObject("PathSpin").transform;
            m_Spin.SetParent(transform, false);
            m_Spin.localPosition = new Vector3(0f, 0.12f, -0.12f);
            m_PathRoot = new GameObject("Path").transform;
            m_PathRoot.SetParent(m_Spin, false);
            m_PathMat = MotionPathMesh.VertexColorMaterial(Color.white);
            var pr = m_PathRoot.gameObject.AddComponent<MeshRenderer>();
            pr.sharedMaterial = m_PathMat;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_PathMesh = m_PathRoot.gameObject.AddComponent<MeshFilter>();

            m_GhostMat = MotionPathMesh.VertexColorMaterial(new Color(0.75f, 0.92f, 1f, 0.45f));
            m_Ghost = BuildGhostHand(m_PathRoot, m_GhostMat);
        }

        /// <summary>Simple see-through hand: palm, four fingers, thumb (fingers point forward, palm down).</summary>
        static Transform BuildGhostHand(Transform parent, Material mat)
        {
            var hand = new GameObject("GhostHand").transform;
            hand.SetParent(parent, false);
            void Part(PrimitiveType type, Vector3 pos, Vector3 scale, Vector3 euler)
            {
                var g = GameObject.CreatePrimitive(type);
                Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(hand, false);
                g.transform.localPosition = pos;
                g.transform.localScale = scale;
                g.transform.localEulerAngles = euler;
                var r = g.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            Part(PrimitiveType.Cube, Vector3.zero, new Vector3(0.075f, 0.022f, 0.08f), Vector3.zero);
            for (int i = 0; i < 4; i++)
                Part(PrimitiveType.Capsule, new Vector3(-0.027f + i * 0.018f, 0f, 0.07f), new Vector3(0.016f, 0.03f, 0.016f), new Vector3(90f, 0f, 0f));
            Part(PrimitiveType.Capsule, new Vector3(0.05f, 0f, 0.015f), new Vector3(0.018f, 0.025f, 0.018f), new Vector3(90f, 0f, -45f));
            return hand;
        }

        // ---------- Small UI helpers ----------

        static RectTransform Box(RectTransform parent, string name, Vector2 pos, Vector2 size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return rt;
        }

        static TextMeshProUGUI Text(RectTransform parent, string name, Vector2 pos, Vector2 size, float fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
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

        /// <summary>Arabic text (shaped, right to left).</summary>
        static ArabicText Label(RectTransform parent, string name, string text, Vector2 pos, Vector2 size, float fontSize, Color color)
        {
            var tmp = Text(parent, name, pos, size, fontSize, color);
            var ar = tmp.gameObject.AddComponent<ArabicText>();
            ar.SetText(text);
            return ar;
        }

        /// <summary>Numbers only (left to right, no shaping).</summary>
        static TMP_Text Number(RectTransform parent, string name, Vector2 pos, float fontSize)
        {
            return Text(parent, name, pos, new Vector2(220f, 50f), fontSize, Color.white);
        }

        static void Button(RectTransform parent, string label, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick, Color color)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = color;
            var button = go.GetComponent<Button>();
            var colors = button.colors;
            colors.highlightedColor = new Color(1.5f, 1.45f, 1.2f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            button.onClick.AddListener(onClick);
            var text = Label(rt, "Label", label, Vector2.zero, size - new Vector2(10f, 6f), 24f, Color.white);
            var tmp = text.GetComponent<TMP_Text>();
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 16f;
            tmp.fontSizeMax = 24f;
        }

        void OnDestroy()
        {
            if (m_PathMesh != null && m_PathMesh.sharedMesh != null) Destroy(m_PathMesh.sharedMesh);
            if (m_PathMat != null) Destroy(m_PathMat);
            if (m_GhostMat != null) Destroy(m_GhostMat);
        }
    }
}
