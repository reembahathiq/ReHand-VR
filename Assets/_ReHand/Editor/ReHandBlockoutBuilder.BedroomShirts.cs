using System.Linq;
using ReHand.Tasks;
using ReHand.Tasks.Bedroom;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.EditorTools
{
    /// <summary>
    /// B3 step 3 – Hang the shirts: a low shirt stand beside the B3 chair, 3 shirts on hangers (grabbable,
    /// pivot = top of the hook), and a rail with a glowing slot that the task places in front of the open wardrobe.
    ///   ReHand > Bedroom > Add Hang-the-Shirts to B3 (03_Bedroom)   – for the existing scene (does not rebuild it)
    /// BuildB3 in ReHandBlockoutBuilder.cs calls BedroomAttachShirts too, so a rebuild keeps it.
    /// </summary>
    public static partial class ReHandBlockoutBuilder
    {
        const string BedroomScenePath = "Assets/_ReHand/Scenes/03_Bedroom.unity";

        [MenuItem("ReHand/Bedroom/Add Hang-the-Shirts to B3 (03_Bedroom)", priority = 9)]
        public static void BedroomAddShirtsToScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[ReHand Bedroom] Stop Play mode first.");
                return;
            }
            var scene = SceneManager.GetSceneByPath(BedroomScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(BedroomScenePath, OpenSceneMode.Additive);

            string log;
            var stationGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Station_B3");
            var task = stationGo != null ? stationGo.GetComponentInChildren<UnlockWardrobeTask>(true) : null;
            if (task == null) log = "Station_B3 / UnlockWardrobeTask NOT FOUND";
            else if (stationGo.GetComponentInChildren<HangShirtsStep>(true) != null) log = "B3 already has the shirts (unchanged)";
            else
            {
                BedroomAttachShirts(stationGo.transform, task);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                log = "B3: added HangShirtsStep (stand, 3 shirts, rail)";
            }
            if (openedHere && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            Debug.Log("[ReHand Bedroom] " + log);
            System.IO.Directory.CreateDirectory("Builds");
            System.IO.File.WriteAllText("Builds/bedroom_setup_status.txt", System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + log);
        }

        /// <summary>Makes the props under the B3 station root and links them to the wardrobe task.</summary>
        static HangShirtsStep BedroomAttachShirts(Transform root, UnlockWardrobeTask task)
        {
            var metal = Mat("BR_RailMetal", new Color(0.75f, 0.76f, 0.78f));
            var wood = Mat("BR_StandWood", new Color(0.55f, 0.4f, 0.28f));
            var hangerMat = Mat("BR_Hanger", new Color(0.82f, 0.84f, 0.86f));
            Material[] shirtMats =
            {
                Mat("BR_ShirtBlue", new Color(0.44f, 0.66f, 0.86f)),
                Mat("BR_ShirtOrange", new Color(0.91f, 0.64f, 0.42f)),
                Mat("BR_ShirtPurple", new Color(0.61f, 0.5f, 0.82f)),
            };

            // ----- Stand (moved to the unaffected side at runtime) -----
            var stand = new GameObject("ShirtStand").transform;
            stand.SetParent(root, false);
            stand.localPosition = new Vector3(-0.42f, 0f, 0.35f);
            const float barY = 1.0f, barLen = 0.42f;
            Box("PostL", stand, new Vector3(-barLen / 2f, barY / 2f, 0f), new Vector3(0.025f, barY, 0.025f), wood);
            Box("PostR", stand, new Vector3(barLen / 2f, barY / 2f, 0f), new Vector3(0.025f, barY, 0.025f), wood);
            Box("FootL", stand, new Vector3(-barLen / 2f, 0.01f, 0f), new Vector3(0.05f, 0.02f, 0.3f), wood);
            Box("FootR", stand, new Vector3(barLen / 2f, 0.01f, 0f), new Vector3(0.05f, 0.02f, 0.3f), wood);
            Box("Bar", stand, new Vector3(0f, barY, 0f), new Vector3(barLen + 0.03f, 0.02f, 0.02f), wood, collider: false);

            // ----- Shirts (pivot = top of the hook, hanging on the stand bar) -----
            var shirts = new XRGrabInteractable[3];
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject($"Shirt_{i + 1}");
                go.transform.SetParent(stand, false);
                go.transform.localPosition = new Vector3(-0.12f + 0.12f * i, barY + 0.012f, 0f);
                // Grab box over the hanger and the upper shirt.
                var col = go.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, -0.16f, 0f);
                col.size = new Vector3(0.3f, 0.32f, 0.06f);
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.25f;
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                var grab = go.AddComponent<XRGrabInteractable>();
                grab.useDynamicAttach = true;
                grab.throwOnDetach = false;

                Box("Hook", go.transform, new Vector3(0f, -0.018f, 0f), new Vector3(0.008f, 0.036f, 0.008f), hangerMat, collider: false);
                var arm = Box("HangerL", go.transform, new Vector3(-0.08f, -0.055f, 0f), new Vector3(0.17f, 0.01f, 0.01f), hangerMat, collider: false);
                arm.transform.localRotation = Quaternion.Euler(0f, 0f, 18f);
                var arm2 = Box("HangerR", go.transform, new Vector3(0.08f, -0.055f, 0f), new Vector3(0.17f, 0.01f, 0.01f), hangerMat, collider: false);
                arm2.transform.localRotation = Quaternion.Euler(0f, 0f, -18f);
                Box("Shoulders", go.transform, new Vector3(0f, -0.11f, 0f), new Vector3(0.34f, 0.07f, 0.024f), shirtMats[i], collider: false);
                Box("Body", go.transform, new Vector3(0f, -0.29f, 0f), new Vector3(0.24f, 0.32f, 0.024f), shirtMats[i], collider: false);
                shirts[i] = grab;
            }

            // ----- Rail (placed in front of the open wardrobe at runtime) -----
            var rail = new GameObject("ShirtRail").transform;
            rail.SetParent(root, false);
            rail.localPosition = new Vector3(0.15f, 1.3f, 0.45f);
            Box("RailBar", rail, Vector3.zero, new Vector3(0.6f, 0.02f, 0.02f), metal, collider: false);
            Box("BracketL", rail, new Vector3(-0.3f, 0.05f, 0f), new Vector3(0.015f, 0.1f, 0.015f), metal, collider: false);
            Box("BracketR", rail, new Vector3(0.3f, 0.05f, 0f), new Vector3(0.015f, 0.1f, 0.015f), metal, collider: false);
            var slot = Primitive("SlotMarker", PrimitiveType.Cube, rail, Vector3.zero, new Vector3(0.14f, 0.034f, 0.034f),
                TransparentMat("BR_RailSlotGlow", new Color(0.5f, 0.85f, 0.77f, 0.55f)));

            // ----- Step component, linked to the wardrobe task -----
            var step = task.gameObject.AddComponent<HangShirtsStep>();
            var so = new SerializedObject(step);
            RefList(so, "shirts", shirts.Cast<Object>().ToArray());
            Ref(so, "rail", rail);
            Ref(so, "slotMarker", slot.GetComponent<Renderer>());
            Ref(so, "stand", stand);
            so.ApplyModifiedPropertiesWithoutUndo();

            var tso = new SerializedObject(task);
            Ref(tso, "shirtsStep", step);
            tso.ApplyModifiedPropertiesWithoutUndo();
            BedroomRailInside(root, step);
            return step;
        }

        [MenuItem("ReHand/Bedroom/Put the Shirt Rail Inside the Wardrobe (B3)", priority = 10)]
        public static void BedroomRailInsideMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var scene = SceneManager.GetSceneByPath(BedroomScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(BedroomScenePath, OpenSceneMode.Additive);
            var stationGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Station_B3");
            var step = stationGo != null ? stationGo.GetComponentInChildren<HangShirtsStep>(true) : null;
            string log = step == null ? "B3 has no HangShirtsStep (run Add Hang-the-Shirts first)" : BedroomRailInside(stationGo.transform, step);
            if (step != null)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            if (openedHere && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            Debug.Log("[ReHand Bedroom] " + log);
            System.IO.File.WriteAllText("Builds/bedroom_setup_status.txt", System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + log);
        }

        /// <summary>
        /// Makes the wardrobe hollow (the blockout body is one solid box) and hangs the shirt rail inside it,
        /// behind the opening of the right (hinged) door. The rail spans the inside wall to wall; shirts hang in
        /// the open half. The task keeps only the rail height from the patient's level.
        /// </summary>
        static string BedroomRailInside(Transform root, HangShirtsStep step)
        {
            var body = FindDeep(root, "Wardrobe_Body");
            var hinge = FindDeep(root, "DoorHinge");
            if (body == null || hinge == null) return "Wardrobe_Body or DoorHinge NOT FOUND";

            // Wardrobe box in the station's local space.
            Vector3 c = root.InverseTransformPoint(body.position);
            Vector3 size = body.localScale;
            float xl = c.x - size.x / 2f, xr = c.x + size.x / 2f, zf = c.z - size.z / 2f, zb = c.z + size.z / 2f, h = c.y + size.y / 2f;
            var mat = body.GetComponent<Renderer>() != null ? body.GetComponent<Renderer>().sharedMaterial : Mat("BR_Wardrobe", new Color(0.82f, 0.72f, 0.6f));
            var inside = Mat("BR_WardrobeInside", new Color(0.6f, 0.5f, 0.4f));

            // Hollow shell (once).
            if (FindDeep(root, "Wardrobe_Shell") == null)
            {
                var r = body.GetComponent<Renderer>(); if (r != null) r.enabled = false;
                var col = body.GetComponent<Collider>(); if (col != null) col.enabled = false;
                var shell = new GameObject("Wardrobe_Shell").transform;
                shell.SetParent(root, false);
                const float t = 0.02f;
                Box("Back", shell, new Vector3(c.x, h / 2f, zb - t / 2f), new Vector3(size.x, h, t), inside);
                Box("SideL", shell, new Vector3(xl + t / 2f, h / 2f, c.z), new Vector3(t, h, size.z), mat);
                Box("SideR", shell, new Vector3(xr - t / 2f, h / 2f, c.z), new Vector3(t, h, size.z), mat);
                Box("Top", shell, new Vector3(c.x, h - t / 2f, c.z), new Vector3(size.x, t, size.z), mat);
                Box("Bottom", shell, new Vector3(c.x, t / 2f, c.z), new Vector3(size.x, t, size.z), inside);
            }

            // Opening of the hinged (right) door: between the middle and the hinge side.
            float hingeX = root.InverseTransformPoint(hinge.position).x;
            float midX = c.x;
            float openCentre = (midX + hingeX) / 2f;
            float openHalf = Mathf.Abs(hingeX - midX) / 2f;

            var anchor = FindDeep(root, "ShirtRailAnchor");
            if (anchor == null)
            {
                anchor = new GameObject("ShirtRailAnchor").transform;
                anchor.SetParent(root, false);
            }
            const float inset = 0.06f; // rail this far behind the front of the wardrobe
            anchor.localPosition = new Vector3(openCentre, 1.4f, zf + inset);
            anchor.localRotation = Quaternion.identity;

            // Rail visual: wall to wall inside, origin at the opening centre.
            var rail = new SerializedObject(step).FindProperty("rail").objectReferenceValue as Transform;
            if (rail != null)
            {
                rail.localPosition = anchor.localPosition;
                rail.localRotation = Quaternion.identity;
                float innerW = size.x - 0.04f;
                float offset = c.x - openCentre;
                var bar = FindDeep(rail, "RailBar");
                if (bar != null) { bar.localPosition = new Vector3(offset, 0f, 0f); bar.localScale = new Vector3(innerW, 0.02f, 0.02f); }
                var bl = FindDeep(rail, "BracketL");
                if (bl != null) { bl.localPosition = new Vector3(offset - innerW / 2f + 0.01f, 0f, 0f); bl.localScale = new Vector3(0.02f, 0.05f, 0.05f); }
                var br = FindDeep(rail, "BracketR");
                if (br != null) { br.localPosition = new Vector3(offset + innerW / 2f - 0.01f, 0f, 0f); br.localScale = new Vector3(0.02f, 0.05f, 0.05f); }
            }

            var so = new SerializedObject(step);
            Ref(so, "insideAnchor", anchor);
            var half = so.FindProperty("railHalfLength"); if (half != null) half.floatValue = Mathf.Max(0.12f, openHalf - 0.03f);
            var gap = so.FindProperty("slotSpacing"); if (gap != null) gap.floatValue = Mathf.Min(0.11f, (openHalf * 2f - 0.06f) / 3f);
            so.ApplyModifiedPropertiesWithoutUndo();
            return $"Rail inside the wardrobe: depth {zf + inset:0.00} m, opening centre x {openCentre:0.00}, half length {Mathf.Max(0.12f, openHalf - 0.03f):0.00} m";
        }
    }
}
