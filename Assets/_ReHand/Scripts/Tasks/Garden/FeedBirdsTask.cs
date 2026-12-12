using System.Collections;
using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// G3 – Feed the birds (very simple). No buttons: everything works by distance.
    ///   • From the start of the scene a small table stands in front of the G3 seat with a full seed dish on it.
    ///     The table never moves and never disappears.
    ///   1. Bring the hand to the dish      → the dish sticks to the hand (leaves the table).
    ///   2. Bring the dish near the bird    → the bird flies to the dish, eats and chirps, +1 point.
    ///   3. The dish leaves the hand and a new full dish appears on the table → repeat.
    ///   After 3 points: "أحسنت!" and the task ends (success).
    /// The hand is the affected hand from HandSource (tracked hand or controller); this script never moves it.
    /// </summary>
    public class FeedBirdsTask : TaskBase
    {
        [Header("G3 objects")]
        [Tooltip("The bird (pivot = its feet).")]
        [SerializeField] Transform bird;
        [Tooltip("Bird house perch: the branch starts there.")]
        [SerializeField] Transform perch;
        [Tooltip("Seed dish (with SeedDish). This one sits on the hand; a copy sits on the table.")]
        [SerializeField] Transform seeds;
        [Tooltip("Soft ring on the table under the dish; turns green when the hand is there.")]
        [SerializeField] Renderer holdMarker;
        [SerializeField] AudioSource chirp;

        [Header("Layout (from the seat: toward the affected side, height above the floor, forward) in metres")]
        [SerializeField] Vector3 tableOffset = new Vector3(0.15f, 0.8f, 0.4f);
        [SerializeField] Vector3 birdOffset = new Vector3(-0.1f, 1.15f, 0.5f);
        [Tooltip("Distance between the birds on the branch (m), toward the middle.")]
        [SerializeField] float birdSpacing = 0.4f;

        [Header("Rules")]
        [SerializeField] int birdsToFeed = 3;
        [Tooltip("The hand takes the dish closer than this (m).")]
        [SerializeField] float takeRadius = 0.15f;
        [Tooltip("The dish counts as 'in the ring' by the bird house closer than this (m).")]
        [SerializeField] float ringRadius = 0.12f;
        [Tooltip("With the dish in the hand, the bird notices it (turns and hops) when the dish is this close to the ring (m).")]
        [SerializeField] float noticeRadius = 0.4f;

        [Header("Easier target (lower the ring when he can't reach it)")]
        [Tooltip("Carrying the dish this long without reaching the ring lowers the ring one step (s).")]
        [SerializeField] float lowerAfterSeconds = 30f;
        [Tooltip("How much the ring goes down each time (m).")]
        [SerializeField] float lowerStep = 0.1f;
        [Tooltip("The ring never goes lower than this height above the floor (m).")]
        [SerializeField] float minRingHeight = 0.95f;
        [Tooltip("Shoulder counts as steady when its angle moves less than this over the last second (°).")]
        [SerializeField] float steadyShoulderDeg = 3f;

        [Header("Eating (the bird pecks with its beak from the dish rim)")]
        [Tooltip("Distance from the dish centre to the bird's feet on the rim (m). Dish radius is 0.065.")]
        [SerializeField] float rimStandRadius = 0.06f;
        [Tooltip("Height of the feet above the dish centre point (m) = top of the rim.")]
        [SerializeField] float rimStandHeight = 0.02f;
        [Tooltip("Neck point in the bird's local space: the head turns around it.")]
        [SerializeField] Vector3 neckLocal = new Vector3(0f, 0.06f, 0.02f);
        [Tooltip("How far the head dips down per peck (°).")]
        [SerializeField] float peckHeadDip = 55f;
        [Tooltip("How far the body leans toward the seeds while pecking (°).")]
        [SerializeField] float peckBodyLean = 35f;

        [Header("Colours")]
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color nearColor = new Color(0.2f, 1f, 0.35f, 0.6f);

        enum Step { DishOnTable, DishInHand, BirdEating, Finished }

        Step m_Step = Step.DishOnTable;
        int m_Fed;
        Vector3 m_Hand;
        Transform m_Table, m_TableDish, m_Branch, m_Post;
        Transform[] m_Birds = new Transform[0];
        Vector3[] m_Homes = new Vector3[0];
        int CurIndex => Mathf.Clamp(m_Fed, 0, Mathf.Max(0, m_Birds.Length - 1));
        Transform CurBird => m_Birds.Length > 0 ? m_Birds[CurIndex] : null;
        Vector3 CurHome => m_Homes.Length > 0 ? m_Homes[CurIndex] : transform.position;
        MaterialPropertyBlock m_Block;
        readonly List<Object> m_Made = new List<Object>();

        // ---------- Scene start: the table and its dish are there from the beginning ----------

        void Awake()
        {
            m_Block = new MaterialPropertyBlock();
            if (seeds != null) seeds.gameObject.SetActive(false);   // nothing on the hand yet
            if (holdMarker != null) holdMarker.enabled = false;
        }

        void Start()
        {
            BuildWorld();
            PlaceWorld();
            SetTableDish(true);
        }

        // The table is pinned: if anything ever moves it (or the dish on it), it goes straight back.
        Vector3 m_TablePos;
        Quaternion m_TableRot;
        bool m_TablePinned;

        void LateUpdate()
        {
            if (!m_TablePinned || m_Table == null) return;
            if ((m_Table.position - m_TablePos).sqrMagnitude > 1e-6f || Quaternion.Angle(m_Table.rotation, m_TableRot) > 0.1f)
            {
                Log($"the table was moved to {m_Table.position} – put back at {m_TablePos}");
                m_Table.SetPositionAndRotation(m_TablePos, m_TableRot);
            }
            if (m_TableDish != null && m_TableDish.localPosition.sqrMagnitude > 1e-6f)
            {
                Log($"the table dish was moved ({m_TableDish.localPosition}) – put back");
                m_TableDish.localPosition = Vector3.zero;
                m_TableDish.localRotation = Quaternion.identity;
            }
        }

        /// <summary>Editor log: where the table and the player's eyes are (to check nothing jumps).</summary>
        void LogWhere(string when)
        {
#if UNITY_EDITOR
            var cam = Camera.main;
            Log($"{when}: table {m_Table.position}, eyes {(cam != null ? cam.transform.position.ToString() : "-")}, hand {m_Hand}");
#endif
        }

        void OnDestroy()
        {
            foreach (var o in m_Made) if (o != null) Destroy(o);
        }

        // ---------- Target ring by the bird house ----------

        Renderer m_Ring;              // white ring where the dish must go; green when the dish is there
        Vector3 m_RingPos;
        float m_RingDrop;             // how far the ring was lowered (same for every bird)
        int m_Lowered;                // how many times the ring went down this task
        float m_CarryTime;            // time with the dish in the hand, not yet in the ring

        void BuildRing()
        {
            if (m_Ring != null || holdMarker == null) return;
            var go = Instantiate(holdMarker.gameObject, transform);   // same white ring as on the table
            go.name = "BirdRing";
            m_Ring = go.GetComponent<Renderer>();
            m_Ring.enabled = false;
        }

        void SetRingHeight(Vector3 pos)
        {
            m_RingPos = pos;
            if (m_Ring != null) m_Ring.transform.position = pos;
        }

        /// <summary>Ring of the current bird: just in front of it and a little under it, minus how far it was lowered.</summary>
        void PlaceRingForCurrentBird()
        {
            Vector3 fwd = SeatForward(out _);
            Vector3 high = CurHome - fwd * 0.12f - Vector3.up * 0.06f;
            float minY = SeatFloorY() + minRingHeight;
            high.y = Mathf.Max(Mathf.Min(high.y, minY), high.y - m_RingDrop);
            SetRingHeight(high);
        }

        /// <summary>He could not reach the ring for a while: put it one step lower (never below the minimum).</summary>
        void LowerRing()
        {
            m_CarryTime = 0f;
            float floorY = SeatFloorY();
            if (m_RingPos.y <= floorY + minRingHeight + 0.001f) return;   // already at the lowest
            m_RingDrop += lowerStep;
            m_Lowered++;
            PlaceRingForCurrentBird();
            Notify("target_lowered", $"{(m_RingPos.y - floorY) * 100f:0} cm");
            Log($"ring lowered to {(m_RingPos.y - floorY) * 100f:0} cm above the floor");
        }

        float SeatFloorY() { SeatForward(out Transform seat); return seat.position.y; }

        Vector3 DishPos => m_Hand + Vector3.up * 0.045f;

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            StopAllCoroutines();
            m_Fed = 0;
            m_ShoulderBest = 0f;
            m_ShoulderSamples.Clear();
            m_WellDoneUntil = 0f;
            m_Lowered = 0;
            m_RingDrop = 0f;
            m_CarryTime = 0f;
            BirdHome();
            PlaceRingForCurrentBird();
            if (holdMarker != null) holdMarker.enabled = true;
            ReadyForDish();
        }

        protected override void OnAttemptBegin(int attempt) => ReadyForDish();

        protected override void OnTaskEnd(bool success) => Stop();

        protected override void OnTaskAbort() => Stop();

        void Stop()
        {
            StopAllCoroutines();
            ReadyForDish();                                          // full dish back on the table
            BirdHome();
            if (holdMarker != null) holdMarker.enabled = false;
            if (m_Ring != null) m_Ring.enabled = false;
        }

        /// <summary>Full dish on the table, empty hand.</summary>
        void ReadyForDish()
        {
            m_Step = m_Fed >= birdsToFeed ? Step.Finished : Step.DishOnTable;
            SetHandDish(false);
            SetTableDish(true);
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning || !ReadHand()) return;
            SampleShoulder();
            if (m_Step == Step.DishInHand || m_Step == Step.BirdEating) FollowHand();

            bool nearDish = m_Step == Step.DishOnTable && Vector3.Distance(m_Hand, DishOnTablePos) < takeRadius;
            float toRing = Vector3.Distance(DishPos, m_RingPos);
            bool inRing = m_Step == Step.DishInHand && toRing < ringRadius;

            // Table ring while the dish waits there; the ring by the bird house while the dish is in the hand.
            if (holdMarker != null) holdMarker.enabled = m_Step == Step.DishOnTable;
            if (m_Ring != null) m_Ring.enabled = m_Step == Step.DishInHand || m_Step == Step.BirdEating;
            SetRing(holdMarker, nearDish ? nearColor : idleColor);
            SetRing(m_Ring, inRing || m_Step == Step.BirdEating ? nearColor : idleColor);

            switch (m_Step)
            {
                case Step.DishOnTable:
                    if (!nearDish) break;
                    // 1. The dish sticks to the hand.
                    m_Step = Step.DishInHand;
                    m_CarryTime = 0f;
                    SetTableDish(false);
                    SetHandDish(true);
                    FollowHand();
                    Log("dish in the hand: bring it near the bird");
                    LogWhere("dish taken");
                    break;

                case Step.DishInHand:
                    // 2. Dish in the ring by the bird house: the bird comes down and eats.
                    if (inRing) { m_CarryTime = 0f; StartCoroutine(BirdEats()); break; }
                    if (toRing < noticeRadius) BirdNotices();                // it sees the dish: turns and hops
                    else BirdHome();
                    // Can't reach it for a while → the ring goes one step lower.
                    m_CarryTime += Time.deltaTime;
                    if (m_CarryTime >= lowerAfterSeconds) LowerRing();
                    break;
            }
        }

        Vector3 DishOnTablePos => m_Table.position + Vector3.up * 0.03f;
        Vector3 DishOnHandTop => m_Hand + Vector3.up * 0.065f;
        Vector3 DishCentre => m_Hand + Vector3.up * 0.045f;   // same point FollowHand puts the dish at

        /// <summary>Where the bird's feet go on the dish rim, on the given side of the dish.</summary>
        Vector3 RimPoint(Vector3 side) => DishCentre + side * rimStandRadius + Vector3.up * rimStandHeight;

        /// <summary>
        /// The bird's head group (Head, Beak, eyes) under one pivot at the neck, so the head can dip
        /// without moving the body. Made once per bird at runtime; the scene file is not changed.
        /// </summary>
        Transform HeadPivot(Transform b)
        {
            if (b == null) return null;
            var pivot = b.Find("HeadPivot");
            if (pivot != null) return pivot;
            pivot = new GameObject("HeadPivot").transform;
            pivot.SetParent(b, false);
            pivot.localPosition = neckLocal;
            pivot.localRotation = Quaternion.identity;
            foreach (var part in HeadParts)
            {
                var t = b.Find(part);
                if (t != null) t.SetParent(pivot, true);
            }
            return pivot;
        }

        static readonly string[] HeadParts = { "Head", "Beak", "EyeL", "EyeR" };

        IEnumerator BirdEats()
        {
            m_Step = Step.BirdEating;
            Transform b = CurBird;          // this bird (CurBird moves on after the point)
            Vector3 home = CurHome;
            Log($"bird {CurIndex + 1} comes to the dish");
            // The bird lands on the dish rim on its own side (not in the middle of the seeds).
            Vector3 side = home - DishCentre; side.y = 0f;
            side = side.sqrMagnitude > 1e-4f ? side.normalized : -SeatForward(out _);
            yield return Fly(b, home, () => RimPoint(side), 0.8f);

            // Eat: the bird stands still on the rim facing the seeds and pecks them with its beak
            // (body leans in a little, head dips down to the seeds and back up), with a chirp.
            PlayChirp();
            Transform head = HeadPivot(b);
            const float eatSeconds = 1.6f, pecksPerSecond = 2.5f;
            for (float t = 0f; t < eatSeconds && b != null; t += Time.deltaTime)
            {
                ReadHand();
                FollowHand();
                float peck = Mathf.Pow(Mathf.Abs(Mathf.Sin(t * Mathf.PI * pecksPerSecond)), 0.6f);   // 0 = up, 1 = beak in the seeds
                float lean = Mathf.Lerp(peckBodyLean * 0.6f, peckBodyLean, peck);                     // stays leaned in while eating
                b.SetPositionAndRotation(RimPoint(side), Quaternion.LookRotation(-side) * Quaternion.Euler(lean, 0f, 0f));
                if (head != null) head.localRotation = Quaternion.Euler(peckHeadDip * peck, 0f, 0f);
                yield return null;
            }
            if (head != null) head.localRotation = Quaternion.identity;

            // +1 point; the eaten dish leaves the hand.
            m_Fed++;
            SetHandDish(false);
            AwardXP(10, "bird fed");
            m_WellDoneUntil = Time.time + 3f;
            Notify("bird_fed", $"{m_Fed}/{birdsToFeed}");
            Log($"bird fed {m_Fed}/{birdsToFeed}");
            LogWhere("after eating");
            // Bird back to its branch.
            yield return Fly(b, b != null ? b.position : home, () => home, 0.8f);
            BirdHome();

            if (m_Fed >= birdsToFeed)
            {
                m_Step = Step.Finished;
                RecordBest("birdsFed", m_Fed, "");
                RecordBest("shoulderElevationDeg", m_ShoulderBest, "°");
                RecordBest("birdRingHeightCm", (m_RingPos.y - SeatFloorY()) * 100f, "cm");
                RecordBest("birdRingLowered", m_Lowered, "", false);
                Notify("well_done", "أحسنت!");
                yield return new WaitForSeconds(2.5f);
                Succeed();
                yield break;
            }

            // 3. A new full dish on the same table; the ring moves to the next bird → again.
            PlaceRingForCurrentBird();
            m_Step = Step.DishOnTable;
            SetTableDish(true);
            Log("a new dish is on the table");
            LogWhere("new dish");
        }

        IEnumerator Fly(Transform b, Vector3 from, System.Func<Vector3> to, float seconds)
        {
            if (b == null) yield break;
            for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
            {
                ReadHand();
                FollowHand();
                Vector3 end = to();
                float e = Mathf.SmoothStep(0f, 1f, t);
                Vector3 dir = end - from; dir.y = 0f;
                if (dir.sqrMagnitude > 1e-4f) b.rotation = Quaternion.Slerp(b.rotation, Quaternion.LookRotation(dir), 10f * Time.deltaTime);
                b.position = Vector3.Lerp(from, end, e) + Vector3.up * Mathf.Sin(e * Mathf.PI) * 0.15f;
                yield return null;
            }
            b.position = to();
        }

        bool ReadHand()
        {
            if (Hands == null || !Hands.TryGetAffectedPose(out var pose)) return false;
            m_Hand = pose.position;
            return true;
        }

        // ---------- Shoulder (for the therapist panel) ----------

        readonly Queue<(float time, float deg)> m_ShoulderSamples = new Queue<(float, float)>();
        float m_ShoulderNow, m_ShoulderBest, m_ShoulderWobble;
        float m_WellDoneUntil;

        /// <summary>Shoulder elevation now, best this task, and how much it moved in the last second (steadiness).</summary>
        void SampleShoulder()
        {
            if (Hands == null) return;
            m_ShoulderNow = Hands.AffectedShoulderElevation;
            if (m_ShoulderNow > m_ShoulderBest) m_ShoulderBest = m_ShoulderNow;
            m_ShoulderSamples.Enqueue((Time.time, m_ShoulderNow));
            while (m_ShoulderSamples.Count > 0 && Time.time - m_ShoulderSamples.Peek().time > 1f) m_ShoulderSamples.Dequeue();
            float min = float.MaxValue, max = float.MinValue;
            foreach (var smp in m_ShoulderSamples) { min = Mathf.Min(min, smp.deg); max = Mathf.Max(max, smp.deg); }
            m_ShoulderWobble = m_ShoulderSamples.Count > 1 ? (max - min) * 0.5f : 0f;   // ± degrees
        }

        // ---------- Dishes ----------

        void SetTableDish(bool on)
        {
            if (m_TableDish != null) m_TableDish.gameObject.SetActive(on);
        }

        void SetHandDish(bool on)
        {
            if (seeds != null) seeds.gameObject.SetActive(on);
        }

        void FollowHand()
        {
            if (seeds != null && seeds.gameObject.activeSelf)
                seeds.SetPositionAndRotation(m_Hand + Vector3.up * 0.045f, Quaternion.identity);
        }

        /// <summary>The bird looks at the dish and hops on its branch (it wants the seeds).</summary>
        void BirdNotices()
        {
            Transform b = CurBird;
            if (b == null) return;
            Vector3 dir = m_Hand - CurHome; dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f) b.rotation = Quaternion.Slerp(b.rotation, Quaternion.LookRotation(dir), 8f * Time.deltaTime);
            b.position = CurHome + Vector3.up * Mathf.Abs(Mathf.Sin(Time.time * Mathf.PI * 3f)) * 0.015f;
        }

        static readonly string[] HouseParts = { "Pole", "BirdHouse", "Roof", "Hole", "PerchStick" };

        /// <summary>Copies the first bird house once for every other bird, moved sideways like the bird.</summary>
        bool BuildHouses(Vector3 right, int n)
        {
            if (perch.parent == null) return false;
            var parts = new List<Transform>();
            foreach (var name in HouseParts)
            {
                var t = perch.parent.Find(name);
                if (t != null) parts.Add(t);
            }
            if (parts.Count == 0) return false;
            var root = transform.Find("G3_Runtime");
            for (int i = 1; i < n; i++)
            {
                var house = new GameObject($"BirdHouse_{i + 1}").transform;
                house.SetParent(root != null ? root : transform, false);
                foreach (var part in parts)
                {
                    var copy = Instantiate(part.gameObject, part.parent).transform;   // same size and rotation
                    copy.position = part.position + right * (birdSpacing * i);
                    copy.SetParent(house, true);
                }
            }
            return true;
        }

        /// <summary>Every bird back on its spot, facing the patient.</summary>
        void BirdHome()
        {
            Quaternion face = Quaternion.LookRotation(-SeatForward(out _));
            for (int i = 0; i < m_Birds.Length; i++)
            {
                if (m_Birds[i] == null) continue;
                m_Birds[i].gameObject.SetActive(true);
                m_Birds[i].SetPositionAndRotation(m_Homes[i], face);
                var head = m_Birds[i].Find("HeadPivot");
                if (head != null) head.localRotation = Quaternion.identity;
            }
        }

        // ---------- World (built once at scene start, never moved again) ----------

        void BuildWorld()
        {
            var root = new GameObject("G3_Runtime").transform;
            root.SetParent(transform, false);
            Material wood = Mat(new Color(0.45f, 0.3f, 0.18f));

            // Table: top + 4 legs down to the floor.
            m_Table = new GameObject("SeedTable").transform;
            m_Table.SetParent(root, false);
            float legH = Mathf.Max(0.1f, tableOffset.y - 0.02f);
            Prim(PrimitiveType.Cube, m_Table, new Vector3(0f, -0.01f, 0f), new Vector3(0.32f, 0.02f, 0.32f), wood, "TableTop");
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1f : 1f) * 0.13f, z = (i < 2 ? -1f : 1f) * 0.13f;
                Prim(PrimitiveType.Cube, m_Table, new Vector3(x, -0.02f - legH * 0.5f, z), new Vector3(0.025f, legH, 0.025f), wood, "Leg");
            }

            // Full dish on the table: one copy of the hand dish (shown / hidden, never rebuilt).
            if (seeds != null)
            {
                var d = Instantiate(seeds.gameObject, m_Table);
                d.name = "TableDish";
                d.transform.localPosition = Vector3.zero;
                d.transform.localRotation = Quaternion.identity;
                d.transform.localScale = Vector3.one;
                m_TableDish = d.transform;
            }

            // Branch from the bird house to the bird.
            m_Branch = Prim(PrimitiveType.Cylinder, root, Vector3.zero, Vector3.one, wood, "Branch");
            m_Post = Prim(PrimitiveType.Cylinder, root, Vector3.zero, Vector3.one, wood, "BranchPost");

        }

        void PlaceWorld()
        {
            Vector3 fwd = SeatForward(out Transform seat);

            m_Table.SetPositionAndRotation(SeatPoint(seat, tableOffset), Quaternion.LookRotation(fwd));
            if (holdMarker != null) holdMarker.transform.position = m_Table.position + Vector3.up * 0.002f;

            // Three birds: the first at its house (the perch), the others along a branch toward the middle.
            // Each comes down only when the dish is raised into the ring next to it, one after the other.
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 first = perch != null ? perch.position : SeatPoint(seat, birdOffset);
            int n = Mathf.Max(1, birdsToFeed);
            m_Birds = new Transform[n];
            m_Homes = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                m_Homes[i] = first + right * (birdSpacing * i);
                if (i == 0) m_Birds[i] = bird;
                else if (bird != null)
                {
                    m_Birds[i] = Instantiate(bird.gameObject, bird.parent).transform;
                    m_Birds[i].name = $"Bird_{i + 1}";
                }
            }
            BirdHome();
            BuildRing();
            PlaceRingForCurrentBird();

            // Every other bird gets its own house: a copy of the first house (pole, box, roof, hole, perch stick).
            bool houses = perch != null && BuildHouses(right, n);
            // No house to copy: a branch on a post holds the birds instead.
            bool branch = n > 1 && !houses;
            m_Branch.gameObject.SetActive(branch);
            m_Post.gameObject.SetActive(branch);
            if (branch)
            {
                Vector3 a = first + right * 0.05f - Vector3.up * 0.012f;
                Vector3 b = m_Homes[n - 1] + right * 0.08f - Vector3.up * 0.012f;
                SetSegment(m_Branch, a, b, 0.012f);
                Vector3 foot = new Vector3(b.x, seat.position.y, b.z);
                SetSegment(m_Post, foot, b, 0.02f);
            }

            m_TablePos = m_Table.position;
            m_TableRot = m_Table.rotation;
            m_TablePinned = true;
        }

        /// <summary>The G3 seat (its own station's seat point) and the direction the patient faces.</summary>
        Vector3 SeatForward(out Transform seat)
        {
            var station = GetComponentInParent<TaskStation>();
            seat = station != null ? station.SeatPoint : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up);
            return fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
        }

        static Vector3 SeatPoint(Transform seat, Vector3 offset)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up);
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float side = PatientProfile.Current.affectedSide == HandSide.Right ? 1f : -1f;
            Vector3 p = seat.position + fwd * offset.z + right * side * offset.x;
            p.y = seat.position.y + offset.y;
            return p;
        }

        // ---------- Panel ----------

        // ---------- Therapist panel (left screen) ----------

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("المحاولات", $"{Mathf.Max(1, Attempt)}/{MaxAttempts}"));
            rows.Add(("الطيور", $"{m_Fed}/{birdsToFeed}"));
            float floorY = SeatFloorY();
            rows.Add(("ارتفاع الهدف", $"{(m_RingPos.y - floorY) * 100f:0} سم" + (m_Lowered > 0 ? $"  (خُفّض {m_Lowered})" : "")));
            if (m_Step == Step.DishInHand)
                rows.Add(("وقت المحاولة", $"{m_CarryTime:0}/{lowerAfterSeconds:0} ث"));
            bool praise = m_Step == Step.Finished || Time.time < m_WellDoneUntil;
            rows.Add(("أحسنت", praise ? "أحسنت!" : (m_Fed > 0 ? $"{m_Fed} مرات" : "-")));
            bool steady = m_ShoulderWobble < steadyShoulderDeg;
            rows.Add(("ثبات الكتف", $"{(steady ? "ثابت" : "يهتز")} (±{m_ShoulderWobble:0}°)"));
            rows.Add(("زاوية ارتفاع الكتف", $"{m_ShoulderNow:0}°  (أعلى {m_ShoulderBest:0}°)"));
            if (Hands != null && Hands.IsTrunkLeaning) rows.Add(("تنبيه", "ميلان الجذع"));
        }

        // ---------- Small helpers ----------

        void SetRing(Renderer r, Color c)
        {
            if (r == null) return;
            r.GetPropertyBlock(m_Block);
            m_Block.SetColor("_BaseColor", c);
            r.SetPropertyBlock(m_Block);
        }

        void PlayChirp()
        {
            if (chirp == null) return;
            if (chirp.clip == null) { chirp.clip = MakeChirp(); m_Made.Add(chirp.clip); }
            // Never move chirp.transform: it is this task's own object, and the table, branch and rings are its children.
            // Play a one-shot copy at the dish instead.
            AudioSource.PlayClipAtPoint(chirp.clip, DishOnHandTop, chirp.volume);
        }

        /// <summary>Short two-note bird chirp (no audio file needed).</summary>
        static AudioClip MakeChirp()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.3f);
            var data = new float[n];
            for (int k = 0; k < n; k++)
            {
                float t = k / (float)rate;
                float local = t % 0.15f;
                float f = 2600f + 1800f * (local / 0.15f);
                float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(local / 0.12f));
                data[k] = 0.3f * env * Mathf.Sin(2f * Mathf.PI * f * t);
            }
            var clip = AudioClip.Create("Chirp", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static void SetSegment(Transform t, Vector3 a, Vector3 b, float radius)
        {
            Vector3 d = b - a;
            t.position = (a + b) * 0.5f;
            t.rotation = d.sqrMagnitude > 1e-6f ? Quaternion.FromToRotation(Vector3.up, d.normalized) : Quaternion.identity;
            t.localScale = new Vector3(radius * 2f, d.magnitude * 0.5f, radius * 2f);
        }

        Transform Prim(PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale, Material mat, string name)
        {
            var p = GameObject.CreatePrimitive(type);
            p.name = name;
            Destroy(p.GetComponent<Collider>());
            p.transform.SetParent(parent, false);
            p.transform.localPosition = localPos;
            p.transform.localScale = localScale;
            p.GetComponent<Renderer>().sharedMaterial = mat;
            return p.transform;
        }

        Material Mat(Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { hideFlags = HideFlags.DontSave, color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m_Made.Add(m);
            return m;
        }

        static void Log(string msg)
        {
#if UNITY_EDITOR
            Debug.Log("[G3] " + msg);
#endif
        }
    }
}
