using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Garden scene only. Every game marker the patient can still choose looks like the dates marker:
    /// its yellow glow (the marker's "RecommendedGlow" child) is on and softly pulses.
    /// StationMarker itself is not changed (shared file): this only switches the glow child on after it.
    /// Done markers keep their check mark and no glow. Created automatically; nothing to wire.
    /// </summary>
    [DefaultExecutionOrder(1000)]   // after RoomFlow / StationMarker set the state
    public class GardenMarkersGlow : MonoBehaviour
    {
        const string SceneName = "02_Garden";
        const string GlowName = "RecommendedGlow";

        [Tooltip("How much the glow grows and shrinks (0.1 = ±10%).")]
        [SerializeField] float pulse = 0.12f;
        [Tooltip("Pulses per second.")]
        [SerializeField] float speed = 1.2f;

        readonly Dictionary<Transform, Vector3> m_BaseScale = new Dictionary<Transform, Vector3>();
        StationMarker[] m_Markers;
        float m_NextFind;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var go = new GameObject("[Garden] Markers Glow") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<GardenMarkersGlow>();
        }

        void LateUpdate()
        {
            if (SceneManager.GetActiveScene().name != SceneName) { m_Markers = null; m_BaseScale.Clear(); return; }
            if (m_Markers == null || Time.time >= m_NextFind)
            {
                m_Markers = FindObjectsByType<StationMarker>(FindObjectsSortMode.None);
                m_NextFind = Time.time + 2f;
            }

            float k = 1f + pulse * Mathf.Sin(Time.time * speed * Mathf.PI * 2f);
            foreach (var m in m_Markers)
            {
                if (m == null) continue;
                var glow = m.transform.Find(GlowName);
                if (glow == null) continue;
                if (!m_BaseScale.TryGetValue(glow, out var baseScale))
                    m_BaseScale[glow] = baseScale = glow.localScale;

                bool choosable = m.State == StationMarker.MarkerState.Available ||
                                 m.State == StationMarker.MarkerState.Recommended;
                if (glow.gameObject.activeSelf != choosable) glow.gameObject.SetActive(choosable);
                if (choosable) glow.localScale = baseScale * k;
            }
        }
    }
}
