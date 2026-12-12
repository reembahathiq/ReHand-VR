using System.Collections.Generic;
using System.Text;

namespace ReHand.UI
{
    /// <summary>
    /// Minimal Arabic shaping for TextMeshPro (no third-party package).
    /// 1. Joins letters: each letter is replaced by its isolated / final / initial / medial
    ///    presentation form (U+FE70–U+FEFF, plus a few Persian letters U+FB50–U+FBFF), lam-alef ligatures.
    /// 2. Keeps LOGICAL order. TMP's "isRightToLeftText" then lays the glyphs out right-to-left,
    ///    which keeps word-wrapping correct on multi-line text.
    /// 3. Runs of numbers / Latin are pre-reversed so they still read left-to-right, and brackets
    ///    outside those runs are mirrored.
    /// Pure C# (no UnityEngine) so it can be unit-tested. Used by ArabicText.
    /// The font must contain the presentation forms (Noto Sans/Naskh Arabic do).
    /// </summary>
    public static class ArabicShaper
    {
        // forms: isolated, final, initial, medial (0 = form does not exist)
        static readonly Dictionary<char, char[]> k_Forms = new Dictionary<char, char[]>
        {
            { 'ء', new[] { 'ﺀ', '\0', '\0', '\0' } },         // ء (never joins)
            { 'آ', new[] { 'ﺁ', 'ﺂ', '\0', '\0' } },     // آ
            { 'أ', new[] { 'ﺃ', 'ﺄ', '\0', '\0' } },     // أ
            { 'ؤ', new[] { 'ﺅ', 'ﺆ', '\0', '\0' } },     // ؤ
            { 'إ', new[] { 'ﺇ', 'ﺈ', '\0', '\0' } },     // إ
            { 'ئ', new[] { 'ﺉ', 'ﺊ', 'ﺋ', 'ﺌ' } }, // ئ
            { 'ا', new[] { 'ﺍ', 'ﺎ', '\0', '\0' } },     // ا
            { 'ب', new[] { 'ﺏ', 'ﺐ', 'ﺑ', 'ﺒ' } }, // ب
            { 'ة', new[] { 'ﺓ', 'ﺔ', '\0', '\0' } },     // ة
            { 'ت', new[] { 'ﺕ', 'ﺖ', 'ﺗ', 'ﺘ' } }, // ت
            { 'ث', new[] { 'ﺙ', 'ﺚ', 'ﺛ', 'ﺜ' } }, // ث
            { 'ج', new[] { 'ﺝ', 'ﺞ', 'ﺟ', 'ﺠ' } }, // ج
            { 'ح', new[] { 'ﺡ', 'ﺢ', 'ﺣ', 'ﺤ' } }, // ح
            { 'خ', new[] { 'ﺥ', 'ﺦ', 'ﺧ', 'ﺨ' } }, // خ
            { 'د', new[] { 'ﺩ', 'ﺪ', '\0', '\0' } },     // د
            { 'ذ', new[] { 'ﺫ', 'ﺬ', '\0', '\0' } },     // ذ
            { 'ر', new[] { 'ﺭ', 'ﺮ', '\0', '\0' } },     // ر
            { 'ز', new[] { 'ﺯ', 'ﺰ', '\0', '\0' } },     // ز
            { 'س', new[] { 'ﺱ', 'ﺲ', 'ﺳ', 'ﺴ' } }, // س
            { 'ش', new[] { 'ﺵ', 'ﺶ', 'ﺷ', 'ﺸ' } }, // ش
            { 'ص', new[] { 'ﺹ', 'ﺺ', 'ﺻ', 'ﺼ' } }, // ص
            { 'ض', new[] { 'ﺽ', 'ﺾ', 'ﺿ', 'ﻀ' } }, // ض
            { 'ط', new[] { 'ﻁ', 'ﻂ', 'ﻃ', 'ﻄ' } }, // ط
            { 'ظ', new[] { 'ﻅ', 'ﻆ', 'ﻇ', 'ﻈ' } }, // ظ
            { 'ع', new[] { 'ﻉ', 'ﻊ', 'ﻋ', 'ﻌ' } }, // ع
            { 'غ', new[] { 'ﻍ', 'ﻎ', 'ﻏ', 'ﻐ' } }, // غ
            { 'ف', new[] { 'ﻑ', 'ﻒ', 'ﻓ', 'ﻔ' } }, // ف
            { 'ق', new[] { 'ﻕ', 'ﻖ', 'ﻗ', 'ﻘ' } }, // ق
            { 'ك', new[] { 'ﻙ', 'ﻚ', 'ﻛ', 'ﻜ' } }, // ك
            { 'ل', new[] { 'ﻝ', 'ﻞ', 'ﻟ', 'ﻠ' } }, // ل
            { 'م', new[] { 'ﻡ', 'ﻢ', 'ﻣ', 'ﻤ' } }, // م
            { 'ن', new[] { 'ﻥ', 'ﻦ', 'ﻧ', 'ﻨ' } }, // ن
            { 'ه', new[] { 'ﻩ', 'ﻪ', 'ﻫ', 'ﻬ' } }, // ه
            { 'و', new[] { 'ﻭ', 'ﻮ', '\0', '\0' } },     // و
            { 'ى', new[] { 'ﻯ', 'ﻰ', '\0', '\0' } },     // ى
            { 'ي', new[] { 'ﻱ', 'ﻲ', 'ﻳ', 'ﻴ' } }, // ي
            // Persian letters (sometimes typed on Arabic keyboards)
            { 'پ', new[] { 'ﭖ', 'ﭗ', 'ﭘ', 'ﭙ' } }, // پ
            { 'چ', new[] { 'ﭺ', 'ﭻ', 'ﭼ', 'ﭽ' } }, // چ
            { 'ژ', new[] { 'ﮊ', 'ﮋ', '\0', '\0' } },     // ژ
            { 'ک', new[] { 'ﮎ', 'ﮏ', 'ﮐ', 'ﮑ' } }, // ک
            { 'گ', new[] { 'ﮒ', 'ﮓ', 'ﮔ', 'ﮕ' } }, // گ
            { 'ی', new[] { 'ﯼ', 'ﯽ', 'ﯾ', 'ﯿ' } }, // ی
        };

        const char Tatweel = 'ـ';
        const char Lam = 'ل';

        /// <summary>True if the text has Arabic letters that still need shaping.</summary>
        public static bool NeedsShaping(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
                if (k_Forms.ContainsKey(c)) return true;
            return false;
        }

        /// <summary>True if the text contains any right-to-left character (shaped or not).</summary>
        public static bool ContainsRtl(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
                if (IsRtl(c)) return true;
            return false;
        }

        /// <summary>Shapes letters and prepares the text for TMP's right-to-left layout.</summary>
        public static string Shape(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string joined = JoinLetters(text);
            return FixLtrRuns(joined);
        }

        // ---------- 1. Letter joining ----------

        static string JoinLetters(string s)
        {
            var sb = new StringBuilder(s.Length);
            int n = s.Length;

            for (int i = 0; i < n; i++)
            {
                char c = s[i];
                if (!k_Forms.TryGetValue(c, out var forms))
                {
                    sb.Append(c);
                    continue;
                }

                int prev = PrevBase(s, i);
                bool joinsPrev = prev >= 0 && JoinsToNext(s[prev]) && forms[1] != '\0';

                // Lam + alef → ligature (only directly following, optional harakat between are dropped).
                if (c == Lam)
                {
                    int next = NextBase(s, i);
                    char lig = next >= 0 ? LamAlef(s[next], joinsPrev) : '\0';
                    if (lig != '\0')
                    {
                        sb.Append(lig);
                        i = next;
                        continue;
                    }
                }

                int nxt = NextBase(s, i);
                bool joinsNext = nxt >= 0 && forms[2] != '\0' && JoinsToPrev(s[nxt]);

                char form;
                if (joinsPrev && joinsNext) form = forms[3];
                else if (joinsPrev) form = forms[1];
                else if (joinsNext) form = forms[2];
                else form = forms[0];

                sb.Append(form != '\0' ? form : forms[0]);
            }
            return sb.ToString();
        }

        static char LamAlef(char alef, bool final)
        {
            switch (alef)
            {
                case 'آ': return final ? 'ﻶ' : 'ﻵ';
                case 'أ': return final ? 'ﻸ' : 'ﻷ';
                case 'إ': return final ? 'ﻺ' : 'ﻹ';
                case 'ا': return final ? 'ﻼ' : 'ﻻ';
                default: return '\0';
            }
        }

        /// <summary>Can this character connect to the letter after it?</summary>
        static bool JoinsToNext(char c)
        {
            if (c == Tatweel) return true;
            return k_Forms.TryGetValue(c, out var f) && f[2] != '\0';
        }

        /// <summary>Can this character connect to the letter before it?</summary>
        static bool JoinsToPrev(char c)
        {
            if (c == Tatweel) return true;
            return k_Forms.TryGetValue(c, out var f) && f[1] != '\0';
        }

        /// <summary>Harakat and other marks do not break joining.</summary>
        static bool IsTransparent(char c)
        {
            return (c >= 'ً' && c <= 'ٟ') || c == 'ٰ' || (c >= 'ۖ' && c <= 'ۭ');
        }

        static int PrevBase(string s, int i)
        {
            for (int j = i - 1; j >= 0; j--)
                if (!IsTransparent(s[j])) return j;
            return -1;
        }

        static int NextBase(string s, int i)
        {
            for (int j = i + 1; j < s.Length; j++)
                if (!IsTransparent(s[j])) return j;
            return -1;
        }

        // ---------- 2. Numbers / Latin inside right-to-left text ----------

        static bool IsRtl(char c)
        {
            return (c >= '֐' && c <= 'ࣿ') || (c >= 'יִ' && c <= '﷿') || (c >= 'ﹰ' && c <= '﻿');
        }

        static bool IsStrongLtr(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
                || (c >= 'À' && c <= 'ɏ') || (c >= '٠' && c <= '٩');
        }

        static bool IsNumberSuffix(char c) => c == '%' || c == '°';

        static char Mirror(char c)
        {
            switch (c)
            {
                case '(': return ')';
                case ')': return '(';
                case '[': return ']';
                case ']': return '[';
                case '{': return '}';
                case '}': return '{';
                case '«': return '»';
                case '»': return '«';
                default: return c;
            }
        }

        /// <summary>
        /// TMP draws every glyph right-to-left, which would show "85" as "58".
        /// Reverse each left-to-right run (digits, Latin, and the neutrals between them) so it reads correctly,
        /// and mirror brackets that belong to the Arabic text. Rich-text tags &lt;...&gt; are left untouched.
        /// </summary>
        static string FixLtrRuns(string s)
        {
            char[] a = s.ToCharArray();
            int n = a.Length;
            int i = 0;

            while (i < n)
            {
                char c = a[i];

                if (c == '<')
                {
                    int close = System.Array.IndexOf(a, '>', i);
                    if (close > i)
                    {
                        i = close + 1;
                        continue;
                    }
                }

                if (!IsStrongLtr(c))
                {
                    a[i] = Mirror(c);
                    i++;
                    continue;
                }

                // Run start (include a sign right before a number).
                int start = i;
                if (start > 0 && (a[start - 1] == '-' || a[start - 1] == '+') && (start < 2 || !IsStrongLtr(a[start - 2])))
                    start--;

                // Run end: last strong LTR char before an RTL char, a new line or a tag.
                int last = i;
                for (int j = i + 1; j < n; j++)
                {
                    char d = a[j];
                    if (d == '\n' || d == '<' || IsRtl(d)) break;
                    if (IsStrongLtr(d)) last = j;
                }
                while (last + 1 < n && IsNumberSuffix(a[last + 1])) last++;

                System.Array.Reverse(a, start, last - start + 1);
                i = last + 1;
            }
            return new string(a);
        }
    }
}
