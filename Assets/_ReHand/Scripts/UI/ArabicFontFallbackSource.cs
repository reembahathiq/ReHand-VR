using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace ReHand.UI
{
    /// <summary>
    /// Arabic font for the build, without version-control conflicts:
    /// - NotoSansArabic-Regular SDF is STATIC (made by ReHand > Make Arabic Font Static): its atlas is fixed and
    ///   never changes while playing, so the asset file no longer changes on every Play;
    /// - letters missing from it go to a DYNAMIC fallback that is created here in memory when the game starts
    ///   and is never saved as a file (nothing to upload, nothing to conflict).
    /// This asset lives in a Resources folder (Settings/Resources/ReHandArabicFont) so the game can find it;
    /// the menu creates it. Nothing to wire.
    /// </summary>
    public class ArabicFontFallbackSource : ScriptableObject
    {
        public const string ResourceName = "ReHandArabicFont";

        [Tooltip("The static Arabic TMP font asset (in the TMP fallback list).")]
        public TMP_FontAsset staticFont;
        [Tooltip("Its .ttf, used to make the in-memory dynamic fallback.")]
        public Font sourceFont;

        static TMP_FontAsset s_Runtime;
        static List<TMP_FontAsset> s_List;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            var src = Resources.Load<ArabicFontFallbackSource>(ResourceName);
            if (src == null || src.staticFont == null || src.sourceFont == null) return;
            if (src.staticFont.atlasPopulationMode != AtlasPopulationMode.Static) return; // a dynamic font needs no help

            if (src.staticFont.fallbackFontAssetTable == null) src.staticFont.fallbackFontAssetTable = new List<TMP_FontAsset>();
            s_List = src.staticFont.fallbackFontAssetTable;
            s_List.RemoveAll(f => f == null);
            s_Runtime = TMP_FontAsset.CreateFontAsset(src.sourceFont, 56, 6, GlyphRenderMode.SDFAA, 512, 512,
                AtlasPopulationMode.Dynamic, true);
            if (s_Runtime == null) return;
            s_Runtime.name = "Arabic fallback (runtime only, not saved)";
            s_List.Add(s_Runtime);
            Application.quitting += Remove; // Editor: also when Play mode ends, so the asset is never saved with it
        }

        static void Remove()
        {
            Application.quitting -= Remove;
            if (s_List != null && s_Runtime != null) s_List.Remove(s_Runtime);
            s_List = null;
            s_Runtime = null;
        }
    }
}
