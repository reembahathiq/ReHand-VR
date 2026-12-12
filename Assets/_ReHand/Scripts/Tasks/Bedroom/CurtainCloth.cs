using UnityEngine;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// Curtain fabric as a soft, pleated, double-sided mesh (no texture needed).
    /// SetShape(width, height, fabricWidth): the same fabric bunches into deeper folds when the curtain is
    /// narrower (opened) and lies flatter when drawn wide (closed), like real cloth. Folds are a little
    /// uneven, deeper toward the hem, and can hang from rings on the rod.
    /// Pivot = centre of the panel; local X = across, Y = up, Z = fold depth.
    /// Static curtains (e.g. the sheer) set startWidth/startHeight/startFabric and shape themselves in Start.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class CurtainCloth : MonoBehaviour
    {
        [SerializeField, Range(3, 24)] int folds = 9;
        [SerializeField, Range(4, 16)] int samplesPerFold = 10;
        [SerializeField, Range(2, 24)] int rows = 12;
        [Tooltip("Deepest a fold may get (m).")]
        [SerializeField] float maxDepth = 0.09f;
        [Tooltip("Small fold depth even when fully drawn (m), so it never looks like a flat board.")]
        [SerializeField] float minDepth = 0.02f;
        [Tooltip("Random-looking difference between folds (0 = all identical).")]
        [SerializeField, Range(0f, 0.6f)] float unevenness = 0.3f;

        [Header("Rings on the rod (optional)")]
        [SerializeField] Material ringMaterial;
        [Tooltip("Ring centre above the top of the cloth (m) = where the rod is.")]
        [SerializeField] float ringAbove = 0.035f;

        [Header("Static shape (curtains nobody moves)")]
        [SerializeField] float startWidth;
        [SerializeField] float startHeight;
        [SerializeField] float startFabric;

        Mesh m_Mesh;
        Vector3[] m_Verts;
        Transform[] m_Rings;
        float m_W = -1f, m_H = -1f, m_F = -1f;

        int Cols => folds * samplesPerFold + 1;

        void Start()
        {
            if (startWidth > 0f && startHeight > 0f && m_W < 0f)
                SetShape(startWidth, startHeight, Mathf.Max(startFabric, startWidth));
        }

        void EnsureMesh()
        {
            if (m_Mesh != null) return;
            m_Mesh = new Mesh { name = "CurtainCloth" };
            m_Mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = m_Mesh;

            int n = Cols, r = rows + 1, perSide = n * r;
            m_Verts = new Vector3[perSide * 2]; // front + back copy (double-sided)
            var uv = new Vector2[m_Verts.Length];
            var tris = new int[(n - 1) * (r - 1) * 12];
            int t = 0;
            for (int side = 0; side < 2; side++)
            {
                int o = side * perSide;
                for (int j = 0; j < r; j++)
                    for (int i = 0; i < n; i++)
                        uv[o + j * n + i] = new Vector2(i / (float)(n - 1), 1f - j / (float)(r - 1));
                for (int j = 0; j < r - 1; j++)
                    for (int i = 0; i < n - 1; i++)
                    {
                        int a = o + j * n + i, b = a + 1, c = a + n, d = c + 1;
                        if (side == 0) { tris[t++] = a; tris[t++] = b; tris[t++] = c; tris[t++] = b; tris[t++] = d; tris[t++] = c; }
                        else { tris[t++] = a; tris[t++] = c; tris[t++] = b; tris[t++] = b; tris[t++] = c; tris[t++] = d; }
                    }
            }
            m_Mesh.vertices = m_Verts;
            m_Mesh.uv = uv;
            m_Mesh.triangles = tris;

            if (ringMaterial != null)
            {
                m_Rings = new Transform[folds + 1];
                for (int k = 0; k <= folds; k++)
                {
                    var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    ring.name = "Ring";
                    Destroy(ring.GetComponent<Collider>());
                    ring.GetComponent<Renderer>().sharedMaterial = ringMaterial;
                    ring.transform.SetParent(transform, false);
                    ring.transform.localRotation = Quaternion.Euler(0f, 0f, 90f); // axis along the rod
                    ring.transform.localScale = new Vector3(0.046f, 0.006f, 0.046f);
                    m_Rings[k] = ring.transform;
                }
            }
        }

        /// <param name="width">Width the curtain spans now (m).</param>
        /// <param name="height">Height from hem to the top of the cloth (m).</param>
        /// <param name="fabricWidth">Real fabric width (m), more than the widest span.</param>
        public void SetShape(float width, float height, float fabricWidth)
        {
            EnsureMesh();
            width = Mathf.Max(0.03f, width);
            if (Mathf.Abs(width - m_W) < 0.001f && Mathf.Abs(height - m_H) < 0.001f && Mathf.Abs(fabricWidth - m_F) < 0.001f) return;
            m_W = width; m_H = height; m_F = fabricWidth;

            // A sine fold of period w and depth a has a length of about w·(1 + (π·a/w)²) → solve for a.
            float w = width / folds, s = Mathf.Max(fabricWidth, width) / folds;
            float depth = Mathf.Clamp(w / Mathf.PI * Mathf.Sqrt(Mathf.Max(0f, s / w - 1f)), minDepth, maxDepth);

            int n = Cols, r = rows + 1, perSide = n * r;
            for (int j = 0; j < r; j++)
            {
                float v = j / (float)(r - 1);                 // 0 = top, 1 = hem
                float y = height / 2f - height * v;
                float depthAt = depth * Mathf.Lerp(0.75f, 1.2f, v); // gathered at the top, fuller at the hem
                float spread = Mathf.Lerp(1f, 1.03f, v * v);         // hem flares a little
                for (int i = 0; i < n; i++)
                {
                    float u = i / (float)(n - 1);
                    float x = (-width / 2f + width * u) * spread;
                    float foldPos = u * folds;
                    int fold = Mathf.Min(folds - 1, (int)foldPos);
                    float amp = 1f + unevenness * (Hash(fold) - 0.5f) * 2f;
                    float z = depthAt * 0.5f * amp * Mathf.Sin(foldPos * 2f * Mathf.PI)
                            + 0.004f * Mathf.Sin(v * 7f + fold * 1.3f); // a soft vertical wave
                    m_Verts[j * n + i] = new Vector3(x, y, z);
                    m_Verts[perSide + j * n + i] = new Vector3(x, y, z);
                }
            }
            m_Mesh.vertices = m_Verts;
            m_Mesh.RecalculateNormals();
            m_Mesh.RecalculateBounds();

            if (m_Rings != null)
                for (int k = 0; k < m_Rings.Length; k++)
                    m_Rings[k].localPosition = new Vector3(-width / 2f + width * k / folds, height / 2f + ringAbove, 0f);
        }

        static float Hash(int n)
        {
            n = (n << 13) ^ n;
            int m = (n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff;
            return m / 2147483647f;
        }

        void OnDestroy()
        {
            if (m_Mesh == null) return;
            if (Application.isPlaying) Destroy(m_Mesh);
            else DestroyImmediate(m_Mesh);
        }
    }
}
