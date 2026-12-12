using UnityEngine;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// Simple glow for bedroom target markers (today's pill box, curtain end marker, keyhole, door handle).
    /// Off = hidden, Idle = soft pulsing white/gold, Near = yellow, Done = green.
    /// Uses a MaterialPropertyBlock, so the shared material is never changed.
    /// </summary>
    public class MarkerGlow : MonoBehaviour
    {
        public enum GlowState { Off, Idle, Near, Done }

        [SerializeField] Renderer[] renderers = new Renderer[0];
        [Tooltip("URP Lit/Unlit color property.")]
        [SerializeField] string colorProperty = "_BaseColor";
        [SerializeField] Color idleColor = new Color(1f, 0.9f, 0.45f, 0.45f);
        [SerializeField] Color nearColor = new Color(1f, 0.8f, 0.2f, 0.65f);
        [SerializeField] Color doneColor = new Color(0.25f, 1f, 0.4f, 0.75f);
        [Tooltip("Idle glow pulses gently so the patient sees where to go.")]
        [SerializeField] float pulseSpeed = 2.5f;

        public GlowState State { get; private set; } = GlowState.Idle;

        MaterialPropertyBlock m_Block;
        int m_ColorId;

        void Awake()
        {
            m_Block = new MaterialPropertyBlock();
            m_ColorId = Shader.PropertyToID(colorProperty);
            if (renderers == null || renderers.Length == 0)
                renderers = GetComponentsInChildren<Renderer>(true);
            Apply();
        }

        public void SetState(GlowState state)
        {
            if (state == State && m_Block != null) return; // called every frame by tasks: keep the pulse
            State = state;
            Apply();
        }

        void Update()
        {
            if (State != GlowState.Idle) return;
            float k = 0.6f + 0.4f * Mathf.Sin(Time.time * pulseSpeed);
            var c = idleColor;
            c.a *= k;
            SetColor(c);
        }

        void Apply()
        {
            if (m_Block == null) return; // before Awake
            bool visible = State != GlowState.Off;
            foreach (var r in renderers)
                if (r != null) r.enabled = visible;

            switch (State)
            {
                case GlowState.Idle: SetColor(idleColor); break;
                case GlowState.Near: SetColor(nearColor); break;
                case GlowState.Done: SetColor(doneColor); break;
            }
        }

        void SetColor(Color c)
        {
            foreach (var r in renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(m_Block);
                m_Block.SetColor(m_ColorId, c);
                r.SetPropertyBlock(m_Block);
            }
        }
    }
}
