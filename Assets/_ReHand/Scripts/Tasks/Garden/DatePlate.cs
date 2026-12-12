using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// G2 serving place for the picked dates: a round ceramic plate (cream glaze, painted blue-green bands and
    /// a flower in the middle, low rim, foot ring) on a small round wooden side table with a turned pedestal
    /// and three feet. Pivot = top of the table (the plate sits on it); the table goes down to the floor.
    /// Put it on the drop-zone parent (the old "Basket"): keep its colliders (hidden) for the physics, the
    /// MultiDropZone trigger stays as it is. Visual only. Built on enable (edit mode too), never saved.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class DatePlate : MonoBehaviour
    {
        [Header("Plate (metres)")]
        [SerializeField] float plateRadius = 0.19f;
        [SerializeField] float rimHeight = 0.035f;
        [SerializeField] Color glaze = new Color(0.95f, 0.92f, 0.84f);
        [SerializeField] Color paint = new Color(0.12f, 0.36f, 0.52f);
        [SerializeField] Color accent = new Color(0.20f, 0.52f, 0.42f);

        [Header("Table")]
        [SerializeField] bool table = true;
        [SerializeField] float tableRadius = 0.25f;
        [SerializeField] Color woodTint = new Color(0.62f, 0.42f, 0.27f);

        [SerializeField] int seed = 4;
        [Tooltip("Templates (shader and settings are copied): plate (glossy), table (wood).")]
        [SerializeField] Material plateTemplate;
        [SerializeField] Material woodTemplate;

        const string PlateName = "PlateMesh", TableName = "TableMesh";
        GameObject m_Plate, m_Table;
        Mesh m_PlateMesh, m_TableMesh;
        Material m_PlateMat, m_TableMat;
        Texture2D m_PlateTex, m_WoodTex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Plate, m_Table, m_PlateMesh, m_TableMesh, m_PlateMat, m_TableMat, m_PlateTex, m_WoodTex })
                GardenMeshBuilder.Kill(o);
            m_Plate = m_Table = null;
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
            if (m_Plate != null) return;
            foreach (var n in new[] { PlateName, TableName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }
            Vector3 ls = transform.lossyScale;
            Vector3 inv = new Vector3(1f / Safe(ls.x), 1f / Safe(ls.y), 1f / Safe(ls.z));

            // ---- Plate: one lathe, uv u = radius (0 centre .. 1 outer edge) so the painted rings follow it. ----
            m_PlateTex = MakePlateTexture(glaze, paint, accent);
            m_PlateMat = GardenMeshBuilder.MakeMaterial(plateTemplate, m_PlateTex, Color.white, 0.8f, "DatePlate");
            m_Plate = GardenMeshBuilder.MakeChild(transform, PlateName, out m_PlateMesh, m_PlateMat);
            m_Plate.transform.localScale = inv;
            {
                float R = plateRadius, h = rimHeight;
                // Walk up the outside (foot ring, underside, rim) then back over the top (rim lip, well) to the centre.
                var prof = new[]
                {
                    new Vector2(0f, 0.004f), new Vector2(R * 0.5f, 0.004f), new Vector2(R * 0.52f, 0f),
                    new Vector2(R * 0.56f, 0f), new Vector2(R * 0.58f, 0.006f), new Vector2(R * 0.8f, 0.012f),
                    new Vector2(R * 0.97f, h - 0.006f), new Vector2(R, h - 0.002f), new Vector2(R * 0.99f, h),
                    new Vector2(R * 0.95f, h - 0.002f), new Vector2(R * 0.74f, 0.017f), new Vector2(R * 0.66f, 0.014f),
                    new Vector2(R * 0.3f, 0.013f), new Vector2(0f, 0.013f)
                };
                var b = new GardenMeshBuilder();
                int start = b.V.Count;
                b.Lathe(prof, 48, Vector3.zero, Quaternion.identity);
                // Planar uv from above: the texture is a round plate seen from the top.
                for (int k = start; k < b.V.Count; k++)
                    b.UV[k] = new Vector2(0.5f + b.V[k].x / (2f * R), 0.5f + b.V[k].z / (2f * R));
                b.ToMesh(m_PlateMesh);
            }

            // ---- Table: round top with a moulded edge, turned pedestal, three curved feet. ----
            if (table)
            {
                m_WoodTex = WoodenFence.MakeWoodTexture(seed);
                m_TableMat = GardenMeshBuilder.MakeMaterial(woodTemplate, m_WoodTex, woodTint, 0.35f, "PlateTable");
                m_Table = GardenMeshBuilder.MakeChild(transform, TableName, out m_TableMesh, m_TableMat);
                m_Table.transform.localScale = inv;
                float floor = -transform.position.y;          // floor (world y = 0) in local metres
                float T = tableRadius;
                var b = new GardenMeshBuilder();
                b.Lathe(new[]
                {
                    new Vector2(0f, -0.03f), new Vector2(T - 0.03f, -0.03f), new Vector2(T - 0.01f, -0.025f),
                    new Vector2(T, -0.012f), new Vector2(T - 0.004f, -0.004f), new Vector2(T - 0.012f, 0f), new Vector2(0f, 0f)
                }, 40, Vector3.zero, Quaternion.identity, 3f);
                float top = -0.03f, footY = floor + 0.06f;
                float H = top - footY;
                // Turned pedestal (vase shape with rings), from the feet up to the top.
                b.Lathe(new[]
                {
                    new Vector2(0f, 0f), new Vector2(0.06f, 0f), new Vector2(0.06f, 0.03f), new Vector2(0.045f, 0.045f),
                    new Vector2(0.055f, H * 0.18f), new Vector2(0.032f, H * 0.42f), new Vector2(0.025f, H * 0.62f),
                    new Vector2(0.038f, H * 0.7f), new Vector2(0.025f, H * 0.76f), new Vector2(0.028f, H * 0.92f),
                    new Vector2(0.05f, H * 0.96f), new Vector2(0.05f, H), new Vector2(0f, H)
                }, 16, new Vector3(0f, footY, 0f), Quaternion.identity, 2f);
                // Three feet: curved boxes sloping down to small pads on the floor.
                for (int i = 0; i < 3; i++)
                {
                    Quaternion yaw = Quaternion.Euler(0f, i * 120f + 30f, 0f);
                    Vector3 dir = yaw * Vector3.forward;
                    Vector3 a = new Vector3(0f, footY + 0.05f, 0f) + dir * 0.04f;
                    Vector3 c = new Vector3(0f, floor + 0.012f, 0f) + dir * (T * 0.8f);
                    Vector3 d = c - a;
                    b.Box((a + c) / 2f, new Vector3(0.035f, 0.03f, d.magnitude), Quaternion.LookRotation(d, Vector3.up), 3f);
                    b.Box(c + Vector3.up * -0.002f, new Vector3(0.05f, 0.022f, 0.06f), yaw, 3f);
                }
                b.ToMesh(m_TableMesh);
            }
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>
        /// Plate seen from above (512²): cream glaze with a faint crackle, a painted blue band on the rim with
        /// small leaves, a thin green ring, and an eight-petal flower in the centre. Outside the circle = glaze
        /// (the underside).
        /// </summary>
        static Texture2D MakePlateTexture(Color glaze, Color paint, Color accent)
        {
            const int s = 512;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                name = "DatePlateTex", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4, hideFlags = HideFlags.DontSave
            };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float u = (x + 0.5f) / s * 2f - 1f, v = (y + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);            // 0 centre .. 1 edge of the plate
                    float a = Mathf.Atan2(v, u);
                    Color c = glaze * (0.97f + 0.03f * Mathf.PerlinNoise(u * 9f + 3f, v * 9f + 5f));
                    // Rim band (on the sloping rim) with a wavy inner edge and leaves.
                    float wave = 0.015f * Mathf.Sin(a * 16f);
                    if (r > 0.80f + wave && r < 0.93f) c = Color.Lerp(c, paint, 0.9f);
                    if (r > 0.84f && r < 0.89f)
                    {
                        float leaf = Mathf.Abs(Mathf.Sin(a * 16f + 1.57f));
                        if (leaf > 0.85f) c = glaze;               // small light leaves inside the band
                    }
                    if (Mathf.Abs(r - 0.955f) < 0.008f) c = Color.Lerp(c, paint, 0.8f);   // thin line at the lip
                    if (Mathf.Abs(r - 0.70f) < 0.01f) c = Color.Lerp(c, accent, 0.85f);   // green ring around the well
                    // Centre flower: eight petals, a dot in the middle.
                    float petal = 0.22f + 0.1f * Mathf.Cos(a * 8f);
                    if (r < petal && r > 0.06f) c = Color.Lerp(c, accent, 0.75f * Mathf.SmoothStep(petal, petal - 0.03f, r));
                    if (r < 0.06f) c = Color.Lerp(c, paint, 0.9f);
                    if (Mathf.Abs(r - 0.36f) < 0.006f) c = Color.Lerp(c, paint, 0.6f);
                    c.a = 1f;
                    px[y * s + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
