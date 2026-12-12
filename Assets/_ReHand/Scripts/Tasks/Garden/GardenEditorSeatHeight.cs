#if UNITY_EDITOR
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// EDITOR ONLY, garden scene only. Testing with the XR Device Simulator:
    /// Q/E/W/S move the simulated HEAD when no controller is selected, and RoomFlow.PlaceRig keeps the
    /// current head height, so the patient can end up far above the chair.
    /// Every time the rig is moved (overview / station, during the black fade) this puts the eyes back
    /// at the seated eye height (RoomFlow.SeatedEyeHeight = 1.2 m above the floor).
    /// Also: the laptop Game view uses the camera's 60° field of view, much narrower than the Quest 3 (about
    /// 96° high), so from the chair the plate and the dates never fit together. When no real headset is
    /// running, this widens the view to WideFov so the laptop shows about what the patient sees.
    /// Also: E/Q never lift or sink the seated patient's head (they only move a selected controller/hand,
    /// e.g. to reach the dates or the bird ring).
    /// Created automatically; nothing to wire. Not compiled into the headset build.
    /// </summary>
    public class GardenEditorSeatHeight : MonoBehaviour
    {
        const string SceneName = "02_Garden";
        const float Tolerance = 0.05f;
        const float WideFov = 90f;   // vertical field of view on the laptop (Quest 3 ≈ 96°)

        XROrigin m_Origin;
#pragma warning disable CS0618 // the project uses the classic XR Device Simulator (marked for deprecation)
        XRDeviceSimulator m_Sim;
#pragma warning restore CS0618
        float m_SimYSpeed = -1f;   // the simulator's own up/down speed, restored for controllers and other scenes
        Vector3 m_LastRigPos;
        bool m_HasLast;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var go = new GameObject("[Editor] Garden Seat Height") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<GardenEditorSeatHeight>();
        }

        void LateUpdate()
        {
            bool garden = SceneManager.GetActiveScene().name == SceneName;
            BlockHeadUpDown(garden);
            if (!garden) { m_HasLast = false; return; }
            if (m_Origin == null)
            {
                m_Origin = FindAnyObjectByType<XROrigin>();
                m_HasLast = false;
                if (m_Origin == null) return;
            }

            if (!XRSettings.isDeviceActive && m_Origin.Camera != null && m_Origin.Camera.fieldOfView < WideFov)
                m_Origin.Camera.fieldOfView = WideFov;

            // Rig moved = RoomFlow teleported it (first placement, station or overview).
            Vector3 rigPos = m_Origin.transform.position;
            bool moved = !m_HasLast || (rigPos - m_LastRigPos).sqrMagnitude > 0.0001f;
            m_LastRigPos = rigPos;
            m_HasLast = true;
            if (moved) FixHeight();
        }

        /// <summary>
        /// E/Q (simulator "Y translate") with no controller selected moves the head, so the patient flies up off the
        /// chair. In the garden the up/down speed is 0 while the head is the target; it is restored when a
        /// controller/hand is selected (Y / T) and outside the garden.
        /// </summary>
        void BlockHeadUpDown(bool garden)
        {
            if (m_Sim == null)
            {
#pragma warning disable CS0618
                m_Sim = FindAnyObjectByType<XRDeviceSimulator>();
#pragma warning restore CS0618
                if (m_Sim == null) return;
                m_SimYSpeed = m_Sim.keyboardYTranslateSpeed;
            }
            bool head = !m_Sim.manipulatingLeftDevice && !m_Sim.manipulatingRightDevice;
            float want = garden && head ? 0f : m_SimYSpeed;
            if (!Mathf.Approximately(m_Sim.keyboardYTranslateSpeed, want)) m_Sim.keyboardYTranslateSpeed = want;
        }

        void FixHeight()
        {
            if (m_Origin.Camera == null || m_Origin.CameraFloorOffsetObject == null) return;
            float head = m_Origin.Camera.transform.position.y - m_Origin.transform.position.y;
            float diff = RoomFlow.SeatedEyeHeight - head;
            if (Mathf.Abs(diff) > Tolerance)
                m_Origin.CameraFloorOffsetObject.transform.position += Vector3.up * diff;
        }
    }
}
#endif
