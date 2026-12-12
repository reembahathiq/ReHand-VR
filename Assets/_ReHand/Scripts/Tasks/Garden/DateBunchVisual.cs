using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Realistic look for one grabbable date bunch (G2): the cut end of the main stalk, a fan of thin yellow
    /// strands (shamarikh) hanging from it, and glossy dates along every strand, each on a tiny stem with a
    /// small cap. Ripeness per bunch: yellow (khalal), half-brown (rutab) or dark brown (tamr); each date
    /// is a bit different. Fills the blockout bunch volume (about 0.13 m wide, 0.21 m high above the pivot).
    /// Put it on the DateBunch object and turn the renderers of its old Body and Stalk off (keep the collider).
    /// Visual only. Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class DateBunchVisual : MonoBehaviour
    {
        public enum Ripeness { Khalal, Rutab, Tamr }

        [SerializeField] Ripeness ripeness = Ripeness.Rutab;
        [Tooltip("Top of the bunch (where the cut stalk ends), metres above the pivot.")]
        [SerializeField] float top = 0.21f;
        [SerializeField, Range(5, 14)] int strands = 10;
        [SerializeField] Vector2Int datesPerStrand = new Vector2Int(3, 5);
        [SerializeField] float dateLength = 0.034f;
        [SerializeField] float dateRadius = 0.0115f;
        [SerializeField] int seed = 1;
        [Tooltip("Templates: dates (glossy), stalk (yellow).")]
        [SerializeField] Material dateTemplate;
        [SerializeField] Material stalkTemplate;

        const string DatesName = "BunchDates", StalkName = "BunchStalks";
        GameObject m_Dates, m_Stalks;
        Mesh m_DateMesh, m_StalkMesh;
        Material m_DateMat, m_StalkMat;
        Texture2D m_Tex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Dates, m_Stalks, m_DateMesh, m_StalkMesh, m_DateMat, m_StalkMat, m_Tex })
                GardenMeshBuilder.Kill(o);
            m_Dates = m_Stalks = null;
            m_Highlight = false;
        }

        void OnValidate() => m_Dirty = true;

        void Update()
        {
            if (!m_Dirty) return;
            m_Dirty = false;
            OnDisable();
            Build();
        }

        void Build()
        {
            if (m_Dates != null) return;
            foreach (var n in new[] { DatesName, StalkName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }

            m_Tex = MakeDateTexture();
            m_DateMat = GardenMeshBuilder.MakeMaterial(dateTemplate, m_Tex, Color.white, 0.62f, "Dates");
            m_StalkMat = GardenMeshBuilder.MakeMaterial(stalkTemplate, null, new Color(0.86f, 0.62f, 0.22f), 0.2f, "DateStalks");
            m_Dates = GardenMeshBuilder.MakeChild(transform, DatesName, out m_DateMesh, m_DateMat);
            m_Stalks = GardenMeshBuilder.MakeChild(transform, StalkName, out m_StalkMesh, m_StalkMat);
            Vector3 ls = transform.lossyScale;
            m_Dates.transform.localScale = m_Stalks.transform.localScale =
                new Vector3(1f / Safe(ls.x), 1f / Safe(ls.y), 1f / Safe(ls.z));

            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            var d = new GardenMeshBuilder();
            var s = new GardenMeshBuilder();

            // Cut end of the main stalk (arjoon), a little flattened at the cut.
            Vector3 knot = new Vector3(0f, top - 0.07f, 0f);
            s.TurnedRod(new Vector3(0f, top, 0f), knot,
                new[] { new Vector2(0f, 0.009f), new Vector2(0.7f, 0.008f), new Vector2(1f, 0.010f) }, 8);

            for (int i = 0; i < strands; i++)
            {
                // Strands leave the knot all around, arch outward and hang down.
                float yaw = (i + R() * 0.6f) / strands * Mathf.PI * 2f;
                Vector3 outDir = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
                float len = Mathf.Lerp(0.12f, 0.17f, R());
                float spread = Mathf.Lerp(0.03f, 0.055f, R());
                Vector3 p0 = knot + outDir * 0.006f + Vector3.up * (R() * 0.02f);
                Vector3 p1 = p0 + outDir * spread * 0.8f - Vector3.up * len * 0.25f;   // arch out
                Vector3 p2 = p0 + outDir * spread - Vector3.up * len;                    // hang down
                Vector3 Curve(float t) => (1 - t) * (1 - t) * p0 + 2 * (1 - t) * t * p1 + t * t * p2;

                const int segs = 4;
                for (int k = 0; k < segs; k++)
                    s.TurnedRod(Curve(k / (float)segs), Curve((k + 1f) / segs),
                        new[] { new Vector2(0f, 0.0028f), new Vector2(1f, 0.0024f) }, 4);

                int n = Mathf.Clamp(rng.Next(datesPerStrand.x, datesPerStrand.y + 1), 1, 8);
                for (int k = 0; k < n; k++)
                {
                    float t = Mathf.Lerp(0.3f, 1f, n == 1 ? 1f : k / (n - 1f));
                    Vector3 at = Curve(t);
                    // Each date hangs from a short stem, pointing down and a little outward.
                    float side = (k % 2 == 0 ? 1f : -1f);
                    Vector3 sideDir = Vector3.Cross(Vector3.up, outDir) * side;
                    Vector3 hang = (Vector3.down * 1f + outDir * 0.35f + sideDir * 0.45f +
                                    new Vector3(R() - 0.5f, 0f, R() - 0.5f) * 0.3f).normalized;
                    Vector3 stemEnd = at + hang * 0.006f;
                    float sc = Mathf.Lerp(0.88f, 1.1f, R());
                    AddDate(d, s, stemEnd, hang, dateLength * sc, dateRadius * sc, Colour(R()));
                }
            }
            d.ToMesh(m_DateMesh);
            s.ToMesh(m_StalkMesh);
        }

        /// <summary>Texture column for this date (ripeness of the bunch, with a little variety).</summary>
        float Colour(float r)
        {
            // Columns: 0 khalal yellow, 1 khalal red-yellow, 2 rutab, 3 rutab (more ripe), 4 tamr, 5 tamr dark.
            int col;
            switch (ripeness)
            {
                case Ripeness.Khalal: col = r < 0.75f ? 0 : (r < 0.92f ? 1 : 2); break;
                case Ripeness.Rutab: col = r < 0.15f ? 0 : (r < 0.6f ? 2 : (r < 0.92f ? 3 : 4)); break;
                default: col = r < 0.1f ? 3 : (r < 0.6f ? 4 : 5); break;
            }
            return (col + 0.5f) / 6f;
        }

        /// <summary>Oval date (lathe) hanging along 'axis' from 'p', with a small cap (calyx) at the stem.</summary>
        static void AddDate(GardenMeshBuilder d, GardenMeshBuilder s, Vector3 p, Vector3 axis, float len, float r, float u)
        {
            // Cap: a flat little cup on the stem side.
            s.TurnedRod(p - axis * 0.004f, p + axis * 0.003f,
                new[] { new Vector2(0f, 0.0022f), new Vector2(0.6f, 0.0045f), new Vector2(1f, 0.0055f) }, 6);

            // Profile from the top (stem) to the bottom tip: wider just above the middle, rounded ends.
            var prof = new[]
            {
                new Vector2(0f, 0f), new Vector2(r * 0.55f, len * 0.04f), new Vector2(r * 0.88f, len * 0.16f),
                new Vector2(r, len * 0.38f), new Vector2(r * 0.96f, len * 0.62f), new Vector2(r * 0.78f, len * 0.84f),
                new Vector2(r * 0.42f, len * 0.97f), new Vector2(0f, len)
            };
            // Lathe builds along +Y: turn it so +Y = down the hang axis, walking from the stem outward.
            // Reverse the profile order so the faces still point outward after flipping the axis.
            System.Array.Reverse(prof);
            for (int i = 0; i < prof.Length; i++) prof[i].y = len - prof[i].y;
            int start = d.V.Count;
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, -axis);
            Vector3 tip = p + axis * len;
            d.Lathe(prof, 8, tip, rot);
            // uv: u = colour column, v = 0 at the bottom tip → 1 at the stem.
            for (int k = start; k < d.V.Count; k++)
                d.UV[k] = new Vector2(u, Mathf.Clamp01(Vector3.Dot(d.V[k] - tip, -axis) / len));
        }

        bool m_Highlight;

        /// <summary>Brighten the dates while the (affected) hand is close enough to grab the bunch.</summary>
        public void SetHighlight(bool on)
        {
            if (on == m_Highlight || m_DateMat == null) return;
            m_Highlight = on;
            var c = on ? new Color(1.45f, 1.38f, 1.15f) : Color.white;
            if (m_DateMat.HasProperty("_BaseColor")) m_DateMat.SetColor("_BaseColor", c);
            if (m_StalkMat != null && m_StalkMat.HasProperty("_BaseColor"))
                m_StalkMat.SetColor("_BaseColor", on ? new Color(1f, 0.85f, 0.4f) : new Color(0.86f, 0.62f, 0.22f));
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>
        /// 6 colour columns (see Colour), v = bottom tip (0) → stem (1).
        /// Rutab: dark soft brown from the tip, a sharp-ish line, yellow-amber near the stem.
        /// </summary>
        static Texture2D MakeDateTexture()
        {
            const int w = 6, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "DateTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave
            };
            var yellow = new Color(0.93f, 0.72f, 0.16f);
            var redYellow = new Color(0.86f, 0.42f, 0.12f);
            var amber = new Color(0.80f, 0.52f, 0.16f);
            var brown = new Color(0.40f, 0.20f, 0.08f);
            var dark = new Color(0.24f, 0.11f, 0.05f);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = y / (h - 1f);
                Color[] col =
                {
                    Color.Lerp(yellow * 0.92f, yellow, v),
                    Color.Lerp(redYellow * 0.85f, Color.Lerp(redYellow, yellow, 0.3f), v),
                    Color.Lerp(brown, amber, Mathf.SmoothStep(0.45f, 0.6f, v)),          // half ripe
                    Color.Lerp(brown, amber * 0.9f, Mathf.SmoothStep(0.72f, 0.86f, v)),    // mostly ripe
                    Color.Lerp(dark, brown, v * 0.6f),
                    Color.Lerp(dark * 0.85f, dark * 1.15f, v)
                };
                for (int x = 0; x < w; x++)
                {
                    var c = col[x];
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }
    }
}
