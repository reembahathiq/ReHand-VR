using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Wooden garden gate that matches WoodenFence (same weathered wood, board size and rail heights):
    /// two taller gate posts with caps, a gate of pointed boards whose tops follow a gentle arch,
    /// two rails and a diagonal brace behind them, black iron hinges and a ring latch.
    /// Pivot = floor at the middle of the opening; local X = across the opening, +Z = outside of the garden.
    /// Visual only (no colliders). Built on enable (edit mode too), never saved in the scene.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class GardenGate : MonoBehaviour
    {
        [Header("Size (metres)")]
        [Tooltip("Distance between the centres of the two gate posts (the fence opening).")]
        [SerializeField] float opening = 1.0f;
        [Tooltip("Shift of the gate line along local Z (to sit on the fence line).")]
        [SerializeField] float lineOffset = 0.03f;
        [SerializeField] float postSize = 0.1f;
        [SerializeField] float postHeight = 1.05f;
        [SerializeField] float boardHeight = 0.78f;
        [SerializeField] float archRise = 0.12f;
        [SerializeField] float boardWidth = 0.085f;
        [SerializeField] float boardGap = 0.03f;
        [SerializeField] float boardThickness = 0.018f;
        [SerializeField] float railHeightLow = 0.22f;
        [SerializeField] float railHeightHigh = 0.62f;

        [Header("Look")]
        [SerializeField] Color woodTint = new Color(0.72f, 0.58f, 0.43f);
        [SerializeField] Color iron = new Color(0.12f, 0.12f, 0.12f);
        [SerializeField] int seed = 3;
        [SerializeField] Material template;

        const string WoodName = "GateWood", IronName = "GateIron";
        GameObject m_Wood, m_Iron;
        Mesh m_WoodMesh, m_IronMesh;
        Material m_WoodMat, m_IronMat;
        Texture2D m_Tex;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Wood, m_Iron, m_WoodMesh, m_IronMesh, m_WoodMat, m_IronMat, m_Tex })
                GardenMeshBuilder.Kill(o);
            m_Wood = m_Iron = null;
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
            if (m_Wood != null) return;
            foreach (var n in new[] { WoodName, IronName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }

            m_Tex = WoodenFence.MakeWoodTexture(seed);
            m_WoodMat = GardenMeshBuilder.MakeMaterial(template, m_Tex, woodTint, 0.12f, "GateWood");
            m_IronMat = GardenMeshBuilder.MakeMaterial(template, null, iron, 0.45f, "GateIron");
            if (m_IronMat.HasProperty("_Metallic")) m_IronMat.SetFloat("_Metallic", 0.7f);
            m_Wood = GardenMeshBuilder.MakeChild(transform, WoodName, out m_WoodMesh, m_WoodMat);
            m_Iron = GardenMeshBuilder.MakeChild(transform, IronName, out m_IronMesh, m_IronMat);
            Vector3 ls = transform.lossyScale;
            m_Wood.transform.localScale = m_Iron.transform.localScale = new Vector3(1f / Safe(ls.x), 1f / Safe(ls.y), 1f / Safe(ls.z));

            var rng = new System.Random(seed + 11);
            float R() => (float)rng.NextDouble();
            var w = new GardenMeshBuilder();
            var fe = new GardenMeshBuilder();
            float z0 = lineOffset;
            float half = opening / 2f;

            // Gate posts: taller and thicker than the fence posts, with a flat cap and a ball on top.
            foreach (float x in new[] { -half, half })
            {
                Vector3 p = new Vector3(x, 0f, z0);
                int s0 = w.UV.Count;
                w.Box(p + Vector3.up * (postHeight / 2f), new Vector3(postSize, postHeight, postSize), Quaternion.identity);
                w.Box(p + Vector3.up * (postHeight + 0.012f), new Vector3(postSize + 0.03f, 0.024f, postSize + 0.03f), Quaternion.identity);
                w.Lathe(new[]
                {
                    new Vector2(0f, 0f), new Vector2(0.018f, 0f), new Vector2(0.014f, 0.012f), new Vector2(0.032f, 0.04f),
                    new Vector2(0.03f, 0.06f), new Vector2(0.016f, 0.076f), new Vector2(0f, 0.08f)
                }, 12, p + Vector3.up * (postHeight + 0.024f), Quaternion.identity, 2f);
                Shift(w, s0, R(), R());
            }

            // Gate leaf between the posts.
            float leafW = opening - postSize - 0.02f;
            float railT = 0.03f, railH = 0.07f;
            float zRail = z0, zBoard = z0 + railT / 2f + boardThickness / 2f + 0.001f;
            foreach (float y in new[] { railHeightLow, railHeightHigh })
            {
                int s0 = w.UV.Count;
                w.Box(new Vector3(0f, y, zRail), new Vector3(leafW, railH, railT), Quaternion.identity);
                Shift(w, s0, R(), R());
            }
            // Diagonal brace from the lower rail at the hinge side (-X) up to the upper rail at the latch side.
            {
                Vector3 a = new Vector3(-leafW / 2f + 0.06f, railHeightLow + railH / 2f, zRail);
                Vector3 c = new Vector3(leafW / 2f - 0.06f, railHeightHigh - railH / 2f, zRail);
                Vector3 d = c - a;
                float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                int s0 = w.UV.Count;
                w.Box((a + c) / 2f, new Vector3(d.magnitude, railH * 0.85f, railT), Quaternion.Euler(0f, 0f, ang));
                Shift(w, s0, R(), R());
            }
            // Boards: pointed tops following an arch (higher in the middle).
            float step = boardWidth + boardGap;
            int count = Mathf.Max(1, Mathf.FloorToInt((leafW + boardGap) / step));
            float used = count * step - boardGap;
            for (int i = 0; i < count; i++)
            {
                float x = -used / 2f + boardWidth / 2f + i * step;
                float t = (x + leafW / 2f) / leafW;
                float h = boardHeight + archRise * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t)) + (R() - 0.5f) * 0.008f;
                Quaternion rot = Quaternion.Euler(0f, 0f, (R() - 0.5f) * 1.2f);
                Vector3 bottom = new Vector3(x, 0.05f, zBoard);
                Vector3 up = rot * Vector3.up;
                int s0 = w.UV.Count;
                w.Box(bottom + up * (h / 2f), new Vector3(boardWidth, h, boardThickness), rot);
                float sd = boardWidth * 0.7071f;
                w.Box(bottom + up * h, new Vector3(sd, sd, boardThickness * 0.98f), rot * Quaternion.Euler(0f, 0f, 45f));
                Shift(w, s0, R(), R());
            }

            // Iron: two strap hinges on the hinge post side, a ring latch on the other side.
            float zIron = zBoard + boardThickness / 2f + 0.003f;
            foreach (float y in new[] { railHeightLow, railHeightHigh })
            {
                fe.Box(new Vector3(-leafW / 2f + 0.1f, y, zIron), new Vector3(0.22f, 0.025f, 0.005f), Quaternion.identity);
                fe.TurnedRod(new Vector3(-half + postSize / 2f, y - 0.03f, zIron - 0.01f), new Vector3(-half + postSize / 2f, y + 0.03f, zIron - 0.01f),
                    new[] { new Vector2(0f, 0.008f), new Vector2(1f, 0.008f) }, 8);
            }
            Vector3 ring = new Vector3(leafW / 2f - 0.07f, railHeightHigh + 0.07f, zIron + 0.004f);
            fe.Box(ring, new Vector3(0.03f, 0.03f, 0.006f), Quaternion.identity);
            for (int i = 0; i < 10; i++)
            {
                float a0 = i / 10f * Mathf.PI * 2f, a1 = (i + 1) / 10f * Mathf.PI * 2f;
                Vector3 p0 = ring + new Vector3(Mathf.Cos(a0), Mathf.Sin(a0) - 1.2f, 0f) * 0.025f + Vector3.forward * 0.006f;
                Vector3 p1 = ring + new Vector3(Mathf.Cos(a1), Mathf.Sin(a1) - 1.2f, 0f) * 0.025f + Vector3.forward * 0.006f;
                fe.TurnedRod(p0, p1, new[] { new Vector2(0f, 0.003f), new Vector2(1f, 0.003f) }, 6);
            }

            w.ToMesh(m_WoodMesh);
            fe.ToMesh(m_IronMesh);
        }

        static void Shift(GardenMeshBuilder b, int start, float du, float dv)
        {
            for (int k = start; k < b.UV.Count; k++) b.UV[k] += new Vector2(du, dv);
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;
    }
}
