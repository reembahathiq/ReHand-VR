using System.Collections.Generic;
using ReHand.Core;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Gestures;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.Tracking
{
    /// <summary>
    /// One place to read the patient's hands, with hand tracking (XR Hands) OR controllers.
    /// - Hand tracked: uses XR Hands joints (palm, thumb tip, index tip, finger curl).
    /// - Otherwise: uses the controller transform and its analog grip/trigger values.
    /// All positions are WORLD space. Put ONE in each scene (on the XR Origin).
    /// SHARED CONTRACT: change only with the whole team's agreement.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class HandSource : MonoBehaviour
    {
        public static HandSource Instance { get; private set; }

        [Header("Rig")]
        [SerializeField] XROrigin xrOrigin;
        [Tooltip("Controller transforms (fallback when the hand is not tracked).")]
        [SerializeField] Transform leftController;
        [SerializeField] Transform rightController;

        [Header("Controller input (0-1 values)")]
        [Tooltip("e.g. XRI Left Interaction/Select Value (grip button).")]
        [SerializeField] InputActionProperty leftGripValue;
        [SerializeField] InputActionProperty rightGripValue;
        [Tooltip("e.g. XRI Left Interaction/Activate Value (trigger). Used as 'pinch' with controllers.")]
        [SerializeField] InputActionProperty leftTriggerValue;
        [SerializeField] InputActionProperty rightTriggerValue;

        [Header("Thresholds")]
        [Tooltip("Thumb tip to index tip closer than this = pinch.")]
        [SerializeField] float pinchThresholdCm = 2f;
        [Tooltip("Controller trigger above this = pinch.")]
        [SerializeField] float controllerPinchTrigger = 0.7f;

        XRHandSubsystem m_Hands;
        static readonly List<XRHandSubsystem> s_Subsystems = new List<XRHandSubsystem>();

        static readonly XRHandFingerID[] k_GripFingers =
        {
            XRHandFingerID.Index, XRHandFingerID.Middle, XRHandFingerID.Ring, XRHandFingerID.Little
        };

        // ---------- Rig / head ----------
        public XROrigin Origin => xrOrigin;

        public Transform Head
        {
            get
            {
                if (xrOrigin != null && xrOrigin.Camera != null) return xrOrigin.Camera.transform;
                return Camera.main != null ? Camera.main.transform : null;
            }
        }

        /// <summary>Space the tracking data is in (XR Origin 'Camera Offset').</summary>
        Transform TrackingSpace => xrOrigin != null && xrOrigin.CameraFloorOffsetObject != null
            ? xrOrigin.CameraFloorOffsetObject.transform
            : null;

        /// <summary>Head position in tracking space. Does not change when RoomFlow moves the rig.</summary>
        public Vector3 HeadLocalPosition
        {
            get
            {
                var head = Head;
                if (head == null) return Vector3.zero;
                var space = TrackingSpace;
                return space != null ? space.InverseTransformPoint(head.position) : head.position;
            }
        }

        public Vector3 HeadLocalForward
        {
            get
            {
                var head = Head;
                if (head == null) return Vector3.forward;
                var space = TrackingSpace;
                return space != null ? space.InverseTransformDirection(head.forward) : head.forward;
            }
        }

        /// <summary>Forward head movement (m) from the calibrated neutral posture.</summary>
        public float TrunkLeanM
        {
            get
            {
                var p = PatientProfile.Current;
                return RehabMath.TrunkLean(HeadLocalPosition, p.neutralHeadLocal, p.neutralHeadForwardLocal);
            }
        }

        public bool IsTrunkLeaning => RehabMath.IsTrunkLeaning(TrunkLeanM);

        // ---------- Affected hand shortcuts ----------
        public HandSide AffectedSide => PatientProfile.Current.affectedSide;

        public bool AffectedUsesHandTracking => IsHandTracked(AffectedSide);

        public Vector3 AffectedShoulder => RehabMath.ShoulderPos(Head, AffectedSide);

        public bool TryGetAffectedPose(out Pose pose) => TryGetHandPose(AffectedSide, out pose);

        public Vector3 AffectedPosition => TryGetAffectedPose(out var p) ? p.position : Vector3.zero;

        public Quaternion AffectedRotation => TryGetAffectedPose(out var p) ? p.rotation : Quaternion.identity;

        public float AffectedShoulderElevation =>
            TryGetAffectedPose(out var p) ? RehabMath.ShoulderElevation(AffectedShoulder, p.position) : 0f;

        public float AffectedReachM =>
            TryGetAffectedPose(out var p) ? RehabMath.ReachDistance(AffectedShoulder, p.position) : 0f;

        public float AffectedWristRoll => GetWristRoll(AffectedSide);

        public float AffectedGripClosure => GetGripClosure01(AffectedSide);

        public bool AffectedIsPinching => IsPinching(AffectedSide);

        // ---------- Unity ----------
        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[HandSource] More than one HandSource in the scene. Using the first one.");
                return;
            }
            Instance = this;

            if (xrOrigin == null)
                xrOrigin = FindAnyObjectByType<XROrigin>();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            EnableAction(leftGripValue);
            EnableAction(rightGripValue);
            EnableAction(leftTriggerValue);
            EnableAction(rightTriggerValue);
        }

        static void EnableAction(InputActionProperty prop)
        {
            // References to the XRI action asset are already enabled by the Input Action Manager.
            // Actions defined directly in the Inspector must be enabled by us.
            if (prop.reference == null && prop.action != null)
                prop.action.Enable();
        }

        // ---------- XR Hands ----------
        bool TryGetSubsystem()
        {
            if (m_Hands != null && m_Hands.running) return true;

            m_Hands = null;
            SubsystemManager.GetSubsystems(s_Subsystems);
            foreach (var s in s_Subsystems)
            {
                if (s.running)
                {
                    m_Hands = s;
                    return true;
                }
            }
            return false;
        }

        XRHand GetHand(HandSide side) => side == HandSide.Left ? m_Hands.leftHand : m_Hands.rightHand;

        /// <summary>True when XR Hands tracks this hand right now.</summary>
        public bool IsHandTracked(HandSide side)
        {
            return TryGetSubsystem() && GetHand(side).isTracked;
        }

        /// <summary>World pose of one hand joint. False if the hand is not tracked.</summary>
        public bool TryGetJointPose(HandSide side, XRHandJointID jointId, out Pose worldPose)
        {
            worldPose = default;
            if (!IsHandTracked(side)) return false;
            if (!GetHand(side).GetJoint(jointId).TryGetPose(out Pose local)) return false;
            worldPose = ToWorld(local);
            return true;
        }

        Pose ToWorld(Pose local)
        {
            var space = TrackingSpace;
            if (space == null) return local;
            return new Pose(space.TransformPoint(local.position), space.rotation * local.rotation);
        }

        Transform ControllerFor(HandSide side) => side == HandSide.Left ? leftController : rightController;

        // ---------- Public API (works with hands or controllers) ----------

        /// <summary>Hand pose: palm joint with hand tracking, controller transform otherwise.</summary>
        public bool TryGetHandPose(HandSide side, out Pose pose)
        {
            if (TryGetJointPose(side, XRHandJointID.Palm, out pose))
                return true;

            var c = ControllerFor(side);
            if (c != null && c.gameObject.activeInHierarchy)
            {
                pose = new Pose(c.position, c.rotation);
                return true;
            }
            pose = default;
            return false;
        }

        /// <summary>Index fingertip (hands) or controller position (controllers).</summary>
        public bool TryGetIndexTip(HandSide side, out Vector3 position)
        {
            if (TryGetJointPose(side, XRHandJointID.IndexTip, out var tip))
            {
                position = tip.position;
                return true;
            }
            bool ok = TryGetHandPose(side, out var p);
            position = p.position;
            return ok;
        }

        /// <summary>Thumb tip to index tip distance in cm. Hand tracking only.</summary>
        public bool TryGetPinchCm(HandSide side, out float cm)
        {
            cm = 0f;
            if (!TryGetJointPose(side, XRHandJointID.ThumbTip, out var thumb)) return false;
            if (!TryGetJointPose(side, XRHandJointID.IndexTip, out var index)) return false;
            cm = Vector3.Distance(thumb.position, index.position) * 100f;
            return true;
        }

        /// <summary>Pinch: thumb–index &lt; 2 cm with hands, trigger pressed with controllers.</summary>
        public bool IsPinching(HandSide side)
        {
            if (TryGetPinchCm(side, out float cm))
                return cm < pinchThresholdCm;
            return ReadValue(side == HandSide.Left ? leftTriggerValue : rightTriggerValue) > controllerPinchTrigger;
        }

        /// <summary>
        /// Hand closure 0-1 ("grip control", NOT force).
        /// Hands: average full curl of index, middle, ring, little. Controllers: analog grip button.
        /// </summary>
        public float GetGripClosure01(HandSide side)
        {
            if (IsHandTracked(side))
            {
                var hand = GetHand(side);
                float sum = 0f;
                int count = 0;
                foreach (var finger in k_GripFingers)
                {
                    var shape = hand.CalculateFingerShape(finger, XRFingerShapeTypes.FullCurl);
                    if (shape.TryGetFullCurl(out float curl))
                    {
                        sum += curl;
                        count++;
                    }
                }
                if (count > 0) return Mathf.Clamp01(sum / count);
            }
            return Mathf.Clamp01(ReadValue(side == HandSide.Left ? leftGripValue : rightGripValue));
        }

        /// <summary>Direction the palm faces (world).</summary>
        public Vector3 GetPalmNormal(HandSide side)
        {
            if (TryGetJointPose(side, XRHandJointID.Palm, out var palm))
                return -(palm.rotation * Vector3.up); // XR Hands: joint up = back of the hand

            // Controller held naturally: palm faces the body midline.
            var c = ControllerFor(side);
            if (c == null) return Vector3.down;
            return side == HandSide.Right ? -c.right : c.right;
        }

        /// <summary>Direction of the fingers / controller forward (world).</summary>
        public Vector3 GetHandForward(HandSide side)
        {
            return TryGetHandPose(side, out var p) ? p.rotation * Vector3.forward : Vector3.forward;
        }

        /// <summary>Forearm rotation, see RehabMath.WristRoll (+ = palm up).</summary>
        public float GetWristRoll(HandSide side)
        {
            return RehabMath.WristRoll(GetPalmNormal(side), GetHandForward(side));
        }

        // ---------- Game rule: only the affected hand counts ----------

        public bool IsAffected(InteractorHandedness handedness)
        {
            return (handedness == InteractorHandedness.Left && AffectedSide == HandSide.Left)
                || (handedness == InteractorHandedness.Right && AffectedSide == HandSide.Right);
        }

        /// <summary>Use in selectEntered: HandSource.IsAffectedInteractor(args.interactorObject).</summary>
        public static bool IsAffectedInteractor(IXRInteractor interactor)
        {
            if (interactor == null) return false;
            var side = PatientProfile.Current.affectedSide;
            return (interactor.handedness == InteractorHandedness.Left && side == HandSide.Left)
                || (interactor.handedness == InteractorHandedness.Right && side == HandSide.Right);
        }

        static float ReadValue(InputActionProperty prop)
        {
            var action = prop.action;
            if (action == null || !action.enabled) return 0f;
            return action.ReadValue<float>();
        }
    }
}
