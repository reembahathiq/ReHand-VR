using System.Linq;
using ReHand.Core;
using ReHand.Tasks;
using ReHand.Tasks.Kitchen;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace ReHand.EditorTools
{
    /// <summary>
    /// Kitchen K2–K4 task objects (Set the plates, Squeeze the orange, Decorate the cake).
    /// The kitchen blockout already makes the props of these stations (plates + rings, orange + glass + zone,
    /// cake + start marker); this adds the task object to each station and links it.
    ///   ReHand > Kitchen > Add K2-K4 Tasks to 01_Kitchen   – for the existing scene (does not rebuild it)
    /// BuildK2/K3/K4 in ReHandBlockoutBuilder.cs call the same Attach methods, so a rebuild keeps them.
    /// </summary>
    public static partial class ReHandBlockoutBuilder
    {
        const string KitchenScenePath = "Assets/_ReHand/Scenes/01_Kitchen.unity";
        const string TherapistSettingsPath = "Assets/_ReHand/Settings/TherapistSettings.asset";

        [MenuItem("ReHand/Kitchen/Add K2-K4 Tasks to 01_Kitchen", priority = 8)]
        public static void KitchenAddTasksToScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[ReHand Kitchen] Stop Play mode first.");
                return;
            }

            // Open the kitchen next to the current scene (no "save changes?" question about the open scene).
            var scene = SceneManager.GetSceneByPath(KitchenScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(KitchenScenePath, OpenSceneMode.Additive);

            var settings = AssetDatabase.LoadAssetAtPath<TherapistSettings>(TherapistSettingsPath);
            string log = "";
            log += Attach(scene, "Station_K2", root => KitchenAttachK2(root, settings));
            log += Attach(scene, "Station_K3", root => KitchenAttachK3(root, settings));
            log += Attach(scene, "Station_K4", root => KitchenAttachK4(root, settings));

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            if (openedHere && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            Debug.Log("[ReHand Kitchen] " + log);
            System.IO.Directory.CreateDirectory("Builds");
            System.IO.File.WriteAllText("Builds/kitchen_setup_status.txt", System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + log);
        }

        static string Attach(Scene scene, string stationName, System.Func<Transform, TaskBase> attach)
        {
            var stationGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == stationName);
            if (stationGo == null) return $"{stationName}: NOT FOUND\n";
            var station = stationGo.GetComponent<TaskStation>();
            if (station == null) return $"{stationName}: no TaskStation\n";
            if (station.Task != null) return $"{stationName}: already has {station.Task.GetType().Name} (unchanged)\n";

            var task = attach(stationGo.transform);
            if (task == null) return $"{stationName}: props missing, see Console\n";
            var so = new SerializedObject(station);
            Ref(so, "task", task);
            so.ApplyModifiedPropertiesWithoutUndo();
            return $"{stationName}: added {task.GetType().Name}\n";
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        static T NewKitchenTask<T>(Transform root, string goName, string id, TherapistSettings settings,
            out AffectedHandSelectFilter filter, out AudioSource sound, out SerializedObject so) where T : TaskBase
        {
            var go = new GameObject(goName);
            go.transform.SetParent(root, false);
            filter = go.AddComponent<AffectedHandSelectFilter>();
            sound = go.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = 1f;
            var task = go.AddComponent<T>();
            so = new SerializedObject(task);
            Str(so, "taskId", id);
            var st = root.GetComponent<TaskStation>();
            Str(so, "displayName", st != null ? st.DisplayName : id);
            Ref(so, "therapistSettings", settings);
            return task;
        }

        /// <summary>K2: Plate_1..3 and PlateTarget_1..3 under the station.</summary>
        static TaskBase KitchenAttachK2(Transform root, TherapistSettings settings)
        {
            var plates = Enumerable.Range(1, 3).Select(i => FindDeep(root, $"Plate_{i}")?.GetComponent<XRGrabInteractable>()).ToArray();
            var targets = Enumerable.Range(1, 3).Select(i => FindDeep(root, $"PlateTarget_{i}")?.GetComponent<PlacementTarget>()).ToArray();
            if (plates.Any(p => p == null) || targets.Any(t => t == null))
            {
                Debug.LogError("[ReHand Kitchen] K2 needs Plate_1..3 (XRGrabInteractable) and PlateTarget_1..3 (PlacementTarget).");
                return null;
            }
            var task = NewKitchenTask<SetPlatesTask>(root, "K2_SetPlates", "K2", settings, out var filter, out var sound, out var so);
            RefList(so, "plates", plates.Cast<Object>().ToArray());
            RefList(so, "targets", targets.Cast<Object>().ToArray());
            Ref(so, "selectFilter", filter);
            Ref(so, "placeSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();
            return task;
        }

        /// <summary>K3: Orange, Glass and SqueezeTarget under the station.</summary>
        static TaskBase KitchenAttachK3(Transform root, TherapistSettings settings)
        {
            var orange = FindDeep(root, "Orange")?.GetComponent<XRGrabInteractable>();
            var glass = FindDeep(root, "Glass");
            var zone = FindDeep(root, "SqueezeTarget")?.GetComponent<PlacementTarget>();
            if (orange == null || glass == null || zone == null)
            {
                Debug.LogError("[ReHand Kitchen] K3 needs Orange (XRGrabInteractable), Glass and SqueezeTarget (PlacementTarget).");
                return null;
            }
            var task = NewKitchenTask<SqueezeOrangeTask>(root, "K3_SqueezeOrange", "K3", settings, out var filter, out var sound, out var so);
            Ref(so, "orange", orange);
            Ref(so, "glass", glass);
            Ref(so, "squeezeTarget", zone);
            Ref(so, "selectFilter", filter);
            Ref(so, "squeezeSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();
            return task;
        }

        /// <summary>K4: Cake and IcingStart under the station.</summary>
        static TaskBase KitchenAttachK4(Transform root, TherapistSettings settings)
        {
            var cake = FindDeep(root, "Cake");
            var start = FindDeep(root, "IcingStart");
            if (cake == null || start == null)
            {
                Debug.LogError("[ReHand Kitchen] K4 needs Cake and IcingStart.");
                return null;
            }
            // The start point is only a marker here (no object is placed on it).
            var startTarget = start.GetComponent<PlacementTarget>();
            if (startTarget != null) startTarget.enabled = false;
            var startCol = start.GetComponent<Collider>();
            if (startCol != null) startCol.enabled = false;

            var task = NewKitchenTask<DecorateCakeTask>(root, "K4_DecorateCake", "K4", settings, out _, out var sound, out var so);
            Ref(so, "cake", cake);
            Ref(so, "icingStart", start);
            Ref(so, "pipeSound", sound);
            so.ApplyModifiedPropertiesWithoutUndo();
            return task;
        }
    }
}
