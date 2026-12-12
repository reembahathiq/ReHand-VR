using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Draws a world-space canvas (e.g. the RestScreen) on top of the scene, so pots, plants, the fence or
    /// the palm never hide part of it: every Image/Text/TextMeshPro under this object gets a copy of its
    /// material with the UI depth test set to "Always". Works on hidden panels too, and on TextMeshPro
    /// sub-meshes (fallback fonts) created later. Put it on the canvas object. Play mode only.
    /// </summary>
    [DisallowMultipleComponent]
    public class GardenUIOnTop : MonoBehaviour
    {
        const string ZTestProp = "unity_GUIZTestMode";
        readonly HashSet<Object> m_Done = new HashSet<Object>();
        readonly List<Material> m_Made = new List<Material>();

        void Start() => Apply();

        void LateUpdate()
        {
            // Text can create extra sub-meshes when it changes (e.g. a new message): check a few times a second.
            if (Time.frameCount % 10 == 0) Apply();
        }

        void OnDestroy()
        {
            foreach (var m in m_Made) if (m != null) Destroy(m);
        }

        void Apply()
        {
            foreach (var tmp in GetComponentsInChildren<TMP_Text>(true))
            {
                if (m_Done.Contains(tmp)) continue;
                m_Done.Add(tmp);
                var m = tmp.fontMaterial;                 // per-text instance (TMP creates and owns it)
                if (m != null) m.SetInt(ZTestProp, (int)CompareFunction.Always);
            }
            foreach (var sub in GetComponentsInChildren<TMP_SubMeshUI>(true))
            {
                if (sub.sharedMaterial == null || m_Made.Contains(sub.sharedMaterial)) continue;
                sub.sharedMaterial = OnTop(sub.sharedMaterial);
            }
            foreach (var g in GetComponentsInChildren<Graphic>(true))
            {
                if (g is TMP_Text || g is TMP_SubMeshUI || m_Done.Contains(g)) continue;
                m_Done.Add(g);
                g.material = OnTop(g.material);
            }
        }

        Material OnTop(Material source)
        {
            var m = new Material(source) { name = source.name + " (on top)", hideFlags = HideFlags.DontSave };
            m.SetInt(ZTestProp, (int)CompareFunction.Always);
            m_Made.Add(m);
            return m;
        }
    }
}
