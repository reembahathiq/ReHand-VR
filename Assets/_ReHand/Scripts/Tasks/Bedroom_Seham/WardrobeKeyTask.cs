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
    /// 1. Grab the key and turn it by rotating the forearm (either direction) past the level's angle
    ///    (patient's rotation range × level %, ≈ 80° at the default level), without letting go.
    /// 2. The lock clicks, the door handle glows: grab it and pull the door open (≥ doorOpenDeg).
    /// Failed attempt: the key is let go after turning, but before the target angle.
    /// Letting go of the door handle is not a failure (grab it again).
    ///
    /// Key angle = twist of the hand around the key axis since the grab (swing-twist), so only the
    /// forearm rotation counts, not moving the arm around.
    /// </summary>
    public class WardrobeKeyTask : TaskBase, IPausableTask
    {
        [Header("B3 objects")]
        [Tooltip("Key pivot: local +Z = key axis, pointing out of the door toward the patient. Has the XRSimpleInteractable.")]
        [SerializeField] XRSimpleInteractable key;
        [Tooltip("Door hinge: rotates around world up. Forward = out of the wardrobe (toward the patient).")]
        [SerializeField] Transform doorHinge;
        [Tooltip("Door handle (child of the door).")]
        [SerializeField] XRSimpleInteractable doorHandle;
        [SerializeField] MarkerGlow keyGlow;
        [SerializeField] MarkerGlow handleGlow;
        [Tooltip("Only the affected hand, near grab only.")]
        [SerializeField] AffectedHandSelectFilter selectFilter;
        [Tooltip("Optional lock click.")]
        [SerializeField] AudioSource clickSound;

        [Header("Rules")]
        [Tooltip("Target = (supination + pronation baseline) × level %, clamped (deg).")]
        [SerializeField] float minTurnDeg = 30f;
        [SerializeField] float maxTurnDeg = 90f;
        [Tooltip("Key let go after turning more than this = failed attempt; less = re-gripping (deg).")]
        [SerializeField] float minTurnForFail = 10f;
        [Tooltip("The key cannot turn further than this (deg).")]
        [SerializeField] float keyLimitDeg = 100f;
        [SerializeField] float doorOpenDeg = 40f;
        [SerializeField] float doorMaxDeg = 100f;

        public float TargetTurnDeg { get; private set; } = 80f;
        public float KeyAngle { get; private set; }
        public float DoorAngle { get; private set; }
        public bool Unlocked { get; private set; }

        Quaternion m_KeyBaseRot;
        Quaternion m_HingeBaseRot;
        Vector3 m_ClosedDir;
        float m_OpenSign = 1f;

        IXRSelectInteractor m_KeyHolder;
        Quaternion m_GrabRot;
        float m_AngleAtGrab;
        float m_MaxTurnThisGrab;
        float m_BestTurn;

        IXRSelectInteractor m_DoorHolder;
        float m_DoorAtGrab;
        float m_HandAngleAtGrab;

        bool m_FiltersAdded;
        bool m_Resetting;

        public bool Paused { get; private set; }

        /// <summary>Wait between attempts (Noor asks "try again?"): key and handle cannot be grabbed.</summary>
        public void SetPaused(bool paused)
        {
            Paused = paused;
            if (paused) ReleaseAll();
            if (!IsRunning) return;
            if (key != null) key.enabled = !paused && !Unlocked;
            if (doorHandle != null) doorHandle.enabled = !paused && Unlocked;
        }

        // ---------- Unity ----------

        void Awake()
        {
            if (key != null)
            {
                m_KeyBaseRot = key.transform.localRotation;
                key.selectEntered.AddListener(OnKeyGrabbed);
                key.selectExited.AddListener(OnKeyReleased);
                key.enabled = false;
            }
            if (doorHinge != null)
            {
                m_HingeBaseRot = doorHinge.localRotation;
                if (doorHandle != null)
                {
                    m_ClosedDir = Flat(doorHandle.transform.position - doorHinge.position);
                    // Open direction: the way that swings the handle toward the patient (hinge forward).
                    Vector3 test = Quaternion.AngleAxis(10f, Vector3.up) * m_ClosedDir;
                    m_OpenSign = Vector3.Dot(test, doorHinge.forward) >= 0f ? 1f : -1f;
                }
            }
            if (doorHandle != null)
            {
                doorHandle.selectEntered.AddListener(OnHandleGrabbed);
                doorHandle.selectExited.AddListener(OnHandleReleased);
                doorHandle.enabled = false;
            }
            SetGlows(MarkerGlow.GlowState.Off, MarkerGlow.GlowState.Off);
        }

        void OnDestroy()
        {
            if (key != null)
            {
                key.selectEntered.RemoveListener(OnKeyGrabbed);
                key.selectExited.RemoveListener(OnKeyReleased);
            }
            if (doorHandle != null)
            {
                doorHandle.selectEntered.RemoveListener(OnHandleGrabbed);
                doorHandle.selectExited.RemoveListener(OnHandleReleased);
            }
        }

        void Update()
        {
            if (!IsRunning || Paused) return;

            // ----- Key -----
            if (!Unlocked && m_KeyHolder != null && key != null)
            {
                var attach = m_KeyHolder.GetAttachTransform(key);
                Quaternion delta = attach.rotation * Quaternion.Inverse(m_GrabRot);
                float twist = TwistDeg(delta, KeyAxis);
                SetKey(Mathf.Clamp(m_AngleAtGrab + twist, -keyLimitDeg, keyLimitDeg));
                m_MaxTurnThisGrab = Mathf.Max(m_MaxTurnThisGrab, Mathf.Abs(KeyAngle));

                if (keyGlow != null)
                    keyGlow.SetState(Mathf.Abs(KeyAngle) >= TargetTurnDeg * 0.75f ? MarkerGlow.GlowState.Near : MarkerGlow.GlowState.Idle);

                if (Mathf.Abs(KeyAngle) >= TargetTurnDeg)
                    OnKeyTurned();
            }

            // ----- Door -----
            if (Unlocked && m_DoorHolder != null && doorHinge != null && doorHandle != null)
            {
                var attach = m_DoorHolder.GetAttachTransform(doorHandle);
                float handAngle = HandAngle(attach.position);
                float angle = Mathf.Clamp(m_DoorAtGrab + (handAngle - m_HandAngleAtGrab), 0f, doorMaxDeg);
                SetDoor(angle);

                if (DoorAngle >= doorOpenDeg)
                {
                    ReleaseAll();
                    if (handleGlow != null) handleGlow.SetState(MarkerGlow.GlowState.Done);
                    AwardXP(5, "wardrobe opened");
                    Succeed();
                }
            }
        }

        // ---------- TaskBase ----------

        protected override void OnTaskBegin()
        {
            if (!m_FiltersAdded && selectFilter != null)
            {
                if (key != null) key.selectFilters.Add(selectFilter);
                if (doorHandle != null) doorHandle.selectFilters.Add(selectFilter);
                m_FiltersAdded = true;
            }
            m_BestTurn = 0f;
            Paused = false;
            UpdateTarget();
        }

        protected override void OnAttemptBegin(int attempt)
        {
            ReleaseAll();
            Unlocked = false;
            SetKey(0f);
            SetDoor(0f);
            if (key != null) key.enabled = !Paused;
            if (doorHandle != null) doorHandle.enabled = false;
            SetGlows(MarkerGlow.GlowState.Idle, MarkerGlow.GlowState.Off);
        }

        protected override void OnLevelChanged(int newLevel) => UpdateTarget();

        protected override void OnTaskEnd(bool success)
        {
            ReleaseAll();
            if (key != null) key.enabled = false;
            if (doorHandle != null) doorHandle.enabled = false;
            if (!success) SetGlows(MarkerGlow.GlowState.Off, MarkerGlow.GlowState.Off);
            else if (keyGlow != null) keyGlow.SetState(MarkerGlow.GlowState.Off);
        }

        protected override void OnTaskAbort()
        {
            ReleaseAll();
            Unlocked = false;
            SetKey(0f);
            SetDoor(0f);
            if (key != null) key.enabled = false;
            if (doorHandle != null) doorHandle.enabled = false;
            SetGlows(MarkerGlow.GlowState.Off, MarkerGlow.GlowState.Off);
        }

        // ---------- Key ----------

        void OnKeyGrabbed(SelectEnterEventArgs args)
        {
            if (!IsRunning || Unlocked) return;
            m_KeyHolder = args.interactorObject;
            m_GrabRot = m_KeyHolder.GetAttachTransform(key).rotation;
            m_AngleAtGrab = KeyAngle;
            m_MaxTurnThisGrab = Mathf.Abs(KeyAngle);
        }

        void OnKeyReleased(SelectExitEventArgs args)
        {
            if (m_Resetting) return;
            m_KeyHolder = null;
            if (!IsRunning || Unlocked) return;

            m_BestTurn = Mathf.Max(m_BestTurn, m_MaxTurnThisGrab);
            if (Mathf.Abs(KeyAngle) > minTurnForFail)
            {
                RecordBest("forearmRotationDeg", m_MaxTurnThisGrab, "deg");
                FailAttempt("أفلتَّ المفتاح قبل أن يدور كفاية");
            }
            else
            {
                SetKey(0f); // only re-gripping
            }
        }

        void OnKeyTurned()
        {
            Unlocked = true;
            m_BestTurn = Mathf.Max(m_BestTurn, Mathf.Abs(KeyAngle));
            SetKey(Mathf.Sign(KeyAngle) * Mathf.Max(Mathf.Abs(KeyAngle), 90f));
            ReleaseKey();
            if (key != null) key.enabled = false;
            if (clickSound != null) clickSound.Play();

            RecordBest("forearmRotationDeg", m_BestTurn, "deg");
            AwardXP(10, "key turned");
            var p = PatientProfile.Current;
            float baseline = KeyAngle >= 0f ? p.maxSupinationDeg : p.maxPronationDeg;
            if (m_BestTurn > baseline)
            {
                AwardXP(20, "personal best forearm rotation");
                Notify("personal_best", $"{m_BestTurn:0}");
            }
            Notify("key_turned", "فُتح القفل! الآن اسحب مقبض الباب لتفتحه");

            if (keyGlow != null) keyGlow.SetState(MarkerGlow.GlowState.Done);
            if (doorHandle != null) doorHandle.enabled = true;
            if (handleGlow != null) handleGlow.SetState(MarkerGlow.GlowState.Idle);
        }

        // ---------- Door ----------

        void OnHandleGrabbed(SelectEnterEventArgs args)
        {
            if (!IsRunning || !Unlocked) return;
            m_DoorHolder = args.interactorObject;
            m_HandAngleAtGrab = HandAngle(m_DoorHolder.GetAttachTransform(doorHandle).position);
            m_DoorAtGrab = DoorAngle;
            if (handleGlow != null) handleGlow.SetState(MarkerGlow.GlowState.Near);
        }

        void OnHandleReleased(SelectExitEventArgs args)
        {
            if (m_Resetting) return;
            m_DoorHolder = null;
            if (IsRunning && Unlocked && handleGlow != null) handleGlow.SetState(MarkerGlow.GlowState.Idle);
        }

        // ---------- Helpers ----------

        void UpdateTarget()
        {
            var p = PatientProfile.Current;
            float range = p.maxSupinationDeg + p.maxPronationDeg;
            TargetTurnDeg = Mathf.Clamp(range * LevelPercent / 100f, minTurnDeg, maxTurnDeg);
        }

        Vector3 KeyAxis => key != null ? key.transform.forward : Vector3.forward;

        void SetKey(float angle)
        {
            KeyAngle = angle;
            if (key != null) key.transform.localRotation = m_KeyBaseRot * Quaternion.AngleAxis(angle, Vector3.forward);
        }

        void SetDoor(float angle)
        {
            DoorAngle = angle;
            if (doorHinge != null)
                doorHinge.localRotation = m_HingeBaseRot * Quaternion.AngleAxis(angle * m_OpenSign, Vector3.up);
        }

        /// <summary>Hand angle around the hinge, in the door's opening direction (deg).</summary>
        float HandAngle(Vector3 handPos)
        {
            Vector3 toHand = Flat(handPos - doorHinge.position);
            if (toHand.sqrMagnitude < 1e-6f) return 0f;
            return Vector3.SignedAngle(m_ClosedDir, toHand, Vector3.up) * m_OpenSign;
        }

        static Vector3 Flat(Vector3 v) => Vector3.ProjectOnPlane(v, Vector3.up);

        /// <summary>Signed rotation (deg) of q around axis (swing-twist decomposition).</summary>
        static float TwistDeg(Quaternion q, Vector3 axis)
        {
            axis.Normalize();
            float p = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            if (Mathf.Abs(p) < 1e-6f && Mathf.Abs(q.w) < 1e-6f) return 0f;
            float angle = 2f * Mathf.Atan2(p, q.w) * Mathf.Rad2Deg;
            if (angle > 180f) angle -= 360f;
            if (angle < -180f) angle += 360f;
            return angle;
        }

        void ReleaseKey()
        {
            if (key != null && key.isSelected && key.interactionManager != null)
            {
                m_Resetting = true;
                key.interactionManager.CancelInteractableSelection((IXRSelectInteractable)key);
                m_Resetting = false;
            }
            m_KeyHolder = null;
        }

        void ReleaseAll()
        {
            ReleaseKey();
            if (doorHandle != null && doorHandle.isSelected && doorHandle.interactionManager != null)
            {
                m_Resetting = true;
                doorHandle.interactionManager.CancelInteractableSelection((IXRSelectInteractable)doorHandle);
                m_Resetting = false;
            }
            m_DoorHolder = null;
        }

        void SetGlows(MarkerGlow.GlowState keyState, MarkerGlow.GlowState handleState)
        {
            if (keyGlow != null) keyGlow.SetState(keyState);
            if (handleGlow != null) handleGlow.SetState(handleState);
        }

        /// <summary>Therapist panel: key angle vs target, door angle, best rotation.</summary>
        protected override void AddPanelValues(List<(string label, string value)> rows)
        {
            rows.Add(("دوران المفتاح", $"{Mathf.Abs(KeyAngle):0}° / {TargetTurnDeg:0}°"));
            rows.Add(("القفل", Unlocked ? "مفتوح" : "مغلق"));
            rows.Add(("فتح الباب", $"{DoorAngle:0}° / {doorOpenDeg:0}°"));
            rows.Add(("أفضل دوران", $"{m_BestTurn:0}°"));
            if (Hands != null) rows.Add(("دوران الساعد الآن", $"{Hands.AffectedWristRoll:0}°"));
            var p = PatientProfile.Current;
            rows.Add(("خط الأساس", $"+{p.maxSupinationDeg:0}° / -{p.maxPronationDeg:0}°"));
        }
    }
}
