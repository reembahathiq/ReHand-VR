using System.Collections.Generic;
using UnityEngine;

namespace ReHand.Tasks.Garden
{
    /// <summary>
    /// Small helper for the garden's code-built props (chair, clay pot, flower):
    /// collects vertices/uvs/triangles and builds turned (lathe) shapes, boxes and double-sided quads,
    /// plus shared helpers for runtime materials and cleanup. All triangles are clockwise seen from outside
    /// (Unity front face).
    /// </summary>
    public class GardenMeshBuilder
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector2> UV = new List<Vector2>();
        public readonly List<int> T = new List<int>();

        /// <summary>
        /// Surface of revolution around the local Y axis, then rotated and moved.
        /// profile = (radius, height) points. Walk UP the outside (and down the inside) so faces point outward.
        /// Repeat a point to get a sharp edge there. uv: u around, v = length along the profile × vScale.
        /// </summary>
        public void Lathe(IList<Vector2> profile, int segs, Vector3 origin, Quaternion rotation, float vScale = 1f, float vOffset = 0f)
        {
            int start = V.Count;
            float len = 0f;
            for (int j = 0; j < profile.Count; j++)
            {
                if (j > 0) len += Vector2.Distance(profile[j - 1], profile[j]);
                for (int k = 0; k <= segs; k++)
                {
                    float a = k / (float)segs * Mathf.PI * 2f;
                    var p = new Vector3(Mathf.Cos(a) * profile[j].x, profile[j].y, Mathf.Sin(a) * profile[j].x);
                    V.Add(origin + rotation * p);
                    UV.Add(new Vector2(k / (float)segs, vOffset + len * vScale));
                }
            }
            for (int j = 0; j < profile.Count - 1; j++)
            {
                if (profile[j] == profile[j + 1]) continue; // repeated point = sharp edge, no face
                for (int k = 0; k < segs; k++)
                {
                    int a = start + j * (segs + 1) + k, c = a + segs + 1;
                    T.Add(a); T.Add(c); T.Add(a + 1);
                    T.Add(a + 1); T.Add(c); T.Add(c + 1);
                }
            }
        }

        /// <summary>Turned rod from a to b with a radius profile (t 0..1 along the rod, radius).</summary>
        public void TurnedRod(Vector3 a, Vector3 b, IList<Vector2> tRadius, int segs, float vScale = 2f)
        {
            float length = Vector3.Distance(a, b);
            var profile = new List<Vector2>();
            profile.Add(new Vector2(0f, 0f));
            foreach (var p in tRadius) profile.Add(new Vector2(p.y, p.x * length));
            profile.Add(new Vector2(0f, length));
            Lathe(profile, segs, a, Quaternion.FromToRotation(Vector3.up, (b - a).normalized), vScale);
        }

        /// <summary>Box with its own rotation. uv per face in metres × uvScale (grain along the longest side).</summary>
        public void Box(Vector3 centre, Vector3 size, Quaternion rotation, float uvScale = 2f)
        {
            Vector3 X = rotation * Vector3.right, Y = rotation * Vector3.up, Z = rotation * Vector3.forward;
            Vector3 h = size * 0.5f;
            Face(centre, X, h.x, Y, h.y, Z, h.z, uvScale);
            Face(centre, -X, h.x, Y, h.y, Z, h.z, uvScale);
            Face(centre, Z, h.z, Y, h.y, X, h.x, uvScale);
            Face(centre, -Z, h.z, Y, h.y, X, h.x, uvScale);
            Face(centre, Y, h.y, Z, h.z, X, h.x, uvScale);
            Face(centre, -Y, h.y, Z, h.z, X, h.x, uvScale);
        }

        /// <summary>One box face with outward normal n; u = an in-plane axis, the third axis is derived.</summary>
        void Face(Vector3 c, Vector3 n, float hn, Vector3 u, float hu, Vector3 other, float hOther, float uvScale)
        {
            Vector3 r = Vector3.Cross(u, -n).normalized; // screen-right for a viewer looking at the face
            float hr = hOther;
            Vector3 f = c + n * hn;
            int i = V.Count;
            V.Add(f - r * hr + u * hu);
            V.Add(f + r * hr + u * hu);
            V.Add(f + r * hr - u * hu);
            V.Add(f - r * hr - u * hu);
            // Grain runs along the longer edge of the face.
            bool uLong = hu >= hr;
            float a = (uLong ? hr : hu) * 2f * uvScale, b = (uLong ? hu : hr) * 2f * uvScale;
            if (uLong) { UV.Add(new Vector2(0, b)); UV.Add(new Vector2(a, b)); UV.Add(new Vector2(a, 0)); UV.Add(new Vector2(0, 0)); }
            else { UV.Add(new Vector2(0, 0)); UV.Add(new Vector2(0, b)); UV.Add(new Vector2(a, b)); UV.Add(new Vector2(a, 0)); }
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
            T.Add(i); T.Add(i + 2); T.Add(i + 3);
        }

        /// <summary>Grid surface p(u, v) drawn on both sides (thin things: petals, leaves).</summary>
        public void Sheet2(System.Func<float, float, Vector3> p, int cols, int rows)
        {
            for (int side = 0; side < 2; side++)
            {
                int start = V.Count;
                for (int j = 0; j <= rows; j++)
                    for (int i = 0; i <= cols; i++)
                    {
                        float u = i / (float)cols, v = j / (float)rows;
                        V.Add(p(u, v));
                        UV.Add(new Vector2(u, v));
                    }
                for (int j = 0; j < rows; j++)
                    for (int i = 0; i < cols; i++)
                    {
                        int a = start + j * (cols + 1) + i, b = a + cols + 1;
                        if (side == 0) { T.Add(a); T.Add(b); T.Add(a + 1); T.Add(a + 1); T.Add(b); T.Add(b + 1); }
                        else { T.Add(a); T.Add(a + 1); T.Add(b); T.Add(a + 1); T.Add(b + 1); T.Add(b); }
                    }
            }
        }

        public Mesh ToMesh(Mesh mesh)
        {
            mesh.Clear();
            mesh.indexFormat = V.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(V);
            mesh.SetUVs(0, UV);
            mesh.SetTriangles(T, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---------- Shared helpers ----------

        /// <summary>Runtime material copied from a template (keeps its shader), never saved.</summary>
        public static Material MakeMaterial(Material template, Texture tex, Color color, float smoothness, string name)
        {
            Material m = template != null ? new Material(template)
                                          : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = name;
            m.hideFlags = HideFlags.DontSave;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            m.mainTexture = tex;
            return m;
        }

        /// <summary>Child object (never saved) with a mesh and one material.</summary>
        public static GameObject MakeChild(Transform parent, string name, out Mesh mesh, Material material)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        public static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }
    }
}
