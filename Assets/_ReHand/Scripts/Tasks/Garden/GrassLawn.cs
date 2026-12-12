using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Realistic lawn built in code: a flat ground at this object's height. Inside 'grassArea' (the fenced
    /// garden) a grass texture (several greens, fine blade speckle, some dry and bare patches) and short 3D
    /// grass blades (not on the path); outside it grass too (thinner blades via 'outerClumps'), or sandy soil if 'outsideIsSoil' is on.
    /// The ground stops at 'groundMaxZ' (the beach of GardenSea). Blades are curved, double-sided, darker at the base and lighter
    /// at the tip, in clumps of 3 with random height, lean and colour.
    /// Visual only: keep the old ground's collider. Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class GrassLawn : MonoBehaviour
    {
        [Header("Ground")]
        [SerializeField] Vector2 groundSize = new Vector2(120f, 120f);
        [Tooltip("The ground stops here on +Z (local), where the beach of GardenSea starts. Keep equal to GardenSea.shoreZ.")]
        [SerializeField] float groundMaxZ = 6f;
        [Tooltip("The grass texture repeats every this many metres.")]
        [SerializeField] float textureTile = 2.5f;
        [Tooltip("The lawn (x, z, width, depth around this object): the inside of the fence.")]
        [SerializeField] Rect grassArea = new Rect(-2.5f, -2f, 5f, 4f);
        [Tooltip("Outside the lawn: sandy soil instead of grass.")]
        [SerializeField] bool outsideIsSoil = false;

        [Header("Blades")]
        [Tooltip("Area with 3D blades: centre (x, z) and size (metres), around this object.")]
        [SerializeField] Rect bladeArea = new Rect(-2.42f, -1.92f, 4.84f, 3.84f);
        [Tooltip("No blades here (e.g. the path), in the same space.")]
        [SerializeField] Rect[] keepClear = { new Rect(-0.5f, -2.2f, 1.0f, 4.4f) };
        [SerializeField] float clumpsPerSquareMetre = 170f;
        [SerializeField, Range(1, 6)] int bladesPerClump = 4;
        [SerializeField] Vector2 bladeHeight = new Vector2(0.06f, 0.15f);
        [Tooltip("Extra clumps over the rest of the ground (outside the blade area), thinner with distance.")]
        [SerializeField] int outerClumps = 2600;
        [SerializeField, Range(1, 6)] int outerBladesPerClump = 2;
        [Tooltip("No outer grass farther than this from the centre (metres).")]
        [SerializeField] float outerMaxRadius = 14f;
        [Tooltip("Up to here (metres from the centre) the outer grass is as dense as it gets; beyond, it thins.")]
        [SerializeField] float outerFullDensityRadius = 4.5f;

        [Header("Look")]
        [SerializeField] int seed = 7;
        [SerializeField] Material template;

        const string GroundName = "LawnGround", BladesName = "LawnBlades", SoilName = "SoilGround";
        GameObject m_Ground, m_Blades, m_Soil;
        Mesh m_GroundMesh, m_BladeMesh, m_SoilMesh;
        Material m_GroundMat, m_BladeMat, m_SoilMat;
        Texture2D m_GroundTex, m_BladeTex, m_SoilTex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Ground, m_Blades, m_Soil, m_GroundMesh, m_BladeMesh, m_SoilMesh,
                                                m_GroundMat, m_BladeMat, m_SoilMat, m_GroundTex, m_BladeTex, m_SoilTex })
                GardenMeshBuilder.Kill(o);
            m_Ground = m_Blades = m_Soil = null;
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
            if (m_Ground != null) return;
            foreach (var n in new[] { GroundName, BladesName, SoilName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }

            // ---- Ground: lawn quad (inside the fence) + soil quad (whole ground, just below), textures tiled. ----
            float hx = groundSize.x / 2f, hz = groundSize.y / 2f;
            m_GroundTex = MakeGroundTexture(seed);
            m_GroundMat = GardenMeshBuilder.MakeMaterial(template, m_GroundTex, Color.white, 0.08f, "LawnGround");
            m_Ground = GardenMeshBuilder.MakeChild(transform, GroundName, out m_GroundMesh, m_GroundMat);
            Rect whole = Rect.MinMaxRect(-hx, -hz, hx, Mathf.Min(hz, groundMaxZ));
            Rect lawn = outsideIsSoil ? grassArea : whole;
            Quad(lawn, outsideIsSoil ? 0.001f : 0f).ToMesh(m_GroundMesh);
            if (outsideIsSoil)
            {
                m_SoilTex = MakeSoilTexture(seed + 1);
                m_SoilMat = GardenMeshBuilder.MakeMaterial(template, m_SoilTex, Color.white, 0.05f, "SoilGround");
                m_Soil = GardenMeshBuilder.MakeChild(transform, SoilName, out m_SoilMesh, m_SoilMat);
                Quad(whole, 0f).ToMesh(m_SoilMesh);
            }

            // ---- Blades ----
            m_BladeTex = MakeBladeTexture();
            m_BladeMat = GardenMeshBuilder.MakeMaterial(template, m_BladeTex, Color.white, 0.2f, "LawnBlades");
            m_Blades = GardenMeshBuilder.MakeChild(transform, BladesName, out m_BladeMesh, m_BladeMat);
            m_Blades.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            var b = new GardenMeshBuilder();
            int clumps = Mathf.RoundToInt(bladeArea.width * bladeArea.height * clumpsPerSquareMetre);
            for (int c = 0; c < clumps; c++)
            {
                float x = bladeArea.xMin + R() * bladeArea.width, z = bladeArea.yMin + R() * bladeArea.height;
                Clump(b, rng, x, z, 1f, bladesPerClump);
            }

            // Rest of the ground: random points, kept with a chance that falls with distance (≈ 1/d²).
            float hxg = Mathf.Min(groundSize.x / 2f - 0.2f, outerMaxRadius), hzg = Mathf.Min(groundSize.y / 2f - 0.2f, outerMaxRadius);
            int placed = 0, tries = 0;
            while (placed < outerClumps && tries < outerClumps * 40)
            {
                tries++;
                float x = (R() * 2f - 1f) * hxg, z = (R() * 2f - 1f) * hzg;
                if (bladeArea.Contains(new Vector2(x, z))) continue;
                if (z > groundMaxZ - 0.3f) continue;                  // not on the beach
                float d = Mathf.Sqrt(x * x + z * z);
                float keep = Mathf.Min(1f, Mathf.Pow(outerFullDensityRadius / Mathf.Max(0.01f, d), 2f));
                if (R() > keep) continue;
                // Far clumps a bit bigger (they are seen small).
                Clump(b, rng, x, z, Mathf.Clamp(1f + (d - outerFullDensityRadius) * 0.08f, 1f, 2f), outerBladesPerClump);
                placed++;
            }
            b.ToMesh(m_BladeMesh);
        }

        /// <summary>Flat quad facing up over a rect (x, z), uv in tiles of 'textureTile' metres.</summary>
        GardenMeshBuilder Quad(Rect r, float y)
        {
            var g = new GardenMeshBuilder();
            float t = Mathf.Max(0.1f, textureTile);
            g.V.Add(new Vector3(r.xMin, y, r.yMin)); g.V.Add(new Vector3(r.xMin, y, r.yMax));
            g.V.Add(new Vector3(r.xMax, y, r.yMax)); g.V.Add(new Vector3(r.xMax, y, r.yMin));
            foreach (var v in g.V) g.UV.Add(new Vector2(v.x / t, v.z / t));
            g.T.AddRange(new[] { 0, 1, 2, 0, 2, 3 });
            return g;
        }

        /// <summary>Sandy garden soil: warm sand tones, darker earth patches, small pebbles. Mirror wrap.</summary>
        static Texture2D MakeSoilTexture(int seed)
        {
            const int s = 512;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                name = "SoilTex", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Mirror,
                anisoLevel = 4, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            var sand = new Color(0.74f, 0.62f, 0.45f);
            var earth = new Color(0.50f, 0.39f, 0.27f);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s, v = y / (float)s;
                    float big = Mathf.PerlinNoise(ox + u * 3f, oy + v * 3f);
                    float med = Mathf.PerlinNoise(ox + 30f + u * 14f, oy + v * 14f);
                    Color c = Color.Lerp(sand, earth, Mathf.SmoothStep(0.45f, 0.8f, big) * 0.7f);
                    c *= 0.88f + 0.22f * med;
                    float grain = (float)rng.NextDouble();
                    c *= 0.9f + 0.18f * grain;
                    float peb = Mathf.PerlinNoise(ox + 70f + u * 160f, oy + 40f + v * 160f);
                    if (peb > 0.78f) c = Color.Lerp(c, new Color(0.82f, 0.78f, 0.70f), (peb - 0.78f) * 3.5f);
                    else if (peb < 0.2f) c *= 0.85f;
                    c.a = 1f;
                    px[y * s + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>A few blades from about the same spot (skipped on keep-clear areas such as the path).</summary>
        void Clump(GardenMeshBuilder b, System.Random rng, float x, float z, float scale, int blades)
        {
            float R() => (float)rng.NextDouble();
            foreach (var k in keepClear) if (k.Contains(new Vector2(x, z))) return;
            float colour = R();                       // picks a column of the blade texture
            for (int i = 0; i < blades; i++)
            {
                Vector3 basePos = new Vector3(x + (R() - 0.5f) * 0.05f * scale, 0f, z + (R() - 0.5f) * 0.04f * scale);
                float h = Mathf.Lerp(bladeHeight.x, bladeHeight.y, R() * R()) * scale;   // mostly short
                float yaw = R() * 360f;
                float lean = 0.15f + 0.45f * R();
                Blade(b, basePos, h, (0.006f + 0.004f * R()) * scale, yaw, lean, Mathf.Clamp01(colour + (R() - 0.5f) * 0.2f));
            }
        }

        /// <summary>One curved, tapering blade (two sides): base pair, middle pair, tip.</summary>
        static void Blade(GardenMeshBuilder b, Vector3 basePos, float h, float w, float yaw, float lean, float u)
        {
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 side = q * Vector3.right, fwd = q * Vector3.forward;
            Vector3 P(float t) => basePos + Vector3.up * (h * t) + fwd * (lean * h * t * t); // bends over toward the tip
            for (int s = 0; s < 2; s++)
            {
                int i = b.V.Count;
                b.V.Add(P(0f) - side * w); b.V.Add(P(0f) + side * w);
                b.V.Add(P(0.55f) - side * w * 0.7f); b.V.Add(P(0.55f) + side * w * 0.7f);
                b.V.Add(P(1f));
                b.UV.Add(new Vector2(u, 0f)); b.UV.Add(new Vector2(u, 0f));
                b.UV.Add(new Vector2(u, 0.55f)); b.UV.Add(new Vector2(u, 0.55f));
                b.UV.Add(new Vector2(u, 1f));
                if (s == 0) b.T.AddRange(new[] { i, i + 2, i + 1, i + 1, i + 2, i + 3, i + 2, i + 4, i + 3 });
                else b.T.AddRange(new[] { i, i + 1, i + 2, i + 1, i + 3, i + 2, i + 2, i + 3, i + 4 });
            }
        }

        /// <summary>Blades: u = colour variety (deep green → fresh green → a little straw), v = base (dark) → tip (light).</summary>
        static Texture2D MakeBladeTexture()
        {
            const int w = 32, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "LawnBladeTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave
            };
            var deep = new Color(0.16f, 0.34f, 0.10f);
            var fresh = new Color(0.36f, 0.58f, 0.18f);
            var straw = new Color(0.58f, 0.60f, 0.28f);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (w - 1f), v = y / (h - 1f);
                    Color tip = u < 0.85f ? Color.Lerp(deep, fresh, u / 0.85f) : Color.Lerp(fresh, straw, (u - 0.85f) / 0.15f);
                    Color c = Color.Lerp(tip * 0.45f, tip * 1.1f, Mathf.Pow(v, 0.7f));
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }

        /// <summary>
        /// Lawn seen from above: mixed greens at several scales, fine blade-like streaks, a few dry/yellow
        /// and bare-soil patches. Mirror wrap hides the tile seams.
        /// </summary>
        static Texture2D MakeGroundTexture(int seed)
        {
            const int s = 512;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                name = "LawnGroundTex", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Mirror,
                anisoLevel = 4, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            var dark = new Color(0.17f, 0.33f, 0.11f);
            var mid = new Color(0.27f, 0.47f, 0.15f);
            var light = new Color(0.40f, 0.58f, 0.20f);
            var dry = new Color(0.55f, 0.55f, 0.27f);
            var soil = new Color(0.36f, 0.27f, 0.17f);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s, v = y / (float)s;
                    float big = Mathf.PerlinNoise(ox + u * 3f, oy + v * 3f);
                    float med = Mathf.PerlinNoise(ox + 20f + u * 12f, oy + v * 12f);
                    Color c = big < 0.5f ? Color.Lerp(dark, mid, big * 2f) : Color.Lerp(mid, light, (big - 0.5f) * 2f);
                    c *= 0.85f + 0.3f * med;
                    // Fine blade streaks: random dots stretched a little in one direction.
                    float r = (float)rng.NextDouble();
                    float streak = Mathf.PerlinNoise(ox + u * 220f, oy + v * 70f);
                    c *= 0.82f + 0.3f * streak + (r < 0.08f ? -0.15f : (r > 0.95f ? 0.15f : 0f));
                    float dryN = Mathf.PerlinNoise(ox + 60f + u * 5f, oy + 30f + v * 5f);
                    c = Color.Lerp(c, dry * (0.9f + 0.2f * med), Mathf.SmoothStep(0.74f, 0.84f, dryN) * 0.35f);
                    float bare = Mathf.PerlinNoise(ox + 90f + u * 6f, oy + 70f + v * 6f);
                    c = Color.Lerp(c, soil * (0.85f + 0.3f * med), Mathf.SmoothStep(0.86f, 0.92f, bare) * 0.4f);
                    c.a = 1f;
                    px[y * s + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
