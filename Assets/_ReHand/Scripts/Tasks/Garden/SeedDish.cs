using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// G3 look: a small shallow clay dish full of bird seed (millet and sunflower seeds) that the patient
    /// holds on the open, palm-up hand. Pivot = bottom of the dish (FeedBirdsTask puts it on the palm).
    /// Put it on the "Seeds" object and turn the renderers of its old seed cubes off.
    /// Visual only. Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class SeedDish : MonoBehaviour
    {
        [SerializeField] float radius = 0.065f;
        [SerializeField] float rimHeight = 0.022f;
        [SerializeField] Color clay = new Color(0.72f, 0.42f, 0.26f);
        [SerializeField, Range(20, 160)] int seedCount = 90;
        [SerializeField] int seed = 3;
        [Tooltip("Templates (shader and settings are copied): dish (matte), seeds.")]
        [SerializeField] Material dishTemplate;
        [SerializeField] Material seedTemplate;

        const string DishName = "DishMesh", SeedName = "SeedMesh";
        GameObject m_Dish, m_Seeds;
        Mesh m_DishMesh, m_SeedMesh;
        Material m_DishMat, m_SeedMat;
        Texture2D m_SeedTex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        // Kept while the object is hidden/shown during play (the hand is lost and found): destroyed only here.
        void OnDestroy() => Clear();

        void OnValidate() => m_Dirty = true;

        void Update()
        {
            if (!m_Dirty) return;
            m_Dirty = false;
            Clear();
            Build();
        }

        void Clear()
        {
            foreach (Object o in new Object[] { m_Dish, m_Seeds, m_DishMesh, m_SeedMesh, m_DishMat, m_SeedMat, m_SeedTex })
                GardenMeshBuilder.Kill(o);
            m_Dish = m_Seeds = null;
        }

        void Build()
        {
            if (m_Dish != null) return;
            foreach (var n in new[] { DishName, SeedName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }
            Vector3 ls = transform.lossyScale;
            Vector3 inv = new Vector3(1f / Safe(ls.x), 1f / Safe(ls.y), 1f / Safe(ls.z));

            // ---- Dish: low clay bowl with a rounded rim, walking up the outside then down the inside. ----
            m_DishMat = GardenMeshBuilder.MakeMaterial(dishTemplate, null, clay, 0.25f, "SeedDish");
            m_Dish = GardenMeshBuilder.MakeChild(transform, DishName, out m_DishMesh, m_DishMat);
            m_Dish.transform.localScale = inv;
            float R = radius, h = rimHeight;
            var d = new GardenMeshBuilder();
            d.Lathe(new[]
            {
                new Vector2(0f, 0f), new Vector2(R * 0.55f, 0f), new Vector2(R * 0.62f, 0.003f),
                new Vector2(R * 0.85f, h * 0.45f), new Vector2(R * 0.98f, h * 0.9f), new Vector2(R, h),
                new Vector2(R * 0.94f, h * 1.02f), new Vector2(R * 0.88f, h * 0.8f), new Vector2(R * 0.7f, h * 0.35f),
                new Vector2(R * 0.4f, h * 0.2f), new Vector2(0f, h * 0.2f)
            }, 32, Vector3.zero, Quaternion.identity);
            d.ToMesh(m_DishMesh);

            // ---- Seeds: a heap of small grains in the dish (higher in the middle). ----
            m_SeedTex = MakeSeedTexture();
            m_SeedMat = GardenMeshBuilder.MakeMaterial(seedTemplate, m_SeedTex, Color.white, 0.3f, "BirdSeed");
            m_Seeds = GardenMeshBuilder.MakeChild(transform, SeedName, out m_SeedMesh, m_SeedMat);
            m_Seeds.transform.localScale = inv;
            var s = new GardenMeshBuilder();
            var rng = new System.Random(seed);
            float Rand() => (float)rng.NextDouble();
            float floor = h * 0.2f;
            for (int i = 0; i < seedCount; i++)
            {
                float r = Mathf.Sqrt(Rand()) * R * 0.78f;
                float a = Rand() * Mathf.PI * 2f;
                float heap = (1f - r / (R * 0.8f)) * h * 0.55f;          // heap: higher in the middle
                Vector3 p = new Vector3(Mathf.Cos(a) * r, floor + 0.002f + heap * Rand(), Mathf.Sin(a) * r);
                bool sunflower = Rand() < 0.25f;
                float len = sunflower ? 0.011f : 0.0045f;
                float wid = sunflower ? 0.0035f : 0.0028f;
                Quaternion rot = Quaternion.Euler(80f + Rand() * 20f, Rand() * 360f, Rand() * 30f);
                int start = s.V.Count;
                s.Lathe(new[]
                {
                    new Vector2(0f, 0f), new Vector2(wid * 0.7f, len * 0.15f), new Vector2(wid, len * 0.5f),
                    new Vector2(wid * 0.7f, len * 0.85f), new Vector2(0f, len)
                }, 5, p - rot * Vector3.up * (len * 0.5f), rot);
                // uv column: 0 = millet (pale gold), 1 = sunflower (dark with stripes)
                float u = sunflower ? 0.75f : 0.25f;
                for (int k = start; k < s.V.Count; k++) s.UV[k] = new Vector2(u, s.UV[k].y);
            }
            s.ToMesh(m_SeedMesh);
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>Left half: millet (pale gold). Right half: sunflower seed (dark grey with light stripes along v).</summary>
        static Texture2D MakeSeedTexture()
        {
            const int w = 8, hgt = 16;
            var tex = new Texture2D(w, hgt, TextureFormat.RGBA32, false)
            {
                name = "SeedTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave
            };
            var px = new Color[w * hgt];
            for (int y = 0; y < hgt; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = y / (hgt - 1f);
                    Color c = x < w / 2
                        ? Color.Lerp(new Color(0.78f, 0.62f, 0.30f), new Color(0.90f, 0.78f, 0.45f), v)
                        : ((x % 2 == 0) ? new Color(0.20f, 0.19f, 0.18f) : new Color(0.75f, 0.73f, 0.68f));
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }
    }
}
