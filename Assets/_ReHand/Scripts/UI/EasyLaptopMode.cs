#if UNITY_EDITOR
using System.Collections.Generic;
using ReHand.Core;
using ReHand.Tasks;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
#pragma warning disable CS0618 // the project uses the classic XR Device Simulator
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace ReHand.UI
{
    /// <summary>
    /// EDITOR ONLY. "Easy laptop mode": test every task with only a mouse, no simulator key combos.
    ///   Mouse              the affected hand follows the cursor (its ray points where the cursor is)
    ///   Wheel              hand closer / farther
    ///   Left click         grab / let go (click once = hold, click again = let go);
    ///                      the hand also grabs by itself when it touches an object.
    ///                      On a station marker or a UI button a click selects / presses it.
    ///   Q / E              tilt the wrist (pour)      Z / C   turn the palm up / down      X  reset wrist
    ///   Right mouse drag   turn the head (look around)
    ///   M                  switch between easy mode and the normal XR Device Simulator
    /// Works only when an XR Device Simulator is in the scene (no headset). While it is on, the simulator
    /// is paused and this script moves the camera and the affected controller directly.
    /// Created automatically; nothing to wire. Not compiled into the Quest build.
    /// </summary>
    [DefaultExecutionOrder(-300)] // before the interactors read their input this frame
    public class EasyLaptopMode : MonoBehaviour
    {
        const string PrefKey = "ReHand.EasyLaptopMode";
        const float MinDepth = 0.15f, MaxDepth = 0.95f, StartDepth = 0.45f;
        const float AutoGrabRadius = 0.06f, AutoGrabRearm = 0.12f;
        const float WristSpeed = 90f, LookSpeed = 0.15f;

        /// <summary>True while easy mode is driving the rig this frame.</summary>
        public static bool Active { get; private set; }

        static bool Wanted
        {
            get => UnityEditor.EditorPrefs.GetBool(PrefKey, true);
            set => UnityEditor.EditorPrefs.SetBool(PrefKey, value);
        }

        XRDeviceSimulator m_Sim;
        XROrigin m_Origin;
        Transform m_Cam;
        Transform m_Hand;
        HandSide m_Side;
        readonly List<Behaviour> m_Disabled = new List<Behaviour>();
        readonly List<XRBaseInputInteractor> m_Interactors = new List<XRBaseInputInteractor>();
        readonly Dictionary<XRInputButtonReader, XRInputButtonReader.InputSourceMode> m_Modes =
            new Dictionary<XRInputButtonReader, XRInputButtonReader.InputSourceMode>();
        readonly Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType> m_Triggers =
            new Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType>();

        float m_Depth = StartDepth, m_Yaw, m_Pitch, m_Tilt, m_Roll;
        bool m_Holding, m_Pulse, m_AutoArmed = true;
        Vector3 m_ReleasePoint;

        static readonly HashSet<XRBaseInputInteractor> s_Controlled = new HashSet<XRBaseInputInteractor>();

        /// <summary>EditorTestKeys asks this so it leaves our interactors' select mode alone.</summary>
        public static bool Controls(XRBaseInputInteractor interactor) => Active && s_Controlled.Contains(interactor);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindAnyObjectByType<EasyLaptopMode>() != null) return;
            var go = new GameObject("[Editor] Easy Laptop Mode") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<EasyLaptopMode>();
        }

        void OnEnable() => SceneManager.activeSceneChanged += OnSceneChanged;

        void OnDisable()
        {
            SceneManager.activeSceneChanged -= OnSceneChanged;
            Deactivate();
        }

        void OnSceneChanged(Scene a, Scene b)
        {
            // The old rig is gone: forget it (nothing to restore), the new one is taken over next frame.
            m_Disabled.Clear(); m_Interactors.Clear(); m_Modes.Clear(); m_Triggers.Clear(); s_Controlled.Clear();
            m_Hand = null; m_Cam = null; m_Origin = null; m_Sim = null;
            m_Holding = false; Active = false;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.mKey.wasPressedThisFrame)
            {
                Wanted = !Wanted;
                Debug.Log($"[ReHand] Easy laptop mode {(Wanted ? "ON" : "OFF (XR Device Simulator)")}");
            }

            if (m_Sim == null) m_Sim = FindAnyObjectByType<XRDeviceSimulator>(FindObjectsInactive.Include);
            if (!Wanted || m_Sim == null) { Deactivate(); return; }

            // (Re)take the rig: new scene, or the trained hand was changed (F1 / F2, living room).
            if (Active && (m_Hand == null || m_Side != PatientProfile.Current.affectedSide)) Deactivate();
            if (!Active && !Activate()) return;

            DriveHead();
            DriveHand(kb);
            DriveButtons();
        }

        // ---------- Take over / give back ----------

        bool Activate()
        {
            m_Origin = FindAnyObjectByType<XROrigin>();
            if (m_Origin == null || m_Origin.Camera == null) return false;
            m_Side = PatientProfile.Current.affectedSide;
            var modality = FindAnyObjectByType<XRInputModalityManager>();
            GameObject ctrl = modality != null
                ? (m_Side == HandSide.Right ? modality.rightController : modality.leftController)
                : null;
            if (ctrl == null) return false;

            m_Cam = m_Origin.Camera.transform;
            m_Hand = ctrl.transform;
            m_Sim.enabled = false;                       // keeps its devices, stops reading mouse / keys
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            DisablePoseDriver(m_Cam);
            DisablePoseDriver(m_Hand);

            var e = m_Cam.localEulerAngles;
            m_Yaw = e.y;
            m_Pitch = Mathf.DeltaAngle(0f, e.x);

            ctrl.GetComponentsInChildren(true, m_Interactors);
            foreach (var i in m_Interactors)
            {
                s_Controlled.Add(i);
                m_Triggers[i] = i.selectActionTrigger;
                i.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
                TakeOver(i.selectInput);
                TakeOver(i.activateInput);
                if (i is NearFarInteractor nf) TakeOver(nf.uiPressInput);
                else if (i is XRRayInteractor ray) TakeOver(ray.uiPressInput);
            }
            m_Holding = false;
            m_AutoArmed = true;
            Active = true;
            return true;
        }

        void Deactivate()
        {
            if (!Active) return;
            Active = false;
            foreach (var b in m_Disabled) if (b != null) b.enabled = true;
            foreach (var kv in m_Modes) kv.Key.inputSourceMode = kv.Value;
            foreach (var kv in m_Triggers) if (kv.Key != null) kv.Key.selectActionTrigger = kv.Value;
            m_Disabled.Clear(); m_Interactors.Clear(); m_Modes.Clear(); m_Triggers.Clear(); s_Controlled.Clear();
            if (m_Sim != null) m_Sim.enabled = true;
            m_Holding = false;
        }

        void DisablePoseDriver(Transform t)
        {
            foreach (var d in t.GetComponents<TrackedPoseDriver>())
                if (d.enabled) { d.enabled = false; m_Disabled.Add(d); }
        }

        void TakeOver(XRInputButtonReader reader)
        {
            if (reader == null || m_Modes.ContainsKey(reader)) return;
            m_Modes[reader] = reader.inputSourceMode;
            reader.inputSourceMode = XRInputButtonReader.InputSourceMode.ManualValue;
        }

        // ---------- Head ----------

        void DriveHead()
        {
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue();
                m_Yaw += d.x * LookSpeed;
                m_Pitch = Mathf.Clamp(m_Pitch - d.y * LookSpeed, -80f, 80f);
            }
            m_Cam.localRotation = Quaternion.Euler(m_Pitch, m_Yaw, 0f);
            // XR Device Simulator heads start at the floor: keep a seated eye height.
            RoomFlow.EnsureSeatedHeadHeight(m_Origin);
        }

        // ---------- Hand ----------

        void DriveHand(Keyboard kb)
        {
            var mouse = Mouse.current;
            var cam = m_Origin.Camera;
            if (mouse == null || cam == null) return;

            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f) m_Depth = Mathf.Clamp(m_Depth + Mathf.Sign(scroll) * 0.025f, MinDepth, MaxDepth);

            if (kb != null)
            {
                float dt = Time.unscaledDeltaTime * WristSpeed;
                if (kb.qKey.isPressed) m_Tilt -= dt;
                if (kb.eKey.isPressed) m_Tilt += dt;
                if (kb.zKey.isPressed) m_Roll += dt;
                if (kb.cKey.isPressed) m_Roll -= dt;
                if (kb.xKey.wasPressedThisFrame) m_Tilt = m_Roll = 0f;
                m_Tilt = Mathf.Clamp(m_Tilt, -80f, 80f);
                m_Roll = Mathf.Clamp(m_Roll, -120f, 120f);
            }

            // The hand sits on the camera ray through the cursor, so its own ray points at what the cursor is on.
            Ray r = cam.ScreenPointToRay(mouse.position.ReadValue());
            Vector3 pos = r.GetPoint(m_Depth);
            Quaternion aim = Quaternion.LookRotation(r.direction, m_Cam.up);
            // Roll sign mirrored for the left hand, so Z is always "palm up".
            float roll = m_Side == HandSide.Right ? m_Roll : -m_Roll;
            m_Hand.SetPositionAndRotation(pos, aim * Quaternion.Euler(m_Tilt, 0f, roll));
        }

        // ---------- Buttons ----------

        void DriveButtons()
        {
            var mouse = Mouse.current;
            bool click = mouse != null && mouse.leftButton.wasPressedThisFrame && !mouse.rightButton.isPressed;
            Vector3 hand = m_Hand.position;

            if (click)
            {
                if (m_Holding) Release(hand);
                else if (HoveredGrabbable() != null) m_Holding = true;
                else m_Pulse = true; // marker / UI button / nothing: a short press
            }
            else if (!m_Holding)
            {
                // Auto grab: the hand touches something it can hold.
                if (!m_AutoArmed && Vector3.Distance(hand, m_ReleasePoint) > AutoGrabRearm) m_AutoArmed = true;
                if (m_AutoArmed && TouchingGrabbable(hand)) m_Holding = true;
            }

            // A held object may be taken away by the task (reset after a failed attempt).
            if (m_Holding && !AnySelection() && Time.frameCount % 10 == 0 && !TouchingGrabbable(hand)) m_Holding = false;

            bool press = m_Pulse;
            m_Pulse = false;
            foreach (var i in m_Interactors)
            {
                if (i == null) continue;
                i.selectInput.QueueManualState(m_Holding || press, m_Holding || press ? 1f : 0f);
                i.activateInput.QueueManualState(press, press ? 1f : 0f);
                if (i is NearFarInteractor nf) nf.uiPressInput.QueueManualState(press, press ? 1f : 0f);
                else if (i is XRRayInteractor ray) ray.uiPressInput.QueueManualState(press, press ? 1f : 0f);
            }
        }

        void Release(Vector3 hand)
        {
            m_Holding = false;
            m_AutoArmed = false;           // don't grab the same thing again at once
            m_ReleasePoint = hand;
        }

        bool AnySelection()
        {
            foreach (var i in m_Interactors) if (i != null && i.hasSelection) return true;
            return false;
        }

        /// <summary>Something the hand (or its ray) is on that can be held: anything but a station marker.</summary>
        Object HoveredGrabbable()
        {
            foreach (var i in m_Interactors)
            {
                if (i == null) continue;
                foreach (var h in i.interactablesHovered)
                {
                    if (!(h is XRBaseInteractable b) || b.GetComponentInParent<StationMarker>() != null) continue;
                    return b;
                }
            }
            return null;
        }

        static readonly Collider[] s_Hits = new Collider[16];

        static bool TouchingGrabbable(Vector3 hand)
        {
            int n = Physics.OverlapSphereNonAlloc(hand, AutoGrabRadius, s_Hits, ~0, QueryTriggerInteraction.Collide);
            for (int k = 0; k < n; k++)
            {
                var b = s_Hits[k].GetComponentInParent<XRBaseInteractable>();
                if (b == null || !b.isActiveAndEnabled || b.GetComponentInParent<StationMarker>() != null) continue;
                if (b is XRGrabInteractable || b is XRSimpleInteractable) return true;
            }
            return false;
        }

        // ---------- Key list ----------

        void OnGUI()
        {
            if (m_Sim == null) return;
            string text = Active
                ? "EASY LAPTOP MODE   (M = normal simulator)\n" +
                  "Mouse = hand     Wheel = closer / farther\n" +
                  "Left click = grab / let go  (grabs by itself on touch)\n" +
                  "            on a marker or button = choose / press\n" +
                  "Q / E = tilt wrist     Z / C = palm up / down     X = reset\n" +
                  "Right drag = look around" +
                  (m_Holding ? "\nHOLDING" : "")
                : "M = easy laptop mode (mouse moves the hand)";
            var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13 };
            var size = style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(10f, Screen.height - size.y - 10f, size.x + 4f, size.y), text, style);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Active = false;
            s_Controlled.Clear();
        }
    }
}
#pragma warning restore CS0618
#endif
