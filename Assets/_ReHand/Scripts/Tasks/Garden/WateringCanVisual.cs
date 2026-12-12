using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Classic painted-metal garden watering can built in code: rounded tank with a rolled foot and seam beads,
    /// a domed top with a fill opening, a long tapered spout with a brace, a brass sprinkler head (rose)
    /// at the spout tip, an arched top handle and a back handle.
    /// Pivot = bottom centre of the tank; +Z = toward the spout (the way the can pours).
    /// The rose ends exactly at 'spoutTip' (if set), so the water starts where the task measures it.
    /// Visual only: the can keeps its own collider and grab setup. Built on enable (edit mode too), never saved.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class WateringCanVisual : MonoBehaviour
    {
        [Tooltip("Where the water comes out (the task's spout point). The spout is aimed at it.")]
        [SerializeField] Transform spoutTip;
        [Tooltip("Optional point further back on the spout line (old Spout object): the spout follows tip→this line.")]
        [SerializeField] Transform spoutBase;
        [SerializeField] Color paint = new Color(0.22f, 0.50f, 0.38f);
        [SerializeField] Color brass = new Color(0.80f, 0.60f, 0.25f);
        [SerializeField] Material template;

        const string PaintName = "CanPaint", BrassName = "CanRose";
        GameObject m_Paint, m_Brass;
        Mesh m_PaintMesh, m_BrassMesh;
        Material m_PaintMat, m_BrassMat;
        bool m_Dirty;

        void OnEnable() { Build(); }

        void OnDisable()
        {
            foreach (Object o in new Object[] { m_Paint, m_Brass, m_PaintMesh, m_BrassMesh, m_PaintMat, m_BrassMat })
                GardenMeshBuilder.Kill(o);
            m_Paint = m_Brass = null;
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
            if (m_Paint != null) return;
            foreach (var n in new[] { PaintName, BrassName })
            {
                var old = transform.Find(n);
                if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            }

            m_PaintMat = GardenMeshBuilder.MakeMaterial(template, null, paint, 0.6f, "CanPaint");
            if (m_PaintMat.HasProperty("_Metallic")) m_PaintMat.SetFloat("_Metallic", 0.3f);
            m_BrassMat = GardenMeshBuilder.MakeMaterial(template, null, brass, 0.7f, "CanBrass");
            if (m_BrassMat.HasProperty("_Metallic")) m_BrassMat.SetFloat("_Metallic", 0.85f);
            m_Paint = GardenMeshBuilder.MakeChild(transform, PaintName, out m_PaintMesh, m_PaintMat);
            m_Brass = GardenMeshBuilder.MakeChild(transform, BrassName, out m_BrassMesh, m_BrassMat);

            // Tip of the spout in this object's space (default matches the blockout SpoutTip).
            Vector3 tip = spoutTip != null ? transform.InverseTransformPoint(spoutTip.position) : new Vector3(0f, 0.16f, 0.16f);
            Vector3 s = transform.lossyScale;
            m_Paint.transform.localScale = m_Brass.transform.localScale = new Vector3(1f / Safe(s.x), 1f / Safe(s.y), 1f / Safe(s.z));
            tip = Vector3.Scale(tip, s); // build in metres
            // Spout line: through spoutBase if given (same direction the water sprays), else a fixed angle.
            Vector3 lineDir = new Vector3(0f, 0.125f, 0.11f).normalized;
            if (spoutTip != null && spoutBase != null)
            {
                Vector3 bp = Vector3.Scale(transform.InverseTransformPoint(spoutBase.position), s);
                if ((tip - bp).sqrMagnitude > 1e-6f && (tip - bp).z > 0.001f) lineDir = (tip - bp).normalized;
            }

            var b = new GardenMeshBuilder();

            // Tank: rolled foot, two seam beads, shoulder, dome and a rolled fill opening.
            var body = new List<Vector2>
            {
                new Vector2(0f, 0f), new Vector2(0.058f, 0f), new Vector2(0.062f, 0.004f), new Vector2(0.062f, 0.010f),
                new Vector2(0.060f, 0.012f), new Vector2(0.061f, 0.030f), new Vector2(0.064f, 0.032f), new Vector2(0.064f, 0.036f),
                new Vector2(0.061f, 0.038f), new Vector2(0.062f, 0.080f), new Vector2(0.061f, 0.120f), new Vector2(0.064f, 0.122f),
                new Vector2(0.064f, 0.126f), new Vector2(0.060f, 0.128f), new Vector2(0.056f, 0.145f), new Vector2(0.045f, 0.158f),
                new Vector2(0.030f, 0.163f), new Vector2(0.024f, 0.165f), new Vector2(0.026f, 0.172f), new Vector2(0.022f, 0.174f),
                new Vector2(0.020f, 0.160f), new Vector2(0f, 0.160f)
            };
            b.Lathe(body, 32, Vector3.zero, Quaternion.identity);

            // Spout from the lower front of the tank up to the rose, tapering; a thin brace holds it.
            // The spout starts where its line meets the front of the tank (z = 0.05).
            Vector3 dir = lineDir;
            Vector3 spoutStart = tip - dir * Mathf.Max(0.03f, (tip.z - 0.05f) / Mathf.Max(0.05f, dir.z));
            spoutStart.y = Mathf.Clamp(spoutStart.y, 0.03f, 0.11f);
            const float roseLength = 0.021f;
            b.TurnedRod(spoutStart, tip - dir * (roseLength - 0.003f),
                new[] { new Vector2(0f, 0.012f), new Vector2(0.1f, 0.011f), new Vector2(1f, 0.0065f) }, 10);
            Rod(b, new Vector3(0f, 0.11f, 0.058f), Vector3.Lerp(spoutStart, tip, 0.55f), 0.003f, 6);

            // Arched top handle (front to back) and a back handle loop.
            var arc = new List<Vector3>();
            for (int i = 0; i <= 8; i++)
            {
                float t = i / 8f;
                arc.Add(new Vector3(0f, 0.15f + 0.07f * Mathf.Sin(Mathf.PI * t), 0.03f - 0.08f * t));
            }
            Tube(b, arc, 0.007f);
            var back = new List<Vector3>();
            for (int i = 0; i <= 7; i++)
            {
                float t = i / 7f;
                back.Add(new Vector3(0f, 0.13f - 0.09f * t, -0.058f - 0.035f * Mathf.Sin(Mathf.PI * t)));
            }
            Tube(b, back, 0.0065f);
            b.ToMesh(m_PaintMesh);

            // Brass rose: a flared cone whose flat face is at the tip.
            var rb = new GardenMeshBuilder();
            rb.Lathe(new[]
            {
                new Vector2(0f, 0f), new Vector2(0.0075f, 0f), new Vector2(0.012f, 0.008f), new Vector2(0.018f, 0.016f),
                new Vector2(0.019f, 0.020f), new Vector2(0.017f, roseLength), new Vector2(0f, roseLength)
            }, 20, tip - dir * roseLength, Quaternion.FromToRotation(Vector3.up, dir));
            rb.ToMesh(m_BrassMesh);
        }

        /// <summary>Plain rod of constant radius.</summary>
        static void Rod(GardenMeshBuilder b, Vector3 a, Vector3 c, float r, int segs)
            => b.TurnedRod(a, c, new[] { new Vector2(0f, r), new Vector2(1f, r) }, segs);

        /// <summary>Bent tube through points: overlapping rods with a small ball at each joint (no gaps).</summary>
        static void Tube(GardenMeshBuilder b, IList<Vector3> pts, float r)
        {
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 d = (pts[i + 1] - pts[i]).normalized * (r * 0.5f);
                Rod(b, pts[i] - d, pts[i + 1] + d, r, 8);
            }
            for (int i = 1; i < pts.Count - 1; i++)
                b.Lathe(new[] { new Vector2(0f, -r), new Vector2(r * 0.7f, -r * 0.7f), new Vector2(r, 0f), new Vector2(r * 0.7f, r * 0.7f), new Vector2(0f, r) },
                        8, pts[i], Quaternion.identity);
        }

        static float Safe(float v) => Mathf.Abs(v) < 1e-4f ? 1f : v;
    }
}
