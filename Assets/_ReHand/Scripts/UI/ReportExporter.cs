using System;
using System.Globalization;
using System.IO;
using System.Text;
using ReHand.Core;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Exports a session as an Excel-ready table with Arabic headings, into a folder people can reach:
    ///   Quest / Android: Download/ReHand  (Files app on the headset, or the "Download" folder over USB)
    ///   Windows (editor / PC build): the user's Downloads\ReHand folder
    ///   anything else, or if that folder can't be written: persistentDataPath/exports
    /// Format: tab-separated UTF-16 text with a BOM and the .csv extension. Excel opens it with the columns
    /// split and the Arabic correct whatever the list separator of the computer is (a plain comma CSV
    /// breaks on Arabic-locale Windows, which uses ';').
    /// The session files that SessionReport writes (JSON + CSV) are not changed.
    /// </summary>
    public static class ReportExporter
    {
        /// <summary>Writes the file. Returns false if nothing could be written.</summary>
        public static bool Export(SessionData d, out string path)
        {
            path = null;
            if (d == null) return false;
            string name = $"ReHand_Report_{Stamp(d)}.csv";
            byte[] bytes = Encoding.Unicode.GetPreamble();
            byte[] body = Encoding.Unicode.GetBytes(BuildTable(d));
            var all = new byte[bytes.Length + body.Length];
            Buffer.BlockCopy(bytes, 0, all, 0, bytes.Length);
            Buffer.BlockCopy(body, 0, all, bytes.Length, body.Length);

            foreach (var folder in Folders())
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    path = Path.Combine(folder, name);
                    File.WriteAllBytes(path, all);
                    Debug.Log($"[ReportExporter] Excel report saved: {path}");
                    return true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[ReportExporter] Could not write to {folder}: {e.Message}");
                }
            }
            path = null;
            return false;
        }

        /// <summary>Folders to try, best first (also used by MotionExporter).</summary>
        internal static string[] Folders()
        {
            string fallback = Path.Combine(Application.persistentDataPath, "exports");
#if UNITY_ANDROID && !UNITY_EDITOR
            return new[] { "/storage/emulated/0/Download/ReHand", fallback };
#else
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(home)
                ? new[] { fallback }
                : new[] { Path.Combine(home, "Downloads", "ReHand"), fallback };
#endif
        }

        static string Stamp(SessionData d)
        {
            if (DateTime.TryParse(d.startedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t))
                return t.ToLocalTime().ToString("yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture);
            return DateTime.Now.ToString("yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture);
        }

        static string BuildTable(SessionData d)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            void Row(params string[] cells) => sb.Append(string.Join("\t", Array.ConvertAll(cells, Clean))).Append("\r\n");

            // Summary block.
            Row("تقرير جلسة ReHand");
            string date = DateTime.TryParse(d.startedAtUtc, inv, DateTimeStyles.RoundtripKind, out var t)
                ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", inv) : d.startedAtUtc;
            Row("التاريخ", date);
            Row("اليد المتدرّبة", d.affectedSide == "Left" ? "اليسرى" : "اليمنى");
            Row("المدة (دقيقة)", d.durationMinutes.ToString("0.0", inv));
            Row("النقاط", d.totalXP.ToString(inv));
            Row("توقفت مبكراً", d.stoppedEarly ? "نعم: " + d.stopReason : "لا");
            if (d.therapistNotes != null)
                foreach (var note in d.therapistNotes) Row("ملاحظة للطبيب", note);
            Row();

            // One row per task.
            Row("الرمز", "المهمة", "الغرفة", "النتيجة", "نجحت في المحاولة", "المحاولات", "المستوى قبل", "المستوى بعد",
                "% من خط الأساس قبل", "% بعد", "خُفّض في الجلسة", "يحتاج مراجعة المعالج", "المدة (ث)", "أفضل القيم", "أسباب الفشل");
            foreach (var r in d.tasks)
            {
                var best = new StringBuilder();
                foreach (var b in r.bestValues)
                {
                    if (best.Length > 0) best.Append("؛ ");
                    best.Append(b.key).Append(" = ").Append(b.value.ToString("0.#", inv));
                    if (!string.IsNullOrEmpty(b.unit)) best.Append(' ').Append(b.unit);
                }
                Row(r.taskId, r.taskName, Room(r.sceneName),
                    r.success ? "نجحت" : "لم تكتمل",
                    r.successOnAttempt > 0 ? r.successOnAttempt.ToString(inv) : "-",
                    r.attemptsUsed.ToString(inv),
                    r.levelBefore.ToString(inv), r.levelAfter.ToString(inv),
                    r.levelPercentBefore.ToString("0", inv), r.levelPercentAfter.ToString("0", inv),
                    r.loweredInSession ? "نعم" : "لا",
                    r.needsTherapistReview ? "نعم" : "لا",
                    r.durationSeconds.ToString("0", inv),
                    best.ToString(),
                    string.Join(" | ", r.failReasons));
            }
            return sb.ToString();
        }

        static string Room(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return "";
            if (scene.Contains("LivingRoom")) return "الصالة";
            if (scene.Contains("Kitchen")) return "المطبخ";
            if (scene.Contains("Garden")) return "الحديقة";
            if (scene.Contains("Bedroom")) return "غرفة النوم";
            return scene;
        }

        static string Clean(string s) => string.IsNullOrEmpty(s) ? "" : s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
