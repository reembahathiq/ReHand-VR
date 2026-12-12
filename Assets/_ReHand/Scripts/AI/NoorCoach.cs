using System;
using System.Collections;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ReHand.Core;
using ReHand.Tasks;
using ReHand.Tracking;
using ReHand.UI;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace ReHand.AI
{
    /// <summary>
    /// Noor's AI coach: a local LLM (Ollama on the laptop, model qwen2.5:3b) writes Noor's short Arabic reply to
    /// task events (success, failed attempt, rest after 3 failed attempts, easier level, task not completed,
    /// room finished). The reply is shown in Noor's speech bubble (no voice: recorded voices are only for the
    /// fixed lines).
    ///
    /// - Address: http://&lt;IP&gt;:11434/api/chat, stream = false. The IP is typed by the therapist on the
    ///   pre-session screen (SessionSetupScreen) and kept in PlayerPrefs. No IP or key is written in code.
    /// - Timeout 4 s, error, or an unsafe reply (numbers, medical question without "ask your doctor"):
    ///   Noor says the fixed line with the same ID from NoorLines (with its voice), and the report logs "fallback".
    /// - SAFETY FIRST (fixed code, never the AI): pain ("أحس بألم" button, or a pain word typed by the therapist:
    ///   ألم / يوجع / يألم / pain ...) stops the session safely (SessionReport "pain") and shows the rest screen,
    ///   without waiting for the AI.
    /// - While an IP is set, NoorRoomGuide stays quiet for the events answered here (its other lines go on).
    ///   No IP set = NoorCoach does nothing and NoorRoomGuide speaks as before.
    /// Created automatically; nothing to wire.
    /// </summary>
    public class NoorCoach : MonoBehaviour
    {
        public const string Model = "qwen2.5:3b";
        public const int Port = 11434;
        public const float TimeoutSeconds = 4f;
        const string HostKey = "ReHand.NoorCoach.Host";
        const string ResultsScene = "04_Results";

        const string SystemPrompt =
            "أنتِ نور، مدربة علاج طبيعي ودودة لمريض جلطة. ردي بجملة أو جملتين بالعربي. " +
            "لا تعطي نصائح طبية أو أدوية أبداً، وقولي اسأل طبيبك. لا تغيري الأرقام أو الصعوبة. " +
            "اكتبي بالعربية فقط، بدون أي كلمة صينية أو إنجليزية. " +
            "خاطبي المريض مباشرة: قولي \"اسأل طبيبك\" وليس \"سأسأل طبيبك\".";

        public static NoorCoach Instance { get; private set; }

        /// <summary>Laptop IP typed by the therapist (PlayerPrefs). Empty = AI off.</summary>
        public static string Host
        {
            get => PlayerPrefs.GetString(HostKey, "").Trim();
            set { PlayerPrefs.SetString(HostKey, (value ?? "").Trim()); PlayerPrefs.Save(); }
        }

        public static bool IsConfigured => !string.IsNullOrEmpty(Host);

        static string ChatUrl => $"http://{Host}:{Port}/api/chat";

        /// <summary>Outcome of one question to the AI (also used by the test panel).</summary>
        public struct Result
        {
            public string question;
            public string reply;
            public long ms;
            public bool fallback;
            public string reason;     // "ai", "timeout", "error", "numbers", "medical", "offline", "pain-stop", ...
            public bool safetyStop;
        }

        int m_Request;               // only the newest request may speak
        int m_Failures;
        float m_OfflineUntil;
        int m_TryIndex, m_SuccessIndex;
        bool m_PainStopped;

        // ---------- Setup ----------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Instance != null) return;
            var go = new GameObject("NoorCoach");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<NoorCoach>();
        }

        void OnEnable()
        {
            TaskBase.TaskEvent += OnTask;
            RoomFlow.FlowEvent += OnFlow;
            SceneManager.sceneLoaded += OnSceneLoaded;
            NoorRoomGuide.HandledElsewhere = (ev, detail) => IsConfigured && Handles(ev, detail);
        }

        void OnDisable()
        {
            TaskBase.TaskEvent -= OnTask;
            RoomFlow.FlowEvent -= OnFlow;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            NoorRoomGuide.HandledElsewhere = null;
        }

        void Start()
        {
            if (IsConfigured) WarmUp();
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            m_PainStopped = false;
            m_Request++; // a late reply from the last scene must not speak here
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Events answered by the AI (NoorRoomGuide keeps all the others).</summary>
        static bool Handles(string eventName, string detail)
        {
            switch (eventName)
            {
                case "task_succeeded":
                case "rest":
                case "level_lowered":
                case "task_failed":
                case "all_done":
                    return true;
                case "attempt_failed":
                    return !NoorRoomGuide.IsSpecificFailReason(detail); // specific hints keep their fixed line
                default:
                    return false;
            }
        }

        // ---------- Task / room events ----------

        void OnTask(TaskBase task, string eventName, string detail)
        {
            if (!IsConfigured || m_PainStopped || !Handles(eventName, detail)) return;
            string what, fallbackId;
            switch (eventName)
            {
                case "task_succeeded":
                    what = "نجح المريض في التمرين.";
                    fallbackId = "TASK_SUCCESS_" + (m_SuccessIndex++ % 3 + 1);
                    break;
                case "attempt_failed":
                    what = $"لم تنجح المحاولة، وستبدأ محاولة جديدة. السبب: {detail}.";
                    fallbackId = m_TryIndex++ % 2 == 0 ? "TASK_TRY_AGAIN" : "TASK_TRY_AGAIN_2";
                    break;
                case "rest":
                    what = "لم تنجح ثلاث محاولات. المريض يرتاح الآن، وبعد الراحة قد يصبح التمرين أسهل بمستوى واحد، " +
                           "وستصل النتيجة إلى معالجه. شجعيه بهدوء.";
                    fallbackId = "TASK_REST";
                    break;
                case "level_lowered":
                    what = "بعد الراحة أصبح التمرين أسهل بمستوى واحد، وله ثلاث محاولات جديدة. اشرحي له ذلك بلطف.";
                    fallbackId = "TASK_EASIER";
                    break;
                default: // task_failed
                    what = "لم يكتمل التمرين، وسننتقل إلى التمرين التالي، وسيرى المعالج النتيجة.";
                    fallbackId = "TASK_FAILED_NEXT";
                    break;
            }
            string question = $"الحدث: {what}\nالتمرين: {task.DisplayName}\nالمحاولة: {Mathf.Max(1, task.Attempt)} من {task.MaxAttempts}\n" +
                              $"المستوى: {task.Level} ({task.LevelPercent:0}% من قدرته)\n{CurrentValue()}\nاكتبي رد نور للمريض.";
            Ask(question, fallbackId, eventName, task.TaskId, null);
        }

        void OnFlow(string eventName, string detail)
        {
            if (!IsConfigured || m_PainStopped || eventName != "all_done") return;
            string room = RoomKey();
            if (room == null) return;
            string question = $"الحدث: أنهى المريض كل تمارين {RoomArabic(room)}، وسيفتح الباب إلى الغرفة التالية.\nاكتبي رد نور للمريض.";
            Ask(question, room + "_DONE", eventName, room, null);
        }

        static string CurrentValue()
        {
            var hands = HandSource.Instance;
            return hands != null && hands.TryGetAffectedPose(out _)
                ? $"رفع الكتف الآن: {hands.AffectedShoulderElevation:0} درجة"
                : "القيمة الحالية: غير متاحة";
        }

        // ---------- Patient / therapist text ----------

        // Matched per word, written without hamza (see Normalize), so "المطبخ" or "العالم" never count as pain.
        static readonly string[] k_PainWords = { "الم", "المي", "الام", "وجع", "اوجاع", "دايخ", "دايخه", "دوخه", "pain", "hurt", "hurts" };
        static readonly string[] k_PainStarts = { "يولم", "تولم", "يالم", "تالم", "يوجع", "توجع", "يعور", "تعور", "يعورني" };

        /// <summary>Arabic spelling variants → one form, so patients who type without hamza are still understood.</summary>
        static string Normalize(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (char c in text.ToLowerInvariant())
            {
                if (c >= '\u064B' && c <= '\u0652' || c == '\u0640') continue;    // tashkeel, tatweel
                switch (c)
                {
                    case 'أ': case 'إ': case 'آ': sb.Append('ا'); break;
                    case 'ؤ': sb.Append('و'); break;
                    case 'ئ': case 'ى': sb.Append('ي'); break;
                    case 'ة': sb.Append('ه'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Small models sometimes switch to Chinese/Japanese/Korean: such a reply is never shown.</summary>
        static bool HasForeignScript(string text) =>
            Regex.IsMatch(text, "[\u3040-\u30FF\u3400-\u9FFF\uAC00-\uD7AF\uF900-\uFAFF]")   // Chinese / Japanese / Korean
            || Regex.IsMatch(text, "[A-Za-z]{3,}");                                                // an English word inside the Arabic reply
        static readonly string[] k_MedicalWords =
            { "دواء", "ادوية", "أدوية", "دوا", "حبوب", "حبة", "جرعة", "السيولة", "مسيل", "علاج", "وصفة", "medicine", "medication", "drug", "dose", "pill" };

        public static bool IsPainText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (Match m in Regex.Matches(Normalize(text), "[\\p{L}]+"))
            {
                string w = m.Value;
                string w1 = w.Length > 3 && (w[0] == 'و' || w[0] == 'ف' || w[0] == 'ب') ? w.Substring(1) : w;   // و/ف/ب + word
                string w2 = w1.Length > 4 && w1.StartsWith("ال") ? w1.Substring(2) : w1;                       // ال + word
                foreach (var c in new[] { w, w1, w2 })
                {
                    if (Array.IndexOf(k_PainWords, c) >= 0) return true;
                    foreach (var st in k_PainStarts) if (c.StartsWith(st)) return true;
                }
            }
            return false;
        }

        static bool IsMedicalText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.ToLowerInvariant();
            foreach (var w in k_MedicalWords) if (t.Contains(w)) return true;
            return false;
        }

        /// <summary>
        /// Free text from the patient / therapist. Pain words stop the session at once (no AI call);
        /// anything else is answered by the AI with the safety rules. done gets the outcome.
        /// </summary>
        public void HandleText(string text, Action<Result> done = null)
        {
            if (IsPainText(text))
            {
                ReportPain("كتب المعالج: " + text);
                done?.Invoke(new Result { question = text, reply = Line("AI_PAIN_STOP"), ms = 0, fallback = false, reason = "pain-stop", safetyStop = true });
                return;
            }
            string fallback = IsMedicalText(text) ? "AI_ASK_DOCTOR" : "AI_NOT_HEARD";
            Ask($"قال المريض: \"{text}\"\nاكتبي رد نور للمريض.", fallback, "patient_text", "", done, text);
        }

        /// <summary>Test / tools: ask with an event description, falling back to a fixed line ID.</summary>
        public void AskForTest(string question, string fallbackId, Action<Result> done) =>
            Ask(question, fallbackId, "test", "", done);

        // ---------- Pain: safe stop (fixed code, never the AI) ----------

        /// <summary>"أحس بألم" button or a pain word: stop now, rest screen, tell the therapist (report "pain").</summary>
        public void ReportPain(string source)
        {
            if (m_PainStopped) return;
            m_PainStopped = true;
            m_Request++; // no AI reply may speak after this
            StartCoroutine(PainRoutine(source));
        }

        IEnumerator PainRoutine(string source)
        {
            // 1. Stop what is running.
            var task = TaskBase.Current;
            string where = task != null ? task.DisplayName : "";
            if (task != null) task.Abort();
            var cal = FindAnyObjectByType<CalibrationManager>();
            if (cal != null && !cal.IsFinished) { cal.StopAllCoroutines(); where = "المعايرة"; }
            var flow = RoomFlow.Instance;
            if (flow != null)
            {
                flow.StopAllCoroutines();
                foreach (var s in flow.Stations)
                    if (s != null && s.Marker != null) s.Marker.SetState(StationMarker.MarkerState.Hidden);
            }

            // 2. Report (saved now).
            SessionReport.StopEarly($"pain: {source}" + (string.IsNullOrEmpty(where) ? "" : $" ({where})"));
            SessionReport.LogNoorCoach("pain", task != null ? task.TaskId : "", true, "pain-stop", 0, source);
            Debug.Log($"[NoorCoach] PAIN → safe stop ({source}).");

            // 3. Noor (fixed, recorded line) + rest screen.
            var noor = NoorAvatar.Instance;
            if (noor != null) { noor.StopSpeaking(); noor.Say("AI_PAIN_STOP"); }
            bool go = false;
            var rest = RestScreen.Instance;
            if (rest != null)
                rest.Show("توقفنا الآن لراحتك. لا تكمل التمرين، وأخبر معالجك بمكان الألم.", () => go = true);
            else
            {
                yield return new WaitForSeconds(4f);
                while (noor != null && noor.IsSpeaking) yield return null;
                go = true;
            }
            while (!go) yield return null;
            if (rest != null) rest.Hide();

            // 4. Results (the summary says the session stopped early).
            var fader = FindAnyObjectByType<ScreenFader>(FindObjectsInactive.Include);
            if (fader != null) yield return fader.FadeOut();
            if (Application.CanStreamedLevelBeLoaded(ResultsScene)) SceneManager.LoadScene(ResultsScene);
            else if (fader != null) yield return fader.FadeIn();
        }

        // ---------- Talking to Ollama ----------

        void Ask(string question, string fallbackId, string eventName, string taskId, Action<Result> done, string patientText = null)
        {
            StartCoroutine(AskRoutine(question, fallbackId, eventName, taskId, done, patientText ?? question));
        }

        IEnumerator AskRoutine(string question, string fallbackId, string eventName, string taskId, Action<Result> done, string shownQuestion)
        {
            int id = ++m_Request;
            var watch = Stopwatch.StartNew();
            var result = new Result { question = shownQuestion };
            string reply = null, reason;

            if (!IsConfigured) reason = "no-ip";
            else if (Time.unscaledTime < m_OfflineUntil) reason = "offline";
            else
            {
                reason = "error";
                using (var req = new UnityWebRequest(ChatUrl, UnityWebRequest.kHttpVerbPOST))
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(BuildBody(question)));
                    req.downloadHandler = new DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type", "application/json");
                    req.timeout = Mathf.CeilToInt(TimeoutSeconds);
                    var op = req.SendWebRequest();
                    while (!op.isDone)
                    {
                        if (watch.Elapsed.TotalSeconds > TimeoutSeconds) { req.Abort(); reason = "timeout"; break; }
                        yield return null;
                    }
                    if (reason != "timeout")
                    {
                        if (req.result == UnityWebRequest.Result.Success)
                        {
                            reply = ParseReply(req.downloadHandler.text);
                            reason = string.IsNullOrEmpty(reply) ? "empty" : "ai";
                        }
                        else if (watch.Elapsed.TotalSeconds >= TimeoutSeconds - 0.1f) reason = "timeout";
                        else Debug.LogWarning($"[NoorCoach] {req.error}");
                    }
                }
            }

            // Safety checks on the AI text (fixed code).
            if (reply != null)
            {
                reply = Clean(reply);
                if (HasForeignScript(reply)) { reply = null; reason = "language"; }
                else if (Regex.IsMatch(reply, "[0-9٠-٩۰-۹]")) { reply = null; reason = "numbers"; }
                else if (IsMedicalText(shownQuestion) && !reply.Contains("طبيب")) { reply = null; reason = "medical"; }
            }

            if (reason == "ai") m_Failures = 0;
            else if (reason == "timeout" || reason == "error")
            {
                // Two failures in a row: don't make the patient wait 4 s each time; retry after a minute.
                if (++m_Failures >= 2) { m_OfflineUntil = Time.unscaledTime + 60f; m_Failures = 0; }
            }

            result.ms = watch.ElapsedMilliseconds;
            result.fallback = reply == null;
            result.reason = reason;
            result.reply = reply ?? Line(fallbackId);

            if (id == m_Request && !m_PainStopped)
            {
                var noor = NoorAvatar.Instance;
                if (noor != null)
                {
                    noor.StopSpeaking();
                    if (result.fallback) noor.Say(fallbackId);   // fixed line, recorded voice
                    else noor.SayText(result.reply);              // AI text: bubble only
                }
            }
            SessionReport.LogNoorCoach(eventName, taskId, result.fallback, reason, result.ms, result.reply);
            Debug.Log($"[NoorCoach] {eventName} → {(result.fallback ? "fallback " + fallbackId : "AI")} ({reason}, {result.ms} ms)");
            done?.Invoke(result);
        }

        static string BuildBody(string question)
        {
            var body = new ChatRequest
            {
                model = Model,
                stream = false,
                keep_alive = "30m",
                messages = new[]
                {
                    new ChatMessage { role = "system", content = SystemPrompt },
                    new ChatMessage { role = "user", content = question }
                },
                options = new ChatOptions { temperature = 0.4f, num_predict = 90 }
            };
            return JsonUtility.ToJson(body);
        }

        static string ParseReply(string json)
        {
            try { return JsonUtility.FromJson<ChatResponse>(json)?.message?.content; }
            catch (Exception e) { Debug.LogWarning($"[NoorCoach] Bad reply: {e.Message}"); return null; }
        }

        /// <summary>Trim quotes / extra lines; keep at most two sentences and 220 characters.</summary>
        static string Clean(string s)
        {
            s = s.Replace("\r", " ").Replace("\n", " ").Trim().Trim('"', '«', '»', '“', '”').Trim();
            int sentences = 0;
            for (int i = 0; i < s.Length; i++)
                if ((s[i] == '.' || s[i] == '!' || s[i] == '؟' || s[i] == '?') && ++sentences == 2) { s = s.Substring(0, i + 1); break; }
            if (s.Length > 220) s = s.Substring(0, 220).TrimEnd() + "…";
            return s;
        }

        static string Line(string id)
        {
            var noor = NoorAvatar.Instance;
            var line = noor != null && noor.Lines != null ? noor.Lines.Find(id) : null;
            return line != null ? line.text : id;
        }

        // ---------- Connection ----------

        /// <summary>"تحقق" on the setup screen: is Ollama reachable at this IP? (GET /api/tags, 3 s)</summary>
        public void TestConnection(string host, Action<bool> done) => StartCoroutine(TestRoutine(host, done));

        IEnumerator TestRoutine(string host, Action<bool> done)
        {
            using (var req = UnityWebRequest.Get($"http://{host.Trim()}:{Port}/api/tags"))
            {
                req.timeout = 3;
                yield return req.SendWebRequest();
                bool ok = req.result == UnityWebRequest.Result.Success && req.downloadHandler.text.Contains("qwen2.5");
                if (!ok) Debug.LogWarning($"[NoorCoach] Connection test: {req.error ?? "model " + Model + " not pulled"}");
                if (ok) { m_OfflineUntil = 0f; m_Failures = 0; WarmUp(); }
                done?.Invoke(ok);
            }
        }

        /// <summary>Loads the model on the laptop now, so the first real reply is not late (no time limit here).</summary>
        public void WarmUp() => StartCoroutine(WarmUpRoutine());

        IEnumerator WarmUpRoutine()
        {
            if (!IsConfigured) yield break;
            using (var req = new UnityWebRequest(ChatUrl, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(BuildBody("مرحبا")));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 60;
                yield return req.SendWebRequest();
                Debug.Log($"[NoorCoach] Warm-up: {(req.result == UnityWebRequest.Result.Success ? "model ready" : req.error)}");
            }
        }

        // ---------- Rooms ----------

        static string RoomKey()
        {
            string name = SceneManager.GetActiveScene().name;
            if (name.Contains("Kitchen")) return "KITCHEN";
            if (name.Contains("Garden")) return "GARDEN";
            if (name.Contains("Bedroom")) return "BEDROOM";
            return null;
        }

        static string RoomArabic(string key) => key == "KITCHEN" ? "المطبخ" : key == "GARDEN" ? "الحديقة" : "غرفة النوم";

        // ---------- Ollama JSON (JsonUtility) ----------

        [Serializable] class ChatMessage { public string role; public string content; }
        [Serializable] class ChatOptions { public float temperature; public int num_predict; }
        [Serializable] class ChatRequest
        {
            public string model;
            public ChatMessage[] messages;
            public bool stream;
            public string keep_alive;
            public ChatOptions options;
        }
        [Serializable] class ChatResponse { public ChatMessage message; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;
    }
}
