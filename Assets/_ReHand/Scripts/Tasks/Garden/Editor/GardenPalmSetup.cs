using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReHand.Tasks.Garden.EditorTools
{
    /// <summary>
    /// Menu ReHand > Garden > Realistic Palms: replaces the blockout palms of 02_Garden
    /// (cylinder trunk + box leaves) with ProceduralPalm. The old objects are only HIDDEN (SetActive false),
    /// never deleted: ReHand > Garden > Restore Blockout Palms brings them back. Undo (Cmd+Z) works too.
    /// Affects the open garden scene only; save it afterwards (Cmd+S).
    /// </summary>
    public static class GardenPalmSetup
    {
        const string SceneName = "02_Garden";
        const string TrunkMat = "Assets/_ReHand/Art/Blockout/G_Trunk.mat";
        const string LeafMat = "Assets/_ReHand/Art/Blockout/G_Leaf.mat";
        const string NewName = "RealisticPalm";

        [MenuItem("ReHand/Garden/Realistic Palms")]
        static void MakeRealistic()
        {
            if (!CheckScene(out var scene)) return;
            var trunkTemplate = AssetDatabase.LoadAssetAtPath<Material>(TrunkMat);
            var leafTemplate = AssetDatabase.LoadAssetAtPath<Material>(LeafMat);

            Undo.SetCurrentGroupName("Realistic Palms");
            int group = Undo.GetCurrentGroup();
            int made = 0, seed = 1;

            foreach (var t in AllTransforms(scene))
            {
                // Palms made before: refresh them with the current detail settings (shape and seed are kept).
                var existing = t.GetComponent<ProceduralPalm>();
                if (existing != null)
                {
                    bool rig = t.parent != null && t.parent.name == "PalmRig";
                    Refresh(existing, trunkTemplate, leafTemplate, rig);
                    made++;
                    continue;
                }

                // Decoration palms: "PalmTrunk" cylinder (centre at half height) + sibling "Crown" at the top.
                if (t.name == "PalmTrunk" && t.gameObject.activeSelf)
                {
                    float height = t.lossyScale.y * 2f;
                    Vector3 foot = t.position - Vector3.up * (height / 2f);
                    var palm = Create(t.parent, foot, Quaternion.identity);
                    var rng = new System.Random(seed);
                    Configure(palm, trunkTemplate, leafTemplate, seed++,
                        height: height, baseR: 0.2f, topR: 0.14f, lean: 0.15f + 0.25f * (float)rng.NextDouble(),
                        fronds: 22, frondLength: 2.2f * Mathf.Clamp(height / 4.5f, 0.8f, 1.25f),
                        lowest: -5f, dead: 3, dates: 3, rig: false);
                    Hide(t.gameObject);
                    var crown = NearestSibling(t, "Crown", t.position + Vector3.up * (height / 2f));
                    if (crown != null) Hide(crown.gameObject);
                    made++;
                }

                // G2 palm rig: "Trunk" (long cylinder, top at the crown) + "Crown" are children of PalmRig.
                // The new palm is a child of PalmRig too, so it still moves with the task layout.
                if (t.name == "PalmRig")
                {
                    var trunk = t.Find("Trunk");
                    var crown = t.Find("Crown");
                    if (trunk == null || !trunk.gameObject.activeSelf) continue;
                    float height = trunk.localScale.y * 2f;
                    Vector3 footLocal = trunk.localPosition - Vector3.up * (height / 2f);
                    var palm = Create(t, t.TransformPoint(footLocal), t.rotation);
                    Configure(palm, trunkTemplate, leafTemplate, seed++,
                        height: height, baseR: 0.17f, topR: 0.12f, lean: 0f,
                        fronds: 16, frondLength: 1.3f, lowest: 25f, dead: 1, dates: 0, rig: true);
                    Hide(trunk.gameObject);
                    if (crown != null) Hide(crown.gameObject);
                    made++;
                }
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log(made > 0
                ? $"[Garden] {made} palms made or refreshed. Save the scene (Cmd+S). Undo: Cmd+Z or ReHand > Garden > Restore Blockout Palms."
                : "[Garden] No palms found.");
        }

        [MenuItem("ReHand/Garden/Restore Blockout Palms")]
        static void Restore()
        {
            if (!CheckScene(out var scene)) return;
            Undo.SetCurrentGroupName("Restore Blockout Palms");
            int group = Undo.GetCurrentGroup();

            foreach (var t in AllTransforms(scene))
            {
                if (t == null) continue;
                var palm = t.GetComponent<ProceduralPalm>();
                if (palm != null)
                {
                    // Disable first so the palm removes its generated (unsaved) mesh object itself.
                    Undo.RecordObject(palm, "Remove palm");
                    palm.enabled = false;
                    Undo.DestroyObjectImmediate(t.gameObject);
                    continue;
                }
                bool blockout = t.name == "PalmTrunk"
                                || (t.name == "Crown" && t.parent != null && (t.parent.name == "Decor" || t.parent.name == "PalmRig"))
                                || (t.name == "Trunk" && t.parent != null && t.parent.name == "PalmRig");
                if (blockout && !t.gameObject.activeSelf)
                {
                    Undo.RecordObject(t.gameObject, "Show palm");
                    t.gameObject.SetActive(true);
                }
            }

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[Garden] Blockout palms restored. Save the scene (Cmd+S).");
        }

        // ---------- Helpers ----------

        static bool CheckScene(out Scene scene)
        {
            scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("ReHand", "Stop Play mode first.", "OK");
                return false;
            }
            if (scene.name != SceneName)
            {
                EditorUtility.DisplayDialog("ReHand", $"Open the {SceneName} scene first.", "OK");
                return false;
            }
            return true;
        }

        /// <summary>Snapshot of every transform in the scene (inactive ones too).</summary>
        static List<Transform> AllTransforms(Scene scene)
        {
            var list = new List<Transform>();
            foreach (var root in scene.GetRootGameObjects())
                list.AddRange(root.GetComponentsInChildren<Transform>(true));
            return list;
        }

        static ProceduralPalm Create(Transform parent, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject(NewName);
            Undo.RegisterCreatedObjectUndo(go, "Create palm");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            return Undo.AddComponent<ProceduralPalm>(go);
        }

        static void Configure(ProceduralPalm palm, Material trunkTemplate, Material leafTemplate, int seed,
            float height, float baseR, float topR, float lean, int fronds, float frondLength, float lowest, int dead, int dates, bool rig)
        {
            var so = new SerializedObject(palm);
            so.FindProperty("trunkHeight").floatValue = height;
            so.FindProperty("baseRadius").floatValue = baseR;
            so.FindProperty("topRadius").floatValue = topR;
            so.FindProperty("lean").floatValue = lean;
            so.FindProperty("frondCount").intValue = fronds;
            so.FindProperty("frondLength").floatValue = frondLength;
            so.FindProperty("lowestFrondAngle").floatValue = lowest;
            so.FindProperty("deadFronds").intValue = dead;
            so.FindProperty("dateClusters").intValue = dates;
            so.FindProperty("seed").intValue = seed;
            so.FindProperty("trunkTemplate").objectReferenceValue = trunkTemplate;
            so.FindProperty("leafTemplate").objectReferenceValue = leafTemplate;
            so.ApplyModifiedProperties();
            Refresh(palm, trunkTemplate, leafTemplate, rig);
        }

        /// <summary>Detail settings. The G2 task palm: no basin, offshoots or sway (it moves with the task).</summary>
        static void Refresh(ProceduralPalm palm, Material trunkTemplate, Material leafTemplate, bool rig)
        {
            var so = new SerializedObject(palm);
            so.FindProperty("frondCount").intValue = rig ? 16 : 22;
            so.FindProperty("leafBaseStubs").boolValue = true;
            so.FindProperty("crownFibre").boolValue = true;
            so.FindProperty("soilBasin").boolValue = !rig;
            so.FindProperty("offshoots").intValue = rig ? 0 : 1;
            so.FindProperty("swayDegrees").floatValue = rig ? 0f : 1f;
            so.FindProperty("trunkTemplate").objectReferenceValue = trunkTemplate;
            so.FindProperty("leafTemplate").objectReferenceValue = leafTemplate;
            so.ApplyModifiedProperties();
        }

        static void Hide(GameObject go)
        {
            Undo.RecordObject(go, "Hide blockout palm");
            go.SetActive(false);
        }

        static Transform NearestSibling(Transform t, string name, Vector3 near)
        {
            if (t.parent == null) return null;
            Transform best = null;
            float bestD = 0.5f; // the crown sits exactly on the trunk top
            foreach (Transform s in t.parent)
            {
                if (s.name != name || !s.gameObject.activeSelf) continue;
                float d = Vector3.Distance(s.position, near);
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }
    }
}
