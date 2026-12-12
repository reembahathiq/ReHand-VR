#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// EDITOR ONLY, garden scene only. Laptop test of G2 (pick the dates) with the XR Device Simulator,
    /// using the SAME simulator controls as the watering can (no extra keys that move the controller):
    ///   Y   – take / leave the right controller (T = left).
    ///   Mouse – moves the controller (up / down / left / right); mouse wheel = closer / farther.
    ///   G   – grip: hold to keep the bunch, let go over the plate.
    ///   R   – the simulator's own switch between "mouse moves" and "mouse turns" the controller.
    ///   Look around: press Y again (or Esc) – the mouse turns the view; Y takes the controller back.
    ///   0 (or F10) / - / = – go straight to the dates / watering / birds station, in any order.
    /// The simulator starts with the mouse in "turn" mode, so a selected controller only spins in place.
    /// While the dates task runs this sets the mouse to "move" once (R still switches it as usual).
    /// A small key list shows on screen. Created automatically; nothing to wire. Not in the headset build.
    /// </summary>
    public class GardenEditorHandsToDates : MonoBehaviour
    {
        const string SceneName = "02_Garden";

        PickDatesTask m_Task;
        bool m_ModeSet;

#pragma warning disable CS0618 // the project uses the classic XR Device Simulator (marked for deprecation)
        XRDeviceSimulator m_Sim;
#pragma warning restore CS0618

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var go = new GameObject("[Editor] Garden Test Keys") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<GardenEditorHandsToDates>();
        }

        void Update()
        {
            if (SceneManager.GetActiveScene().name != SceneName) { m_Task = null; m_ModeSet = false; return; }
            if (m_Task == null) m_Task = FindAnyObjectByType<PickDatesTask>();
#pragma warning disable CS0618
            if (m_Sim == null) m_Sim = FindAnyObjectByType<XRDeviceSimulator>();
#pragma warning restore CS0618
            var kb = Keyboard.current;
            if (m_Task == null || kb == null) return;

            // Straight to any game (keys not used by the simulator). On a Mac the F-keys need fn, so 0 = F10.
            if (kb.f10Key.wasPressedThisFrame || kb.digit0Key.wasPressedThisFrame) GoTo<PickDatesTask>();
            if (kb.minusKey.wasPressedThisFrame || kb.leftBracketKey.wasPressedThisFrame) GoTo<WaterPlantsTask>();
            if (kb.equalsKey.wasPressedThisFrame || kb.rightBracketKey.wasPressedThisFrame) GoTo<FeedBirdsTask>();

            if (!m_Task.IsRunning) { m_ModeSet = false; return; }
            if (!m_ModeSet && m_Sim != null)
            {
                // Mouse moves the selected controller (the simulator default is "turn").
#pragma warning disable CS0618
                m_Sim.mouseTransformationMode = XRDeviceSimulator.TransformationMode.Translate;
#pragma warning restore CS0618
                m_ModeSet = true;
                Debug.Log("[Garden test] Dates: mouse now MOVES the controller (R switches to turning).");
            }
        }

        void OnGUI()
        {
            if (m_Task == null || SceneManager.GetActiveScene().name != SceneName) return;
            if (TaskBase.Current is FeedBirdsTask) return; // that game shows its own key list
            string text;
            if (m_Task.IsRunning)
            {
#pragma warning disable CS0618
                bool move = m_Sim == null || m_Sim.mouseTransformationMode == XRDeviceSimulator.TransformationMode.Translate;
#pragma warning restore CS0618
                text = "Dates (same keys as the watering can)\n" +
                       "Y = take the right controller\n" +
                       "Mouse = move it   Wheel = closer / farther\n" +
                       "G (hold) = grip the bunch, let go over the plate\n" +
                       "R = mouse " + (move ? "MOVES (press R to turn)" : "TURNS (press R to move)") + "\n" +
                       "Look around: Y again (or Esc) frees the mouse for the view,\n" +
                       "  then Y to take the controller back";
            }
            else text = "Choose a game:\n" +
                        "  Y = take the right controller, aim its ray at a marker,\n" +
                        "  G = choose it (any unfinished game, in any order)\n" +
                        "Shortcuts:  - or [ = watering    0 = dates    = or ] = birds";
            var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13 };
            var size = style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(Screen.width - size.x - 12f, 10f, size.x + 4f, size.y), text, style);
        }

        /// <summary>Go to the station of the given garden task (from the overview or from another station).</summary>
        static void GoTo<T>() where T : TaskBase
        {
            var flow = RoomFlow.Instance;
            var task = FindAnyObjectByType<T>();
            var station = task != null ? task.GetComponentInParent<TaskStation>() : null;
            Debug.Log($"[Garden test] Go to {typeof(T).Name}: flow={(flow != null)}, station={(station != null ? station.name : "none")}, " +
                      $"busy={(flow != null && flow.IsBusy)}, current={(flow != null && flow.CurrentStation != null ? flow.CurrentStation.name : "overview")}, " +
                      $"done={(station != null && station.IsDone)}, marker={(station != null && station.Marker != null ? station.Marker.State.ToString() : "none")}");
            if (flow == null || station == null) return;
            if (station.IsDone) { Debug.Log($"[Garden test] {station.name} is already done (F5 restarts the scene)."); return; }
            flow.GoToStation(station); // leaves the current station (its task is stopped) and goes there
        }
    }
}
#endif
