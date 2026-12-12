using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Weathered wooden picket fence built in code, following the blockout fence:
    /// every child named "Rail" (also hidden ones) marks a run of fence (its centre, its forward = direction,
    /// its Z scale = length). Each run gets square posts with pyramid caps, two horizontal rails, and pointed
    /// vertical boards (pickets) on the outside, each board slightly different in height, lean and colour.
    /// Put it on the "Fence" parent; the old Post/Rail cubes can stay hidden. Visual only: no colliders.
    /// Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class WoodenFence : MonoBehaviour
    {
        [Header("Size (metres)")]
        [SerializeField] float height = 0.85f;
        [SerializeField] float postSize = 0.08f;
        [SerializeField] float maxPostSpacing = 1.0f;
        [SerializeField] float picketWidth = 0.085f;
        [SerializeField] float picketGap = 0.035f;
        [SerializeField] float picketThickness = 0.018f;
        [SerializeField] float railHeightLow = 0.22f;
        [SerializeField] float railHeightHigh = 0.62f;

        [Header("Look")]
        [SerializeField] Color woodTint = new Color(0.72f, 0.58f, 0.43f);
        [SerializeField] int seed = 3;
        [SerializeField] Material woodTemplate;

        const string ChildName = "FenceMesh";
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

        struct Run { public Vector3 a, b, outward; }

        void Build()
        {
            if (m_Child != null) return;
            var old = transform.Find(ChildName);
            if (old != null) GardenMeshBuilder.Kill(old.gameObject);

            m_Tex = MakeWoodTexture(seed);
            m_Mat = GardenMeshBuilder.MakeMaterial(woodTemplate, m_Tex, woodTint, 0.12f, "FenceWood");
            m_Child = GardenMeshBuilder.MakeChild(transform, ChildName, out m_Mesh, m_Mat);
            // The mesh is built in world space: put the child at the world origin, unrotated, unscaled.
            m_Child.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Vector3 ls = transform.lossyScale;
            m_Child.transform.localScale = new Vector3(1f / Safe(ls.x), 1f / Safe(ls.y), 1f / Safe(ls.z));

            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            var b = new GardenMeshBuilder();

            foreach (var run in FindRuns())
            {
                Vector3 dir = (run.b - run.a).normalized;
                float len = Vector3.Distance(run.a, run.b);
                Vector3 n = run.outward;
                Quaternion along = Quaternion.LookRotation(dir, Vector3.up); // local Z = along the run

                // Square posts (flat faces) with a pyramid cap (a 4-sided lathe turned 45° so its faces follow the run).
                int posts = Mathf.Max(1, Mathf.CeilToInt(len / maxPostSpacing));
                float r = postSize * 0.7071f;
                for (int i = 0; i <= posts; i++)
                {
                    Vector3 p = Vector3.Lerp(run.a, run.b, i / (float)posts);
                    float h = height + 0.06f;
                    int start = b.UV.Count;
                    b.Box(p + Vector3.up * (h / 2f), new Vector3(postSize, h, postSize), along);
                    var cap = new[]
                    {
                        new Vector2(0f, h - 0.001f), new Vector2(r * 1.12f, h - 0.001f), new Vector2(r * 1.12f, h + 0.02f),
                        new Vector2(r * 1.12f, h + 0.02f), new Vector2(0f, h + 0.07f)
                    };
                    b.Lathe(cap, 4, p, along * Quaternion.Euler(0f, 45f, 0f), 2f);
                    ShiftUV(b, start, R(), R());
                }

                // Two rails just outside the posts.
                const float railT = 0.035f, railH = 0.075f;
                foreach (float y in new[] { railHeightLow, railHeightHigh })
                {
                    Vector3 c = (run.a + run.b) / 2f + Vector3.up * y + n * (postSize / 2f + railT / 2f);
                    int start = b.UV.Count;
                    b.Box(c, new Vector3(railT, railH, len + postSize), along);
                    ShiftUV(b, start, R(), R());
                }

                // Pickets outside the rails: pointed tops, small random height, lean and colour per board.
                float step = picketWidth + picketGap;
                int count = Mathf.Max(1, Mathf.FloorToInt((len + picketGap) / step));
                float used = count * step - picketGap;
                Vector3 first = run.a + dir * ((len - used) / 2f + picketWidth / 2f);
                Vector3 off = n * (postSize / 2f + railT + picketThickness / 2f + 0.002f);
                for (int i = 0; i < count; i++)
                {
                    Vector3 basePos = first + dir * (i * step) + off;
                    float bh = height - 0.09f + (R() - 0.5f) * 0.02f;
                    // Box X = across the run (thickness), Z = along the run (width).
                    Quaternion rot = along * Quaternion.Euler((R() - 0.5f) * 1.5f, 0f, (R() - 0.5f) * 1.5f);
                    Vector3 up = rot * Vector3.up;
                    int start = b.UV.Count;
                    // Board from 4 cm above the ground.
                    b.Box(basePos + up * (0.04f + bh / 2f), new Vector3(picketThickness, bh, picketWidth), rot);
                    // Pointed top: the board's end turned 45° (a diamond, half of it sticks out).
                    float s = picketWidth * 0.7071f;
                    b.Box(basePos + up * (0.04f + bh), new Vector3(picketThickness * 0.98f, s, s),
                          rot * Quaternion.Euler(45f, 0f, 0f));
                    ShiftUV(b, start, R(), R());
                }
            }
            b.ToMesh(m_Mesh);
        }

        /// <summary>Runs of fence from the blockout rails (top and bottom rail of a run give the same run).</summary>
        List<Run> FindRuns()
        {
            var runs = new List<Run>();
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "Rail") continue;
                Vector3 c = t.position; c.y = 0f;
                Vector3 d = t.forward; d.y = 0f;
                if (d.sqrMagnitude < 1e-4f) continue;
                d.Normalize();
                float half = t.lossyScale.z / 2f;
                Vector3 a = c - d * half, e = c + d * half;
                bool dup = false;
                foreach (var r in runs)
                    if ((Vector3.Distance(r.a, a) < 0.05f && Vector3.Distance(r.b, e) < 0.05f) ||
                        (Vector3.Distance(r.a, e) < 0.05f && Vector3.Distance(r.b, a) < 0.05f)) { dup = true; break; }
                if (dup) continue;
                // Outward = away from the middle of the fenced area.
                Vector3 nrm = Vector3.Cross(Vector3.up, d);
                Vector3 centre = transform.position; centre.y = 0f;
                if (Vector3.Dot(nrm, c - centre) < 0f) nrm = -nrm;
                runs.Add(new Run { a = a, b = e, outward = nrm });
            }
            return runs;
        }

        static void ShiftUV(GardenMeshBuilder b, int start, float du, float dv)
        {
            for (int k = start; k < b.UV.Count; k++) b.UV[k] += new Vector2(du, dv);
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>
        /// Weathered boards: grain lines along V, silver-grey weathering, darker streaks and a few knots.
        /// Large colour blotches so boards with different UV offsets look like different planks. Tiles.
        /// </summary>
        internal static Texture2D MakeWoodTexture(int seed)
        {
            const int w = 256, h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = "FenceWoodTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Mirror, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            var knots = new List<Vector3>();
            for (int i = 0; i < 6; i++) knots.Add(new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), 0.012f + 0.02f * (float)rng.NextDouble()));
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w, v = y / (float)h;
                    float wob = 0.03f * Mathf.PerlinNoise(ox + u * 3f, oy + v * 2f);
                    float g = Mathf.Abs(Mathf.Sin((u + wob) * Mathf.PI * 22f));
                    float grain = Mathf.Lerp(0.72f, 1f, Mathf.Pow(g, 0.4f));
                    float fine = 0.9f + 0.1f * Mathf.PerlinNoise(ox + u * 90f, oy + v * 6f);
                    float blotch = Mathf.PerlinNoise(ox + u * 2.5f, oy + v * 2.5f);   // plank-to-plank colour
                    float weather = Mathf.PerlinNoise(ox + 50f + u * 4f, oy + v * 1.5f); // grey weathering
                    float k = grain * fine * Mathf.Lerp(0.78f, 1.08f, blotch);
                    foreach (var kn in knots)
                    {
                        float dx = (u - kn.x) * 2.2f, dy = v - kn.y;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (d < kn.z) k *= Mathf.Lerp(0.45f, 0.85f, d / kn.z);
                    }
                    var warm = new Color(k, k * 0.93f, k * 0.86f);
                    var grey = new Color(k * 0.86f, k * 0.86f, k * 0.84f);
                    Color c = Color.Lerp(warm, grey, Mathf.SmoothStep(0.35f, 0.75f, weather) * 0.7f);
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
