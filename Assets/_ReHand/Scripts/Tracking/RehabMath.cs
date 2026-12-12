using ReHand.Core;
using UnityEngine;

namespace ReHand.Tracking
{
    /// <summary>
    /// Movement maths shared by all tasks. Pure functions, no state.
    /// The headset has no shoulder tracker, so the shoulder is ESTIMATED from the head
    /// (0.22 m down, 0.17 m to the side). Report these values as estimates.
    /// SHARED CONTRACT: change only with the whole team's agreement.
    /// </summary>
    public static class RehabMath
    {
        public const float ShoulderDropM = 0.22f;
        public const float ShoulderSideM = 0.17f;

        /// <summary>Head moved forward more than this (m) = trunk lean, rep not counted.</summary>
        public const float TrunkLeanLimitM = 0.10f;

        /// <summary>Estimated shoulder position (world) from the head. Uses only the head's yaw.</summary>
        public static Vector3 ShoulderPos(Transform head, HandSide side)
        {
            if (head == null) return Vector3.zero;
            Vector3 right = Quaternion.Euler(0f, head.eulerAngles.y, 0f) * Vector3.right;
            float sign = side == HandSide.Right ? 1f : -1f;
            return head.position + Vector3.down * ShoulderDropM + right * (ShoulderSideM * sign);
        }

        /// <summary>
        /// Shoulder elevation in degrees: angle between the shoulder→hand line and world-down.
        /// 0 = arm hanging down, 90 = horizontal, 180 = straight up. Works for forward and side lifts.
        /// </summary>
        public static float ShoulderElevation(Vector3 shoulderPos, Vector3 handPos)
        {
            Vector3 arm = handPos - shoulderPos;
            if (arm.sqrMagnitude < 0.0001f) return 0f;
            return Vector3.Angle(Vector3.down, arm);
        }

        /// <summary>Straight distance shoulder → hand in metres.</summary>
        public static float ReachDistance(Vector3 shoulderPos, Vector3 handPos)
        {
            return Vector3.Distance(shoulderPos, handPos);
        }

        /// <summary>Reach as % of the baseline reach (PatientProfile.maxReachM). Can be above 100.</summary>
        public static float ReachPercent(Vector3 shoulderPos, Vector3 handPos, float baselineReachM)
        {
            return 100f * ReachDistance(shoulderPos, handPos) / Mathf.Max(0.01f, baselineReachM);
        }

        /// <summary>
        /// Forearm rotation in degrees, from the palm normal and the hand's forward (finger) direction.
        /// 0 = thumb up (neutral), +90 = palm up (supination), -90 = palm down (pronation).
        /// Range is -90..+90 (thumb-down is reported as neutral; very rare for patients).
        /// </summary>
        public static float WristRoll(Vector3 palmNormal, Vector3 handForward)
        {
            if (handForward.sqrMagnitude < 0.0001f || palmNormal.sqrMagnitude < 0.0001f) return 0f;
            Vector3 axis = handForward.normalized;
            Vector3 n = Vector3.ProjectOnPlane(palmNormal, axis);
            Vector3 down = Vector3.ProjectOnPlane(Vector3.down, axis);
            if (n.sqrMagnitude < 0.0001f || down.sqrMagnitude < 0.0001f) return 0f; // fingers point straight up/down
            float fromDown = Vector3.Angle(n, down);   // 0 = palm down, 180 = palm up
            return fromDown - 90f;
        }

        /// <summary>Angle (deg) between the palm normal and world-up. 0 = palm facing straight up.</summary>
        public static float PalmUpAngle(Vector3 palmNormal)
        {
            return Vector3.Angle(palmNormal, Vector3.up);
        }

        /// <summary>
        /// How far (m) the head moved FORWARD from the neutral sitting posture.
        /// All vectors in the XR Origin 'Camera Offset' local space (see HandSource.HeadLocalPosition).
        /// > TrunkLeanLimitM means the patient leaned: do not count the rep.
        /// </summary>
        public static float TrunkLean(Vector3 headLocalNow, Vector3 neutralHeadLocal, Vector3 neutralForwardLocal)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(neutralForwardLocal, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            return Vector3.Dot(headLocalNow - neutralHeadLocal, fwd.normalized);
        }

        public static bool IsTrunkLeaning(float trunkLeanM)
        {
            return trunkLeanM > TrunkLeanLimitM;
        }
    }
}
