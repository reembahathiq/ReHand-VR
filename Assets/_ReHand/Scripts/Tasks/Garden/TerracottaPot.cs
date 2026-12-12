using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Detailed terracotta (clay) flower pot built in code: rounded belly with wheel-thrown lines, an incised
    /// groove and a raised band, a painted geometric band (zigzag and dots), a thick rolled rim, a visible
    /// inner wall down to the soil, and a saucer underneath.
    /// Pivot = bottom centre of the saucer, in metres even if the parent is scaled (the scale is undone).
    /// The mesh is generated on enable (edit mode too) and never saved in the scene. Visual only: no colliders
    /// (the task keeps the pot's own collider).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class TerracottaPot : MonoBehaviour
    {
        [Header("Size (metres)")]
        [SerializeField] float height = 0.14f;
        [SerializeField] float topRadius = 0.085f;
        [SerializeField] float baseRadius = 0.058f;
        [SerializeField] float wall = 0.009f;
        [Tooltip("Soil level below the rim.")]
        [SerializeField] float soilDepth = 0.012f;
        [SerializeField] bool saucer = true;

        [Header("Look")]
        [SerializeField] Color clay = new Color(0.74f, 0.40f, 0.23f);
        [SerializeField] Color paint = new Color(0.30f, 0.15f, 0.08f);
        [SerializeField] Color slip = new Color(0.90f, 0.78f, 0.60f);
        [SerializeField] int seed = 1;
        [SerializeField] Material clayTemplate;

        const string ChildName = "PotMesh";
        const float SaucerHeight = 0.006f;
        GameObject m_Child;
        Mesh m_Mesh;
        Material m_Mat;
        Texture2D m_Tex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            GardenMeshBuilder.Kill(m_Child); GardenMeshBuilder.Kill(m_Mesh);
            GardenMeshBuilder.Kill(m_Mat); GardenMeshBuilder.Kill(m_Tex);
            m_Child = null;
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
            if (m_Child != null) return;
            var old = transform.Find(ChildName);
            if (old != null) GardenMeshBuilder.Kill(old.gameObject);

            // ---- Pot profile (radius, height), bottom centre → up the outside → rim → down the inside. ----
            float y0 = saucer ? SaucerHeight : 0f;
            float bodyTop = height - 0.024f;
            float bodyTopR = topRadius - 0.004f;
            var p = new List<Vector2> { new Vector2(0f, y0), new Vector2(baseRadius - 0.004f, y0), new Vector2(baseRadius, y0 + 0.004f) };
            float R(float t) => Mathf.Lerp(baseRadius, bodyTopR, t) + 0.007f * Mathf.Sin(Mathf.PI * t);
            float Y(float t) => Mathf.Lerp(y0 + 0.004f, y0 + bodyTop, t);

            int steps = 12;
            float grooveT = 0.3f, bandT0 = 0.55f, bandT1 = 0.72f, ridgeT = 0.78f;
            float vBand0 = 0f, vBand1 = 0f, vInner = 0f, len = 0f;
            Vector2 last = p[p.Count - 1];
            void Add(Vector2 q) { len += Vector2.Distance(last, q); last = q; p.Add(q); }

            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                float prevT = (i - 1f) / steps;
                // Incised groove.
                if (prevT < grooveT && t >= grooveT)
                {
                    Add(new Vector2(R(grooveT), Y(grooveT))); Add(new Vector2(R(grooveT) - 0.002f, Y(grooveT) + 0.002f));
                    Add(new Vector2(R(grooveT), Y(grooveT) + 0.004f));
                }
                if (prevT < bandT0 && t >= bandT0) { Add(new Vector2(R(bandT0), Y(bandT0))); vBand0 = len; }
                if (prevT < bandT1 && t >= bandT1) { Add(new Vector2(R(bandT1), Y(bandT1))); vBand1 = len; }
                // Raised band (a ridge with sharp edges).
                if (prevT < ridgeT && t >= ridgeT)
                {
                    var a = new Vector2(R(ridgeT), Y(ridgeT));
                    Add(a); p.Add(a);
                    Add(new Vector2(a.x + 0.003f, a.y)); p.Add(p[p.Count - 1]);
                    Add(new Vector2(a.x + 0.003f, a.y + 0.007f)); p.Add(p[p.Count - 1]);
                    Add(new Vector2(R(ridgeT) , a.y + 0.007f)); p.Add(p[p.Count - 1]);
                }
                // Keep the profile going up (a detail above may already be higher than this step).
                if (Y(t) > last.y + 0.0005f) Add(new Vector2(R(t), Y(t)));
            }

            // Rolled rim.
            float top = y0 + height;
            Add(new Vector2(bodyTopR, top - 0.022f)); p.Add(p[p.Count - 1]);
            Add(new Vector2(topRadius + 0.006f, top - 0.020f));
            Add(new Vector2(topRadius + 0.009f, top - 0.012f));
            Add(new Vector2(topRadius + 0.008f, top - 0.004f));
            Add(new Vector2(topRadius + 0.004f, top));
            Add(new Vector2(topRadius - wall + 0.002f, top));
            vInner = len;
            Add(new Vector2(topRadius - wall, top - 0.004f));
            Add(new Vector2(topRadius - wall - 0.002f, top - soilDepth - 0.004f));
            Add(new Vector2(0f, top - soilDepth - 0.004f));

            // Normalise v to 0..1 over the whole profile (band position goes into the texture).
            float vScale = 1f / Mathf.Max(0.001f, len);
            m_Tex = MakeClayTexture(vBand0 * vScale, vBand1 * vScale, vInner * vScale);
            m_Mat = GardenMeshBuilder.MakeMaterial(clayTemplate, m_Tex, Color.white, 0.08f, "Terracotta");
            m_Child = GardenMeshBuilder.MakeChild(transform, ChildName, out m_Mesh, m_Mat);

            // Undo the parent's scale so the pot is built in metres.
            Vector3 s = transform.lossyScale;
            m_Child.transform.localScale = new Vector3(1f / Safe(s.x), 1f / Safe(s.y), 1f / Safe(s.z));

            var b = new GardenMeshBuilder();
            b.Lathe(p, 32, Vector3.zero, Quaternion.identity, vScale);

            if (saucer)
            {
                var sp = new List<Vector2>
                {
                    new Vector2(0f, 0f), new Vector2(topRadius - 0.002f, 0f), new Vector2(topRadius + 0.008f, 0.003f),
                    new Vector2(topRadius + 0.014f, 0.016f), new Vector2(topRadius + 0.011f, 0.018f),
                    new Vector2(topRadius + 0.006f, 0.008f), new Vector2(0f, 0.008f)
                };
                b.Lathe(sp, 32, Vector3.zero, Quaternion.identity, 0.5f, 0.02f); // plain clay part of the texture
            }
            b.ToMesh(m_Mesh);
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>
        /// Clay texture: u around the pot, v along the profile (0 bottom → 1 inside bottom).
        /// Wheel lines and mottling everywhere; a painted band (cream slip, dark zigzag, dots) between band0 and band1;
        /// darker clay inside from 'inner'.
        /// </summary>
        Texture2D MakeClayTexture(float band0, float band1, float inner)
        {
            const int w = 256, h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = "TerracottaTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 50f, oy = (float)rng.NextDouble() * 50f;
            var px = new Color[w * h];
            const int teeth = 12;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (w - 1f), v = y / (h - 1f);
                    // Seamless mottling around the pot (noise sampled on a circle).
                    float a = u * Mathf.PI * 2f;
                    float n = Mathf.PerlinNoise(ox + Mathf.Cos(a) * 2.5f, oy + Mathf.Sin(a) * 2.5f + v * 6f);
                    float wheel = 0.96f + 0.04f * Mathf.Sin(v * Mathf.PI * 2f * 45f);
                    Color c = clay * (0.86f + 0.22f * n) * wheel;

                    if (v >= band0 && v <= band1)
                    {
                        float bv = (v - band0) / Mathf.Max(0.0001f, band1 - band0); // 0..1 inside the band
                        c = slip * (0.93f + 0.1f * n);
                        if (bv < 0.1f || bv > 0.9f) c = paint;                    // border lines
                        else
                        {
                            float fu = u * teeth - Mathf.Floor(u * teeth);        // 0..1 per tooth
                            float zig = Mathf.Abs(fu - 0.5f) * 2f;                // V shape
                            float line = Mathf.Abs((bv - 0.1f) / 0.8f - zig);
                            if (line < 0.12f) c = paint;                          // zigzag stroke
                            float du = fu - 0.5f, dv = (bv - 0.78f) * 2.5f;
                            if (du * du + dv * dv < 0.012f) c = paint;            // dot in each upper V
                        }
                    }
                    if (v > inner) c *= 0.62f;                     // shadowed inner wall
                    if (v < 0.03f) c *= 0.8f;                      // darker foot
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
