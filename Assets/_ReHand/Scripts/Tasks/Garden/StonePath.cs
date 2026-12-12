using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Stone-tile garden path built in code, filling this object's footprint (e.g. the blockout "Path" cube:
    /// its X/Z scale = width/length): rows of square-ish sandstone slabs laid in a staggered pattern, with
    /// narrow sand joints between them, a slight bevel, tiny height/rotation differences and a different
    /// colour per slab. Turn the cube's own renderer off. Visual only: no colliders.
    /// Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class StonePath : MonoBehaviour
    {
        [SerializeField] int slabsAcross = 2;
        [Tooltip("Slab length along the path (metres); the slabs across share the width.")]
        [SerializeField] float slabLength = 0.42f;
        [SerializeField] float joint = 0.022f;
        [SerializeField] float thickness = 0.03f;
        [SerializeField] Color stone = new Color(0.80f, 0.74f, 0.63f);
        [SerializeField] Color sand = new Color(0.66f, 0.57f, 0.43f);
        [SerializeField] int seed = 5;
        [SerializeField] Material template;

        const string StoneName = "PathStones", SandName = "PathSand";
        GameObject m_Stones, m_Sand;
        Mesh m_StoneMesh, m_SandMesh;
        Material m_StoneMat, m_SandMat;
        Texture2D m_Tex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Stones, m_Sand, m_StoneMesh, m_SandMesh, m_StoneMat, m_SandMat, m_Tex })
                GardenMeshBuilder.Kill(o);
            m_Stones = m_Sand = null;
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
            if (m_Stones != null) return;
            foreach (var n in new[] { StoneName, SandName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }

            m_Tex = MakeStoneTexture(seed);
            m_StoneMat = GardenMeshBuilder.MakeMaterial(template, m_Tex, stone, 0.18f, "PathStone");
            m_SandMat = GardenMeshBuilder.MakeMaterial(template, null, sand, 0.05f, "PathSand");
            m_Stones = GardenMeshBuilder.MakeChild(transform, StoneName, out m_StoneMesh, m_StoneMat);
            m_Sand = GardenMeshBuilder.MakeChild(transform, SandName, out m_SandMesh, m_SandMat);

            // Children work in metres, from the floor under this object's centre.
            Vector3 s = transform.lossyScale;
            Vector3 inv = new Vector3(1f / Safe(s.x), 1f / Safe(s.y), 1f / Safe(s.z));
            float floorLocal = -transform.position.y; // floor (y = 0) in metres below the centre
            foreach (var go in new[] { m_Stones, m_Sand })
            {
                go.transform.localScale = inv;
                go.transform.localPosition = new Vector3(0f, floorLocal * inv.y, 0f);
            }
            float width = Mathf.Abs(s.x), length = Mathf.Abs(s.z);

            // Sand bed under the joints.
            var sb = new GardenMeshBuilder();
            sb.Box(new Vector3(0f, 0.004f, 0f), new Vector3(width, 0.008f, length), Quaternion.identity);
            sb.ToMesh(m_SandMesh);

            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            var b = new GardenMeshBuilder();
            int rows = Mathf.Max(1, Mathf.RoundToInt(length / (slabLength + joint)));
            float rowLen = length / rows;
            float across = width / slabsAcross;
            for (int r = 0; r < rows; r++)
            {
                float z = -length / 2f + rowLen * (r + 0.5f);
                // Staggered rows: every other row starts with a half slab on each side.
                bool stagger = r % 2 == 1 && slabsAcross > 1;
                int pieces = stagger ? slabsAcross + 1 : slabsAcross;
                float x0 = -width / 2f;
                for (int i = 0; i < pieces; i++)
                {
                    float w = stagger && (i == 0 || i == pieces - 1) ? across / 2f : across;
                    float cx = x0 + w / 2f;
                    x0 += w;
                    Slab(b, new Vector3(cx, 0f, z), w - joint, rowLen - joint,
                         thickness + (R() - 0.5f) * 0.006f, (R() - 0.5f) * 2f, new Vector2(R() * 3f, R() * 3f));
                }
            }
            b.ToMesh(m_StoneMesh);
        }

        /// <summary>One slab: body + slightly smaller top layer (reads as a bevelled edge), random yaw and uv shift.</summary>
        static void Slab(GardenMeshBuilder b, Vector3 c, float w, float l, float h, float yawDeg, Vector2 uvShift)
        {
            Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
            int start = b.UV.Count;
            const float bevel = 0.007f, top = 0.005f;
            b.Box(c + Vector3.up * ((h - top) / 2f), new Vector3(w, h - top, l), q, 1.6f);
            b.Box(c + Vector3.up * (h - top / 2f), new Vector3(w - 2f * bevel, top, l - 2f * bevel), q, 1.6f);
            for (int k = start; k < b.UV.Count; k++) b.UV[k] += uvShift;
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;

        /// <summary>Sandstone: soft mottling, fine grain, small dark pits and a few faint veins. Tiles (mirror).</summary>
        static Texture2D MakeStoneTexture(int seed)
        {
            const int s = 256;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                name = "PathStoneTex", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Mirror, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s, v = y / (float)s;
                    float big = Mathf.PerlinNoise(ox + u * 2.5f, oy + v * 2.5f);
                    float med = Mathf.PerlinNoise(ox + 20f + u * 10f, oy + v * 10f);
                    float k = Mathf.Lerp(0.82f, 1.08f, big) * (0.92f + 0.12f * med);
                    k *= 0.94f + 0.1f * (float)rng.NextDouble();                    // grain
                    if (Mathf.PerlinNoise(ox + 50f + u * 120f, oy + v * 120f) < 0.18f) k *= 0.8f; // pits
                    float vein = Mathf.Abs(Mathf.PerlinNoise(ox + 80f + u * 5f, oy + 10f + v * 5f) - 0.5f);
                    if (vein < 0.012f) k *= 0.88f;
                    var c = new Color(k, k * 0.98f, k * 0.95f, 1f);              // multiplied by the stone colour
                    px[y * s + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
