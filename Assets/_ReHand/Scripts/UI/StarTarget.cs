using System.Collections;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Glowing star the patient moves toward during calibration. Spins slowly, faces the patient,
    /// grows and brightens while the patient holds still, turns green and bursts when the movement is done.
    /// Needs MeshFilter + MeshRenderer (material with emission, e.g. URP Lit with Emission on).
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class StarTarget : MonoBehaviour
    {
        [SerializeField] Color idleColor = new Color(1f, 0.82f, 0.25f);
        [SerializeField] Color doneColor = new Color(0.3f, 1f, 0.45f);
        [SerializeField] float emission = 1.6f;
        [SerializeField] float spinDegreesPerSecond = 45f;
        [Tooltip("Optional 3D AudioSource on the star (check sound).")]
        [SerializeField] AudioSource audioSource;

        public AudioSource Audio => audioSource;

        MeshRenderer m_Renderer;
        MaterialPropertyBlock m_Block;
        float m_Progress;
        bool m_Done;
        float m_Spin;
        Vector3 m_BaseScale = Vector3.one;

        void Awake()
        {
            m_Renderer = GetComponent<MeshRenderer>();
            m_Block = new MaterialPropertyBlock();
            m_BaseScale = transform.localScale;
            var mf = GetComponent<MeshFilter>();
            if (mf.sharedMesh == null) mf.sharedMesh = CreateMesh();
        }

        public void Show(Vector3 position)
        {
            transform.position = position;
            transform.localScale = m_BaseScale;
            m_Done = false;
            m_Progress = 0f;
            gameObject.SetActive(true);
        }

        public void Hide()
        {
            gameObject.SetActive(false);
        }

        /// <summary>0..1, how long the patient has held still.</summary>
        public void SetProgress(float progress01)
        {
            m_Progress = Mathf.Clamp01(progress01);
        }

        /// <summary>Movement done: green flash, grow, then hide.</summary>
        public void Celebrate()
        {
            if (!gameObject.activeInHierarchy) return;
            m_Done = true;
            StartCoroutine(Burst());
        }

        IEnumerator Burst()
        {
            float t = 0f;
            while (t < 0.6f)
            {
                t += Time.deltaTime;
                float k = t / 0.6f;
                transform.localScale = m_BaseScale * (1.3f + 0.8f * k);
                yield return null;
            }
            Hide();
        }

        void Update()
        {
            // Face the patient, spin around the facing axis.
            var cam = Camera.main;
            m_Spin += spinDegreesPerSecond * (1f + 2f * m_Progress) * Time.deltaTime;
            if (cam != null)
            {
                Vector3 to = transform.position - cam.transform.position;
                if (to.sqrMagnitude > 0.0001f)
                    transform.rotation = Quaternion.LookRotation(to) * Quaternion.Euler(0f, 0f, m_Spin);
            }

            if (!m_Done)
            {
                float pulse = 1f + 0.06f * Mathf.Sin(Time.time * 4f);
                transform.localScale = m_BaseScale * (pulse + 0.3f * m_Progress);
            }

            Color c = m_Done ? doneColor : Color.Lerp(idleColor, Color.white, m_Progress * 0.5f);
            m_Renderer.GetPropertyBlock(m_Block);
            m_Block.SetColor("_BaseColor", c);
            m_Block.SetColor("_EmissionColor", c * (emission + m_Progress));
            m_Renderer.SetPropertyBlock(m_Block);
        }

        /// <summary>Flat 5-point star with thickness, ~14 cm wide, facing -Z.</summary>
        public static Mesh CreateMesh(float outer = 0.07f, float inner = 0.03f, float thickness = 0.02f)
        {
            const int points = 5;
            int rim = points * 2;
            var verts = new Vector3[2 + rim * 2];
            float hz = thickness / 2f;
            verts[0] = new Vector3(0f, 0f, -hz);       // front centre
            verts[1] = new Vector3(0f, 0f, hz);        // back centre
            for (int i = 0; i < rim; i++)
            {
                float r = (i % 2 == 0) ? outer : inner;
                float a = Mathf.PI / 2f + i * Mathf.PI / points;
                var p = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
                verts[2 + i] = p + new Vector3(0f, 0f, -hz * 0.3f);       // front rim (slightly flatter → bevel look)
                verts[2 + rim + i] = p + new Vector3(0f, 0f, hz * 0.3f);  // back rim
            }

            var tris = new System.Collections.Generic.List<int>();
            for (int i = 0; i < rim; i++)
            {
                int a = 2 + i, b = 2 + (i + 1) % rim;
                tris.AddRange(new[] { 0, b, a });                 // front (seen from -Z)
                tris.AddRange(new[] { 1, a + rim, b + rim });     // back
                tris.AddRange(new[] { a, b, b + rim, a, b + rim, a + rim }); // side (both windings: thin edge,
                tris.AddRange(new[] { a, b + rim, b, a, a + rim, b + rim }); // always visible)
            }

            var mesh = new Mesh { name = "Star" };
            mesh.vertices = verts;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
