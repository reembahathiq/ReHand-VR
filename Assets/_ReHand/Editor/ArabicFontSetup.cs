using System.Linq;
using ReHand.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace ReHand.EditorTools
{
    /// <summary>
    /// Arabic text support for TextMeshPro.
    /// - ReHand > Setup Arabic Font: makes a DYNAMIC TMP Font Asset from the .ttf/.otf in
    ///   Assets/_ReHand/Art/Fonts and adds it to the global fallback list in TMP Settings,
    ///   so every TMP text (any font) finds the Arabic letters.
    /// - ReHand > Add ArabicText To Texts In Open Scene: adds the ArabicText component
    ///   (shaping + right-to-left) to every TMP text in the open scene(s).
    /// </summary>
    public static class ArabicFontSetup
    {
        public const string FontsFolder = "Assets/_ReHand/Art/Fonts";

        // Presentation forms the shaper produces; the font must contain them.
        const string ShapedSample =
            "ﺍﺎﺏﺐﺑﺒﺕﺖﺗﺘﺝﺡﺩﺭﺮﺱﺳ" +
            "ﻉﻋﻌﻑﻕﻙﻝﻟﻠﻡﻣﻤﻥﻧﻩﻫﻭ" +
            "ﻱﻳﻴﻻﻼﺓﺔ";

        [MenuItem("ReHand/Setup Arabic Font", priority = 20)]
        public static void SetupArabicFont()
        {
            var font = FindFont();
            if (font == null)
            {
                EditorUtility.DisplayDialog("ReHand – Arabic font",
                    "No font file found in " + FontsFolder + ".\n\n" +
                    "Download Noto Sans Arabic (free, SIL Open Font License) from Google Fonts:\n" +
                    "fonts.google.com/noto/specimen/Noto+Sans+Arabic → Get font → Download.\n\n" +
                    "Unzip and copy static/NotoSansArabic-Regular.ttf (and OFL.txt) into " + FontsFolder +
                    ", then run this menu again.", "OK");
                EnsureFolder(FontsFolder);
                return;
            }

            var settings = TMP_Settings.instance;
            if (settings == null)
            {
                EditorUtility.DisplayDialog("ReHand – Arabic font",
                    "TMP Settings not found. Import 'TMP Essential Resources' (Window > TextMeshPro) first.", "OK");
                return;
            }

            var fontAsset = GetOrCreateFontAsset(font);

            // Check that the font has the Arabic presentation forms used by ArabicShaper.
            fontAsset.TryAddCharacters(ShapedSample, out string missing);
            EditorUtility.SetDirty(fontAsset);

            // Global fallback: searched by every TMP text after its own font.
            var so = new SerializedObject(settings);
            var list = so.FindProperty("m_fallbackFontAssets");
            bool present = false;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == fontAsset) present = true;
            if (!present)
            {
                list.InsertArrayElementAtIndex(0);
                list.GetArrayElementAtIndex(0).objectReferenceValue = fontAsset;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            string msg = $"Arabic font ready: {AssetDatabase.GetAssetPath(fontAsset)}\nAdded to TMP Settings > Fallback Font Assets.";
            if (!string.IsNullOrEmpty(missing))
                msg += $"\n\nWARNING: this font lacks {missing.Length} Arabic presentation-form glyphs, so some letters " +
                       "will show as boxes. Use Noto Sans Arabic or Noto Naskh Arabic instead.";
            Debug.Log("[ReHand] " + msg.Replace("\n", " "));
            EditorUtility.DisplayDialog("ReHand – Arabic font", msg, "OK");
        }

        // ---------- Static atlas ----------

        const int StaticPointSize = 56, StaticPadding = 6, StaticAtlasSize = 2048;
        const string FallbackSourcePath = "Assets/_ReHand/Settings/Resources/" + ArabicFontFallbackSource.ResourceName + ".asset";

        /// <summary>Arabic (0600-06FF), presentation forms A (FB50-FDFF) and B (FE70-FEFF), English, digits, symbols.</summary>
        static string StaticCharacters()
        {
            var sb = new System.Text.StringBuilder();
            void Range(int a, int b) { for (int c = a; c <= b; c++) sb.Append((char)c); }
            Range(0x0020, 0x007E);   // English letters, digits, punctuation
            Range(0x00A0, 0x00FF);   // ° × « » etc.
            Range(0x0600, 0x06FF);   // Arabic
            Range(0xFB50, 0xFDFF);   // Arabic presentation forms A
            Range(0xFE70, 0xFEFF);   // Arabic presentation forms B (shaped letters, lam-alef)
            Range(0x2010, 0x2027);   // dashes, quotes, bullet, ellipsis
            sb.Append('‰').Append('←').Append('→').Append('♥').Append('✓').Append('✔');
            return sb.ToString();
        }

        /// <summary>
        /// Turns the Arabic TMP font asset into a STATIC one with a fixed atlas of all Arabic letters, English,
        /// digits and symbols, so it no longer changes (and conflicts in Unity Version Control) on every Play.
        /// Letters still missing go to an in-memory dynamic fallback made at runtime (ArabicFontFallbackSource),
        /// which is never saved. Safe to run again.
        /// </summary>
        [MenuItem("ReHand/Make Arabic Font Static", priority = 22)]
        public static void MakeArabicFontStatic()
        {
            var font = FindFont();
            var fa = font != null ? AssetDatabase.LoadAssetAtPath<TMP_FontAsset>($"{FontsFolder}/{font.name} SDF.asset") : null;
            if (fa == null)
            {
                EditorUtility.DisplayDialog("ReHand – Arabic font", "Run ReHand > Setup Arabic Font first.", "OK");
                return;
            }

            // 1. Back to dynamic, new atlas settings, metrics for the new sampling size.
            fa.atlasPopulationMode = AtlasPopulationMode.Dynamic;
            var so = new SerializedObject(fa);
            so.FindProperty("m_AtlasWidth").intValue = StaticAtlasSize;
            so.FindProperty("m_AtlasHeight").intValue = StaticAtlasSize;
            so.FindProperty("m_AtlasPadding").intValue = StaticPadding;
            so.ApplyModifiedPropertiesWithoutUndo();
            FontEngine.InitializeFontEngine();
            if (FontEngine.LoadFontFace(font, StaticPointSize) == FontEngineError.Success)
                fa.faceInfo = FontEngine.GetFaceInfo();
            var cs = fa.creationSettings;
            cs.pointSize = StaticPointSize;
            cs.padding = StaticPadding;
            cs.atlasWidth = StaticAtlasSize;
            cs.atlasHeight = StaticAtlasSize;
            fa.creationSettings = cs;
            fa.isMultiAtlasTexturesEnabled = true;

            // 2. Fresh atlas with every character we need.
            fa.ClearFontAssetData(true);
            fa.TryAddCharacters(StaticCharacters(), out string missing);
            if (fa.material != null)
            {
                fa.material.SetFloat(ShaderUtilities.ID_GradientScale, StaticPadding + 1);
                fa.material.SetFloat(ShaderUtilities.ID_TextureWidth, StaticAtlasSize);
                fa.material.SetFloat(ShaderUtilities.ID_TextureHeight, StaticAtlasSize);
            }
            for (int i = 0; i < fa.atlasTextures.Length; i++)
            {
                var tex = fa.atlasTextures[i];
                if (tex == null || AssetDatabase.IsSubAsset(tex)) continue;
                tex.name = fa.name + " Atlas " + i;
                AssetDatabase.AddObjectToAsset(tex, fa);
            }

            // 3. Freeze it. Clear Dynamic Data on Build stays on (requested; matters only if it is ever dynamic again).
            fa.atlasPopulationMode = AtlasPopulationMode.Static;
            var so2 = new SerializedObject(fa);
            so2.FindProperty("m_ClearDynamicDataOnBuild").boolValue = true; // internal in TMP: set the field
            so2.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(fa);

            // 4. Source for the runtime-only dynamic fallback.
            EnsureFolder(System.IO.Path.GetDirectoryName(FallbackSourcePath).Replace('\\', '/'));
            var src = AssetDatabase.LoadAssetAtPath<ArabicFontFallbackSource>(FallbackSourcePath);
            if (src == null)
            {
                src = ScriptableObject.CreateInstance<ArabicFontFallbackSource>();
                AssetDatabase.CreateAsset(src, FallbackSourcePath);
            }
            src.staticFont = fa;
            src.sourceFont = font;
            EditorUtility.SetDirty(src);
            AssetDatabase.SaveAssets();

            // Missing = codes the font itself does not have (many in FB50-FDFF are rare ligatures; English is
            // drawn by TMP's default font anyway). They fall back at runtime without changing any file.
            int glyphs = fa.characterTable.Count;
            string msg = $"Static atlas ready: {glyphs} characters in {fa.atlasTextures.Length} atlas texture(s) of " +
                         $"{StaticAtlasSize}×{StaticAtlasSize}.\n{missing?.Length ?? 0} requested codes are not in this font " +
                         "(normal: rare ligatures / Latin). They use the runtime fallback, which is never saved.";
            Debug.Log("[ReHand] " + msg.Replace("\n", " "));
            EditorUtility.DisplayDialog("ReHand – Arabic font", msg, "OK");
        }

        [MenuItem("ReHand/Add ArabicText To Texts In Open Scene", priority = 21)]
        public static void AddArabicTextToScene()
        {
            int added = 0;
            for (int s = 0; s < EditorSceneManager.sceneCount; s++)
            {
                var scene = EditorSceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var tmp in root.GetComponentsInChildren<TMP_Text>(true))
                    {
                        if (tmp.GetComponent<ArabicText>() != null) continue;
                        Undo.AddComponent<ArabicText>(tmp.gameObject);
                        added++;
                    }
                }
                if (added > 0) EditorSceneManager.MarkSceneDirty(scene);
            }
            EditorUtility.DisplayDialog("ReHand", $"ArabicText added to {added} text(s). Save the scene.", "OK");
        }

        /// <summary>True if an Arabic font from Art/Fonts is in the TMP fallback list.</summary>
        public static bool IsArabicFallbackReady()
        {
            var settings = TMP_Settings.instance;
            if (settings == null || TMP_Settings.fallbackFontAssets == null) return false;
            return TMP_Settings.fallbackFontAssets.Any(f => f != null && AssetDatabase.GetAssetPath(f).StartsWith(FontsFolder));
        }

        // ---------- helpers ----------

        static Font FindFont()
        {
            if (!AssetDatabase.IsValidFolder(FontsFolder)) return null;
            var fonts = AssetDatabase.FindAssets("t:Font", new[] { FontsFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .ToList();
            if (fonts.Count == 0) return null;

            // Prefer the Regular weight of an Arabic font.
            string best = fonts.FirstOrDefault(p => p.Contains("Arabic") && p.Contains("Regular"))
                       ?? fonts.FirstOrDefault(p => p.Contains("Regular"))
                       ?? fonts[0];
            return AssetDatabase.LoadAssetAtPath<Font>(best);
        }

        static TMP_FontAsset GetOrCreateFontAsset(Font font)
        {
            string path = $"{FontsFolder}/{font.name} SDF.asset";
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (existing != null) return existing;

            // Dynamic: glyphs are added to the atlas at runtime from the source font when needed.
            var fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024,
                AtlasPopulationMode.Dynamic, true);
            fa.name = font.name + " SDF";
            AssetDatabase.CreateAsset(fa, path);

            // Atlas texture and material must be saved inside the font asset.
            for (int i = 0; i < fa.atlasTextures.Length; i++)
            {
                var tex = fa.atlasTextures[i];
                if (tex == null) continue;
                tex.name = fa.name + " Atlas" + (i > 0 ? " " + i : "");
                AssetDatabase.AddObjectToAsset(tex, fa);
            }
            fa.material.name = fa.name + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);

            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path);
            return fa;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
