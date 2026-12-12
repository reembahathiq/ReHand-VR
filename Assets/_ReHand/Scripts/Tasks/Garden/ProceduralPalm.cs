using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Date palm built in code (no model files).
    /// Trunk: tapered and slightly bent, bark texture, spiral of cut leaf-base stubs (karab), fibre (leef)
    /// around the crown, soil basin and small offshoots at the foot.
    /// Crown: spiral of arched fronds with thorns near the base and folded (V) leaflets in alternating planes,
    /// a young upright spear, dry hanging fronds, date clusters (main stalk, hanging strands, dates along them).
    /// The crown sways gently in Play mode.
    /// The pivot is the foot of the trunk. The meshes are generated on enable (edit mode too) and never saved
    /// in the scene: only the settings are. Visual only: no colliders.
    /// A palm under "PalmRig" (G2 task) automatically gets no basin, offshoots or sway; its dead fronds and
    /// extra date clusters hang on the far side, and a long arching main stalk (arjoon) runs from the crown
    /// down to every grabbable bunch ("DateBunch*" next to the PalmRig), so the bunches hang from the palm
    /// while the crown stays well above the patient's head. Dates on the task palm are rounder (seen up close).
    /// Set up with the menu ReHand > Garden > Realistic Palms.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class ProceduralPalm : MonoBehaviour
    {
        [Header("Shape (metres / degrees)")]
        [SerializeField, Min(0.5f)] float trunkHeight = 4.5f;
        [SerializeField] float baseRadius = 0.2f;
        [SerializeField] float topRadius = 0.14f;
        [Tooltip("How far the top of the trunk bends to the side.")]
        [SerializeField] float lean = 0.25f;
        [SerializeField, Range(6, 32)] int frondCount = 22;
        [SerializeField] float frondLength = 2.2f;
        [Tooltip("Elevation of the lowest green frond (the highest ones point up ~70°).")]
        [SerializeField, Range(-30f, 40f)] float lowestFrondAngle = -5f;
        [SerializeField, Range(0, 6)] int deadFronds = 3;
        [SerializeField, Range(0, 6)] int dateClusters = 3;
        [SerializeField] int seed = 1;

        [Header("Details")]
        [Tooltip("Cut leaf-base stubs spiralling up the trunk.")]
        [SerializeField] bool leafBaseStubs = true;
        [Tooltip("Brown fibre around the top of the trunk.")]
        [SerializeField] bool crownFibre = true;
        [SerializeField] bool soilBasin = true;
        [SerializeField, Range(0, 3)] int offshoots = 1;
        [Tooltip("Crown sway in Play mode (degrees). 0 = still.")]
        [SerializeField, Range(0f, 3f)] float swayDegrees = 1f;

        [Header("Materials (templates: shader and settings are copied)")]
        [SerializeField] Material trunkTemplate;
        [SerializeField] Material leafTemplate;

        const string TrunkName = "PalmMesh";
        const string CrownName = "PalmCrown";
        const int PaletteSize = 24;

        // Palette indices (texels of the leaf texture). 0-7 = green ramp dark → light.
        const float DeadBrown = 8, DeadStraw = 9, DateAmber = 11, DateDark = 12, StalkYellow = 13,
                    BootBrown = 14, DateYellow = 16, DateRed = 17, Fibre = 18, Soil = 19, Spine = 20;

        enum FrondKind { Green, Dead, Spear }

        /// <summary>Vertices / uvs / triangles for one mesh with two submeshes (0 = bark, 1 = palette).</summary>
        class Buf
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<int> Bark = new List<int>();
            public readonly List<int> Leaf = new List<int>();
        }

        GameObject m_TrunkGO, m_CrownGO;
        Mesh m_TrunkMesh, m_CrownMesh;
        Material m_TrunkMat, m_LeafMat;
        Texture2D m_BarkTex, m_PaletteTex;
        bool m_Dirty;
        float m_SwayPhase;
        System.Random m_Rng;

        bool IsTaskPalm => transform.parent != null && transform.parent.name == "PalmRig";

        void OnEnable()
        {
            CreateObjects();
            Rebuild();
        }

        void OnDisable()
        {
            Kill(m_TrunkGO); Kill(m_CrownGO);
            Kill(m_TrunkMesh); Kill(m_CrownMesh);
            Kill(m_TrunkMat); Kill(m_LeafMat);
            Kill(m_BarkTex); Kill(m_PaletteTex);
            m_TrunkGO = m_CrownGO = null;
        }

        void OnValidate() => m_Dirty = true; // rebuild in Update (no object changes allowed in OnValidate)

        void Update()
        {
            if (m_Dirty)
            {
                m_Dirty = false;
                if (m_TrunkGO == null) CreateObjects();
                Rebuild();
            }

            // Gentle wind sway of the crown (Play mode only, never on the task palm).
            if (Application.isPlaying && m_CrownGO != null && swayDegrees > 0f && !IsTaskPalm)
            {
                float t = Time.time * 0.9f + m_SwayPhase;
                m_CrownGO.transform.localRotation = Quaternion.Euler(
                    Mathf.Sin(t) * swayDegrees, Mathf.Sin(t * 0.37f) * swayDegrees * 0.5f, Mathf.Cos(t * 0.8f) * swayDegrees * 0.7f);
            }
        }

        // ---------- Objects ----------

        void CreateObjects()
        {
            if (m_TrunkGO != null) return;
            foreach (var n in new[] { TrunkName, CrownName })
            {
                var old = transform.Find(n);
                if (old != null) Kill(old.gameObject);
            }

            m_BarkTex = MakeBarkTexture();
            m_PaletteTex = MakePaletteTexture();
            m_TrunkMat = MakeMaterial(trunkTemplate, m_BarkTex, "PalmTrunk");
            m_LeafMat = MakeMaterial(leafTemplate, m_PaletteTex, "PalmLeaf");

            m_TrunkGO = MakeChild(TrunkName, transform, out m_TrunkMesh);
            m_CrownGO = MakeChild(CrownName, transform, out m_CrownMesh);
        }

        GameObject MakeChild(string name, Transform parent, out Mesh mesh)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { m_TrunkMat, m_LeafMat };
            return go;
        }

        static Material MakeMaterial(Material template, Texture tex, string name)
        {
            Material m = template != null ? new Material(template)
                                          : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = name;
            m.hideFlags = HideFlags.DontSave;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.12f);
            m.mainTexture = tex;
            return m;
        }

        static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        // ---------- Build ----------

        void Rebuild()
        {
            if (m_TrunkMesh == null || m_CrownMesh == null) return;
            m_Rng = new System.Random(seed);
            m_SwayPhase = seed * 1.7f;
            bool task = IsTaskPalm;

            var trunk = new Buf();
            var crown = new Buf();

            Vector3 leanDir = Quaternion.Euler(0f, Rand(0f, 360f), 0f) * Vector3.forward;
            Vector3 top = BuildTrunk(trunk, leanDir);
            if (leafBaseStubs) AddLeafBaseStubs(trunk, leanDir);
            if (soilBasin && !task) AddSoilBasin(trunk);
            if (!task) for (int i = 0; i < offshoots; i++) AddOffshoot(trunk, i);

            // The crown is built around its own pivot (the trunk top) so it can sway.
            m_CrownGO.transform.localPosition = top;
            m_CrownGO.transform.localRotation = Quaternion.identity;
            if (crownFibre) AddCrownFibre(crown);

            for (int i = 0; i < frondCount; i++)
            {
                float f = frondCount > 1 ? i / (frondCount - 1f) : 0.5f; // 0 = youngest (top)
                Vector3 h = Dir(i * 137.5f + Rand(-12f, 12f));
                float elev = Mathf.Lerp(68f, lowestFrondAngle, f) + Rand(-7f, 7f);
                float droop = Mathf.Lerp(0.35f, 1.55f, f) * Rand(0.85f, 1.15f);
                float len = frondLength * Mathf.Lerp(0.65f, 1.05f, f) * Rand(0.9f, 1.1f);
                float color = Mathf.Clamp(Mathf.Lerp(5.5f, 0.5f, f) + Rand(-0.8f, 0.8f), 0f, 6f);
                AddFrond(crown, h * 0.05f - Vector3.up * (0.12f * f), h, elev, len, droop, color, FrondKind.Green);
            }

            // Young spear in the centre.
            AddFrond(crown, Vector3.up * 0.05f, Dir(Rand(0f, 360f)), 84f, frondLength * 0.55f, 0.1f, 6f, FrondKind.Spear);

            for (int i = 0; i < deadFronds; i++)
            {
                Vector3 h = task ? Dir(Rand(-70f, 70f)) : Dir(Rand(0f, 360f)); // task palm: away from the patient (+Z)
                AddFrond(crown, -Vector3.up * Rand(0.25f, 0.4f) + h * 0.1f, h, Rand(-78f, -58f),
                    frondLength * Rand(0.6f, 0.8f), 0.25f, m_Rng.Next(2) == 0 ? DeadBrown : DeadStraw, FrondKind.Dead);
            }

            m_FineDates = task;
            if (!task)
                for (int i = 0; i < dateClusters; i++)
                    AddDateCluster(crown, -Vector3.up * 0.15f, Dir(i * (360f / Mathf.Max(1, dateClusters)) + Rand(-25f, 25f)));
            else
            {
                // Extra (not grabbable) clusters on the far side, and the stalks of the grabbable bunches.
                for (int i = 0; i < dateClusters; i++)
                    AddDateCluster(crown, -Vector3.up * 0.15f,
                        Dir((dateClusters == 1 ? 0f : Mathf.Lerp(-75f, 75f, i / (dateClusters - 1f))) + Rand(-15f, 15f)));
                AddBunchStalks(crown);
            }

            Apply(m_TrunkMesh, trunk);
            Apply(m_CrownMesh, crown);
        }

        static void Apply(Mesh mesh, Buf b)
        {
            mesh.Clear();
            mesh.indexFormat = b.V.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(b.V);
            mesh.SetUVs(0, b.UV);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(b.Bark, 0);
            mesh.SetTriangles(b.Leaf, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        // ---------- Trunk ----------

        Vector3 TrunkCentre(Vector3 leanDir, float y)
        {
            float t = y / trunkHeight;
            return Vector3.up * y + leanDir * (lean * t * t);
        }

        float TrunkRadius(float t)
        {
            float r = Mathf.Lerp(baseRadius, topRadius, t);
            r *= 1f + 0.5f * Mathf.Pow(1f - t, 8f);   // flared foot
            if (t > 0.92f) r *= 1f + 3f * (t - 0.92f); // crown "boot"
            return r;
        }

        /// <summary>Tapered trunk with leaf-base ridges. Returns the crown point.</summary>
        Vector3 BuildTrunk(Buf b, Vector3 leanDir)
        {
            const int segs = 14;
            int rings = Mathf.Max(8, Mathf.RoundToInt(trunkHeight / 0.08f));
            int start = b.V.Count;
            Vector3 side = Vector3.Cross(Vector3.up, leanDir);

            for (int j = 0; j <= rings; j++)
            {
                float t = j / (float)rings;
                float y = t * trunkHeight;
                Vector3 c = TrunkCentre(leanDir, y);
                float r = TrunkRadius(t) * ((j % 2 == 0) ? 1.035f : 0.985f);
                for (int k = 0; k <= segs; k++)
                {
                    float a = k / (float)segs * Mathf.PI * 2f;
                    float rr = r * (1f + 0.03f * Mathf.Sin(a * 3f + j * 1.3f));
                    b.V.Add(c + (Mathf.Cos(a) * side + Mathf.Sin(a) * leanDir) * rr);
                    b.UV.Add(new Vector2(k / (float)segs, y / 0.6f));
                }
            }
            for (int j = 0; j < rings; j++)
                for (int k = 0; k < segs; k++)
                {
                    int a = start + j * (segs + 1) + k, c = a + segs + 1;
                    b.Bark.Add(a); b.Bark.Add(c); b.Bark.Add(a + 1);
                    b.Bark.Add(a + 1); b.Bark.Add(c); b.Bark.Add(c + 1);
                }

            Vector3 top = TrunkCentre(leanDir, trunkHeight);
            int centre = b.V.Count;
            b.V.Add(top + Vector3.up * 0.06f);
            b.UV.Add(new Vector2(0.5f, trunkHeight / 0.6f));
            int last = start + rings * (segs + 1);
            for (int k = 0; k < segs; k++)
            {
                b.Bark.Add(last + k); b.Bark.Add(centre); b.Bark.Add(last + k + 1);
            }
            return top;
        }

        /// <summary>Cut frond bases (karab) in a spiral: worn and short low down, clear near the crown.</summary>
        void AddLeafBaseStubs(Buf b, Vector3 leanDir)
        {
            Vector3 side = Vector3.Cross(Vector3.up, leanDir);
            int i = 0;
            for (float y = 0.35f; y < trunkHeight - 0.2f; y += 0.045f, i++)
            {
                float t = y / trunkHeight;
                float prominence = Mathf.Lerp(0.25f, 1f, Mathf.SmoothStep(0f, 1f, t));
                float a = i * 137.5f * Mathf.Deg2Rad;
                Vector3 radial = Mathf.Cos(a) * side + Mathf.Sin(a) * leanDir;
                Vector3 tangent = Vector3.Cross(Vector3.up, radial);
                Vector3 p = TrunkCentre(leanDir, y) + radial * (TrunkRadius(t) * 0.95f);
                float len = 0.11f * prominence * Rand(0.8f, 1.2f);
                float w = 0.05f * Rand(0.85f, 1.15f), h = 0.03f;
                Vector3 tip = p + radial * len + Vector3.up * (len * 0.7f);
                float color = Mathf.Lerp(Fibre, BootBrown, Rand(0f, 1f));
                // Wedge: top, bottom and two sides (double-sided, so always visible).
                Vector3 b0 = p - tangent * w + Vector3.up * h, b1 = p + tangent * w + Vector3.up * h;
                Vector3 b2 = p + tangent * w - Vector3.up * h, b3 = p - tangent * w - Vector3.up * h;
                Vector3 t0 = tip - tangent * (w * 0.6f) + Vector3.up * (h * 0.4f), t1 = tip + tangent * (w * 0.6f) + Vector3.up * (h * 0.4f);
                Vector3 t2 = tip + tangent * (w * 0.6f) - Vector3.up * (h * 0.4f), t3 = tip - tangent * (w * 0.6f) - Vector3.up * (h * 0.4f);
                Quad2(b, b0, b1, t1, t0, color);
                Quad2(b, b3, b2, t2, t3, color);
                Quad2(b, b0, t0, t3, b3, color);
                Quad2(b, b1, t1, t2, b2, color);
            }
        }

        /// <summary>Low ring of soil (irrigation basin) around the foot.</summary>
        void AddSoilBasin(Buf b)
        {
            const int segs = 20;
            float[] radius = { baseRadius * 1.3f, 0.42f, 0.55f, 0.68f };
            float[] height = { 0.01f, 0.07f, 0.05f, 0f };
            for (int k = 0; k < segs; k++)
            {
                float a0 = k / (float)segs * Mathf.PI * 2f, a1 = (k + 1f) / segs * Mathf.PI * 2f;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                for (int r = 0; r < radius.Length - 1; r++)
                {
                    Quad2(b, d0 * radius[r] + Vector3.up * height[r], d1 * radius[r] + Vector3.up * height[r],
                          d1 * radius[r + 1] + Vector3.up * height[r + 1], d0 * radius[r + 1] + Vector3.up * height[r + 1], Soil);
                }
            }
        }

        /// <summary>Small offshoot (fasila) beside the trunk: a few short fronds from the ground.</summary>
        void AddOffshoot(Buf b, int index)
        {
            Vector3 d = Dir(index * 140f + Rand(0f, 60f));
            Vector3 foot = d * (baseRadius + Rand(0.18f, 0.3f)) + Vector3.up * 0.05f;
            int n = 7;
            for (int i = 0; i < n; i++)
            {
                Vector3 h = Dir(i * 137.5f + Rand(-10f, 10f));
                AddFrond(b, foot, h, Rand(45f, 78f), Rand(0.55f, 0.85f), 0.6f, Rand(2f, 5f), FrondKind.Green, small: true);
            }
        }

        // ---------- Crown ----------

        /// <summary>Brown fibre strands wrapped diagonally around the top of the trunk (relative to the crown pivot).</summary>
        void AddCrownFibre(Buf b)
        {
            const int strands = 48;
            for (int i = 0; i < strands; i++)
            {
                float a = Rand(0f, Mathf.PI * 2f);
                float y0 = Rand(-0.55f, -0.05f);
                float r = topRadius * 1.25f;
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 tangent = Vector3.Cross(Vector3.up, radial) * (i % 2 == 0 ? 1f : -1f);
                Vector3 p0 = radial * r + Vector3.up * y0;
                Vector3 p1 = p0 + tangent * Rand(0.12f, 0.2f) - Vector3.up * Rand(0.12f, 0.25f) + radial * 0.02f;
                Vector3 w = Vector3.up * 0.008f + radial * 0.004f;
                Quad2(b, p0 - w, p0 + w, p1 + w, p1 - w, Mathf.Lerp(Fibre, BootBrown, Rand(0f, 1f)));
            }
        }

        /// <summary>
        /// One frond: an arching rachis with thorns near the base and folded (V) leaflets in alternating planes.
        /// 'small' = offshoot frond (fewer, shorter leaflets).
        /// </summary>
        void AddFrond(Buf b, Vector3 origin, Vector3 hdir, float elevDeg, float length, float droop, float color,
                      FrondKind kind, bool small = false)
        {
            int n = small ? 8 : 14;
            var pts = new Vector3[n + 1];
            var tans = new Vector3[n + 1];
            float th0 = elevDeg * Mathf.Deg2Rad;
            Vector3 p = origin;
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float th = th0 - droop * t * t;
                Vector3 d = hdir * Mathf.Cos(th) + Vector3.up * Mathf.Sin(th);
                pts[i] = p;
                tans[i] = d;
                p += d * (length / n);
            }
            Vector3 side = Vector3.Cross(Vector3.up, hdir).normalized;

            // Rachis: flat ribbon, a bit lighter/yellower than the leaflets.
            float rachisColor = kind == FrondKind.Dead ? color : Mathf.Min(color + 1.5f, 7f);
            float w0 = small ? 0.015f : 0.035f;
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Lerp(w0, 0.005f, i / (float)n), c = Mathf.Lerp(w0, 0.005f, (i + 1f) / n);
                Quad2(b, pts[i] - side * a, pts[i] + side * a, pts[i + 1] + side * c, pts[i + 1] - side * c, rachisColor);
            }

            // Thorns on the first part of the rachis (not on the spear or offshoots).
            if (kind != FrondKind.Spear && !small)
            {
                for (int k = 0; k < 6; k++)
                {
                    Sample(pts, tans, 0.04f + 0.16f * k / 5f, out var P, out var T);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 dir = (side * s + T * 0.9f).normalized;
                        Vector3 tip = P + dir * Rand(0.05f, 0.09f);
                        Vector3 w = T * 0.006f;
                        Tri2(b, P - w, P + w, tip, kind == FrondKind.Dead ? color : Spine);
                    }
                }
            }

            // Leaflets.
            int pairs = small ? 10 : (kind == FrondKind.Dead ? 20 : 26);
            float leafLen = length * (small ? 0.2f : 0.17f);
            float tStart = small ? 0.1f : 0.2f;
            for (int k = 0; k < pairs; k++)
            {
                float u = k / (pairs - 1f);
                float t = tStart + (0.98f - tStart) * u;
                Sample(pts, tans, t, out var P, out var T);
                Vector3 up = Vector3.Cross(T, side).normalized; // frond "up"
                float len = leafLen * (0.35f + 0.65f * Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.9f))) * Rand(0.85f, 1.1f);
                // Date palm leaflets stand in different planes: alternate a steep and a flat one.
                float lift = kind == FrondKind.Dead ? -0.5f : (k % 2 == 0 ? 0.6f : 0.15f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 dir = kind == FrondKind.Spear
                        ? (T * 0.92f + side * (s * 0.12f)).normalized // closed leaflets
                        : (side * (s * 0.8f) + T * 0.55f + up * lift + RandVec(0.08f)).normalized;
                    float sag = kind == FrondKind.Dead ? 0.3f : 0.1f;
                    Vector3 tip = P + dir * len - Vector3.up * (len * sag);
                    float tipColor = kind == FrondKind.Dead ? color + 0.5f : Mathf.Min(color + 1.2f, 7f);
                    float c0 = kind == FrondKind.Dead ? color : Mathf.Clamp(color + Rand(-0.4f, 0.4f), 0f, 7f);
                    AddLeaflet(b, P, tip, up, len * 0.06f, c0, tipColor);
                }
            }
        }

        /// <summary>Folded leaflet: midrib base → tip with both edges raised (V open upward), double-sided.</summary>
        void AddLeaflet(Buf b, Vector3 baseP, Vector3 tip, Vector3 up, float halfWidth, float baseColor, float tipColor)
        {
            Vector3 dir = (tip - baseP).normalized;
            Vector3 across = Vector3.Cross(dir, up).normalized * halfWidth;
            Vector3 mid = Vector3.Lerp(baseP, tip, 0.42f);
            Vector3 fold = up * (halfWidth * 0.7f);
            Vector3 L = mid - across + fold, R = mid + across + fold;
            float midColor = Mathf.Lerp(baseColor, tipColor, 0.42f);
            // 5 shared vertices per side: 0 base, 1 L, 2 mid (crease), 3 tip, 4 R.
            // Triangles (base, L, mid), (mid, L, tip), (base, mid, R), (mid, tip, R); back side reversed.
            for (int side = 0; side < 2; side++)
            {
                int i = b.V.Count;
                b.V.Add(baseP); b.V.Add(L); b.V.Add(mid); b.V.Add(tip); b.V.Add(R);
                b.UV.Add(PaletteUV(baseColor)); b.UV.Add(PaletteUV(midColor)); b.UV.Add(PaletteUV(midColor));
                b.UV.Add(PaletteUV(tipColor)); b.UV.Add(PaletteUV(midColor));
                int[] tris = { 0, 1, 2, 2, 1, 3, 0, 2, 4, 2, 3, 4 };
                for (int k = 0; k < tris.Length; k += 3)
                {
                    b.Leaf.Add(i + tris[k]);
                    if (side == 0) { b.Leaf.Add(i + tris[k + 1]); b.Leaf.Add(i + tris[k + 2]); }
                    else { b.Leaf.Add(i + tris[k + 2]); b.Leaf.Add(i + tris[k + 1]); }
                }
            }
        }

        /// <summary>Date cluster: arching main stalk (arjoon), ~28 hanging strands (shamarikh) with dates along them.</summary>
        void AddDateCluster(Buf b, Vector3 origin, Vector3 hdir)
        {
            Vector3[] stalk =
            {
                origin,
                origin + hdir * 0.25f + Vector3.up * 0.05f,
                origin + hdir * 0.45f - Vector3.up * 0.18f,
                origin + hdir * 0.52f - Vector3.up * 0.45f
            };
            for (int i = 0; i < stalk.Length - 1; i++)
                Tube2(b, stalk[i], stalk[i + 1], Mathf.Lerp(0.026f, 0.016f, i / 3f), StalkYellow);

            float main = m_Rng.Next(4) switch { 0 => DateYellow, 1 => DateRed, 2 => DateAmber, _ => DateDark };
            Vector3 end = stalk[3];
            for (int s = 0; s < 28; s++)
            {
                Vector3 start = end + RandVec(0.06f) + Vector3.up * Rand(0f, 0.08f);
                Vector3 outward = (hdir * Rand(0f, 0.4f) + RandVec(0.35f)).normalized;
                Vector3 dir = (Vector3.down + outward * 0.35f).normalized;
                float len = Rand(0.25f, 0.45f);
                Vector3 bend = start + dir * (len * 0.5f);
                Vector3 stop = bend + (dir + Vector3.down * 0.4f).normalized * (len * 0.5f);
                Vector3 w = Vector3.Cross(dir, Vector3.up).normalized * 0.004f;
                if (w.sqrMagnitude < 1e-8f) w = Vector3.right * 0.004f;
                Quad2(b, start - w, start + w, bend + w, bend - w, StalkYellow);
                Quad2(b, bend - w, bend + w, stop + w, stop - w, StalkYellow);

                int dates = m_Rng.Next(6, 10);
                for (int d = 0; d < dates; d++)
                {
                    float f = Mathf.Lerp(0.25f, 1f, d / (dates - 1f));
                    Vector3 at = f < 0.5f ? Vector3.Lerp(start, bend, f * 2f) : Vector3.Lerp(bend, stop, (f - 0.5f) * 2f);
                    Vector3 hang = (Vector3.down + RandVec(0.3f)).normalized;
                    float color = m_Rng.NextDouble() < 0.15 ? Mathf.Min(main + 1f, DateRed) : main;
                    if (main == DateDark || main == DateAmber) color = m_Rng.NextDouble() < 0.2 ? DateAmber : main;
                    AddDate(b, at + hang * 0.024f + RandVec(0.01f), hang, color);
                }
            }
        }

        /// <summary>
        /// Task palm: a long main stalk (arjoon) from under the crown to the top of every grabbable bunch.
        /// It leaves the crown outward, arches over and hangs down to the bunch, thinner toward the end.
        /// The bunches are found next to the PalmRig by name ("DateBunch..."), at their hanging positions.
        /// </summary>
        void AddBunchStalks(Buf b)
        {
            Transform rig = transform.parent;
            if (rig == null || rig.parent == null || m_CrownGO == null) return;
            const float BunchTop = 0.2f; // top of the bunch's own stalk stub above its pivot
            Transform crown = m_CrownGO.transform;
            foreach (Transform t in rig.parent)
            {
                if (!t.name.StartsWith("DateBunch")) continue;
                Vector3 end = crown.InverseTransformPoint(t.position + Vector3.up * BunchTop);
                Vector3 flat = new Vector3(end.x, 0f, end.z);
                Vector3 hdir = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.back;
                Vector3 p0 = -Vector3.up * 0.18f + hdir * 0.1f;
                Vector3 p1 = p0 + hdir * 0.35f + Vector3.up * 0.06f;           // out from the crown
                Vector3 p2 = new Vector3(end.x, Mathf.Lerp(p0.y, end.y, 0.35f), end.z) + hdir * 0.08f; // arch over
                Vector3 p3 = end;                                               // hang down to the bunch
                const int segs = 14;
                Vector3 prev = p0;
                for (int k = 1; k <= segs; k++)
                {
                    float u = k / (float)segs, iu = 1f - u;
                    Vector3 p = iu * iu * iu * p0 + 3f * iu * iu * u * p1 + 3f * iu * u * u * p2 + u * u * u * p3;
                    float r = Mathf.Lerp(0.024f, 0.011f, u);
                    Tube2(b, prev, p, r, StalkYellow);
                    prev = p;
                }
            }
        }

        bool m_FineDates;

        /// <summary>One date: an elongated octahedron along 'axis' (rounder 8-sided oval on the task palm).</summary>
        void AddDate(Buf b, Vector3 c, Vector3 axis, float color)
        {
            if (m_FineDates) { AddRoundDate(b, c, axis, color); return; }
            float rx = 0.014f, ry = 0.023f;
            Vector3 x = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 z = Vector3.Cross(x, axis).normalized; // same handedness as (right, up, forward)
            int i = b.V.Count;
            b.V.Add(c + axis * ry); b.V.Add(c - axis * ry);
            b.V.Add(c + x * rx); b.V.Add(c + z * rx); b.V.Add(c - x * rx); b.V.Add(c - z * rx);
            Vector2 uv = PaletteUV(color);
            for (int k = 0; k < 6; k++) b.UV.Add(uv);
            for (int k = 0; k < 4; k++)
            {
                int a = i + 2 + k, n = i + 2 + (k + 1) % 4;
                b.Leaf.Add(i); b.Leaf.Add(n); b.Leaf.Add(a);       // top cone
                b.Leaf.Add(i + 1); b.Leaf.Add(a); b.Leaf.Add(n);   // bottom cone
            }
        }

        /// <summary>Oval date: 8 around × 4 rings plus two tips, smooth enough to be seen up close.</summary>
        void AddRoundDate(Buf b, Vector3 c, Vector3 axis, float color)
        {
            const int segs = 8;
            float[] ringT = { -0.75f, -0.25f, 0.3f, 0.78f };          // along the axis (× half length)
            float[] ringR = { 0.72f, 1f, 0.97f, 0.62f };
            float rx = 0.0135f, ry = 0.022f;
            Vector3 x = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 z = Vector3.Cross(x, axis).normalized;
            Vector2 uv = PaletteUV(color);
            int i = b.V.Count;
            b.V.Add(c - axis * ry); b.UV.Add(uv);                          // 0: stem end (up)
            for (int r = 0; r < ringT.Length; r++)
                for (int k = 0; k < segs; k++)
                {
                    float a = k / (float)segs * Mathf.PI * 2f;
                    b.V.Add(c + axis * (ringT[r] * ry) + (Mathf.Cos(a) * x + Mathf.Sin(a) * z) * (rx * ringR[r]));
                    b.UV.Add(uv);
                }
            int tip = b.V.Count;
            b.V.Add(c + axis * ry); b.UV.Add(uv);
            for (int k = 0; k < segs; k++)
            {
                int k1 = (k + 1) % segs;
                b.Leaf.Add(i); b.Leaf.Add(i + 1 + k); b.Leaf.Add(i + 1 + k1);
                for (int r = 0; r < ringT.Length - 1; r++)
                {
                    int a0 = i + 1 + r * segs + k, a1 = i + 1 + r * segs + k1;
                    int b0 = a0 + segs, b1 = a1 + segs;
                    b.Leaf.Add(a0); b.Leaf.Add(b1); b.Leaf.Add(a1);
                    b.Leaf.Add(a0); b.Leaf.Add(b0); b.Leaf.Add(b1);
                }
                int l0 = i + 1 + (ringT.Length - 1) * segs + k, l1 = i + 1 + (ringT.Length - 1) * segs + k1;
                b.Leaf.Add(l0); b.Leaf.Add(tip); b.Leaf.Add(l1);
            }
        }

        // ---------- Mesh helpers (palette submesh, double-sided) ----------

        static void Sample(Vector3[] pts, Vector3[] tans, float t, out Vector3 p, out Vector3 tan)
        {
            int n = pts.Length - 1;
            float f = Mathf.Clamp01(t) * n;
            int i0 = Mathf.Min((int)f, n - 1);
            float a = f - i0;
            p = Vector3.Lerp(pts[i0], pts[i0 + 1], a);
            tan = Vector3.Slerp(tans[i0], tans[i0 + 1], a).normalized;
        }

        static void Tri2(Buf b, Vector3 a, Vector3 c, Vector3 d, float color) => Tri2(b, a, c, d, color, color, color);

        /// <summary>Triangle drawn on both sides (separate vertices, so each side gets its own normal).</summary>
        static void Tri2(Buf b, Vector3 a, Vector3 c, Vector3 d, float ca, float cc, float cd)
        {
            for (int side = 0; side < 2; side++)
            {
                int i = b.V.Count;
                b.V.Add(a); b.V.Add(c); b.V.Add(d);
                b.UV.Add(PaletteUV(ca)); b.UV.Add(PaletteUV(cc)); b.UV.Add(PaletteUV(cd));
                if (side == 0) { b.Leaf.Add(i); b.Leaf.Add(i + 1); b.Leaf.Add(i + 2); }
                else { b.Leaf.Add(i); b.Leaf.Add(i + 2); b.Leaf.Add(i + 1); }
            }
        }

        /// <summary>Quad a-b-c-d drawn on both sides.</summary>
        static void Quad2(Buf b, Vector3 a, Vector3 c, Vector3 d, Vector3 e, float color)
        {
            Vector2 uv = PaletteUV(color);
            for (int side = 0; side < 2; side++)
            {
                int i = b.V.Count;
                b.V.Add(a); b.V.Add(c); b.V.Add(d); b.V.Add(e);
                for (int k = 0; k < 4; k++) b.UV.Add(uv);
                if (side == 0) { b.Leaf.Add(i); b.Leaf.Add(i + 1); b.Leaf.Add(i + 2); b.Leaf.Add(i); b.Leaf.Add(i + 2); b.Leaf.Add(i + 3); }
                else { b.Leaf.Add(i); b.Leaf.Add(i + 2); b.Leaf.Add(i + 1); b.Leaf.Add(i); b.Leaf.Add(i + 3); b.Leaf.Add(i + 2); }
            }
        }

        /// <summary>Thin 4-sided tube from a to b (double-sided faces).</summary>
        static void Tube2(Buf b, Vector3 a, Vector3 c, float r, float color)
        {
            Vector3 d = (c - a).normalized;
            Vector3 x = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized * r;
            Vector3 y = Vector3.Cross(d, x).normalized * r;
            Vector3[] o = { x, y, -x, -y };
            for (int k = 0; k < 4; k++)
                Quad2(b, a + o[k], a + o[(k + 1) % 4], c + o[(k + 1) % 4], c + o[k], color);
        }

        static Vector2 PaletteUV(float index) => new Vector2((Mathf.Clamp(index, 0f, PaletteSize - 1) + 0.5f) / PaletteSize, 0.5f);

        static Vector3 Dir(float yawDeg) => Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;

        float Rand(float min, float max) => min + (float)m_Rng.NextDouble() * (max - min);

        Vector3 RandVec(float r) => new Vector3(Rand(-r, r), Rand(-r, r), Rand(-r, r));

        // ---------- Textures ----------

        /// <summary>
        /// Leaf palette, sampled bilinearly so neighbouring texels blend: 0-7 green ramp (dark → light),
        /// 8-9 dry fronds, 10-12 dates (orange, amber, dark), 13 stalk, 14 boot brown, 15 spare,
        /// 16-17 dates (yellow, red), 18 fibre, 19 soil, 20 thorn, 21-23 spare.
        /// </summary>
        static Texture2D MakePaletteTexture()
        {
            Color[] c =
            {
                new Color(0.14f, 0.28f, 0.11f), new Color(0.18f, 0.34f, 0.13f), new Color(0.23f, 0.40f, 0.16f),
                new Color(0.28f, 0.46f, 0.19f), new Color(0.34f, 0.52f, 0.23f), new Color(0.41f, 0.58f, 0.27f),
                new Color(0.50f, 0.63f, 0.30f), new Color(0.60f, 0.65f, 0.34f),
                new Color(0.50f, 0.38f, 0.22f), new Color(0.70f, 0.58f, 0.38f),
                new Color(0.85f, 0.55f, 0.12f), new Color(0.72f, 0.33f, 0.10f), new Color(0.36f, 0.18f, 0.08f),
                new Color(0.88f, 0.68f, 0.28f), new Color(0.46f, 0.33f, 0.20f), new Color(0.46f, 0.33f, 0.20f),
                new Color(0.95f, 0.80f, 0.22f), new Color(0.68f, 0.13f, 0.08f),
                new Color(0.33f, 0.23f, 0.14f), new Color(0.40f, 0.30f, 0.20f), new Color(0.78f, 0.72f, 0.48f),
                new Color(0.40f, 0.30f, 0.20f), new Color(0.40f, 0.30f, 0.20f), new Color(0.40f, 0.30f, 0.20f)
            };
            var tex = new Texture2D(PaletteSize, 1, TextureFormat.RGBA32, false)
            {
                name = "PalmPalette", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave
            };
            tex.SetPixels(c);
            tex.Apply();
            return tex;
        }

        /// <summary>Bark: overlapping diamond leaf-base scars in offset rows, criss-cross fibres and fine grain. Tiles.</summary>
        static Texture2D MakeBarkTexture()
        {
            const int w = 256, h = 256, cols = 6, rows = 4;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = "PalmBark", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontSave
            };
            var dark = new Color(0.20f, 0.14f, 0.09f);
            var light = new Color(0.62f, 0.50f, 0.36f);
            var rng = new System.Random(7);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float fy = y / (float)h * rows;
                    int row = Mathf.FloorToInt(fy);
                    float fx = x / (float)w * cols + (row % 2) * 0.5f;
                    float cx = fx - Mathf.Floor(fx), cy = fy - row;
                    float d = Mathf.Abs(cx - 0.5f) * 2f;
                    float shade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((cy - 0.05f) / 0.35f)) * (1f - 0.55f * d * d);
                    // Criss-cross fibres (tile: whole number of periods across the texture).
                    float u = x / (float)w, v = y / (float)h;
                    float fibre = 0.5f * (Mathf.Abs(Mathf.Sin((u + v) * Mathf.PI * 24f)) + Mathf.Abs(Mathf.Sin((u - v) * Mathf.PI * 24f)));
                    shade *= 0.85f + 0.15f * fibre;
                    float grain = 0.88f + 0.24f * (float)rng.NextDouble();
                    var col = Color.Lerp(dark, light, 0.22f + 0.78f * shade) * grain;
                    col.a = 1f;
                    px[y * w + x] = col;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
