using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Sea on one side of the garden (local +Z, in front of the patient), built in code:
    /// a sandy beach that starts where the lawn stops (shoreZ) and slopes down under the water, with a
    /// slightly wavy waterline; a large sea plane (turquoise near the shore, deep blue far away, gentle
    /// ripples, slow moving texture, glossy so it reflects the sky); and a few lines of white foam that roll
    /// up the beach and disappear under the sand, again and again.
    /// Put it on an empty object at the room centre (floor level). Visual only: no colliders.
    /// Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class GardenSea : MonoBehaviour
    {
        [Header("Layout (metres, local)")]
        [Tooltip("The beach starts here on +Z (where the lawn stops). Keep equal to GrassLawn.groundMaxZ.")]
        [SerializeField] float shoreZ = 6f;
        [Tooltip("Dry sand from the lawn to the waterline.")]
        [SerializeField] float beachWidth = 3f;
        [SerializeField] float width = 400f;
        [SerializeField] float seaLength = 400f;
        [Tooltip("Water surface height (below the lawn).")]
        [SerializeField] float waterLevel = -0.12f;

        [Header("Look")]
        [SerializeField] Color sand = new Color(0.86f, 0.78f, 0.62f);
        [SerializeField] Color shallow = new Color(0.25f, 0.72f, 0.74f);
        [SerializeField] Color deep = new Color(0.04f, 0.24f, 0.45f);
        [SerializeField, Range(0f, 1f)] float waterSmoothness = 0.9f;
        [Tooltip("Number of foam lines rolling up the beach at the same time.")]
        [SerializeField, Range(0, 5)] int foamLines = 3;
        [Tooltip("Seconds for one foam line to roll in.")]
        [SerializeField] float waveTime = 5f;
        [SerializeField] int seed = 9;
        [SerializeField] Material template;

        const string SandName = "Beach", WaterName = "SeaWater", FoamName = "SeaFoam";
        const float GradientLength = 60f;   // the water colour goes from shallow to deep over this distance

        GameObject m_Sand, m_Water;
        GameObject[] m_Foam = new GameObject[0];
        Mesh m_SandMesh, m_WaterMesh, m_FoamMesh;
        Material m_SandMat, m_WaterMat, m_FoamMat;
        Texture2D m_SandTex, m_WaterTex;
        float m_WaterStartZ;                 // where the water mesh starts (a bit under the beach)
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Sand, m_Water, m_SandMesh, m_WaterMesh, m_FoamMesh,
                                                m_SandMat, m_WaterMat, m_FoamMat, m_SandTex, m_WaterTex })
                GardenMeshBuilder.Kill(o);
            foreach (var f in m_Foam) GardenMeshBuilder.Kill(f);
            m_Foam = new GameObject[0];
            m_Sand = m_Water = null;
        }

        void OnValidate() => m_Dirty = true;

        void Update()
        {
            if (m_Dirty)
            {
                m_Dirty = false;
                OnDisable();
                Build();
            }
            Animate(Application.isPlaying ? Time.time : (float)Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>Beach height at a point (local): flat lawn level, then down through the waterline.</summary>
        float SandHeight(float x, float z)
        {
            float t = (z - shoreZ) / beachWidth;                       // 0 at the lawn, 1 at the waterline
            float y = t <= 1f ? waterLevel * Mathf.SmoothStep(0f, 1f, t)                // meets the lawn at y = 0
                              : waterLevel - (t - 1f) * beachWidth * 0.12f; // under water: ~7° slope
            // Small bumps make the waterline wavy instead of a ruler-straight edge.
            float bump = (Mathf.PerlinNoise(seed + x * 0.18f, z * 0.3f) - 0.5f) * 0.06f
                       + (Mathf.PerlinNoise(seed + 40f + x * 0.9f, z * 0.9f) - 0.5f) * 0.015f;
            return y + bump * Mathf.Clamp01(t * 3f);                     // no bumps at the lawn edge
        }

        void Build()
        {
            if (m_Sand != null) return;
            var stale = new System.Collections.Generic.List<GameObject>();
            foreach (Transform c in transform)
                if (c.name == SandName || c.name == WaterName || c.name.StartsWith(FoamName)) stale.Add(c.gameObject);
            foreach (var g in stale) GardenMeshBuilder.Kill(g);

            Vector3 ls = transform.lossyScale;
            Vector3 inv = new Vector3(1f / Safe(ls.x), 1f / Safe(ls.y), 1f / Safe(ls.z));
            float hw = width / 2f;

            // ---- Beach: a grid from the lawn edge to 8 m into the water. ----
            m_SandTex = MakeSandTexture(seed);
            m_SandMat = GardenMeshBuilder.MakeMaterial(template, m_SandTex, sand, 0.1f, "Beach");
            m_Sand = GardenMeshBuilder.MakeChild(transform, SandName, out m_SandMesh, m_SandMat);
            m_Sand.transform.localScale = inv;
            {
                var b = new GardenMeshBuilder();
                float zEnd = shoreZ + beachWidth + 8f;
                // Fine columns close to the garden (wavy waterline), wider far to the sides.
                var xs = new System.Collections.Generic.List<float>();
                for (float x = -hw; x < -20f; x += 20f) xs.Add(x);
                for (float x = -20f; x < 20f; x += 0.5f) xs.Add(x);
                for (float x = 20f; x <= hw; x += 20f) xs.Add(x);
                if (xs[xs.Count - 1] < hw) xs.Add(hw);
                const int rows = 22;
                int cols = xs.Count;
                for (int r = 0; r <= rows; r++)
                {
                    float z = Mathf.Lerp(shoreZ, zEnd, Mathf.Pow(r / (float)rows, 1.6f)); // more rows near the shore
                    foreach (float x in xs)
                    {
                        b.V.Add(new Vector3(x, SandHeight(x, z), z));
                        b.UV.Add(new Vector2(x / 3f, z / 3f));
                    }
                }
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols - 1; c++)
                    {
                        int i = r * cols + c, j = i + cols;
                        b.T.AddRange(new[] { i, j, j + 1, i, j + 1, i + 1 });
                    }
                b.ToMesh(m_SandMesh);
                m_SandMesh.RecalculateNormals();
            }

            // ---- Water: one big plane, from under the beach to the horizon. ----
            m_WaterStartZ = shoreZ + beachWidth * 0.5f;
            m_WaterTex = MakeWaterTexture(seed, shallow, deep);
            m_WaterMat = GardenMeshBuilder.MakeMaterial(template, m_WaterTex, Color.white, waterSmoothness, "SeaWater");
            m_Water = GardenMeshBuilder.MakeChild(transform, WaterName, out m_WaterMesh, m_WaterMat);
            m_Water.transform.localScale = inv;
            m_Water.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            {
                var b = new GardenMeshBuilder();
                // A few rows so the far part is not one huge triangle (better precision and lighting).
                float[] zs = { m_WaterStartZ, m_WaterStartZ + 10f, m_WaterStartZ + 40f, m_WaterStartZ + 120f, m_WaterStartZ + seaLength };
                foreach (float z in zs)
                    foreach (float x in new[] { -hw, 0f, hw })
                    {
                        b.V.Add(new Vector3(x, waterLevel, z));
                        b.UV.Add(new Vector2(x / 8f, (z - m_WaterStartZ) / GradientLength));
                    }
                for (int r = 0; r < zs.Length - 1; r++)
                    for (int c = 0; c < 2; c++)
                    {
                        int i = r * 3 + c, j = i + 3;
                        b.T.AddRange(new[] { i, j, j + 1, i, j + 1, i + 1 });
                    }
                b.ToMesh(m_WaterMesh);
            }

            // ---- Foam: thin white ribbons with ragged edges, animated in Update. ----
            m_FoamMat = GardenMeshBuilder.MakeMaterial(template, null, new Color(0.93f, 0.97f, 0.98f), 0.6f, "SeaFoam");
            m_FoamMesh = MakeFoamMesh(seed, 80f);
            m_Foam = new GameObject[foamLines];
            for (int i = 0; i < foamLines; i++)
            {
                var go = GardenMeshBuilder.MakeChild(transform, FoamName + i, out var tmp, m_FoamMat);
                GardenMeshBuilder.Kill(tmp);
                go.GetComponent<MeshFilter>().sharedMesh = m_FoamMesh;
                go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.localScale = inv;
                m_Foam[i] = go;
            }
            Animate(0f);
        }

        /// <summary>Foam lines roll from ~2.5 m out up the slope and sink under the sand; the water texture drifts.</summary>
        void Animate(float time)
        {
            if (m_WaterMat != null)
            {
                var off = new Vector2(time * 0.006f, 0.003f * Mathf.Sin(time * 0.7f));
                if (m_WaterMat.HasProperty("_BaseMap")) m_WaterMat.SetTextureOffset("_BaseMap", off);
            }
            if (waveTime <= 0.01f) return;
            float waterline = shoreZ + beachWidth;
            for (int i = 0; i < m_Foam.Length; i++)
            {
                if (m_Foam[i] == null) continue;
                float p = Mathf.Repeat(time / waveTime + i / (float)m_Foam.Length, 1f);
                // Slow out at sea, faster near the shore, then a short run up the beach.
                float z = Mathf.Lerp(waterline + 2.5f, waterline - beachWidth * 0.25f, p * p);
                float y = Mathf.Max(waterLevel + 0.004f, SandHeight(0f, z) - 0.006f); // under the sand at the end
                float grow = Mathf.Clamp01(p * 5f);                                      // fades in by growing
                var t = m_Foam[i].transform;
                t.localPosition = new Vector3(Mathf.Sin(i * 2.1f) * 3f, y, z);
                Vector3 inv = new Vector3(1f / Safe(transform.lossyScale.x), 1f / Safe(transform.lossyScale.y), 1f / Safe(transform.lossyScale.z));
                t.localScale = new Vector3(inv.x, inv.y, inv.z * Mathf.Max(0.05f, grow));
            }
        }

        /// <summary>A long ribbon across the beach direction (X), 0.25 m deep with ragged front and back edges.</summary>
        static Mesh MakeFoamMesh(int seed, float length)
        {
            var b = new GardenMeshBuilder();
            const int cols = 320;
            for (int c = 0; c <= cols; c++)
            {
                float x = -length / 2f + length * c / cols;
                float front = 0.06f + 0.10f * Mathf.PerlinNoise(seed + x * 0.9f, 1.3f) + 0.05f * Mathf.PerlinNoise(seed + x * 4f, 7f);
                float back = 0.05f + 0.12f * Mathf.PerlinNoise(seed + 20f + x * 0.7f, 3.1f);
                b.V.Add(new Vector3(x, 0f, -front));
                b.V.Add(new Vector3(x, 0f, back));
                b.UV.Add(new Vector2(c / (float)cols, 0f));
                b.UV.Add(new Vector2(c / (float)cols, 1f));
            }
            for (int c = 0; c < cols; c++)
            {
                int i = c * 2;
                b.T.AddRange(new[] { i, i + 1, i + 3, i, i + 3, i + 2 });
            }
            var m = new Mesh { name = "SeaFoam", hideFlags = HideFlags.DontSave };
            b.ToMesh(m);
            return m;
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>Fine beach sand: soft light/dark mottling, grain, a few shell bits. Mirror wrap.</summary>
        static Texture2D MakeSandTexture(int seed)
        {
            const int s = 256;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                name = "BeachSandTex", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Mirror,
                anisoLevel = 4, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s, v = y / (float)s;
                    float big = Mathf.PerlinNoise(ox + u * 3f, oy + v * 3f);
                    float ripple = Mathf.Sin((v * 14f + Mathf.PerlinNoise(ox + u * 2f, oy) * 2f) * Mathf.PI * 2f);
                    float k = Mathf.Lerp(0.88f, 1.05f, big) * (0.97f + 0.03f * ripple);
                    k *= 0.92f + 0.12f * (float)rng.NextDouble();               // grain
                    if (rng.NextDouble() < 0.004) k *= 1.18f;                    // shell bits
                    px[y * s + x] = new Color(k, k, k, 1f);                       // multiplied by the sand colour
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>
        /// Water: U tiles across the sea (8 m), V = distance from the shore over GradientLength (clamped):
        /// shallow turquoise → deep blue, with ripple crests parallel to the shore that fade with distance.
        /// </summary>
        static Texture2D MakeWaterTexture(int seed, Color shallow, Color deep)
        {
            const int w = 256, h = 512;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = "SeaWaterTex", filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.DontSave,
                wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = y / (h - 1f);
                Color baseCol = Color.Lerp(shallow, deep, Mathf.SmoothStep(0f, 1f, Mathf.Pow(v, 0.6f)));
                float detail = 1f - Mathf.SmoothStep(0.4f, 0.95f, v);     // ripples fade far away (and the last rows are plain)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    // Tileable along U: noise sampled on a circle.
                    float a = u * Mathf.PI * 2f;
                    float n1 = Mathf.PerlinNoise(ox + Mathf.Cos(a) * 1.5f, oy + Mathf.Sin(a) * 1.5f + v * 18f);
                    float n2 = Mathf.PerlinNoise(ox + 30f + Mathf.Cos(a) * 4f, oy + Mathf.Sin(a) * 4f + v * 70f);
                    float crest = Mathf.Sin((v * 60f + n1 * 3f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                    float k = 1f + detail * (0.10f * (n2 - 0.5f) + 0.07f * (crest - 0.5f));
                    if (crest > 0.93f && n2 > 0.55f) k += 0.12f * detail;   // small bright wave tops
                    Color c = baseCol * k;
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
