using System.Collections;
using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// G1 – Water the plants (wrist tilt / pronation, steadiness).
    /// The patient lifts the watering can and tilts it over 3 pots. Water flows while the can is held and
    /// tilted at least 'required tilt' toward its spout; it lands straight below the spout tip.
    /// Each pot fills while the stream is over it (its marker turns green when full, its plant grows).
    /// Success: all pots full. Full pots stay full between attempts.
    /// Failed attempt: in one pour, most of the water (> maxOutsideFraction) landed outside the pots,
    /// or the can was dropped.
    /// Level: required tilt = patient's pronation baseline × level %, clamped (lower level = less tilt).
    /// Layout (at task start): pots in a row on the table within reach of the AFFECTED arm, the can on the
    /// affected side next to them with its spout pointing inward, so pouring = forearm pronation.
    /// The scene positions are only a start: the task moves pots (with plant, soil, marker) and the can.
    /// </summary>
    public class WaterPlantsTask : TaskBase
    {
        [Header("G1 objects")]
        [SerializeField] XRGrabInteractable can;
        [Tooltip("Tip of the spout (child of the can). The can's forward axis points toward the spout.")]
        [SerializeField] Transform spout;
        [Tooltip("Pot pivots = centre of the pot opening (top).")]
        [SerializeField] Transform[] pots = new Transform[3];
        [Tooltip("Optional plant in each pot: grows while watered.")]
        [SerializeField] Transform[] plants = new Transform[3];
        [Tooltip("Ring marker above each pot (colour = state).")]
        [SerializeField] Renderer[] potMarkers = new Renderer[3];
        [Tooltip("Water stream from the spout (2 points).")]
        [SerializeField] LineRenderer stream;
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional looping pour sound on the can.")]
        [SerializeField] AudioSource pourSound;

        [Header("Rules")]
        [SerializeField] float potRadius = 0.09f;
        [Tooltip("Seconds of stream over a pot to fill it.")]
        [SerializeField] float fillSeconds = 2.5f;
        [SerializeField] float minTiltDeg = 25f;
        [SerializeField] float maxTiltDeg = 60f;
        [Tooltip("A pour (from start to stop) longer than this is checked for spilling (s).")]
        [SerializeField] float minPourToJudge = 1f;
        [SerializeField, Range(0.3f, 0.9f)] float maxOutsideFraction = 0.6f;
        [SerializeField] float dropBelowStart = 0.15f;
        [Tooltip("EDITOR ONLY (XR Device Simulator): the affected hand may grab the can with its ray. " +
                 "Ignored on the headset, where only a near grab counts.")]
        [SerializeField] bool allowRayGrabInEditor = true;

        [Header("Layout (metres, from the seat point / the affected shoulder)")]
        [Tooltip("Move pots and can for this patient at task start. Off = keep the scene positions.")]
        [SerializeField] bool adaptLayoutToPatient = true;
        [Tooltip("Pots: distance in front of the seat point (table near edge is at 0.45).")]
        [SerializeField] float potsDepth = 0.54f;
        [Tooltip("Distance between pot centres (pot is 0.16 wide, marker ring 0.22).")]
        [SerializeField] float potSpacing = 0.21f;
        [Tooltip("Middle pot: this far INWARD (toward the body centre) from the affected shoulder. " +
                 "The spout tip is about this far inward from the hand, so the hand pours in front of the shoulder.")]
        [SerializeField] float middlePotInward = 0.16f;
        [Tooltip("Can: distance in front of the seat point.")]
        [SerializeField] float canDepth = 0.53f;
        [Tooltip("Can: this far OUTWARD (affected side) from the affected shoulder.")]
        [SerializeField] float canOutward = 0.30f;

        [Header("Colours")]
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color wateringColor = new Color(0.35f, 0.75f, 1f, 0.6f);
        [SerializeField] Color fullColor = new Color(0.2f, 1f, 0.35f, 0.7f);

        public float RequiredTiltDeg { get; private set; } = 40f;

        float[] m_Fill;
        Vector3[] m_PlantScale;
        BloomingPlant[] m_Blooms; // optional flower on each plant (grows and opens with the water)
        Coroutine m_Finishing;    // all pots full: waiting for the roses to open before Succeed()
        Pose m_CanStart;
        float m_TableY;
        bool m_FiltersAdded;
        bool m_Resetting;

        // Current pour bout
        bool m_Pouring;
        float m_BoutTotal, m_BoutOutside;
        float m_Spilled, m_Poured;
        float m_TiltNow, m_BestTilt;
        int m_PotUnderStream = -1;
        MaterialPropertyBlock m_Block;

        void Awake()
        {
            m_Fill = new float[pots.Length];
            m_PlantScale = new Vector3[plants.Length];
            for (int i = 0; i < plants.Length; i++)
                if (plants[i] != null) m_PlantScale[i] = plants[i].localScale;
            m_Blooms = new BloomingPlant[plants.Length];
            for (int i = 0; i < plants.Length; i++)
                if (plants[i] != null) m_Blooms[i] = plants[i].GetComponent<BloomingPlant>();
            m_Block = new MaterialPropertyBlock();

            if (can != null)
            {
                m_CanStart = new Pose(can.transform.position, can.transform.rotation);
                m_TableY = can.transform.position.y;
                can.selectExited.AddListener(_ => OnCanReleased());
                can.enabled = false;
            }
            if (stream != null) stream.enabled = false;
            ApplyVisuals();
        }

        void Start()
        {
            // Lay out pots and can already for the room overview, so nothing jumps when the task starts.
            // (Before Begin() there is no Station yet: the seat frame is this object, which the blockout
            // builder puts on the seat point. Begin() arranges again from the real seat point.)
            Arrange();
            ResetCan();
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null && can != null)
            {
#if UNITY_EDITOR
                if (allowRayGrabInEditor)
                {
                    // Editor test only: affected hand still required, but the ray may grab from far
                    // (the can flies to the controller). The headset build always uses selectFilter (near grab).
                    can.selectFilters.Add(new UnityEngine.XR.Interaction.Toolkit.Filtering.XRSelectFilterDelegate(
                        (interactor, _) => ReHand.Tracking.HandSource.IsAffectedInteractor(interactor)));
                }
                else
#endif
                can.selectFilters.Add(selectFilter);
                m_FiltersAdded = true;
            }
            for (int i = 0; i < m_Fill.Length; i++) m_Fill[i] = 0f;
            m_Spilled = m_Poured = m_BestTilt = 0f;
            Arrange();
            ApplyVisuals();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            CancelFinish();
            StopPour(judge: false);
            ResetCan();
            if (can != null) can.enabled = true;
        }

        protected override void OnLevelChanged(int newLevel)
        {
            Arrange(); // new required tilt; full pots stay full
        }

        protected override void OnTaskEnd(bool success)
        {
            StopPour(judge: false);
            if (can != null) can.enabled = false;
        }

        protected override void OnTaskAbort()
        {
            CancelFinish();
            StopPour(judge: false);
            for (int i = 0; i < m_Fill.Length; i++) m_Fill[i] = 0f;
            ResetCan();
            if (can != null) can.enabled = false;
            ApplyVisuals();
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning || can == null || m_Finishing != null) return;

            // Dropped?
            if (!can.isSelected && can.transform.position.y < m_TableY - dropBelowStart)
            {
                StopPour(judge: false);
                FailAttempt("سقط إبريق الري");
                return;
            }

            m_TiltNow = Vector3.Angle(can.transform.up, Vector3.up);
            bool towardSpout = Vector3.Dot(can.transform.forward, Vector3.down) > 0.15f;
            bool pouring = can.isSelected && towardSpout && m_TiltNow >= RequiredTiltDeg;

            if (pouring) Pour(Time.deltaTime);
            else if (m_Pouring) StopPour(judge: true);

            ApplyVisuals();
        }

        void Pour(float dt)
        {
            if (!m_Pouring)
            {
                m_Pouring = true;
                m_BoutTotal = m_BoutOutside = 0f;
                if (pourSound != null && !pourSound.isPlaying) pourSound.Play();
            }
            m_BestTilt = Mathf.Max(m_BestTilt, m_TiltNow);

            // Water falls straight down from the spout tip.
            Vector3 tip = spout != null ? spout.position : can.transform.position;
            m_PotUnderStream = -1;
            for (int i = 0; i < pots.Length; i++)
            {
                if (pots[i] == null) continue;
                Vector3 d = tip - pots[i].position;
                d.y = 0f;
                if (d.magnitude <= potRadius && tip.y > pots[i].position.y) { m_PotUnderStream = i; break; }
            }

            m_BoutTotal += dt;
            m_Poured += dt;
            if (m_PotUnderStream >= 0)
            {
                int i = m_PotUnderStream;
                bool wasFull = m_Fill[i] >= 1f;
                m_Fill[i] = Mathf.Min(1f, m_Fill[i] + dt / Mathf.Max(0.1f, fillSeconds));
                if (!wasFull && m_Fill[i] >= 1f) OnPotFull(i);
            }
            else
            {
                m_BoutOutside += dt;
                m_Spilled += dt;
            }

            if (stream != null)
            {
                float groundY = m_PotUnderStream >= 0 ? pots[m_PotUnderStream].position.y : m_TableY;
                stream.enabled = true;
                stream.positionCount = 2;
                stream.SetPosition(0, tip);
                stream.SetPosition(1, new Vector3(tip.x, groundY, tip.z));
            }

            if (AllFull()) { StopPour(judge: false); m_Finishing = StartCoroutine(FinishAfterBloom()); }
        }

        void StopPour(bool judge)
        {
            if (stream != null) stream.enabled = false;
            if (pourSound != null) pourSound.Stop();
            m_PotUnderStream = -1;
            if (!m_Pouring) return;
            m_Pouring = false;

            if (judge && IsRunning && m_BoutTotal >= minPourToJudge && m_BoutOutside / m_BoutTotal > AfterRest(maxOutsideFraction, Mathf.Min(0.85f, maxOutsideFraction + 0.2f)))
                FailAttempt("معظم الماء خارج الأصيص");
        }

        /// <summary>
        /// All pots are full: let the patient watch the roses open (reward), then finish the task.
        /// Waits until every rose is fully open (max 4 s) plus a short moment.
        /// </summary>
        IEnumerator FinishAfterBloom()
        {
            float start = Time.time;
            while (Time.time - start < 4f)
            {
                bool allOpen = true;
                foreach (var b in m_Blooms) if (b != null && !b.IsFullyOpen) allOpen = false;
                if (allOpen) break;
                yield return null;
            }
            yield return new WaitForSeconds(1.2f);
            m_Finishing = null;
            Succeed();
        }

        void CancelFinish()
        {
            if (m_Finishing != null) StopCoroutine(m_Finishing);
            m_Finishing = null;
        }

        void OnPotFull(int i)
        {
            AwardXP(10, "pot watered");
            Notify("pot_full", (i + 1).ToString());
            RecordBest("canTiltDeg", m_BestTilt, "deg");
            if (AllFull())
            {
                float spill = m_Poured > 0f ? 100f * m_Spilled / m_Poured : 0f;
                RecordBest("spillPercent", spill, "%", higherIsBetter: false);
            }
        }

        void OnCanReleased()
        {
            if (m_Resetting || !IsRunning) return;
            if (m_Pouring) StopPour(judge: true); // released while pouring: judge that pour
        }

        // ---------- Layout / visuals ----------

        void Arrange()
        {
            var profile = PatientProfile.Current;
            RequiredTiltDeg = Mathf.Clamp(profile.maxPronationDeg * LevelPercent / 100f, minTiltDeg, maxTiltDeg);
            // After the rest: clearly easier – less tilt needed (and more water may miss, see the pour check).
            RequiredTiltDeg = AfterRest(RequiredTiltDeg, Mathf.Max(10f, RequiredTiltDeg - 15f));

            if (!adaptLayoutToPatient || can == null) return;
            TaskLayout.SeatFrame(this, out var seat, out var fwd, out var right, out float sideSign);

            // Work from the SEAT (not the live head) so the objects always stay on the table.
            // Shoulder offset 0.17 m sideways = RehabMath convention. 'outward' points to the affected side.
            Vector3 outward = right * sideSign;
            Vector3 shoulder = seat.position + outward * 0.17f;
            shoulder.y = 0f;

            // Pots in a row, pot 1 nearest the body centre.
            int n = pots.Length;
            for (int i = 0; i < n; i++)
            {
                if (pots[i] == null) continue;
                float side = -middlePotInward + (i - (n - 1) * 0.5f) * potSpacing;
                Vector3 target = shoulder + outward * side + fwd * potsDepth;
                target.y = pots[i].position.y;
                MovePot(i, target - pots[i].position);
            }

            // Can on the affected side, spout pointing inward (toward the pots).
            Vector3 p = shoulder + outward * canOutward + fwd * canDepth;
            p.y = m_TableY;
            m_CanStart = new Pose(p, Quaternion.LookRotation(-outward));
        }

        /// <summary>
        /// Moves pot i and what belongs to it: opening point, plant, marker ring, and the
        /// pot body / soil found next to the opening by their blockout names (Pot_N, Soil_N).
        /// </summary>
        void MovePot(int i, Vector3 delta)
        {
            if (delta.sqrMagnitude < 1e-8f) return;
            var parts = new List<Transform> { pots[i] };
            if (i < plants.Length && plants[i] != null) parts.Add(plants[i]);
            if (i < potMarkers.Length && potMarkers[i] != null) parts.Add(potMarkers[i].transform);
            if (pots[i].parent != null)
            {
                parts.Add(pots[i].parent.Find($"Pot_{i + 1}"));
                parts.Add(pots[i].parent.Find($"Soil_{i + 1}"));
            }
            foreach (var t in parts)
            {
                if (t == null) continue;
                if (t != pots[i] && t.IsChildOf(pots[i])) continue; // already moves with its parent
                t.position += delta;
            }
            Physics.SyncTransforms(); // pot colliders are static: update them before the can is reset
        }

        void ResetCan()
        {
            if (can == null) return;
            m_Resetting = true;
            GrabbableReset.Reset(can, m_CanStart);
            m_Resetting = false;
        }

        void ApplyVisuals()
        {
            for (int i = 0; i < pots.Length; i++)
            {
                float f = i < m_Fill.Length ? m_Fill[i] : 0f;
                if (i < plants.Length && plants[i] != null)
                {
                    if (m_Blooms[i] != null) m_Blooms[i].SetGrowth(f);   // grows, then opens into a flower
                    else plants[i].localScale = m_PlantScale[i] * Mathf.Lerp(0.55f, 1f, f);
                }
                if (i < potMarkers.Length && potMarkers[i] != null)
                {
                    Color c = f >= 1f ? fullColor : (i == m_PotUnderStream ? wateringColor : idleColor);
                    potMarkers[i].GetPropertyBlock(m_Block);
                    m_Block.SetColor("_BaseColor", c);
                    potMarkers[i].SetPropertyBlock(m_Block);
                }
            }
        }

        bool AllFull()
        {
            for (int i = 0; i < pots.Length; i++)
                if (pots[i] != null && m_Fill[i] < 1f) return false;
            return true;
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("ميلان الإبريق", $"{m_TiltNow:0}°"));
            rows.Add(("الميلان المطلوب", $"{RequiredTiltDeg:0}°"));
            int full = 0;
            foreach (var f in m_Fill) if (f >= 1f) full++;
            rows.Add(("الأصص الممتلئة", $"{full}/{pots.Length}"));
            float spill = m_Poured > 0f ? 100f * m_Spilled / m_Poured : 0f;
            rows.Add(("الماء خارج الأصص", $"{spill:0}%"));
        }
    }
}
