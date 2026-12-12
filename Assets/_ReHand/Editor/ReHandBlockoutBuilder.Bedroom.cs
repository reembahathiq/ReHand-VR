using System.Collections.Generic;
using System.Linq;
using ReHand.Tasks;
using ReHand.Tasks.Bedroom;
using ReHand.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.EditorTools
{
    /// <summary>
    /// 03 Bedroom (owner: Seham) – menu ReHand > Build Bedroom Blockout.
    /// Same standard room (5 × 4 m, 2.8 m) and the same framework as the kitchen:
    /// overview at the entrance → point at a station marker → fade → seat → task → back → … → door to Results.
    /// Stations (recommended order): B1 pills (desk), B2 curtains (east window), B3 wardrobe (west wall).
    /// Furniture: Kenney Furniture Kit (CC0). Task objects (pills, organizer, curtain, wardrobe, key) are
    /// primitives so their sizes match the rules exactly. See Assets/_ReHand/Art/ASSET_CREDITS.md.
    /// </summary>
    public static partial class ReHandBlockoutBuilder
    {
        [MenuItem("ReHand/Build Bedroom (Seham) Blockout", priority = 6)]
        public static void SehamBuildBedroom() => Build("bedroom_v2", SehamBuildBedroomContent);

        // ---------- Bedroom plan (top view, entrance at the bottom, patient looks north) ----------
        //
        //            north wall:  [stand]  [   BED   ]  [stand]   plant
        //   west wall:  B1 desk (pills)                         east wall: B2 window (curtain)
        //               B3 wardrobe (key)       rug            door → Results
        //                                 [entrance / overview]
        //
        // All work places are against the walls, the middle stays free, every marker floats at the
        // same height above its station, so the patient sees all three from the entrance.

        const float SehamBR_MarkerHeight = 2.15f;
        static readonly Vector3 SehamBR_B1Seat = new Vector3(-1.45f, 0f, 0.55f);  // faces west (desk at the west wall)
        static readonly Vector3 SehamBR_B2Seat = new Vector3(1.95f, 0f, 0.4f);    // faces east (window)
        static readonly Vector3 SehamBR_B3Seat = new Vector3(-1.55f, 0f, -1.0f);  // faces west (wardrobe)
        const float SehamBR_DoorZ = -1.4f;                                          // east wall, front-right

        static void SehamBuildBedroomContent(Ctx ctx)
        {
            var overview = CreatePoint("OverviewPoint", null, new Vector3(0f, 0f, -1.5f), 0f);
            CreateRig(ctx, overview);
            CreateRestScreen();
            var noor = CreateNoorAvatar(new Vector3(0.7f, 1.5f, -0.75f), NoorLinesSetup.GetOrCreateLibrary());

            SehamBuildBedroomFurniture(ctx.root);

            var stations = new List<TaskStation>
            {
                SehamBuildB1(ctx),
                SehamBuildB2(ctx),
                SehamBuildB3(ctx)
            };
            var stationsParent = new GameObject("Stations").transform;
            foreach (var s in stations) s.transform.SetParent(stationsParent, true);

            // Door to the results: east wall, front-right of the entrance.
            CreateDoor(ctx.root, new Vector3(RoomWidth / 2f - 0.03f, 0f, SehamBR_DoorZ), 90f);
            var door = CreateMarker("DoorMarker_Results", null, new Vector3(2.05f, 1.75f, SehamBR_DoorZ), "النتائج");

            var flowParent = new GameObject("Flow").transform;
            door.transform.SetParent(flowParent, true);
            overview.SetParent(flowParent, true);

            var flow = new GameObject("RoomFlow").AddComponent<RoomFlow>();
            flow.transform.SetParent(flowParent, false);
            var so = new SerializedObject(flow);
            Ref(so, "xrOrigin", ctx.origin);
            Ref(so, "fader", ctx.fader);
            Ref(so, "overviewPoint", overview);
            RefList(so, "stations", stations.Cast<Object>().ToArray());
            Ref(so, "doorMarker", door);
            Str(so, "doorLabel", "النتائج");
            Str(so, "nextSceneName", "04_Results");
            so.ApplyModifiedPropertiesWithoutUndo();

            // Noor + smooth moves between the challenges.
            var guide = new GameObject("BedroomGuide").AddComponent<BedroomGuide>();
            guide.transform.SetParent(flowParent, false);
            var gso = new SerializedObject(guide);
            Ref(gso, "flow", flow);
            Ref(gso, "noor", noor);
            gso.ApplyModifiedPropertiesWithoutUndo();
        }

        // =====================================================================
        // Furniture (Kenney Furniture Kit, CC0) – decoration only
        // =====================================================================

        static void SehamBuildBedroomFurniture(Transform root)
        {
            var furniture = new GameObject("Furniture").transform;
            furniture.SetParent(root, false);

            var wood = Mat("BR_Wood", new Color(0.66f, 0.48f, 0.32f));
            var woodMap = Map(("wood", wood));
            var bedMap = Map(("wood", wood),
                             ("carpet", Mat("BR_Blanket", new Color(0.45f, 0.6f, 0.78f))),
                             ("carpetwhite", Mat("BR_Sheet", new Color(0.95f, 0.95f, 0.92f))));
            var rugMap = Map(("carpet", Mat("BR_Rug", new Color(0.82f, 0.7f, 0.58f))),
                             ("carpetdarker", Mat("BR_RugDark", new Color(0.66f, 0.52f, 0.42f))));
            var lampMap = Map(("lamp", EmissiveMat("BR_LampShade", new Color(1f, 0.9f, 0.72f), 1.2f)));

            // Same wood floor as the living room.
            var floor = root.Find("Floor");
            if (floor != null) floor.GetComponent<Renderer>().sharedMaterial = WoodFloorMat();

            var lights = new GameObject("Lights").transform;
            lights.SetParent(root, false);
            const float wallZ = RoomDepth / 2f;

            // Accent wall behind the bed (soft blue), centred like the bed.
            Box("AccentWall", furniture, new Vector3(0f, RoomHeight / 2f, wallZ - 0.006f),
                new Vector3(2.6f, RoomHeight, 0.01f), Mat("BR_AccentWall", new Color(0.72f, 0.8f, 0.86f)), collider: false);

            // Double bed centred on the north wall (head at the wall). It is decoration: the patient never walks.
            var bed = Kenney("bedDouble", furniture, Vector3.zero, 180f, Fit.Width, 1.45f, bedMap);
            var bb = WorldBounds(bed);
            bed.transform.position = new Vector3(0f, 0f, wallZ - 0.03f - bb.extents.z);

            // Two matching night stands with lamps, one each side of the bed head.
            float standX = 1.45f / 2f + 0.35f;
            foreach (float side in new[] { -1f, 1f })
            {
                var stand = Kenney("cabinetBedDrawerTable", furniture, Vector3.zero, 180f, Fit.Height, 0.55f, woodMap);
                var sb = WorldBounds(stand);
                float sz = wallZ - 0.03f - sb.extents.z;
                stand.transform.position = new Vector3(side * standX, 0f, sz);
                float top = WorldBounds(stand).max.y;
                Kenney("lampRoundTable", furniture, new Vector3(side * standX, top, sz), 180f, Fit.Height, 0.38f, lampMap);
                PointLight(side < 0 ? "LampLight_West" : "LampLight_East", new Vector3(side * standX, top + 0.3f, sz - 0.05f),
                    new Color(1f, 0.78f, 0.5f), 0.45f, 2.5f).transform.SetParent(lights, true);
            }

            // Rug centred between the bed and the entrance (the free middle of the room).
            Kenney("rugRounded", furniture, new Vector3(0f, 0.002f, -0.45f), 0f, Fit.Width, 2.0f, rugMap);

            // Plants in the two free corners (north-east, south-west), bookcase on the south wall.
            Kenney("pottedPlant", furniture, new Vector3(2.15f, 0f, 1.7f), 180f, Fit.Height, 1.0f);
            Kenney("pottedPlant", furniture, new Vector3(-2.15f, 0f, -1.75f), 0f, Fit.Height, 0.8f);
            Kenney("bookcaseClosedDoors", furniture, new Vector3(-1.0f, 0f, -RoomDepth / 2f + 0.22f), 0f, Fit.Height, 1.1f, woodMap);

            // Ceiling lamp in the middle + warm main light.
            var ceilingLamp = Kenney("lampSquareCeiling", furniture, new Vector3(0f, 0f, 0f), 180f, Fit.Width, 0.45f, lampMap);
            float lampH = WorldBounds(ceilingLamp).size.y;
            ceilingLamp.transform.position = new Vector3(0f, RoomHeight - lampH, 0f);
            PointLight("CeilingLight", new Vector3(0f, RoomHeight - lampH - 0.15f, 0f), new Color(1f, 0.88f, 0.7f), 1.5f, 6f)
                .transform.SetParent(lights, true);
        }

        // =====================================================================
        // B1 – Sort the pills (desk against the west wall, north part)
        // =====================================================================

        static TaskStation SehamBuildB1(Ctx ctx)
        {
            var st = CreateStationBase("Station_B1", "ترتيب الدواء", SehamBR_B1Seat, -90f,
                out var root, out var marker, out var stationUI, out var seat);
            SehamMoveStationExtras(root, marker, stationUI, new Vector3(0f, SehamBR_MarkerHeight, 0.45f));
            SehamPlaceBedroomChair(root);
            CreateTable(root, "Desk", 0.9f, 0.5f, false, Mat("BR_Wood", new Color(0.66f, 0.48f, 0.32f)));
            float top = TableHeight;

            // Dish (pivot = dish top centre), unaffected side by default (moved at runtime).
            var dish = CreatePoint("PillDish", root, new Vector3(-0.18f, top + 0.008f, TableGap + 0.13f), 0f);
            var dishBody = Primitive("DishBody", PrimitiveType.Cylinder, dish, new Vector3(0f, -0.004f, 0f),
                new Vector3(0.16f, 0.004f, 0.16f), Mat("BR_Dish", new Color(0.93f, 0.93f, 0.9f)));
            dishBody.AddComponent<BoxCollider>();

            // Pills on the dish.
            var pillMat = Mat("BR_Pill", new Color(1f, 0.72f, 0.78f));
            var pills = new XRGrabInteractable[3];
            for (int i = 0; i < pills.Length; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                var local = new Vector3(-0.18f + Mathf.Cos(a) * 0.03f, top + 0.01f, TableGap + 0.13f + Mathf.Sin(a) * 0.03f);
                pills[i] = CreateGrabbable($"Pill_{i + 1}", root, local, PrimitiveType.Sphere,
                    new Vector3(0.022f, 0.012f, 0.022f), 0.006f, Vector3.one, pillMat, 0.01f);
                pills[i].throwOnDetach = false;
            }

            // Weekly organizer (pivot = base centre on the table). Saturday on the RIGHT (Arabic order).
            var org = CreatePoint("OrganizerRig", root, new Vector3(0.12f, top, TableGap + 0.33f), 0f);
            var orgMat = Mat("BR_Organizer", new Color(0.55f, 0.75f, 0.92f));
            const float pitch = 0.065f, depth = 0.07f, wallH = 0.04f;
            float width = 7 * pitch + 0.004f;
            Box("Base", org, new Vector3(0f, 0.003f, 0f), new Vector3(width, 0.006f, depth), orgMat);
            for (int k = 0; k <= 7; k++)
                Box($"Divider_{k}", org, new Vector3((k - 3.5f) * pitch, 0.006f + wallH / 2f, 0f),
                    new Vector3(0.004f, wallH, depth), orgMat);
            Box("Wall_Front", org, new Vector3(0f, 0.006f + wallH / 2f, -depth / 2f + 0.002f), new Vector3(width, wallH, 0.004f), orgMat);
            Box("Wall_Back", org, new Vector3(0f, 0.006f + wallH / 2f, depth / 2f - 0.002f), new Vector3(width, wallH, 0.004f), orgMat);

            var glowMat = TransparentMat("BR_Glow", new Color(1f, 0.9f, 0.45f, 0.45f));
            var boxes = new Transform[7];
            var glows = new MarkerGlow[7];
            var labels = WorldCanvas("DayLabels", org, new Vector3(0f, 0.012f, -depth / 2f - 0.03f),
                Quaternion.Euler(55f, 0f, 0f), new Vector2(width * 1000f, 26f), false);
            for (int k = 0; k < 7; k++)
            {
                float x = (3 - k) * pitch; // k = 0 (Saturday) on the right
                boxes[k] = CreatePoint($"Box_{k}_{PillSortTask.DayNamesArabic[k]}", org, new Vector3(x, 0.006f, 0f), 0f);
                var tile = Primitive("Glow", PrimitiveType.Cube, boxes[k], new Vector3(0f, 0.002f, 0f),
                    new Vector3(pitch - 0.006f, 0.002f, depth - 0.008f), glowMat);
                glows[k] = tile.AddComponent<MarkerGlow>();
                UIText($"Day_{k}", labels.transform, PillSortTask.DayNamesArabic[k], new Vector2(x * 1000f, 0f),
                    new Vector2(pitch * 1000f, 26f), 12f);
            }

            var taskGo = new GameObject("B1_PillSort");
            taskGo.transform.SetParent(root, false);
            var filter = taskGo.AddComponent<AffectedHandSelectFilter>();
            var click = taskGo.AddComponent<AudioSource>();
            click.playOnAwake = false;
            click.spatialBlend = 1f;
            var task = taskGo.AddComponent<PillSortTask>();

            var so = new SerializedObject(task);
            Str(so, "taskId", "B1");
            Str(so, "displayName", "ترتيب الدواء");
            Ref(so, "therapistSettings", ctx.settings);
            RefList(so, "pills", pills.Cast<Object>().ToArray());
            Ref(so, "organizerRig", org);
            RefList(so, "dayBoxes", boxes.Cast<Object>().ToArray());
            RefList(so, "dayGlows", glows.Cast<Object>().ToArray());
            Ref(so, "dish", dish);
            Ref(so, "selectFilter", filter);
            Ref(so, "placeSound", click);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        // =====================================================================
        // B2 – Open the curtains (east window)
        // =====================================================================

        static TaskStation SehamBuildB2(Ctx ctx)
        {
            var st = CreateStationBase("Station_B2", "فتح الستارة", SehamBR_B2Seat, 90f,
                out var root, out var marker, out var stationUI, out var seat);
            SehamMoveStationExtras(root, marker, stationUI, new Vector3(0f, SehamBR_MarkerHeight, 0.3f));
            SehamPlaceBedroomChair(root); // seated patient: one chair at every station

            // Window on the east wall (wall plane at local z = 0.55): 1.3 × 1.1 m, sill at 0.9 m.
            var frame = Mat("BR_WindowFrame", new Color(0.95f, 0.95f, 0.93f));
            Box("WindowSky", root, new Vector3(0f, 1.45f, 0.545f), new Vector3(1.3f, 1.1f, 0.01f),
                UnlitMat("BR_Sky", new Color(0.62f, 0.8f, 0.96f)), collider: false);
            Box("Frame_Top", root, new Vector3(0f, 2.02f, 0.53f), new Vector3(1.4f, 0.05f, 0.04f), frame, collider: false);
            Box("Frame_Bottom", root, new Vector3(0f, 0.88f, 0.52f), new Vector3(1.44f, 0.05f, 0.08f), frame, collider: false);
            Box("Frame_Left", root, new Vector3(-0.675f, 1.45f, 0.53f), new Vector3(0.05f, 1.1f, 0.04f), frame, collider: false);
            Box("Frame_Right", root, new Vector3(0.675f, 1.45f, 0.53f), new Vector3(0.05f, 1.1f, 0.04f), frame, collider: false);
            Box("Frame_Middle", root, new Vector3(0f, 1.45f, 0.535f), new Vector3(0.03f, 1.1f, 0.02f), frame, collider: false);

            // Curtain rig: pivot = closed edge AT THE RAIL (above the window). The rig never changes height;
            // at runtime it slides sideways for the patient's side and only the grab point moves to the
            // level's hand height. Local +X = slide direction.
            const float rigY = 2.12f, clothTop = -0.03f, clothH = 1.95f;
            float clothY = clothTop - clothH / 2f;
            var rig = CreatePoint("CurtainRig", root, new Vector3(-0.05f, rigY, 0.44f), 0f);
            var metal = Mat("BR_Rail", new Color(0.7f, 0.7f, 0.72f));
            var cloth = Mat("BR_Curtain", new Color(0.86f, 0.62f, 0.55f));

            var rail = Primitive("Rail", PrimitiveType.Cylinder, rig, new Vector3(0.1f, 0f, 0f),
                new Vector3(0.03f, 0.8f, 0.03f), metal);
            rail.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

            // Fixed panel on the other side (stays closed): from the closed edge back over the window.
            Box("CurtainFixed", rig, new Vector3(-0.39f, clothY, 0.012f), new Vector3(0.74f, clothH, 0.012f), cloth, collider: false);

            // Moving panel (child of the rig, width set at runtime: it bunches up as the edge moves).
            var movingCloth = Box("CurtainMoving", rig, new Vector3(0.33f, clothY, 0f), new Vector3(1f, clothH, 0.012f), cloth, collider: false);

            // Leading edge: full-height hem + a tie-back grab point at the level's hand height.
            var edge = new GameObject("CurtainEdge");
            edge.transform.SetParent(rig, false);
            var edgeCol = edge.AddComponent<BoxCollider>();
            edgeCol.size = new Vector3(0.1f, 0.3f, 0.1f);
            edgeCol.center = new Vector3(0f, 1.15f - rigY, 0f);
            Box("Hem", edge.transform, new Vector3(0f, clothY, 0.006f), new Vector3(0.03f, clothH, 0.02f),
                Mat("BR_CurtainEdge", new Color(0.7f, 0.45f, 0.4f)), collider: false);
            var grab = CreatePoint("GrabPoint", edge.transform, new Vector3(0f, 1.15f - rigY, 0f), 0f);
            Box("TieBack", grab, new Vector3(0f, 0f, 0.02f), new Vector3(0.06f, 0.1f, 0.03f),
                Mat("BR_TieBack", new Color(0.95f, 0.85f, 0.55f)), collider: false);
            var glowMat = TransparentMat("BR_Glow", new Color(1f, 0.9f, 0.45f, 0.45f));
            var edgeGlowGo = Primitive("GrabGlow", PrimitiveType.Cube, grab, new Vector3(0f, 0f, 0.02f),
                new Vector3(0.09f, 0.2f, 0.09f), glowMat);
            var edgeGlow = edgeGlowGo.AddComponent<MarkerGlow>();
            var handle = edge.AddComponent<XRSimpleInteractable>();

            // End marker (ghost tie at the side, same height as the grab point).
            var end = CreatePoint("EndMarker", rig, new Vector3(0.5f, 1.15f - rigY, 0f), 0f);
            var endGhost = Primitive("Ghost", PrimitiveType.Cube, end, new Vector3(0f, 0f, 0.02f),
                new Vector3(0.07f, 0.22f, 0.07f), glowMat);
            var endGlow = endGhost.AddComponent<MarkerGlow>();

            var taskGo = new GameObject("B2_CurtainSlide");
            taskGo.transform.SetParent(root, false);
            var filter = taskGo.AddComponent<AffectedHandSelectFilter>();
            var swish = taskGo.AddComponent<AudioSource>();
            swish.playOnAwake = false;
            swish.spatialBlend = 1f;
            var task = taskGo.AddComponent<CurtainSlideTask>();

            var so = new SerializedObject(task);
            Str(so, "taskId", "B2");
            Str(so, "displayName", "فتح الستارة");
            Ref(so, "therapistSettings", ctx.settings);
            Ref(so, "curtainRig", rig);
            Ref(so, "edgeHandle", handle);
            Ref(so, "railVisual", rail.transform);
            Ref(so, "grabPoint", grab);
            Ref(so, "grabCollider", edgeCol);
            Ref(so, "cloth", movingCloth.transform);
            Ref(so, "endMarker", end);
            Ref(so, "endGlow", endGlow);
            Ref(so, "handleGlow", edgeGlow);
            Ref(so, "selectFilter", filter);
            Ref(so, "slideSound", swish);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        // =====================================================================
        // B3 – Unlock the wardrobe (west wall)
        // =====================================================================

        static TaskStation SehamBuildB3(Ctx ctx)
        {
            var st = CreateStationBase("Station_B3", "فتح الخزانة", SehamBR_B3Seat, -90f,
                out var root, out var marker, out var stationUI, out var seat);
            SehamMoveStationExtras(root, marker, stationUI, new Vector3(0f, SehamBR_MarkerHeight, 0.3f));
            SehamPlaceBedroomChair(root); // seated patient: one chair at every station

            // Wardrobe: front plane at local z 0.55, 1.0 wide, 2.0 high, 0.4 deep.
            var body = Mat("BR_Wardrobe", new Color(0.74f, 0.57f, 0.4f));
            var doorMat = Mat("BR_WardrobeDoor", new Color(0.62f, 0.45f, 0.3f));
            var brass = Mat("BR_Brass", new Color(0.86f, 0.7f, 0.32f));
            const float front = 0.55f, deep = 0.4f, wide = 1.0f, high = 2.0f;
            float midZ = front + deep / 2f;
            Box("Wardrobe_Back", root, new Vector3(0f, high / 2f, front + deep - 0.01f), new Vector3(wide, high, 0.02f), body);
            Box("Wardrobe_SideL", root, new Vector3(-wide / 2f + 0.01f, high / 2f, midZ), new Vector3(0.02f, high, deep), body);
            Box("Wardrobe_SideR", root, new Vector3(wide / 2f - 0.01f, high / 2f, midZ), new Vector3(0.02f, high, deep), body);
            Box("Wardrobe_Top", root, new Vector3(0f, high - 0.01f, midZ), new Vector3(wide, 0.02f, deep), body);
            Box("Wardrobe_Bottom", root, new Vector3(0f, 0.05f, midZ), new Vector3(wide, 0.1f, deep), body);

            // Inside: rail with clothes (seen when the door opens).
            var hanger = Primitive("ClothesRail", PrimitiveType.Cylinder, root, new Vector3(0f, 1.7f, midZ),
                new Vector3(0.02f, wide / 2f - 0.03f, 0.02f), Mat("BR_Rail", new Color(0.7f, 0.7f, 0.72f)));
            hanger.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Color[] clothes = { new Color(0.85f, 0.4f, 0.4f), new Color(0.4f, 0.6f, 0.85f), new Color(0.95f, 0.85f, 0.5f) };
            for (int i = 0; i < clothes.Length; i++)
                Box($"Clothes_{i + 1}", root, new Vector3(0.1f + 0.12f * i, 1.3f, midZ), new Vector3(0.04f, 0.75f, 0.34f),
                    Mat($"BR_Clothes_{i + 1}", clothes[i]), collider: false);

            // Left door: fixed.
            Box("Door_Left", root, new Vector3(-0.25f, 1.02f, front - 0.0125f), new Vector3(0.49f, 1.9f, 0.025f), doorMat);
            Box("Knob_Left", root, new Vector3(-0.07f, 1.12f, front - 0.04f), new Vector3(0.02f, 0.12f, 0.02f), brass, collider: false);

            // Right door on a hinge at its outer edge. Hinge forward (+Z) points toward the patient.
            var hinge = CreatePoint("DoorHinge", root, new Vector3(wide / 2f, 0f, front - 0.0125f), 180f);
            Box("Door_Right", hinge, new Vector3(0.245f, 1.02f, 0f), new Vector3(0.49f, 1.9f, 0.025f), doorMat, collider: false);

            // Door handle (pull here after unlocking).
            var handleGo = new GameObject("DoorHandle");
            handleGo.transform.SetParent(hinge, false);
            handleGo.transform.localPosition = new Vector3(0.43f, 1.15f, 0.0125f);
            var hCol = handleGo.AddComponent<BoxCollider>();
            hCol.size = new Vector3(0.06f, 0.18f, 0.07f);
            hCol.center = new Vector3(0f, 0f, 0.03f);
            Box("Grip", handleGo.transform, new Vector3(0f, 0f, 0.035f), new Vector3(0.02f, 0.14f, 0.02f), brass, collider: false);
            Box("Standoff_Top", handleGo.transform, new Vector3(0f, 0.06f, 0.015f), new Vector3(0.015f, 0.015f, 0.03f), brass, collider: false);
            Box("Standoff_Bottom", handleGo.transform, new Vector3(0f, -0.06f, 0.015f), new Vector3(0.015f, 0.015f, 0.03f), brass, collider: false);
            var glowMat = TransparentMat("BR_Glow", new Color(1f, 0.9f, 0.45f, 0.45f));
            var hGlowGo = Primitive("HandleGlow", PrimitiveType.Cube, handleGo.transform, new Vector3(0f, 0f, 0.035f),
                new Vector3(0.05f, 0.19f, 0.05f), glowMat);
            var handleGlow = hGlowGo.AddComponent<MarkerGlow>();
            var doorHandle = handleGo.AddComponent<XRSimpleInteractable>();

            // Lock plate + key (pivot local +Z = key axis toward the patient).
            Box("LockPlate", hinge, new Vector3(0.43f, 0.95f, 0.014f), new Vector3(0.04f, 0.07f, 0.003f), brass, collider: false);
            var keyGlowGo = Primitive("KeyGlow", PrimitiveType.Cylinder, hinge, new Vector3(0.43f, 0.95f, 0.016f),
                new Vector3(0.08f, 0.002f, 0.08f), glowMat);
            keyGlowGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var keyGlow = keyGlowGo.AddComponent<MarkerGlow>();

            var keyGo = new GameObject("Key");
            keyGo.transform.SetParent(hinge, false);
            keyGo.transform.localPosition = new Vector3(0.43f, 0.95f, 0.015f);
            var kCol = keyGo.AddComponent<BoxCollider>();
            kCol.size = new Vector3(0.05f, 0.06f, 0.07f);
            kCol.center = new Vector3(0f, 0f, 0.035f);
            Box("Shaft", keyGo.transform, new Vector3(0f, 0f, 0.015f), new Vector3(0.008f, 0.008f, 0.03f), brass, collider: false);
            Box("Bow", keyGo.transform, new Vector3(0f, 0f, 0.042f), new Vector3(0.008f, 0.045f, 0.03f), brass, collider: false);
            var key = keyGo.AddComponent<XRSimpleInteractable>();

            var taskGo = new GameObject("B3_WardrobeKey");
            taskGo.transform.SetParent(root, false);
            var filter = taskGo.AddComponent<AffectedHandSelectFilter>();
            var click = taskGo.AddComponent<AudioSource>();
            click.playOnAwake = false;
            click.spatialBlend = 1f;
            var task = taskGo.AddComponent<WardrobeKeyTask>();

            var so = new SerializedObject(task);
            Str(so, "taskId", "B3");
            Str(so, "displayName", "فتح الخزانة");
            Ref(so, "therapistSettings", ctx.settings);
            Ref(so, "key", key);
            Ref(so, "doorHinge", hinge);
            Ref(so, "doorHandle", doorHandle);
            Ref(so, "keyGlow", keyGlow);
            Ref(so, "handleGlow", handleGlow);
            Ref(so, "selectFilter", filter);
            Ref(so, "clickSound", click);
            so.ApplyModifiedPropertiesWithoutUndo();

            WireStation(st, seat, task, marker, stationUI);
            return st;
        }

        /// <summary>
        /// One chair per station, close to the desk / window / wardrobe: replaces the default box chair
        /// with a Kenney chair whose seat is right under the patient (seat front ≈ 0.25 m in front of
        /// the seat point, 0.2 m from the table edge). The seat point itself does not move.
        /// </summary>
        static void SehamPlaceBedroomChair(Transform station)
        {
            SehamRemoveStationChair(station);
            var map = Map(("wood", Mat("BR_Wood", new Color(0.66f, 0.48f, 0.32f))),
                          ("carpet", Mat("BR_ChairCushion", new Color(0.42f, 0.56f, 0.72f))));
            var chair = Kenney("chairCushion", station, station.TransformPoint(new Vector3(0f, 0f, 0.02f)),
                station.eulerAngles.y, Fit.Height, 0.9f, map);
            chair.name = "Chair";
        }

        /// <summary>Removes the default box chair that CreateStationBase adds.</summary>
        static void SehamRemoveStationChair(Transform station)
        {
            foreach (var n in new[] { "ChairSeat", "ChairBack" })
            {
                var t = station.Find(n);
                if (t != null) Object.DestroyImmediate(t.gameObject);
            }
        }

        /// <summary>
        /// Stations against a wall: move the floating marker out of the wall/furniture and the
        /// "Back to room" button so it is not inside the wall.
        /// </summary>
        static void SehamMoveStationExtras(Transform root, StationMarker marker, GameObject stationUI, Vector3 markerLocal)
        {
            if (marker != null) marker.transform.position = root.TransformPoint(markerLocal);
            if (stationUI != null)
            {
                Vector3 ui = root.TransformPoint(new Vector3(-0.6f, 1.05f, 0.3f));
                Vector3 eye = root.TransformPoint(new Vector3(0f, EyeHeight, 0f));
                stationUI.transform.SetPositionAndRotation(ui, Quaternion.LookRotation(ui - eye));
            }
        }
    }
}
