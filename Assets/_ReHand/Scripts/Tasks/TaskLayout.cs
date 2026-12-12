using ReHand.Core;
using ReHand.Tracking;
using UnityEngine;

namespace ReHand.Tasks
{
    /// <summary>
    /// Shared layout math so task objects are placed for THIS patient (baseline × level %),
    /// on his affected side, relative to the station seat.
    /// </summary>
    public static class TaskLayout
    {
        /// <summary>Seat frame: forward (horizontal), right, and +1/-1 for the affected side.</summary>
        public static void SeatFrame(TaskBase task, out Transform seat, out Vector3 fwd, out Vector3 right, out float sideSign)
        {
            seat = task.Station != null ? task.Station.SeatPoint : task.transform;
            fwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up);
            fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
            right = Vector3.Cross(Vector3.up, fwd);
            sideSign = PatientProfile.Current.affectedSide == HandSide.Right ? 1f : -1f;
        }

        /// <summary>Shoulder of the affected arm (estimated from the head), or a seated default from the seat.</summary>
        public static Vector3 Shoulder(Transform seat, Vector3 right, float sideSign)
        {
            var hs = HandSource.Instance;
            if (hs != null && hs.Head != null) return hs.AffectedShoulder;
            return seat.position + Vector3.up * (RoomFlow.SeatedEyeHeight - 0.22f) + right * (0.17f * sideSign);
        }

        /// <summary>
        /// Hand point for an arm of length 'reach' lifted 'elevationDeg' from straight down (RehabMath convention),
        /// 'forward' metres in front of the shoulder, the rest of the horizontal part toward 'side'.
        /// Used for overhead reach (side ≈ small) and side lift (forward ≈ fixed).
        /// </summary>
        public static Vector3 ArmPoint(Vector3 shoulder, Vector3 fwd, Vector3 side, float elevationDeg, float reach, float forward)
        {
            float theta = Mathf.Clamp(elevationDeg, 0f, 175f) * Mathf.Deg2Rad;
            float horizontal = reach * Mathf.Sin(theta);
            float vertical = -reach * Mathf.Cos(theta);
            forward = Mathf.Min(forward, horizontal);
            float sideAmount = Mathf.Sqrt(Mathf.Max(0f, horizontal * horizontal - forward * forward));
            return shoulder + fwd * forward + side * sideAmount + Vector3.up * vertical;
        }

        /// <summary>Elevation for the current level: baseline × level %, clamped.</summary>
        public static float LevelElevation(float baselineDeg, float levelPercent, float min, float max)
        {
            return Mathf.Clamp(baselineDeg * levelPercent / 100f, min, max);
        }
    }
}
