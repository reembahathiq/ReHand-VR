using System.IO;
using ReHand.UI;
using UnityEditor;
using UnityEngine;

namespace ReHand.EditorTools
{
    /// <summary>
    /// Noor's fixed sentences (Settings/NoorLines.asset) and their optional recorded voices.
    /// Menus:
    ///   ReHand > Create or Update Noor Lines   adds any missing default line (never overwrites edited text)
    ///   ReHand > Link Noor Voice Files         links Assets/_ReHand/Audio/Noor/&lt;ID&gt;.wav (.ogg/.mp3) to each line
    ///   ReHand > Enable XR Device Simulator    turns on the simulator for Play Mode in the Editor
    /// </summary>
    public static class NoorLinesSetup
    {
        public const string LibraryPath = "Assets/_ReHand/Settings/NoorLines.asset";
        static readonly string[] k_AudioExtensions = { "wav", "ogg", "mp3" };

        /// <summary>Default lines: ID + Arabic text. Edit the text in the asset, not here.</summary>
        static readonly (string id, string text)[] k_Defaults =
        {
            // Living room (calibration)
            ("LR_WELCOME", "أهلاً بك في بيتك! أنا نور، وسأكون معك في تمارين اليوم."),
            ("LR_EXPLAIN", "سنبدأ بأربع حركات بسيطة لأتعرّف على حركة ذراعك. تحرّك ببطء وبراحة، وعندما تصل إلى أقصى ما تستطيع اضغط الزر."),
            ("LR_ASK_HAND", "أي يد نتمرن عليها اليوم؟ أشر إلى الزر بأي يد واضغط."),
            ("LR_HAND_RIGHT", "ممتاز! سنتمرن اليوم باليد اليمنى."),
            ("LR_HAND_LEFT", "ممتاز! سنتمرن اليوم باليد اليسرى."),
            ("LR_SIT_STRAIGHT", "اجلس مستقيماً وظهرك على الكرسي، وضع يديك على فخذيك."),
            ("LR_M1_INTRO", "الحركة الأولى: ارفع ذراعك أمامك إلى أعلى ما تستطيع براحة، ثم اضغط الزر."),
            ("LR_M2_INTRO", "الحركة الثانية: ارفع ذراعك إلى الجانب إلى أعلى ما تستطيع براحة، ثم اضغط الزر."),
            ("LR_M3_INTRO", "الحركة الثالثة: مدّ يدك إلى الأمام أبعد ما تستطيع وظهرك على الكرسي، ثم اضغط الزر."),
            ("LR_M4_INTRO", "الحركة الرابعة: مدّ يدك أمامك واقلب كفّك للأعلى قدر ما تستطيع، ثم اضغط الزر."),
            ("LR_M4_DOWN", "والآن اقلب كفّك للأسفل قدر ما تستطيع، ثم اضغط الزر."),
            ("LR_DONE_1", "ممتاز!"),
            ("LR_DONE_2", "أحسنت، حركة رائعة!"),
            ("LR_DONE_3", "رائع، استمر هكذا!"),
            ("LR_DONE_4", "أحسنت! انتهينا من الحركات."),
            ("LR_TRY_AGAIN", "لا بأس، لنحاول مرة أخرى ببطء."),
            ("LR_NO_HAND", "لا أرى يدك، ارفعها قليلاً أمامك."),
            ("LR_LEAN", "حاول أن تبقي ظهرك على الكرسي."),
            ("LR_SAVED", "حفظت نتائجك، وسأرسلها إلى معالجك."),
            ("LR_READY_KITCHEN", "أحسنت! نحن جاهزون للمطبخ. أشر إلى الباب واضغط عندما تكون مستعداً."),

            // Rooms (said by NoorRoomGuide)
            ("KITCHEN_WELCOME", "أهلاً بك في المطبخ! أشر إلى المحطة المضيئة واضغط لنبدأ."),
            ("GARDEN_WELCOME", "أهلاً بك في الحديقة، الجو جميل اليوم! أشر إلى المحطة المضيئة واضغط لنبدأ."),
            ("BEDROOM_WELCOME", "أهلاً بك في غرفة النوم، هذه آخر غرفة اليوم. أشر إلى المحطة المضيئة واضغط لنبدأ."),
            ("ROOM_NEXT", "اختر التمرين التالي: المحطة المضيئة، أو أي محطة تحبها."),
            ("KITCHEN_DONE", "رائع، أنهينا المطبخ! أشر إلى الباب لننتقل إلى الحديقة."),
            ("GARDEN_DONE", "رائع، أنهينا الحديقة! أشر إلى البوابة لننتقل إلى غرفة النوم."),
            ("BEDROOM_DONE", "أحسنت، أنهيت كل تمارين اليوم! أشر إلى الباب لنرى نتائجك."),

            // Task instructions (<TaskId>_INTRO)
            ("K1_INTRO", "ضع الأكواب على الرف، كل كوب فوق علامته. ارفع ذراعك ببطء، وضع الكوب بهدوء."),
            ("K2_INTRO", "ضع طبقاً أمام كل كرسي، في وسط الدائرة الخضراء."),
            ("K3_INTRO", "خذ البرتقالة وضعها فوق الكأس، ثم اعصرها بلطف وأبقِ المؤشر في المنطقة الخضراء خمس ثوانٍ."),
            ("K3_SQUEEZE_NOW", "ممتاز! افتح يدك أولاً، ثم اعصر البرتقالة بلطف حتى يصل المؤشر إلى المنطقة الخضراء."),
            ("K3_TOO_HARD", "لا بأس، كان الضغط أقوى من اللازم. افتح يدك واعصر بلطف وأبقِ المؤشر في الأخضر."),
            ("K3_TOO_SOFT", "لا بأس، ارتخت قبضتك. افتح يدك واعصر من جديد وحافظ على المؤشر في الأخضر."),
            ("K4_INTRO", "لنزيّن الكعكة: ضع إصبعك على النقطة المضيئة، ثم مرّره ببطء على خط الكريمة حتى آخره."),
            ("K4_OFF_LINE", "لا بأس، خرج إصبعك عن الخط. ابدأ من النقطة المضيئة وتحرّك ببطء."),
            ("G1_INTRO", "لنسقِ النباتات! امسك الإبريق وضعه فوق الأصيص، ثم أمِل معصمك ببطء حتى ينزل الماء."),
            ("G2_INTRO", "ارفع يدك إلى النخلة واقطف عذق التمر، ثم ضعه في الصحن."),
            ("G3_INTRO", "لنطعم الطيور! قرّب يدك من صحن الحَب، ثم قرّب الحَب من الطائر."),
            ("B1_INTRO", "لنرتّب الأدوية لثلاثة أيام. ستضيء خانة يوم واحد في كل مرة. اقرص الحبة بإصبعيك ثانية كاملة، وضع ثلاث حبات في الخانة المضيئة."),
            ("B2_INTRO", "لنفتح الستائر. امسك طرف الستارة واسحبه إلى الجانب حتى العلامة، ولا تفلته قبلها."),
            ("B3_INTRO", "لنفتح الخزانة. امسك المفتاح وأدِر يدك ببطء حتى ينفتح القفل."),

            // Task hints and praise
            ("G1_POT_FULL", "ارتوت النبتة! انتقل إلى الأصيص التالي."),
            ("G3_BIRD_FED", "أكل الطائر! أطعم الطائر التالي."),
            ("B1_PINCH_LONGER", "أمسك الحبة بإصبعيك ثانية كاملة قبل أن تضعها."),
            ("B1_DAY_0", "الخانة المضيئة الآن ليوم الأحد. ضع فيها ثلاث حبات."),
            ("B1_DAY_1", "الخانة المضيئة الآن ليوم الاثنين. ضع فيها ثلاث حبات."),
            ("B1_DAY_2", "الخانة المضيئة الآن ليوم الثلاثاء. ضع فيها ثلاث حبات."),
            ("B1_DAY_3", "الخانة المضيئة الآن ليوم الأربعاء. ضع فيها ثلاث حبات."),
            ("B1_DAY_4", "الخانة المضيئة الآن ليوم الخميس. ضع فيها ثلاث حبات."),
            ("B1_DAY_5", "الخانة المضيئة الآن ليوم الجمعة. ضع فيها ثلاث حبات."),
            ("B1_DAY_6", "الخانة المضيئة الآن ليوم السبت. ضع فيها ثلاث حبات."),
            ("B1_PILL_BACK", "لا بأس، أعدتُ الحبة إلى الصحن. حاول مرة أخرى."),
            ("B1_DAY_DONE", "أحسنت! اكتملت أدوية هذا اليوم."),
            ("B3_OPEN_DOOR", "انفتح القفل! الآن امسك المقبض وافتح الباب حتى المنطقة الخضراء على الأرض، وثبّته هناك."),
            ("B3_DOOR_HOLD", "ممتاز، ثبّت الباب هنا قليلاً."),
            ("B3_DOOR_MORE", "اقتربت! امسك المقبض واسحب الباب أكثر حتى المنطقة الخضراء."),
            ("B3_DOOR_AGAIN", "لا بأس، أغلقتُ الباب والقفل ما زال مفتوحاً. امسك المقبض وحاول مرة أخرى حتى المنطقة الخضراء."),
            ("B3_SHIRTS_INTRO", "أحسنت! الآن علّق القمصان: ارفع ذراعك وعلّق كل قميص على العمود عند العلامة الخضراء، وظهرك على الكرسي."),
            ("B3_SHIRT_NEXT", "ممتاز! القميص التالي، ارتفع العمود قليلاً."),
            ("B3_SHIRT_LEAN", "مِلتَ بجسمك بدل رفع الذراع. لا بأس، أعدتُ القميص إلى مكانه، حاول مرة أخرى وظهرك على الكرسي."),
            ("B3_SHIRT_DROP", "سقط القميص. لا بأس، أعدتُه إلى مكانه، علّقه على العمود قبل أن تفلته."),
            ("B3_DOOR_BACK", "تجاوزت المنطقة الخضراء، أرجع الباب قليلاً إليها."),
            ("TASK_WRONG_HAND_RIGHT", "استخدم يدك اليمنى في هذا التمرين."),
            ("TASK_WRONG_HAND_LEFT", "استخدم يدك اليسرى في هذا التمرين."),
            ("TASK_PERSONAL_BEST", "رائع! هذا أفضل ما فعلته حتى الآن."),

            // Attempts and results (all tasks)
            ("TASK_TRY_AGAIN", "لا بأس، لنحاول مرة أخرى ببطء."),
            ("TASK_TRY_AGAIN_2", "قريب جداً! خذ وقتك وحاول مرة أخرى."),
            ("TASK_REST", "أحسنت على محاولتك. لنأخذ استراحة قصيرة الآن، وسنرسل نتيجة هذا التمرين إلى معالجك ليساعدك في الخطوة القادمة."),
            ("TASK_EASIER", "سنجرب الآن التمرين نفسه بشكل أسهل قليلاً."),
            ("TASK_SUCCESS_1", "أحسنت! أنهيت التمرين."),
            ("TASK_SUCCESS_2", "ممتاز، عمل رائع!"),
            ("TASK_SUCCESS_3", "رائع، أحسنت صنعاً!"),
            ("TASK_FAILED_NEXT", "لا بأس، سننتقل إلى التمرين التالي، وسيرى معالجك هذه النتيجة."),

            // Results scene (04_Results)
            ("RES_WELCOME", "انتهت جلستنا اليوم، شكراً لك على مجهودك."),
            ("RES_ALL_DONE", "أنهيت كل التمارين، عمل رائع!"),
            ("RES_SOME_DONE", "أنهيت جزءاً جيداً من التمارين، وكل محاولة تقوّي ذراعك."),
            ("RES_STOPPED", "توقفنا مبكراً لترتاح، وهذا هو الصواب."),
            ("RES_REVIEW", "بعض التمارين سيراجعها معالجك معك ليختار لك المستوى المناسب."),
            ("RES_BUTTONS", "يمكنك فتح التقرير الكامل، أو إرساله إلى أخصائيك من الأزرار أمامك."),
            ("RES_REPORT_OPEN", "هذا تقريرك الكامل، وفيه نتيجة كل تمرين."),
            ("RES_EXPORTED", "حفظت تقريرك كملف إكسل في مجلد التنزيلات، ويمكن للأخصائي فتحه على جهازه."),
            ("RES_SENT","حفظت تقريرك وأرسلته لأخصائيك، وسيراجعه معك في الجلسة القادمة."),
            ("RES_MOTION", "هذه حركة يدك في أفضل محاولة لكل تمرين. اضغط أعد الحركة لتشاهدها من جديد."),

            // Red stop button (any scene)
            // NoorCoach (AI): fixed safety / fallback lines
            ("AI_PAIN_STOP", "توقفنا الآن لراحتك، لا تكمل التمرين. أخبر معالجك بمكان الألم."),
            ("AI_ASK_DOCTOR", "لا أستطيع أن أنصحك في الأدوية أو العلاج، اسأل طبيبك من فضلك."),
            ("AI_NOT_HEARD", "لم أفهمك جيداً الآن، لنكمل التمرين معاً بهدوء."),
            ("SESSION_STOPPED","لا بأس أبداً، أوقفنا الجلسة الآن. خذ نفساً هادئاً وارتح، وسأخبر معالجك بذلك."),
        };

        /// <summary>Earlier default texts that may be updated automatically.</summary>
        static readonly System.Collections.Generic.Dictionary<string, string> k_OldDefaults =
            new System.Collections.Generic.Dictionary<string, string>
            {
                { "LR_EXPLAIN", "سنبدأ بأربع حركات بسيطة لأتعرّف على حركة ذراعك. تحرّك ببطء وبراحة، ولا تجهد نفسك." },
                { "LR_M1_INTRO", "الحركة الأولى: ارفع ذراعك أمامك نحو النجمة إلى أعلى ما تستطيع براحة، ثم اثبت قليلاً." },
                { "LR_M2_INTRO", "الحركة الثانية: ارفع ذراعك إلى الجانب نحو النجمة، ثم اثبت قليلاً." },
                { "LR_M3_INTRO", "الحركة الثالثة: مدّ يدك إلى الأمام نحو النجمة أبعد ما تستطيع، وظهرك ثابت على الكرسي." },
                { "LR_M4_INTRO", "الحركة الرابعة: مدّ يدك أمامك واقلب كفّك للأعلى، واثبت قليلاً." },
                { "LR_M4_DOWN", "والآن اقلب كفّك للأسفل، واثبت قليلاً." },
                { "B3_OPEN_DOOR", "انفتح القفل! الآن اسحب مقبض الباب نحوك." },
                { "K3_INTRO", "اعصر البرتقالة فوق الكأس، وأبقِ قبضتك في المنطقة الخضراء خمس ثوانٍ." },
                { "K4_INTRO", "لنزيّن الكعكة: مرّر إصبعك على خط الكريمة من أوله إلى آخره." },
                { "B3_SHIRT_LEAN", "مِلتَ بجسمك بدل رفع الذراع. لا بأس، نبدأ المجموعة من جديد وظهرك على الكرسي." },
                { "B3_SHIRT_DROP", "سقط القميص. لا بأس، نبدأ المجموعة من جديد، علّقه على العمود قبل أن تفلته." },
                { "B1_INTRO", "لنرتّب أدوية اليوم. اقرص الحبة بإصبعيك ثانية كاملة، وضعها في علبة اليوم المضيئة." },
                { "LR_ASK_HAND", "أي يد سنتمرن بها اليوم؟ وجّه الشعاع إلى الزر واضغط." },
            };

        /// <summary>Loads the library, creating it and adding missing default lines; links voice files.</summary>
        public static NoorLineLibrary GetOrCreateLibrary()
        {
            EnsureFolder(Path.GetDirectoryName(LibraryPath).Replace('\\', '/'));
            EnsureFolder(NoorLineLibrary.VoiceFolder);

            var lib = AssetDatabase.LoadAssetAtPath<NoorLineLibrary>(LibraryPath);
            bool changed = false;
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<NoorLineLibrary>();
                AssetDatabase.CreateAsset(lib, LibraryPath);
                changed = true;
            }

            foreach (var d in k_Defaults)
            {
                var existing = lib.Find(d.id);
                if (existing != null)
                {
                    // Replace only an old default text we wrote ourselves; never a text edited by the team.
                    if (k_OldDefaults.TryGetValue(d.id, out var old) && existing.text == old)
                    {
                        existing.text = d.text;
                        changed = true;
                    }
                    continue;
                }
                lib.lines.Add(new NoorLine { id = d.id, text = d.text });
                changed = true;
            }

            if (LinkVoices(lib) > 0) changed = true;

            if (changed)
            {
                EditorUtility.SetDirty(lib);
                AssetDatabase.SaveAssets();
            }
            return lib;
        }

        [MenuItem("ReHand/Create or Update Noor Lines", priority = 20)]
        static void CreateOrUpdateMenu()
        {
            var lib = GetOrCreateLibrary();
            Selection.activeObject = lib;
            EditorGUIUtility.PingObject(lib);
            Debug.Log($"[ReHand] Noor lines: {lib.lines.Count} in {LibraryPath}");
        }

        [MenuItem("ReHand/Link Noor Voice Files", priority = 21)]
        static void LinkVoicesMenu()
        {
            var lib = GetOrCreateLibrary();
            int withVoice = 0;
            foreach (var line in lib.lines)
                if (line.voice != null) withVoice++;
            Selection.activeObject = lib;
            Debug.Log($"[ReHand] Noor voices linked: {withVoice}/{lib.lines.Count}. " +
                      $"Put files named <ID>.wav in {NoorLineLibrary.VoiceFolder} (lines without a file are shown as text only).");
        }

        /// <summary>Links &lt;ID&gt;.wav/.ogg/.mp3 from the voice folder. Returns how many lines changed.</summary>
        static int LinkVoices(NoorLineLibrary lib)
        {
            int changed = 0;
            foreach (var line in lib.lines)
            {
                if (string.IsNullOrEmpty(line.id)) continue;
                foreach (var ext in k_AudioExtensions)
                {
                    var clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{NoorLineLibrary.VoiceFolder}/{line.id}.{ext}");
                    if (clip == null) continue;
                    if (line.voice != clip)
                    {
                        line.voice = clip;
                        changed++;
                    }
                    break;
                }
            }
            return changed;
        }

        // ---------- XR Device Simulator ----------

        const string SimulatorSettingsPath = "Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset";

        [MenuItem("ReHand/Enable XR Device Simulator", priority = 40)]
        static void EnableSimulator()
        {
            var settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(SimulatorSettingsPath);
            if (settings == null)
            {
                EditorUtility.DisplayDialog("ReHand",
                    "XR Device Simulator settings not found.\nOpen Project Settings > XR Plug-in Management > XR Interaction Toolkit once, then try again.", "OK");
                return;
            }

            GameObject prefab = null;
            foreach (var guid in AssetDatabase.FindAssets("XR Device Simulator t:Prefab"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == "XR Device Simulator")
                {
                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    break;
                }
            }

            var so = new SerializedObject(settings);
            SetBool(so, "m_AutomaticallyInstantiateSimulatorPrefab", true);
            SetBool(so, "m_AutomaticallyInstantiateInEditorOnly", true);
            SetBool(so, "m_UseClassic", true);
            var p = so.FindProperty("m_SimulatorPrefab");
            if (p != null && prefab != null) p.objectReferenceValue = prefab;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();

            if (prefab == null)
                Debug.LogWarning("[ReHand] Simulator enabled, but the 'XR Device Simulator' prefab was not found. Import it from Package Manager > XR Interaction Toolkit > Samples.");
            else
                Debug.Log("[ReHand] XR Device Simulator enabled for Play Mode in the Editor (not in builds).");
        }

        static void SetBool(SerializedObject so, string name, bool value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.boolValue = value;
            else Debug.LogWarning($"[ReHand] Simulator setting '{name}' not found (XRI version changed?).");
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
