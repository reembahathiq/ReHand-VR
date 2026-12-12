using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Antique wooden chair built in code: turned legs with beads and ball feet, back posts with finials,
    /// turned stretchers, a seat board on an apron, an arched crest rail and turned spindles.
    /// Dark aged walnut with a wood-grain texture and a light varnish.
    /// Pivot = floor under the centre of the seat; +Z = the front (the way the patient faces).
    /// The mesh is generated on enable (edit mode too) and never saved in the scene. Visual only: no colliders.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class AntiqueChair : MonoBehaviour
    {
        [Header("Size (metres)")]
        [SerializeField] float seatHeight = 0.45f;
        [SerializeField] float seatWidth = 0.46f;
        [SerializeField] float seatDepth = 0.42f;
        [SerializeField] float backTop = 0.98f;

        [Header("Look")]
        [SerializeField] Color woodTint = new Color(0.55f, 0.36f, 0.22f);
        [SerializeField, Range(0f, 1f)] float varnish = 0.35f;
        [SerializeField] Material woodTemplate;

        const string ChildName = "ChairMesh";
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

            m_Tex = MakeWoodTexture();
            m_Mat = GardenMeshBuilder.MakeMaterial(woodTemplate, m_Tex, woodTint, varnish, "AntiqueWood");
            m_Child = GardenMeshBuilder.MakeChild(transform, ChildName, out m_Mesh, m_Mat);

            var b = new GardenMeshBuilder();
            float hw = seatWidth / 2f - 0.03f, hd = seatDepth / 2f - 0.03f;
            float seatTop = seatHeight, seatBottom = seatHeight - 0.035f;

            // Seat board with a slight overhang, and the apron below it.
            b.Box(new Vector3(0f, seatTop - 0.0175f, 0.01f), new Vector3(seatWidth + 0.02f, 0.035f, seatDepth + 0.03f), Quaternion.identity);
            float apronY = seatBottom - 0.035f;
            b.Box(new Vector3(0f, apronY, hd), new Vector3(hw * 2f, 0.07f, 0.02f), Quaternion.identity);
            b.Box(new Vector3(0f, apronY, -hd), new Vector3(hw * 2f, 0.07f, 0.02f), Quaternion.identity);
            b.Box(new Vector3(hw, apronY, 0f), new Vector3(0.02f, 0.07f, hd * 2f), Quaternion.identity);
            b.Box(new Vector3(-hw, apronY, 0f), new Vector3(0.02f, 0.07f, hd * 2f), Quaternion.identity);

            // Front legs: ball foot, slim neck, vase shape, bead ring, square-ish top under the seat.
            var frontLeg = new List<Vector2>
            {
                new Vector2(0.00f, 0.019f), new Vector2(0.04f, 0.026f), new Vector2(0.09f, 0.016f), new Vector2(0.13f, 0.016f),
                new Vector2(0.30f, 0.024f), new Vector2(0.50f, 0.017f), new Vector2(0.60f, 0.017f), new Vector2(0.64f, 0.026f),
                new Vector2(0.68f, 0.017f), new Vector2(0.72f, 0.022f), new Vector2(1.00f, 0.022f)
            };
            foreach (float x in new[] { -hw, hw })
                b.TurnedRod(new Vector3(x, 0f, hd), new Vector3(x, seatBottom, hd), frontLeg, 12);

            // Back legs continue up as posts, leaning back a little, with a ball finial.
            var backPost = new List<Vector2>
            {
                new Vector2(0.00f, 0.020f), new Vector2(0.03f, 0.024f), new Vector2(0.06f, 0.018f), new Vector2(0.40f, 0.020f),
                new Vector2(0.43f, 0.026f), new Vector2(0.46f, 0.018f), new Vector2(0.88f, 0.016f), new Vector2(0.90f, 0.022f),
                new Vector2(0.92f, 0.014f), new Vector2(0.96f, 0.026f), new Vector2(0.99f, 0.012f), new Vector2(1.00f, 0.004f)
            };
            float lean = 0.07f;
            Vector3 PostAt(float x, float y) => new Vector3(x, y, -hd - lean * Mathf.Clamp01((y - seatHeight) / (backTop - seatHeight)));
            foreach (float x in new[] { -hw, hw })
            {
                // Straight below the seat, leaning above it.
                b.TurnedRod(new Vector3(x, 0f, -hd), new Vector3(x, seatHeight, -hd),
                    new List<Vector2> { new Vector2(0f, 0.020f), new Vector2(0.06f, 0.024f), new Vector2(0.10f, 0.018f), new Vector2(1f, 0.020f) }, 12);
                b.TurnedRod(PostAt(x, seatHeight), PostAt(x, backTop + 0.04f), backPost, 12);
            }

            // Turned stretchers: H-frame low between the legs.
            var stretcher = new List<Vector2>
            {
                new Vector2(0f, 0.010f), new Vector2(0.3f, 0.013f), new Vector2(0.45f, 0.016f), new Vector2(0.5f, 0.012f),
                new Vector2(0.55f, 0.016f), new Vector2(0.7f, 0.013f), new Vector2(1f, 0.010f)
            };
            b.TurnedRod(new Vector3(-hw, 0.15f, hd), new Vector3(-hw, 0.15f, -hd), stretcher, 8);
            b.TurnedRod(new Vector3(hw, 0.15f, hd), new Vector3(hw, 0.15f, -hd), stretcher, 8);
            b.TurnedRod(new Vector3(-hw, 0.2f, hd), new Vector3(hw, 0.2f, hd), stretcher, 8);
            b.TurnedRod(new Vector3(-hw, 0.15f, 0f), new Vector3(hw, 0.15f, 0f), stretcher, 8);

            // Back: lower rail, arched crest rail, four turned spindles between them.
            float lowY = seatHeight + 0.09f, crestY = backTop - 0.07f;
            Vector3 lowL = PostAt(-hw, lowY), lowR = PostAt(hw, lowY);
            b.Box((lowL + lowR) / 2f, new Vector3(hw * 2f, 0.04f, 0.022f), Quaternion.Euler(-Mathf.Atan2(lean, backTop - seatHeight) * Mathf.Rad2Deg, 0f, 0f));
            const int crestSegs = 10;
            for (int i = 0; i < crestSegs; i++)
            {
                float t0 = i / (float)crestSegs, t1 = (i + 1f) / crestSegs;
                Vector3 p0 = CrestPoint(t0), p1 = CrestPoint(t1);
                Vector3 mid = (p0 + p1) / 2f;
                float height = 0.07f + 0.02f * Mathf.Sin(Mathf.PI * (t0 + t1) / 2f);
                b.Box(mid, new Vector3(Vector3.Distance(p0, p1) + 0.004f, height, 0.026f),
                      Quaternion.LookRotation(Vector3.Cross(p1 - p0, Vector3.up).normalized * -1f, Vector3.up));
            }
            var spindle = new List<Vector2>
            {
                new Vector2(0f, 0.009f), new Vector2(0.15f, 0.012f), new Vector2(0.45f, 0.016f), new Vector2(0.5f, 0.019f),
                new Vector2(0.55f, 0.016f), new Vector2(0.85f, 0.012f), new Vector2(1f, 0.009f)
            };
            for (int i = 1; i <= 4; i++)
            {
                float t = i / 5f;
                Vector3 bottom = Vector3.Lerp(lowL, lowR, t) + Vector3.up * 0.02f;
                Vector3 top = CrestPoint(t) - Vector3.up * 0.03f;
                b.TurnedRod(bottom, top, spindle, 8);
            }

            b.ToMesh(m_Mesh);

            // Crest rail: arches up in the middle and bows backward slightly.
            Vector3 CrestPoint(float t)
            {
                Vector3 p = Vector3.Lerp(PostAt(-hw, crestY), PostAt(hw, crestY), t);
                return p + Vector3.up * (0.035f * Mathf.Sin(Mathf.PI * t)) - Vector3.forward * (0.03f * Mathf.Sin(Mathf.PI * t));
            }
        }

        /// <summary>Aged wood: wavy dark grain lines along V, pores and slight blotches. Tiles in both directions.</summary>
        static Texture2D MakeWoodTexture()
        {
            const int w = 128, h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = "AntiqueWoodTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontSave
            };
            var rng = new System.Random(11);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w, v = y / (float)h;
                    // Grain: stripes across U that wobble along V (whole periods so it tiles).
                    float wobble = 0.04f * Mathf.Sin(v * Mathf.PI * 2f * 3f + u * 6f) + 0.02f * Mathf.Sin(v * Mathf.PI * 2f * 7f);
                    float g = Mathf.Abs(Mathf.Sin((u + wobble) * Mathf.PI * 14f));
                    float grain = Mathf.Lerp(0.62f, 1f, Mathf.Pow(g, 0.35f));
                    float blotch = 0.92f + 0.08f * Mathf.Sin(u * Mathf.PI * 2f) * Mathf.Sin(v * Mathf.PI * 4f);
                    float pore = rng.NextDouble() < 0.025 ? 0.7f : 1f;
                    float k = grain * blotch * pore * (0.9f + 0.1f * (float)rng.NextDouble());
                    px[y * w + x] = new Color(k, k * 0.97f, k * 0.93f, 1f); // multiplied by the wood tint
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
