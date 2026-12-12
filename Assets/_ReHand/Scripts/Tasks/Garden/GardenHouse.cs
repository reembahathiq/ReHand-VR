using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// The family house seen from the garden: the same box as the bedroom room (5.2 m × 4.2 m, same wall colour,
    /// brown door, cream trim) but seen from outside, so the garden reads as the yard outside the house.
    /// Front wall (local +Z, facing the garden) has the door with a step and a lamp, and two windows;
    /// each side wall has one window; flat roof with a low parapet and cream trim (Gulf-style house).
    /// Pivot = floor at the middle of the front wall. Visual only (no colliders). Built on enable
    /// (edit mode too), never saved in the scene.
    /// Garden scene: created automatically behind the patient's start point if the scene has none,
    /// or add this component to an empty object to place it yourself.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class GardenHouse : MonoBehaviour
    {
        const string SceneName = "02_Garden";

        [Header("Size (metres) - same as the bedroom room")]
        [SerializeField] float width = 5.2f;
        [SerializeField] float depth = 4.2f;
        [Tooltip("Wall height up to the roof.")]
        [SerializeField] float height = 2.9f;
        [Tooltip("Low wall around the flat roof.")]
        [SerializeField] float parapet = 0.4f;
        [SerializeField] float wallThickness = 0.2f;

        [Header("Openings")]
        [SerializeField] float doorWidth = 1.0f;
        [SerializeField] float doorHeight = 2.2f;
        [SerializeField] float windowWidth = 1.1f;
        [SerializeField] float windowBottom = 0.9f;
        [SerializeField] float windowTop = 2.0f;
        [Tooltip("Distance of the two front windows from the door (centre to centre).")]
        [SerializeField] float frontWindowOffset = 1.6f;

        [Header("Look (bedroom colours)")]
        [SerializeField] Color wallColor = new Color(0.8f, 0.85f, 0.9f);
        [SerializeField] Color trimColor = new Color(0.96f, 0.94f, 0.89f);
        [SerializeField] Color baseColor = new Color(0.62f, 0.6f, 0.58f);
        [SerializeField] Color doorColor = new Color(0.4f, 0.26f, 0.15f);
        [SerializeField] Color glassColor = new Color(0.25f, 0.4f, 0.55f);
        [SerializeField] Color brassColor = new Color(0.85f, 0.68f, 0.3f);
        [Tooltip("Off by default so the house does not throw shade over the garden stations.")]
        [SerializeField] bool castShadows = false;
        [SerializeField] Material template;

        [Header("Garden fence")]
        [Tooltip("In Play: remove the fence run in front of the house and stretch the side fences to the house wall, " +
                 "so the garden is closed by the fence on three sides and the house on the fourth.")]
        [SerializeField] bool houseClosesFence = true;
        [Tooltip("How far in front of the house a fence run may be to count as the house side (metres).")]
        [SerializeField] float fenceSearch = 1.5f;

        // Default place when created automatically: behind the overview point (0, 0, -1.85), behind the south
        // fence (z = -2), front wall facing the garden (+Z). Clear of the palms at x = ±3.6..3.8.
        static readonly Vector3 AutoPosition = new Vector3(0f, 0f, -2.8f);

        const string RootName = "HouseParts";
        GameObject m_Root;
        readonly List<Object> m_Owned = new List<Object>();
        bool m_Dirty;

        struct Opening { public float x, w, bottom, top; public Opening(float x, float w, float b, float t) { this.x = x; this.w = w; bottom = b; top = t; } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void InstallFirst() { SceneManager.sceneLoaded -= OnSceneLoaded; SceneManager.sceneLoaded += OnSceneLoaded; AutoCreate(SceneManager.GetActiveScene()); }

        static void OnSceneLoaded(Scene s, LoadSceneMode m) => AutoCreate(s);

        static void AutoCreate(Scene s)
        {
            if (!s.IsValid() || s.name != SceneName) return;
            if (FindAnyObjectByType<GardenHouse>() != null) return;
            var go = new GameObject("GardenHouse");
            SceneManager.MoveGameObjectToScene(go, s);
            go.transform.position = AutoPosition;
            go.AddComponent<GardenHouse>();
        }

        bool m_FenceDone;

        void OnEnable() { Build(); if (Application.isPlaying) JoinFence(); }

        /// <summary>
        /// Play mode only (the scene file is never changed). WoodenFence builds the fence from its "Rail" children:
        /// rails along the house front are renamed so they are ignored (and their old Post cubes hidden), rails
        /// running toward the house are stretched to its front wall, then the fence is rebuilt.
        /// </summary>
        void JoinFence()
        {
            if (!houseClosesFence || m_FenceDone) return;
            var fence = FindAnyObjectByType<WoodenFence>();
            if (fence == null) return;
            m_FenceDone = true;

            Vector3 o = transform.position, right = transform.right, fwd = transform.forward;
            right.y = 0f; fwd.y = 0f; right.Normalize(); fwd.Normalize();
            float halfW = width / 2f;
            float X(Vector3 p) => Vector3.Dot(p - o, right);
            float Z(Vector3 p) => Vector3.Dot(p - o, fwd);

            float lineZ = FrontLineZ(fence, o, fwd, right, halfW);
            int removed = 0, stretched = 0;
            foreach (var t in fence.GetComponentsInChildren<Transform>(true))
            {
                if (t == fence.transform) continue;
                Vector3 c = t.position;
                bool inFront = Z(c) > -0.05f && Z(c) < fenceSearch;
                if (t.name == "Post")
                {
                    // Old blockout posts standing on the removed house-side line.
                    if (Mathf.Abs(Z(c) - lineZ) < 0.1f && Mathf.Abs(X(c)) < halfW + 0.3f) t.gameObject.SetActive(false);
                    continue;
                }
                if (t.name != "Rail") continue;
                Vector3 d = t.forward; d.y = 0f;
                if (d.sqrMagnitude < 1e-4f) continue;
                d.Normalize();
                if (Mathf.Abs(Vector3.Dot(d, right)) > 0.9f && inFront && Mathf.Abs(X(c)) < halfW + 0.3f)
                {
                    t.name = "Rail_HouseSide";   // WoodenFence only reads children named "Rail"
                    t.gameObject.SetActive(false);
                    removed++;
                }
                else if (Mathf.Abs(Vector3.Dot(d, fwd)) > 0.9f && Mathf.Abs(X(c)) < halfW)
                {
                    float half = t.lossyScale.z / 2f;
                    float za = Z(c - d * half), zb = Z(c + d * half);
                    float near = Mathf.Min(za, zb), far = Mathf.Max(za, zb);
                    if (near <= 0.02f || near > fenceSearch) continue;
                    float newLen = far - 0.02f;      // stop just at the front wall
                    float mid = 0.02f + newLen / 2f;
                    Vector3 s = t.localScale;
                    s.z *= newLen / (far - near);
                    t.localScale = s;
                    t.position = o + right * X(c) + fwd * mid + Vector3.up * c.y;
                    stretched++;
                }
            }
            if (removed + stretched == 0) return;
            fence.enabled = false;               // OnDisable clears the fence mesh,
            fence.enabled = true;                // OnEnable builds it again from the rails
            Debug.Log($"[GardenHouse] fence joined to the house: {removed} rails removed, {stretched} stretched");
        }

        /// <summary>Distance (along the house forward) of the closest fence rail that runs across the house front.</summary>
        float FrontLineZ(WoodenFence fence, Vector3 o, Vector3 fwd, Vector3 right, float halfW)
        {
            float best = float.MaxValue;
            foreach (var t in fence.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "Rail" && t.name != "Rail_HouseSide") continue;
                Vector3 d = t.forward; d.y = 0f;
                if (d.sqrMagnitude < 1e-4f || Mathf.Abs(Vector3.Dot(d.normalized, right)) < 0.9f) continue;
                float z = Vector3.Dot(t.position - o, fwd);
                if (z > -0.05f && z < fenceSearch && Mathf.Abs(Vector3.Dot(t.position - o, right)) < halfW + 0.3f) best = Mathf.Min(best, z);
            }
            return best;
        }

        void OnDisable()
        {
            foreach (var o in m_Owned) GardenMeshBuilder.Kill(o);
            m_Owned.Clear();
            GardenMeshBuilder.Kill(m_Root);
            m_Root = null;
        }

        void OnValidate() => m_Dirty = true;

        void Update()
        {
            if (!m_Dirty) return;
            m_Dirty = false;
            OnDisable();
            Build();
        }

        void Build()
        {
            if (m_Root != null) return;
            var old = transform.Find(RootName);
            if (old != null) GardenMeshBuilder.Kill(old.gameObject);
            m_Root = new GameObject(RootName) { hideFlags = HideFlags.DontSave };
            m_Root.transform.SetParent(transform, false);

            var wall = new GardenMeshBuilder();
            var trim = new GardenMeshBuilder();
            var plinth = new GardenMeshBuilder();
            var wood = new GardenMeshBuilder();
            var glass = new GardenMeshBuilder();
            var brass = new GardenMeshBuilder();

            float t = wallThickness;
            float sideLen = depth - 2f * t;
            var front = new[]
            {
                new Opening(0f, doorWidth, 0f, doorHeight),
                new Opening(-frontWindowOffset, windowWidth, windowBottom, windowTop),
                new Opening(frontWindowOffset, windowWidth, windowBottom, windowTop),
            };
            var side = new[] { new Opening(0f, windowWidth, windowBottom, windowTop) };

            // Each wall: centre of the wall line, rotation whose local +Z points outside, length, openings.
            Wall(wall, trim, plinth, glass, new Vector3(0f, 0f, -t / 2f), Quaternion.identity, width, front, false);
            Wall(wall, trim, plinth, glass, new Vector3(0f, 0f, -depth + t / 2f), Quaternion.Euler(0f, 180f, 0f), width, new Opening[0], false);
            Wall(wall, trim, plinth, glass, new Vector3(-width / 2f + t / 2f, 0f, -depth / 2f), Quaternion.Euler(0f, -90f, 0f), sideLen, side, true);
            Wall(wall, trim, plinth, glass, new Vector3(width / 2f - t / 2f, 0f, -depth / 2f), Quaternion.Euler(0f, 90f, 0f), sideLen, side, true);

            // Flat roof just under the parapet.
            wall.Box(new Vector3(0f, height - 0.05f, -depth / 2f), new Vector3(width - 0.02f, 0.1f, depth - 0.02f), Quaternion.identity);

            // Door: slab set back in the opening, two raised panels, brass handle, a step and a lamp above.
            float doorZ = -t / 2f;
            wood.Box(new Vector3(0f, doorHeight / 2f, doorZ), new Vector3(doorWidth - 0.02f, doorHeight - 0.01f, 0.05f), Quaternion.identity);
            foreach (float py in new[] { doorHeight * 0.3f, doorHeight * 0.72f })
                wood.Box(new Vector3(0f, py, doorZ + 0.03f), new Vector3(doorWidth * 0.62f, doorHeight * 0.32f, 0.015f), Quaternion.identity);
            brass.Box(new Vector3(doorWidth / 2f - 0.12f, 1.0f, doorZ + 0.06f), new Vector3(0.12f, 0.025f, 0.025f), Quaternion.identity);
            brass.Box(new Vector3(doorWidth / 2f - 0.12f, 1.0f, doorZ + 0.04f), new Vector3(0.05f, 0.08f, 0.02f), Quaternion.identity);
            plinth.Box(new Vector3(0f, 0.06f, 0.22f), new Vector3(doorWidth + 0.5f, 0.12f, 0.44f), Quaternion.identity);
            brass.Box(new Vector3(0f, doorHeight + 0.3f, 0.06f), new Vector3(0.14f, 0.2f, 0.12f), Quaternion.identity);

            Part("Walls", wall, wallColor, 0.1f, null);
            Part("Trim", trim, trimColor, 0.2f, null);
            Part("Plinth", plinth, baseColor, 0.05f, null);
            Part("Door", wood, doorColor, 0.25f, null);
            Part("Glass", glass, glassColor, 0.92f, null);
            Part("Brass", brass, brassColor, 0.6f, m => { if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.8f); });
        }

        /// <summary>
        /// One wall with rectangular openings, in its own frame: x along the wall, y up, +z outside.
        /// Adds a plinth band at the bottom, a cream band at roof level and a cap on the parapet, and a framed
        /// window (glass, cross bars, sill) in every opening that does not start at the floor.
        /// betweenCorners: a side wall that fits between the front and back walls (its bands are not lengthened
        /// past the corners; the front/back bands already wrap them).
        /// </summary>
        void Wall(GardenMeshBuilder wall, GardenMeshBuilder trim, GardenMeshBuilder plinth, GardenMeshBuilder glass,
                  Vector3 centre, Quaternion rot, float length, Opening[] openings, bool betweenCorners)
        {
            float t = wallThickness;
            float top = height + parapet;
            void Add(GardenMeshBuilder b, Vector3 c, Vector3 s) => b.Box(centre + rot * c, s, rot);

            // Cut the wall into columns at the opening edges; solid columns are full height.
            var edges = new List<float> { -length / 2f, length / 2f };
            foreach (var o in openings) { edges.Add(o.x - o.w / 2f); edges.Add(o.x + o.w / 2f); }
            edges.Sort();
            for (int i = 0; i < edges.Count - 1; i++)
            {
                float a = edges[i], b = edges[i + 1];
                if (b - a < 1e-4f) continue;
                float mid = (a + b) / 2f, w = b - a;
                Opening? hole = null;
                foreach (var o in openings) if (mid > o.x - o.w / 2f && mid < o.x + o.w / 2f) hole = o;
                if (hole == null) { Add(wall, new Vector3(mid, top / 2f, 0f), new Vector3(w, top, t)); continue; }
                var h = hole.Value;
                if (h.bottom > 0f) Add(wall, new Vector3(mid, h.bottom / 2f, 0f), new Vector3(w, h.bottom, t));
                Add(wall, new Vector3(mid, (h.top + top) / 2f, 0f), new Vector3(w, top - h.top, t));
            }

            // Bands: plinth at the bottom (broken at the door), cream cornice at roof level, cap on the parapet.
            float ext = betweenCorners ? 0f : 0.06f;
            var cuts = new List<float> { -length / 2f - ext / 2f };
            foreach (var o in openings) if (o.bottom <= 0f) { cuts.Add(o.x - o.w / 2f); cuts.Add(o.x + o.w / 2f); }
            cuts.Add(length / 2f + ext / 2f);
            cuts.Sort();
            for (int i = 0; i + 1 < cuts.Count; i += 2)
                if (cuts[i + 1] - cuts[i] > 1e-4f)
                    Add(plinth, new Vector3((cuts[i] + cuts[i + 1]) / 2f, 0.18f, 0.02f), new Vector3(cuts[i + 1] - cuts[i], 0.36f, t + 0.04f));
            Add(trim, new Vector3(0f, height - 0.06f, 0.03f), new Vector3(length + ext, 0.12f, t + 0.06f));
            Add(trim, new Vector3(0f, top + 0.025f, 0f), new Vector3(length + ext, 0.05f, t + 0.06f));

            // Frames around every opening; windows also get glass, cross bars and a sill.
            const float f = 0.07f;
            float fz = 0.02f;
            foreach (var o in openings)
            {
                float hgt = o.top - o.bottom, cy = (o.top + o.bottom) / 2f;
                Add(trim, new Vector3(o.x - o.w / 2f - f / 2f, cy, fz), new Vector3(f, hgt + f, t + 0.04f));
                Add(trim, new Vector3(o.x + o.w / 2f + f / 2f, cy, fz), new Vector3(f, hgt + f, t + 0.04f));
                Add(trim, new Vector3(o.x, o.top + f / 2f, fz), new Vector3(o.w + 2f * f, f, t + 0.04f));
                if (o.bottom <= 0f) continue;   // the door has no glass or sill
                Add(glass, new Vector3(o.x, cy, -0.02f), new Vector3(o.w, hgt, 0.02f));
                Add(trim, new Vector3(o.x, cy, 0f), new Vector3(0.045f, hgt, 0.06f));
                Add(trim, new Vector3(o.x, o.bottom + hgt * 0.62f, 0f), new Vector3(o.w, 0.045f, 0.06f));
                Add(trim, new Vector3(o.x, o.bottom - 0.03f, 0.06f), new Vector3(o.w + 0.2f, 0.06f, t + 0.12f));
            }
        }

        void Part(string name, GardenMeshBuilder b, Color color, float smoothness, System.Action<Material> extra)
        {
            var mat = GardenMeshBuilder.MakeMaterial(template, null, color, smoothness, "House" + name);
            extra?.Invoke(mat);
            var go = GardenMeshBuilder.MakeChild(m_Root.transform, name, out Mesh mesh, mat);
            b.ToMesh(mesh);
            go.GetComponent<MeshRenderer>().shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            m_Owned.Add(mat);
            m_Owned.Add(mesh);
        }
    }
}
