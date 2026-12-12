using System.Collections.Generic;
using ReHand.Core;
using ReHand.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace ReHand.Tracking
{
    /// <summary>
    /// A light buzz on the affected hand's controller (SendHapticImpulse amplitude 0.3, 0.1 s) when a task
    /// succeeds and when an object is set on its target marker (PlacementTarget.Placed).
    /// With hand tracking (no controller) nothing happens. Created automatically; nothing to wire.
    /// </summary>
    public class ControllerHaptics : MonoBehaviour
    {
        const float Amplitude = 0.3f, Duration = 0.1f;

        readonly HashSet<PlacementTarget> m_Watched = new HashSet<PlacementTarget>();
        float m_NextScan;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindAnyObjectByType<ControllerHaptics>() != null) return;
            var go = new GameObject("ControllerHaptics") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<ControllerHaptics>();
        }

        void OnEnable()
        {
            TaskBase.TaskEvent += OnTask;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDisable()
        {
            TaskBase.TaskEvent -= OnTask;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            m_Watched.Clear();
            m_NextScan = 0f;
        }

        void Update()
        {
            // Markers can be created by a task at runtime: look for new ones now and then.
            if (Time.unscaledTime < m_NextScan) return;
            m_NextScan = Time.unscaledTime + 2f;
            m_Watched.RemoveWhere(t => t == null);
            foreach (var t in FindObjectsByType<PlacementTarget>())
                if (m_Watched.Add(t)) t.Placed += OnPlaced;
        }

        void OnTask(TaskBase task, string eventName, string detail)
        {
            if (eventName == "task_succeeded") Buzz();
        }

        void OnPlaced(PlacementTarget target, Rigidbody body) => Buzz();

        public static void Buzz()
        {
            var node = PatientProfile.Current.affectedHandIsRight ? XRNode.RightHand : XRNode.LeftHand;
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                device.SendHapticImpulse(0, Amplitude, Duration);
        }
    }
}
