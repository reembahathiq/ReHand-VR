using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Shows the poured water as falling droplets instead of a solid line.
    /// Put it on the task's stream object (the LineRenderer that WaterPlantsTask turns on while pouring).
    /// It hides the line, and while the line is on it sprays droplets from the spout's rose along the spout
    /// direction; they fall with gravity, splash into small drops where the line ends (soil or table),
    /// and the last drops still drip for a moment after pouring stops.
    /// Visual only, Play mode only: the task's water measurement is unchanged.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class WaterDroplets : MonoBehaviour
    {
        [Tooltip("Point where the water leaves the spout (SpoutTip).")]
        [SerializeField] Transform spoutTip;
        [Tooltip("A point further back on the spout (Spout); tip minus this = spray direction.")]
        [SerializeField] Transform spoutBase;
        [SerializeField] Material template;
        [SerializeField] Color waterColor = new Color(0.62f, 0.84f, 1f);

        [Header("Spray")]
        [SerializeField] float dropsPerSecond = 110f;
        [SerializeField] float exitSpeed = 0.35f;
        [SerializeField] float spread = 0.07f;
        [SerializeField] float roseRadius = 0.012f;
        [SerializeField] float dropSize = 0.0045f;
        [Tooltip("Seconds the spout keeps dripping after pouring stops.")]
        [SerializeField] float dripAfter = 0.5f;

        const int MaxDrops = 220;
        const float Gravity = 9.81f;

        struct Drop { public Vector3 pos, vel; public float size; public bool splash, alive; }

        LineRenderer m_Line;
        Drop[] m_Drops;
        Transform[] m_Views;
        Mesh m_Mesh;
        Material m_Mat;
        float m_Spawn, m_GroundY, m_LastPour = -99f;
        Vector3 m_Tip, m_Dir = Vector3.down;

        void Awake()
        {
            m_Line = GetComponent<LineRenderer>();
            m_Line.forceRenderingOff = true; // the droplets replace the line

            var b = new GardenMeshBuilder();
            b.Lathe(new[] { new Vector2(0f, -0.5f), new Vector2(0.35f, -0.35f), new Vector2(0.5f, 0f), new Vector2(0.35f, 0.35f), new Vector2(0f, 0.5f) },
                    8, Vector3.zero, Quaternion.identity);
            m_Mesh = b.ToMesh(new Mesh { name = "WaterDrop" });
            m_Mat = GardenMeshBuilder.MakeMaterial(template, null, waterColor, 0.95f, "WaterDrop");

            m_Drops = new Drop[MaxDrops];
            m_Views = new Transform[MaxDrops];
            for (int i = 0; i < MaxDrops; i++)
            {
                var go = new GameObject("Drop");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = m_Mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = m_Mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.SetActive(false);
                m_Views[i] = go.transform;
            }
        }

        void OnDestroy()
        {
            GardenMeshBuilder.Kill(m_Mesh);
            GardenMeshBuilder.Kill(m_Mat);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            bool pouring = m_Line.enabled && m_Line.positionCount >= 2;
            if (pouring)
            {
                m_LastPour = Time.time;
                m_Tip = spoutTip != null ? spoutTip.position : m_Line.GetPosition(0);
                m_GroundY = m_Line.GetPosition(1).y;
                if (spoutTip != null && spoutBase != null) m_Dir = (spoutTip.position - spoutBase.position).normalized;
            }
            else if (spoutTip != null)
            {
                m_Tip = spoutTip.position; // keep following the can while it drips
                if (spoutBase != null) m_Dir = (spoutTip.position - spoutBase.position).normalized;
            }

            // Spawn: full spray while pouring, a slowing drip just after.
            float since = Time.time - m_LastPour;
            float rate = pouring ? dropsPerSecond : (since < dripAfter ? dropsPerSecond * 0.08f * (1f - since / dripAfter) : 0f);
            m_Spawn += rate * dt;
            while (m_Spawn >= 1f) { m_Spawn -= 1f; Spawn(pouring); }

            for (int i = 0; i < MaxDrops; i++)
            {
                if (!m_Drops[i].alive) continue;
                ref Drop d = ref m_Drops[i];
                d.vel.y -= Gravity * dt;
                d.pos += d.vel * dt;
                if (d.pos.y <= m_GroundY)
                {
                    if (!d.splash) Splash(d.pos);
                    d.alive = false;
                    m_Views[i].gameObject.SetActive(false);
                    continue;
                }
                // Stretched along the motion, like a falling drop.
                float speed = d.vel.magnitude;
                var t = m_Views[i];
                t.SetPositionAndRotation(d.pos, speed > 0.01f ? Quaternion.LookRotation(d.vel) : Quaternion.identity);
                t.localScale = new Vector3(d.size, d.size, d.size * (1f + speed * 2.2f));
            }
        }

        void Spawn(bool fullSpray)
        {
            int i = Free();
            if (i < 0) return;
            // Random point on the rose face, around the spray direction.
            Vector3 side = Vector3.Cross(m_Dir, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(m_Dir, Vector3.forward);
            side.Normalize();
            Vector3 up = Vector3.Cross(side, m_Dir);
            Vector2 p = Random.insideUnitCircle * (fullSpray ? roseRadius : roseRadius * 0.3f);
            Vector3 pos = m_Tip + side * p.x + up * p.y;
            Vector3 vel = fullSpray ? m_Dir * exitSpeed * Random.Range(0.8f, 1.2f) + Random.insideUnitSphere * spread : Vector3.zero;
            Activate(i, pos, vel, dropSize * Random.Range(0.7f, 1.2f), false);
        }

        /// <summary>Two or three tiny drops jumping up where a drop lands.</summary>
        void Splash(Vector3 at)
        {
            int n = Random.Range(1, 3);
            for (int k = 0; k < n; k++)
            {
                int i = Free();
                if (i < 0) return;
                Vector2 h = Random.insideUnitCircle * 0.25f;
                Activate(i, new Vector3(at.x, m_GroundY + 0.001f, at.z), new Vector3(h.x, Random.Range(0.25f, 0.45f), h.y),
                         dropSize * 0.45f, true);
            }
        }

        void Activate(int i, Vector3 pos, Vector3 vel, float size, bool splash)
        {
            m_Drops[i] = new Drop { pos = pos, vel = vel, size = size, splash = splash, alive = true };
            m_Views[i].position = pos;
            m_Views[i].localScale = Vector3.one * size;
            m_Views[i].gameObject.SetActive(true);
        }

        int Free()
        {
            for (int i = 0; i < MaxDrops; i++) if (!m_Drops[i].alive) return i;
            return -1;
        }
    }
}
