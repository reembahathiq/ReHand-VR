using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks
{
    /// <summary>
    /// A container target that takes SEVERAL objects (basket, pill box compartment).
    /// An accepted object counts as placed when it rests inside the zone (not held, slow) for restSeconds;
    /// then it is locked (kinematic, not grabbable). PlacementTarget is for one object on an exact spot;
    /// this is for "drop it in the container".
    /// Needs a BoxCollider (set to trigger) that covers the inside of the container.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class MultiDropZone : MonoBehaviour
    {
        [SerializeField] List<Rigidbody> acceptedObjects = new List<Rigidbody>();
        [SerializeField] float restSeconds = 0.5f;
        [SerializeField] float maxRestSpeed = 0.05f;
        [SerializeField] bool lockWhenPlaced = true;

        [Header("Marker (glowing ring/outline)")]
        [SerializeField] Renderer markerRenderer;
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color nearColor = new Color(1f, 0.85f, 0.3f, 0.55f);
        [SerializeField] Color placedColor = new Color(0.2f, 1f, 0.35f, 0.7f);

        public event Action<MultiDropZone, Rigidbody> Placed;

        public int PlacedCount => m_Placed.Count;
        public bool IsPlaced(Rigidbody rb) => m_Placed.Contains(rb);

        BoxCollider m_Box;
        readonly HashSet<Rigidbody> m_Placed = new HashSet<Rigidbody>();
        readonly Dictionary<Rigidbody, float> m_Rest = new Dictionary<Rigidbody, float>();
        readonly Dictionary<Rigidbody, Vector3> m_LastPos = new Dictionary<Rigidbody, Vector3>();
        MaterialPropertyBlock m_Block;
        float m_PlacedFlashUntil;

        void Awake()
        {
            m_Box = GetComponent<BoxCollider>();
            m_Box.isTrigger = true;
            m_Block = new MaterialPropertyBlock();
            SetColor(idleColor);
        }

        /// <summary>True if the object's centre is inside the zone now.</summary>
        public bool Contains(Rigidbody rb)
        {
            if (rb == null) return false;
            if (m_Box == null) m_Box = GetComponent<BoxCollider>();
            Vector3 local = transform.InverseTransformPoint(rb.position) - m_Box.center;
            Vector3 h = m_Box.size * 0.5f;
            return Mathf.Abs(local.x) <= h.x && Mathf.Abs(local.y) <= h.y && Mathf.Abs(local.z) <= h.z;
        }

        /// <summary>True if the object is above the zone's opening (for a "you are over it" marker colour).</summary>
        public bool IsAbove(Rigidbody rb, float height = 0.5f)
        {
            if (rb == null) return false;
            if (m_Box == null) m_Box = GetComponent<BoxCollider>();
            Vector3 local = transform.InverseTransformPoint(rb.position) - m_Box.center;
            Vector3 h = m_Box.size * 0.5f;
            return Mathf.Abs(local.x) <= h.x && Mathf.Abs(local.z) <= h.z && local.y > -h.y && local.y < h.y + height;
        }

        /// <summary>Accept one more object (e.g. pills created at runtime).</summary>
        public void Accept(Rigidbody rb)
        {
            if (rb != null && !acceptedObjects.Contains(rb)) acceptedObjects.Add(rb);
        }

        /// <summary>Un-place one object (e.g. not counted because of trunk lean); others stay placed.</summary>
        public void Forget(Rigidbody rb)
        {
            if (rb == null) return;
            if (m_Placed.Remove(rb)) SetLocked(rb, false);
            m_Rest.Remove(rb);
            m_LastPos.Remove(rb);
        }

        /// <summary>Turn the marker glow on/off (e.g. only today's pill box glows).</summary>
        public void SetMarkerVisible(bool visible)
        {
            if (markerRenderer != null) markerRenderer.enabled = visible;
        }

        public void ResetZone()
        {
            foreach (var rb in m_Placed) if (rb != null) SetLocked(rb, false);
            m_Placed.Clear();
            m_Rest.Clear();
            m_LastPos.Clear();
            SetColor(idleColor);
        }

        void FixedUpdate()
        {
            bool anyNear = false;
            float dt = Mathf.Max(Time.fixedDeltaTime, 0.0001f);
            foreach (var rb in acceptedObjects)
            {
                if (rb == null || m_Placed.Contains(rb)) continue;

                bool held = rb.TryGetComponent(out XRGrabInteractable g) && g.isSelected;
                if (held && IsAbove(rb)) anyNear = true;

                if (!Contains(rb)) { m_Rest.Remove(rb); m_LastPos.Remove(rb); continue; }
                anyNear = true;

                float speed = m_LastPos.TryGetValue(rb, out var last) ? (rb.position - last).magnitude / dt : 0f;
                m_LastPos[rb] = rb.position;

                if (!held && speed < maxRestSpeed)
                {
                    m_Rest.TryGetValue(rb, out float t);
                    t += dt;
                    m_Rest[rb] = t;
                    if (t >= restSeconds) Place(rb);
                }
                else m_Rest[rb] = 0f;
            }

            if (Time.time < m_PlacedFlashUntil) SetColor(placedColor);
            else SetColor(anyNear ? nearColor : idleColor);
        }

        void Place(Rigidbody rb)
        {
            m_Placed.Add(rb);
            m_Rest.Remove(rb);
            if (lockWhenPlaced) SetLocked(rb, true);
            m_PlacedFlashUntil = Time.time + 1f;
            Placed?.Invoke(this, rb);
        }

        static void SetLocked(Rigidbody rb, bool locked)
        {
            if (locked)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            rb.isKinematic = locked;
            if (rb.TryGetComponent(out XRGrabInteractable g)) g.enabled = !locked;
        }

        void SetColor(Color c)
        {
            if (markerRenderer == null) return;
            markerRenderer.GetPropertyBlock(m_Block);
            m_Block.SetColor("_BaseColor", c);
            markerRenderer.SetPropertyBlock(m_Block);
        }
    }
}
