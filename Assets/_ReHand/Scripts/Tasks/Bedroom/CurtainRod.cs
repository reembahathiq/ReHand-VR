using UnityEngine;

namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// Curtain rod with two end knobs and two wall brackets. SetSpan(a, b, towardWall) lays the rod from a to b
    /// and stretches each bracket back to the wall (found with a short raycast; 12 cm if no wall is hit).
    /// Visual only: children need no colliders.
    /// </summary>
    public class CurtainRod : MonoBehaviour
    {
        [Tooltip("Cylinder (Unity primitive: 2 m tall on local Y).")]
        [SerializeField] Transform rod;
        [SerializeField] Transform knobA;
        [SerializeField] Transform knobB;
        [Tooltip("Cubes (1 m on local Z), stretched from the rod to the wall.")]
        [SerializeField] Transform bracketA;
        [SerializeField] Transform bracketB;
        [SerializeField] float rodThickness = 0.025f;

        public void SetSpan(Vector3 a, Vector3 b, Vector3 towardWall)
        {
            Vector3 dir = b - a;
            float len = dir.magnitude;
            if (len < 0.01f) return;
            transform.position = (a + b) * 0.5f;

            if (rod != null)
            {
                rod.SetPositionAndRotation((a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, dir / len));
                rod.localScale = new Vector3(rodThickness, len / 2f, rodThickness);
            }
            if (knobA != null) knobA.position = a;
            if (knobB != null) knobB.position = b;

            Vector3 inset = dir / len * 0.1f; // brackets a little inside the ends
            Bracket(bracketA, a + inset, towardWall);
            Bracket(bracketB, b - inset, towardWall);
        }

        static void Bracket(Transform bracket, Vector3 from, Vector3 towardWall)
        {
            if (bracket == null) return;
            towardWall.y = 0f;
            if (towardWall.sqrMagnitude < 0.0001f) return;
            towardWall.Normalize();
            float dist = Physics.Raycast(from, towardWall, out var hit, 0.6f, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : 0.12f;
            bracket.SetPositionAndRotation(from + towardWall * (dist / 2f), Quaternion.LookRotation(towardWall));
            bracket.localScale = new Vector3(0.015f, 0.04f, Mathf.Max(0.01f, dist));
        }
    }
}
