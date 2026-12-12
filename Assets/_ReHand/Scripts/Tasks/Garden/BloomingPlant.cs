using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Potted rose that grows with water: growth 0 = small sprout with a closed green bud;
    /// while it is watered the stem gets taller, the leaves bigger, the bud colours; near full it opens
    /// into a rose (five rings of rounded petals: outer ones open wide, inner ones stay cupped) and, when it is
    /// fully open, it "pops" bigger once and settles at its full size.
    /// The open rose tilts toward the main camera: the seated patient looks at it from only ~17° above,
    /// where a flat flower would be seen edge-on.
    /// WaterPlantsTask calls SetGrowth(fill) each frame; the plant eases smoothly toward that value.
    /// In edit mode it shows 'previewGrowth' (1 = open flower) so it can be seen in the Scene view.
    /// Pivot = soil surface. Built in code, never saved in the scene. Visual only: no colliders.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class BloomingPlant : MonoBehaviour
    {
        [Header("Flower")]
        [SerializeField] Color petalColor = new Color(0.86f, 0.12f, 0.16f);
        [SerializeField] Color centreColor = new Color(1f, 0.8f, 0.15f);
        [SerializeField, Range(4, 9)] int petalsPerRing = 7;
        [SerializeField] int seed = 1;
        [SerializeField] Material template;

        [Header("Growth")]
        [Tooltip("Shown in edit mode (and in Play mode until the task sets the growth).")]
        [SerializeField, Range(0f, 1f)] float previewGrowth = 1f;
        [Tooltip("How fast the plant follows the water (growth per second).")]
        [SerializeField] float growSpeed = 1.2f;

        [Header("Sizes at full growth (metres)")]
        [SerializeField] float stemHeight = 0.2f;
        [SerializeField] float petalLength = 0.075f;
        [Tooltip("Size of the open rose relative to the bud stage.")]
        [SerializeField] float bloomScale = 1.15f;
        [Tooltip("How far the open rose tilts toward the viewer (degrees).")]
        [SerializeField] float faceViewerTilt = 35f;

        static readonly Color BudGreen = new Color(0.35f, 0.55f, 0.2f);
        static readonly Color LeafGreen = new Color(0.22f, 0.48f, 0.16f);

        const string RootName = "PlantVisual";
        GameObject m_Root;
        Transform m_Stem, m_Leaves, m_Head;
        // Petal rings from outside to inside: scale, petal count, yaw offset, pitch when open
        // (pitch -90 = pointing straight up = closed bud, 0 = flat).
        static readonly (float scale, int count, float yaw, float openPitch)[] Rings =
        {
            (1.00f, 6, 0f, -22f), (0.82f, 6, 30f, -45f), (0.64f, 5, 15f, -62f), (0.48f, 5, 50f, -76f), (0.34f, 4, 10f, -84f)
        };
        const float ClosedPitch = -86f;
        Transform[][] m_Rings;
        Mesh m_StemMesh, m_LeafMesh, m_PetalMesh, m_CentreMesh;
        Material m_GreenMat, m_PetalMat, m_InnerPetalMat, m_CentreMat;
        float m_Open;
        float m_Growth = -1f, m_Target;
        bool m_TargetSet, m_Dirty;
        float m_PopTime = -1f; // Time.time when the rose became fully open (for the "pop")

        /// <summary>True once the rose is fully open (and its pop has played).</summary>
        public bool IsFullyOpen => m_Growth >= 1f && (m_PopTime < 0f || Time.time - m_PopTime > PopSeconds);
        const float PopSeconds = 0.8f;

        /// <summary>0..1. 'instant' jumps there (used when a task restarts).</summary>
        public void SetGrowth(float growth, bool instant = false)
        {
            m_Target = Mathf.Clamp01(growth);
            m_TargetSet = true;
            if (instant || m_Growth < 0f || m_Target < m_Growth - 0.3f) { m_Growth = m_Target; m_PopTime = -1f; Apply(); }
        }

        void OnEnable()
        {
            Build();
            if (!m_TargetSet) m_Target = previewGrowth;
            if (m_Growth < 0f) m_Growth = m_Target;
            Apply();
        }

        void OnDisable()
        {
            GardenMeshBuilder.Kill(m_Root);
            foreach (Object o in new Object[] { m_StemMesh, m_LeafMesh, m_PetalMesh, m_CentreMesh, m_GreenMat, m_PetalMat, m_InnerPetalMat, m_CentreMat })
                GardenMeshBuilder.Kill(o);
            m_Root = null;
        }

        void OnValidate() => m_Dirty = true;

        void Update()
        {
            if (m_Dirty)
            {
                m_Dirty = false;
                OnDisable();
                Build();
                if (!Application.isPlaying) m_Growth = m_Target = previewGrowth;
                Apply();
            }
            if (!Application.isPlaying || m_Root == null) return;
            if (!Mathf.Approximately(m_Growth, m_Target))
            {
                m_Growth = Mathf.MoveTowards(m_Growth, m_Target, growSpeed * Time.deltaTime);
                if (m_Growth >= 1f) m_PopTime = Time.time; // just opened fully: play the pop
                Apply();
            }
            else if (m_Growth >= 1f)
            {
                // Pop: grows past full size and settles; afterwards a very slight breathing.
                float t = m_PopTime < 0f ? 99f : Time.time - m_PopTime;
                float pop = t < PopSeconds ? 1f + 0.3f * Mathf.Sin(Mathf.PI * t / PopSeconds) * (1f - t / PopSeconds) : 1f;
                float breath = 1f + 0.015f * Mathf.Sin(Time.time * 2.2f + seed);
                m_Head.localScale = Vector3.one * (bloomScale * pop * breath);
            }
            FaceViewer(); // the patient's head moves: keep the rose turned toward them
        }

        // ---------- Build ----------

        void Build()
        {
            if (m_Root != null) return;
            var old = transform.Find(RootName);
            if (old != null) GardenMeshBuilder.Kill(old.gameObject);

            m_GreenMat = GardenMeshBuilder.MakeMaterial(template, null, LeafGreen, 0.25f, "PlantGreen");
            m_PetalMat = GardenMeshBuilder.MakeMaterial(template, null, petalColor, 0.35f, "Petal");
            m_InnerPetalMat = GardenMeshBuilder.MakeMaterial(template, null, petalColor * 0.75f, 0.35f, "PetalInner");
            m_CentreMat = GardenMeshBuilder.MakeMaterial(template, null, centreColor, 0.2f, "FlowerCentre");

            m_Root = new GameObject(RootName) { hideFlags = HideFlags.DontSave };
            m_Root.transform.SetParent(transform, false);
            // Undo any scale on the plant object so sizes are in metres.
            Vector3 s = transform.lossyScale;
            m_Root.transform.localScale = new Vector3(1f / Safe(s.x), 1f / Safe(s.y), 1f / Safe(s.z));

            var rng = new System.Random(seed);

            // Stem: unit-height tube, scaled in Y by the growth.
            var b = new GardenMeshBuilder();
            b.TurnedRod(Vector3.zero, Vector3.up, new[] { new Vector2(0f, 0.0045f), new Vector2(1f, 0.0035f) }, 6, 1f);
            m_Stem = GardenMeshBuilder.MakeChild(m_Root.transform, "Stem", out m_StemMesh, m_GreenMat).transform;
            b.ToMesh(m_StemMesh);

            // Leaves: 5 cupped, pointed leaves arching out from the base.
            b = new GardenMeshBuilder();
            for (int i = 0; i < 5; i++)
            {
                float yaw = i * 72f + (float)rng.NextDouble() * 20f;
                Quaternion q = Quaternion.Euler(0f, yaw, 0f);
                float len = 0.06f + 0.02f * (float)rng.NextDouble();
                float lift = 0.35f + 0.2f * (float)rng.NextDouble();
                b.Sheet2((u, v) =>
                {
                    float width = 0.018f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(v * 0.95f + 0.05f));
                    float x = (u - 0.5f) * 2f * width;
                    float z = v * len;
                    float y = lift * z - 0.9f * z * z / len * 0.5f + 0.25f * Mathf.Abs(x); // arch + cupped edges
                    return q * new Vector3(x, y + 0.005f, z);
                }, 2, 6);
            }
            m_Leaves = GardenMeshBuilder.MakeChild(m_Root.transform, "Leaves", out m_LeafMesh, m_GreenMat).transform;
            b.ToMesh(m_LeafMesh);

            // Head at the top of the stem: centre dome + rings of petals (each petal its own pivot).
            m_Head = new GameObject("Head") { hideFlags = HideFlags.DontSave }.transform;
            m_Head.SetParent(m_Root.transform, false);

            b = new GardenMeshBuilder();
            b.Lathe(new[] { new Vector2(0f, -0.004f), new Vector2(0.012f, -0.002f), new Vector2(0.011f, 0.004f), new Vector2(0.006f, 0.008f), new Vector2(0f, 0.009f) },
                    12, Vector3.zero, Quaternion.identity);
            GardenMeshBuilder.MakeChild(m_Head, "Centre", out m_CentreMesh, m_CentreMat);
            b.ToMesh(m_CentreMesh);

            // One petal mesh shared by all petals: pivot at its base, pointing +Z, cupped upward (+Y).
            b = new GardenMeshBuilder();
            float L = petalLength;
            // Rose petal: narrow base, wide rounded top, cupped across, the top edge rolling outward.
            b.Sheet2((u, v) =>
            {
                float maxW = 0.4f * L;
                float width = v < 0.6f ? maxW * (0.25f + 0.75f * Mathf.Sin(Mathf.PI * 0.5f * v / 0.6f))
                                       : maxW * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((v - 0.6f) / 0.42f, 2f)));
                float x = (u - 0.5f) * 2f * width;
                float z = v * L;
                float roll = Mathf.Max(0f, v - 0.55f);
                float y = 2.2f * x * x / L - 1.6f * L * roll * roll;
                return new Vector3(x, y, z);
            }, 4, 7);
            m_PetalMesh = b.ToMesh(new Mesh { name = "Petal", hideFlags = HideFlags.DontSave });

            m_Rings = new Transform[Rings.Length][];
            for (int r = 0; r < Rings.Length; r++)
            {
                int count = r == 0 ? petalsPerRing : Rings[r].count;
                m_Rings[r] = MakeRing("Ring" + r, Rings[r].yaw, Rings[r].scale, count, r >= 2 ? m_InnerPetalMat : m_PetalMat);
            }
        }

        Transform[] MakeRing(string name, float yawOffset, float scale, int count, Material mat)
        {
            var ring = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                var pivot = new GameObject(name) { hideFlags = HideFlags.DontSave }.transform;
                pivot.SetParent(m_Head, false);
                pivot.localScale = Vector3.one * scale;
                pivot.localRotation = Quaternion.Euler(0f, yawOffset + i * 360f / count, 0f);
                var petal = new GameObject("Petal") { hideFlags = HideFlags.DontSave };
                petal.transform.SetParent(pivot, false);
                petal.AddComponent<MeshFilter>().sharedMesh = m_PetalMesh;
                petal.AddComponent<MeshRenderer>().sharedMaterial = mat;
                ring[i] = petal.transform;
            }
            return ring;
        }

        // ---------- Growth → shape ----------

        void Apply()
        {
            if (m_Root == null) return;
            float g = Mathf.Clamp01(m_Growth);
            float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 1f, g));
            m_Open = open;
            float colour = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.85f, g));

            float h = Mathf.Lerp(0.04f, stemHeight, g);
            m_Stem.localScale = new Vector3(1.4f, h, 1.4f);
            m_Leaves.localScale = Vector3.one * Mathf.Lerp(0.6f, 1.5f, g);
            m_Head.localPosition = Vector3.up * h;
            m_Head.localScale = Vector3.one * Mathf.Lerp(0.3f, bloomScale, g);

            // Petals: closed bud = all pointing up; open rose = outer rings wide, inner rings still cupped.
            for (int r = 0; r < m_Rings.Length; r++)
            {
                float pitch = Mathf.Lerp(ClosedPitch, Rings[r].openPitch, open);
                foreach (var p in m_Rings[r]) p.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }
            FaceViewer();

            m_PetalMat.SetColor("_BaseColor", Color.Lerp(BudGreen, petalColor, colour));
            m_InnerPetalMat.SetColor("_BaseColor", Color.Lerp(BudGreen, petalColor * 0.75f, colour));
            m_CentreMat.SetColor("_BaseColor", Color.Lerp(BudGreen, centreColor, open));
        }

        /// <summary>Tilts the flower head toward the main camera, more as it opens (a bud stays upright).</summary>
        void FaceViewer()
        {
            if (m_Head == null) return;
            var cam = Camera.main;
            Vector3 to = cam != null ? cam.transform.position - m_Head.position : -transform.forward;
            to.y = 0f;
            if (to.sqrMagnitude < 1e-6f) { m_Head.rotation = transform.rotation; return; }
            Vector3 axis = Vector3.Cross(Vector3.up, to.normalized);
            m_Head.rotation = Quaternion.AngleAxis(faceViewerTilt * m_Open, axis) * transform.rotation;
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;
    }
}
