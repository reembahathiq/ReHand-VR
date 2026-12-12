using System.Collections.Generic;
using System.IO;
using System.Linq;
using ReHand.Core;
using ReHand.Tasks;
using ReHand.Tasks.Bedroom;
using ReHand.Tasks.Garden;
using ReHand.Tasks.Kitchen;
using ReHand.Tracking;
using ReHand.UI;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace ReHand.EditorTools
{
    /// <summary>
    /// Menu ReHand > Build ... Blockout.
    /// Builds a room scene from primitives with the standard dimensions in CLAUDE.md
    /// (room 5 × 4 m, 2.8 m high, seated eye 1.2 m, table 0.75 m high, near edge 0.45 m in front of the seat),
    /// adds the XR rig and all framework components already wired, and saves it in Assets/_ReHand/Scenes.
    /// Rebuilding OVERWRITES the scene (asks first). Hand-made changes to that scene are lost.
    /// </summary>
    public static partial class ReHandBlockoutBuilder
    {
        // ---------- Standard dimensions (CLAUDE.md, metres) ----------
        const float RoomWidth = 5f;      // X
        const float RoomDepth = 4f;      // Z
        const float RoomHeight = 2.8f;
        const float EyeHeight = 1.2f;    // seated patient's eyes
        const float TableHeight = 0.75f;
        const float TableGap = 0.45f;    // seat point → near edge of the table
        const float WallThickness = 0.1f;

        const string ScenesFolder = "Assets/_ReHand/Scenes";
        const string MaterialsFolder = "Assets/_ReHand/Art/Blockout";
        const string SettingsFolder = "Assets/_ReHand/Settings";
        const string SettingsPath = SettingsFolder + "/TherapistSettings.asset";

        // =====================================================================
        // Menu
        // =====================================================================

        [MenuItem("ReHand/Build Living Room Blockout", priority = 1)]
        public static void BuildLivingRoom() => Build("00_LivingRoom", BuildLivingRoomContent, defaultShell: false);

        [MenuItem("ReHand/Build Kitchen Blockout", priority = 2)]
        public static void BuildKitchen() => Build("01_Kitchen", BuildKitchenContent, defaultShell: false);

        [MenuItem("ReHand/Build Garden Blockout", priority = 3)]
        public static void BuildGarden() => Build("02_Garden", BuildGardenContent, defaultShell: false);

        [MenuItem("ReHand/Build Bedroom Blockout", priority = 4)]
        public static void BuildBedroom() => Build("03_Bedroom", BuildBedroomContent, defaultShell: false);

        [MenuItem("ReHand/Build Results Scene", priority = 5)]
        public static void BuildResults() => Build("04_Results", BuildResultsContent);

        [MenuItem("ReHand/Build Angle Test Sandbox (Quest)", priority = 30)]        public static void BuildAngleTest() => Build("_Sandbox_AngleTest", BuildAngleTestContent, addToBuild: false);

        // =====================================================================
        // Shared build pipeline
        // =====================================================================

        /// <summary>Everything a room builder needs.</summary>
        class Ctx
        {
            public Transform root;
            public XROrigin origin;
            public HandSource hands;
            public ScreenFader fader;
            public TherapistSettings settings;
        }

        /// <param name="defaultShell">false = the content builds its own lighting and room shell (living room).</param>
        static void Build(string sceneName, System.Action<Ctx> content, bool defaultShell = true, bool addToBuild = true)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("ReHand", "Stop Play Mode first.", "OK");
                return;
            }

            string path = $"{ScenesFolder}/{sceneName}.unity";
            if (File.Exists(path) &&
                !EditorUtility.DisplayDialog("ReHand", $"{path} exists.\nRebuild and OVERWRITE it?", "Overwrite", "Cancel"))
                return;

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            if (!ArabicFontSetup.IsArabicFallbackReady())
                Debug.LogWarning("[ReHand] No Arabic font in TMP fallbacks yet: Arabic will show as boxes. Run ReHand > Setup Arabic Font.");

            EnsureFolder(ScenesFolder);
            EnsureFolder(MaterialsFolder);
            EnsureFolder(SettingsFolder);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            s_ChairMat = null; // a room may set its own chair material (kitchen: walnut)
            var ctx = new Ctx { settings = GetOrCreateSettings() };
            ctx.root = new GameObject("Room").transform;
            if (defaultShell)
            {
                CreateLighting();
                CreateRoomShell(ctx.root);
            }

            content(ctx);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
            if (addToBuild) AddToBuildScenes(path);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ReHand] Built {path}");
        }

        // =====================================================================
        // 00 Living room (calibration)
        // =====================================================================

        const string KenneyFolder = "Assets/ThirdParty/kenney_furniture-kit/Models/FBX format";

        static void BuildLivingRoomContent(Ctx ctx)
        {
            CreateLivingRoomLighting();
            var wallMat = Mat("LR_Wall", new Color(0.91f, 0.84f, 0.72f));
            CreateLivingRoomShell(ctx.root, wallMat);

            // Patient seat: floor point under the eyes, facing north (+Z) toward the TV.
            // The rig starts here (CalibrationManager places it again after the first tracked frame).
            var seatPoint = CreatePoint("SeatPoint", null, Vector3.zero, 0f);
            CreateRig(ctx, seatPoint);

            // ---------- Furniture (Kenney Furniture Kit, CC0) ----------
            var furniture = new GameObject("Furniture").transform;
            var wood = Mat("LR_Wood", new Color(0.62f, 0.43f, 0.27f));
            var woodMap = Map(("wood", wood));
            var sofaMap = Map(("carpet", Mat("LR_SofaFabric", new Color(0.30f, 0.46f, 0.50f))), ("wood", wood));
            var chairMap = Map(("carpet", Mat("LR_ChairFabric", new Color(0.80f, 0.60f, 0.33f))), ("wood", wood));
            var rugMap = Map(("carpet", Mat("LR_Rug", new Color(0.76f, 0.50f, 0.38f))),
                             ("carpetdarker", Mat("LR_RugDark", new Color(0.58f, 0.34f, 0.26f))));
            var lampMap = Map(("lamp", EmissiveMat("LR_LampShade", new Color(1f, 0.9f, 0.72f), 1.2f)));

            // Patient's armchair (backrest behind the seat point) and the rug.
            Kenney("loungeChair", furniture, new Vector3(0f, 0f, -0.3f), 0f, Fit.Width, 0.95f, chairMap);
            Kenney("rugRounded", furniture, new Vector3(-0.45f, 0.002f, 0.35f), 0f, Fit.Width, 2.6f, rugMap);

            // Sofa under the window (west wall) facing east, coffee table in front of it.
            Kenney("loungeSofa", furniture, new Vector3(-2.02f, 0f, 0.3f), 90f, Fit.Width, 2.0f, sofaMap);
            Kenney("tableCoffee", furniture, new Vector3(-1.12f, 0f, 0.3f), 90f, Fit.Width, 1.0f, woodMap);

            // TV wall (north): cabinet against the wall, TV on top, screen centre ≈ eye height.
            var cabinet = Kenney("cabinetTelevision", furniture, Vector3.zero, 180f, Fit.Height, 0.7f, woodMap);
            var cb = WorldBounds(cabinet);
            float cabZ = RoomDepth / 2f - 0.03f - cb.extents.z;
            cabinet.transform.position = new Vector3(0f, 0f, cabZ);
            cb = WorldBounds(cabinet);
            var tv = Kenney("televisionModern", furniture, new Vector3(0f, cb.max.y, cabZ + 0.05f), 180f, Fit.Width, 1.3f);
            Kenney("plantSmall1", furniture, new Vector3(-0.76f, cb.max.y, cabZ), 180f, Fit.Height, 0.28f);
            Kenney("books", furniture, new Vector3(0.76f, cb.max.y, cabZ), 180f, Fit.Width, 0.22f);

            // Plants in the corners and beside the door.
            Kenney("pottedPlant", furniture, new Vector3(-1.95f, 0f, 1.68f), 180f, Fit.Height, 1.1f);
            Kenney("pottedPlant", furniture, new Vector3(1.95f, 0f, 1.68f), 180f, Fit.Height, 1.1f);
            Kenney("pottedPlant", furniture, new Vector3(2.1f, 0f, -0.2f), -90f, Fit.Height, 0.9f);

            // Framed wall art with a healing phrase (east wall, between the door and the bookcase, above the plant).
            HealingFrame(furniture, new Vector3(RoomWidth / 2f - 0.02f, 1.62f, -0.15f), -90f);

            // "Made with ♥ in Saudi Arabia" plaque on the wall opposite the TV (south wall), facing the room.
            MadeInSaudiPlaque(furniture, new Vector3(0f, 1.65f, -RoomDepth / 2f + 0.02f), 0f);

            // Bookcase on the east wall (behind-right), facing west.
            Kenney("bookcaseOpen", furniture, new Vector3(RoomWidth / 2f - 0.27f, 0f, -1.1f), -90f, Fit.Height, 1.8f, woodMap);

            // Floor lamp in the south-west corner + warm light.
            Kenney("lampRoundFloor", furniture, new Vector3(-2.15f, 0f, -1.0f), 45f, Fit.Height, 1.6f, lampMap);
            PointLight("FloorLampLight", new Vector3(-2.15f, 1.45f, -1.0f), new Color(1f, 0.76f, 0.48f), 1.4f, 4f);

            // Ceiling lamp + main warm light.
            var ceilingLamp = Kenney("lampSquareCeiling", furniture, new Vector3(0f, 0f, 0.6f), 180f, Fit.Width, 0.45f, lampMap);
            float lampH = WorldBounds(ceilingLamp).size.y;
            ceilingLamp.transform.position = new Vector3(0f, RoomHeight - lampH, 0.6f);
            PointLight("CeilingLight", new Vector3(0f, RoomHeight - lampH - 0.15f, 0.6f), new Color(1f, 0.86f, 0.66f), 1.6f, 6f);

            // ---------- Door to the kitchen (east wall, front-right) ----------
            const float doorZ = 0.9f;
            Kenney("doorway", furniture, new Vector3(RoomWidth / 2f, 0f, doorZ), -90f, Fit.Height, 2.1f, woodMap);
            Box("DoorPanel", furniture, new Vector3(RoomWidth / 2f - 0.02f, 0.975f, doorZ), new Vector3(0.04f, 1.95f, 0.84f),
                Mat("LR_Door", new Color(0.45f, 0.29f, 0.17f)), collider: false);
            Primitive("DoorKnob", PrimitiveType.Sphere, furniture, new Vector3(RoomWidth / 2f - 0.06f, 1.0f, doorZ - 0.32f),
                Vector3.one * 0.05f, Mat("LR_Brass", new Color(0.85f, 0.68f, 0.3f)));
            var door = CreateMarker("DoorMarker_Kitchen", null, new Vector3(2.05f, 1.55f, doorZ), "المطبخ");

            // ---------- Noor, star, TV display, scenario ----------
            var lines = NoorLinesSetup.GetOrCreateLibrary();
            var noor = CreateNoorAvatar(new Vector3(-1.0f, 1.35f, 1.15f), lines);

            var cal = new GameObject("Calibration").AddComponent<CalibrationManager>();
            var display = BuildTvDisplay(cal, WorldBounds(tv));
            var star = CreateStar(WorldBounds(tv).center);

            var so = new SerializedObject(cal);
            Ref(so, "handSource", ctx.hands);
            Ref(so, "fader", ctx.fader);
            Ref(so, "seatPoint", seatPoint);
            Ref(so, "noor", noor);
            Ref(so, "display", display);
            Ref(so, "star", star);
            Str(so, "nextSceneName", "01_Kitchen");
            Ref(so, "doorMarker", door);
            Str(so, "doorLabel", "المطبخ");
            Ref(so, "therapistSettings", GetOrCreateSettings());
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Framed print on a wall: dark wooden frame, cream mat, an English healing phrase.
        /// wallPoint = centre of the frame on the wall surface; facingYaw = direction the picture faces (into the room).
        /// </summary>
        static void HealingFrame(Transform parent, Vector3 wallPoint, float facingYaw)
        {
            var frame = new GameObject("HealingFrame").transform;
            frame.SetParent(parent, false);
            frame.SetPositionAndRotation(wallPoint, Quaternion.Euler(0f, facingYaw, 0f));
            const float W = 0.95f, H = 0.62f, b = 0.045f, depth = 0.035f;
            var wood = Mat("LR_FrameWood", new Color(0.26f, 0.18f, 0.12f));
            var mat = Mat("LR_FrameMat", new Color(0.96f, 0.93f, 0.86f));

            // Local +Z = into the room (toward the viewer).
            Box("Mat", frame, new Vector3(0f, 0f, 0.008f), new Vector3(W - 2 * b, H - 2 * b, 0.016f), mat, collider: false);
            Box("Top", frame, new Vector3(0f, H / 2f - b / 2f, depth / 2f), new Vector3(W, b, depth), wood, collider: false);
            Box("Bottom", frame, new Vector3(0f, -H / 2f + b / 2f, depth / 2f), new Vector3(W, b, depth), wood, collider: false);
            Box("Left", frame, new Vector3(-W / 2f + b / 2f, 0f, depth / 2f), new Vector3(b, H - 2 * b, depth), wood, collider: false);
            Box("Right", frame, new Vector3(W / 2f - b / 2f, 0f, depth / 2f), new Vector3(b, H - 2 * b, depth), wood, collider: false);

            // A world canvas reads correctly for a viewer looking along its forward → turn it to face the viewer.
            var canvas = WorldCanvas("Print", frame, new Vector3(0f, 0f, 0.018f), Quaternion.Euler(0f, 180f, 0f),
                new Vector2((W - 2 * b) * 1000f - 60f, (H - 2 * b) * 1000f - 60f), false);
            var line1 = UIText("Phrase", canvas.transform, "", new Vector2(0f, 40f), new Vector2(760, 200), 64);
            var line2 = UIText("Sub", canvas.transform, "", new Vector2(0f, -135f), new Vector2(760, 60), 30);
            foreach (var tmp in new[] { line1, line2 })
            {
                var ar = tmp.GetComponent<ArabicText>();
                if (ar != null) Object.DestroyImmediate(ar); // English text: no Arabic shaping
                tmp.color = new Color(0.22f, 0.27f, 0.25f);
                tmp.fontStyle = FontStyles.Italic;
            }
            line1.text = "Every small step\nis a step toward healing";
            line1.lineSpacing = -10f;
            line2.text = "one day at a time";
            line2.fontStyle = FontStyles.Normal;
            line2.characterSpacing = 8f;
            line2.color = new Color(0.45f, 0.52f, 0.46f);
        }

        /// <summary>
        /// Plaque: "Made with [red heart] in [Saudi emblem]". The Saudi icon is the national emblem
        /// (a palm tree over two crossed swords) in Saudi green, built from simple shapes.
        /// wallPoint = centre on the wall surface; facingYaw = direction the plaque faces (into the room).
        /// </summary>
        static void MadeInSaudiPlaque(Transform parent, Vector3 wallPoint, float facingYaw)
        {
            var plaque = new GameObject("MadeInSaudiPlaque").transform;
            plaque.SetParent(parent, false);
            plaque.SetPositionAndRotation(wallPoint, Quaternion.Euler(0f, facingYaw, 0f));
            const float W = 0.9f, H = 0.3f, b = 0.03f, depth = 0.03f;
            var wood = Mat("LR_FrameWood", new Color(0.26f, 0.18f, 0.12f));
            var board = Mat("LR_PlaqueBoard", new Color(0.97f, 0.95f, 0.90f));
            var red = Mat("LR_HeartRed", new Color(0.86f, 0.14f, 0.2f));
            var green = Mat("LR_SaudiGreen", new Color(0.0f, 0.42f, 0.24f));

            // Local +Z = into the room. Board + thin wooden frame.
            Box("Board", plaque, new Vector3(0f, 0f, 0.008f), new Vector3(W - 2 * b, H - 2 * b, 0.016f), board, collider: false);
            Box("Top", plaque, new Vector3(0f, H / 2f - b / 2f, depth / 2f), new Vector3(W, b, depth), wood, collider: false);
            Box("Bottom", plaque, new Vector3(0f, -H / 2f + b / 2f, depth / 2f), new Vector3(W, b, depth), wood, collider: false);
            Box("Left", plaque, new Vector3(-W / 2f + b / 2f, 0f, depth / 2f), new Vector3(b, H - 2 * b, depth), wood, collider: false);
            Box("Right", plaque, new Vector3(W / 2f - b / 2f, 0f, depth / 2f), new Vector3(b, H - 2 * b, depth), wood, collider: false);

            // Words (English, no Arabic shaping). Viewer looks toward -Z local → canvas turned 180°.
            const float zFace = 0.018f;
            var ink = new Color(0.16f, 0.2f, 0.22f);
            void Word(string name, string text, float x, float widthM, TextAlignmentOptions align)
            {
                var canvas = WorldCanvas(name, plaque, new Vector3(x, 0f, zFace), Quaternion.Euler(0f, 180f, 0f),
                    new Vector2(widthM * 1000f, 120f), false);
                var tmp = UIText("Text", canvas.transform, "", Vector2.zero, new Vector2(widthM * 1000f, 120f), 56);
                var ar = tmp.GetComponent<ArabicText>();
                if (ar != null) Object.DestroyImmediate(ar);
                tmp.text = text;
                tmp.color = ink;
                tmp.alignment = align;
            }
            // Layout seen by the viewer, left to right: "Made with" | heart | "in" | emblem.
            // The viewer faces -Z local, so the viewer's left is plaque +X.
            Word("Made with", "Made with", 0.16f, 0.36f, TextAlignmentOptions.Right);  // ends just left of the heart
            Word("in", "in", -0.18f, 0.08f, TextAlignmentOptions.Center);

            // Heart (viewer x ≈ 0 → plaque x 0): square turned 45° + two round lobes.
            var heart = new GameObject("Heart").transform;
            heart.SetParent(plaque, false);
            heart.localPosition = new Vector3(-0.075f, 0.004f, zFace + 0.004f);
            const float s = 0.05f;
            var sq = Box("Square", heart, new Vector3(0f, -0.006f, 0f), new Vector3(s, s, 0.012f), red, collider: false);
            sq.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            float off = s / (2f * Mathf.Sqrt(2f));
            foreach (float sx in new[] { -1f, 1f })
                Primitive("Lobe", PrimitiveType.Sphere, heart, new Vector3(sx * off, off - 0.006f, 0f), new Vector3(s, s, 0.012f), red);

            // Saudi emblem (viewer right of "in" → plaque -X): palm over two crossed swords.
            var emblem = new GameObject("SaudiEmblem").transform;
            emblem.SetParent(plaque, false);
            emblem.localPosition = new Vector3(-0.265f, 0f, zFace + 0.004f);
            emblem.localScale = Vector3.one * 0.6f; // about 11 cm tall, like the words
            Primitive("Trunk", PrimitiveType.Cylinder, emblem, new Vector3(0f, 0.012f, 0f), new Vector3(0.008f, 0.032f, 0.006f), green);
            for (int i = 0; i < 9; i++)
            {
                float a = Mathf.Lerp(-80f, 80f, i / 8f);                 // fan of fronds, drooping at the sides
                var frond = Primitive("Frond", PrimitiveType.Sphere, emblem, Vector3.zero, new Vector3(0.011f, 0.045f, 0.005f), green);
                float rad = a * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), Mathf.Cos(rad), 0f);
                frond.transform.localPosition = new Vector3(0f, 0.046f, 0f) + dir * 0.02f - Vector3.up * (Mathf.Abs(a) / 80f) * 0.008f;
                frond.transform.localRotation = Quaternion.Euler(0f, 0f, -a * 1.1f);
            }
            foreach (float sx in new[] { -1f, 1f })
            {
                var sword = new GameObject("Sword").transform;
                sword.SetParent(emblem, false);
                sword.localPosition = new Vector3(0f, -0.034f, 0f);
                sword.localRotation = Quaternion.Euler(0f, 0f, sx * 62f);  // crossed, blades curving up at the ends
                Box("Blade", sword, new Vector3(0f, 0f, 0f), new Vector3(0.0045f, 0.105f, 0.004f), green, collider: false);
                var tip = Box("Tip", sword, new Vector3(sx * -0.004f, 0.056f, 0f), new Vector3(0.0045f, 0.02f, 0.004f), green, collider: false);
                tip.transform.localRotation = Quaternion.Euler(0f, 0f, sx * 25f);
                Box("Guard", sword, new Vector3(0f, -0.036f, 0f), new Vector3(0.018f, 0.004f, 0.004f), green, collider: false);
                Box("Hilt", sword, new Vector3(0f, -0.046f, 0f), new Vector3(0.006f, 0.016f, 0.004f), green, collider: false);
            }
        }

        /// <summary>Warm light from the window (west), warm ambient. No shadows (ceiling would block the sun).</summary>
        static void CreateLivingRoomLighting()
        {
            var sun = new GameObject("Window Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.9f, 0.76f);
            sun.intensity = 0.9f;
            sun.shadows = LightShadows.None;
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(1f, -0.7f, 0.35f));

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.72f, 0.65f, 0.58f);
            RenderSettings.ambientEquatorColor = new Color(0.56f, 0.49f, 0.42f);
            RenderSettings.ambientGroundColor = new Color(0.32f, 0.27f, 0.23f);
        }

        /// <summary>Wood floor, beige walls, a window wall on the west with a garden view, baseboards.</summary>
        static void CreateLivingRoomShell(Transform root, Material wallMat)
        {
            float w = RoomWidth, d = RoomDepth, h = RoomHeight, t = WallThickness;
            var ceiling = Mat("LR_Ceiling", new Color(0.97f, 0.95f, 0.91f));
            var trim = Mat("LR_Trim", new Color(0.96f, 0.94f, 0.89f));

            Box("Floor", root, new Vector3(0f, -t / 2f, 0f), new Vector3(w + 2 * t, t, d + 2 * t), WoodFloorMat());
            Box("Ceiling", root, new Vector3(0f, h + t / 2f, 0f), new Vector3(w + 2 * t, t, d + 2 * t), ceiling);
            Box("Wall_North", root, new Vector3(0f, h / 2f, d / 2f + t / 2f), new Vector3(w + 2 * t, h, t), wallMat);
            Box("Wall_South", root, new Vector3(0f, h / 2f, -d / 2f - t / 2f), new Vector3(w + 2 * t, h, t), wallMat);
            Box("Wall_East", root, new Vector3(w / 2f + t / 2f, h / 2f, 0f), new Vector3(t, h, d), wallMat);

            // West wall = Kenney window piece (full height) + plain wall on both sides of it.
            var windowMap = Map(("_defaultmat", wallMat),
                                ("glass", TransparentMat("LR_Glass", new Color(0.78f, 0.9f, 1f, 0.18f))),
                                ("wood", trim));
            const float windowZ = 0.3f;
            var window = Kenney("wallWindow", root, new Vector3(-w / 2f - t / 2f, 0f, windowZ), 90f, Fit.Height, h, windowMap);
            var wb = WorldBounds(window);
            float southLen = wb.min.z + d / 2f, northLen = d / 2f - wb.max.z;
            if (southLen > 0.01f)
                Box("Wall_West_South", root, new Vector3(-w / 2f - t / 2f, h / 2f, -d / 2f + southLen / 2f), new Vector3(t, h, southLen), wallMat);
            if (northLen > 0.01f)
                Box("Wall_West_North", root, new Vector3(-w / 2f - t / 2f, h / 2f, d / 2f - northLen / 2f), new Vector3(t, h, northLen), wallMat);

            // Garden view behind the window.
            Box("Outside_Grass", root, new Vector3(-w / 2f - 3.2f, -0.35f, windowZ), new Vector3(6f, 0.1f, 10f),
                Mat("LR_Grass", new Color(0.45f, 0.66f, 0.35f)), collider: false);
            var sky = Primitive("Outside_Sky", PrimitiveType.Quad, root, new Vector3(-w / 2f - 6f, 1.6f, windowZ),
                new Vector3(12f, 7f, 1f), UnlitMat("LR_Sky", new Color(0.62f, 0.8f, 0.96f)));
            sky.transform.localRotation = Quaternion.Euler(0f, -90f, 0f); // visible side faces into the room (+X)

            // Baseboards.
            const float bh = 0.08f, bt = 0.015f;
            Box("Baseboard_N", root, new Vector3(0f, bh / 2f, d / 2f - bt / 2f), new Vector3(w, bh, bt), trim, collider: false);
            Box("Baseboard_S", root, new Vector3(0f, bh / 2f, -d / 2f + bt / 2f), new Vector3(w, bh, bt), trim, collider: false);
            Box("Baseboard_E", root, new Vector3(w / 2f - bt / 2f, bh / 2f, 0f), new Vector3(bt, bh, d), trim, collider: false);
        }

        static Light PointLight(string name, Vector3 pos, Color color, float intensity, float range)
        {
            var l = new GameObject(name).AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            l.transform.position = pos;
            return l;
        }

        // ---------- TV screen (CalibrationDisplay) ----------

        static CalibrationDisplay BuildTvDisplay(CalibrationManager cal, Bounds tv)
        {
            // 1200 × 675 px canvas scaled to ~90 % of the TV width, placed just in front of the screen.
            const float px = 1200f, py = 675f;
            float screenW = Mathf.Min(1.2f, tv.size.x * 0.9f);
            float scale = screenW / px;
            float screenH = py * scale;
            var pos = new Vector3(tv.center.x, tv.max.y - screenH / 2f - tv.size.y * 0.05f, tv.min.z - 0.006f);

            var canvas = WorldCanvas("TVScreen", null, Vector3.zero, Quaternion.identity, new Vector2(px, py), true);
            canvas.transform.position = pos;
            canvas.transform.localScale = Vector3.one * scale;
            var root = canvas.transform;
            var display = canvas.gameObject.AddComponent<CalibrationDisplay>();

            var bg = UIImage("Screen", root, Vector2.zero, new Vector2(px, py), new Color(0.05f, 0.09f, 0.16f, 1f));
            Stretch(bg.rectTransform);

            // Progress: 4 dots on top, movement 1 on the right (Arabic reading order).
            var dots = new Image[4];
            for (int i = 0; i < 4; i++)
            {
                dots[i] = UIImage($"Dot_{i + 1}", root, new Vector2(105f - 70f * i, 290f), new Vector2(40f, 40f),
                    new Color(1f, 1f, 1f, 0.25f), KnobSprite());
            }

            // Welcome
            var welcome = UIGroup("WelcomePanel", root);
            var welcomeText = UIText("WelcomeText", welcome, "أهلاً بك", new Vector2(0f, 20f), new Vector2(1100f, 320f), 88);
            var brand = UIText("Brand", welcome, "ReHand VR", new Vector2(0f, -250f), new Vector2(600f, 60f), 34);
            brand.color = new Color(1f, 1f, 1f, 0.45f);

            // Choose hand
            var choose = UIGroup("ChooseHandPanel", root);
            UIText("Title", choose, "أي يد نتمرن عليها اليوم؟", new Vector2(0f, 205f), new Vector2(1100f, 100f), 64);
            // Big buttons: the patient's left on the left. Pointing with either hand + trigger/pinch presses them.
            var leftBtn = UIButton("LeftHandButton", choose, "اليسار", new Vector2(-265f, 10f), new Vector2(480f, 220f), cal.ChooseLeftHand);
            var rightBtn = UIButton("RightHandButton", choose, "اليمين", new Vector2(265f, 10f), new Vector2(480f, 220f), cal.ChooseRightHand);
            leftBtn.GetComponentInChildren<TMP_Text>().fontSize = 84;
            rightBtn.GetComponentInChildren<TMP_Text>().fontSize = 84;
            var pressHint = UIText("PressHint", choose, "أشر إلى الزر بأي يد واضغط الزناد", new Vector2(0f, -140f), new Vector2(1100f, 50f), 32);
            pressHint.color = new Color(1f, 1f, 1f, 0.6f);
            var usePrev = UIButton("UsePreviousButton", choose, "استخدم المعايرة السابقة", new Vector2(0f, -235f), new Vector2(600f, 90f),
                cal.UsePreviousCalibration);
            usePrev.GetComponent<Image>().color = new Color(0.3f, 0.38f, 0.5f);
            usePrev.GetComponentInChildren<TMP_Text>().fontSize = 40;

            // Movement: title, big live value, best, steadiness bar, hint, check mark.
            var move = UIGroup("MovementPanel", root);
            var title = UIText("Title", move, "", new Vector2(0f, 205f), new Vector2(1100f, 100f), 62);
            title.color = new Color(1f, 0.85f, 0.4f);
            var value = UIText("Value", move, "--", new Vector2(0f, 35f), new Vector2(640f, 210f), 160);
            var best = UIText("Best", move, "", new Vector2(0f, -95f), new Vector2(900f, 70f), 42);
            best.color = new Color(0.72f, 0.86f, 1f);

            UIText("SteadyLabel", move, "الثبات", new Vector2(330f, -175f), new Vector2(180f, 60f), 38);
            var barBg = UIImage("SteadyBar", move, new Vector2(-50f, -175f), new Vector2(560f, 34f), new Color(1f, 1f, 1f, 0.15f), RoundedSprite());
            var fill = UIImage("Fill", barBg.transform, Vector2.zero, Vector2.zero, new Color(0.35f, 0.85f, 0.55f), RoundedSprite());
            Stretch(fill.rectTransform);
            fill.rectTransform.anchorMax = new Vector2(0f, 1f);

            var hint = UIText("Hint", move, "", new Vector2(0f, -265f), new Vector2(1100f, 70f), 40);
            hint.color = new Color(1f, 0.85f, 0.55f);

            var check = UIImage("CheckMark", move, new Vector2(420f, 35f), new Vector2(180f, 180f), new Color(0.25f, 0.78f, 0.42f), KnobSprite());
            var shortBar = UIImage("Short", check.transform, new Vector2(-33f, -14f), new Vector2(70f, 20f), Color.white);
            shortBar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -45f);
            var longBar = UIImage("Long", check.transform, new Vector2(18f, 4f), new Vector2(112f, 20f), Color.white);
            longBar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 49f);

            // Summary + a button as well as the door marker.
            var summary = UIGroup("SummaryPanel", root);
            var summaryText = UIText("SummaryText", summary, "", new Vector2(0f, 40f), new Vector2(1100f, 440f), 44);
            UIButton("ContinueButton", summary, "إلى المطبخ", new Vector2(0f, -250f), new Vector2(380f, 100f), cal.FinishAndContinue);

            var so = new SerializedObject(display);
            Ref(so, "welcomePanel", welcome.gameObject);
            Ref(so, "welcomeText", welcomeText);
            Ref(so, "chooseHandPanel", choose.gameObject);
            Ref(so, "usePreviousButton", usePrev.gameObject);
            Ref(so, "movementPanel", move.gameObject);
            Ref(so, "summaryPanel", summary.gameObject);
            Ref(so, "summaryText", summaryText);
            Ref(so, "titleText", title);
            Ref(so, "valueText", value);
            Ref(so, "bestText", best);
            Ref(so, "hintText", hint);
            Ref(so, "steadyFill", fill.rectTransform);
            Ref(so, "checkMark", check.gameObject);
            RefList(so, "progressDots", dots.Cast<Object>().ToArray());
            so.ApplyModifiedPropertiesWithoutUndo();

            choose.gameObject.SetActive(false);
            move.gameObject.SetActive(false);
            summary.gameObject.SetActive(false);
            check.gameObject.SetActive(false);

            // Check sound: separate always-active source at the TV (the star hides itself mid-chime).
            var chime = new GameObject("CheckSound").AddComponent<AudioSource>();
            chime.transform.position = tv.center;
            chime.playOnAwake = false;
            chime.spatialBlend = 1f;
            chime.minDistance = 1.5f;
            s_LastCheckSound = chime;
            return display;
        }

        static AudioSource s_LastCheckSound;

        static StarTarget CreateStar(Vector3 startPos)
        {
            string meshPath = MaterialsFolder + "/LR_StarMesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (mesh == null)
            {
                mesh = StarTarget.CreateMesh();
                AssetDatabase.CreateAsset(mesh, meshPath);
            }

            var go = new GameObject("Star", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.position = startPos;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = EmissiveMat("LR_Star", new Color(1f, 0.82f, 0.25f), 1.6f);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            var star = go.AddComponent<StarTarget>();
            var so = new SerializedObject(star);
            Ref(so, "audioSource", s_LastCheckSound);
            so.ApplyModifiedPropertiesWithoutUndo();
            go.SetActive(false); // CalibrationManager shows it per movement
            return star;
        }

        // ---------- Noor ----------

        /// <summary>
        /// Noor: a soft glowing orb with eyes, mouth and cheeks, a small antenna light, orbiting sparkles,
        /// an Arabic speech bubble above her and a 3D AudioSource. NoorAvatar animates her.
        /// Her root turns to face the patient, so her face is on local +Z.
        /// </summary>
        static NoorAvatar CreateNoorAvatar(Vector3 position, NoorLineLibrary lines)
        {
            var root = new GameObject("Noor");
            root.transform.position = position;

            var voice = root.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.minDistance = 1.5f;
            voice.maxDistance = 12f;

            var body = new GameObject("Body").transform;
            body.SetParent(root.transform, false);

            var orbMat = EmissiveMat("Noor_Orb", new Color(0.42f, 0.86f, 0.84f), 0.55f);
            var faceMat = Mat("Noor_Face", new Color(0.1f, 0.16f, 0.28f));
            var cheekMat = Mat("Noor_Cheek", new Color(1f, 0.6f, 0.62f));
            var goldMat = EmissiveMat("Noor_Gold", new Color(1f, 0.82f, 0.35f), 1.5f);

            Primitive("Orb", PrimitiveType.Sphere, body, Vector3.zero, Vector3.one * 0.2f, orbMat);
            Primitive("Halo", PrimitiveType.Sphere, body, Vector3.zero, Vector3.one * 0.26f,
                TransparentMat("Noor_Halo", new Color(0.55f, 0.95f, 0.92f, 0.18f)));

            var eyeL = Primitive("Eye_L", PrimitiveType.Sphere, body, new Vector3(-0.038f, 0.022f, 0.088f), new Vector3(0.026f, 0.036f, 0.012f), faceMat);
            var eyeR = Primitive("Eye_R", PrimitiveType.Sphere, body, new Vector3(0.038f, 0.022f, 0.088f), new Vector3(0.026f, 0.036f, 0.012f), faceMat);
            var mouth = Primitive("Mouth", PrimitiveType.Sphere, body, new Vector3(0f, -0.03f, 0.093f), new Vector3(0.036f, 0.008f, 0.01f), faceMat);
            Primitive("Cheek_L", PrimitiveType.Sphere, body, new Vector3(-0.06f, -0.012f, 0.077f), new Vector3(0.026f, 0.014f, 0.008f), cheekMat);
            Primitive("Cheek_R", PrimitiveType.Sphere, body, new Vector3(0.06f, -0.012f, 0.077f), new Vector3(0.026f, 0.014f, 0.008f), cheekMat);

            Primitive("Antenna", PrimitiveType.Cylinder, body, new Vector3(0f, 0.115f, 0f), new Vector3(0.006f, 0.02f, 0.006f), faceMat);
            Primitive("AntennaLight", PrimitiveType.Sphere, body, new Vector3(0f, 0.142f, 0f), Vector3.one * 0.026f, goldMat);

            // Sparkles orbiting slowly around her.
            var sparkles = new GameObject("Sparkles").transform;
            sparkles.SetParent(root.transform, false);
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI * 2f / 6f;
                var p = new Vector3(Mathf.Cos(a) * 0.19f, 0.05f * Mathf.Sin(a * 2f), Mathf.Sin(a) * 0.19f);
                Primitive($"Sparkle_{i + 1}", PrimitiveType.Sphere, sparkles, p, Vector3.one * (i % 2 == 0 ? 0.016f : 0.011f), goldMat);
            }

            // Speech bubble (front faces the patient: canvas turned 180° because the root's +Z points at him).
            var canvas = WorldCanvas("SpeechBubble", root.transform, new Vector3(0f, 0.3f, 0f), Quaternion.Euler(0f, 180f, 0f),
                new Vector2(760f, 220f), false);
            var group = canvas.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            var bubbleBg = UIImage("Background", canvas.transform, Vector2.zero, new Vector2(760f, 220f),
                new Color(1f, 0.98f, 0.93f, 0.96f), RoundedSprite());
            Stretch(bubbleBg.rectTransform);
            var tail = UIImage("Tail", canvas.transform, new Vector2(0f, -110f), new Vector2(44f, 44f), new Color(1f, 0.98f, 0.93f, 0.96f));
            tail.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            tail.transform.SetAsFirstSibling();
            var text = UIText("Text", canvas.transform, "", Vector2.zero, new Vector2(700f, 190f), 38);
            text.color = new Color(0.1f, 0.16f, 0.28f);

            // Name tag under her.
            var tag = WorldCanvas("NameTag", root.transform, new Vector3(0f, -0.16f, 0f), Quaternion.Euler(0f, 180f, 0f),
                new Vector2(200f, 60f), false);
            var name = UIText("Text", tag.transform, "نور", Vector2.zero, new Vector2(200f, 60f), 44);
            name.color = new Color(0.85f, 1f, 0.98f);

            var noor = root.AddComponent<NoorAvatar>();
            var so = new SerializedObject(noor);
            Ref(so, "lines", lines);
            Ref(so, "voice", voice);
            Ref(so, "body", body);
            RefList(so, "eyes", new Object[] { eyeL.transform, eyeR.transform });
            Ref(so, "mouth", mouth.transform);
            Ref(so, "sparkles", sparkles);
            Ref(so, "bubble", group);
            Ref(so, "bubbleText", text);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Start facing the room centre / patient.
            var look = Vector3.zero - position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.001f) root.transform.rotation = Quaternion.LookRotation(look);
            return noor;
        }

        // ---------- Kenney model placement ----------

        enum Fit { Width, Height, Depth }

        static Dictionary<string, Material> Map(params (string name, Material mat)[] pairs)
        {
            var d = new Dictionary<string, Material>();
            foreach (var p in pairs) d[p.name.ToLowerInvariant()] = p.mat;
            return d;
        }

        /// <summary>
        /// Places a Kenney model: scaled uniformly so its width (X), height (Y) or depth (Z) equals size,
        /// bottom-centre at floorPos, front facing facingYaw (0 = north/+Z, 90 = east). Kenney fronts face −Z,
        /// hence the extra 180°. Materials whose name is in the map are replaced.
        /// </summary>
        static GameObject Kenney(string model, Transform parent, Vector3 floorPos, float facingYaw, Fit fit, float size,
            Dictionary<string, Material> materials = null)
        {
            var pivot = new GameObject(model).transform;
            pivot.SetParent(parent, false);

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{KenneyFolder}/{model}.fbx");
            if (asset == null)
            {
                Debug.LogWarning($"[ReHand] Kenney model '{model}' not found in {KenneyFolder}.");
                pivot.position = floorPos;
                return pivot.gameObject;
            }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            inst.transform.SetParent(pivot, false);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            pivot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var b = LocalBounds(pivot);
            float dim = fit == Fit.Width ? b.size.x : fit == Fit.Height ? b.size.y : b.size.z;
            float s = dim > 1e-5f ? size / dim : 1f;
            inst.transform.localScale = Vector3.one * s;
            inst.transform.localPosition = new Vector3(-b.center.x * s, -b.min.y * s, -b.center.z * s);

            pivot.SetPositionAndRotation(floorPos, Quaternion.Euler(0f, facingYaw + 180f, 0f));

            if (materials != null)
            {
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        if (materials.TryGetValue(mats[i].name.ToLowerInvariant(), out var m)) { mats[i] = m; changed = true; }
                    }
                    if (changed) r.sharedMaterials = mats;
                }
            }
            return pivot.gameObject;
        }

        /// <summary>Mesh bounds of everything under root, in root's local space.</summary>
        static Bounds LocalBounds(Transform root)
        {
            bool any = false;
            var result = new Bounds();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                    else result.Encapsulate(p);
                }
            }
            return result;
        }

        /// <summary>World-space axis-aligned mesh bounds of a placed object.</summary>
        static Bounds WorldBounds(GameObject go)
        {
            bool any = false;
            var result = new Bounds(go.transform.position, Vector3.zero);
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = mf.transform.TransformPoint(corner);
                    if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                    else result.Encapsulate(p);
                }
            }
            return result;
        }

        // =====================================================================
        // _Sandbox_AngleTest (shoulder-angle accuracy on the Quest)
        // =====================================================================

        static void BuildAngleTestContent(Ctx ctx)
        {
            var seat = CreatePoint("SeatPoint", null, Vector3.zero, 0f);
            CreateRig(ctx, seat);
            CreateChair(seat, Mat("Chair", new Color(0.35f, 0.45f, 0.6f)));

            // Screen 1.6 m in front, a bit above eye height so the raised arm does not hide it.
            var canvas = WorldCanvas("AngleTestUI", null, new Vector3(0f, EyeHeight + 0.15f, 1.6f), Quaternion.identity,
                new Vector2(1300f, 900f), true);
            var tool = canvas.gameObject.AddComponent<AngleTestTool>();
            var panel = Panel("Panel", canvas.transform, new Vector2(1300f, 900f));

            UIText("Title", panel, "اختبار دقة زاوية الكتف", new Vector2(0f, 390f), new Vector2(1200f, 80f), 52);
            var angle = UIText("Angle", panel, "--", new Vector2(0f, 230f), new Vector2(800f, 260f), 230);
            var settings = UIText("Settings", panel, "", new Vector2(0f, 80f), new Vector2(1200f, 60f), 40);
            var reference = UIText("Reference", panel, "", new Vector2(0f, 15f), new Vector2(1200f, 70f), 56);
            reference.color = new Color(1f, 0.85f, 0.4f);

            float y = -80f;
            UIButton("Ref45", panel, "45°", new Vector2(-450f, y), new Vector2(160f, 90f), tool.SetReference45);
            UIButton("Ref90", panel, "90°", new Vector2(-270f, y), new Vector2(160f, 90f), tool.SetReference90);
            UIButton("Ref135", panel, "135°", new Vector2(-90f, y), new Vector2(160f, 90f), tool.SetReference135);
            UIButton("Minus5", panel, "-5", new Vector2(90f, y), new Vector2(160f, 90f), tool.ReferenceMinus5);
            UIButton("Plus5", panel, "+5", new Vector2(270f, y), new Vector2(160f, 90f), tool.ReferencePlus5);
            UIButton("Hand", panel, "تبديل اليد", new Vector2(450f, y), new Vector2(160f, 90f), tool.ToggleHand)
                .GetComponentInChildren<TMP_Text>().fontSize = 32;

            y = -190f;
            var rec = UIButton("Record", panel, "تسجيل", new Vector2(0f, y), new Vector2(360f, 100f), tool.Record);
            rec.GetComponent<Image>().color = new Color(0.25f, 0.7f, 0.4f);
            UIButton("Plane", panel, "أمام / جانب", new Vector2(-330f, y), new Vector2(260f, 100f), tool.TogglePlane)
                .GetComponentInChildren<TMP_Text>().fontSize = 36;
            UIButton("Undo", panel, "حذف الأخيرة", new Vector2(330f, y), new Vector2(260f, 100f), tool.UndoLast)
                .GetComponentInChildren<TMP_Text>().fontSize = 36;

            var status = UIText("Status", panel, "", new Vector2(0f, -275f), new Vector2(1200f, 60f), 36);
            status.color = new Color(0.7f, 0.9f, 1f);
            var summary = UIText("Summary", panel, "", new Vector2(0f, -375f), new Vector2(1200f, 140f), 30);

            var so = new SerializedObject(tool);
            Ref(so, "handSource", ctx.hands);
            Ref(so, "angleText", angle);
            Ref(so, "referenceText", reference);
            Ref(so, "settingsText", settings);
            Ref(so, "statusText", status);
            Ref(so, "summaryText", summary);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // =====================================================================
        // 01 Kitchen
        // =====================================================================

        static void BuildKitchenContent(Ctx ctx)
        {
            CreateKitchenLighting();
            CreateKitchenShell(ctx.root);
            CreateKitchenDecor(ctx.root);

            var overview = CreatePoint("OverviewPoint", null, new Vector3(0f, 0f, -1.5f), 0f);
            CreateRig(ctx, overview);
            CreateRestScreen();
            CreateNoorAvatar(new Vector3(0.55f, 1.45f, -0.9f), NoorLinesSetup.GetOrCreateLibrary());

            var stations = new List<TaskStation>
            {
                BuildK1(ctx),
                BuildK2(ctx),
                BuildK3(ctx),
                BuildK4(ctx)
            };

            // Door to the garden: north wall, between K1 and K2.
            CreateDoor(ctx.root, new Vector3(0f, 0f, RoomDepth / 2f - 0.03f), 0f);
            var door = CreateMarker("DoorMarker_Garden", null, new Vector3(0f, 1.55f, 1.6f), "الحديقة");

            var flow = new GameObject("RoomFlow").AddComponent<RoomFlow>();
            var so = new SerializedObject(flow);
            Ref(so, "xrOrigin", ctx.origin);
            Ref(so, "fader", ctx.fader);
            Ref(so, "overviewPoint", overview);
            RefList(so, "stations", stations.Cast<Object>().ToArray());
            Ref(so, "doorMarker", door);
            Str(so, "doorLabel", "الحديقة");
            Str(so, "nextSceneName", "02_Garden");
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>K1 cups to the shelf – full task.</summary>
        static TaskStation BuildK1(Ctx ctx)
        {
            var st = CreateStationBase("Station_K1", "الأكواب إلى الرف", new Vector3(-1.3f, 0f, 0.9f), 0f,
                out var root, out var marker, out var stationUI, out var seat);
            CreateTable(root, "Counter", 1.4f, 0.6f, true, KitchenCabinetMat(), KitchenOakTopMat());

            // Cups on the counter (runtime layout moves them for the patient's side).
            var cupMat = Mat("Cup", new Color(0.55f, 0.75f, 0.95f));
            var cups = new XRGrabInteractable[3];
            for (int i = 0; i < 3; i++)
            {
                var local = new Vector3(-(0.08f + 0.13f * i), TableHeight + 0.001f, TableGap + 0.1f);
                cups[i] = CreateGrabbable($"Cup_{i + 1}", root, local, PrimitiveType.Cylinder,
                    new Vector3(0.08f, 0.05f, 0.08f), 0.05f, new Vector3(1f, 2f, 1f), cupMat, 0.25f);
            }

            // Shelf rig (moved at runtime to the level's shoulder lift).
            var shelf = new GameObject("ShelfRig").transform;
            shelf.SetParent(root, false);
            shelf.localPosition = new Vector3(0.32f, 0.92f, 0.5f);
            var wood = Mat("Wood", new Color(0.55f, 0.38f, 0.22f));
            Box("ShelfBoard", shelf, new Vector3(0f, -0.01f, 0f), new Vector3(0.62f, 0.02f, 0.2f), wood);
            Box("ShelfBack", shelf, new Vector3(0f, 0.12f, 0.11f), new Vector3(0.62f, 0.26f, 0.02f), wood);

            var bodies = cups.Select(c => c.GetComponent<Rigidbody>()).ToArray();
            var targets = new PlacementTarget[3];
            for (int i = 0; i < 3; i++)
            {
                targets[i] = CreateTarget($"Target_{i + 1}", shelf, new Vector3(-0.2f + 0.2f * i, 0f, 0f),
                    0.1f, new Vector3(0.14f, 0.18f, 0.14f), bodies,
                    tolerance: 0.04f, horizontalOnly: false, maxTilt: 20f, restSeconds: 1f, maxReleaseSpeed: 0.05f);
            }

            // Task object
            var taskGo = new GameObject("K1_CupsToShelf");
            taskGo.transform.SetParent(root, false);
            var filter = taskGo.AddComponent<AffectedHandSelectFilter>();
            var clink = taskGo.AddComponent<AudioSource>();
            clink.playOnAwake = false;
            clink.spatialBlend = 1f;
            var task = taskGo.AddComponent<CupsToShelfTask>();

            var so = new SerializedObject(task);
            Str(so, "taskId", "K1");
            Str(so, "displayName", "الأكواب إلى الرف");
            Ref(so, "therapistSettings", ctx.settings);
            RefList(so, "cups", cups.Cast<Object>().ToArray());
            RefList(so, "targets", targets.Cast<Object>().ToArray());
            Ref(so, "shelfRig", shelf);
            Ref(so, "selectFilter", filter);
            Ref(so, "clinkSound", clink);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        /// <summary>K2 set the plates – props + targets; task: SetPlatesTask (ReHandBlockoutBuilder.KitchenTasks.cs).</summary>
        static TaskStation BuildK2(Ctx ctx)
        {
            var st = CreateStationBase("Station_K2", "ترتيب الأطباق", new Vector3(1.3f, 0f, 0.7f), 0f,
                out var root, out var marker, out var stationUI, out var seat);
            CreateTable(root, "DiningTable", 1.2f, 0.8f, false, KitchenWalnutMat());

            var plateMat = Mat("Plate", new Color(0.95f, 0.95f, 0.95f));
            var plates = new Rigidbody[3];
            for (int i = 0; i < 3; i++)
            {
                var local = new Vector3(0.45f, TableHeight + 0.001f + 0.012f * i, TableGap + 0.12f);
                plates[i] = CreateGrabbable($"Plate_{i + 1}", root, local, PrimitiveType.Cylinder,
                    new Vector3(0.22f, 0.006f, 0.22f), 0.006f, new Vector3(1f, 2f, 1f), plateMat, 0.3f).GetComponent<Rigidbody>();
            }
            for (int i = 0; i < 3; i++)
            {
                // One green ring in front of each seat of the table (far side + ends).
                var pos = new Vector3(-0.35f + 0.35f * i, TableHeight, TableGap + 0.55f);
                CreateTarget($"PlateTarget_{i + 1}", root, pos, 0.24f, new Vector3(0.26f, 0.08f, 0.26f), plates,
                    tolerance: 0.01f, horizontalOnly: true, maxTilt: 10f, restSeconds: 1f, maxReleaseSpeed: 0f);
            }

            WireStation(st, seat, KitchenAttachK2(root, ctx.settings), marker, stationUI);
            return st;
        }

        /// <summary>K3 squeeze the orange – props + glass target; task: SqueezeOrangeTask.</summary>
        static TaskStation BuildK3(Ctx ctx)
        {
            var st = CreateStationBase("Station_K3", "عصر البرتقال", new Vector3(-1.4f, 0f, -0.5f), -90f,
                out var root, out var marker, out var stationUI, out var seat);
            CreateTable(root, "Counter", 1.2f, 0.6f, true, KitchenCabinetMat(), KitchenOakTopMat());

            var orange = CreateGrabbable("Orange", root, new Vector3(0.2f, TableHeight + 0.001f, TableGap + 0.15f), PrimitiveType.Sphere,
                new Vector3(0.08f, 0.08f, 0.08f), 0.04f, Vector3.one, Mat("Orange", new Color(1f, 0.55f, 0.1f)), 0.2f);
            Box("Glass", root, new Vector3(-0.1f, TableHeight + 0.06f, TableGap + 0.2f), new Vector3(0.07f, 0.12f, 0.07f),
                Mat("Glass", new Color(0.8f, 0.9f, 1f)));
            CreateTarget("SqueezeTarget", root, new Vector3(-0.1f, TableHeight + 0.14f, TableGap + 0.2f), 0.1f,
                new Vector3(0.14f, 0.12f, 0.14f), new[] { orange.GetComponent<Rigidbody>() },
                tolerance: 0.05f, horizontalOnly: true, maxTilt: 0f, restSeconds: 0.5f, maxReleaseSpeed: 0f);

            WireStation(st, seat, KitchenAttachK3(root, ctx.settings), marker, stationUI);
            return st;
        }

        /// <summary>K4 decorate the cake – props + start marker; task: DecorateCakeTask.</summary>
        static TaskStation BuildK4(Ctx ctx)
        {
            var st = CreateStationBase("Station_K4", "تزيين الكعكة", new Vector3(1.4f, 0f, -0.5f), 90f,
                out var root, out var marker, out var stationUI, out var seat);
            CreateTable(root, "Table", 1.0f, 0.6f, false, KitchenWalnutMat());

            var cake = Primitive("Cake", PrimitiveType.Cylinder, root, new Vector3(0f, TableHeight + 0.05f, TableGap + 0.25f),
                new Vector3(0.26f, 0.05f, 0.26f), Mat("Cake", new Color(0.95f, 0.7f, 0.8f)), keepCollider: true);
            CreateTarget("IcingStart", root, new Vector3(-0.09f, TableHeight + 0.101f, TableGap + 0.25f), 0.03f,
                new Vector3(0.04f, 0.04f, 0.04f), new Rigidbody[0],
                tolerance: 0.015f, horizontalOnly: true, maxTilt: 0f, restSeconds: 0f, maxReleaseSpeed: 0f);

            WireStation(st, seat, KitchenAttachK4(root, ctx.settings), marker, stationUI);
            return st;
        }

        // ---------- Kitchen look: calm, realistic (oak, petrol blue, white, a real window) ----------
        // Station layout (do not block): K1 counter on the north wall (x -2.0..-0.6), K2 table north-east
        // (x 0.7..1.9, z ≥ 1.15), K3 counter on the west wall (z -1.1..0.1), K4 table on the east wall (z -1..0),
        // door in the middle of the north wall, overview at (0, -1.5). Station markers float at 1.75 m,
        // so wall cabinets start at 1.98 m. Decor has no colliders.
        // Materials are named K2_* (Mat() reuses an existing asset with the same name, so new names = new colours).

        /// <summary>Chair material for the stations of the room being built (null = default blue). Reset by Build().</summary>
        static Material s_ChairMat;

        static Material KitchenCabinetMat() => Mat("K2_Petrol", new Color(0.16f, 0.33f, 0.38f));
        static Material KitchenWhite() => Mat("K2_Trim", new Color(0.97f, 0.96f, 0.93f));
        static Material KitchenOakTopMat() => WoodGrainMat("K2_OakTop", new Color(0.66f, 0.48f, 0.32f));
        static Material KitchenWalnutMat() => WoodGrainMat("K2_Walnut", new Color(0.45f, 0.31f, 0.20f));

        static void CreateKitchenLighting()
        {
            // Soft, slightly warm daylight coming in through the south window (toward the north). No shadows (Quest).
            var sun = new GameObject("Daylight (window)").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.95f, 0.87f);
            sun.intensity = 0.85f;
            sun.shadows = LightShadows.None;
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.15f, -0.55f, 1f));

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.9f, 0.89f, 0.86f);
            RenderSettings.ambientEquatorColor = new Color(0.78f, 0.76f, 0.72f);
            RenderSettings.ambientGroundColor = new Color(0.5f, 0.47f, 0.43f);
        }

        /// <summary>Light oak parquet, warm white walls (north a bit darker), a real window in the south wall.</summary>
        static void CreateKitchenShell(Transform root)
        {
            float w = RoomWidth, d = RoomDepth, h = RoomHeight, t = WallThickness;
            var wall = Mat("K2_WallWarm", new Color(0.95f, 0.94f, 0.91f));
            var north = Mat("K2_WallNorthSage", new Color(0.50f, 0.56f, 0.50f)); // muted sage: white labels stay readable
            var trim = KitchenWhite();

            Box("Floor", root, new Vector3(0f, -t / 2f, 0f), new Vector3(w + 2 * t, t, d + 2 * t), OakParquetMat(w + 2 * t, d + 2 * t));
            Box("Ceiling", root, new Vector3(0f, h + t / 2f, 0f), new Vector3(w + 2 * t, t, d + 2 * t), trim);
            Box("Wall_North", root, new Vector3(0f, h / 2f, d / 2f + t / 2f), new Vector3(w + 2 * t, h, t), north);
            Box("Wall_West", root, new Vector3(-w / 2f - t / 2f, h / 2f, 0f), new Vector3(t, h, d), wall);
            Box("Wall_East", root, new Vector3(w / 2f + t / 2f, h / 2f, 0f), new Vector3(t, h, d), wall);

            // South wall with a window opening (x -0.55..0.55, y 0.95..2.05).
            const float ox = 0.55f, oy0 = 0.95f, oy1 = 2.05f;
            float sz = -d / 2f - t / 2f, side = (w / 2f + t) - ox;
            Box("Wall_South_Left", root, new Vector3(-ox - side / 2f, h / 2f, sz), new Vector3(side, h, t), wall);
            Box("Wall_South_Right", root, new Vector3(ox + side / 2f, h / 2f, sz), new Vector3(side, h, t), wall);
            Box("Wall_South_Below", root, new Vector3(0f, oy0 / 2f, sz), new Vector3(2 * ox, oy0, t), wall);
            Box("Wall_South_Above", root, new Vector3(0f, (oy1 + h) / 2f, sz), new Vector3(2 * ox, h - oy1, t), wall);
            KitchenWindow(root, ox, oy0, oy1, -d / 2f);

            const float bh = 0.08f, bt = 0.015f;
            Box("Baseboard_N", root, new Vector3(0f, bh / 2f, d / 2f - bt / 2f), new Vector3(w, bh, bt), trim, collider: false);
            Box("Baseboard_S", root, new Vector3(0f, bh / 2f, -d / 2f + bt / 2f), new Vector3(w, bh, bt), trim, collider: false);
            Box("Baseboard_E", root, new Vector3(w / 2f - bt / 2f, bh / 2f, 0f), new Vector3(bt, bh, d), trim, collider: false);
            Box("Baseboard_W", root, new Vector3(-w / 2f + bt / 2f, bh / 2f, 0f), new Vector3(bt, bh, d), trim, collider: false);
        }

        /// <summary>White window frame with glass, linen curtains, and a garden outside (grass, hedge, trees, sky).</summary>
        static void KitchenWindow(Transform root, float ox, float oy0, float oy1, float wallZ)
        {
            var win = new GameObject("Window_South").transform;
            win.SetParent(root, false);
            var frame = KitchenWhite();
            float t = WallThickness, fz = wallZ - t / 2f, fw = 0.06f, depth = t + 0.04f;
            float H = oy1 - oy0, cy = (oy0 + oy1) / 2f;

            Box("Frame_Top", win, new Vector3(0f, oy1 - fw / 2f, fz), new Vector3(2 * ox, fw, depth), frame, collider: false);
            Box("Frame_Bottom", win, new Vector3(0f, oy0 + fw / 2f, fz), new Vector3(2 * ox, fw, depth), frame, collider: false);
            Box("Frame_Left", win, new Vector3(-ox + fw / 2f, cy, fz), new Vector3(fw, H, depth), frame, collider: false);
            Box("Frame_Right", win, new Vector3(ox - fw / 2f, cy, fz), new Vector3(fw, H, depth), frame, collider: false);
            Box("Mullion", win, new Vector3(0f, cy, fz), new Vector3(0.04f, H, 0.06f), frame, collider: false);
            Box("Sill", win, new Vector3(0f, oy0 - 0.015f, wallZ + 0.07f), new Vector3(2 * ox + 0.16f, 0.03f, 0.16f), frame, collider: false);
            Box("Glass", win, new Vector3(0f, cy, fz), new Vector3(2 * ox, H, 0.006f),
                TransparentMat("K2_Glass", new Color(0.85f, 0.93f, 0.97f, 0.12f)), collider: false);

            // Linen curtains beside the opening (above the counters, which end at 0.88 m).
            var linen = Mat("K2_Linen", new Color(0.93f, 0.90f, 0.84f));
            foreach (float sgn in new[] { -1f, 1f })
                Box(sgn < 0 ? "Curtain_Left" : "Curtain_Right", win, new Vector3(sgn * (ox + 0.08f), cy + 0.08f, wallZ + 0.05f),
                    new Vector3(0.18f, H + 0.3f, 0.025f), linen, collider: false);
            Box("CurtainRod", win, new Vector3(0f, oy1 + 0.18f, wallZ + 0.06f), new Vector3(2 * ox + 0.5f, 0.02f, 0.02f),
                Mat("K2_MatteBlack", new Color(0.12f, 0.12f, 0.12f)), collider: false);

            // Outside (only seen through the window).
            var outside = new GameObject("Outside").transform;
            outside.SetParent(win, false);
            Box("Grass", outside, new Vector3(0f, -0.05f, wallZ - 6f), new Vector3(20f, 0.1f, 11.8f), Mat("K2_Grass", new Color(0.47f, 0.62f, 0.36f)), collider: false);
            Box("Hedge", outside, new Vector3(0f, 0.45f, wallZ - 3.2f), new Vector3(9f, 0.9f, 0.6f), Mat("K2_Hedge", new Color(0.3f, 0.46f, 0.26f)), collider: false);
            var trunk = Mat("K2_Trunk", new Color(0.42f, 0.32f, 0.24f));
            var leaves = Mat("K2_Leaves", new Color(0.36f, 0.52f, 0.30f));
            Vector3[] trees = { new Vector3(-2.2f, 0f, -6.5f), new Vector3(0.6f, 0f, -8f), new Vector3(3f, 0f, -6f), new Vector3(-0.9f, 0f, -10f) };
            foreach (var p in trees)
            {
                Vector3 pos = new Vector3(p.x, 0f, wallZ + p.z);
                Primitive("Trunk", PrimitiveType.Cylinder, outside, pos + Vector3.up * 1.1f, new Vector3(0.2f, 1.1f, 0.2f), trunk);
                Primitive("Crown", PrimitiveType.Sphere, outside, pos + Vector3.up * 2.8f, new Vector3(2.2f, 2.0f, 2.2f), leaves);
                Primitive("Crown2", PrimitiveType.Sphere, outside, pos + new Vector3(0.6f, 2.3f, 0.3f), new Vector3(1.5f, 1.3f, 1.5f), leaves);
            }
            var sky = Primitive("Sky", PrimitiveType.Quad, outside, new Vector3(0f, 5f, wallZ - 12f), new Vector3(30f, 14f, 1f),
                UnlitMat("K2_Sky", new Color(0.68f, 0.84f, 0.96f)));
            sky.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // visible side faces the room (+Z)
        }

        static void CreateKitchenDecor(Transform root)
        {
            var decor = new GameObject("KitchenDecor").transform;
            decor.SetParent(root, false);
            float w = RoomWidth / 2f, d = RoomDepth / 2f;

            var petrol = KitchenCabinetMat();
            var white = Mat("K2_CabinetWhite", new Color(0.96f, 0.95f, 0.92f));
            var oak = Mat("K2_OakPlain", new Color(0.66f, 0.48f, 0.32f));   // Kenney parts have no wood UVs: plain colour
            var brass = Mat("K2_BrassMatte", new Color(0.78f, 0.64f, 0.38f));
            var steel = Mat("K2_Steel", new Color(0.85f, 0.86f, 0.86f));
            var black = Mat("K2_MatteBlack", new Color(0.12f, 0.12f, 0.12f));
            var baseMap = Map(("wood", petrol), ("woodDark", oak), ("metal", brass));      // lower cabinets
            var upperMap = Map(("wood", white), ("woodDark", white), ("metal", brass));    // wall cabinets
            var applianceMap = Map(("wood", petrol), ("woodDark", oak));                   // stove, sink: keep their metal
            const float baseH = 0.88f, upperY = 1.98f, upperH = 0.55f;

            // West wall: stove + drawers between K3 and K1, steel hood above the stove, white tiles behind.
            var westRun = KenneyRow(decor, new[] { "kitchenStove", "kitchenCabinetDrawer" }, 0f,
                Vector3.forward, Vector3.right, 0.15f, 1.32f, -w, 90f, Fit.Height, baseH, applianceMap);
            if (westRun.Count > 1) SetMaterials(westRun[1], baseMap);
            if (westRun.Count > 0)
            {
                var sb = WorldBounds(westRun[0]);
                var hood = Kenney("hoodModern", decor, new Vector3(0f, 1.62f, 0f), 90f, Fit.Width, sb.size.z, Map(("metalMedium", steel)));
                AlignOnWall(hood, Vector3.forward, sb.center.z, Vector3.right, -w);
            }
            Backsplash(decor, "Backsplash_West", new Vector3(-w + 0.006f, 0f, 0.73f), 90f, 1.17f, baseH, 1.6f);

            // White wall cabinets: above K3 (west) and above K1 (north). Tiles behind K1.
            KenneyRow(decor, new[] { "kitchenCabinetUpper", "kitchenCabinetUpper", "kitchenCabinetUpper" }, upperY,
                Vector3.forward, Vector3.right, -1.1f, 0.1f, -w, 90f, Fit.Height, upperH, upperMap);
            KenneyRow(decor, new[] { "kitchenCabinetUpper", "kitchenCabinetUpper", "kitchenCabinetUpper" }, upperY,
                Vector3.right, Vector3.back, -2.0f, -0.6f, d, 180f, Fit.Height, upperH, upperMap);
            Backsplash(decor, "Backsplash_North", new Vector3(-1.3f, 0f, d - 0.006f), 180f, 1.4f, TableHeight, upperY);

            // North wall right of the door (above the K2 table): open oak shelf unit with dishes and plants.
            KitchenDishShelf(decor, oak, d);

            // East wall between K4 and K2: stainless fridge.
            var fridge = Kenney("kitchenFridge", decor, Vector3.zero, -90f, Fit.Height, 1.8f, Map(("metalLight", steel)));
            AlignOnWall(fridge, Vector3.forward, 0.6f, Vector3.left, w);

            // South wall (behind the overview): two counter runs with appliances, the window between them.
            var southLeft = KenneyRow(decor, new[] { "kitchenCabinetDrawer", "kitchenCabinet", "kitchenCabinetDrawer" }, 0f,
                Vector3.right, Vector3.forward, -w + 0.05f, -0.7f, -d, 0f, Fit.Height, baseH, baseMap);
            OnTop(decor, southLeft, 0, "kitchenMicrowave", Fit.Width, 0.45f);
            OnTop(decor, southLeft, 1, "kitchenCoffeeMachine", Fit.Height, 0.3f);
            OnTop(decor, southLeft, 2, "toaster", Fit.Width, 0.24f);
            var southRight = KenneyRow(decor, new[] { "kitchenCabinet", "kitchenSink", "kitchenCabinetDrawer" }, 0f,
                Vector3.right, Vector3.forward, 0.7f, w - 0.05f, -d, 0f, Fit.Height, baseH, baseMap);
            if (southRight.Count > 1) SetMaterials(southRight[1], applianceMap);
            OnTop(decor, southRight, 0, "plantSmall1", Fit.Height, 0.3f);
            OnTop(decor, southRight, 2, "kitchenBlender", Fit.Height, 0.32f);

            // Soft rug, simple clock (white face, black hands), matte black pendant lamps.
            Kenney("rugRectangle", decor, new Vector3(0f, 0.003f, 0.1f), 0f, Fit.Width, 1.4f,
                Map(("carpet", Mat("K2_Rug", new Color(0.80f, 0.66f, 0.52f))), ("carpetDarker", Mat("K2_RugDark", new Color(0.74f, 0.60f, 0.47f)))));
            var rim = Primitive("WallClock", PrimitiveType.Cylinder, decor, new Vector3(0f, 2.45f, d - 0.02f), new Vector3(0.32f, 0.015f, 0.32f), black);
            rim.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var face = Primitive("Face", PrimitiveType.Cylinder, decor, new Vector3(0f, 2.45f, d - 0.04f), new Vector3(0.28f, 0.005f, 0.28f), Mat("K2_ClockFace", Color.white));
            face.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Box("HandHour", decor, new Vector3(0f, 2.48f, d - 0.05f), new Vector3(0.012f, 0.07f, 0.005f), black, collider: false);
            Box("HandMinute", decor, new Vector3(0.04f, 2.45f, d - 0.05f), new Vector3(0.09f, 0.008f, 0.005f), black, collider: false);

            var lampMap = Map(("metal", black), ("lamp", EmissiveMat("K2_LampGlow", new Color(1f, 0.88f, 0.7f), 0.8f)));
            foreach (var x in new[] { -1.3f, 1.3f })
            {
                var lamp = Kenney("lampSquareCeiling", decor, new Vector3(x, 0f, 0.9f), 180f, Fit.Width, 0.4f, lampMap);
                float lh = WorldBounds(lamp).size.y;
                lamp.transform.position = new Vector3(x, RoomHeight - lh, 0.9f);
                PointLight($"PendantLight_{(x < 0 ? "West" : "East")}", new Vector3(x, RoomHeight - lh - 0.15f, 0.9f), new Color(1f, 0.88f, 0.72f), 1.0f, 4.5f);
            }
            PointLight("CeilingLight", new Vector3(0f, RoomHeight - 0.2f, -0.5f), new Color(1f, 0.93f, 0.82f), 0.9f, 6f);
        }

        /// <summary>
        /// Open wall shelf unit right of the door, above the K2 table (x 0.65..1.75, y 1.25..2.62, 26 cm deep):
        /// 4 shelves with stacked plates, bowls, mugs, upright plates, jars and plants. Decor only (no colliders,
        /// not grabbable). Dish colours are sage / cream / terracotta so they never look like the white task plates
        /// or the blue task cups.
        /// </summary>
        static void KitchenDishShelf(Transform decor, Material oak, float wallZ)
        {
            var unit = new GameObject("DishShelf").transform;
            unit.SetParent(decor, false);
            const float x0 = 0.65f, x1 = 1.75f, depth = 0.26f, board = 0.025f;
            float[] shelfY = { 1.25f, 1.60f, 1.95f, 2.30f, 2.62f }; // last = top board
            float cx = (x0 + x1) / 2f, width = x1 - x0, zc = wallZ - depth / 2f, yBottom = shelfY[0], yTop = shelfY[shelfY.Length - 1];

            Box("Back", unit, new Vector3(cx, (yBottom + yTop) / 2f, wallZ - 0.005f), new Vector3(width, yTop - yBottom, 0.01f),
                Mat("K2_ShelfBack", new Color(0.94f, 0.92f, 0.87f)), collider: false);
            Box("Side_L", unit, new Vector3(x0 + board / 2f, (yBottom + yTop) / 2f, zc), new Vector3(board, yTop - yBottom + board, depth), oak, collider: false);
            Box("Side_R", unit, new Vector3(x1 - board / 2f, (yBottom + yTop) / 2f, zc), new Vector3(board, yTop - yBottom + board, depth), oak, collider: false);
            foreach (float y in shelfY)
                Box("Board", unit, new Vector3(cx, y, zc), new Vector3(width, board, depth), oak, collider: false);

            var sage = Mat("K2_DishSage", new Color(0.62f, 0.70f, 0.58f));
            var cream = Mat("K2_DishCream", new Color(0.93f, 0.89f, 0.80f));
            var terra = Mat("K2_DishTerracotta", new Color(0.78f, 0.52f, 0.40f));
            var glass = TransparentMat("K2_JarGlass", new Color(0.85f, 0.92f, 0.9f, 0.45f));
            float top(int s) => shelfY[s] + board / 2f; // surface of shelf s
            float z = zc + 0.01f;

            // Shelf 1: two plate stacks, a bowl stack, a small plant.
            PlateStack(unit, new Vector3(0.80f, top(0), z), 6, sage);
            PlateStack(unit, new Vector3(1.04f, top(0), z), 5, cream);
            for (int i = 0; i < 3; i++)
                Primitive("Bowl", PrimitiveType.Sphere, unit, new Vector3(1.30f, top(0) + 0.03f + i * 0.035f, z), new Vector3(0.15f - i * 0.01f, 0.06f, 0.15f - i * 0.01f), i % 2 == 0 ? terra : cream);
            Kenney("plantSmall1", unit, new Vector3(1.58f, top(0), z), 180f, Fit.Height, 0.26f);

            // Shelf 2: plates standing against the back, a row of mugs.
            for (int i = 0; i < 3; i++)
            {
                var plate = Primitive("UprightPlate", PrimitiveType.Cylinder, unit, new Vector3(0.80f + i * 0.09f, top(1) + 0.125f, wallZ - 0.04f - i * 0.015f),
                    new Vector3(0.24f, 0.006f, 0.24f), i == 1 ? sage : cream);
                plate.transform.localRotation = Quaternion.Euler(-78f, 0f, 0f); // leaning back on the wall
            }
            for (int i = 0; i < 4; i++)
                Mug(unit, new Vector3(1.14f + i * 0.13f, top(1), z + 0.03f), i % 2 == 0 ? terra : sage);

            // Shelf 3: a leafy plant, three jars, a bowl.
            Kenney("pottedPlant", unit, new Vector3(0.82f, top(2), z), 180f, Fit.Height, 0.32f);
            var jarMats = new[] { glass, sage, cream };
            for (int j = 0; j < 3; j++)
            {
                float jh = 0.12f + 0.04f * (j % 2);
                Primitive("Jar", PrimitiveType.Cylinder, unit, new Vector3(1.06f + j * 0.13f, top(2) + jh / 2f, z), new Vector3(0.1f, jh / 2f, 0.1f), jarMats[j]);
            }
            Primitive("Bowl", PrimitiveType.Sphere, unit, new Vector3(1.6f, top(2) + 0.035f, z), new Vector3(0.18f, 0.07f, 0.18f), sage);

            // Shelf 4: plate stack, a small plant, two jars.
            PlateStack(unit, new Vector3(0.82f, top(3), z), 4, terra);
            Kenney("plantSmall3", unit, new Vector3(1.12f, top(3), z), 180f, Fit.Height, 0.24f);
            Primitive("Jar", PrimitiveType.Cylinder, unit, new Vector3(1.40f, top(3) + 0.08f, z), new Vector3(0.1f, 0.08f, 0.1f), cream);
            Primitive("Jar", PrimitiveType.Cylinder, unit, new Vector3(1.56f, top(3) + 0.06f, z), new Vector3(0.09f, 0.06f, 0.09f), glass);

            // Top of the unit: two plants (ceiling is at 2.8 m).
            Kenney("plantSmall2", unit, new Vector3(0.85f, top(4), z), 180f, Fit.Height, 0.16f);
            Kenney("plantSmall1", unit, new Vector3(1.55f, top(4), z), 180f, Fit.Height, 0.16f);
        }

        /// <summary>A stack of flat plates standing on 'basePos'.</summary>
        static void PlateStack(Transform parent, Vector3 basePos, int count, Material mat)
        {
            for (int i = 0; i < count; i++)
                Primitive("Plate", PrimitiveType.Cylinder, parent, basePos + Vector3.up * (0.007f + i * 0.016f), new Vector3(0.21f, 0.006f, 0.21f), mat);
        }

        /// <summary>A simple mug (cylinder + handle) standing on 'basePos', handle to the side.</summary>
        static void Mug(Transform parent, Vector3 basePos, Material mat)
        {
            Primitive("Mug", PrimitiveType.Cylinder, parent, basePos + Vector3.up * 0.05f, new Vector3(0.08f, 0.05f, 0.08f), mat);
            Primitive("Handle", PrimitiveType.Cube, parent, basePos + new Vector3(0.05f, 0.05f, 0f), new Vector3(0.02f, 0.06f, 0.015f), mat);
        }

        /// <summary>Replace materials of an already placed Kenney model by name (like the map in Kenney()).</summary>
        static void SetMaterials(GameObject go, Dictionary<string, Material> map)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    if (map.TryGetValue(mats[i].name.ToLowerInvariant(), out var m)) { mats[i] = m; changed = true; }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        /// <summary>
        /// Lines up Kenney models side by side along a wall (back against the wall) from 'start' toward 'along',
        /// stopping before 'limit'. 'intoRoom' points away from the wall; wallCoord = the wall's inner x or z.
        /// </summary>
        static List<GameObject> KenneyRow(Transform parent, string[] models, float y, Vector3 along, Vector3 intoRoom,
            float start, float limit, float wallCoord, float facingYaw, Fit fit, float size, Dictionary<string, Material> map)
        {
            var placed = new List<GameObject>();
            float sign = Vector3.Dot(along, Vector3.right) + Vector3.Dot(along, Vector3.forward); // +1 or -1
            float cursor = start * sign;
            float wallPlane = wallCoord * (Vector3.Dot(intoRoom, Vector3.right) + Vector3.Dot(intoRoom, Vector3.forward));
            foreach (var model in models)
            {
                var go = Kenney(model, parent, new Vector3(0f, y, 0f), facingYaw, fit, size, map);
                var b = WorldBounds(go);
                float extA = Mathf.Abs(along.x) * b.extents.x + Mathf.Abs(along.z) * b.extents.z;
                if (cursor + 2f * extA > limit * sign + 0.001f) { Object.DestroyImmediate(go); break; }
                float extI = Mathf.Abs(intoRoom.x) * b.extents.x + Mathf.Abs(intoRoom.z) * b.extents.z;
                float shiftA = cursor - (Vector3.Dot(b.center, along) - extA);
                float shiftI = wallPlane - (Vector3.Dot(b.center, intoRoom) - extI);
                go.transform.position += along * shiftA + intoRoom * shiftI;
                cursor += 2f * extA;
                placed.Add(go);
            }
            return placed;
        }

        /// <summary>Back of the object against the wall, centred at 'alongCoord' along the wall.</summary>
        static void AlignOnWall(GameObject go, Vector3 along, float alongCoord, Vector3 intoRoom, float wallCoord)
        {
            var b = WorldBounds(go);
            float wallPlane = wallCoord * (Vector3.Dot(intoRoom, Vector3.right) + Vector3.Dot(intoRoom, Vector3.forward));
            float extI = Mathf.Abs(intoRoom.x) * b.extents.x + Mathf.Abs(intoRoom.z) * b.extents.z;
            float shiftI = wallPlane - (Vector3.Dot(b.center, intoRoom) - extI);
            float shiftA = alongCoord - Vector3.Dot(b.center, along);
            go.transform.position += intoRoom * shiftI + along * shiftA;
        }

        /// <summary>Small Kenney object standing on top of row[index].</summary>
        static void OnTop(Transform parent, List<GameObject> row, int index, string model, Fit fit, float size)
        {
            if (index >= row.Count) return;
            var b = WorldBounds(row[index]);
            float yaw = row[index].transform.eulerAngles.y - 180f; // same facing as the cabinet
            Kenney(model, parent, new Vector3(b.center.x, b.max.y, b.center.z), yaw, fit, size);
        }

        /// <summary>White rectangular tiles (15 × 7.5 cm, light grey joints) on a wall. pos = wall point (floor), yaw = facing into the room.</summary>
        static void Backsplash(Transform parent, string name, Vector3 pos, float yaw, float width, float fromY, float toY)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            group.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            float height = toY - fromY;
            // One box with a tiled texture (one texture tile = 30 × 30 cm) instead of hundreds of tile objects.
            var mat = TiledTextureMat($"K2_{name}", "K2_SubwayTile", MakeSubwayTileTexture,
                new Vector2(width / 0.3f, height / 0.3f), 0.55f);
            Box("Tiles", group, new Vector3(0f, fromY + height / 2f, 0f), new Vector3(width, height, 0.01f), mat, collider: false);
        }

        // ---------- Procedural textures (saved as PNG in Art/Blockout, made once) ----------

        /// <summary>Oak parquet: planks 15 cm wide, 1.2 m long, two close tones. One texture tile = 1.2 × 0.6 m.</summary>
        static Material OakParquetMat(float sizeX, float sizeZ)
        {
            return TiledTextureMat("K2_OakParquet", "K2_OakParquet", MakeParquetTexture, new Vector2(sizeX / 1.2f, sizeZ / 0.6f), 0.3f);
        }

        /// <summary>Plain wood grain (counter tops, tables), tinted by the material colour.</summary>
        static Material WoodGrainMat(string name, Color color)
        {
            string matPath = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat != null) return mat;
            mat = TiledTextureMat(name, "K2_WoodGrain", MakeGrainTexture, Vector2.one, 0.35f);
            mat.SetColor("_BaseColor", color * 1.35f); // the grain texture is mid-grey: brings it back to 'color'
            mat.color = color * 1.35f;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material TiledTextureMat(string matName, string texName, System.Func<Texture2D> make, Vector2 tiling, float smoothness)
        {
            string matPath = $"{MaterialsFolder}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat != null) return mat;

            string texPath = $"{MaterialsFolder}/{texName}.png";
            if (!File.Exists(texPath))
            {
                var gen = make();
                File.WriteAllBytes(texPath, gen.EncodeToPNG());
                Object.DestroyImmediate(gen);
                AssetDatabase.ImportAsset(texPath);
                if (AssetImporter.GetAtPath(texPath) is TextureImporter imp)
                {
                    imp.wrapMode = TextureWrapMode.Repeat;
                    imp.anisoLevel = 4;
                    imp.SaveAndReimport();
                }
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            mat = new Material(LitShader());
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
            mat.SetTextureScale("_BaseMap", tiling);
            mat.mainTextureScale = tiling;
            mat.SetFloat("_Smoothness", smoothness);
            AssetDatabase.CreateAsset(mat, matPath);
            return mat;
        }

        static Texture2D MakeParquetTexture()
        {
            const int W = 1024, H = 512, rows = 4;           // 1.2 m × 0.6 m, 4 planks of 15 cm
            var a = new Color(0.72f, 0.56f, 0.40f);
            var b = new Color(0.68f, 0.52f, 0.37f);
            var tex = new Texture2D(W, H, TextureFormat.RGB24, true);
            var px = new Color32[W * H];
            float rowH = H / (float)rows;
            for (int y = 0; y < H; y++)
            {
                int row = Mathf.Min(rows - 1, (int)(y / rowH));
                int offset = (int)(Hash01(row * 13 + 5) * W);  // staggered plank ends
                float gy = y - row * rowH;
                for (int x = 0; x < W; x++)
                {
                    int xs = (x + offset) % W;
                    float seed = Hash01(row * 29 + 3);
                    var c = Color.Lerp(a, b, seed) * (0.97f + 0.06f * Hash01(row * 7 + 11));
                    float grain = Mathf.Sin(gy * 0.9f + 1.6f * Mathf.Sin(2f * Mathf.PI * xs / W * 3f + seed * 5f) + seed * 8f);
                    c *= 0.95f + 0.05f * grain;
                    if (gy < 1.5f || xs < 2) c *= 0.7f;          // joints
                    c.a = 1f;
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>Mid-grey wood grain (tinted by the material colour).</summary>
        static Texture2D MakeGrainTexture()
        {
            const int S = 512;
            var tex = new Texture2D(S, S, TextureFormat.RGB24, true);
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float wave = Mathf.Sin(y * 0.12f + 2.5f * Mathf.Sin(2f * Mathf.PI * x / S * 2f) + 1.3f * Mathf.Sin(2f * Mathf.PI * x / S * 5f));
                    float v = 0.74f + 0.05f * wave + 0.02f * Mathf.Sin(y * 0.9f);
                    px[y * S + x] = new Color(v, v, v, 1f);
                }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>White subway tiles 15 × 7.5 cm in running bond, light grey joints. One texture tile = 30 × 30 cm.</summary>
        static Texture2D MakeSubwayTileTexture()
        {
            const int S = 512;                      // 30 cm → 512 px
            float tileW = S / 2f, tileH = S / 4f, joint = 4f;
            var tile = new Color(0.97f, 0.97f, 0.95f);
            var grout = new Color(0.86f, 0.86f, 0.84f);
            var tex = new Texture2D(S, S, TextureFormat.RGB24, true);
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int row = (int)(y / tileH);
                float shift = (row % 2 == 1) ? tileW / 2f : 0f;
                float ly = y - row * tileH;
                for (int x = 0; x < S; x++)
                {
                    float lx = (x + shift) % tileW;
                    bool isJoint = ly < joint || lx < joint;
                    var c = isJoint ? grout : tile;
                    if (!isJoint && (ly < joint + 3f || lx < joint + 3f)) c *= 0.97f; // soft edge
                    c.a = 1f;
                    px[y * S + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        // =====================================================================
        // 04 Results (summary for the patient + full report for the therapist + send)
        // =====================================================================

        static void BuildResultsContent(Ctx ctx)
        {
            // Patient sits a bit back from the room centre, facing north toward the summary.
            var seat = CreatePoint("SeatPoint", null, new Vector3(0f, 0f, -0.6f), 0f);
            CreateRig(ctx, seat);

            // A little calm decor (no colliders matter here: nothing to grab).
            var decor = new GameObject("Decor").transform;
            Kenney("pottedPlant", decor, new Vector3(-2.0f, 0f, 1.6f), 180f, Fit.Height, 1.1f);
            Kenney("pottedPlant", decor, new Vector3(2.0f, 0f, 1.6f), 180f, Fit.Height, 1.1f);
            Kenney("loungeChair", decor, new Vector3(0f, 0f, -0.9f), 0f, Fit.Width, 0.95f,
                Map(("carpet", Mat("LR_ChairFabric", new Color(0.80f, 0.60f, 0.33f))), ("wood", Mat("LR_Wood", new Color(0.62f, 0.43f, 0.27f)))));

            var noor = CreateNoorAvatar(new Vector3(-0.85f, 1.35f, 0.55f), NoorLinesSetup.GetOrCreateLibrary());

            // ---------- Summary board (1.0 × 0.7 m, ~1.35 m in front of the eyes) ----------
            var go = new GameObject("ResultsScreen");
            go.transform.position = new Vector3(0.05f, 1.25f, 0.75f);
            var results = go.AddComponent<ResultsScreen>();
            var canvas = WorldCanvas("Canvas", go.transform, Vector3.zero, Quaternion.identity, new Vector2(1000, 700), true);
            var bg = Panel("Background", canvas.transform, new Vector2(1000, 700));
            bg.GetComponent<Image>().color = new Color(0.06f, 0.1f, 0.17f, 0.93f);

            var title = UIText("Title", canvas.transform, "ملخص جلستك اليوم", new Vector2(0f, 285f), new Vector2(940, 90), 56);
            title.color = new Color(1f, 0.85f, 0.4f);

            // Four metric cards, right to left (Arabic reading order).
            string[] labels = { "التمارين المكتملة", "النقاط", "المدة", "أفضل رفع للذراع" };
            var values = new ArabicText[4];
            for (int i = 0; i < 4; i++)
            {
                float x = 345f - i * 230f;
                var card = Panel($"Card_{i + 1}", canvas.transform, new Vector2(210, 160));
                card.anchoredPosition = new Vector2(x, 120f);
                card.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
                var v = UIText("Value", card, "-", new Vector2(0f, 22f), new Vector2(200, 80), 60);
                values[i] = v.GetComponent<ArabicText>();
                var l = UIText("Label", card, labels[i], new Vector2(0f, -48f), new Vector2(200, 50), 28);
                l.color = new Color(0.75f, 0.82f, 0.9f);
            }
            var rooms = UIText("Rooms", canvas.transform, "", new Vector2(0f, -20f), new Vector2(940, 60), 36);
            rooms.color = new Color(0.62f, 0.9f, 0.68f);

            // Buttons (ray + trigger), right to left. Right = main action.
            var btnSize = new Vector2(180, 100);
            var report = UIButton("Btn_FullReport", canvas.transform, "التقرير الكامل", new Vector2(384f, -150f), btnSize, results.ToggleFullReport);
            var send = UIButton("Btn_SendTherapist", canvas.transform, "أرسله للأخصائي", new Vector2(192f, -150f), btnSize, results.SendToTherapist);
            send.GetComponent<Image>().color = new Color(0.25f, 0.62f, 0.45f);
            var motion = UIButton("Btn_Motion", canvas.transform, "حركتي", new Vector2(0f, -150f), btnSize, results.ToggleMotionReplay);
            motion.GetComponent<Image>().color = new Color(0.45f, 0.35f, 0.7f);
            var export = UIButton("Btn_ExportExcel", canvas.transform, "تصدير إكسل", new Vector2(-192f, -150f), btnSize, results.ExportExcel);
            export.GetComponent<Image>().color = new Color(0.2f, 0.5f, 0.32f);
            var listen = UIButton("Btn_ReadAgain", canvas.transform, "اسمع الملخص", new Vector2(-384f, -150f), btnSize, results.ReadSummaryAgain);
            listen.GetComponent<Image>().color = new Color(0.35f, 0.4f, 0.5f);
            foreach (var b in new[] { report, send, motion, export, listen })
            {
                var label = b.GetComponentInChildren<TMP_Text>();
                label.fontSize = 34;
                label.enableAutoSizing = true;
                label.fontSizeMin = 22;
                label.fontSizeMax = 34;
            }

            var status = UIText("Status", canvas.transform, "", new Vector2(0f, -268f), new Vector2(940, 60), 30);
            status.color = new Color(1f, 0.85f, 0.55f);

            // Full report appears to the right of the board, turned toward the patient.
            var anchor = CreatePoint("ReportAnchor", go.transform, new Vector3(1.0f, 0f, -0.3f), 0f);

            var so = new SerializedObject(results);
            Ref(so, "title", title.GetComponent<ArabicText>());
            Ref(so, "tasksValue", values[0]);
            Ref(so, "xpValue", values[1]);
            Ref(so, "minutesValue", values[2]);
            Ref(so, "bestValue", values[3]);
            Ref(so, "roomsLine", rooms.GetComponent<ArabicText>());
            Ref(so, "statusLine", status.GetComponent<ArabicText>());
            Ref(so, "reportButtonLabel", report.GetComponentInChildren<ArabicText>());
            Ref(so, "sendButtonLabel", send.GetComponentInChildren<ArabicText>());
            Ref(so, "motionButtonLabel", motion.GetComponentInChildren<ArabicText>());
            Ref(so, "noor", noor);
            Ref(so, "reportAnchor", anchor);
            Ref(so, "xrOrigin", ctx.origin);
            Ref(so, "seatPoint", seat);
            Ref(so, "fader", ctx.fader);
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        // =====================================================================
        // 02 Garden (G1 water the plants, G2 pick the dates, G3 feed the birds)
        // Owner of the garden tasks: Manal (CLAUDE.md). This only builds the scene and wires the scripts.
        // =====================================================================

        static void BuildGardenContent(Ctx ctx)
        {
            CreateGardenSurroundings(ctx.root);

            var overview = CreatePoint("OverviewPoint", null, new Vector3(0f, 0f, -1.5f), 0f);
            CreateRig(ctx, overview);
            CreateRestScreen();
            CreateNoorAvatar(new Vector3(-0.6f, 1.45f, -1.0f), NoorLinesSetup.GetOrCreateLibrary());

            var stations = new List<TaskStation> { BuildG1(ctx), BuildG2(ctx), BuildG3(ctx) };

            // Garden gate to the bedroom: north side.
            CreateDoor(ctx.root, new Vector3(0f, 0f, RoomDepth / 2f - 0.03f), 0f);
            // A little to the right: straight ahead it hid behind the bird station (G3) and its marker.
            var door = CreateMarker("DoorMarker_Bedroom", null, new Vector3(0.65f, 1.55f, 1.6f), "غرفة النوم");
            CreateRoomFlow(ctx, overview, stations, door, "غرفة النوم", "03_Bedroom");
        }

        /// <summary>Sun with shadows, sky, grass, low fence around the 5 × 4 m garden, palms and plants.</summary>
        static void CreateGardenSurroundings(Transform root)
        {
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.95f, 0.85f);
            sun.intensity = 1.2f;
            sun.shadows = LightShadows.Soft; // no ceiling outside
            sun.transform.rotation = Quaternion.Euler(50f, -35f, 0f);

            var sky = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            if (sky != null) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.55f, 0.6f, 0.5f);
            RenderSettings.ambientGroundColor = new Color(0.3f, 0.33f, 0.22f);

            Box("Ground", root, new Vector3(0f, -0.05f, 0f), new Vector3(30f, 0.1f, 30f), Mat("G_Grass", new Color(0.42f, 0.64f, 0.32f)));
            Box("Path", root, new Vector3(0f, 0.002f, 0f), new Vector3(0.9f, 0.004f, RoomDepth), Mat("G_Path", new Color(0.8f, 0.72f, 0.58f)), collider: false);

            // Low fence; the gate (door) is in the middle of the north side.
            var fenceMat = Mat("G_Fence", new Color(0.93f, 0.9f, 0.84f));
            var fence = new GameObject("Fence").transform;
            fence.SetParent(root, false);
            float w = RoomWidth / 2f, d = RoomDepth / 2f;
            FenceSide(fence, new Vector3(-w, 0f, -d), new Vector3(w, 0f, -d), fenceMat);
            FenceSide(fence, new Vector3(-w, 0f, -d), new Vector3(-w, 0f, d), fenceMat);
            FenceSide(fence, new Vector3(w, 0f, -d), new Vector3(w, 0f, d), fenceMat);
            FenceSide(fence, new Vector3(-w, 0f, d), new Vector3(-0.5f, 0f, d), fenceMat);
            FenceSide(fence, new Vector3(0.5f, 0f, d), new Vector3(w, 0f, d), fenceMat);

            // Decoration outside the fence and in the corners.
            var decor = new GameObject("Decor").transform;
            decor.SetParent(root, false);
            var trunk = Mat("G_Trunk", new Color(0.5f, 0.36f, 0.22f));
            var leaf = Mat("G_Leaf", new Color(0.3f, 0.55f, 0.25f));
            DecorPalm(decor, new Vector3(-4f, 0f, 3f), 4.5f, trunk, leaf);
            DecorPalm(decor, new Vector3(4.2f, 0f, 2.4f), 5f, trunk, leaf);
            DecorPalm(decor, new Vector3(-3.6f, 0f, -3.2f), 4f, trunk, leaf);
            DecorPalm(decor, new Vector3(3.8f, 0f, -3.4f), 4.6f, trunk, leaf);
            DecorPalm(decor, new Vector3(1.2f, 0f, 5.5f), 5.5f, trunk, leaf);
            Kenney("bench", decor, new Vector3(-1.5f, 0f, -1.7f), 0f, Fit.Width, 1.2f);
            Kenney("pottedPlant", decor, new Vector3(-2.2f, 0f, 1.7f), 180f, Fit.Height, 1.0f);
            Kenney("pottedPlant", decor, new Vector3(2.2f, 0f, 1.7f), 180f, Fit.Height, 1.0f);
            Kenney("pottedPlant", decor, new Vector3(2.2f, 0f, -1.7f), 0f, Fit.Height, 0.9f);
        }

        static void FenceSide(Transform parent, Vector3 a, Vector3 b, Material mat)
        {
            float len = Vector3.Distance(a, b);
            int posts = Mathf.Max(2, Mathf.CeilToInt(len / 0.5f) + 1);
            for (int i = 0; i < posts; i++)
                Box("Post", parent, Vector3.Lerp(a, b, i / (posts - 1f)) + Vector3.up * 0.4f, new Vector3(0.06f, 0.8f, 0.06f), mat, collider: false);
            var rot = Quaternion.LookRotation(b - a);
            foreach (float h in new[] { 0.3f, 0.65f })
                Box("Rail", parent, (a + b) / 2f + Vector3.up * h, new Vector3(0.03f, 0.06f, len), mat, collider: false).transform.rotation = rot;
        }

        static void DecorPalm(Transform parent, Vector3 pos, float height, Material trunk, Material leaf)
        {
            Primitive("PalmTrunk", PrimitiveType.Cylinder, parent, pos + Vector3.up * height / 2f, new Vector3(0.22f, height / 2f, 0.22f), trunk);
            PalmCrown(parent, pos + Vector3.up * height, 1.6f, leaf);
        }

        /// <summary>8 drooping fronds around localPos.</summary>
        static void PalmCrown(Transform parent, Vector3 localPos, float size, Material leaf)
        {
            var crown = CreatePoint("Crown", parent, localPos, 0f);
            for (int i = 0; i < 8; i++)
            {
                var frond = new GameObject("Frond").transform;
                frond.SetParent(crown, false);
                frond.localRotation = Quaternion.Euler(25f, i * 45f, 0f);
                Box("Leaf", frond, new Vector3(0f, 0f, size * 0.5f), new Vector3(size * 0.16f, 0.02f, size), leaf, collider: false);
            }
        }

        /// <summary>G1 water the plants – watering can, 3 pots with plants and markers, water stream.</summary>
        static TaskStation BuildG1(Ctx ctx)
        {
            var st = CreateStationBase("Station_G1", "سقي النباتات", new Vector3(-1.3f, 0f, 0.6f), 0f,
                out var root, out var marker, out var stationUI, out var seat);
            CreateTable(root, "GardenTable", 1.2f, 0.6f, false, Mat("G_TableWood", new Color(0.6f, 0.45f, 0.3f)));

            var terracotta = Mat("G_Terracotta", new Color(0.78f, 0.42f, 0.26f));
            var soil = Mat("G_Soil", new Color(0.3f, 0.2f, 0.12f));
            var leaf = Mat("G_Leaf", new Color(0.3f, 0.55f, 0.25f));
            var ringMat = TransparentMat("Marker", new Color(1f, 1f, 1f, 0.35f));
            const float potH = 0.14f;
            var pots = new Transform[3];
            var plants = new Transform[3];
            var rings = new Renderer[3];
            for (int i = 0; i < 3; i++)
            {
                var basePos = new Vector3(-0.3f + 0.3f * i, TableHeight, TableGap + 0.4f);
                Primitive($"Pot_{i + 1}", PrimitiveType.Cylinder, root, basePos + Vector3.up * potH / 2f,
                    new Vector3(0.16f, potH / 2f, 0.16f), terracotta, keepCollider: true);
                Primitive($"Soil_{i + 1}", PrimitiveType.Cylinder, root, basePos + Vector3.up * (potH - 0.012f),
                    new Vector3(0.14f, 0.004f, 0.14f), soil);
                pots[i] = CreatePoint($"PotOpening_{i + 1}", root, basePos + Vector3.up * potH, 0f);

                var plant = CreatePoint($"Plant_{i + 1}", root, basePos + Vector3.up * (potH - 0.01f), 0f);
                Primitive("Stem", PrimitiveType.Cylinder, plant, new Vector3(0f, 0.06f, 0f), new Vector3(0.012f, 0.06f, 0.012f), leaf);
                Primitive("Leaves", PrimitiveType.Sphere, plant, new Vector3(0f, 0.13f, 0f), new Vector3(0.11f, 0.08f, 0.11f), leaf);
                Primitive("Leaves2", PrimitiveType.Sphere, plant, new Vector3(0.03f, 0.1f, 0.02f), new Vector3(0.07f, 0.05f, 0.07f), leaf);
                plants[i] = plant;

                rings[i] = Primitive($"PotMarker_{i + 1}", PrimitiveType.Cylinder, root, basePos + Vector3.up * (potH + 0.01f),
                    new Vector3(0.22f, 0.002f, 0.22f), ringMat).GetComponent<Renderer>();
            }

            // Watering can: forward (+Z) = spout. The task puts it on the unaffected side at start.
            var canMat = Mat("G_Can", new Color(0.25f, 0.6f, 0.45f));
            var can = CreateGrabbable("WateringCan", root, new Vector3(0.32f, TableHeight + 0.001f, TableGap + 0.15f), PrimitiveType.Cylinder,
                new Vector3(0.12f, 0.08f, 0.12f), 0.08f, new Vector3(1f, 2f, 1f), canMat, 0.5f);
            var spoutPipe = Primitive("Spout", PrimitiveType.Cylinder, can.transform, new Vector3(0f, 0.11f, 0.1f),
                new Vector3(0.025f, 0.07f, 0.025f), canMat);
            spoutPipe.transform.localRotation = Quaternion.Euler(50f, 0f, 0f);
            Box("Handle", can.transform, new Vector3(0f, 0.185f, -0.02f), new Vector3(0.02f, 0.02f, 0.1f), canMat, collider: false);
            var tip = CreatePoint("SpoutTip", can.transform, new Vector3(0f, 0.16f, 0.16f), 0f);

            var line = new GameObject("WaterStream").AddComponent<LineRenderer>();
            line.transform.SetParent(root, false);
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.widthMultiplier = 0.012f;
            line.sharedMaterial = UnlitMat("G_Water", new Color(0.55f, 0.8f, 1f));
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.enabled = false;

            var task = CreateTaskObject<WaterPlantsTask>(root, "G1_WaterPlants", ctx, "G1", "سقي النباتات",
                out var filter, out var sound, out var so);
            Ref(so, "can", can);
            Ref(so, "spout", tip);
            RefList(so, "pots", pots);
            RefList(so, "plants", plants);
            RefList(so, "potMarkers", rings);
            Ref(so, "stream", line);
            Ref(so, "selectFilter", filter);
            Ref(so, "pourSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        /// <summary>G2 pick the dates – palm crown with 3 hanging bunches (moved at runtime), basket on a stool.</summary>
        static TaskStation BuildG2(Ctx ctx)
        {
            var st = CreateStationBase("Station_G2", "قطف التمر", new Vector3(1.3f, 0f, 0.6f), 0f,
                out var root, out var marker, out var stationUI, out var seat);

            // Basket on a stool in front of the patient (no table: the palm trunk goes down behind it).
            var wicker = Mat("G_Wicker", new Color(0.72f, 0.55f, 0.32f));
            Box("Stool", root, new Vector3(0f, 0.25f, 0.4f), new Vector3(0.42f, 0.5f, 0.34f), Mat("G_TableWood", new Color(0.6f, 0.45f, 0.3f)));
            var basketRoot = CreatePoint("Basket", root, new Vector3(0f, 0.5f, 0.4f), 0f);
            Box("Bottom", basketRoot, new Vector3(0f, 0.01f, 0f), new Vector3(0.36f, 0.02f, 0.28f), wicker);
            Box("Side_Front", basketRoot, new Vector3(0f, 0.08f, -0.14f), new Vector3(0.36f, 0.14f, 0.015f), wicker);
            Box("Side_Back", basketRoot, new Vector3(0f, 0.08f, 0.14f), new Vector3(0.36f, 0.14f, 0.015f), wicker);
            Box("Side_Left", basketRoot, new Vector3(-0.18f, 0.08f, 0f), new Vector3(0.015f, 0.14f, 0.28f), wicker);
            Box("Side_Right", basketRoot, new Vector3(0.18f, 0.08f, 0f), new Vector3(0.015f, 0.14f, 0.28f), wicker);

            // Palm rig (pivot = top of the middle bunch). DatesTask moves it to the level's shoulder lift.
            var palmLocal = new Vector3(0.35f, 1.5f, 0.55f);
            var palmRig = CreatePoint("PalmRig", root, palmLocal, 0f);
            PalmCrown(palmRig, new Vector3(0f, 0.1f, 0.3f), 1.1f, Mat("G_Leaf", new Color(0.3f, 0.55f, 0.25f)));
            // Trunk behind the bunches, long enough to reach below the floor at any height.
            Primitive("Trunk", PrimitiveType.Cylinder, palmRig, new Vector3(0f, 0.1f - 2f, 0.3f), new Vector3(0.18f, 2f, 0.18f),
                Mat("G_Trunk", new Color(0.5f, 0.36f, 0.22f)));

            var dateMat = Mat("G_Dates", new Color(0.62f, 0.32f, 0.12f));
            var stalkMat = Mat("G_Stalk", new Color(0.85f, 0.65f, 0.25f));
            var bunches = new XRGrabInteractable[3];
            for (int i = 0; i < 3; i++)
            {
                // Pivot at the bottom: top of the bunch = palmRig height.
                var local = palmLocal + new Vector3(-0.13f + 0.13f * i, -0.16f, 0f);
                var b = CreateGrabbable($"DateBunch_{i + 1}", root, local, PrimitiveType.Capsule,
                    new Vector3(0.09f, 0.08f, 0.09f), 0.08f, new Vector3(1f, 2f, 1f), dateMat, 0.3f);
                Primitive("Stalk", PrimitiveType.Cylinder, b.transform, new Vector3(0f, 0.18f, 0f), new Vector3(0.012f, 0.03f, 0.012f), stalkMat);
                b.GetComponent<Rigidbody>().isKinematic = true; // hangs until picked
                bunches[i] = b;
            }

            var basket = CreateDropZone("BasketZone", basketRoot, new Vector3(0f, 0.02f, 0f), new Vector3(0.34f, 0.18f, 0.26f),
                bunches.Select(b => b.GetComponent<Rigidbody>()).ToArray(), 0.5f,
                new Vector3(0.3f, 0.002f, 0.22f));

            var task = CreateTaskObject<PickDatesTask>(root, "G2_PickDates", ctx, "G2", "قطف التمر",
                out var filter, out var sound, out var so);
            RefList(so, "bunches", bunches);
            Ref(so, "palmRig", palmRig);
            Ref(so, "basket", basket);
            Ref(so, "selectFilter", filter);
            Ref(so, "dropSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        /// <summary>G3 feed the birds – bird house on a pole, bird, seeds, hold marker.</summary>
        static TaskStation BuildG3(Ctx ctx)
        {
            var st = CreateStationBase("Station_G3", "إطعام العصافير", new Vector3(0f, 0f, -0.3f), 0f,
                out var root, out var marker, out var stationUI, out var seat);

            var wood = Mat("G_TableWood", new Color(0.6f, 0.45f, 0.3f));
            var houseMat = Mat("G_BirdHouse", new Color(0.85f, 0.55f, 0.35f));
            var dark = Mat("G_Dark", new Color(0.12f, 0.1f, 0.08f));
            var hx = -0.45f;
            Primitive("Pole", PrimitiveType.Cylinder, root, new Vector3(hx, 0.65f, 1.0f), new Vector3(0.05f, 0.65f, 0.05f), wood);
            Box("BirdHouse", root, new Vector3(hx, 1.42f, 1.0f), new Vector3(0.22f, 0.24f, 0.2f), houseMat);
            Box("Roof", root, new Vector3(hx, 1.56f, 1.0f), new Vector3(0.28f, 0.03f, 0.26f), wood);
            Primitive("Hole", PrimitiveType.Cylinder, root, new Vector3(hx, 1.45f, 0.899f), new Vector3(0.06f, 0.002f, 0.06f), dark)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Primitive("PerchStick", PrimitiveType.Cylinder, root, new Vector3(hx, 1.36f, 0.87f), new Vector3(0.012f, 0.04f, 0.012f), wood)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var perch = CreatePoint("Perch", root, new Vector3(hx, 1.366f, 0.86f), 180f);

            // Bird (pivot = feet), facing the patient.
            var bird = CreatePoint("Bird", root, perch.localPosition, 180f);
            var yellow = Mat("G_Bird", new Color(0.98f, 0.82f, 0.25f));
            Primitive("Body", PrimitiveType.Sphere, bird, new Vector3(0f, 0.035f, 0f), new Vector3(0.06f, 0.055f, 0.085f), yellow);
            Primitive("Head", PrimitiveType.Sphere, bird, new Vector3(0f, 0.075f, 0.035f), Vector3.one * 0.045f, yellow);
            Box("Beak", bird, new Vector3(0f, 0.073f, 0.062f), new Vector3(0.012f, 0.012f, 0.022f), Mat("G_Beak", new Color(1f, 0.5f, 0.1f)), collider: false);
            Primitive("EyeL", PrimitiveType.Sphere, bird, new Vector3(-0.016f, 0.082f, 0.05f), Vector3.one * 0.008f, dark);
            Primitive("EyeR", PrimitiveType.Sphere, bird, new Vector3(0.016f, 0.082f, 0.05f), Vector3.one * 0.008f, dark);
            var wingMat = Mat("G_Wing", new Color(0.85f, 0.62f, 0.15f));
            Primitive("WingL", PrimitiveType.Sphere, bird, new Vector3(-0.032f, 0.04f, -0.005f), new Vector3(0.015f, 0.035f, 0.065f), wingMat);
            Primitive("WingR", PrimitiveType.Sphere, bird, new Vector3(0.032f, 0.04f, -0.005f), new Vector3(0.015f, 0.035f, 0.065f), wingMat);
            Box("Tail", bird, new Vector3(0f, 0.04f, -0.055f), new Vector3(0.035f, 0.008f, 0.04f), wingMat, collider: false);

            // Seeds on the palm (follow the hand while the task runs).
            var seeds = CreatePoint("Seeds", root, new Vector3(0f, 0.9f, 0.4f), 0f);
            var seedMat = Mat("G_Seed", new Color(0.9f, 0.82f, 0.6f));
            for (int i = 0; i < 7; i++)
            {
                float a = i * Mathf.PI * 2f / 7f;
                Primitive("Seed", PrimitiveType.Sphere, seeds, new Vector3(Mathf.Cos(a) * 0.022f * (i % 2 + 1), 0.004f, Mathf.Sin(a) * 0.022f * (i % 2 + 1)),
                    new Vector3(0.01f, 0.006f, 0.014f), seedMat);
            }

            var holdMarker = Primitive("HoldMarker", PrimitiveType.Cylinder, root, new Vector3(0.15f, 0.85f, 0.4f),
                new Vector3(0.18f, 0.002f, 0.18f), TransparentMat("Marker", new Color(1f, 1f, 1f, 0.35f))).GetComponent<Renderer>();

            var task = CreateTaskObject<FeedBirdsTask>(root, "G3_FeedBirds", ctx, "G3", "إطعام العصافير",
                out _, out var sound, out var so);
            Ref(so, "bird", bird);
            Ref(so, "perch", perch);
            Ref(so, "seeds", seeds);
            Ref(so, "holdMarker", holdMarker);
            Ref(so, "chirp", sound);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        // =====================================================================
        // 03 Bedroom (B1 sort the pills, B2 open the curtains, B3 unlock the wardrobe)
        // Owner of the bedroom tasks: Seham (CLAUDE.md). This only builds the scene and wires the scripts.
        // =====================================================================

        static void BuildBedroomContent(Ctx ctx)
        {
            // Same warm window light and shell as the living room (window on the west wall), bedroom colours.
            CreateLivingRoomLighting();
            CreateLivingRoomShell(ctx.root, Mat("BR_Wall", new Color(0.8f, 0.85f, 0.9f)));

            var furniture = new GameObject("Furniture").transform;
            var wood = Mat("LR_Wood", new Color(0.62f, 0.43f, 0.27f));
            var bedMap = Map(("wood", wood), ("carpet", Mat("BR_Blanket", new Color(0.45f, 0.58f, 0.75f))));
            var bed = Kenney("bedDouble", furniture, Vector3.zero, 0f, Fit.Width, 1.5f, bedMap);
            float bedZ = -RoomDepth / 2f + 0.03f + WorldBounds(bed).extents.z;
            bed.transform.position = new Vector3(-0.9f, 0f, bedZ);
            Kenney("sideTable", furniture, new Vector3(-2.05f, 0f, -1.75f), 0f, Fit.Width, 0.45f, Map(("wood", wood)));
            var nightstandTop = WorldBounds(furniture.GetChild(furniture.childCount - 1).gameObject).max.y;
            Kenney("lampRoundTable", furniture, new Vector3(-2.05f, nightstandTop, -1.75f), 0f, Fit.Height, 0.4f,
                Map(("lamp", EmissiveMat("LR_LampShade", new Color(1f, 0.9f, 0.72f), 1.2f))));
            PointLight("BedLampLight", new Vector3(-2.05f, nightstandTop + 0.35f, -1.75f), new Color(1f, 0.76f, 0.48f), 0.8f, 3f);
            Kenney("rugRectangle", furniture, new Vector3(0.2f, 0.002f, 0.1f), 0f, Fit.Width, 2.0f,
                Map(("carpet", Mat("BR_Rug", new Color(0.7f, 0.6f, 0.75f)))));
            Kenney("pottedPlant", furniture, new Vector3(2.15f, 0f, -1.7f), -90f, Fit.Height, 1.0f);
            PointLight("CeilingLight", new Vector3(0f, RoomHeight - 0.3f, 0f), new Color(1f, 0.88f, 0.7f), 1.5f, 6f);

            var overview = CreatePoint("OverviewPoint", null, new Vector3(0.2f, 0f, -1.6f), 0f);
            CreateRig(ctx, overview);
            CreateRestScreen();
            CreateNoorAvatar(new Vector3(-0.6f, 1.45f, 1.2f), NoorLinesSetup.GetOrCreateLibrary());

            var stations = new List<TaskStation> { BuildB1(ctx), BuildB2(ctx), BuildB3(ctx) };

            // Door to the results: north wall.
            CreateDoor(ctx.root, new Vector3(0f, 0f, RoomDepth / 2f - 0.03f), 0f);
            var door = CreateMarker("DoorMarker_Results", null, new Vector3(0f, 1.55f, 1.6f), "النتائج");
            CreateRoomFlow(ctx, overview, stations, door, "النتائج", "04_Results");
        }

        /// <summary>B1 sort the pills – dish with 3 pills, weekly pill box (7 day compartments, Sunday on the right).</summary>
        static TaskStation BuildB1(Ctx ctx)
        {
            var st = CreateStationBase("Station_B1", "ترتيب الأدوية", new Vector3(1.3f, 0f, -0.9f), 0f,
                out var root, out var marker, out var stationUI, out var seat);
            CreateTable(root, "Desk", 1.0f, 0.6f, false, Mat("LR_Wood", new Color(0.62f, 0.43f, 0.27f)));

            // Dish (centre point = top of the dish).
            var dishMat = Mat("BR_Dish", new Color(0.95f, 0.95f, 0.97f));
            var dishPos = new Vector3(0f, TableHeight, TableGap + 0.12f);
            Primitive("Dish", PrimitiveType.Cylinder, root, dishPos + Vector3.up * 0.006f, new Vector3(0.14f, 0.006f, 0.14f), dishMat);
            Box("DishFloor", root, dishPos + Vector3.up * 0.005f, new Vector3(0.12f, 0.01f, 0.12f), dishMat);
            var dish = CreatePoint("DishCentre", root, dishPos + Vector3.up * 0.012f, 0f);

            var pillMats = new[]
            {
                Mat("BR_PillRed", new Color(0.9f, 0.3f, 0.3f)),
                Mat("BR_PillBlue", new Color(0.3f, 0.5f, 0.95f)),
                Mat("BR_PillYellow", new Color(0.98f, 0.85f, 0.3f))
            };
            var offsets = new[] { new Vector3(-0.03f, 0f, 0f), new Vector3(0.03f, 0f, 0.015f), new Vector3(0f, 0f, -0.03f) };
            var pills = new XRGrabInteractable[3];
            for (int i = 0; i < 3; i++)
            {
                // Collider bigger than the pill so it can be picked (pill 1.8 × 1.2 × 2.6 cm, collider ≈ 3.6 × 2.4 × 3.9 cm).
                pills[i] = CreateGrabbable($"Pill_{i + 1}", root, dishPos + Vector3.up * 0.012f + offsets[i], PrimitiveType.Sphere,
                    new Vector3(0.018f, 0.012f, 0.026f), 0.006f, new Vector3(2f, 2f, 1.5f), pillMats[i], 0.02f);
            }
            var pillBodies = pills.Select(p => p.GetComponent<Rigidbody>()).ToArray();

            // Weekly pill box (moved by the task for the level).
            var box = CreatePoint("PillBox", root, new Vector3(0f, TableHeight, TableGap + 0.33f), 0f);
            var boxMat = Mat("BR_PillBox", new Color(0.85f, 0.9f, 0.95f));
            const float cw = 0.06f, wall = 0.004f, h = 0.035f, depth = 0.075f;
            float total = 7 * cw + 8 * wall;
            Box("Base", box, new Vector3(0f, 0.004f, 0f), new Vector3(total, 0.008f, depth), boxMat);
            Box("Wall_Front", box, new Vector3(0f, 0.008f + h / 2f, -depth / 2f + wall / 2f), new Vector3(total, h, wall), boxMat);
            Box("Wall_Back", box, new Vector3(0f, 0.008f + h / 2f, depth / 2f - wall / 2f), new Vector3(total, h, wall), boxMat);
            for (int k = 0; k < 8; k++)
                Box("Divider", box, new Vector3(-total / 2f + wall / 2f + k * (cw + wall), 0.008f + h / 2f, 0f), new Vector3(wall, h, depth), boxMat);

            string[] dayNames = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };
            var zones = new MultiDropZone[7];
            var glows = new GameObject[7];
            var labels = WorldCanvas("DayLabels", box, new Vector3(0f, 0.02f, -depth / 2f - 0.025f), Quaternion.Euler(50f, 0f, 0f),
                new Vector2(total * 1000f, 34f), false);
            var glowMat = TransparentMat("BR_TodayGlow", new Color(1f, 0.85f, 0.25f, 0.3f));
            for (int d = 0; d < 7; d++)
            {
                // Arabic reads right to left: Sunday is the right-most compartment.
                float x = total / 2f - wall - cw / 2f - d * (cw + wall);
                zones[d] = CreateDropZone($"Day_{d}_{dayNames[d]}", box, new Vector3(x, 0.008f, 0f), new Vector3(cw - 0.002f, 0.06f, depth - 0.01f),
                    pillBodies, 0.3f, new Vector3(cw - 0.004f, 0.002f, depth - 0.012f));
                glows[d] = Box("TodayGlow", zones[d].transform, new Vector3(0f, 0.05f, 0f), new Vector3(cw, 0.1f, depth), glowMat, collider: false);
                glows[d].SetActive(false);
                UIText($"Label_{d}", labels.transform, dayNames[d], new Vector2(x * 1000f, 0f), new Vector2(cw * 1000f + 4f, 30f), 12);
            }

            var task = CreateTaskObject<SortPillsTask>(root, "B1_SortPills", ctx, "B1", "ترتيب الأدوية",
                out var filter, out var sound, out var so);
            RefList(so, "pills", pills);
            Ref(so, "dish", dish);
            Ref(so, "pillBox", box);
            RefList(so, "dayZones", zones);
            RefList(so, "dayGlows", glows);
            Ref(so, "selectFilter", filter);
            Ref(so, "clickSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        /// <summary>B2 open the curtains – seat facing the west window; curtain, rail, edge handle, side marker (placed at runtime).</summary>
        static TaskStation BuildB2(Ctx ctx)
        {
            var st = CreateStationBase("Station_B2", "فتح الستائر", new Vector3(-1.95f, 0f, 0.3f), -90f,
                out var root, out var marker, out var stationUI, out var seat);
            // The wall is close in front of this seat: keep the marker and the back button inside the room.
            marker.transform.position = root.TransformPoint(new Vector3(0f, 1.95f, 0.2f));
            PlaceStationUI(root, stationUI, new Vector3(-0.55f, 1.05f, 0.35f));

            // Realistic curtain (placed for the patient at runtime, already in the room overview):
            // pleated linen cloth (CurtainCloth mesh), a second open panel, a dark wooden rod with knobs
            // and wall brackets (CurtainRod), and a pull wand down to the grab point.
            // Real window opening (glass of the Kenney window piece on the west wall).
            var glass = new Bounds();
            bool foundGlass = false;
            foreach (var r in ctx.root.GetComponentsInChildren<Renderer>())
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.name == "LR_Glass")
                    {
                        if (!foundGlass) { glass = r.bounds; foundGlass = true; } else glass.Encapsulate(r.bounds);
                        break;
                    }
            if (!foundGlass) glass = new Bounds(new Vector3(-RoomWidth / 2f, 1.5f, 0.3f), new Vector3(0.1f, 1.4f, 1.0f));

            var velvet = FabricMat("BR_CurtainVelvet", new Color(0.33f, 0.40f, 0.52f), 0.18f);   // dusty blue, soft sheen
            var sheer = FabricMat("BR_CurtainSheer", new Color(0.98f, 0.97f, 0.94f, 0.42f), 0.05f); // white voile
            var rodMat = Mat("BR_RodWood", new Color(0.30f, 0.21f, 0.14f));
            var brass = Mat("LR_Brass", new Color(0.85f, 0.68f, 0.3f));

            // Fixed rod above the window, 12 cm from the wall, wider than the window, with knobs and brackets.
            float wallX = -RoomWidth / 2f, rodX = wallX + 0.12f;
            float rodY = Mathf.Min(glass.max.y + 0.18f, RoomHeight - 0.1f);
            float rodZ0 = Mathf.Max(-RoomDepth / 2f + 0.1f, glass.min.z - 0.5f), rodZ1 = Mathf.Min(RoomDepth / 2f - 0.1f, glass.max.z + 0.5f);
            var rodGroup = new GameObject("CurtainRod").transform;
            rodGroup.SetParent(root, true);
            var rodBar = Primitive("Rod", PrimitiveType.Cylinder, rodGroup, Vector3.zero, Vector3.one, rodMat);
            rodBar.transform.SetPositionAndRotation(new Vector3(rodX, rodY, (rodZ0 + rodZ1) / 2f), Quaternion.Euler(90f, 0f, 0f));
            rodBar.transform.localScale = new Vector3(0.028f, (rodZ1 - rodZ0) / 2f, 0.028f);
            foreach (float z in new[] { rodZ0, rodZ1 })
            {
                var knob = Primitive("Knob", PrimitiveType.Sphere, rodGroup, Vector3.zero, new Vector3(0.06f, 0.06f, 0.06f), rodMat);
                knob.transform.position = new Vector3(rodX, rodY, z);
                var bracket = Box("Bracket", rodGroup, Vector3.zero, new Vector3(0.12f, 0.035f, 0.018f), rodMat, collider: false);
                bracket.transform.position = new Vector3((wallX + rodX) / 2f, rodY, z + (z < (rodZ0 + rodZ1) / 2f ? 0.12f : -0.12f));
            }

            // Sheer white voile behind, covering the whole window (never moves).
            var sheerGo = CurtainPanel("CurtainSheer", rodGroup, sheer);
            float sheerTop = rodY - 0.03f, sheerW = rodZ1 - rodZ0 - 0.2f;
            sheerGo.transform.SetPositionAndRotation(new Vector3(rodX - 0.05f, (sheerTop + 0.03f) / 2f, (rodZ0 + rodZ1) / 2f), Quaternion.Euler(0f, -90f, 0f));
            var sso = new SerializedObject(sheerGo.GetComponent<CurtainCloth>());
            Num(sso, "startWidth", sheerW);
            Num(sso, "startHeight", sheerTop - 0.03f);
            Num(sso, "startFabric", sheerW * 2.2f);
            Num(sso, "maxDepth", 0.05f);
            sso.FindProperty("folds").intValue = 18;
            sso.FindProperty("samplesPerFold").intValue = 6;
            sso.ApplyModifiedPropertiesWithoutUndo();

            // The two heavy panels (shaped by OpenCurtainTask), hanging from rings on the rod.
            var cloth = CurtainPanel("CurtainCloth", root, velvet, rodMat);
            var fixedPanel = CurtainPanel("CurtainFixed", root, velvet, rodMat);

            var wand = Primitive("PullWand", PrimitiveType.Cylinder, root, new Vector3(0f, 1.6f, 0.45f), new Vector3(0.016f, 0.5f, 0.016f), rodMat);

            var edge = new GameObject("CurtainEdge");
            edge.transform.SetParent(root, false);
            edge.transform.localPosition = new Vector3(0f, 1.1f, 0.45f);
            var col = edge.AddComponent<BoxCollider>();
            col.size = new Vector3(0.1f, 0.3f, 0.1f);
            var handle = edge.AddComponent<XRSimpleInteractable>();
            // Grip at the bottom of the wand (where the hand holds it).
            Primitive("WandGrip", PrimitiveType.Cylinder, edge.transform, Vector3.zero, new Vector3(0.03f, 0.09f, 0.03f), brass);

            var sideMarker = Primitive("SideMarker", PrimitiveType.Sphere, root, new Vector3(0.4f, 1.1f, 0.45f), Vector3.one * 0.12f,
                TransparentMat("Marker", new Color(1f, 1f, 1f, 0.35f))).GetComponent<Renderer>();

            var task = CreateTaskObject<OpenCurtainTask>(root, "B2_OpenCurtain", ctx, "B2", "فتح الستائر",
                out var filter, out var sound, out var so);
            Ref(so, "edgeHandle", handle);
            Ref(so, "curtainPanel", cloth.transform);
            Ref(so, "rodLine", rodBar.transform);
            Ref(so, "fixedPanel", fixedPanel.transform);
            Ref(so, "wand", wand.transform);
            Ref(so, "sideMarker", sideMarker);
            Ref(so, "selectFilter", filter);
            Ref(so, "slideSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        /// <summary>Empty GameObject with a CurtainCloth (its pleated mesh is made at runtime). ringMat = rings on the rod.</summary>
        static GameObject CurtainPanel(string name, Transform parent, Material mat, Material ringMat = null)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            var cloth = go.AddComponent<CurtainCloth>();
            if (ringMat != null)
            {
                var so = new SerializedObject(cloth);
                Ref(so, "ringMaterial", ringMat);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return go;
        }

        /// <summary>Matte fabric (low smoothness). Alpha below 1 = see-through (sheer voile).</summary>
        static Material FabricMat(string name, Color color, float smoothness)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var mat = color.a < 1f ? TransparentMat(name, color) : Mat(name, color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_SpecularHighlights", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>B3 unlock the wardrobe – wardrobe on the east wall, key in the right door, door on a hinge.</summary>
        static TaskStation BuildB3(Ctx ctx)
        {
            var st = CreateStationBase("Station_B3", "فتح الخزانة", new Vector3(1.5f, 0f, 1.0f), 90f,
                out var root, out var marker, out var stationUI, out var seat);
            marker.transform.position = root.TransformPoint(new Vector3(0f, 2.1f, 0.3f)); // above, in front of the wardrobe

            var body = Mat("BR_Wardrobe", new Color(0.82f, 0.72f, 0.6f));
            var doorMat = Mat("BR_WardrobeDoor", new Color(0.76f, 0.64f, 0.5f));
            var brass = Mat("LR_Brass", new Color(0.85f, 0.68f, 0.3f));
            var dark = Mat("G_Dark", new Color(0.12f, 0.1f, 0.08f));
            const float cx = 0.15f, ww = 0.9f, wh = 1.9f, front = 0.5f, depth = 0.5f, doorT = 0.03f;

            // Body reaches back to the east wall (seat x 1.5 + 1.0 = 2.5).
            Box("Wardrobe_Body", root, new Vector3(cx, wh / 2f, front + doorT + (depth - doorT) / 2f), new Vector3(ww, wh, depth - doorT), body);
            Box("Door_Left", root, new Vector3(cx - ww / 4f, wh / 2f, front + doorT / 2f), new Vector3(ww / 2f - 0.005f, wh - 0.04f, doorT), doorMat, collider: false);

            // Right door turns around its outer edge; opening toward the patient = negative angle around up.
            var hinge = CreatePoint("DoorHinge", root, new Vector3(cx + ww / 2f - 0.005f, 0f, front + doorT / 2f), 0f);
            Box("Door_Right", hinge, new Vector3(-ww / 4f, wh / 2f, 0f), new Vector3(ww / 2f - 0.005f, wh - 0.04f, doorT), doorMat, collider: false);

            // Key in the lock near the middle gap (forward = into the lock).
            float lockX = -ww / 2f + 0.06f;
            Box("Keyhole", hinge, new Vector3(lockX, 1.0f, -doorT / 2f - 0.002f), new Vector3(0.03f, 0.05f, 0.004f), dark, collider: false);
            var keyGo = new GameObject("Key");
            keyGo.transform.SetParent(hinge, false);
            keyGo.transform.localPosition = new Vector3(lockX, 1.0f, -doorT / 2f - 0.004f);
            keyGo.AddComponent<BoxCollider>().size = new Vector3(0.07f, 0.09f, 0.07f);
            var key = keyGo.AddComponent<XRSimpleInteractable>();
            var keyVisual = CreatePoint("KeyVisual", keyGo.transform, Vector3.zero, 0f);
            Box("Bow", keyVisual, new Vector3(0f, 0f, -0.03f), new Vector3(0.04f, 0.035f, 0.006f), brass, collider: false);
            Box("Shaft", keyVisual, new Vector3(0f, 0f, -0.012f), new Vector3(0.008f, 0.008f, 0.03f), brass, collider: false);

            // Door handle above the key.
            var handleGo = new GameObject("DoorHandle");
            handleGo.transform.SetParent(hinge, false);
            handleGo.transform.localPosition = new Vector3(lockX, 1.22f, -doorT / 2f - 0.03f);
            handleGo.AddComponent<BoxCollider>().size = new Vector3(0.06f, 0.22f, 0.07f);
            var handle = handleGo.AddComponent<XRSimpleInteractable>();
            Box("Bar", handleGo.transform, Vector3.zero, new Vector3(0.02f, 0.18f, 0.02f), brass, collider: false);
            Box("StandoffTop", handleGo.transform, new Vector3(0f, 0.07f, 0.015f), new Vector3(0.015f, 0.015f, 0.03f), brass, collider: false);
            Box("StandoffBottom", handleGo.transform, new Vector3(0f, -0.07f, 0.015f), new Vector3(0.015f, 0.015f, 0.03f), brass, collider: false);

            var markerMat = TransparentMat("Marker", new Color(1f, 1f, 1f, 0.35f));
            var keyMarker = Primitive("KeyMarker", PrimitiveType.Sphere, hinge, keyGo.transform.localPosition, Vector3.one * 0.11f, markerMat).GetComponent<Renderer>();
            var handleMarker = Primitive("HandleMarker", PrimitiveType.Sphere, hinge, handleGo.transform.localPosition, Vector3.one * 0.15f, markerMat).GetComponent<Renderer>();

            var task = CreateTaskObject<UnlockWardrobeTask>(root, "B3_UnlockWardrobe", ctx, "B3", "فتح الخزانة",
                out var filter, out var sound, out var so);
            Ref(so, "key", key);
            Ref(so, "keyVisual", keyVisual);
            Ref(so, "doorHandle", handle);
            Ref(so, "doorHinge", hinge);
            Num(so, "openSign", -1f);
            Ref(so, "keyMarker", keyMarker);
            Ref(so, "handleMarker", handleMarker);
            Ref(so, "selectFilter", filter);
            Ref(so, "clickSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();

            BedroomAttachShirts(root, task); // step 3: hang the shirts (ReHandBlockoutBuilder.BedroomShirts.cs)

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        // ---------- Shared by the garden and the bedroom ----------

        static void CreateRoomFlow(Ctx ctx, Transform overview, List<TaskStation> stations, StationMarker door,
            string doorLabel, string nextScene)
        {
            var flow = new GameObject("RoomFlow").AddComponent<RoomFlow>();
            var so = new SerializedObject(flow);
            Ref(so, "xrOrigin", ctx.origin);
            Ref(so, "fader", ctx.fader);
            Ref(so, "overviewPoint", overview);
            RefList(so, "stations", stations.Cast<Object>().ToArray());
            Ref(so, "doorMarker", door);
            Str(so, "doorLabel", doorLabel);
            Str(so, "nextSceneName", nextScene);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Task GameObject with affected-hand filter, a spatial AudioSource and the task script (id, name, settings set).</summary>
        static T CreateTaskObject<T>(Transform root, string name, Ctx ctx, string id, string arabicName,
            out AffectedHandSelectFilter filter, out AudioSource sound, out SerializedObject so) where T : TaskBase
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            filter = go.AddComponent<AffectedHandSelectFilter>();
            sound = go.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = 1f;
            var task = go.AddComponent<T>();
            so = new SerializedObject(task);
            Str(so, "taskId", id);
            Str(so, "displayName", arabicName);
            Ref(so, "therapistSettings", ctx.settings);
            return task;
        }

        /// <summary>Container zone (basket, pill compartment): trigger box with its pivot at the bottom + a flat marker.</summary>
        static MultiDropZone CreateDropZone(string name, Transform parent, Vector3 localPos, Vector3 size, Rigidbody[] accepted,
            float restSeconds, Vector3 markerSize)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            box.center = new Vector3(0f, size.y / 2f, 0f);
            var ring = Primitive("Marker", PrimitiveType.Cube, go.transform, new Vector3(0f, 0.002f, 0f), markerSize,
                TransparentMat("Marker", new Color(1f, 1f, 1f, 0.35f)));

            var zone = go.AddComponent<MultiDropZone>();
            var so = new SerializedObject(zone);
            RefList(so, "acceptedObjects", accepted.Cast<Object>().ToArray());
            Num(so, "restSeconds", restSeconds);
            Ref(so, "markerRenderer", ring.GetComponent<Renderer>());
            so.ApplyModifiedPropertiesWithoutUndo();
            return zone;
        }

        static void PlaceStationUI(Transform root, GameObject stationUI, Vector3 local)
        {
            Vector3 world = root.TransformPoint(local);
            Vector3 eye = root.TransformPoint(new Vector3(0f, EyeHeight, 0f));
            stationUI.transform.SetPositionAndRotation(world, Quaternion.LookRotation(world - eye));
        }

        // =====================================================================
        // Framework pieces
        // =====================================================================

        static void CreateRig(Ctx ctx, Transform start)
        {
            new GameObject("XR Interaction Manager", typeof(XRInteractionManager));
            new GameObject("EventSystem", typeof(EventSystem), typeof(XRUIInputModule));

            var prefab = FindPrefab("XR Origin Hands (XR Rig)") ?? FindPrefab("XR Origin (XR Rig)");
            if (prefab == null)
            {
                Debug.LogError("[ReHand] XR Origin prefab not found. Import XRI 'Starter Assets' (and 'Hands Interaction Demo').");
                return;
            }

            var rig = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            rig.transform.SetPositionAndRotation(start.position, start.rotation);
            var origin = rig.GetComponent<XROrigin>();
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            ctx.origin = origin;

            // Seated: no locomotion, no teleport.
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            {
                if (t == rig.transform) continue;
                if (t.name == "Locomotion" || t.name.Contains("Teleport"))
                    t.gameObject.SetActive(false);
            }

            // HandSource on the rig.
            var hands = rig.AddComponent<HandSource>();
            var so = new SerializedObject(hands);
            Ref(so, "xrOrigin", origin);
            Ref(so, "leftController", FindChild(rig.transform, "Left Controller"));
            Ref(so, "rightController", FindChild(rig.transform, "Right Controller"));
            ActionRef(so, "leftGripValue", FindActionRef("XRI Left Interaction", "Select Value"));
            ActionRef(so, "rightGripValue", FindActionRef("XRI Right Interaction", "Select Value"));
            ActionRef(so, "leftTriggerValue", FindActionRef("XRI Left Interaction", "Activate Value"));
            ActionRef(so, "rightTriggerValue", FindActionRef("XRI Right Interaction", "Activate Value"));
            so.ApplyModifiedPropertiesWithoutUndo();
            ctx.hands = hands;

            // Fader: black world-space canvas 0.3 m in front of the camera.
            var cam = origin.Camera != null ? origin.Camera.transform : rig.GetComponentInChildren<Camera>(true).transform;
            var faderCanvas = WorldCanvas("Fader", cam, new Vector3(0f, 0f, 0.3f), Quaternion.identity, new Vector2(2000, 2000), false);
            faderCanvas.sortingOrder = 1000;
            var black = new GameObject("Black", typeof(RectTransform), typeof(Image));
            black.transform.SetParent(faderCanvas.transform, false);
            Stretch(black.GetComponent<RectTransform>());
            var img = black.GetComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;
            var group = faderCanvas.gameObject.AddComponent<CanvasGroup>();
            var fader = faderCanvas.gameObject.AddComponent<ScreenFader>();
            var fso = new SerializedObject(fader);
            Ref(fso, "canvasGroup", group);
            fso.ApplyModifiedPropertiesWithoutUndo();
            ctx.fader = fader;
        }

        static TaskStation CreateStationBase(string name, string arabicName, Vector3 seatPos, float yaw,
            out Transform root, out StationMarker marker, out GameObject stationUI, out Transform seat)
        {
            root = new GameObject(name).transform;
            root.SetPositionAndRotation(seatPos, Quaternion.Euler(0f, yaw, 0f));
            seat = CreatePoint("SeatPoint", root, Vector3.zero, 0f);
            CreateChair(root, s_ChairMat != null ? s_ChairMat : Mat("Chair", new Color(0.35f, 0.45f, 0.6f)));

            // Marker floats above the table, visible from the overview.
            marker = CreateMarker("Marker", root, root.TransformPoint(new Vector3(0f, 1.75f, TableGap + 0.35f)), arabicName);

            // "Back to room" button front-left of the patient.
            Vector3 uiLocal = new Vector3(-0.55f, 1.05f, 0.55f);
            Vector3 uiWorld = root.TransformPoint(uiLocal);
            Vector3 eye = root.TransformPoint(new Vector3(0f, EyeHeight, 0f));
            var canvas = WorldCanvas("StationUI", root, Vector3.zero, Quaternion.identity, new Vector2(420, 140), true);
            canvas.transform.SetPositionAndRotation(uiWorld, Quaternion.LookRotation(uiWorld - eye));
            stationUI = canvas.gameObject;

            var st = root.gameObject.AddComponent<TaskStation>();
            UIButton("BackButton", canvas.transform, "رجوع إلى الغرفة", Vector2.zero, new Vector2(400, 120), st.BackToRoom);

            var so = new SerializedObject(st);
            Str(so, "displayName", arabicName);
            so.ApplyModifiedPropertiesWithoutUndo();
            return st;
        }

        static void WireStation(TaskStation st, Transform seat, TaskBase task, StationMarker marker, GameObject stationUI)
        {
            var so = new SerializedObject(st);
            Ref(so, "seatPoint", seat);
            Ref(so, "task", task);
            Ref(so, "marker", marker);
            Ref(so, "stationUI", stationUI);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Floating pointable marker: sphere icon, glow, check, Arabic label.</summary>
        static StationMarker CreateMarker(string name, Transform parent, Vector3 worldPos, string label)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, true);
            go.transform.position = worldPos;
            var col = go.AddComponent<SphereCollider>();
            col.radius = 0.18f;
            go.AddComponent<XRSimpleInteractable>();
            var marker = go.AddComponent<StationMarker>();

            var visual = Primitive("Icon", PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.one * 0.14f,
                Mat("MarkerIcon", new Color(0.35f, 0.75f, 1f)));
            var glow = Primitive("RecommendedGlow", PrimitiveType.Sphere, go.transform, Vector3.zero, Vector3.one * 0.3f,
                TransparentMat("MarkerGlow", new Color(1f, 0.85f, 0.2f, 0.35f)));
            var check = Primitive("DoneCheck", PrimitiveType.Cube, go.transform, new Vector3(0f, 0f, -0.08f),
                new Vector3(0.1f, 0.1f, 0.02f), Mat("Done", new Color(0.2f, 0.85f, 0.3f)));
            check.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

            var labelCanvas = WorldCanvas("Label", go.transform, new Vector3(0f, 0.2f, 0f), Quaternion.identity, new Vector2(700, 120), false);
            // Dark rounded-off backing so the white label reads on any wall (light walls, windows, sky).
            var backing = Panel("Backing", labelCanvas.transform, new Vector2(Mathf.Clamp(label.Length * 36f + 90f, 260f, 700f), 110f));
            backing.GetComponent<Image>().color = new Color(0.06f, 0.1f, 0.16f, 0.72f);
            backing.GetComponent<Image>().raycastTarget = false;
            var text = UIText("Text", labelCanvas.transform, label, Vector2.zero, new Vector2(700, 120), 70);

            var so = new SerializedObject(marker);
            Ref(so, "label", text);
            Ref(so, "normalVisual", visual);
            Ref(so, "recommendedGlow", glow);
            Ref(so, "doneCheck", check);
            so.ApplyModifiedPropertiesWithoutUndo();

            glow.SetActive(false);
            check.SetActive(false);
            return marker;
        }

        static PlacementTarget CreateTarget(string name, Transform parent, Vector3 localPos, float ringDiameter,
            Vector3 zoneSize, Rigidbody[] accepted, float tolerance, bool horizontalOnly, float maxTilt,
            float restSeconds, float maxReleaseSpeed)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = zoneSize;
            box.center = new Vector3(0f, zoneSize.y / 2f, 0f);

            var ring = Primitive("Ring", PrimitiveType.Cylinder, go.transform, new Vector3(0f, 0.002f, 0f),
                new Vector3(ringDiameter, 0.002f, ringDiameter), TransparentMat("Marker", new Color(1f, 1f, 1f, 0.35f)));

            var target = go.AddComponent<PlacementTarget>();
            var so = new SerializedObject(target);
            RefList(so, "acceptedObjects", accepted.Cast<Object>().ToArray());
            Num(so, "positionTolerance", tolerance);
            Bool(so, "horizontalOnly", horizontalOnly);
            Num(so, "maxTiltDeg", maxTilt);
            Num(so, "restSeconds", restSeconds);
            Num(so, "maxReleaseSpeed", maxReleaseSpeed);
            Ref(so, "markerRenderer", ring.GetComponent<Renderer>());
            so.ApplyModifiedPropertiesWithoutUndo();
            return target;
        }

        /// <summary>Grabbable object with pivot at its BOTTOM (so it matches the target pivot).</summary>
        static XRGrabInteractable CreateGrabbable(string name, Transform parent, Vector3 localPos, PrimitiveType shape,
            Vector3 visualScale, float visualCenterY, Vector3 colliderSize, Material mat, float mass)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            var body = Primitive("Body", shape, go.transform, new Vector3(0f, visualCenterY, 0f), visualScale, mat);
            var col = body.AddComponent<BoxCollider>();
            col.size = colliderSize;

            var grab = go.AddComponent<XRGrabInteractable>();
            grab.useDynamicAttach = true;
            grab.throwOnDetach = true;
            return grab;
        }

        static void CreateRestScreen()
        {
            var canvas = WorldCanvas("RestScreen", null, new Vector3(0f, EyeHeight, 0f), Quaternion.identity, new Vector2(1000, 600), true);
            var rest = canvas.gameObject.AddComponent<RestScreen>();
            var panel = Panel("Panel", canvas.transform, new Vector2(1000, 600));
            var msg = UIText("Message", panel, "", new Vector2(0, 90), new Vector2(920, 330), 48);
            var button = UIButton("ContinueButton", panel, "متابعة", new Vector2(0, -200), new Vector2(420, 120), null);
            var so = new SerializedObject(rest);
            Ref(so, "panel", panel.gameObject);
            Ref(so, "messageText", msg);
            Ref(so, "continueButton", button);
            Ref(so, "continueLabel", button.GetComponentInChildren<TMP_Text>());
            so.ApplyModifiedPropertiesWithoutUndo();
            panel.gameObject.SetActive(false);
        }

        // =====================================================================
        // Room geometry
        // =====================================================================

        static void CreateLighting()
        {
            var sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.None; // the ceiling would block it otherwise
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.58f);
        }

        static void CreateRoomShell(Transform root)
        {
            float w = RoomWidth, d = RoomDepth, h = RoomHeight, t = WallThickness;
            var floor = Mat("Floor", new Color(0.6f, 0.58f, 0.55f));
            var wall = Mat("Wall", new Color(0.92f, 0.89f, 0.82f));
            var ceiling = Mat("Ceiling", new Color(0.97f, 0.97f, 0.97f));

            Box("Floor", root, new Vector3(0f, -t / 2f, 0f), new Vector3(w + 2 * t, t, d + 2 * t), floor);
            Box("Ceiling", root, new Vector3(0f, h + t / 2f, 0f), new Vector3(w + 2 * t, t, d + 2 * t), ceiling);
            Box("Wall_North", root, new Vector3(0f, h / 2f, d / 2f + t / 2f), new Vector3(w + 2 * t, h, t), wall);
            Box("Wall_South", root, new Vector3(0f, h / 2f, -d / 2f - t / 2f), new Vector3(w + 2 * t, h, t), wall);
            Box("Wall_East", root, new Vector3(w / 2f + t / 2f, h / 2f, 0f), new Vector3(t, h, d), wall);
            Box("Wall_West", root, new Vector3(-w / 2f - t / 2f, h / 2f, 0f), new Vector3(t, h, d), wall);
        }

        /// <summary>Door slab on a wall. position = floor point at the wall, yaw 0 = north wall, 90 = east wall.</summary>
        static void CreateDoor(Transform root, Vector3 position, float yaw)
        {
            var door = new GameObject("Door").transform;
            door.SetParent(root, false);
            door.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            Box("DoorSlab", door, new Vector3(0f, 1.05f, 0f), new Vector3(0.9f, 2.1f, 0.05f), Mat("Door", new Color(0.4f, 0.26f, 0.15f)), collider: false);
        }

        /// <summary>Chair under the seat point (patient's eyes are above the seat front).</summary>
        static void CreateChair(Transform station, Material mat)
        {
            Box("ChairSeat", station, new Vector3(0f, 0.225f, -0.12f), new Vector3(0.45f, 0.45f, 0.45f), mat);
            Box("ChairBack", station, new Vector3(0f, 0.7f, -0.33f), new Vector3(0.45f, 0.5f, 0.05f), mat);
        }

        /// <summary>Table/counter whose near edge is TableGap in front of the station seat, top at TableHeight.</summary>
        static void CreateTable(Transform station, string name, float width, float depth, bool solidCounter, Material mat, Material topMat = null)
        {
            float centerZ = TableGap + depth / 2f;
            Box(name + "_Top", station, new Vector3(0f, TableHeight - 0.02f, centerZ), new Vector3(width, 0.04f, depth), topMat != null ? topMat : mat);
            if (solidCounter)
            {
                Box(name + "_Body", station, new Vector3(0f, (TableHeight - 0.04f) / 2f, centerZ + 0.05f),
                    new Vector3(width, TableHeight - 0.04f, depth - 0.1f), mat);
            }
            else
            {
                float lx = width / 2f - 0.04f, lz = depth / 2f - 0.04f;
                for (int i = 0; i < 4; i++)
                {
                    float x = (i % 2 == 0) ? -lx : lx;
                    float z = centerZ + ((i < 2) ? -lz : lz);
                    Box($"{name}_Leg{i + 1}", station, new Vector3(x, (TableHeight - 0.04f) / 2f, z),
                        new Vector3(0.05f, TableHeight - 0.04f, 0.05f), mat);
                }
            }
        }

        static Transform CreatePoint(string name, Transform parent, Vector3 localPos, float yaw)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat, bool collider = true)
        {
            return Primitive(name, PrimitiveType.Cube, parent, localPos, size, mat, collider);
        }

        static GameObject Primitive(string name, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 scale,
            Material mat, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        // =====================================================================
        // UI helpers (world space, 1 px = 1 mm)
        // =====================================================================

        static Canvas WorldCanvas(string name, Transform parent, Vector3 pos, Quaternion rot, Vector2 sizePx, bool interactive)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = Vector3.one * 0.001f;
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            go.GetComponent<RectTransform>().sizeDelta = sizePx;
            go.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            if (interactive) go.AddComponent<TrackedDeviceGraphicRaycaster>();
            return canvas;
        }

        static RectTransform Panel(string name, Transform parent, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = new Color(0.08f, 0.15f, 0.25f, 0.85f);
            return rt;
        }

        static TextMeshProUGUI UIText(string name, Transform parent, string text, Vector2 pos, Vector2 size, float fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;

            // Arabic shaping + right-to-left for this text and every later tmp.text = "..." from code.
            go.AddComponent<ArabicText>().SetText(text);
            return tmp;
        }

        static Button UIButton(string name, Transform parent, string label, Vector2 pos, Vector2 size, UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var bg = go.GetComponent<Image>();
            bg.color = new Color(0.2f, 0.55f, 0.85f, 1f);
            bg.sprite = RoundedSprite();
            bg.type = Image.Type.Sliced;
            var text = UIText("Label", go.transform, label, Vector2.zero, size, 48);
            Stretch(text.rectTransform);
            var button = go.GetComponent<Button>();
            // Clear hover feedback so the patient sees which button the ray is on.
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.6f, 1.5f, 1.2f); // tint > 1 brightens the blue to light cyan
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            if (onClick != null) UnityEventTools.AddPersistentListener(button.onClick, onClick);
            return button;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>Empty full-size RectTransform used as a panel (no background).</summary>
        static RectTransform UIGroup(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            Stretch(rt);
            return rt;
        }

        static Image UIImage(string name, Transform parent, Vector2 pos, Vector2 size, Color color, Sprite sprite = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            }
            return img;
        }

        /// <summary>Unity's built-in round sprite (circle).</summary>
        static Sprite KnobSprite() => AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

        /// <summary>Unity's built-in rounded-rectangle sprite (9-sliced).</summary>
        static Sprite RoundedSprite() => AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

        // =====================================================================
        // Assets
        // =====================================================================

        static Material Mat(string name, Color color)
        {
            return GetMaterial(name, color, transparent: false);
        }

        static Material TransparentMat(string name, Color color)
        {
            return GetMaterial(name, color, transparent: true);
        }

        static Material GetMaterial(string name, Color color, bool transparent)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;

            var shader = Shader.Find(transparent ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetColor("_BaseColor", color);
            mat.color = color;

            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }

            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static Shader LitShader() => Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        /// <summary>Lit material that glows (emission on).</summary>
        static Material EmissiveMat(string name, Color color, float intensity)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(LitShader());
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * intensity);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>Opaque unlit material (e.g. the sky behind the window).</summary>
        static Material UnlitMat(string name, Color color)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? LitShader());
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>Wood plank floor: a generated tileable plank texture (1 tile = 1 m, 5 planks of 20 cm).</summary>
        static Material WoodFloorMat()
        {
            string matPath = MaterialsFolder + "/LR_WoodFloor.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat != null) return mat;

            string texPath = MaterialsFolder + "/LR_WoodFloor.png";
            if (!File.Exists(texPath))
            {
                var gen = MakeWoodTexture(512);
                File.WriteAllBytes(texPath, gen.EncodeToPNG());
                Object.DestroyImmediate(gen);
                AssetDatabase.ImportAsset(texPath);
                if (AssetImporter.GetAtPath(texPath) is TextureImporter imp)
                {
                    imp.wrapMode = TextureWrapMode.Repeat;
                    imp.anisoLevel = 4;
                    imp.SaveAndReimport();
                }
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            mat = new Material(LitShader());
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
            var tiling = new Vector2(RoomWidth, RoomDepth);
            mat.SetTextureScale("_BaseMap", tiling);
            mat.mainTextureScale = tiling;
            mat.SetFloat("_Smoothness", 0.35f);
            AssetDatabase.CreateAsset(mat, matPath);
            return mat;
        }

        static Texture2D MakeWoodTexture(int size)
        {
            const int planks = 5;
            float plankW = size / (float)planks;
            int jointLen = size / 2; // two plank ends per tile, staggered per plank
            var tex = new Texture2D(size, size, TextureFormat.RGB24, true);
            var px = new Color32[size * size];
            var light = new Color(0.70f, 0.49f, 0.31f);
            var dark = new Color(0.52f, 0.34f, 0.20f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int plank = Mathf.Min(planks - 1, (int)(x / plankW));
                    int offset = (int)(Hash01(plank * 7 + 3) * jointLen);
                    int seg = ((y + offset) % size) / jointLen;
                    float seed = Hash01(plank * 31 + seg * 17 + 1);

                    var c = Color.Lerp(dark, light, 0.25f + 0.6f * seed);
                    // Grain: wavy lines along the plank (tileable in y).
                    float gx = x - plank * plankW;
                    float grain = Mathf.Sin(gx * 0.55f + 2.2f * Mathf.Sin(2f * Mathf.PI * (2f * y / size) + seed * 6f) + seed * 10f);
                    c *= 0.93f + 0.07f * grain;
                    // Seams between planks and at plank ends.
                    bool sideSeam = gx < 1.5f;
                    bool endSeam = ((y + offset) % jointLen) < 2;
                    if (sideSeam || endSeam) c *= 0.55f;
                    c.a = 1f;
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static float Hash01(int n)
        {
            n = (n << 13) ^ n;
            int m = (n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff;
            return m / 2147483647f;
        }

        static TherapistSettings GetOrCreateSettings()
        {
            var s = AssetDatabase.LoadAssetAtPath<TherapistSettings>(SettingsPath);
            if (s != null) return s;

            s = ScriptableObject.CreateInstance<TherapistSettings>();
            foreach (var id in new[] { "K1", "K2", "K3", "K4", "G1", "G2", "G3", "B1", "B2", "B3" })
                s.tasks.Add(new TaskLevelSetting { taskId = id, startLevel = 3, minLevel = 1 });
            AssetDatabase.CreateAsset(s, SettingsPath);
            return s;
        }

        static GameObject FindPrefab(string exactName)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab XR Origin"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == exactName)
                    return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            return null;
        }

        static InputActionReference FindActionRef(string map, string action)
        {
            foreach (var guid in AssetDatabase.FindAssets("XRI Default Input Actions"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".inputactions")) continue;
                foreach (var r in AssetDatabase.LoadAllAssetsAtPath(path).OfType<InputActionReference>())
                {
                    var a = r.action;
                    if (a != null && a.name == action && a.actionMap != null && a.actionMap.name == map)
                        return r;
                }
            }
            Debug.LogWarning($"[ReHand] Input action {map}/{action} not found (HandSource will use hand tracking only).");
            return null;
        }

        static Transform FindChild(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void AddToBuildScenes(string path)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == path)) return;
            scenes.Add(new EditorBuildSettingsScene(path, true));
            scenes = scenes.OrderBy(s => Path.GetFileName(s.path)).ToList(); // 00_, 01_, ... order
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // =====================================================================
        // SerializedObject helpers (private [SerializeField] fields)
        // =====================================================================

        static SerializedProperty Prop(SerializedObject so, string name)
        {
            var p = so.FindProperty(name);
            if (p == null) Debug.LogError($"[ReHand] Field '{name}' not found on {so.targetObject.GetType().Name}.");
            return p;
        }

        static void Ref(SerializedObject so, string name, Object value)
        {
            var p = Prop(so, name);
            if (p != null) p.objectReferenceValue = value;
        }

        static void RefList(SerializedObject so, string name, Object[] values)
        {
            var p = Prop(so, name);
            if (p == null) return;
            p.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        static void Str(SerializedObject so, string name, string value)
        {
            var p = Prop(so, name);
            if (p != null) p.stringValue = value;
        }

        static void Num(SerializedObject so, string name, float value)
        {
            var p = Prop(so, name);
            if (p != null) p.floatValue = value;
        }

        static void Bool(SerializedObject so, string name, bool value)
        {
            var p = Prop(so, name);
            if (p != null) p.boolValue = value;
        }

        static void ActionRef(SerializedObject so, string name, InputActionReference reference)
        {
            var p = Prop(so, name);
            if (p == null || reference == null) return;
            p.FindPropertyRelative("m_UseReference").boolValue = true;
            p.FindPropertyRelative("m_Reference").objectReferenceValue = reference;
        }
    }
}
