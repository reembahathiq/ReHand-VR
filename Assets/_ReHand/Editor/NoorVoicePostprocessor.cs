using ReHand.UI;
using UnityEditor;

namespace ReHand.EditorTools
{
    /// <summary>
    /// When audio files are added or changed in Assets/_ReHand/Audio/Noor, link them to Noor's lines
    /// automatically (same as the menu ReHand > Link Noor Voice Files).
    /// </summary>
    public class NoorVoicePostprocessor : AssetPostprocessor
    {
        static bool s_Pending;

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (s_Pending) return;
            foreach (var path in imported)
            {
                if (!path.StartsWith(NoorLineLibrary.VoiceFolder + "/")) continue;
                s_Pending = true;
                // Run after the import has finished (creating/saving assets inside the import is not allowed).
                EditorApplication.delayCall += () =>
                {
                    s_Pending = false;
                    NoorLinesSetup.GetOrCreateLibrary();
                };
                return;
            }
        }
    }
}
