#if UNITY_EDITOR
using System.Collections.Generic;
using ReHand.Tasks;
using ReHand.Tracking;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace ReHand.UI
{
    /// <summary>
    /// Laptop test keys, Unity Editor only (not compiled into the Quest build). Created automatically.
    /// F-keys are used because the XR Device Simulator uses letters, digits, Shift, Space, Tab and the mouse.
    ///   F1 choose LEFT hand      F2 choose RIGHT hand   (living room, hand question)
    ///   F3 skip the current calibration movement / finish the running task
    ///   F4 show / hide the session report panel
    ///   F5 restart the scene
    ///   F6 show / hide the therapist panel
    ///   F7 show / hide this key list
    ///   F8 Noor AI test panel (NoorCoachTestPanel)
    ///   F11 easy grab ON/OFF (default ON): grab task objects with the ray from far, and the grip key (G)
    ///      works as a toggle (press once = hold, press again = let go). OFF = the real rules of the headset.
    ///   F9 background sound ON/OFF (AmbientSoundscape)
    ///   M  easy laptop mode ON/OFF (EasyLaptopMode: the mouse moves the affected hand)
    /// </summary>
    public class EditorTestKeys : MonoBehaviour
    {
        static bool s_ShowHelp = true;
        static bool s_EasyGrab = true;

        // Original select mode of each interactor, to restore when easy grab is turned off.
        readonly Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType> m_Original =
            new Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType>();
        float m_NextApply;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoCreate()
        {
            if (FindAnyObjectByType<EditorTestKeys>() != null) return;
            var go = new GameObject("EditorTestKeys");
            DontDestroyOnLoad(go);
            go.AddComponent<EditorTestKeys>();
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.f1Key.wasPressedThisFrame) Calibration()?.ChooseLeftHand();
            if (kb.f2Key.wasPressedThisFrame) Calibration()?.ChooseRightHand();

            if (kb.f3Key.wasPressedThisFrame)
            {
                if (TaskBase.Current != null) TaskBase.Current.DebugSkip();
                else Calibration()?.DebugSkipMovement();
            }

            if (kb.f4Key.wasPressedThisFrame) ReportPanel.Toggle();

            if (kb.f5Key.wasPressedThisFrame)
            {
                // Works also for scenes that are not in Build Settings (sandboxes).
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    SceneManager.GetActiveScene().path, new LoadSceneParameters(LoadSceneMode.Single));
            }

            if (kb.f6Key.wasPressedThisFrame) TherapistPanel.Visible = !TherapistPanel.Visible;
            if (kb.f7Key.wasPressedThisFrame) s_ShowHelp = !s_ShowHelp;

            if (kb.f11Key.wasPressedThisFrame)
            {
                s_EasyGrab = !s_EasyGrab;
                m_NextApply = 0f;
                Debug.Log($"[ReHand] Easy grab (editor test) {(s_EasyGrab ? "ON" : "OFF")}");
            }

            if (kb.f9Key.wasPressedThisFrame) AmbientSoundscape.Muted = !AmbientSoundscape.Muted;

            // Re-applied regularly: every scene has a new XR rig.
            if (Time.unscaledTime >= m_NextApply)
            {
                m_NextApply = Time.unscaledTime + 0.5f;
                ApplyEasyGrab();
            }
        }

        void ApplyEasyGrab()
        {
            AffectedHandSelectFilter.EditorAllowFarGrab = s_EasyGrab;

            foreach (var interactor in FindObjectsByType<XRBaseInputInteractor>())
            {
                if (EasyLaptopMode.Controls(interactor)) continue; // the mouse-driven hand has its own click rules
                if (!m_Original.ContainsKey(interactor)) m_Original[interactor] = interactor.selectActionTrigger;
                var mode = s_EasyGrab ? XRBaseInputInteractor.InputTriggerType.Toggle : m_Original[interactor];
                if (interactor.selectActionTrigger != mode) interactor.selectActionTrigger = mode;
            }
        }

        static CalibrationManager Calibration() => FindAnyObjectByType<CalibrationManager>();

        void OnGUI()
        {
            if (!s_ShowHelp) return;
            const float w = 280f, h = 202f;
            GUI.Box(new Rect(Screen.width - w - 10f, Screen.height - h - 10f, w, h),
                "ReHand test keys (Editor only)\n" +
                "F1 / F2  left / right hand\n" +
                "F3  skip movement / task\n" +
                "F4  report panel\n" +
                "F5  restart scene\n" +
                "F6  therapist panel    F7 hide this\n" +
                "F8  Noor AI test panel\n" +
                $"F11 easy grab: {(s_EasyGrab ? "ON (ray + G toggle)" : "OFF (real rules)")}\n" +
                $"F9  background sound: {(AmbientSoundscape.Muted ? "OFF" : "ON")}\n" +
                $"M   easy laptop mode: {(EasyLaptopMode.Active ? "ON" : "OFF")}");
        }
    }
}
#endif
