using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using ReHand.UI;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace ReHand.EditorTools
{
    /// <summary>
    /// Makes Noor's voice files on this Mac for lines that need a new recording.
    ///   ReHand > Noor Voices > Check Voice Tools        writes what is available to Builds/noor_voice_status.txt
    ///   ReHand > Noor Voices > Generate B1 Voices        B1_INTRO, B1_DAY_0..6, B1_DAY_DONE
    /// Uses edge-tts (same voice style as the existing mp3 files: 24 kHz mono) when it is installed.
    /// Files go to Assets/_ReHand/Audio/Noor/&lt;ID&gt;.mp3 and are linked to NoorLines automatically.
    /// </summary>
    public static class NoorVoiceGenerator
    {
        const string Voice = "ar-SA-ZariyahNeural";
        const string StatusFile = "Builds/noor_voice_status.txt";
        static readonly string[] k_B1Ids =
            { "B1_INTRO", "B1_DAY_0", "B1_DAY_1", "B1_DAY_2", "B1_DAY_3", "B1_DAY_4", "B1_DAY_5", "B1_DAY_6", "B1_DAY_DONE", "B1_PILL_BACK" };

        [MenuItem("ReHand/Noor Voices/Check Voice Tools", priority = 22)]
        public static void Check()
        {
            var sb = new StringBuilder();
            sb.AppendLine("edge-tts: " + (FindEdgeTts() ?? "NOT FOUND"));
            var (code, outp) = Run("/bin/zsh", "-lc \"python3 --version; pip3 --version; which brew pipx\"", 20);
            sb.AppendLine("python: " + outp.Trim());
            (code, outp) = Run("/usr/bin/say", "-v ?", 20);
            sb.AppendLine("say Arabic voices:");
            foreach (var l in outp.Split('\n')) if (l.Contains("ar_")) sb.AppendLine("  " + l.Trim());
            (code, outp) = Run("/bin/zsh", "-lc \"curl -s -o /dev/null -w '%{http_code}' https://speech.platform.bing.com\"", 20);
            sb.AppendLine("internet (speech service): " + outp.Trim());
            WriteStatus(sb.ToString());
        }

        [MenuItem("ReHand/Noor Voices/Install edge-tts (once)", priority = 22)]
        public static void Install()
        {
            var (code, outp) = Run("/bin/zsh",
                "-lc \"python3 -m venv ~/.noor-tts && ~/.noor-tts/bin/pip install --quiet --upgrade edge-tts && ~/.noor-tts/bin/edge-tts --version\"", 300);
            WriteStatus((code == 0 ? "INSTALLED edge-tts in ~/.noor-tts\n" : "INSTALL FAILED " + code + "\n") + outp);
        }

        [MenuItem("ReHand/Noor Voices/Generate B1 Voices (3-day pills)", priority = 23)]
        public static void GenerateB1() => Generate(k_B1Ids);

        [MenuItem("ReHand/Noor Voices/Generate B3 Shirt Voices", priority = 26)]
        public static void GenerateShirts() => Generate(new[] { "B3_SHIRTS_INTRO", "B3_SHIRT_NEXT", "B3_SHIRT_LEAN", "B3_SHIRT_DROP" });

        [MenuItem("ReHand/Noor Voices/Generate Kitchen K3-K4 Voices", priority = 25)]
        public static void GenerateKitchen() => Generate(new[] { "K3_INTRO", "K3_SQUEEZE_NOW", "K3_TOO_HARD", "K3_TOO_SOFT", "K4_INTRO", "K4_OFF_LINE" });

        [MenuItem("ReHand/Noor Voices/Generate B3 Door Voices (target zone)", priority = 24)]
        public static void GenerateB3() => Generate(new[] { "B3_OPEN_DOOR", "B3_DOOR_HOLD", "B3_DOOR_BACK", "B3_DOOR_MORE", "B3_DOOR_AGAIN" });

        static void Generate(IEnumerable<string> ids)
        {
            var lib = NoorLinesSetup.GetOrCreateLibrary();
            string edge = FindEdgeTts();
            var sb = new StringBuilder();
            if (edge == null)
            {
                WriteStatus("FAILED: edge-tts not found. Install it once in Terminal: pip3 install --user edge-tts");
                return;
            }
            sb.AppendLine("Using: " + edge + "  voice " + Voice);
            Directory.CreateDirectory(NoorLineLibrary.VoiceFolder);
            int ok = 0, total = 0;
            foreach (var id in ids)
            {
                total++;
                var line = lib.Find(id);
                if (line == null || string.IsNullOrWhiteSpace(line.text)) { sb.AppendLine($"{id}: no line text"); continue; }
                string outPath = Path.GetFullPath($"{NoorLineLibrary.VoiceFolder}/{id}.mp3");
                string textFile = Path.Combine(Path.GetTempPath(), $"noor_{id}.txt");
                File.WriteAllText(textFile, line.text, new UTF8Encoding(false));
                var (code, outp) = Run("/bin/zsh", $"-lc \"{edge} --voice {Voice} --file '{textFile}' --write-media '{outPath}'\"", 90);
                bool good = code == 0 && File.Exists(outPath) && new FileInfo(outPath).Length > 1000;
                if (good) ok++;
                sb.AppendLine($"{id}: {(good ? "ok" : "FAILED " + code + " " + outp.Trim())}");
            }
            AssetDatabase.Refresh();
            NoorLinesSetup.GetOrCreateLibrary(); // links the new files
            sb.Insert(0, $"Result: {ok}/{total} voices made\n");
            WriteStatus(sb.ToString());
        }

        static string FindEdgeTts()
        {
            string venv = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Personal), ".noor-tts/bin/edge-tts");
            if (File.Exists(venv)) return venv;
            var (code, outp) = Run("/bin/zsh", "-lc \"command -v edge-tts\"", 20);
            string p = outp.Trim().Split('\n')[0].Trim();
            if (code == 0 && p.Length > 0 && p.Contains("edge-tts")) return p;
            (code, outp) = Run("/bin/zsh", "-lc \"python3 -c 'import edge_tts' && echo yes\"", 20);
            return outp.Contains("yes") ? "python3 -m edge_tts" : null;
        }

        static (int, string) Run(string file, string args, int timeoutSeconds)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                using var p = Process.Start(psi);
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                if (!p.WaitForExit(timeoutSeconds * 1000)) { p.Kill(); return (-1, "timeout"); }
                return (p.ExitCode, o);
            }
            catch (System.Exception e) { return (-2, e.Message); }
        }

        static void WriteStatus(string s)
        {
            Directory.CreateDirectory("Builds");
            File.WriteAllText(StatusFile, System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + s);
            Debug.Log("[Noor Voices] " + s);
        }
    }
}
