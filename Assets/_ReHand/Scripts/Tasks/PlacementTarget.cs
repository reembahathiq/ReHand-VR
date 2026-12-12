using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks
{
    /// <summary>
    /// Target marker: a soft glowing ring / ghost outline where an object must go.
    /// Turns green when the object is close and aligned. "Placed" when the object is
    /// NOT held, inside tolerance, and resting (slow) for restSeconds.
    ///
    /// Put it on the marker GameObject with a Box or Sphere collider (Is Trigger ON).
    /// The marker's pivot = where the object's pivot must be; marker up = object up.
    /// Detection uses Physics.Overlap each physics step, so a resting (sleeping)
    /// rigidbody is still seen.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class PlacementTarget : MonoBehaviour
    {
        [Header("Which objects may go here")]
        [Tooltip("Specific objects. Leave empty to accept any rigidbody with 'Accepted Tag'.")]
        [SerializeField] List<Rigidbody> acceptedObjects = new List<Rigidbody>();
        [SerializeField] string acceptedTag = "";

        [Header("Success rules")]
        [Tooltip("Max distance object pivot ↔ marker pivot (m). Plates: 0.01.")]
        [SerializeField] float positionTolerance = 0.03f;
        [Tooltip("Ignore height difference (measure only along the surface).")]
        [SerializeField] bool horizontalOnly = false;
        [Tooltip("Max angle between object up and marker up (deg). 0 = ignore.")]
        [SerializeField] float maxTiltDeg = 20f;
        [Tooltip("Object must move slower than this (m/s) to count as resting / not sliding.")]
        [SerializeField] float maxRestSpeed = 0.02f;
        [Tooltip("Seconds it must rest correctly. K1 cups: 1.")]
        [SerializeField] float restSeconds = 1f;
        [Tooltip("If > 0: released faster than this (m/s) = bad release (thrown). K1: 0.05.")]
        [SerializeField] float maxReleaseSpeed = 0f;

        [Header("After placing")]
        [Tooltip("Placed objects stay: freeze and stop being grabbable.")]
        [SerializeField] bool lockWhenPlaced = true;

        [Header("Look")]
        [SerializeField] Renderer markerRenderer;
        [Tooltip("URP Lit/Unlit color property.")]
        [SerializeField] string colorProperty = "_BaseColor";
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color nearColor = new Color(1f, 0.85f, 0.3f, 0.5f);
        [SerializeField] Color alignedColor = new Color(0.2f, 1f, 0.35f, 0.7f);

        [Header("Events")]
        public UnityEvent<GameObject> onPlaced;
        public UnityEvent<GameObject> onRemoved;
        public UnityEvent<GameObject> onReleasedTooFast;

        /// <summary>C# events for task scripts: (target, object).</summary>
        public event Action<PlacementTarget, Rigidbody> Placed;
        public event Action<PlacementTarget, Rigidbody> ReleasedTooFast;

        public bool IsPlaced => PlacedObject != null;
        public Rigidbody PlacedObject { get; private set; }
        public Rigidbody Candidate { get; private set; }
        public bool CandidateAligned { get; private set; }

        /// <summary>Error of the last placement (m), for best values.</summary>
        public float LastPlacementError { get; private set; }

        Collider m_Collider;
        readonly Collider[] m_Hits = new Collider[16];
        readonly HashSet<Rigidbody> m_Inside = new HashSet<Rigidbody>();
        MaterialPropertyBlock m_Block;
        int m_ColorId;

        Vector3 m_LastPos;
        float m_Speed;
        float m_RestTimer;
        bool m_WasHeld;
        bool m_BadRelease;

        void Awake()
        {
            m_Collider = GetComponent<Collider>();
            m_Collider.isTrigger = true;
            m_Block = new MaterialPropertyBlock();
            m_ColorId = Shader.PropertyToID(colorProperty);
            SetColor(idleColor);
        }

        // ---------- Public helpers ----------

        public bool Accepts(Rigidbody rb)
        {
            if (rb == null) return false;
            if (acceptedObjects != null && acceptedObjects.Count > 0) return acceptedObjects.Contains(rb);
            return !string.IsNullOrEmpty(acceptedTag) && rb.CompareTag(acceptedTag);
        }

        /// <summary>True if the object is inside the marker zone right now (e.g. "released outside marker" checks).</summary>
        public bool Contains(Rigidbody rb)
        {
            CollectInside();
            return m_Inside.Contains(rb);
        }

        /// <summary>Distance error to the marker (m), using the horizontalOnly rule.</summary>
        public float ErrorOf(Transform obj)
        {
            Vector3 d = obj.position - transform.position;
            if (horizontalOnly) d = Vector3.ProjectOnPlane(d, transform.up);
            return d.magnitude;
        }

        public bool IsAligned(Transform obj)
        {
            if (ErrorOf(obj) > positionTolerance) return false;
            return maxTiltDeg <= 0f || Vector3.Angle(obj.up, transform.up) <= maxTiltDeg;
        }

        /// <summary>Empty the marker (full task reset). Unlocks the placed object.</summary>
        public void ResetTarget()
        {
            if (PlacedObject != null) SetLocked(PlacedObject, false);
            PlacedObject = null;
            Candidate = null;
            m_RestTimer = 0f;
            m_BadRelease = false;
            SetColor(idleColor);
        }

        /// <summary>Change tolerance at runtime (e.g. from the task's level).</summary>
        public void SetPositionTolerance(float metres) => positionTolerance = Mathf.Max(0.001f, metres);

        // ---------- Physics loop ----------

        void FixedUpdate()
        {
            if (IsPlaced)
            {
                // Locked objects stay; unlocked ones can be taken away.
                if (!lockWhenPlaced && (ErrorOf(PlacedObject.transform) > positionTolerance * 2f || IsHeld(PlacedObject)))
                {
                    var removed = PlacedObject;
                    PlacedObject = null;
                    onRemoved?.Invoke(removed.gameObject);
                }
                return;
            }

            CollectInside();
            Rigidbody best = null;
            float bestErr = float.MaxValue;
            foreach (var rb in m_Inside)
            {
                float e = ErrorOf(rb.transform);
                if (e < bestErr) { bestErr = e; best = rb; }
            }

            if (best != Candidate)
            {
                Candidate = best;
                m_RestTimer = 0f;
                m_BadRelease = false;
                m_WasHeld = best != null && IsHeld(best);
                if (best != null) m_LastPos = best.position;
                m_Speed = 0f;
            }

            if (Candidate == null)
            {
                CandidateAligned = false;
                SetColor(idleColor);
                return;
            }

            // Speed from position change (works while held / kinematic too).
            Vector3 pos = Candidate.position;
            m_Speed = (pos - m_LastPos).magnitude / Mathf.Max(Time.fixedDeltaTime, 0.0001f);
            m_LastPos = pos;

            bool held = IsHeld(Candidate);
            if (m_WasHeld && !held && maxReleaseSpeed > 0f && m_Speed > maxReleaseSpeed)
            {
                m_BadRelease = true;
                onReleasedTooFast?.Invoke(Candidate.gameObject);
                ReleasedTooFast?.Invoke(this, Candidate);
            }
            if (held) m_BadRelease = false; // grabbed again: new chance
            m_WasHeld = held;

            CandidateAligned = IsAligned(Candidate.transform);
            SetColor(CandidateAligned ? alignedColor : nearColor);

            if (!held && !m_BadRelease && CandidateAligned && m_Speed < maxRestSpeed)
                m_RestTimer += Time.fixedDeltaTime;
            else
                m_RestTimer = 0f;

            if (m_RestTimer >= restSeconds)
                Place(Candidate);
        }

        void Place(Rigidbody rb)
        {
            PlacedObject = rb;
            Candidate = null;
            LastPlacementError = ErrorOf(rb.transform);
            if (lockWhenPlaced) SetLocked(rb, true);
            SetColor(alignedColor);
            onPlaced?.Invoke(rb.gameObject);
            Placed?.Invoke(this, rb);
        }

        void CollectInside()
        {
            m_Inside.Clear();
            int count;
            var t = transform;

            if (m_Collider is BoxCollider box)
            {
                Vector3 center = t.TransformPoint(box.center);
                Vector3 half = Vector3.Scale(box.size * 0.5f, t.lossyScale);
                half = new Vector3(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z));
                count = Physics.OverlapBoxNonAlloc(center, half, m_Hits, t.rotation, ~0, QueryTriggerInteraction.Ignore);
            }
            else if (m_Collider is SphereCollider sphere)
            {
                Vector3 center = t.TransformPoint(sphere.center);
                float r = sphere.radius * Mathf.Max(Mathf.Abs(t.lossyScale.x), Mathf.Abs(t.lossyScale.y), Mathf.Abs(t.lossyScale.z));
                count = Physics.OverlapSphereNonAlloc(center, r, m_Hits, ~0, QueryTriggerInteraction.Ignore);
            }
            else
            {
                var b = m_Collider.bounds;
                count = Physics.OverlapBoxNonAlloc(b.center, b.extents, m_Hits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            }

            for (int i = 0; i < count; i++)
            {
                var rb = m_Hits[i].attachedRigidbody;
                if (Accepts(rb)) m_Inside.Add(rb);
            }
        }

        static bool IsHeld(Rigidbody rb)
        {
            return rb.TryGetComponent(out XRGrabInteractable grab) && grab.isSelected;
        }

        static void SetLocked(Rigidbody rb, bool locked)
        {
            if (rb.TryGetComponent(out XRGrabInteractable grab)) grab.enabled = !locked;
            if (locked && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            rb.isKinematic = locked;
        }

        void SetColor(Color c)
        {
            if (markerRenderer == null) return;
            markerRenderer.GetPropertyBlock(m_Block);
            m_Block.SetColor(m_ColorId, c);
            markerRenderer.SetPropertyBlock(m_Block);
        }
    }
}
