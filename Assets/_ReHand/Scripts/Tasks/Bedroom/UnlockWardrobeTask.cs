using System.Collections.Generic;
using ReHand.Core;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// B3 – Unlock the wardrobe (forearm rotation: supination / pronation).
    /// Step 1: hold the key in the lock and turn it (either direction) at least 'required turn' without letting go.
    /// Step 2 (precision): pull the door handle and STOP the door inside the green target zone on the floor
    /// (targetDoorDeg ± tolerance), keeping it still there for holdSeconds. Going past the zone is not a failure:
    /// Noor asks to bring the door back. The error (deg from the zone centre) is saved for the report.
    /// Letting go of the handle BEFORE the zone (after moving the door): the 1st time Noor encourages to pull more;
    /// the 2nd time in the same try = failed try. The door closes but the lock stays open (only the door is repeated).
    /// The key turn is the roll of the hand/controller around the key axis (the key's forward, pointing into the lock).
    /// Failed attempt: the key is released after turning more than 10° but before the required turn.
    /// Level: required turn = (supination + pronation baseline) × level %, clamped 30..80°;
    /// door zone: wide at the easiest level (± toleranceEasyDeg), narrow at 100 % (± toleranceHardDeg).
    /// Step 3 (optional, HangShirtsStep): with the door open, hang 3 shirts on the rail in front of the wardrobe
    /// (shoulder flexion). A miss there (leaning, or a dropped shirt) is a failed try that restarts only the shirt set:
    /// the lock and the door stay open. The task succeeds when all shirts hang (or after the door if no shirts).
    /// </summary>
    public class UnlockWardrobeTask : TaskBase
    {
        [Header("B3 objects")]
        [Tooltip("Key grab collider (XRSimpleInteractable). Its forward points into the lock.")]
        [SerializeField] XRSimpleInteractable key;
        [Tooltip("Key mesh that rotates (child of the key).")]
        [SerializeField] Transform keyVisual;
        [Tooltip("Door handle (XRSimpleInteractable), enabled after unlocking. Child of the door.")]
        [SerializeField] XRSimpleInteractable doorHandle;
        [Tooltip("Door hinge: the door turns around its up axis.")]
        [SerializeField] Transform doorHinge;
        [Tooltip("+1 or -1: rotation sign around the hinge's up axis that opens the door toward the patient.")]
        [SerializeField] float openSign = 1f;
        [Tooltip("Optional glow ring around the key, then around the handle.")]
        [SerializeField] Renderer keyMarker;
        [SerializeField] Renderer handleMarker;
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [SerializeField] AudioSource clickSound;
        [Tooltip("Optional step 3: hang the shirts after the door is open.")]
        [SerializeField] HangShirtsStep shirtsStep;

        [Header("Rules")]
        [SerializeField] float minTurnDeg = 30f;
        [SerializeField] float maxTurnDeg = 80f;
        [Tooltip("Turned more than this and released early = failed attempt.")]
        [SerializeField] float startedTurnDeg = 10f;
        [SerializeField] float doorMaxDeg = 100f;

        [Header("Door precision (target zone)")]
        [Tooltip("Centre of the green zone: door angle to stop at (deg).")]
        [SerializeField] float targetDoorDeg = 70f;
        [Tooltip("Half width of the zone at the easiest level (50 %).")]
        [SerializeField] float toleranceEasyDeg = 12f;
        [Tooltip("Half width of the zone at 100 %.")]
        [SerializeField] float toleranceHardDeg = 5f;
        [Tooltip("The door must stay in the zone this long (s).")]
        [SerializeField] float holdSeconds = 1f;
        [Tooltip("'Still' = the door turns slower than this (deg/s).")]
        [SerializeField] float stillSpeedDeg = 15f;
        [SerializeField] Color zoneColor = new Color(0.2f, 1f, 0.35f, 0.35f);
        [SerializeField] Color zoneInColor = new Color(0.2f, 1f, 0.35f, 0.75f);
        [SerializeField] Color zonePastColor = new Color(1f, 0.45f, 0.2f, 0.55f);

        [Header("Colours")]
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color nearColor = new Color(1f, 0.85f, 0.3f, 0.55f);
        [SerializeField] Color doneColor = new Color(0.2f, 1f, 0.35f, 0.7f);

        public float RequiredTurnDeg { get; private set; } = 80f;
        /// <summary>Half width of the door target zone for the current level (deg).</summary>
        public float DoorToleranceDeg { get; private set; } = 8f;

        // Key
        IXRSelectInteractor m_KeyHand;
        Vector3 m_StartUp;       // hand "up" projected on the lock plane at grab
        float m_Dir;             // locked turn direction (+1 / -1), 0 = not yet
        float m_Turn;            // current turn (deg, ≥ 0)
        float m_BestTurn;
        bool m_Unlocked;
        Quaternion m_KeyVisualRest;

        // Door
        IXRSelectInteractor m_DoorHand;
        Vector3 m_DoorGrabVec;
        float m_DoorAngleAtGrab;
        float m_DoorAngle;
        Quaternion m_DoorClosed;
        Vector3 m_ClosedVec;      // hinge → handle (flat) with the door closed
        float m_InZone;           // seconds still inside the zone
        float m_LastDoorAngle;
        float m_BestError = -1f;
        float m_PastHintAt;
        MeshRenderer m_Zone;
        int m_ShortReleases;      // let go before the zone, this try
        bool m_KeepUnlocked;      // the last try failed at the door: the next try starts at the door

        /// <summary>Fail reason when the door is let go before the zone twice (Noor says B3_DOOR_AGAIN).</summary>
        public const string DoorShortReason = "أُفلت الباب قبل المنطقة الخضراء";
        [Tooltip("The door counts as moved (for 'let go too early') after this many degrees.")]
        [SerializeField] float doorMovedDeg = 5f;
        bool m_WasInZone;
        bool m_ShirtsStage;       // key and door done: the shirts are being hung
        bool HasShirts => shirtsStep != null && shirtsStep.IsConfigured;

        bool m_FiltersAdded;
        bool m_Resetting;
        MaterialPropertyBlock m_Block;

        Vector3 KeyAxis => key != null ? key.transform.forward : Vector3.forward;

        void Awake()
        {
            m_Block = new MaterialPropertyBlock();
            if (keyVisual != null) m_KeyVisualRest = keyVisual.localRotation;
            if (doorHinge != null) m_DoorClosed = doorHinge.localRotation;
            if (doorHinge != null && doorHandle != null) m_ClosedVec = FlatFromHinge(doorHandle.transform.position);
            if (key != null)
            {
                key.selectEntered.AddListener(OnKeyGrab);
                key.selectExited.AddListener(OnKeyRelease);
                key.enabled = false;
            }
            if (doorHandle != null)
            {
                doorHandle.selectEntered.AddListener(OnDoorGrab);
                doorHandle.selectExited.AddListener(OnDoorRelease);
                doorHandle.enabled = false;
            }
            ShowMarkers(false, false);
            if (shirtsStep != null)
            {
                shirtsStep.RepDone += OnShirtHung;
                shirtsStep.Missed += OnShirtMissed;
                shirtsStep.AllDone += OnShirtsDone;
            }
        }

        void OnDestroy()
        {
            if (shirtsStep == null) return;
            shirtsStep.RepDone -= OnShirtHung;
            shirtsStep.Missed -= OnShirtMissed;
            shirtsStep.AllDone -= OnShirtsDone;
        }

        // ---------- Step 3: shirts ----------

        /// <param name="fresh">true = first start after the door (all shirts on the stand); false = next try
        /// after a miss (shirts already on the rail stay).</param>
        void BeginShirts(bool announce, bool fresh = true)
        {
            m_ShirtsStage = true;
            ReleaseAll();
            if (key != null) key.enabled = false;
            if (doorHandle != null) doorHandle.enabled = false;
            ShowMarkers(false, false);
            ShowZone(false);
            shirtsStep.Arrange(this, LevelPercent, doorHinge != null ? doorHinge.position : transform.position, LoweredInSession);
            if (fresh) shirtsStep.StartSet();
            else shirtsStep.ContinueSet();
            if (announce) Notify("shirts_start", "");
        }

        void OnShirtHung(int hung, float lift)
        {
            if (!IsRunning) return;
            RecordBest("shirtArmLiftDeg", lift, "deg");
            AwardXP(10, "shirt hung, body upright");
            if (lift > PatientProfile.Current.maxShoulderElevationDeg) { AwardXP(20, "personal best arm lift"); Notify("personal_best", $"{lift:0}"); }
            if (hung < shirtsStep.Reps) Notify("shirt_hung", hung.ToString());
        }

        void OnShirtMissed(string reason)
        {
            if (IsRunning) FailAttempt(reason);
        }

        void OnShirtsDone()
        {
            if (!IsRunning) return;
            AwardXP(5, "set of shirts complete");
            Succeed();
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null)
            {
                if (key != null) key.selectFilters.Add(selectFilter);
                if (doorHandle != null) doorHandle.selectFilters.Add(selectFilter);
                if (shirtsStep != null) shirtsStep.AddFilter(selectFilter);
                m_FiltersAdded = true;
            }
            m_ShirtsStage = false;
            m_BestTurn = 0f;
            m_BestError = -1f;
            m_KeepUnlocked = false;
            Arrange();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            if (m_ShirtsStage && HasShirts)
            {
                BeginShirts(false, fresh: false); // a miss: lock, door and shirts already on the rail stay
                return;
            }
            ReleaseAll();
            m_ShortReleases = 0;
            if (m_KeepUnlocked)
            {
                // Failed at the door: the lock stays open, the door closes, try the door again.
                SetDoor(0f);
                m_InZone = 0f;
                m_WasInZone = false;
                m_LastDoorAngle = 0f;
                if (key != null) key.enabled = false;
                if (doorHandle != null) doorHandle.enabled = true;
                ShowMarkers(false, true);
                SetColor(handleMarker, idleColor);
                ShowZone(true);
                return;
            }
            m_KeepUnlocked = false;
            m_Unlocked = false;
            m_Turn = 0f;
            m_Dir = 0f;
            SetDoor(0f);
            m_InZone = 0f;
            ShowZone(false);
            ApplyKey();
            if (key != null) key.enabled = true;
            if (doorHandle != null) doorHandle.enabled = false;
            ShowMarkers(true, false);
            SetColor(keyMarker, idleColor);
        }

        protected override void OnLevelChanged(int newLevel) => Arrange();

        protected override void OnTaskEnd(bool success)
        {
            if (shirtsStep != null) shirtsStep.Stop(keepHung: success);
            ShowZone(false);
            ReleaseAll();
            if (key != null) key.enabled = false;
            if (doorHandle != null) doorHandle.enabled = false;
            ShowMarkers(false, false);
        }

        protected override void OnTaskAbort()
        {
            if (shirtsStep != null) shirtsStep.Stop(keepHung: false);
            m_ShirtsStage = false;
            m_KeepUnlocked = false;
            ShowZone(false);
            ReleaseAll();
            m_Unlocked = false;
            m_Turn = 0f;
            m_Dir = 0f;
            ApplyKey();
            SetDoor(0f);
            if (key != null) key.enabled = false;
            if (doorHandle != null) doorHandle.enabled = false;
            ShowMarkers(false, false);
        }

        // ---------- Key ----------

        void OnKeyGrab(SelectEnterEventArgs args)
        {
            if (m_Unlocked) return;
            m_KeyHand = args.interactorObject;
            m_StartUp = HandUpOnLockPlane();
            m_Dir = 0f;
        }

        void OnKeyRelease(SelectExitEventArgs args)
        {
            m_KeyHand = null;
            if (m_Resetting || !IsRunning || m_Unlocked) return;
            RecordBest("keyTurnDeg", m_Turn, "deg");
            if (m_Turn > startedTurnDeg)
            {
                FailAttempt("أُفلت المفتاح قبل الدوران الكافي");
                return;
            }
            m_Turn = 0f; // barely turned: the key springs back, try again
            m_Dir = 0f;
            ApplyKey();
        }

        Vector3 HandUpOnLockPlane()
        {
            if (m_KeyHand == null) return Vector3.up;
            var attach = m_KeyHand.GetAttachTransform(key);
            Vector3 up = attach != null ? attach.up : m_KeyHand.transform.up;
            Vector3 p = Vector3.ProjectOnPlane(up, KeyAxis);
            return p.sqrMagnitude > 0.0001f ? p.normalized : Vector3.ProjectOnPlane(Vector3.up, KeyAxis).normalized;
        }

        // ---------- Door ----------

        void OnDoorGrab(SelectEnterEventArgs args)
        {
            if (!m_Unlocked) return;
            m_DoorHand = args.interactorObject;
            m_DoorGrabVec = FlatFromHinge(HandPos(m_DoorHand, doorHandle));
            m_DoorAngleAtGrab = m_DoorAngle;
        }

        void OnDoorRelease(SelectExitEventArgs args)
        {
            m_DoorHand = null;
            if (m_Resetting || !IsRunning || !m_Unlocked) return;
            bool shortOfZone = m_DoorAngle < targetDoorDeg - DoorToleranceDeg;
            if (!shortOfZone || m_DoorAngle < doorMovedDeg) return; // in/past the zone, or not really moved

            m_ShortReleases++;
            RecordBest("doorBestAngleDeg", m_DoorAngle, "deg");
            if (m_ShortReleases == 1)
            {
                Notify("door_short", $"{m_DoorAngle:0}"); // Noor: pull a bit more
                return;
            }
            m_KeepUnlocked = true;
            FailAttempt(DoorShortReason);
        }

        Vector3 FlatFromHinge(Vector3 p)
        {
            Vector3 v = p - doorHinge.position;
            return Vector3.ProjectOnPlane(v, doorHinge.up);
        }

        static Vector3 HandPos(IXRSelectInteractor hand, XRBaseInteractable target)
        {
            var attach = hand.GetAttachTransform(target);
            return attach != null ? attach.position : hand.transform.position;
        }

        // ---------- Loop ----------

        void Update()
        {
            if (!IsRunning) return;

            if (!m_Unlocked && m_KeyHand != null)
            {
                float signed = Vector3.SignedAngle(m_StartUp, HandUpOnLockPlane(), KeyAxis);
                if (m_Dir == 0f && Mathf.Abs(signed) > startedTurnDeg) m_Dir = Mathf.Sign(signed);
                m_Turn = m_Dir == 0f ? Mathf.Abs(signed) : Mathf.Max(0f, signed * m_Dir);
                m_Turn = Mathf.Min(m_Turn, 120f);
                m_BestTurn = Mathf.Max(m_BestTurn, m_Turn);
                ApplyKey();
                SetColor(keyMarker, m_Turn > RequiredTurnDeg * 0.7f ? nearColor : idleColor);

                if (m_Turn >= RequiredTurnDeg) Unlock();
            }

            if (m_ShirtsStage) { if (HasShirts) shirtsStep.Tick(); return; }
            if (m_Unlocked && doorHinge != null) UpdateDoor();
        }

        /// <summary>Door step: move with the hand; success when it stays still inside the target zone.</summary>
        void UpdateDoor()
        {
            if (m_DoorHand != null)
            {
                Vector3 now = FlatFromHinge(HandPos(m_DoorHand, doorHandle));
                float delta = Vector3.SignedAngle(m_DoorGrabVec, now, doorHinge.up) * Mathf.Sign(openSign);
                SetDoor(Mathf.Clamp(m_DoorAngleAtGrab + delta, 0f, doorMaxDeg));
            }

            float speed = Mathf.Abs(m_DoorAngle - m_LastDoorAngle) / Mathf.Max(Time.deltaTime, 0.0001f);
            m_LastDoorAngle = m_DoorAngle;
            float error = Mathf.Abs(m_DoorAngle - targetDoorDeg);
            bool inZone = error <= DoorToleranceDeg;
            bool past = m_DoorAngle > targetDoorDeg + DoorToleranceDeg;

            if (inZone && !m_WasInZone) Notify("door_in_zone", $"{m_DoorAngle:0}");
            m_WasInZone = inZone;
            if (inZone && speed < stillSpeedDeg) m_InZone += Time.deltaTime;
            else if (!inZone) m_InZone = 0f;

            SetColor(m_Zone, inZone ? zoneInColor : past ? zonePastColor : zoneColor);
            SetColor(handleMarker, inZone ? nearColor : idleColor);

            if (past && Time.time > m_PastHintAt)
            {
                m_PastHintAt = Time.time + 5f;
                Notify("door_past_zone", $"{m_DoorAngle:0}");
            }

            if (m_InZone >= holdSeconds)
            {
                m_BestError = m_BestError < 0f ? error : Mathf.Min(m_BestError, error);
                RecordBest("doorErrorDeg", error, "deg", higherIsBetter: false);
                SetColor(handleMarker, doneColor);
                SetColor(m_Zone, doneColor);
                AwardXP(error <= DoorToleranceDeg * 0.5f ? 20 : 10, "wardrobe opened precisely");
                Notify("door_open", $"{error:0.0}");
                if (HasShirts) BeginShirts(announce: true);
                else Succeed();
            }
        }

        void Unlock()
        {
            m_Unlocked = true;
            if (clickSound != null) { clickSound.transform.position = key.transform.position; clickSound.Play(); }
            RecordBest("keyTurnDeg", m_Turn, "deg");
            AwardXP(10, "key turned");
            float range = PatientProfile.Current.maxSupinationDeg + PatientProfile.Current.maxPronationDeg;
            if (m_Turn > range * 0.5f) { AwardXP(20, "personal best forearm turn"); Notify("personal_best", $"{m_Turn:0}"); }
            Notify("key_unlocked", $"{m_Turn:0}");

            m_Resetting = true;
            GrabbableReset.Release(key); // the key stays turned in the lock
            m_Resetting = false;
            m_KeyHand = null;
            if (key != null) key.enabled = false;
            if (doorHandle != null) doorHandle.enabled = true;
            SetColor(keyMarker, doneColor);
            ShowMarkers(false, true);
            SetColor(handleMarker, idleColor);
            m_InZone = 0f;
            m_WasInZone = false;
            m_LastDoorAngle = m_DoorAngle;
            ShowZone(true);
        }

        // ---------- Visuals ----------

        void Arrange()
        {
            float range = PatientProfile.Current.maxSupinationDeg + PatientProfile.Current.maxPronationDeg;
            RequiredTurnDeg = Mathf.Clamp(Mathf.Min(maxTurnDeg, range * LevelPercent / 100f), minTurnDeg, maxTurnDeg);
            DoorToleranceDeg = Mathf.Lerp(toleranceEasyDeg, toleranceHardDeg, Mathf.InverseLerp(50f, 100f, LevelPercent));
            // After the rest: clearly easier – a smaller key turn and a wider door band.
            RequiredTurnDeg = AfterRest(RequiredTurnDeg, Mathf.Max(20f, RequiredTurnDeg - 20f));
            DoorToleranceDeg = AfterRest(DoorToleranceDeg, DoorToleranceDeg + 6f);
            if (m_Zone != null) BuildZoneMesh(m_Zone.GetComponent<MeshFilter>());
        }

        // ---------- Door target zone (green band on the floor) ----------

        void ShowZone(bool on)
        {
            if (on && m_Zone == null) CreateZone();
            if (m_Zone == null) return;
            BuildZoneMesh(m_Zone.GetComponent<MeshFilter>());
            m_Zone.enabled = on;
            SetColor(m_Zone, zoneColor);
        }

        void CreateZone()
        {
            if (doorHinge == null) return;
            var go = new GameObject("DoorTargetZone");
            go.transform.SetParent(transform, false);
            var mf = go.AddComponent<MeshFilter>();
            m_Zone = go.AddComponent<MeshRenderer>();
            m_Zone.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Zone.receiveShadows = false;
            // Same transparent material as the handle ring (colour set with a property block).
            var src = handleMarker != null ? handleMarker.sharedMaterial : keyMarker != null ? keyMarker.sharedMaterial : null;
            m_Zone.sharedMaterial = src != null ? src : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            BuildZoneMesh(mf);
        }

        /// <summary>Flat ring sector around the hinge, from (target − tol) to (target + tol), plus a thin centre line.</summary>
        void BuildZoneMesh(MeshFilter mf)
        {
            if (mf == null || doorHinge == null) return;
            float r1 = Mathf.Max(0.3f, m_ClosedVec.magnitude + 0.08f), r0 = 0.06f;
            Vector3 up = doorHinge.up;
            Vector3 dir0 = m_ClosedVec.sqrMagnitude > 0.0001f ? m_ClosedVec.normalized : Vector3.ProjectOnPlane(doorHinge.right, up).normalized;
            Vector3 c = doorHinge.position;
            c.y = 0.006f; // just above the floor (floor at Y = 0)
            float a0 = targetDoorDeg - DoorToleranceDeg, a1 = targetDoorDeg + DoorToleranceDeg;
            const int seg = 16;
            var v = new List<Vector3>(); var t = new List<int>();
            void Sector(float from, float to, float rIn, float rOut, float lift)
            {
                int b = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = Mathf.Lerp(from, to, i / (float)seg) * Mathf.Sign(openSign);
                    Vector3 d = Quaternion.AngleAxis(a, up) * dir0;
                    v.Add(mf.transform.InverseTransformPoint(c + d * rIn + up * lift));
                    v.Add(mf.transform.InverseTransformPoint(c + d * rOut + up * lift));
                }
                for (int i = 0; i < seg; i++)
                {
                    int k = b + i * 2;
                    t.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 });
                    t.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 }); // both sides
                }
            }
            Sector(a0, a1, r0, r1, 0f);
            Sector(targetDoorDeg - 0.6f, targetDoorDeg + 0.6f, r0, r1, 0.002f); // centre line
            var mesh = mf.sharedMesh != null ? mf.sharedMesh : new Mesh { name = "DoorTargetZone" };
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mf.sharedMesh = mesh;
        }

        void ApplyKey()
        {
            if (keyVisual == null) return;
            float dir = m_Dir == 0f ? 1f : m_Dir;
            keyVisual.localRotation = m_KeyVisualRest * Quaternion.AngleAxis(m_Turn * dir, Vector3.forward);
        }

        void SetDoor(float angle)
        {
            m_DoorAngle = angle;
            if (doorHinge != null)
                doorHinge.localRotation = m_DoorClosed * Quaternion.AngleAxis(angle * Mathf.Sign(openSign), Vector3.up);
        }

        void ReleaseAll()
        {
            m_Resetting = true;
            GrabbableReset.Release(key);
            GrabbableReset.Release(doorHandle);
            m_Resetting = false;
            m_KeyHand = null;
            m_DoorHand = null;
        }

        void ShowMarkers(bool keyOn, bool handleOn)
        {
            if (keyMarker != null) keyMarker.enabled = keyOn;
            if (handleMarker != null) handleMarker.enabled = handleOn;
        }

        void SetColor(Renderer r, Color c)
        {
            if (r == null) return;
            r.GetPropertyBlock(m_Block);
            m_Block.SetColor("_BaseColor", c);
            r.SetPropertyBlock(m_Block);
        }

        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("دوران المفتاح", $"{m_Turn:0}°"));
            rows.Add(("المطلوب للمستوى", $"{RequiredTurnDeg:0}°"));
            rows.Add(("أفضل دوران", $"{m_BestTurn:0}°"));
            if (m_ShirtsStage && HasShirts)
            {
                rows.Add(("الخطوة", "تعليق القمصان"));
                shirtsStep.AddPanelValues(rows);
                return;
            }
            rows.Add(("الخطوة", m_Unlocked ? $"فتح الباب {m_DoorAngle:0}°" : "تدوير المفتاح"));
            rows.Add(("منطقة الباب", $"{targetDoorDeg:0}° ± {DoorToleranceDeg:0}°"));
            if (m_Unlocked) rows.Add(("إفلات قبل المنطقة", $"{m_ShortReleases}/2"));
            if (m_Unlocked) rows.Add(("الثبات في المنطقة", $"{m_InZone:0.0}/{holdSeconds:0} ث"));
            if (m_BestError >= 0f) rows.Add(("الخطأ عن الهدف", $"{m_BestError:0.0}°"));
        }
    }
}
